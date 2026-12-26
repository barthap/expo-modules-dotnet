# Demo App

## Purpose

Specify the demo app in `apps/demo-app`: checks and interactive screens that
show what the project does on Android, iOS, macOS, and Windows.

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

### Requirement: Demo Modules Have Checks And An Interactive Screen

The demo app SHALL have a "Tests" tab with the checks and an "APIs" tab with
interactive screens. Each module or package SHALL have one entry in each tab, in
the same order. The app SHALL start on the "Tests" tab. A change of the tab
SHALL NOT stop a run of the checks or remove its results.

Both tabs read one list, `src/modules.ts`. An entry without an interactive
screen is a type error.

The tab bar is at the top, because the React Native warning bar and the Android
navigation bar cover the bottom of the window. An open screen covers the tab
bar.

#### Scenario: Tab changes during a run
- **GIVEN** "Run all" is running
- **WHEN** the user opens the "APIs" tab and returns to "Tests"
- **THEN** the run SHALL continue, and its results SHALL be there

#### Scenario: Android back button
- **GIVEN** an open screen in one of the tabs
- **WHEN** the user presses the Android back button
- **THEN** the app SHALL show the list of that tab
- **AND** the app SHALL stay open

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

The features of the core SHALL be sections of the Core entry, so that each list
shows at one level what the app covers.

Each section SHALL say whether upstream Expo or .NET answers its calls. A
platform file SHALL import only packages whose native module exists on that
platform. On macOS, asset, constants, crypto, and file system SHALL have one
section for upstream Expo and one for .NET, because both run there. On Android,
crypto SHALL have both sections too: .NET cryptography needs its own setup on
Android (`### Requirement: Android Adapter Initializes .NET Cryptography` in
`runtime-and-abi.md`), and only a call of the .NET module tests it. On Windows,
the sections that use an upstream API through a substitution SHALL check that
.NET answers. A valid result is not enough: the expo-desktop asset stub
returns one too.

One platform file per API lists the implementations of a platform for the checks
and the interactive screen, such as `crypto.ts`, `crypto.macos.ts`, and
`crypto.windows.ts` in `src/sources`. A static import then never pulls a package
into a bundle where its native module does not exist. A `Platform.OS` check
would not help, because the failing import runs first.

The Windows asset source check downloads an upstream `Asset` with a `file:` URI
and the invalid type `!`. `expo-asset-dotnet` rejects the type
(`### Requirement: Expo Asset Dotnet Uses Strict App-Scoped Cache Inputs`). The
expo-desktop stub returns every `file:` URI unchanged, so the check fails with
the stub. The Windows constants source check compares the session ID of
upstream `expo-constants` with the one of `expo-constants-dotnet`.

#### Scenario: .NET cryptography on Android
- **GIVEN** the Android app
- **WHEN** "Run all" ends
- **THEN** the crypto entry SHALL show results for `expo-crypto` and for
  `expo-crypto-dotnet`

#### Scenario: Substitution is missing on Windows
- **GIVEN** the Windows app is bundled without the `expo-asset` substitution
- **WHEN** the asset section runs
- **THEN** its source check SHALL fail, even if the download succeeds

### Requirement: Interactive Screens Show Each Result

An interactive screen SHALL call the module with the input of the user, and
SHALL show the returned value or the error. A shown error SHALL include its code
when it has one. Input that the screen cannot use, such as a text in a number
field or a number out of range, SHALL show a message and SHALL NOT reach the
module.

A failed call that shows nothing looks the same as a button that does not work,
so the screen never hides an error.

The "APIs" list SHALL make no native call. The Constants and File system screens
read their values when they open. The other screens wait for the user.

A result belongs to the last call. A result that arrives after a newer call, or
after the screen closed, changes nothing.

#### Scenario: Coded error
- **GIVEN** the Core screen
- **WHEN** the user divides by zero
- **THEN** the screen SHALL show the message and the code `ERR_DIVISION_BY_ZERO`

#### Scenario: Text in a number field
- **GIVEN** the Core screen
- **WHEN** the user adds `abc` and `1`
- **THEN** the screen SHALL show a message that names the field
- **AND** `add` SHALL NOT be called

