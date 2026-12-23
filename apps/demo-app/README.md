# Demo App

One Expo app for Android, iOS, macOS, and Windows, on Expo SDK 54 and React
Native 0.81. It is a gallery: one screen per feature, real calls, and a pass or
fail result for each check. [`docs/specs/demo-app.md`](../../docs/specs/demo-app.md) has the
requirements.

The screens are Functions, Records, Callbacks, Events, Shared objects, Buffers,
Errors, Asset, Constants, Crypto, and File system. Open a screen and press "Run",
or press "Run all". No check runs at startup.

A new core feature adds a check to this app.

## Sources

Each section on a screen says whether upstream Expo or .NET answers its calls.

| Screens | Android, iOS | macOS | Windows |
| --- | --- | --- | --- |
| Functions to Errors | `example-module` | `example-module` | `example-module` |
| Asset, Constants | upstream | upstream and `*-dotnet` | upstream import, answered by `*-dotnet` |
| Crypto, File system | upstream | upstream and `*-dotnet` | `*-dotnet` |

Platform files such as `src/screens/crypto.windows.ts` select the imports.

On Windows, `metro.config.js` calls `withDotnetModules` from
`expo-modules-dotnet/metro`. It sends the upstream `expo-asset` and
`expo-constants` imports to `expo-asset-dotnet` and `expo-constants-dotnet`
instead of the expo-desktop stubs. Crypto and file system import the `*-dotnet`
package by name.

## Results For Tools

- `testID`s: `run-all`, `run-all-result`, `open-<screen>`, `run`, `back`, and
  `check-<section>-<check>`.
- "Run all" logs one line when it ends:
  `[DemoApp] platform=<os> passed=<n> failed=<n> total=<n>`.
- The total text also shows `, <n> not run` while some checks have no result.

## Native Folders

