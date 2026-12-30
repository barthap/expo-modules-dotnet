# Call-Path Benchmark

This page describes the benchmark for calls between JavaScript and C#. It lists
what each column means, what the numbers do and do not represent, and one
results snapshot.

The benchmark prints, for each call shape, the time per call, the managed bytes
per call, the native value handles per call, and the ABI calls per call. It runs
on the .NET JIT, or as a NativeAOT build like a shipped app. A native-only control row for
each shape shows how much of the time the bridge adds. A change to the call path
pastes the table before and after the change.

The requirements are in `### Requirement: Canonical Benchmark Runners`,
`### Requirement: Value Handle Creation Counters`,
`### Requirement: ABI Call Counter`, and
`### Requirement: Native Benchmark Controls` (`hermes-testhost.md`).

## How To Run

| Platform | .NET JIT (RyuJIT) | NativeAOT |
| --- | --- | --- |
| macOS, Linux | `scripts/bench-managed.sh` | `scripts/bench-managed.sh --aot` |
| Windows | `scripts\bench-managed.ps1` | `scripts\bench-managed.ps1 -Aot` |

Each script builds the managed projects in Release and the native testhost with
an optimized build type. It then runs `Expo.ModulesCore.Benchmarks` against that
testhost. The Hermes prebuilt must exist first, as for the test runners. The
NativeAOT lane publishes the same program to `build/benchmark-aot` (Windows:
`build\benchmark-aot-windows`) and runs that binary, so both lanes run the same
cases. Every case runs in both lanes. `--aot` comes before `--`.

The testhost build directory is `build/jsi-testhost-bench` (Windows:
`build\jsi-testhost-bench-windows`). It is not the directory the test runners
use, and no script deletes it, so later runs build incrementally.

Stdout carries only the header, the table, the footer line
`async rows use the testhost executor`, and the warning lines. Progress and
build output go to stderr in the sh script and to the host in the PowerShell
script. Arguments after `--` go to the benchmark:

```sh
scripts/bench-managed.sh -- --filter "record"
```

`--filter <regex>` runs only the cases whose text matches. The text is
`<name> (<direction>)` for a case with a direction, and `<name>` for a case
without one. The match ignores case. Run `scripts/bench-managed.sh --help` for
the full usage.

| Exit code | Meaning |
| --- | --- |
| 0 | Success |
| 1 | At least one set of samples is noisy. The table is still printed. The scripts also use 1 when the Hermes prebuilt is missing |
| 2 | `--filter` matches no case |
| 3 | A case failed verification or threw |
| 4 | Tiered compilation is not off, or the native testhost is not optimized. The table is still printed |
| 64 | Unknown argument or invalid regex. The scripts also use 64 for an unknown argument before the benchmark arguments |
| 70 | A script build step failed |

Code 4 wins over code 1, because a table that is not steady state says nothing
about noise. A direct run of the benchmark project can hit code 4: the test
runners build the native testhost without a build type, so a run against that
library prints `native testhost: not optimized`. The PowerShell script cannot
tell `-- --filter x` from `--filter x`, because PowerShell consumes the first
`--` itself. It accepts both and rejects a leading argument that does not start
with `--`.

Even with tiered compilation off, a run can show one random slow sample in a row
with no link to the JIT or to garbage collection. The runner then marks the row
as noisy and exits with 1. Run the benchmark again on a quiet machine.

## The Header

| Line | Meaning |
| --- | --- |
| configuration | The build configuration of the benchmark project |
| runtime, jit | The .NET runtime, and `RyuJIT (dynamic code compiled)` or `NativeAOT (no JIT)` |
| tiered compilation, tiered PGO, quick JIT for loops | The setting that is in effect, and where it came from. A NativeAOT build prints `not applicable (NativeAOT)` |
| native testhost | `optimized` when the library was built with `NDEBUG`, otherwise `not optimized` |
| platform, logical processors, hermes ref | The machine class and the Hermes revision |

An environment variable (`DOTNET_`, then `COMPlus_`) wins over the runtime
config, as it does in the runtime since .NET 9. The line then ends in
`(environment)`. A value from the runtime config ends in `(runtime config)`.
With neither, the line says `runtime default` and does not say what that default
is.

The signal is `NDEBUG`, which the default Release flags of CMake define. It was
observed on macOS with clang and on Windows with MSVC: the Release testhost of
the scripts prints `optimized`.

## How To Read The Columns

