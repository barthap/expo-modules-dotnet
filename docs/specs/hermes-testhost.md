# Hermes Testhost

## Purpose

Specify the native Hermes-backed test host and managed test workflow used to
verify the portable core.

## Requirements

### Requirement: Platform-Aware Hermes Prebuilt

The repo-local Hermes prebuilt root SHALL support platform-specific native link
layouts while preserving a common header root. Every platform SHALL build
Hermes V1, the engine line that React Native ships, from the commit pinned in
`scripts/hermes-ref.txt`. The pin SHALL be the full SHA of the Hermes release
tag that the React Native version used by `apps/mobile-app` ships. macOS SHALL
use `hermesvm.framework`, which `scripts/build-hermes-macos.sh` stages from the
Hermes build tree into the prebuilt root together with the `hermes` headers. Windows SHALL use the official Hermes `hermesvm` shared
library built from `scripts/hermes-ref.txt` and staged with `jsi.lib`,
`hermesvm.lib`, and `hermesvm.dll`. The Windows build SHALL use MSVC and
SHALL force `scripts/hermes-msvc-compat.h` into every compile, because Hermes
V1 uses the compiler builtin `__builtin_expect`, which MSVC does not have. The
Visual Studio ClangCL toolset is not used: the Hermes CMake files give it
GCC-style flags that `clang-cl` ignores, so `jsi` compiles with exceptions
disabled and fails. Linux SHALL use the shared
`libhermesvm.so` built via `scripts/build-hermes-linux.sh`; the shared
library path is embedded in `libexpo_jsi_testhost.so` via rpath at CMake
configure time, so no `LD_LIBRARY_PATH` management is required at runtime.

#### Scenario: Linux Hermes prebuilt is staged

- **GIVEN** a Linux developer has CMake, Ninja, Clang, and libicu-dev available
- **WHEN** the developer runs `scripts/build-hermes-linux.sh`
- **THEN** the script SHALL build the official Hermes `hermesvm` target as a
  shared library
- **AND** it SHALL install `include/hermes/hermes.h`, `include/hermes/Public/`,
  `include/jsi/jsi.h`, and `lib/libhermesvm.so` under the configured prebuilt
  root; jsi is either embedded statically into `libhermesvm.so` or, when the
  toolchain builds it shared, staged as `lib/libjsi.so` beside it — the script
  and `cmake/ExpoHermesPrebuilt.cmake` handle both layouts
- **AND** the CI cache key SHALL be
  `hermes-Linux-<hash of scripts/hermes-ref.txt>`

#### Scenario: Windows Hermes prebuilt is staged
- **GIVEN** a Windows developer has VS 2026 C++ tooling and CMake available
- **WHEN** the developer runs `scripts/build-hermes-windows.ps1`
- **THEN** the script SHALL build the official Hermes `hermesvm` target
- **AND** it SHALL stage `include/hermes/hermes.h`, `include/jsi/jsi.h`,
  `lib/win32/<arch>/jsi.lib`, `lib/win32/<arch>/hermesvm.lib`, and
  `bin/win32/<arch>/hermesvm.dll` under the configured prebuilt root

#### Scenario: Upstream Intl build is unavailable
- **GIVEN** the supported Windows Hermes lane cannot build upstream Intl
  artifacts with the current Hermes revision
- **WHEN** `scripts/build-hermes-windows.ps1` runs without `-EnableIntl`
- **THEN** it SHALL build the official shared Hermes runtime with Intl disabled
- **AND** this choice SHALL remain isolated to the headless Hermes proof and
  testhost setup

### Requirement: Canonical Test Runners

The repository SHALL use platform-paired Hermes-backed managed test runners. On
macOS and Linux, `scripts/test-managed.sh` SHALL build the native Hermes
testhost and run managed test projects (the testhost library name is
`.dylib` on macOS and `.so` on Linux, resolved via `uname` at runtime). On
Windows, `scripts/test-managed.ps1` SHALL build the Windows native Hermes
testhost and run the same managed test projects. All runners SHALL pass
`EXPO_JSI_TESTHOST_LIBRARY` to managed tests.

#### Scenario: macOS / Linux test runner executes

- **GIVEN** a developer runs `scripts/test-managed.sh`
- **WHEN** the script runs on macOS or Linux
- **THEN** it SHALL deterministically discover
  `packages/*/dotnet/*.Tests/*.Tests.csproj`
