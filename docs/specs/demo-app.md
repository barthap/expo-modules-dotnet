# Demo App

## Purpose

Specify the demo app in `apps/demo-app`: a gallery of checks that shows what the
project does on Android, iOS, macOS, and Windows.

## Requirements

### Requirement: One Demo App Runs On Four Platforms

`apps/demo-app` SHALL run on Android, iOS, macOS, and Windows from one
JavaScript codebase and one app config. expo-desktop prebuild SHALL generate all
four native projects, and none of them SHALL be committed. It uses the React
Native version that expo-desktop supports. `apps/mobile-app` covers the newest
React Native version.

Current limit: an iOS app built with Xcode 27 runs on an iOS 26 simulator, not on
iOS 27, because the SDK 54 template does not use the UIScene life cycle. See the
[iOS section of the app README](../../apps/demo-app/README.md#ios).

#### Scenario: Prebuild for each platform
- **GIVEN** a clean checkout with installed dependencies
- **WHEN** `pnpm prebuild --platform <platform> --clean` and the run script of
  that platform run in `apps/demo-app`
- **THEN** the app SHALL build and start with no hand edit of a native project

### Requirement: Demo Checks Compare Results

Each demo check SHALL compare the result of a real call with an expected value.
A check SHALL fail when it throws, when a value differs, or when it does not
finish in its time limit. A second run of a check SHALL make the call again. A
call that only returns is not a pass. The gallery SHALL show the state of each
check, the error text of a failed check, and the total.

A check that blocks the JavaScript thread for the time limit or longer fails
only after it returns.

In a build that loads its assets from Metro, each run of an asset download check
downloads the image again, for two reasons. Both checks pass an MD5 that matches
no file. With the real MD5, the native module returns the cached file, and the
cache stays between app starts. The upstream check also creates a new `Asset`
from the metadata of the image. On Android release builds, `fromModule()` can
mark its asset as already downloaded, and then the download makes no native
call. In an iOS or macOS release build, the image is a local file, and the
native module returns its URI without a download.

#### Scenario: Wrong value
- **GIVEN** a check whose call returns a value other than the expected one
- **WHEN** the check runs
- **THEN** it SHALL show as failed with the expected and the actual value
- **AND** the total SHALL count it as failed

#### Scenario: Call never finishes
- **GIVEN** a check whose promise never settles
- **WHEN** the time limit passes
- **THEN** the check SHALL fail, and the next check SHALL run
- **AND** a late result of the first check SHALL change nothing

### Requirement: Demo Sections Name Their Source

The list SHALL have one entry for each module or package. The features of the
core SHALL be sections of the Core entry, so that the list shows at one level
what the app covers.

Each section SHALL say whether upstream Expo or .NET answers its calls. A
platform file SHALL import only packages whose native module exists on that
platform. On macOS, asset, constants, crypto, and file system SHALL have one
section for upstream Expo and one for .NET, because both run there. On Windows,
the sections that use an upstream API through a substitution SHALL check that
.NET answers. A valid result is not enough: the expo-desktop asset stub
returns one too.

One platform file per API lists the implementations of a platform, such as
`crypto.ts`, `crypto.macos.ts`, and `crypto.windows.ts`. A static import then
never pulls a package into a bundle where its native module does not exist. A
`Platform.OS` check would not help, because the failing import runs first.

The Windows asset source check downloads an upstream `Asset` with a `file:` URI
and the invalid type `!`. `expo-asset-dotnet` rejects the type
(`### Requirement: Expo Asset Dotnet Uses Strict App-Scoped Cache Inputs`). The
expo-desktop stub returns every `file:` URI unchanged, so the check fails with
the stub. The Windows constants source check compares the session ID of
upstream `expo-constants` with the one of `expo-constants-dotnet`.

#### Scenario: Substitution is missing on Windows
- **GIVEN** the Windows app is bundled without the `expo-asset` substitution
- **WHEN** the asset section runs
- **THEN** its source check SHALL fail, even if the download succeeds

### Requirement: Demo Results Are Readable By Tools

"Run all" SHALL run every check of the platform. Each check, the button, and the
total SHALL have a stable `testID`. When the run ends, the app SHALL log one
line with the platform and the passed, failed, and total counts.

The gallery starts with no check run, and "Run all" starts the checks. A native
call that fails at startup then cannot hide the screen.

#### Scenario: Run ends
- **GIVEN** the app runs on any of the four platforms
- **WHEN** "Run all" ends
- **THEN** the log SHALL contain one `[DemoApp]` line with the platform and the
  counts
- **AND** passed plus failed SHALL equal the total