| Column | Meaning |
| --- | --- |
| case | The call shape |
| direction | `argument`, `return`, or `round trip` |
| median ns/call | Median time per call over 10 samples |
| min ns/call | Fastest sample |
| spread | Slowest sample divided by the median. A row also counts as noisy when its median is above 1.20 times its fastest sample |
| bytes/call | Managed bytes allocated per call, including the allocations of the module method itself |
| owned linked | Owned handles created per call and linked into the runtime's owned-value list |
| owned unlinked | Owned handles created per call and not linked |
| borrowed | Borrowed handles that ABI table entries created per call |
| abi calls | Calls from managed code into ABI table entries per call |
| native ns/call | Median time of the native-only control |
| bridge ns/call | Median time minus native ns/call |

Details for each column:

- Each case compiles one JavaScript driver function, `function (n) { ...; for
  (let i = 0; i < n; i++) { <call>; } }`. The runner raises `n` until one sample
  takes about 50 ms. It then runs one warm-up and 10 timed samples.
- Median and minimum are nanoseconds per call. Time rows include the driver
  loop. The first row of the table, the empty driver loop, shows that cost. No
  row subtracts it.
- A set of samples is noisy when its slowest sample is above 1.20 times its
  median, or when its median is above 1.20 times its fastest sample. The second
  check sees a run where most samples sit on a slow level, which the first check
  misses. The table marks noisy managed samples with `(noisy)` after the spread
  and noisy control samples with `(noisy)` after the native ns/call value. The
  benchmark prints one warning per noisy set, says whether it is the managed or
  the control samples, and exits with code 1.
- Before each timed sample the runner collects garbage in .NET, waits until the
  testhost executor is idle, collects garbage in Hermes, and waits again. Work
  that one sample defers does not land in the next sample or in a control.
- bytes/call is the change of `GC.GetTotalAllocatedBytes(precise: true)` over
  one sample, divided by `n`. The counter is process-wide because host
  functions run on the testhost executor thread. The runner also measures a pass
  with `n = 0` and subtracts it, which removes the allocations of the harness
  call itself.
- The three handle columns come from a separate pass of exactly 1,000 calls.
  The runner resets the testhost counters before the pass and divides the
  counter values by 1,000. It subtracts the same counters of an `n = 0` pass,
  which removes the handle that the harness call creates. These numbers are
  exact, and the separate pass keeps the 32-bit counters far from overflow.
- The abi calls column comes from the same pass as the handle columns. During
  that pass the testhost swaps the entries of its API table for counting
  wrappers. The five `mutable_buffer_*` entries that managed code calls through
  its own copy of the table have a wrapper for the whole run, which counts only
  during that pass. Calls from native code into managed code, and calls of
  release callbacks that a result carries, are not ABI table calls.
- Owned handles are linked when they hold a value that is not undefined, null, a
  boolean, or a number. The split matters because the cost of linking is
  separate from the cost of allocating a handle.
- native ns/call is the same shape done by a plain JSI host function in C++. An
  argument control reads every leaf of its argument. A return control builds the
  same kind of value that the managed case returns, for example an `ArrayBuffer`
  over native memory and not one that the JavaScript constructor allocates. A
  control uses constant property names where the generated code does, and builds
  names at run time where the module method does. A control creates no value
  handle and does not call managed code. bridge ns/call is the median minus this
  value, and both include the driver loop.
- bytes/call and the time of a return row include the work of the module method
  itself, for example the array that the method allocates. Not all of that is
  bridge cost.
- The `Uint8Array` argument row includes the managed check that the value is a
  `Uint8Array` (`Uint8ArrayCodec`), which the control does not run. That check
  counts as bridge cost.
- The two free-form argument rows use the same input as the `takeDictionary` and
  `takeNumbers` controls. The dictionary row adds four JavaScript calls per
  object (`Array.isArray`, `ArrayBuffer.isView`, `Object.prototype.toString`,
  `Object.keys`) and one property read per key. The list row adds one
  `Array.isArray` call, one `Array.prototype.slice` call that copies the array,
  and one indexed read per element of the copy.
- The empty driver loop row has no control, and its handle and abi calls columns
  show `-`. The async row has no control.

## What The Numbers Represent

- A sync case runs fully on the runtime thread. The driver loop calls the host
  function, the bridge calls managed code, and the result returns. The testhost
  executor runs only the call that starts each sample. No sync call goes through
  it. The bridge code under test is the same code that a
  React Native app links.