- **AND** it SHALL build one native Hermes testhost, pass
  `EXPO_JSI_TESTHOST_LIBRARY` to managed tests, and run
  `Expo.ModulesCore.Generator.Tests`, `Expo.JSI.Tests`,
  `Expo.ModulesCore.Tests`, and the discovered authored-module test projects
- **AND** the testhost library name SHALL be `libexpo_jsi_testhost.dylib` on
  macOS and `libexpo_jsi_testhost.so` on Linux

#### Scenario: macOS / Linux runner selects test projects

- **GIVEN** a developer passes one or more repo-relative test project paths
  with `--project`
- **WHEN** `scripts/test-managed.sh` validates the selection
- **THEN** it SHALL reject a missing, duplicate, outside-repository, symlink,
  or non-`*.Tests.csproj` path before native setup
- **AND** it SHALL build the shared native testhost path once and run only the
  selected test projects

#### Scenario: Windows test runner executes
- **GIVEN** a Windows Hermes prebuilt exists under the configured
  `HERMES_PREBUILT_ROOT`
- **WHEN** a developer runs `scripts/test-managed.ps1`
- **THEN** it SHALL build the native Windows Hermes testhost
- **AND** it SHALL deterministically discover
  `packages/*/dotnet/*.Tests/*.Tests.csproj`
- **AND** it SHALL run `Expo.ModulesCore.Generator.Tests`, `Expo.JSI.Tests`,
  `Expo.ModulesCore.Tests`, and the discovered authored-module test projects
- **AND** it SHALL pass the built testhost DLL through
  `EXPO_JSI_TESTHOST_LIBRARY`

#### Scenario: Windows runner selects test projects

- **GIVEN** a developer passes one or more repo-relative test project paths
  with `-Project`
- **WHEN** `scripts/test-managed.ps1` validates the selection
- **THEN** it SHALL reject a missing, duplicate, outside-repository, symlink,
  or non-`*.Tests.csproj` path before native setup
- **AND** it SHALL build the shared native testhost path once and run only the
  selected test projects

### Requirement: All-Value Slots Test Switch

`scripts/test-managed.sh --all-value-slots` and `scripts/test-managed.ps1
-AllValueSlots` SHALL set the MSBuild property `ExpoModulesTestAllValueSlots` to
`true`. The project `Expo.ModulesCore.Tests` SHALL make this property visible to
the generator. With it, generated glue SHALL give each parameter the kind `Value`
without flags, and SHALL return each result as a `Value`. Each field of a record
SHALL have the kind `Value` too, in a read and in a write.

A call with a plain argument never runs the code for a `Value` argument of the
same parameter. So the suite SHALL pass in both modes, with the same JavaScript
results and errors. A test that asserts a handle count MAY expect another number
in each mode, through the constant `ALL_VALUE_SLOTS`.

A product project SHALL NOT make the property visible, so it has no effect on an
app or on an authored module package.

#### Scenario: The suite runs in both modes
- **GIVEN** a change to the call path
- **WHEN** a developer runs the test runner without the switch and with it
- **THEN** both runs SHALL pass

### Requirement: No-Batch Entries Test Switch

`scripts/test-managed.sh --no-batch-entries` and `scripts/test-managed.ps1
-NoBatchEntries` SHALL set the environment variable
`EXPO_JSI_TESTHOST_NO_BATCH_ENTRIES` to `1`. With it, `object_read_fields`,
`object_write_fields`, `array_read_numbers`, and `array_create_from_numbers` of the
testhost SHALL do nothing and give the status `EXPO_JSI_FIELDS_UNAVAILABLE`. So managed
code uses its production path for a bridge that cannot read or set several properties
or elements. The testhost SHALL also offer a control
that selects this for one runtime, so a test can compare both paths.

The suite SHALL pass with and without the switch, with the same JavaScript results
and errors. The switch is independent of the all-value slots switch, so there are
four combinations. A test that asserts a handle count or an ABI call count MAY
expect another number in each of them.

The switch SHALL be in the testhost only. The production bridge and managed code
SHALL NOT read the variable.

#### Scenario: The suite runs in each combination
- **GIVEN** a change to the call path
- **WHEN** a developer runs the test runner with each combination of the two
  switches
