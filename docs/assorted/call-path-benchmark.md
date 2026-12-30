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
| borrowed | Borrowed handles created per call |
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

## The Uncounted Handles

Two borrowed handles that the bridge creates inside its own trampolines appear
in no handle column. The testhost counting table does not see them:

- The `this` handle of a host-function call. Every function row creates one.
- The value handle that the host-object property setter passes to managed code.
  No benchmark row writes a host-object property.

Counting them needs a change in the production bridge, and the testhost counters
exist so that the bridge stays free of diagnostics. Add 1 to the `borrowed`
column of every function row to get the number of handles the bridge makes for
the call. The host-object getter and the class and constructor trampolines
create no handle of their own: a getter returns a handle that managed code made
through the counted table.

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
| JS: empty driver loop | - | 6.7 | 6.5 | 1.01 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 199.8 | 197.0 | 1.01 | 152.0 | 0 | 1 | 0 | 3 | 21.9 | 177.9 |
| function: two doubles, double result | round trip | 407.2 | 403.9 | 1.01 | 152.0 | 0 | 1 | 2 | 7 | 32.9 | 374.4 |
| function: async, no arguments (testhost executor) | - | 50795.5 | 48718.7 | 1.03 | 1224.1 | 2 | 1 | 0 | 11 | - | - |
| primitive: boolean | round trip | 309.4 | 306.6 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 25.7 | 283.8 |
| primitive: int | round trip | 308.3 | 301.0 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 26.6 | 281.8 |
| primitive: double | round trip | 302.3 | 299.3 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 26.5 | 275.8 |
| string: 16 characters | argument | 372.0 | 370.6 | 1.01 | 208.0 | 0 | 1 | 1 | 5 | 39.0 | 333.0 |
| string: 16 characters | return | 292.6 | 292.2 | 1.01 | 192.0 | 1 | 0 | 0 | 3 | 33.0 | 259.6 |
| record: 4 fields | argument | 1296.5 | 1280.2 | 1.02 | 504.0 | 1 | 5 | 1 | 22 | 137.3 | 1159.2 |
| record: 4 fields | return | 1132.5 | 1082.1 | 1.02 | 568.0 | 2 | 4 | 0 | 17 | 273.0 | 859.6 |
| record: 12 fields | argument | 3739.0 | 3721.1 | 1.03 | 1168.0 | 7 | 7 | 1 | 54 | 544.6 | 3194.4 |
| record: 12 fields | return | 3227.8 | 3214.7 | 1.00 | 1464.0 | 8 | 6 | 0 | 41 | 1021.1 | 2206.7 |
| record: nested, 48 values | argument | 14959.4 | 14908.7 | 1.04 | 4224.0 | 33 | 25 | 1 | 218 | 2098.9 | 12860.5 |
| record: nested, 48 values | return | 13025.1 | 12984.6 | 1.01 | 5816.0 | 34 | 24 | 0 | 169 | 4122.1 | 8903.0 |
| dictionary: 4 numbers | argument | 1757.6 | 1713.5 | 1.02 | 1136.0 | 1 | 5 | 1 | 19 | 300.0 | 1457.6 |
| dictionary: 4 numbers | return | 1349.9 | 1340.4 | 1.00 | 1032.0 | 2 | 4 | 1 | 19 | 359.7 | 990.2 |
| dictionary: 12 numbers | argument | 3658.1 | 3649.0 | 1.01 | 2392.0 | 1 | 13 | 1 | 43 | 791.9 | 2866.2 |
| dictionary: 12 numbers | return | 3137.5 | 3116.2 | 1.04 | 2208.0 | 2 | 12 | 1 | 43 | 1140.9 | 1996.7 |
| array: 100 numbers | argument | 13723.7 | 13681.0 | 1.00 | 3168.0 | 1 | 101 | 1 | 307 | 711.4 | 13012.3 |
| array: 100 numbers | return | 15513.0 | 15320.3 | 1.00 | 5824.0 | 2 | 100 | 1 | 307 | 2593.0 | 12920.0 |
| array: 1,000 numbers | argument | 132640.8 | 132344.5 | 1.00 | 24776.0 | 1 | 1001 | 1 | 3007 | 6748.7 | 125892.1 |
| array: 1,000 numbers | return | 150053.8 | 148574.1 | 1.00 | 56224.0 | 2 | 1000 | 1 | 3007 | 25476.4 | 124577.4 |
| array: 100 strings | argument | 22396.1 | 22316.5 | 1.00 | 6368.0 | 101 | 1 | 1 | 307 | 1647.5 | 20748.6 |
| array: 100 strings | return | 25905.1 | 24996.0 | 1.01 | 12224.0 | 102 | 0 | 1 | 307 | 5171.5 | 20733.6 |
| array: 100 records, 4 fields | argument | 110472.0 | 110046.0 | 1.01 | 35176.0 | 201 | 401 | 1 | 2007 | 11304.6 | 99167.4 |
| array: 100 records, 4 fields | return | 104065.9 | 102235.6 | 1.04 | 47424.0 | 202 | 400 | 1 | 1707 | 26714.9 | 77351.1 |
| array: 100 mixed values | argument | 23193.6 | 23011.5 | 1.00 | 6624.0 | 34 | 68 | 1 | 407 | 1141.8 | 22051.8 |
| array: 100 mixed values | return | 20093.4 | 19933.7 | 1.04 | 10336.0 | 35 | 67 | 1 | 307 | 3558.6 | 16534.8 |
| binary: ArrayBuffer, 1,024 bytes | argument | 490.5 | 488.7 | 1.01 | 736.0 | 0 | 1 | 1 | 8 | 36.7 | 453.8 |
| binary: ArrayBuffer, 1,024 bytes | return | 498.6 | 495.6 | 1.04 | 224.0 | 1 | 0 | 1 | 7 | 143.2 | 355.4 |
| binary: Uint8Array, 1,024 bytes | argument | 2095.6 | 2085.4 | 1.00 | 1296.0 | 5 | 4 | 1 | 32 | 193.7 | 1901.9 |
| binary: Uint8Array, 1,024 bytes | return | 1624.5 | 1609.3 | 1.01 | 912.0 | 6 | 4 | 1 | 26 | 253.5 | 1371.0 |
| binary: Float32Array, 1,024 bytes | argument | 2093.8 | 2070.5 | 1.01 | 1296.0 | 5 | 4 | 1 | 32 | 192.2 | 1901.6 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 3046.3 | 3035.6 | 1.00 | 1840.0 | 9 | 6 | 1 | 48 | 193.2 | 2853.0 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 7134.7 | 7105.4 | 1.01 | 4288.0 | 27 | 15 | 1 | 120 | 193.4 | 6941.3 |
| free-form: dictionary, 20 numbers | argument | 15421.2 | 15386.2 | 1.00 | 7368.0 | 49 | 23 | 1 | 227 | 1316.5 | 14104.8 |
| free-form: list, 100 numbers | argument | 23731.2 | 23426.8 | 1.02 | 10248.0 | 26 | 102 | 1 | 475 | 716.2 | 23015.0 |
| parameter: int | argument | 305.6 | 302.6 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 27.9 | 277.7 |
| union: first case, int before double | argument | 390.2 | 378.1 | 1.02 | 176.0 | 0 | 1 | 1 | 7 | 27.7 | 362.4 |
| parameter: double | argument | 298.2 | 297.5 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 27.5 | 270.7 |
| union: later case, double after int | argument | 376.6 | 375.9 | 1.00 | 176.0 | 0 | 1 | 1 | 7 | 27.4 | 349.2 |
| parameter: record, 2 fields | argument | 866.8 | 861.4 | 1.03 | 336.0 | 1 | 3 | 1 | 14 | 102.1 | 764.8 |
| union: record picked by fields, second of two | argument | 1264.9 | 1259.1 | 1.01 | 480.0 | 2 | 4 | 1 | 20 | 102.3 | 1162.6 |
| parameter: string, 16 characters | argument | 370.5 | 367.6 | 1.03 | 208.0 | 0 | 1 | 1 | 5 | 38.1 | 332.3 |
| union: string refused by Uri case, taken by string case | argument | 524.2 | 522.9 | 1.00 | 288.0 | 0 | 1 | 1 | 7 | 38.1 | 486.1 |
| parameter: list, 100 numbers | argument | 13874.3 | 13798.8 | 1.04 | 3168.0 | 1 | 101 | 1 | 307 | 710.4 | 13163.9 |
| union: list case next to record case, 100 numbers | argument | 14292.9 | 14232.8 | 1.00 | 3464.0 | 3 | 102 | 1 | 316 | 707.6 | 13585.2 |
| union: list of 100, same-kind cases | argument | 22381.1 | 22332.8 | 1.01 | 5568.0 | 1 | 101 | 1 | 507 | 707.2 | 21673.9 |
| parameter: record, 4 fields | argument | 1276.8 | 1272.3 | 1.01 | 504.0 | 1 | 5 | 1 | 22 | 131.9 | 1144.9 |
| union: TypedArray case before a record case, record argument | argument | 1957.8 | 1951.1 | 1.01 | 848.0 | 4 | 6 | 1 | 33 | 134.4 | 1823.4 |
| union: list case before a record case, record argument | argument | 1820.2 | 1810.9 | 1.01 | 800.0 | 3 | 6 | 1 | 31 | 132.9 | 1687.4 |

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
| JS: empty driver loop | - | 7.3 | 6.9 | 1.11 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 202.9 | 199.7 | 1.02 | 152.0 | 0 | 1 | 0 | 3 | 21.9 | 181.1 |
| function: two doubles, double result | round trip | 393.7 | 389.0 | 1.04 | 152.0 | 0 | 1 | 2 | 7 | 32.0 | 361.7 |
| function: async, no arguments (testhost executor) | - | 50652.7 | 50138.5 | 1.05 | 1272.1 | 2 | 1 | 0 | 11 | - | - |
| primitive: boolean | round trip | 299.2 | 296.9 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 25.6 | 273.6 |
| primitive: int | round trip | 294.6 | 292.2 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 26.5 | 268.2 |
| primitive: double | round trip | 292.6 | 289.7 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 26.5 | 266.1 |
| string: 16 characters | argument | 379.4 | 367.6 | 1.03 | 208.0 | 0 | 1 | 1 | 5 | 38.7 | 340.7 |
| string: 16 characters | return | 293.5 | 290.0 | 1.01 | 192.0 | 1 | 0 | 0 | 3 | 33.0 | 260.5 |
| record: 4 fields | argument | 1231.2 | 1226.3 | 1.01 | 504.0 | 1 | 5 | 1 | 22 | 142.3 | 1088.9 |
| record: 4 fields | return | 1111.5 | 1087.3 | 1.03 | 568.0 | 2 | 4 | 0 | 17 | 275.5 | 836.0 |
| record: 12 fields | argument | 3683.7 | 3649.1 | 1.01 | 1168.0 | 7 | 7 | 1 | 54 | 540.1 | 3143.6 |
| record: 12 fields | return | 3226.7 | 3204.6 | 1.00 | 1464.0 | 8 | 6 | 0 | 41 | 1036.5 | 2190.2 |
| record: nested, 48 values | argument | 14772.7 | 14657.2 | 1.01 | 4224.0 | 33 | 25 | 1 | 218 | 2100.6 | 12672.1 |
| record: nested, 48 values | return | 13018.9 | 12990.1 | 1.01 | 5816.0 | 34 | 24 | 0 | 169 | 4076.0 | 8942.9 |
| dictionary: 4 numbers | argument | 1763.1 | 1750.8 | 1.01 | 1136.0 | 1 | 5 | 1 | 19 | 302.1 | 1461.0 |
| dictionary: 4 numbers | return | 1482.2 | 1464.7 | 1.04 | 1032.0 | 2 | 4 | 1 | 19 | 369.4 | 1112.9 |
| dictionary: 12 numbers | argument | 3651.1 | 3629.8 | 1.01 | 2392.0 | 1 | 13 | 1 | 43 | 797.8 | 2853.3 |
| dictionary: 12 numbers | return | 3343.7 | 3311.5 | 1.00 | 2208.0 | 2 | 12 | 1 | 43 | 1153.3 | 2190.4 |
| array: 100 numbers | argument | 12741.1 | 12637.0 | 1.01 | 3168.0 | 1 | 101 | 1 | 307 | 709.0 | 12032.2 |
| array: 100 numbers | return | 15425.6 | 15278.3 | 1.02 | 5824.0 | 2 | 100 | 1 | 307 | 2593.1 | 12832.6 |
| array: 1,000 numbers | argument | 123865.0 | 123505.7 | 1.01 | 24776.0 | 1 | 1001 | 1 | 3007 | 6751.7 | 117113.3 |
| array: 1,000 numbers | return | 151470.1 | 149398.1 | 1.05 | 56224.0 | 2 | 1000 | 1 | 3007 | 25441.4 | 126028.7 |
| array: 100 strings | argument | 22666.9 | 21549.0 | 1.01 | 6368.0 | 101 | 1 | 1 | 307 | 1664.4 | 21002.4 |
| array: 100 strings | return | 26118.5 | 25937.1 | 1.04 | 12224.0 | 102 | 0 | 1 | 307 | 5231.5 | 20887.0 |
| array: 100 records, 4 fields | argument | 106347.0 | 105596.6 | 1.04 | 35176.0 | 201 | 401 | 1 | 2007 | 11517.3 | 94829.7 |
| array: 100 records, 4 fields | return | 104513.6 | 101531.9 | 1.10 | 47424.0 | 202 | 400 | 1 | 1707 | 27674.8 | 76838.8 |
| array: 100 mixed values | argument | 28307.1 | 26031.6 | 1.05 | 6624.0 | 34 | 68 | 1 | 407 | 1289.7 | 27017.5 |
| array: 100 mixed values | return | 22679.4 | 22313.1 | 1.00 | 10336.0 | 35 | 67 | 1 | 307 | 4005.0 | 18674.4 |
| binary: ArrayBuffer, 1,024 bytes | argument | 487.5 | 481.3 | 1.11 | 736.0 | 0 | 1 | 1 | 8 | 36.2 | 451.3 |
| binary: ArrayBuffer, 1,024 bytes | return | 494.3 | 483.6 | 1.04 | 224.0 | 1 | 0 | 1 | 7 | 142.7 | 351.7 |
| binary: Uint8Array, 1,024 bytes | argument | 2003.3 | 1997.3 | 1.04 | 1296.0 | 5 | 4 | 1 | 32 | 193.8 | 1809.5 |
| binary: Uint8Array, 1,024 bytes | return | 1646.3 | 1636.7 | 1.01 | 912.0 | 6 | 4 | 1 | 26 | 246.5 | 1399.8 |
| binary: Float32Array, 1,024 bytes | argument | 2000.2 | 1992.0 | 1.01 | 1296.0 | 5 | 4 | 1 | 32 | 196.6 | 1803.6 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 2940.7 | 2929.7 | 1.04 | 1840.0 | 9 | 6 | 1 | 48 | 194.1 | 2746.6 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 7017.1 | 6984.6 | 1.01 | 4288.0 | 27 | 15 | 1 | 120 | 192.5 | 6824.6 |
| free-form: dictionary, 20 numbers | argument | 15500.4 | 15454.1 | 1.04 | 7368.0 | 49 | 23 | 1 | 227 | 1267.0 | 14233.4 |
| free-form: list, 100 numbers | argument | 23452.6 | 23233.3 | 1.01 | 10248.0 | 26 | 102 | 1 | 475 | 708.4 | 22744.3 |
| parameter: int | argument | 294.9 | 293.8 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 27.4 | 267.5 |
| union: first case, int before double | argument | 373.6 | 370.0 | 1.04 | 176.0 | 0 | 1 | 1 | 7 | 27.4 | 346.2 |
| parameter: double | argument | 292.5 | 291.5 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 27.5 | 265.1 |
| union: later case, double after int | argument | 368.7 | 368.0 | 1.00 | 176.0 | 0 | 1 | 1 | 7 | 27.4 | 341.3 |
| parameter: record, 2 fields | argument | 815.7 | 810.9 | 1.01 | 336.0 | 1 | 3 | 1 | 14 | 102.3 | 713.5 |
| union: record picked by fields, second of two | argument | 1213.8 | 1201.6 | 1.04 | 480.0 | 2 | 4 | 1 | 20 | 102.9 | 1110.9 |
| parameter: string, 16 characters | argument | 369.6 | 362.7 | 1.03 | 208.0 | 0 | 1 | 1 | 5 | 38.3 | 331.3 |
| union: string refused by Uri case, taken by string case | argument | 523.6 | 521.2 | 1.01 | 288.0 | 0 | 1 | 1 | 7 | 39.0 | 484.7 |
| parameter: list, 100 numbers | argument | 12660.7 | 12638.4 | 1.01 | 3168.0 | 1 | 101 | 1 | 307 | 709.6 | 11951.1 |
| union: list case next to record case, 100 numbers | argument | 13291.3 | 13154.3 | 1.01 | 3464.0 | 3 | 102 | 1 | 316 | 708.9 | 12582.4 |
| union: list of 100, same-kind cases | argument | 22198.8 | 22054.1 | 1.03 | 5568.0 | 1 | 101 | 1 | 507 | 710.0 | 21488.8 |
| parameter: record, 4 fields | argument | 1223.8 | 1209.8 | 1.01 | 504.0 | 1 | 5 | 1 | 22 | 138.1 | 1085.7 |
| union: TypedArray case before a record case, record argument | argument | 2200.7 | 1915.2 | 1.06 | 848.0 | 4 | 6 | 1 | 33 | 149.0 | 2051.7 |
| union: list case before a record case, record argument | argument | 1746.7 | 1741.2 | 1.01 | 800.0 | 3 | 6 | 1 | 31 | 135.1 | 1611.7 |