- An async case goes through the runtime scheduler and the testhost executor,
  not through a React Native `CallInvoker`. The table marks it `testhost
  executor`. The row compares one bridge revision with another. It does not
  predict latency in an app. It also includes the driver's own promise
  bookkeeping, because the driver awaits every promise of a sample.
- Apps ship NativeAOT code, so judge a call-path change on the NativeAOT lane.
  The NativeAOT build uses the default ILC settings, as the autolinking build of
  an app does. It is an executable and not the shared library of an app.
- In the JIT lane, tiered compilation is off for the benchmark project, so the repo's own assemblies are compiled one
  time at full optimization. With tiering on, the first samples after the
  warm-up run unoptimized code until a background compile batch completes. The
  median then depends on which sample that step lands in, and one measured run
  reported a median 55% above the steady value with no noisy mark. Fully
  optimized code with no dynamic profile data is also nearer to NativeAOT than
  the tiered steady state is. The setting is in the project file, so it holds
  for both scripts and for a direct run.
- One caveat about tiering. Whether the runtime uses precompiled (ReadyToRun)
  framework code as it is when tiering is off was not measured, and the .NET
  documentation does not state it directly. If it does, framework code keeps its
  precompiled quality, while the repo's own assemblies are compiled at full
  optimization.
- The CPU is a desktop CPU, not a phone CPU.
- The driver is JavaScript evaluated from source, not precompiled bytecode. The
  empty driver loop row shows its cost.

## The Union Rows

Each `union:` row is an argument row that follows a `parameter:` row. The
`parameter:` row takes the same value with a plain parameter type, so the
difference between the two rows is the cost of the union. The `list of 100,
same-kind cases` row is the exception: its value alternates whole and fractional
numbers, and the plain row takes whole numbers, so the two rows differ in value
as well. Both rows of a pair
share one native control, which reads the same leaves and does not pick a case.
The shared control means the case selection is part of the bridge cost.

| Union row | Cases | Value | Plain row |
| --- | --- | --- | --- |
| first case, int before double | `int`, `double` | `7` | `parameter: int` |
| later case, double after int | `int`, `double` | `7.5` | `parameter: double` |
| record picked by fields, second of two | two records | `{ width, height }` | `parameter: record, 2 fields` |
| string refused by Uri case, taken by string case | `Uri`, `string` | a 16-character string | `parameter: string, 16 characters` |
| list case next to record case, 100 numbers | list, record | a list of 100 numbers | `parameter: list, 100 numbers` |
| list of 100, same-kind cases | `int`, `double` | 100 numbers, alternating whole and fractional | `parameter: list, 100 numbers` |
| TypedArray case before a record case, record argument | `TypedArray`, record | `{ a, b, c, d }` | `parameter: record, 4 fields` |
| list case before a record case, record argument | list, record | `{ a, b, c, d }` | `parameter: record, 4 fields` |

The module methods of the union rows report the number of the case that
decoded, counted from 1, and a checksum of its payload. A row that picks another
case does not verify. The TypedArray row and the list row that refuses a record
report the count and checksum of the record, like their plain row, so a result
of the first case does not verify there either.

## The Variadic Rows

A `variadic:` row calls a host function that `JavaScriptRuntime.CreateHostFunction`
made without a signature. Each argument arrives as a value handle, and the result
is a `JavaScriptValue`. Generated functions do not use this form. The `none read`
row passes 8 numbers to a callback that reads no argument. It shows the cost of
the handles alone, because the bridge makes them before the callback runs.

## The Uncounted Handles

Three borrowed handles that the bridge creates inside its own trampolines appear
in no handle column. The testhost counting table does not see them:

- The `this` handle of a host-function call. Every function row creates one. It is
  on the stack of the call.
- The handle of each argument that arrives as a value. A record, a list, and each
  argument of a function without a signature arrive that way. The handles are on
  the stack of the call, or in one heap block for more than 8 arguments.
- The value handle that the host-object property setter passes to managed code.
  No benchmark row writes a host-object property.

Counting them needs a change in the production bridge, and the testhost counters
exist so that the bridge stays free of diagnostics. The `borrowed` column is 0 in
each row, because no generated function reads an argument through an ABI entry
that makes a borrowed handle. The host-object getter and the class and
constructor trampolines create no handle of their own: a getter returns a handle
that managed code made through the counted table.

## Results Snapshot

Each header and table below comes from one clean run: the first from
`scripts/bench-managed.sh --aot`, the second from `scripts/bench-managed.sh`.
Another machine gives other numbers.

### NativeAOT