- **THEN** the four runs SHALL pass

### Requirement: Canonical Benchmark Runners

The repository SHALL provide platform-paired call-path benchmark runners:
`scripts/bench-managed.sh` on macOS and Linux and `scripts/bench-managed.ps1`
on Windows. Each runner SHALL build the managed projects in Release and the
native testhost with an optimized build type. It SHALL use a testhost build
directory that is separate from the test runners' directory, and SHALL pass
`EXPO_JSI_TESTHOST_LIBRARY` to the benchmark. The benchmark module SHALL go
through the generator like an authored module. The output SHALL NOT name the
machine. The benchmark project SHALL run with tiered compilation off, so every
sample runs fully optimized code. The test runners SHALL build the benchmark
project, because `Expo.ModulesCore.Tests` references it, and SHALL NOT run it.

Each runner SHALL also offer a NativeAOT lane, `--aot` in the sh script and
`-Aot` in the PowerShell script. That lane SHALL publish the benchmark program
itself as NativeAOT and run the binary against the same testhost, so both lanes
run the same cases. A case that cannot run in one lane SHALL be listed with its
reason. The NativeAOT setting SHALL belong to the benchmark project, not to a
global `PublishAot` property. The header SHALL name the code generator, `RyuJIT`
or `NativeAOT`, and a NativeAOT header SHALL say that the JIT settings do not
apply.

Before each timed sample the benchmark SHALL collect garbage in .NET and in
Hermes and wait until the testhost executor is idle, so deferred work of one
sample does not land in the next sample or in a control row. A set of samples
SHALL be noisy when its slowest sample is more than 1.20 times its median, or
when its median is more than 1.20 times its fastest sample. The benchmark SHALL
apply both checks to the managed samples and to the control samples of each
row, SHALL mark the noisy set in the table, and SHALL then exit with a
non-zero code. The warning for a row SHALL say whether the managed or the
control samples are noisy.

The header SHALL name the tiered compilation setting that is in effect and
whether the native testhost was built with optimization. An environment
variable SHALL win over the runtime config, as in the runtime. When tiered
compilation is not off, or the native testhost is not optimized, the benchmark
SHALL print a warning with the table and SHALL exit with a code of its own,
distinct from the noise code. Stdout SHALL carry only the header, the table,
the footer line `async rows use the testhost executor`, and the warning lines.

Reasons to keep these as they are:

- The benchmark needs optimized builds on both sides, and a Debug testhost
  gives numbers that mislead.
- The separate build directory exists because the test runner deletes its own
  on every run.
- With tiered compilation on, the first samples after the warm-up run
  unoptimized code until a background JIT batch completes, so the median
  depends on which sample that step lands in. One measured run reported a
  median 55% above the steady value with no noisy mark. Fully optimized code
  with no dynamic profile data is also nearer to NativeAOT than the tiered
  steady state is.
- A max over median check cannot see a step where most samples are slow, so
  the median over minimum check covers that shape.
- The environment wins over the runtime config in the runtime since .NET 9, so
  a header that read the config first could print "off" while the runtime
  tiers. The test runners build the native testhost without a build type, so a
  direct run against that library gives inflated native costs. The header and
  the warning make both visible.

#### Scenario: A developer runs the benchmark

- **GIVEN** a developer runs a benchmark runner
- **WHEN** the run completes
- **THEN** it SHALL print one row per case with time, managed bytes, handle
  counts, ABI calls, the native control, and the bridge cost

#### Scenario: A developer runs the NativeAOT lane

- **GIVEN** a developer runs a benchmark runner with its NativeAOT option
- **WHEN** the run completes
- **THEN** the header SHALL name NativeAOT
- **AND** the table SHALL have the same cases as the JIT lane

#### Scenario: A sample set is noisy

- **GIVEN** the spread of a row is above 1.20
- **WHEN** the benchmark prints its table
- **THEN** it SHALL mark the row as noisy
- **AND** it SHALL exit with a non-zero code

#### Scenario: Most samples sit on a slow level

- **GIVEN** seven samples of a row at 320 ns and three at 205 ns
- **WHEN** the benchmark checks the row
- **THEN** it SHALL mark the row as noisy, because the median is more than 1.20
  times the fastest sample
- **AND** the spread of the row SHALL NOT be the reason