async rows use the testhost executor
```

The async row includes the promise bookkeeping of the driver and has no control
row. It creates 2 linked handles, the promise as a value and the retained return
value, and 1 unlinked handle, the `undefined` that resolves the promise. Its time
varies more between runs than the sync rows do.

## What The Snapshot Shows

All numbers in this list are from the NativeAOT table.

- The empty driver loop costs 6.7 ns per iteration. A call with no
  arguments and no result takes 199.8 ns, of which 177.9 ns is above the native
  control.
- The function rows with no arguments, two doubles, and a boolean, int, or
  double each allocate 152.0 bytes per call and create 1 owned unlinked handle.
  They make 3, 7, and 5 ABI calls.
- An array of 100 numbers makes 307 ABI calls as an argument and as a return
  value, and an array of 1,000 numbers makes 3,007.
- A record argument makes 22 ABI calls with 4 fields and 54 with 12 fields.
- In every row with a control, the bridge time is larger than the native control
  time.
- Of the sync rows, NativeAOT and RyuJIT differ by less than 10 percent on the
  rows with no arguments, records, and arrays of numbers. The two tables are one
  run each, so a smaller difference says nothing.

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
| `JavaScriptValue` object of the `undefined` result | 5.0 | 5.1 | 48 |
| `CallbackContextRegistry` lookup among 100 entries | 4.0 | 3.3 | 0 |
| Rest | 149.2 | 156.9 | 0 |
| Bridge time of the row | 177.9 | 181.1 | 152 |

The three objects are the 152.0 bytes per call. The rest is the native
trampoline, the reverse call into managed code, the 3 ABI calls and the handles
behind them, and the remaining managed code of the callback. The measurement does
not split it.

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