The `android/`, `ios/`, `macos/`, and `windows/` folders are not committed.
[expo-desktop](https://github.com/shirakaba/expo-desktop) prebuild creates them
from the SDK 54 template (`expo-desktop-template-bare-minimum`, pinned as a dev
dependency), and the config plugins in `app.json` add everything else. Do not
edit the generated folders by hand: change a plugin and run prebuild again.

## Common Commands

From `apps/demo-app`:

```sh
pnpm prebuild --platform <platform> --clean  # android, ios, macos, or windows
pnpm android                                 # expo run:android
pnpm ios                                     # expo run:ios
pnpm macos                                   # expo-desktop run macos
pnpm windows                                 # expo-desktop run windows
pnpm start                                   # Metro only
pnpm typecheck
pnpm test
```

Run `pnpm prebuild --platform <platform>` before `pnpm android` or `pnpm ios`.
When the native folder is missing, `expo run` creates it with the upstream Expo
template instead of the expo-desktop template, and gives no error.

`expo-desktop run <platform>` runs prebuild first when the platform folder is
missing. It builds the app, starts Metro, and launches the app.

## Newer Packages In The Workspace

`expo-modules-dotnet` has the peer dependencies `expo` `*` and `react-native`
`*`. pnpm installs Expo 57 and React Native 0.86 for that package in this
workspace. Two settings keep these copies out of this SDK 54 app:

- `expo.autolinking.exclude` in `package.json` stops the native linking of the
  newer Expo packages.
- The resolver in `metro.config.js` sends each `react-native` import on Android
  and iOS to the copy of this app.

## Android

The app loads the modules with NativeAOT. Install the .NET Android workload and
set `ANDROID_HOME` or `ANDROID_SDK_ROOT`:

```sh
dotnet workload install android
```

The build publishes the .NET library for `arm64-v8a` only, so use an
`arm64-v8a` emulator or device.

## iOS

The app loads the modules with NativeAOT. You need macOS, Xcode, CocoaPods, and
the .NET iOS workload:

```sh
dotnet workload install ios
```

Current limits:

- An SDK 54 app that is built with Xcode 27 stops at launch on an iOS 27
  simulator. The SDK 54 template does not use the UIScene life cycle that the
  iOS 27 SDK requires. See Apple, "Transitioning to the UIKit scene-based life
  cycle". Use an iOS 26 simulator.
- `pnpm ios` (Expo CLI 54) needs `Simulator.app`, which Xcode 27.3 does not
  have. Build `ios/DemoApp.xcworkspace` with Xcode or `xcodebuild` instead, and
  run `pnpm start` for Metro.

If Xcode.app cannot find `node` or `dotnet`, write `ios/.xcode.env.local` in the
same way as for [macOS](#macos).

## Config Plugins

- `expo-modules-dotnet` adds the .NET wiring: the Podfile hook on iOS and
  macOS, the loader build setting and `Info.plist` key on macOS, and the MSBuild
  imports, generated props, and managed solution projects on Windows. On Android,
  the Gradle project of the package needs no plugin edit. Its options select the
  loader per desktop platform:

  ```json
  ["expo-modules-dotnet", {
    "macos": { "loader": "hostfxr" },
    "windows": { "loader": "hostfxr" }
  }]
  ```

  Each loader is `hostfxr` (the default) or `nativeaot`. To use NativeAOT, set
  for example `["expo-modules-dotnet", { "macos": { "loader": "nativeaot" } }]`
  in `app.json` (or `windows`) and run prebuild. Run prebuild again after you
  change an option.
- `./plugins/withDemoAppFixes` holds fixes that are not .NET work:
  - the macOS Podfile resolves `react-native-macos` through Node, because the
    template path does not exist in the pnpm layout;
  - the app-root `Directory.Build.targets` lets RNW dependency projects that
    declare the `v143` toolset build with `v145` on Visual Studio 2026;
  - the app-root `NuGet.config` adds the React Native NuGet feed, which
    prebuild does not write.

## macOS

With the `hostfxr` loader, the plugin turns off the App Sandbox that the
template enables. The sandbox denies reads of the machine-wide .NET install.
With `nativeaot`, the sandbox stays on.

NativeAOT uses `osx-arm64` on Apple Silicon and `osx-x64` on Intel Macs. A
successful build logs `Built dotnet host: mode nativeaot` and stages
`libExpoDotnetHost.dylib` under `macos/Managed`.

When you build from Xcode.app, script phases do not inherit the interactive
shell environment. If Xcode cannot find `node` or `dotnet`, write the
gitignored local env file after each `prebuild --clean`:

```sh
cd apps/demo-app/macos
{
  printf 'export NODE_BINARY="%s"\n' "$(command -v node)"
  printf 'export DOTNET_BINARY="%s"\n' "$(command -v dotnet)"
} > .xcode.env.local
```

## Windows

Use Visual Studio 2026 with:

- MSVC x64/x86 platform toolset `v145`.
- Windows SDK `10.0.22621.0` or newer.
- Node 26 or newer. `expo-desktop` is an ES module that imports the CommonJS
  `@expo/config-plugins`, and on Node 24 (such as the Node bundled with VS 2026)
  prebuild fails with `does not provide an export named 'AndroidConfig'`.
- pnpm 11.
- Windows PowerShell for RNW Appx deployment.

The workspace patches two RNW CLI packages so local Windows deploys use
Windows PowerShell before the NuGet-restored PowerShell 7.6.1 fallback, and so
the elevated helper relaunches the current PowerShell host correctly. On
Windows 10, the NuGet PowerShell can fail to load the Windows `Appx` module
during deploy.

The generated solution is `windows/MyApp.sln`, with the app project
`windows/MyApp/MyApp.vcxproj` and the package project
`windows/MyApp.Package/MyApp.Package.wapproj`. expo-desktop always names the
Windows projects `MyApp`. The package project is configured for mixed
debugging: HostFXR `Debug|x64` sessions can stop in both C++ and C# source.

## Managed Artifacts

The `expo-modules-dotnet-autolinking` CLI (`link --platform <platform>`)
builds and stages the managed artifacts for each platform. It runs as an
Xcode script phase on macOS and as an MSBuild target on Windows, and stages into
`macos/Managed` or `windows/Managed`. On Android, Gradle runs it and stages into
`android/app/src/main/jniLibs`. On iOS, an Xcode script phase runs it and stages
into `ios/Managed`. `EXPO_DOTNET_LOADER` and `EXPO_JSI_DOTNET_LOADER` stay
available as local runtime overrides.