```
call-path benchmark
configuration: Release
runtime: .NET 10.0.5
jit: NativeAOT (no JIT)
tiered compilation: not applicable (NativeAOT)
tiered PGO: not applicable (NativeAOT)
quick JIT for loops: not applicable (NativeAOT)
native testhost: optimized
platform: osx-arm64
logical processors: 12
hermes ref: 3477757eb2475555cf8d8df24bfb1deb0613880d

| case | direction | median ns/call | min ns/call | spread | bytes/call | owned linked | owned unlinked | borrowed | abi calls | native ns/call | bridge ns/call |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| JS: empty driver loop | - | 6.7 | 6.7 | 1.01 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 61.4 | 61.0 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 21.8 | 39.6 |
| function: two doubles, double result | round trip | 80.4 | 79.5 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 33.4 | 46.9 |
| function: async, no arguments (testhost executor) | - | 14435.1 | 12526.2 | 1.05 | 1000.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 69.9 | 69.4 | 1.04 | 0.0 | 0 | 0 | 0 | 0 | 25.7 | 44.2 |
| primitive: int | round trip | 73.5 | 72.4 | 1.05 | 0.0 | 0 | 0 | 0 | 0 | 26.6 | 46.9 |
| primitive: double | round trip | 72.4 | 71.8 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 26.3 | 46.1 |
| variadic: no arguments | - | 91.5 | 90.7 | 1.04 | 48.0 | 0 | 1 | 0 | 1 | 21.8 | 69.7 |
| variadic: two doubles, double result | round trip | 140.9 | 140.5 | 1.00 | 48.0 | 0 | 1 | 0 | 3 | 33.1 | 107.9 |
| variadic: eight doubles, double result | round trip | 286.6 | 284.0 | 1.01 | 48.0 | 0 | 1 | 0 | 9 | 65.9 | 220.7 |
| variadic: eight doubles, none read | argument | 138.6 | 136.3 | 1.01 | 48.0 | 0 | 1 | 0 | 1 | 21.9 | 116.8 |
| string: 16 characters | argument | 102.6 | 101.5 | 1.01 | 56.0 | 0 | 0 | 0 | 0 | 39.3 | 63.2 |
| string: 16 characters | return | 108.1 | 106.5 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 33.0 | 75.1 |
| record: 4 fields | argument | 675.0 | 665.7 | 1.02 | 176.0 | 1 | 4 | 0 | 18 | 139.7 | 535.3 |
| record: 4 fields | return | 729.2 | 722.3 | 1.05 | 464.0 | 2 | 4 | 0 | 15 | 274.6 | 454.5 |
| record: 12 fields | argument | 2312.5 | 2234.9 | 1.03 | 688.0 | 7 | 6 | 0 | 50 | 547.9 | 1764.5 |
| record: 12 fields | return | 2248.2 | 2231.4 | 1.07 | 1360.0 | 8 | 6 | 0 | 39 | 1025.8 | 1222.5 |
| record: nested, 48 values | argument | 9288.1 | 9245.2 | 1.02 | 2928.0 | 33 | 24 | 0 | 214 | 2104.8 | 7183.3 |
| record: nested, 48 values | return | 9250.3 | 9205.1 | 1.02 | 5712.0 | 34 | 24 | 0 | 167 | 4086.8 | 5163.5 |
| dictionary: 4 numbers | argument | 1203.0 | 1197.1 | 1.02 | 808.0 | 1 | 4 | 0 | 15 | 308.3 | 894.8 |
| dictionary: 4 numbers | return | 893.2 | 890.9 | 1.04 | 928.0 | 2 | 4 | 0 | 15 | 365.5 | 527.8 |
| dictionary: 12 numbers | argument | 2751.5 | 2732.1 | 1.01 | 1912.0 | 1 | 12 | 0 | 39 | 794.8 | 1956.7 |
| dictionary: 12 numbers | return | 2254.3 | 2247.9 | 1.04 | 2104.0 | 2 | 12 | 0 | 39 | 1149.4 | 1104.9 |
| array: 100 numbers | argument | 8422.2 | 8273.1 | 1.05 | 824.0 | 1 | 100 | 0 | 303 | 709.7 | 7712.5 |
| array: 100 numbers | return | 10271.0 | 10254.9 | 1.02 | 5720.0 | 2 | 100 | 0 | 303 | 2593.3 | 7677.7 |
| array: 1,000 numbers | argument | 83285.1 | 82073.8 | 1.01 | 8024.0 | 1 | 1000 | 0 | 3003 | 6735.3 | 76549.8 |
| array: 1,000 numbers | return | 102215.5 | 100831.8 | 1.02 | 56120.0 | 2 | 1000 | 0 | 3003 | 25488.1 | 76727.3 |
| array: 100 strings | argument | 14630.6 | 14491.2 | 1.04 | 4024.0 | 101 | 0 | 0 | 303 | 1670.7 | 12959.9 |
| array: 100 strings | return | 16815.6 | 16413.9 | 1.03 | 12120.0 | 102 | 0 | 0 | 303 | 5268.1 | 11547.5 |
| array: 100 records, 4 fields | argument | 68558.9 | 66804.4 | 1.02 | 18424.0 | 201 | 400 | 0 | 2003 | 11341.8 | 57217.1 |
| array: 100 records, 4 fields | return | 71426.3 | 70633.1 | 1.04 | 47320.0 | 202 | 400 | 0 | 1703 | 26458.6 | 44967.7 |
| array: 100 mixed values | argument | 13042.8 | 12968.0 | 1.05 | 4280.0 | 34 | 67 | 0 | 403 | 1137.7 | 11905.1 |
| array: 100 mixed values | return | 13447.8 | 13408.8 | 1.05 | 10232.0 | 35 | 67 | 0 | 303 | 3667.0 | 9780.8 |
| binary: ArrayBuffer, 1,024 bytes | argument | 205.2 | 202.5 | 1.03 | 568.0 | 0 | 0 | 0 | 4 | 36.9 | 168.3 |
| binary: ArrayBuffer, 1,024 bytes | return | 279.6 | 273.9 | 1.02 | 120.0 | 1 | 0 | 0 | 3 | 149.9 | 129.7 |
| binary: Uint8Array, 1,024 bytes | argument | 1213.4 | 1183.1 | 1.05 | 1040.0 | 5 | 3 | 0 | 28 | 189.2 | 1024.2 |
| binary: Uint8Array, 1,024 bytes | return | 1086.8 | 1084.2 | 1.00 | 808.0 | 6 | 4 | 0 | 22 | 242.3 | 844.5 |
| binary: Float32Array, 1,024 bytes | argument | 1221.4 | 1183.5 | 1.01 | 1040.0 | 5 | 3 | 0 | 28 | 198.1 | 1023.3 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1807.3 | 1802.1 | 1.01 | 1584.0 | 9 | 5 | 0 | 44 | 193.3 | 1614.0 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4472.8 | 4436.9 | 1.02 | 4032.0 | 27 | 14 | 0 | 116 | 191.9 | 4280.9 |
| free-form: dictionary, 20 numbers | argument | 10214.6 | 10152.7 | 1.07 | 7216.0 | 49 | 22 | 0 | 223 | 1273.3 | 8941.3 |
| free-form: list, 100 numbers | argument | 13756.3 | 13710.4 | 1.03 | 10096.0 | 26 | 101 | 0 | 471 | 709.6 | 13046.6 |
| parameter: int | argument | 71.8 | 71.3 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.4 | 44.4 |
| union: first case, int before double | argument | 125.0 | 124.5 | 1.01 | 24.0 | 0 | 0 | 0 | 3 | 27.4 | 97.5 |
| parameter: double | argument | 70.9 | 70.8 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.4 | 43.5 |
| union: later case, double after int | argument | 126.3 | 125.8 | 1.01 | 24.0 | 0 | 0 | 0 | 3 | 27.4 | 98.9 |
| parameter: record, 2 fields | argument | 457.8 | 449.8 | 1.03 | 96.0 | 1 | 2 | 0 | 10 | 105.1 | 352.7 |
| union: record picked by fields, second of two | argument | 687.2 | 683.4 | 1.05 | 152.0 | 2 | 3 | 0 | 16 | 102.2 | 585.0 |
| parameter: string, 16 characters | argument | 101.2 | 100.8 | 1.01 | 56.0 | 0 | 0 | 0 | 0 | 38.2 | 62.9 |
| union: string refused by Uri case, taken by string case | argument | 244.4 | 242.0 | 1.05 | 136.0 | 0 | 0 | 0 | 3 | 37.5 | 206.9 |
| parameter: list, 100 numbers | argument | 8387.8 | 8247.7 | 1.02 | 824.0 | 1 | 100 | 0 | 303 | 709.2 | 7678.6 |
| union: list case next to record case, 100 numbers | argument | 8645.4 | 8623.6 | 1.02 | 1120.0 | 3 | 101 | 0 | 312 | 708.7 | 7936.7 |
| union: list of 100, same-kind cases | argument | 12168.5 | 12077.9 | 1.01 | 3224.0 | 1 | 100 | 0 | 503 | 709.7 | 11458.8 |
| parameter: record, 4 fields | argument | 664.7 | 662.8 | 1.07 | 176.0 | 1 | 4 | 0 | 18 | 135.2 | 529.5 |
| union: TypedArray case before a record case, record argument | argument | 1088.5 | 1077.0 | 1.03 | 520.0 | 4 | 5 | 0 | 29 | 134.3 | 954.1 |
| union: list case before a record case, record argument | argument | 1030.2 | 1012.5 | 1.02 | 472.0 | 3 | 5 | 0 | 27 | 153.6 | 876.6 |

async rows use the testhost executor
```