#### Scenario: The control samples are noisy

- **GIVEN** the managed samples of a row are quiet and its control samples are
  noisy
- **WHEN** the benchmark prints its table
- **THEN** it SHALL mark the native value as noisy
- **AND** the warning SHALL name the control samples
- **AND** it SHALL exit with a non-zero code

#### Scenario: The settings make the medians unreliable

- **GIVEN** `DOTNET_TieredCompilation=1` is in the environment, or the native
  testhost was built without optimization
- **WHEN** the benchmark finishes
- **THEN** the header SHALL show the setting that is in effect
- **AND** the benchmark SHALL print a warning with the table
- **AND** it SHALL exit with its settings code

#### Scenario: A change breaks the benchmark project

- **GIVEN** a change makes the benchmark project fail to build
- **WHEN** a developer runs a test runner
- **THEN** the test runner SHALL fail at build

### Requirement: Headless Hermes Console Runners

The headless Hermes console proof SHALL have platform-paired runners. The
bash runner `scripts/run-hermes-console-app.sh` SHALL support macOS and
Linux hosts. HostFXR SHALL select the matching nethost pack and build the
managed app without a runtime-specific publish. NativeAOT SHALL select the
host runtime identifier and published library name per platform. The Windows
HostFXR runner SHALL be `scripts/run-hermes-console-app.ps1`.

#### Scenario: Linux console proof runs both loaders
- **GIVEN** a Linux host with a Linux Hermes prebuilt destroot
- **WHEN** a developer runs `scripts/run-hermes-console-app.sh` with
  `EXPO_JSI_DOTNET_LOADER` set to `hostfxr` or `nativeaot`
- **THEN** HostFXR SHALL build the managed console app without a runtime
  identifier and select the matching nethost pack
- **AND** NativeAOT SHALL publish the managed console app for the Linux host
  runtime identifier and load `HermesConsoleApp.so`
- **AND** the proof SHALL exercise the same registration behavior as the
  macOS console proof

#### Scenario: Windows HostFXR console proof runs
- **GIVEN** a Windows Hermes prebuilt exists under the configured
  `HERMES_PREBUILT_ROOT`
- **WHEN** a developer runs `scripts/run-hermes-console-app.ps1`
- **THEN** it SHALL build the managed console app project
- **AND** it SHALL build the native console executable through CMake
- **AND** it SHALL run the executable unless `-NoRun` is provided
- **AND** the proof SHALL exercise the same opaque C ABI and generated module
  registration behavior as the macOS console proof

### Requirement: Native Testhost

The native testhost SHALL create a Hermes runtime and expose test-only exports
used by managed tests. It lives under
`packages/expo-modules-dotnet/native/testhost` so native and managed test
linking can reference adapter-owned bridge code directly.

#### Scenario: Managed fixture creates runtime
- **GIVEN** a managed test calls `HermesRuntimeFixture.Create`
- **WHEN** the native testhost successfully creates a runtime
- **THEN** the fixture SHALL expose a managed `JavaScriptRuntime` backed by the
  native API table and runtime handle

### Requirement: Low-Level Test Ownership

`Expo.JSI.Tests` SHALL focus on low-level runtime, value, ABI, ownership,
host-function, scheduling, promise, and testhost behavior.

#### Scenario: Runtime behavior changes
- **GIVEN** a change modifies low-level wrapper or native ABI behavior
- **WHEN** tests are added or updated
- **THEN** coverage SHALL live under
  `packages/expo-modules-dotnet/managed/packages/Expo.JSI.Tests` unless the
  behavior belongs to the future module layer

### Requirement: Module-Layer Testhost Ownership

`Expo.ModulesCore.Testing` SHALL own the repo-local public Hermes runtime and
module test host used by authored module tests. It SHALL remain non-packable in
v1. `Expo.JSI.Tests` SHALL remain independent of `Expo.ModulesCore.Testing`.

#### Scenario: Authored module test uses the testhost
- **GIVEN** an authored package needs Hermes-backed generated module behavior
- **WHEN** its `.Tests` project creates an `ExpoModuleTestHost`
- **THEN** it SHALL use `Expo.ModulesCore.Testing`
- **AND** it SHALL pass its generated provider registration explicitly