### Requirement: Interactive Screens Name Their Source

An interactive screen SHALL say whether upstream Expo or .NET answers its calls,
with the labels of the check sections. On macOS, the asset, constants, crypto,
and file system screens SHALL have a control that selects the source. On
Android, the crypto screen SHALL have it too. A new
source SHALL remove the results of the old one from the screen.

The checks and the interactive screen read the same platform file
(`### Requirement: Demo Sections Name Their Source`), so the tabs cannot name
different sources for one module.

A new source starts the screen again. The input fields then also return to their
first values.

#### Scenario: Source changes on macOS
- **GIVEN** the Crypto screen shows a digest from upstream Expo
- **WHEN** the user selects .NET
- **THEN** the digest SHALL disappear, and the next call SHALL go to
  `expo-crypto-dotnet`

### Requirement: Demo File Changes Stay In One Folder

The File system screen SHALL change only files in its own folder in the app
cache. It SHALL reject a file name that is empty, is `.` or `..`, or contains
`/` or `\`, before it makes a call with that name. A path in a name could change
a file outside the folder.

The files stay between app starts. "Delete all" removes the folder.

#### Scenario: Name leaves the folder
- **GIVEN** the File system screen
- **WHEN** the user creates a file with the name `../a.txt`
- **THEN** the screen SHALL show a message, and no file SHALL be created

### Requirement: Demo File Changes Keep Existing Files

On the File system screen, Create, Copy, and Rename SHALL reject a name that a
file or a folder in the folder of the screen has. The screen checks both, because
`File.exists` is false for a folder, and `File.create` of upstream Expo on iOS
and macOS removes a folder with that name. Save SHALL reject a file that is gone,
because `File.write` would create it again.

#### Scenario: Name of a folder
- **GIVEN** the folder of the screen contains a folder `dir.txt`
- **WHEN** the user creates a file with the name `dir.txt`
- **THEN** the screen SHALL show a message, and the folder SHALL stay

### Requirement: Demo App Follows The System Appearance And Keyboard

The app SHALL use dark colors when the system uses dark mode, and light colors
otherwise. On iOS, this needs `"userInterfaceStyle": "automatic"` in `app.json`.
Without it, the iOS app stays in light mode.

On macOS and Windows, Escape SHALL close an open screen. After an open screen
closes, the focus SHOULD return to its row in the list. A long screen SHOULD
scroll with the keyboard. The README SHALL name each platform where the return
of the focus or the scrolling does not work.

A key press goes to the view that has the focus, and is lost when no view has
it. So on macOS and Windows an open screen takes the focus when it opens. It
takes the focus again when a control that has it disappears, such as the Delete
button of a deleted file. On Android and iOS the app does not move the focus.

macOS does not scroll to a row that gets the focus. There the list also returns
to the scroll position that it had when the screen opened.

#### Scenario: Escape after a focused button disappears
- **GIVEN** the File system screen on macOS or Windows, with the focus on the
  Delete button of a file
- **WHEN** the user deletes the file and presses Escape
- **THEN** the screen SHALL close

### Requirement: Demo Results Are Readable By Tools

"Run all" SHALL run every check of the platform. Each check, the button, and the
total SHALL have a stable `testID`. When the run ends, the app SHALL log one
line with the platform and the passed, failed, and total counts.

The tabs, the rows of the "APIs" tab, and the controls and results of the
interactive screens SHALL also have stable `testID`s: `tab-tests`, `tab-apis`,
`open-api-<screen>`, and `api-<screen>-<control>`. They SHALL differ from the
`testID`s of the checks and of the rows of the "Tests" tab.

The gallery starts with no check run, and "Run all" starts the checks. A native
call that fails at startup then cannot hide the screen.

#### Scenario: Run ends
- **GIVEN** the app runs on any of the four platforms
- **WHEN** "Run all" ends
- **THEN** the log SHALL contain one `[DemoApp]` line with the platform and the
  counts
- **AND** passed plus failed SHALL equal the total
