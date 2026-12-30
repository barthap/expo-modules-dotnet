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
| JS: empty driver loop | - | 6.8 | 6.7 | 1.00 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 83.8 | 83.0 | 1.02 | 104.0 | 0 | 0 | 0 | 0 | 21.8 | 62.0 |
| function: two doubles, double result | round trip | 106.1 | 104.8 | 1.03 | 104.0 | 0 | 0 | 0 | 0 | 32.2 | 73.9 |
| function: async, no arguments (testhost executor) | - | 14150.6 | 12080.2 | 1.08 | 1224.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 96.4 | 96.0 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 25.8 | 70.6 |
| primitive: int | round trip | 97.5 | 96.6 | 1.04 | 104.0 | 0 | 0 | 0 | 0 | 26.7 | 70.8 |
| primitive: double | round trip | 101.2 | 95.8 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 27.4 | 73.8 |
| variadic: no arguments | - | 104.6 | 100.5 | 1.03 | 152.0 | 0 | 1 | 0 | 1 | 21.8 | 82.8 |
| variadic: two doubles, double result | round trip | 150.4 | 149.1 | 1.04 | 152.0 | 0 | 1 | 0 | 3 | 32.2 | 118.1 |
| variadic: eight doubles, double result | round trip | 287.9 | 287.0 | 1.00 | 152.0 | 0 | 1 | 0 | 9 | 66.2 | 221.8 |
| variadic: eight doubles, none read | argument | 147.5 | 146.9 | 1.02 | 152.0 | 0 | 1 | 0 | 1 | 21.8 | 125.7 |
| string: 16 characters | argument | 124.1 | 123.1 | 1.02 | 160.0 | 0 | 0 | 0 | 0 | 37.6 | 86.5 |
| string: 16 characters | return | 133.4 | 130.6 | 1.02 | 104.0 | 0 | 0 | 0 | 0 | 32.8 | 100.7 |
| record: 4 fields | argument | 738.6 | 736.5 | 1.02 | 456.0 | 1 | 4 | 0 | 18 | 138.6 | 600.0 |
| record: 4 fields | return | 747.6 | 743.2 | 1.01 | 568.0 | 2 | 4 | 0 | 15 | 279.8 | 467.8 |
| record: 12 fields | argument | 2374.4 | 2342.8 | 1.01 | 1120.0 | 7 | 6 | 0 | 50 | 548.0 | 1826.4 |
| record: 12 fields | return | 2272.9 | 2253.6 | 1.04 | 1464.0 | 8 | 6 | 0 | 39 | 1028.6 | 1244.4 |
| record: nested, 48 values | argument | 9613.7 | 9569.8 | 1.06 | 4176.0 | 33 | 24 | 0 | 214 | 2084.5 | 7529.2 |
| record: nested, 48 values | return | 9295.9 | 9233.3 | 1.00 | 5816.0 | 34 | 24 | 0 | 167 | 4085.8 | 5210.1 |
| dictionary: 4 numbers | argument | 1283.8 | 1273.7 | 1.01 | 1088.0 | 1 | 4 | 0 | 15 | 307.1 | 976.7 |
| dictionary: 4 numbers | return | 949.1 | 931.0 | 1.02 | 1032.0 | 2 | 4 | 0 | 15 | 356.5 | 592.6 |
| dictionary: 12 numbers | argument | 2812.8 | 2801.5 | 1.01 | 2344.0 | 1 | 12 | 0 | 39 | 793.9 | 2018.9 |
| dictionary: 12 numbers | return | 2397.3 | 2285.7 | 1.01 | 2208.0 | 2 | 12 | 0 | 39 | 1146.4 | 1250.9 |
| array: 100 numbers | argument | 8931.5 | 8828.8 | 1.04 | 3120.0 | 1 | 100 | 0 | 303 | 709.1 | 8222.3 |
| array: 100 numbers | return | 10778.7 | 10491.1 | 1.02 | 5824.0 | 2 | 100 | 0 | 303 | 2682.9 | 8095.8 |
| array: 1,000 numbers | argument | 88073.9 | 87666.4 | 1.04 | 24728.0 | 1 | 1000 | 0 | 3003 | 6917.9 | 81156.0 |
| array: 1,000 numbers | return | 101644.8 | 101427.4 | 1.01 | 56224.0 | 2 | 1000 | 0 | 3003 | 25453.3 | 76191.5 |
| array: 100 strings | argument | 15115.7 | 15062.0 | 1.02 | 6320.0 | 101 | 0 | 0 | 303 | 1649.4 | 13466.3 |
| array: 100 strings | return | 16768.4 | 16247.3 | 1.03 | 12224.0 | 102 | 0 | 0 | 303 | 5238.0 | 11530.4 |
| array: 100 records, 4 fields | argument | 70647.2 | 70163.1 | 1.01 | 35128.0 | 201 | 400 | 0 | 2003 | 11299.2 | 59348.0 |
| array: 100 records, 4 fields | return | 72095.0 | 71668.5 | 1.02 | 47424.0 | 202 | 400 | 0 | 1703 | 26551.2 | 45543.9 |
| array: 100 mixed values | argument | 13494.4 | 13421.0 | 1.01 | 6576.0 | 34 | 67 | 0 | 403 | 1164.7 | 12329.8 |
| array: 100 mixed values | return | 13665.0 | 13497.3 | 1.03 | 10336.0 | 35 | 67 | 0 | 303 | 3655.7 | 10009.4 |
| binary: ArrayBuffer, 1,024 bytes | argument | 227.6 | 224.6 | 1.04 | 672.0 | 0 | 0 | 0 | 4 | 36.8 | 190.7 |
| binary: ArrayBuffer, 1,024 bytes | return | 296.0 | 293.7 | 1.05 | 224.0 | 1 | 0 | 0 | 3 | 144.5 | 151.4 |
| binary: Uint8Array, 1,024 bytes | argument | 1265.5 | 1262.6 | 1.01 | 1232.0 | 5 | 3 | 0 | 28 | 190.8 | 1074.6 |
| binary: Uint8Array, 1,024 bytes | return | 1106.5 | 1095.9 | 1.00 | 912.0 | 6 | 4 | 0 | 22 | 245.2 | 861.3 |
| binary: Float32Array, 1,024 bytes | argument | 1262.5 | 1253.1 | 1.00 | 1232.0 | 5 | 3 | 0 | 28 | 191.0 | 1071.5 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1890.7 | 1884.5 | 1.01 | 1776.0 | 9 | 5 | 0 | 44 | 190.5 | 1700.2 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4608.9 | 4593.0 | 1.01 | 4224.0 | 27 | 14 | 0 | 116 | 189.9 | 4418.9 |
| free-form: dictionary, 20 numbers | argument | 10223.4 | 10176.9 | 1.04 | 7320.0 | 49 | 22 | 0 | 223 | 1270.0 | 8953.4 |
| free-form: list, 100 numbers | argument | 13921.8 | 13832.5 | 1.05 | 10200.0 | 26 | 101 | 0 | 471 | 711.0 | 13210.8 |
| parameter: int | argument | 95.4 | 95.3 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 27.5 | 67.9 |
| union: first case, int before double | argument | 149.3 | 147.4 | 1.03 | 128.0 | 0 | 0 | 0 | 3 | 27.3 | 121.9 |
| parameter: double | argument | 96.2 | 95.4 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 27.3 | 68.8 |
| union: later case, double after int | argument | 149.5 | 148.5 | 1.02 | 128.0 | 0 | 0 | 0 | 3 | 27.4 | 122.1 |
| parameter: record, 2 fields | argument | 487.5 | 483.5 | 1.02 | 288.0 | 1 | 2 | 0 | 10 | 103.1 | 384.5 |
| union: record picked by fields, second of two | argument | 755.0 | 745.4 | 1.04 | 432.0 | 2 | 3 | 0 | 16 | 102.2 | 652.7 |
| parameter: string, 16 characters | argument | 121.9 | 121.2 | 1.01 | 160.0 | 0 | 0 | 0 | 0 | 37.5 | 84.4 |
| union: string refused by Uri case, taken by string case | argument | 263.3 | 260.1 | 1.01 | 240.0 | 0 | 0 | 0 | 3 | 38.8 | 224.5 |
| parameter: list, 100 numbers | argument | 9070.7 | 8875.6 | 1.02 | 3120.0 | 1 | 100 | 0 | 303 | 709.2 | 8361.5 |
| union: list case next to record case, 100 numbers | argument | 9385.9 | 9270.3 | 1.04 | 3416.0 | 3 | 101 | 0 | 312 | 708.0 | 8678.0 |
| union: list of 100, same-kind cases | argument | 13272.2 | 12768.7 | 1.01 | 5520.0 | 1 | 100 | 0 | 503 | 709.1 | 12563.1 |
| parameter: record, 4 fields | argument | 734.2 | 730.6 | 1.01 | 456.0 | 1 | 4 | 0 | 18 | 132.9 | 601.3 |
| union: TypedArray case before a record case, record argument | argument | 1159.5 | 1156.2 | 1.06 | 800.0 | 4 | 5 | 0 | 29 | 134.3 | 1025.2 |
| union: list case before a record case, record argument | argument | 1057.3 | 1055.5 | 1.01 | 752.0 | 3 | 5 | 0 | 27 | 133.8 | 923.5 |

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
| JS: empty driver loop | - | 7.0 | 6.9 | 1.01 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 80.6 | 79.3 | 1.06 | 104.0 | 0 | 0 | 0 | 0 | 21.9 | 58.7 |
| function: two doubles, double result | round trip | 94.5 | 93.9 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 32.3 | 62.1 |
| function: async, no arguments (testhost executor) | - | 14636.0 | 13957.6 | 1.08 | 1272.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 86.6 | 86.1 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 25.8 | 60.9 |
| primitive: int | round trip | 88.0 | 87.7 | 1.00 | 104.0 | 0 | 0 | 0 | 0 | 27.7 | 60.3 |
| primitive: double | round trip | 86.8 | 86.5 | 1.00 | 104.0 | 0 | 0 | 0 | 0 | 26.4 | 60.4 |
| variadic: no arguments | - | 116.7 | 114.1 | 1.04 | 152.0 | 0 | 1 | 0 | 1 | 21.9 | 94.7 |
| variadic: two doubles, double result | round trip | 158.6 | 155.5 | 1.02 | 152.0 | 0 | 1 | 0 | 3 | 32.5 | 126.0 |
| variadic: eight doubles, double result | round trip | 282.4 | 279.0 | 1.04 | 152.0 | 0 | 1 | 0 | 9 | 65.5 | 216.9 |
| variadic: eight doubles, none read | argument | 161.3 | 160.1 | 1.02 | 152.0 | 0 | 1 | 0 | 1 | 21.9 | 139.4 |
| string: 16 characters | argument | 114.0 | 113.5 | 1.01 | 160.0 | 0 | 0 | 0 | 0 | 37.6 | 76.3 |
| string: 16 characters | return | 136.5 | 136.2 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 33.2 | 103.3 |
| record: 4 fields | argument | 703.0 | 699.0 | 1.01 | 456.0 | 1 | 4 | 0 | 18 | 140.0 | 563.0 |
| record: 4 fields | return | 757.1 | 754.0 | 1.01 | 568.0 | 2 | 4 | 0 | 15 | 277.7 | 479.3 |
| record: 12 fields | argument | 2356.5 | 2329.6 | 1.01 | 1120.0 | 7 | 6 | 0 | 50 | 547.6 | 1808.9 |
| record: 12 fields | return | 2281.1 | 2262.1 | 1.04 | 1464.0 | 8 | 6 | 0 | 39 | 1030.3 | 1250.8 |
| record: nested, 48 values | argument | 9598.4 | 9512.8 | 1.06 | 4176.0 | 33 | 24 | 0 | 214 | 2098.6 | 7499.8 |
| record: nested, 48 values | return | 9350.5 | 9272.1 | 1.00 | 5816.0 | 34 | 24 | 0 | 167 | 4107.4 | 5243.2 |
| dictionary: 4 numbers | argument | 1351.4 | 1337.9 | 1.01 | 1088.0 | 1 | 4 | 0 | 15 | 301.1 | 1050.3 |
| dictionary: 4 numbers | return | 1060.1 | 1056.4 | 1.00 | 1032.0 | 2 | 4 | 0 | 15 | 358.0 | 702.1 |
| dictionary: 12 numbers | argument | 2853.2 | 2823.6 | 1.00 | 2344.0 | 1 | 12 | 0 | 39 | 786.6 | 2066.6 |
| dictionary: 12 numbers | return | 2494.9 | 2479.1 | 1.03 | 2208.0 | 2 | 12 | 0 | 39 | 1141.4 | 1353.6 |
| array: 100 numbers | argument | 7856.9 | 7716.3 | 1.02 | 3120.0 | 1 | 100 | 0 | 303 | 744.9 | 7112.0 |
| array: 100 numbers | return | 10412.1 | 10379.4 | 1.01 | 5824.0 | 2 | 100 | 0 | 303 | 2592.6 | 7819.5 |
| array: 1,000 numbers | argument | 77388.6 | 76823.2 | 1.02 | 24728.0 | 1 | 1000 | 0 | 3003 | 6950.2 | 70438.4 |
| array: 1,000 numbers | return | 102587.3 | 101251.5 | 1.04 | 56224.0 | 2 | 1000 | 0 | 3003 | 26435.4 | 76151.9 |
| array: 100 strings | argument | 14620.7 | 14461.8 | 1.06 | 6320.0 | 101 | 0 | 0 | 303 | 1644.4 | 12976.3 |
| array: 100 strings | return | 17580.9 | 17418.6 | 1.01 | 12224.0 | 102 | 0 | 0 | 303 | 5157.0 | 12423.9 |
| array: 100 records, 4 fields | argument | 66228.5 | 65730.4 | 1.01 | 35128.0 | 201 | 400 | 0 | 2003 | 11285.3 | 54943.2 |
| array: 100 records, 4 fields | return | 70999.4 | 70385.9 | 1.04 | 47424.0 | 202 | 400 | 0 | 1703 | 26713.4 | 44286.0 |
| array: 100 mixed values | argument | 13292.2 | 13150.0 | 1.01 | 6576.0 | 34 | 67 | 0 | 403 | 1134.3 | 12157.9 |
| array: 100 mixed values | return | 14178.4 | 13828.0 | 1.03 | 10336.0 | 35 | 67 | 0 | 303 | 3592.4 | 10585.9 |
| binary: ArrayBuffer, 1,024 bytes | argument | 221.4 | 220.1 | 1.00 | 672.0 | 0 | 0 | 0 | 4 | 37.4 | 184.0 |
| binary: ArrayBuffer, 1,024 bytes | return | 303.9 | 299.0 | 1.03 | 224.0 | 1 | 0 | 0 | 3 | 148.9 | 155.0 |
| binary: Uint8Array, 1,024 bytes | argument | 1207.0 | 1188.1 | 1.10 | 1232.0 | 5 | 3 | 0 | 28 | 190.8 | 1016.2 |
| binary: Uint8Array, 1,024 bytes | return | 1132.6 | 1122.9 | 1.01 | 912.0 | 6 | 4 | 0 | 22 | 244.8 | 887.8 |
| binary: Float32Array, 1,024 bytes | argument | 1198.7 | 1192.1 | 1.00 | 1232.0 | 5 | 3 | 0 | 28 | 190.4 | 1008.3 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1813.3 | 1806.0 | 1.01 | 1776.0 | 9 | 5 | 0 | 44 | 190.0 | 1623.3 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4503.6 | 4462.8 | 1.02 | 4224.0 | 27 | 14 | 0 | 116 | 190.7 | 4312.9 |
| free-form: dictionary, 20 numbers | argument | 10385.8 | 10328.1 | 1.04 | 7320.0 | 49 | 22 | 0 | 223 | 1266.8 | 9119.0 |
| free-form: list, 100 numbers | argument | 13699.5 | 13591.5 | 1.04 | 10200.0 | 26 | 101 | 0 | 471 | 715.3 | 12984.2 |
| parameter: int | argument | 88.0 | 86.8 | 1.02 | 104.0 | 0 | 0 | 0 | 0 | 27.6 | 60.4 |
| union: first case, int before double | argument | 132.0 | 130.1 | 1.04 | 128.0 | 0 | 0 | 0 | 3 | 27.5 | 104.5 |
| parameter: double | argument | 85.9 | 85.5 | 1.01 | 104.0 | 0 | 0 | 0 | 0 | 27.5 | 58.4 |
| union: later case, double after int | argument | 128.2 | 127.7 | 1.00 | 128.0 | 0 | 0 | 0 | 3 | 27.5 | 100.7 |
| parameter: record, 2 fields | argument | 458.3 | 456.2 | 1.01 | 288.0 | 1 | 2 | 0 | 10 | 102.2 | 356.1 |
| union: record picked by fields, second of two | argument | 716.0 | 708.5 | 1.01 | 432.0 | 2 | 3 | 0 | 16 | 102.9 | 613.1 |
| parameter: string, 16 characters | argument | 113.4 | 112.3 | 1.03 | 160.0 | 0 | 0 | 0 | 0 | 37.4 | 76.1 |
| union: string refused by Uri case, taken by string case | argument | 266.8 | 265.3 | 1.01 | 240.0 | 0 | 0 | 0 | 3 | 37.3 | 229.5 |
| parameter: list, 100 numbers | argument | 7781.7 | 7731.9 | 1.05 | 3120.0 | 1 | 100 | 0 | 303 | 716.6 | 7065.1 |
| union: list case next to record case, 100 numbers | argument | 8119.8 | 8100.5 | 1.02 | 3416.0 | 3 | 101 | 0 | 312 | 717.5 | 7402.4 |
| union: list of 100, same-kind cases | argument | 12693.8 | 12642.1 | 1.04 | 5520.0 | 1 | 100 | 0 | 503 | 721.6 | 11972.2 |
| parameter: record, 4 fields | argument | 693.3 | 688.8 | 1.01 | 456.0 | 1 | 4 | 0 | 18 | 134.1 | 559.2 |
| union: TypedArray case before a record case, record argument | argument | 1120.8 | 1113.2 | 1.01 | 800.0 | 4 | 5 | 0 | 29 | 132.9 | 987.9 |
| union: list case before a record case, record argument | argument | 1025.4 | 1022.4 | 1.00 | 752.0 | 3 | 5 | 0 | 27 | 133.6 | 891.8 |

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