#### Scenario: Low-level JSI test remains independent
- **GIVEN** `Expo.JSI.Tests` verifies low-level ABI and wrapper behavior
- **WHEN** module-layer testhost support exists
- **THEN** `Expo.JSI.Tests` SHALL retain its low-level fixture
- **AND** it SHALL NOT reference `Expo.ModulesCore.Testing`

### Requirement: Test Hosts Pass App Directories Through Without Managing Them

`ExpoModuleTestHost` SHALL offer a `Create` overload that accepts an
`AppDirectories` model and makes it observable through the runtime context inside
the existing registration callback. The existing overload SHALL stay source- and
binary-compatible and SHALL mean both directories are unconfigured.

The test host SHALL NOT create, clean, or lifetime-manage a directory. A test that
needs real files on disk owns that fixture itself.

#### Scenario: A test supplies directories
- **GIVEN** a test calls the directory-aware overload with configured values
- **WHEN** the registration callback runs
- **THEN** the runtime context SHALL return those values
- **AND** the test host SHALL NOT have created either directory

#### Scenario: The existing overload keeps working
- **GIVEN** an existing test calls the current `Create` overload
- **WHEN** it reads either directory accessor
- **THEN** it SHALL observe the unconfigured state
- **AND** the existing overload's signature SHALL be unchanged

### Requirement: Module Test Ownership

Framework module behavior SHALL live in `Expo.ModulesCore.Tests`; behavior
specific to an authored module SHALL live in that package's `.Tests` project.

#### Scenario: Module behavior is tested
- **GIVEN** a test proves generated binding, codec, registry, lifecycle, event,
  callback, or shared-object behavior independent of one authored package
- **WHEN** the behavior is above low-level `Expo.JSI`
- **THEN** coverage SHALL live under
  `packages/expo-modules-dotnet/managed/packages/Expo.ModulesCore.Tests`

#### Scenario: Authored module behavior is tested
- **GIVEN** a test proves behavior defined by one authored module package
- **WHEN** the test is added
- **THEN** coverage SHALL live in that package's `.Tests` project

### Requirement: Deterministic Runtime Queue Controls

The Hermes testhost SHALL expose test-only pause/resume, queue-observation,
drop-next, drop-queued, bridge-handle-release, and connector-destruction
controls. These controls SHALL use condition-variable barriers rather than
sleeps or polling so lifetime tests can force release-versus-teardown
orderings. The testhost counters SHALL
report ArrayBuffer release and abandonment separately from generic collection
metrics. They SHALL also report owned value handles swept at preparation, owned
value handles abandoned, and owned value handles still tracked.

The testhost SHALL also expose a registration gate. It SHALL pause the next
registration of a long-lived entry, which is an ArrayBuffer, a weak-object, or
a Promise entry, after the handle check of its ABI call. A call that starts
after the collection closes stops at that check, so only the gate can test a
registration that the collection refuses. The gate SHALL NOT be compiled into
apps.

The connector-destruction control SHALL destroy only the connector. The counters
and the API table SHALL stay alive, so a task call that is still running can
return. The testhost SHALL also expose a gate that pauses one task call after it
took the executor and before it uses it. The time between these two steps is too
short for a test that only repeats the teardown, so the gate and the control
together prove that the call keeps the executor alive. The gate SHALL NOT be
compiled into apps.

A wait for a queued task or for a call at a gate SHALL end with an error after a
limit, so a call that fails too early fails its test instead of blocking the run.

The testhost SHALL also create a runtime whose bridge handle uses the React
Native connector. The connector compiles against a stub
`ReactCommon/CallInvoker.h` that lives in the testhost, and no other automated
test compiles it. A fake call invoker SHALL act as React Native does: it runs
synchronous work on the calling thread while the runtime thread waits, and it
catches an exception that leaves a callable, counts one fatal error, and returns
normally. When the queue drops synchronous work, the fake call returns, as
React Native does when its scheduler is already gone.
The queue controls SHALL act on the queue behind the fake call invoker.
The connector controls SHALL act on the React Native connector.

A stop control SHALL make the fake host act as React Native does after it stops
its JavaScript queue: it drops new work without an answer. An asynchronous call
returns, and a synchronous call blocks until the testhost is released. The
testhost SHALL count the synchronous calls that reach the fake host.