### RyuJIT

```
call-path benchmark
configuration: Release
runtime: .NET 10.0.5
jit: RyuJIT (dynamic code compiled)
tiered compilation: off (runtime config)
tiered PGO: runtime default
quick JIT for loops: runtime default
native testhost: optimized
platform: osx-arm64
logical processors: 12
hermes ref: 3477757eb2475555cf8d8df24bfb1deb0613880d

| case | direction | median ns/call | min ns/call | spread | bytes/call | owned linked | owned unlinked | borrowed | abi calls | native ns/call | bridge ns/call |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| JS: empty driver loop | - | 6.8 | 6.7 | 1.05 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 57.6 | 56.4 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 22.0 | 35.6 |
| function: two doubles, double result | round trip | 72.7 | 72.2 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 32.5 | 40.3 |
| function: async, no arguments (testhost executor) | - | 13997.3 | 13150.1 | 1.04 | 1048.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 64.9 | 62.9 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 25.7 | 39.1 |
| primitive: int | round trip | 65.3 | 65.0 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 26.6 | 38.7 |
| primitive: double | round trip | 63.6 | 63.3 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.8 | 35.8 |
| variadic: no arguments | - | 88.7 | 88.2 | 1.02 | 48.0 | 0 | 1 | 0 | 1 | 21.9 | 66.8 |
| variadic: two doubles, double result | round trip | 136.4 | 131.8 | 1.17 | 48.0 | 0 | 1 | 0 | 3 | 32.4 | 103.9 |
| variadic: eight doubles, double result | round trip | 261.7 | 260.5 | 1.01 | 48.0 | 0 | 1 | 0 | 9 | 65.5 | 196.2 |
| variadic: eight doubles, none read | argument | 138.3 | 134.6 | 1.02 | 48.0 | 0 | 1 | 0 | 1 | 25.3 | 113.0 |
| string: 16 characters | argument | 106.6 | 104.0 | 1.01 | 56.0 | 0 | 0 | 0 | 0 | 37.8 | 68.7 |
| string: 16 characters | return | 103.9 | 103.1 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 34.2 | 69.7 |
| record: 4 fields | argument | 663.0 | 639.8 | 1.02 | 176.0 | 1 | 4 | 0 | 18 | 138.9 | 524.0 |
| record: 4 fields | return | 718.3 | 713.5 | 1.01 | 464.0 | 2 | 4 | 0 | 15 | 271.9 | 446.5 |
| record: 12 fields | argument | 2171.6 | 2165.4 | 1.01 | 688.0 | 7 | 6 | 0 | 50 | 548.5 | 1623.1 |
| record: 12 fields | return | 2247.3 | 2232.9 | 1.01 | 1360.0 | 8 | 6 | 0 | 39 | 1020.0 | 1227.3 |
| record: nested, 48 values | argument | 9036.9 | 8953.6 | 1.02 | 2928.0 | 33 | 24 | 0 | 214 | 2082.9 | 6954.0 |
| record: nested, 48 values | return | 9298.1 | 9222.6 | 1.01 | 5712.0 | 34 | 24 | 0 | 167 | 4171.2 | 5127.0 |
| dictionary: 4 numbers | argument | 1291.6 | 1279.9 | 1.01 | 808.0 | 1 | 4 | 0 | 15 | 304.0 | 987.6 |
| dictionary: 4 numbers | return | 1018.2 | 1013.3 | 1.01 | 928.0 | 2 | 4 | 0 | 15 | 359.3 | 658.8 |
| dictionary: 12 numbers | argument | 2774.9 | 2743.9 | 1.00 | 1912.0 | 1 | 12 | 0 | 39 | 820.8 | 1954.1 |
| dictionary: 12 numbers | return | 2519.6 | 2439.3 | 1.01 | 2104.0 | 2 | 12 | 0 | 39 | 1152.2 | 1367.5 |
| array: 100 numbers | argument | 7584.2 | 7499.4 | 1.04 | 824.0 | 1 | 100 | 0 | 303 | 709.8 | 6874.5 |
| array: 100 numbers | return | 10426.4 | 10278.8 | 1.13 | 5720.0 | 2 | 100 | 0 | 303 | 2597.3 | 7829.1 |
| array: 1,000 numbers | argument | 76025.1 | 75240.8 | 1.03 | 8024.0 | 1 | 1000 | 0 | 3003 | 6760.9 | 69264.2 |
| array: 1,000 numbers | return | 101985.8 | 101192.5 | 1.02 | 56120.0 | 2 | 1000 | 0 | 3003 | 25525.3 | 76460.4 |
| array: 100 strings | argument | 14052.1 | 13906.7 | 1.04 | 4024.0 | 101 | 0 | 0 | 303 | 1645.8 | 12406.3 |
| array: 100 strings | return | 17315.4 | 17189.4 | 1.01 | 12120.0 | 102 | 0 | 0 | 303 | 5122.3 | 12193.2 |
| array: 100 records, 4 fields | argument | 64200.9 | 63657.6 | 1.01 | 18424.0 | 201 | 400 | 0 | 2003 | 11292.9 | 52908.0 |
| array: 100 records, 4 fields | return | 73311.3 | 70944.8 | 1.03 | 47320.0 | 202 | 400 | 0 | 1703 | 27034.7 | 46276.6 |
| array: 100 mixed values | argument | 13393.7 | 13236.2 | 1.03 | 4280.0 | 34 | 67 | 0 | 403 | 1136.4 | 12257.3 |
| array: 100 mixed values | return | 13877.8 | 13822.1 | 1.01 | 10232.0 | 35 | 67 | 0 | 303 | 3627.9 | 10249.8 |
| binary: ArrayBuffer, 1,024 bytes | argument | 191.0 | 190.1 | 1.02 | 568.0 | 0 | 0 | 0 | 4 | 36.3 | 154.7 |
| binary: ArrayBuffer, 1,024 bytes | return | 263.7 | 261.4 | 1.01 | 120.0 | 1 | 0 | 0 | 3 | 149.6 | 114.1 |
| binary: Uint8Array, 1,024 bytes | argument | 1138.1 | 1131.5 | 1.01 | 1040.0 | 5 | 3 | 0 | 28 | 193.2 | 944.9 |
| binary: Uint8Array, 1,024 bytes | return | 1098.0 | 1096.1 | 1.01 | 808.0 | 6 | 4 | 0 | 22 | 244.2 | 853.9 |
| binary: Float32Array, 1,024 bytes | argument | 1134.2 | 1132.2 | 1.00 | 1040.0 | 5 | 3 | 0 | 28 | 192.2 | 942.0 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1769.5 | 1756.3 | 1.01 | 1584.0 | 9 | 5 | 0 | 44 | 191.4 | 1578.1 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4583.3 | 4413.3 | 1.02 | 4032.0 | 27 | 14 | 0 | 116 | 196.5 | 4386.9 |
| free-form: dictionary, 20 numbers | argument | 10401.8 | 10319.8 | 1.01 | 7216.0 | 49 | 22 | 0 | 223 | 1278.9 | 9122.9 |
| free-form: list, 100 numbers | argument | 13946.5 | 13864.6 | 1.01 | 10096.0 | 26 | 101 | 0 | 471 | 711.0 | 13235.6 |
| parameter: int | argument | 64.4 | 64.1 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.4 | 37.0 |
| union: first case, int before double | argument | 112.6 | 111.9 | 1.01 | 24.0 | 0 | 0 | 0 | 3 | 27.5 | 85.1 |
| parameter: double | argument | 63.4 | 63.2 | 1.00 | 0.0 | 0 | 0 | 0 | 0 | 27.4 | 35.9 |
| union: later case, double after int | argument | 111.6 | 111.1 | 1.02 | 24.0 | 0 | 0 | 0 | 3 | 27.8 | 83.8 |
| parameter: record, 2 fields | argument | 419.2 | 410.5 | 1.01 | 96.0 | 1 | 2 | 0 | 10 | 102.8 | 316.4 |
| union: record picked by fields, second of two | argument | 656.4 | 647.3 | 1.00 | 152.0 | 2 | 3 | 0 | 16 | 103.0 | 553.4 |
| parameter: string, 16 characters | argument | 96.7 | 94.5 | 1.02 | 56.0 | 0 | 0 | 0 | 0 | 38.8 | 57.9 |
| union: string refused by Uri case, taken by string case | argument | 237.8 | 236.6 | 1.01 | 136.0 | 0 | 0 | 0 | 3 | 37.6 | 200.2 |
| parameter: list, 100 numbers | argument | 7633.2 | 7525.1 | 1.03 | 824.0 | 1 | 100 | 0 | 303 | 717.0 | 6916.2 |
| union: list case next to record case, 100 numbers | argument | 7870.3 | 7791.8 | 1.03 | 1120.0 | 3 | 101 | 0 | 312 | 709.2 | 7161.0 |
| union: list of 100, same-kind cases | argument | 12697.4 | 12616.8 | 1.02 | 3224.0 | 1 | 100 | 0 | 503 | 709.2 | 11988.2 |
| parameter: record, 4 fields | argument | 631.4 | 628.7 | 1.01 | 176.0 | 1 | 4 | 0 | 18 | 134.4 | 497.0 |
| union: TypedArray case before a record case, record argument | argument | 1047.1 | 1035.7 | 1.01 | 520.0 | 4 | 5 | 0 | 29 | 134.8 | 912.3 |
| union: list case before a record case, record argument | argument | 950.5 | 947.7 | 1.01 | 472.0 | 3 | 5 | 0 | 27 | 134.5 | 816.0 |

async rows use the testhost executor
```

