---
name: rnw-windows-setup
description: Diagnose and fix React Native Windows setup, build, autolinking, codegen, Visual Studio, MSBuild, Appx deployment, and PowerShell issues in the expo-modules-dotnet demo app. Use when working on apps/demo-app Windows/RNW support, VS 2026/RNW 0.81 tooling, v143/v145 toolset failures, autolink-windows drift, generated AutolinkedNativeModules.g.* files, or Windows 10 Appx/PowerShell deployment failures.
---

# RNW Windows Setup

## Goal

Keep the desktop Windows proof on the normal React Native Windows paths:

- prebuild: `pnpm --filter demo-app prebuild --platform windows --clean` (expo-desktop prebuild generates `windows/`; it is not committed)
- run: `pnpm --filter demo-app windows` (`expo-desktop run windows`: autolink, build, Metro, deploy)
- VS: open `apps/demo-app/windows/MyApp.sln`, select `Debug` / `x64`, set `MyApp.Package` as startup, start Metro separately, press Run/Debug

Do not hand-edit `apps/demo-app/windows/`. Fix a generated file through a config plugin (`expo-modules-dotnet` for .NET wiring, `apps/demo-app/plugins/withDemoAppFixes.js` for anything else) and run prebuild again.

Do not replace these with custom launcher scripts unless the user explicitly accepts a workaround. If the normal RNW path fails, diagnose the exact layer first.

## Setup Checks

Start with deterministic environment facts:

```powershell
where.exe node
node -v
where.exe pnpm
pnpm --version
Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version,BuildNumber
```

For this repo, expected local lane assumptions are:

- `apps/demo-app` uses React Native / React Native Windows 0.81-era tooling.
- VS 2026 uses MSVC toolset `v145`.
- Some Expo Desktop dependency projects may still declare `v143`.
- Use Node.js 24.15 or newer. The Node.js 24.12 that VS 2026 bundles fails in
  prebuild.
- `apps/mobile-app` is separate; do not introduce desktop/RNW dependencies there.

## Autolinking

Treat RNW autolinking as a first-class invariant.

Use this check from repo root:

```powershell
pnpm --filter demo-app exec react-native autolink-windows --check --sln "windows\MyApp.sln" --proj "windows\MyApp\MyApp.vcxproj"
```

If it fails with `NeedAutolinking`, run:

```powershell
pnpm --filter demo-app exec react-native autolink-windows --sln "windows\MyApp.sln" --proj "windows\MyApp\MyApp.vcxproj"
```

RNW templates track `AutolinkedNativeModules.g.*`. In this app they are generated with the rest of `windows/` and are not committed. Do not hand-format them. The `--check` command compares generated output byte-for-byte, so generic whitespace format checks are not authoritative for these files.

Important nuance: `react-native run-windows` runs autolink before build and may pass `/p:RunAutolinkCheck=false` into MSBuild. VS/MSBuild builds still rely on the MSBuild autolink check. Keep both flows working.

## Codegen

Do not disable `RunCodegenWindows` as a default fix. If codegen fails, capture the command and failing project first. Expected MSBuild behavior for this desktop proof is:

- RNW dependency projects can run their own `codegen-windows`.
- The app project can skip codegen when no `codegenConfig` exists.
- Managed proof artifacts should still build and stage through the autolinking CLI (`expo-modules-dotnet-autolinking link --platform windows`).

## Toolset Issues

If the build fails with `MSB8020` for missing `v143`, identify which project requests it.

Useful inspection:

```powershell
Select-String -Path "apps/demo-app/node_modules/*/windows/**/*.vcxproj" -Pattern "PlatformToolset" -Context 1,1
```

Prefer an app-scoped MSBuild override over manually editing `node_modules`. In this repo, `apps/demo-app/plugins/withDemoAppFixes.js` writes the app-root `Directory.Build.targets` during prebuild. It maps dependency projects that request `v143` onto `v145` when VS 2026 has the toolset installed.

Visual Studio's setup assistant may still show raw dependency metadata from `node_modules` before full MSBuild evaluation. Distinguish between:

- actual CLI/MSBuild build failure
- VS UI retarget prompt based on dependency project XML

Do not ask contributors to install old v143 tools unless the build genuinely requires them after the app-level override is evaluated.

## PowerShell and Appx

When `react-native run-windows` builds but fails deploy with `Get-AppxPackage` / `Appx` loading errors, isolate the PowerShell host:

```powershell
powershell -NoProfile -Command "Import-Module Appx; (Get-AppxPackage -Name '<package name>').PackageFamilyName"
pwsh -NoProfile -Command "Import-Module Appx; (Get-AppxPackage -Name '<package name>').PackageFamilyName"
pwsh -NoProfile -Command "Import-Module Appx -UseWindowsPowerShell; (Get-AppxPackage -Name '<package name>').PackageFamilyName"
```

`<package name>` is the `Identity Name` in `apps/demo-app/windows/MyApp.Package/Package.appxmanifest`.

On Windows 10, PowerShell 7 may discover the inbox Windows `Appx` module but fail to load it directly. Windows PowerShell can load it natively, and PowerShell 7 may load it through the Windows PowerShell compatibility bridge with `Import-Module Appx -UseWindowsPowerShell`. RNW 0.81.6 can also assume `$PSHOME\pwsh.exe` when relaunching elevated, which is invalid under Windows PowerShell. If this is the root cause, a pnpm patch to RNW tooling is preferable to bypassing RNW deploy with a custom script.

Keep patches narrowly scoped and document them in `apps/demo-app/README.md`.

## Verification

Use the smallest command that proves the layer under discussion:

```powershell
pnpm install --frozen-lockfile
pnpm --filter demo-app typecheck
pnpm --filter demo-app exec react-native autolink-windows --check --sln "windows\MyApp.sln" --proj "windows\MyApp\MyApp.vcxproj"
pnpm --filter demo-app exec react-native run-windows --no-packager --no-launch
MSBuild.exe apps/demo-app/windows/MyApp.sln /restore /p:Configuration=Debug /p:Platform=x64 /m:1 /v:minimal
```

Report what each command proves. Do not claim VS flow works solely from CLI deploy, and do not claim CLI deploy works solely from MSBuild success.

## Documentation and Commit Hygiene

Update `apps/demo-app/README.md` when setup or run instructions change.

Before committing, scan staged content for local paths, usernames, machine names, private hostnames, and concrete install paths. Use repo-relative paths or placeholders in committed docs. Generic system paths such as `C:\Windows` may be valid in code when they are actual Windows API/runtime behavior, not local-machine metadata.

Do not commit this skill unless the user explicitly asks; it is repo-local working knowledge by default.