A gate SHALL pause one asynchronous call at the start of the fake call invoker.
The release of a long-lived entry holds the lock of the runtime state during that
call, so only this gate can prove that the end of a record waits for a release
that still uses the connector.

An end control SHALL end the record of a React Native runtime with the shared
teardown function of the adapters, a managed context, and a teardown function
from the test. After it, the testhost SHALL hold no runtime handle and no React
Native connector, and the control that invalidates the connector SHALL destroy
the runtime, as React Native does next.

#### Scenario: A queued release is dropped
- **GIVEN** the executor is paused and a release task is observed in its queue
- **WHEN** the test drops that task without invoking it
- **THEN** the copied callable SHALL be destroyed and its captured lifetime
  token SHALL remain safe
- **AND** the next valid runtime access SHALL drain deferred release work once

#### Scenario: The bridge handle is released before queued work runs
- **GIVEN** a queued callable retains only runtime-state tombstone ownership
- **WHEN** the test releases the bridge handle before resuming the executor
- **THEN** invocation or destruction of the callable SHALL abandon stale JSI
  payloads without dereferencing the connector or runtime

#### Scenario: The collection closes while a registration waits
- **GIVEN** an ArrayBuffer retain or a weak-object creation waits at the
  registration gate
- **WHEN** the test invalidates the runtime state and then opens the gate
- **THEN** the call SHALL return an error
- **AND** the counters SHALL report zero remaining long-lived entries

#### Scenario: The connector is destroyed while a task call waits
- **GIVEN** a task call waits at the gate between taking and using the executor
- **WHEN** the test tears the runtime down, destroys only the connector, and
  then opens the gate
- **THEN** the call SHALL return without use of freed memory
- **AND** the counters SHALL report one released task context for each scheduled
  or synchronous task

#### Scenario: The record ends while a release uses the connector
- **GIVEN** the release of a weak-object entry waits at the gate of the fake call
  invoker, and another thread already invalidated the runtime state
- **WHEN** the test ends the record of the React Native runtime
- **THEN** the end SHALL NOT return before the test opens the gate
- **AND** after that the release, the invalidation, and the end SHALL all return

#### Scenario: The React Native host drops or refuses synchronous work
- **GIVEN** a synchronous task call waits in the queue of the fake React Native
  host
- **WHEN** the test drops the work, or invalidates or destroys the React Native
  connector before the work runs
- **THEN** the call SHALL return an error and SHALL release its task context once
- **AND** the fake host SHALL report zero fatal errors

#### Scenario: The React Native record ends after the queue stopped
- **GIVEN** a React Native runtime whose fake host stopped its queue
- **WHEN** the test ends the record
- **THEN** the end SHALL return, and the count of synchronous calls SHALL NOT
  change
- **AND** the managed teardown SHALL run once

#### Scenario: Fixture disposal models abrupt scheduler shutdown
- **GIVEN** an active runtime callback and queued managed work
- **WHEN** the testhost fixture releases its runtime
- **THEN** it SHALL invalidate the bridge handle and stop the executor without
  waiting for a JSI-safe sweep
- **AND** queued work SHALL fault or release its task context without running
- **AND** tests that require a JSI-safe long-lived-object sweep SHALL call the
  explicit prepare-for-invalidation control before connector invalidation

#### Scenario: Test proves owned value teardown
- **GIVEN** a test holds an owned wrapper over a non-primitive value
- **WHEN** it runs `prepare -> invalidate -> release runtime handle` and then
  disposes the wrapper
- **THEN** the counters SHALL report one swept value, zero abandoned values, and
  zero tracked values
- **AND** with bare invalidation instead of preparation, they SHALL report zero
  swept values and one abandoned value

#### Scenario: Test evaluates a script after it released the bridge handle
- **GIVEN** a test released the bridge runtime handle
- **WHEN** it asks the testhost to evaluate a script
- **THEN** the testhost SHALL return an error result
- **AND** it SHALL NOT crash the test process, because a crash hides the
  results of every other test in the run

### Requirement: Deterministic Garbage Collection And Weak Counters

The testhost SHALL expose a synchronous test-only Hermes garbage-collection
control that runs on its runtime executor. Its counters SHALL report weak
object releases and abandonments separately, together with the number of
remaining long-lived entries.

#### Scenario: Test collects a weak referent
- **GIVEN** no JavaScript or managed strong reference keeps a weak referent
  alive