The async row includes the promise bookkeeping of the driver and has no control
row. It creates 2 linked handles, the promise as a value and the retained return
value, and 1 unlinked handle, the `undefined` that resolves the promise. Its time
varies more between runs than the sync rows do.

## What The Snapshot Shows

All numbers in this list are from the NativeAOT table.

- The empty driver loop costs 6.8 ns per iteration. A call with no
  arguments and no result takes 83.8 ns, of which 62.0 ns is above the native
  control.
- The function rows with no arguments, two doubles, and a boolean, int, or
  double each allocate 104.0 bytes per call. They create no counted handle and
  make no ABI call.
- A function without a signature that returns `undefined` takes 104.6 ns. With 8
  numbers that it does not read, it takes 147.5 ns.
- An array of 100 numbers makes 303 ABI calls as an argument and as a return
  value, and an array of 1,000 numbers makes 3,003.
- A record argument makes 18 ABI calls with 4 fields and 50 with 12 fields.
- In every row with a control, the bridge time is larger than the native control
  time.
- On the sync rows with no arguments, records, and arrays, NativeAOT and RyuJIT
  differ by at most 12 percent. The two tables are one run each, so a
  smaller difference says nothing.

## Cost Of An Empty Call

The table splits the bridge time of `function: no arguments` into the managed
parts that can be measured alone. Each part ran 20,000,000 times in a loop in a
throwaway program, outside the benchmark, in both lanes on the machine of the
snapshot. The values are the median of 7 samples. A part that runs alone in a
loop can cost less or more than the same part inside a call, so read the split
as an estimate.

