# Demo App

One Expo app for Android, iOS, macOS, and Windows, on Expo SDK 54 and React
Native 0.81. Each module or package has one screen in each of the two tabs, and
all screens make real calls. [`docs/specs/demo-app.md`](../../docs/specs/demo-app.md) has the
requirements.

- **Tests** has the checks, with a pass or fail result for each one. Open a
  screen and press "Run", or press "Run all". No check runs at startup.
- **APIs** has the interactive screens. Change the input, press a button, and
  see the result or the error.

The screens are Core, Asset, Constants, Crypto, and File system. Core has one
section for each core feature: Functions, Records, Callbacks, Events, Shared
objects, Buffers, and Errors.

## Add A Feature Or A Module

When you add a core feature, add a check for it to a section of the Core checks,
or add a section. Add its controls to `src/interactive/CoreScreen.tsx`.

For a new module:

1. Add its packages to `package.json`: the upstream package in the version for
   Expo SDK 54, and the `*-dotnet` package as `workspace:*`. Run `pnpm install`
   at the repo root.
2. When Windows uses the upstream import, add the name of the upstream package
   to the `substitute` list in `metro.config.js`. The `*-dotnet` package must
   declare that name in `dotnet.substitutions` of its
   `expo-module.config.json`, or Metro stops with an error. When Windows imports
   the `*-dotnet` package by name, change nothing here.
3. Write its checks in `src/screens/`.
4. Write the type of the API that the interactive screen calls. When the checks
   take the API as a parameter, put the type in their file, as in
   `cryptoChecks.ts`. When the checks import the package themselves, put the
   type in `src/sources/apiSource.ts`, as for `AssetApi`.
5. Add `src/sources/<module>.ts` with the list of implementations, each with its
   API and its checks. When a platform needs other imports, add
   `<module>.macos.ts` or `<module>.windows.ts`. A platform without its own file
   uses `<module>.ts`. Import only packages whose native module exists on that
   platform. When Windows uses the upstream import, it also needs its own file,
   as in `asset.windows.ts`: the file sets the source to `.NET` and adds a check
   that .NET answers.
6. Write its interactive screen in `src/interactive/`. `SourceScreen` shows the
   source, and `controls.tsx` has the fields, choices, and results.
7. Add one entry to `src/modules.ts`, with the checks and the interactive
   screen. Both tabs read this list. Use the same screen ID in three places: the
   `id` of the entry, its `sectionsOf` call, and the `screenId` of
   `SourceScreen`.