- **WHEN** a test requests collection and waits for the executor to become
  idle
- **THEN** locking the weak reference SHALL report no object without relying
  on elapsed time

#### Scenario: Test proves prepared teardown
- **GIVEN** long-lived weak work is pending
- **WHEN** a test needs the JSI-safe teardown proof
- **THEN** it SHALL use `prepare -> invalidate -> managed teardown`, which is
  the order of a host that controls its runtime thread
- **AND** assert zero remaining entries after release or abandonment
- **AND** it SHALL prove the order of the React Native adapters with the end
  control, not with bare invalidation

### Requirement: Value Handle Creation Counters

The testhost counters SHALL report owned value handles created linked, owned
value handles created unlinked, and borrowed value handles created. They SHALL
count each value handle at the point where the counted API table, or the
testhost's own script evaluation, returns it to managed code. A handle is
linked when the bridge links it into the per-runtime owned-value list, which it
does for every owned handle that does not hold undefined, null, a boolean, or a
number. Three borrowed handles that the bridge creates inside its own trampolines
SHALL NOT be counted, because the counted API table does not see them: the
`this` handle of a host-function call, the handle in each `VALUE` slot of its
arguments, and the value handle that the host-object property setter passes to
managed code. The benchmark documentation SHALL state them. Every entry of the counted API table that returns a value
handle SHALL be counted, including a handle that a result struct other than a
value result carries, such as the weak-object lock result.

Reason to keep next to the requirement: counting in the testhost table keeps
the production bridge free of diagnostics. Counting in the bridge looks more
complete, but it adds test-only code to production for handles whose number
follows from the call. The classification in the testhost mirrors the bridge, so a test compares
the linked counter with the tracked-owned-values counter, while an object, a
string, and a number are held, to catch drift in any part of the rule.

#### Scenario: A record decode creates a known number of handles

- **GIVEN** a generated function takes a record with 12 fields
- **WHEN** one call decodes the record
- **THEN** the counters SHALL report an exact, asserted number of handles of
  each kind
- **AND** a record with one more number field SHALL create one more owned handle only
  when a test switch makes each field a handle

#### Scenario: Created handles match released values

- **GIVEN** a call has completed
- **WHEN** a test compares the counters
- **THEN** owned handles created SHALL equal values released, plus the handle
  that native frees without `release_value`

#### Scenario: The linked count matches the tracked count

- **GIVEN** a test holds an object, a string, and a number
- **WHEN** it reads the counters
- **THEN** the linked counter SHALL be 2 and equal the tracked-owned-values
  change, and the unlinked counter SHALL be 1

#### Scenario: A weak-object lock is counted

- **GIVEN** a test locks a weak reference whose object is alive
- **WHEN** it reads the counters
- **THEN** the linked counter SHALL be 1

### Requirement: External Memory Pressure Observation

The testhost counters SHALL report the number of calls to the
`object_set_external_memory_pressure` entry of the counted API table and the
amount of the last call. The count SHALL be taken in the testhost table, not in
the bridge, for the reason given in
`### Requirement: Value Handle Creation Counters`. Resetting the counters SHALL
clear both values. The testhost SHALL also expose a synchronous test-only
control that runs on its runtime executor and returns the external byte count
that Hermes reports in its heap information. The control SHALL return a
structured error when Hermes does not report the value.

Reason to keep next to the requirement: Hermes reports the sum of all external
memory in the runtime, including array buffer storage and external strings. An
exact check therefore needs collection and an idle executor before the first
read, no JavaScript between the two reads, and an object that stays strongly
reachable until the second read. Module-layer tests run JavaScript between the
reads, so they assert through the call counter only; the JSI-layer tests prove
that the entry reaches Hermes.

#### Scenario: A test counts reports

- **GIVEN** a test has reset the counters
- **WHEN** managed code reports amount `4096` for one object
- **THEN** the call counter SHALL be 1 and the last amount SHALL be `4096`

#### Scenario: A test proves the amount reaches Hermes

- **GIVEN** a test has requested collection, waited for the executor to become
  idle, and then read the external byte count as `B`
- **WHEN** managed code reports an accepted amount `N` for one strongly
  reachable object, with no JavaScript run and no other ABI call in between
- **THEN** the next read SHALL be `B + N`

#### Scenario: A test proves collection removes the amount