| Part | NativeAOT ns | RyuJIT ns | Managed bytes |
| --- | --- | --- | --- |
| `JavaScriptRuntime` object | 5.7 | 5.6 | 40 |
| `JavaScriptHandleScope` object, enter and dispose | 14.0 | 10.2 | 64 |
| `CallbackContextRegistry` lookup among 100 entries | 4.0 | 3.3 | 0 |
| Rest | 38.3 | 39.6 | 0 |
| Bridge time of the row | 62.0 | 58.7 | 104 |

The two objects are the 104.0 bytes per call. The rest is the native trampoline,
the reverse call into managed code, and the remaining managed code of the
callback. The measurement does not split it.

### Binary Arguments On A Runtime Without The Detached Check

The decode of a binary argument calls the detached check twice, in
`retainArrayBuffer` and in `tryGetMutableBuffer` in `ExpoJsiBridge.cpp`, through
`isArrayBufferDetached` in `ArrayBufferCapabilities.h`. The pinned Hermes
implements `jsi::Runtime::detached`, so the check returns a value. A runtime
that does not implement it throws an error that says the operation is "not
supported". The helper catches it and treats the buffer as not detached, so each
decode on such a runtime throws and catches two C++ exceptions. A measurement
on a Hermes without the method gave 48,733.6 ns for the `ArrayBuffer` argument
row, about the same at 0, 16, 1,024, and 16,384 bytes.