8. Build the native app again for each platform, because the native folders are
   generated. Run `pnpm prebuild --platform <platform> --clean` and then the run
   script of the platform. See [Common Commands](#common-commands).

## Sources

Each section of checks and each interactive screen says whether upstream Expo or
.NET answers its calls. On macOS, the interactive screens of modules with two
sources have a "Source" control. Android has it for crypto.

| Screens | Android | iOS | macOS | Windows |
| --- | --- | --- | --- | --- |
| Core | `example-module` | `example-module` | `example-module` | `example-module` |
| Asset, Constants | upstream | upstream | upstream and `*-dotnet` | upstream import, answered by `*-dotnet` |
| Crypto | upstream and `*-dotnet` | upstream | upstream and `*-dotnet` | `*-dotnet` |
| File system | upstream | upstream | upstream and `*-dotnet` | `*-dotnet` |

Platform files such as `src/sources/crypto.windows.ts` select the imports for
both tabs.

On Windows, `metro.config.js` calls `withDotnetModules` from
`expo-modules-dotnet/metro`. It sends the upstream `expo-asset` and
`expo-constants` imports to `expo-asset-dotnet` and `expo-constants-dotnet`
instead of the expo-desktop stubs. Crypto and file system import the `*-dotnet`
package by name.

## Results For Tools

- `testID`s of the tabs: `tab-tests` and `tab-apis`. The app starts on "Tests".
- `testID`s of the checks: `run-all`, `run-all-result`, `open-<screen>`, `run`,
  `back`, and `check-<section>-<check>`. A `check-` ID exists only while its
  screen is open.
- `testID`s of the interactive screens: `open-api-<screen>`, `back`, and
  `api-<screen>-<control>`, such as `api-crypto-digest` for the button and
  `api-crypto-digest-result` for its result. Most results have no element before
  the first call.
- An option of a choice adds its text, such as `api-crypto-algorithm-SHA-256`.
  The text can have a space, as in `api-crypto-source-upstream Expo`. A control
  of a file adds the file name, such as `api-file-system-open-a.txt`.
- "Run all" logs one line when it ends:
  `[DemoApp] platform=<os> passed=<n> failed=<n> total=<n>`.
- Before the first run, the total text is `Not run yet`. After that, it also
  shows `, <n> not run` while some checks have no result.

## Dark Mode And Keyboard

The [spec](../../docs/specs/demo-app.md) says what the app does. This section
has the platform notes.

On Android, prebuild prints a warning that `userInterfaceStyle` needs
`expo-system-ui`. The warning is expected. The app follows the dark mode setting
without that package.

On Android, after a change of the mode while the app runs, the icons of the
status bar can keep the old color for some seconds.

Current limits on macOS, with "Keyboard navigation" turned on in the system
settings:

- PageDown scrolls an open screen. End and the arrow keys do not.
- Tab does not scroll to a row or a button that is out of view.
- The content of an open screen is one Tab stop without a visible focus ring.
  Escape and PageDown need it when no control has the focus.

## Files On The File System Screen

The interactive File system screen keeps its files in the folder
`demo-app-files` in the app cache.

- On macOS, `expo-file-system` and `expo-file-system-dotnet` use different cache
  folders. Each source shows only its own files.
- On a disk that ignores letter case, a rename that changes only the case, such
  as `a.txt` to `A.txt`, says that the name exists.

## Native Folders

The `android/`, `ios/`, `macos/`, and `windows/` folders are not committed.
[expo-desktop](https://github.com/shirakaba/expo-desktop) prebuild creates them
from the SDK 54 template (`expo-desktop-template-bare-minimum`, pinned as a dev
dependency), and the config plugins in `app.json` add everything else. Do not
edit the generated folders by hand: change a plugin and run prebuild again.

## Prerequisites

All platforms need the .NET 10 SDK, Node.js 24.15 or newer, and pnpm. Run
`pnpm install` at the repo root first. For example, with the Node.js 24.12.0
that Visual Studio 2026 bundles, prebuild fails with
`Named export 'AndroidConfig' not found`.

- macOS and iOS: a Mac with Xcode and CocoaPods.
- Android: the Android SDK and the NDK. Set `ANDROID_HOME` or
  `ANDROID_SDK_ROOT`. The link step uses the newest NDK under `ndk/` in the SDK,
  or the one in `ANDROID_NDK_HOME`. Without an NDK it stops with
  `Android NDK not found`.
- Windows: Visual Studio 2026 and Developer Mode. See [Windows](#windows) before
  the first build.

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

`pnpm start` can print "The following packages should be updated". The versions
in `package.json` are the ones that this app is tested with, so do not update
them for this message.

Known limit of expo-desktop 1.0.5: prebuild for `ios`, `macos`, or `windows`
fails with `Failed to read template file ... android/.gradle` when a built
`android/` folder exists. Its template step reads matching paths in all platform
folders, and `android/.gradle` is a directory. Delete the `android/` folder
first. Prebuild generates it, so you lose nothing.

## Newer Packages In The Workspace

`expo-modules-dotnet` has the peer dependencies `expo` `*` and `react-native`
`*`. pnpm installs Expo 57 and React Native 0.86 for that package in this
workspace. Two settings keep these copies out of this SDK 54 app:

- `expo.autolinking.exclude` in `package.json` stops the native linking of the
  newer Expo packages.
- The resolver in `metro.config.js` sends each `react-native` import on Android
  and iOS to the copy of this app.

## Android

The app loads the modules with NativeAOT. The build publishes the .NET library
for `arm64-v8a` only, so use an `arm64-v8a` emulator or device.

## iOS

The app loads the modules with NativeAOT.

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
  the Gradle project of the package needs no plugin edit. The plugin options
  select the loader per desktop platform:

  ```json
  ["expo-modules-dotnet", {
    "macos": { "loader": "hostfxr" },
    "windows": { "loader": "hostfxr" }
  }]
  ```

  Each loader is `hostfxr` (the default) or `nativeaot`. To use NativeAOT, set
  for example `["expo-modules-dotnet", { "macos": { "loader": "nativeaot" } }]`
  in `app.json` (or `windows`). Run prebuild after you change an option.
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
- pnpm 11.
- Windows PowerShell for RNW Appx deployment.

Turn on Developer Mode in the Windows settings. React Native Windows lists it as
a requirement for app development.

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
into `ios/Managed`.

On macOS and Windows, `EXPO_DOTNET_LOADER` and `EXPO_JSI_DOTNET_LOADER` override
the loader at run time. On Android and iOS, `EXPO_DOTNET_LOADER` only sets the
build mode.