- **GIVEN** a test read the baseline `B` under the same preconditions, then
  reported an accepted amount for one object, and then dropped every strong
  reference to it
- **WHEN** the test requests collection and waits for the executor to become
  idle
- **THEN** the external byte count SHALL be `B`

### Requirement: Runtime Access Counters

The testhost counters SHALL report how many times the runtime state took its
locks to give an access, to check the release of an owned value, or to drain the
pending releases. They SHALL also report how many pending releases those drains
looked at. The bridge counts both, because a test must see a callback that opens
no access frame: such a callback works, but it takes locks. The lock of the
owned-value lists SHALL NOT be counted.

The testhost SHALL offer a hook that runs before and after each read of a value
from a value handle, so a test can end the runtime at a chosen read. The hook
SHALL NOT be compiled into apps.

A worker thread can call an entry after the test released its runtime, also while
the process exits. So the testhost SHALL NOT free the API table of a runtime, and
SHALL NOT destroy the lock and the map that its counting entries use.

#### Scenario: A callback opens no access frame

- **GIVEN** a callback site of the bridge that enters managed code without an
  access frame
- **WHEN** the runtime access tests run
- **THEN** the lock count of that callback SHALL be above zero, and the test
  SHALL fail

#### Scenario: The runtime ends at each read of an entry

- **GIVEN** an entry that reads owned value handles
- **WHEN** a test ends the runtime at each of its reads in turn
- **THEN** the entry SHALL succeed, or fail with an error that says that the
  runtime ended

### Requirement: Property Name Counters

The testhost counters SHALL report how many property names the bridge made and
destroyed for the record schemas of a runtime, and how many name tables it released
and abandoned. The testhost SHALL offer a control that destroys a runtime state with
abandoned names and reports if the names are still intact, because a test cannot see
that from JavaScript.

#### Scenario: A runtime ends with names
- **GIVEN** a runtime that read a record with two fields
- **WHEN** the runtime ends on the JavaScript thread while JSI is valid
- **THEN** the counters SHALL report two destroyed names and one released table
- **AND** after the end of a React Native runtime without JSI they SHALL report no
  destroyed name and one abandoned table

### Requirement: ABI Call Counter

The testhost SHALL report how many times managed code called an entry of the API
table while counting was on. It SHALL offer a test-only export that turns the
counting on and off for one runtime while that runtime is idle, and resetting the
counters SHALL clear the count. The counter SHALL cover every entry of
`expo_jsi_api`, and the testhost SHALL fail to compile when an entry is missing.
While counting is off, the entries that managed code calls through the live table
SHALL be the ones without the counting wrapper. An entry that managed code calls
through its own copy of the table MAY keep a wrapper that counts only while
counting is on. The benchmark SHALL turn counting on only for its count passes,
never for a timed sample. The production bridge SHALL NOT count calls.

Reason to keep next to the requirement: a change to the call path is often a
change of the number of ABI calls, and the time alone does not show it. One
typed wrapper per entry is needed, which C++ templates generate and managed code
cannot without a hand-written function per signature.

#### Scenario: A record argument is counted

- **GIVEN** a benchmark case passes a record with four fields
- **WHEN** the benchmark counts it
- **THEN** its ABI call count SHALL be one above the count of a call with no
  argument when one entry reads all fields
- **AND** it SHALL be at least four above with the no-batch entries switch

### Requirement: Native Benchmark Controls

The testhost SHALL expose a test-only export that installs native-only control
functions, one per benchmark shape and direction. A control SHALL do the same
traversal or construction in C++ through JSI, SHALL create no value handle, and
SHALL NOT call managed code. A control SHALL build the same kind of value as
the managed return, for example a native-backed `ArrayBuffer` and not one
allocated by the JavaScript constructor, and SHALL use constant property names
where the generated code uses constant names.

Reason to keep next to the requirement: without the control, the numbers show
whether a shape is slow but not how much of the time the bridge adds, so they
cannot choose between fixes. A control that does extra or different work moves
the error into the bridge column, where nobody can see it.

#### Scenario: A control runs next to a managed case

- **GIVEN** a benchmark case has a control
- **WHEN** the benchmark measures both
- **THEN** the control SHALL leave the handle counters at zero
- **AND** the table SHALL show the control time and the difference as the
  bridge cost
