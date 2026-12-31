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
- The controls of the record rows make a `jsi::PropNameID` from the constant name at
  each property access. The bridge keeps the names of a record for each runtime. So
  the bridge ns/call of a record row can be negative.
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
| JS: empty driver loop | - | 6.9 | 6.9 | 1.03 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 62.4 | 61.0 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 21.9 | 40.5 |
| function: two doubles, double result | round trip | 79.9 | 79.3 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 31.9 | 48.0 |
| function: async, no arguments (testhost executor) | - | 15717.4 | 15002.2 | 1.04 | 1000.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 70.6 | 70.0 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 25.6 | 45.0 |
| primitive: int | round trip | 75.3 | 71.3 | 1.09 | 0.0 | 0 | 0 | 0 | 0 | 26.5 | 48.8 |
| primitive: double | round trip | 71.9 | 71.4 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 26.2 | 45.7 |
| variadic: no arguments | - | 89.3 | 88.8 | 1.01 | 48.0 | 0 | 1 | 0 | 1 | 22.4 | 66.9 |
| variadic: two doubles, double result | round trip | 137.8 | 137.1 | 1.01 | 48.0 | 0 | 1 | 0 | 3 | 33.0 | 104.8 |
| variadic: eight doubles, double result | round trip | 287.9 | 287.1 | 1.01 | 48.0 | 0 | 1 | 0 | 9 | 66.5 | 221.4 |
| variadic: eight doubles, none read | argument | 138.9 | 136.1 | 1.03 | 48.0 | 0 | 1 | 0 | 1 | 22.3 | 116.7 |
| string: 16 characters | argument | 103.1 | 102.0 | 1.05 | 56.0 | 0 | 0 | 0 | 0 | 37.7 | 65.4 |
| string: 16 characters | return | 108.9 | 107.9 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 32.8 | 76.1 |
| record: 4 fields | argument | 188.6 | 187.0 | 1.01 | 48.0 | 0 | 0 | 0 | 1 | 135.0 | 53.6 |
| record: 4 fields | return | 284.0 | 279.0 | 1.08 | 96.0 | 1 | 0 | 0 | 1 | 277.8 | 6.2 |
| record: 12 fields | argument | 485.1 | 478.7 | 1.01 | 304.0 | 0 | 0 | 0 | 1 | 537.8 | -52.6 |
| record: 12 fields | return | 738.5 | 731.4 | 1.02 | 160.0 | 1 | 0 | 0 | 1 | 1001.7 | -263.2 |
| record: nested, 48 values | argument | 2211.0 | 2179.5 | 1.04 | 1264.0 | 4 | 0 | 0 | 16 | 2204.3 | 6.7 |
| record: nested, 48 values | return | 3027.1 | 3011.1 | 1.01 | 736.0 | 5 | 0 | 0 | 12 | 4209.7 | -1182.6 |
| dictionary: 4 numbers | argument | 1228.7 | 1224.3 | 1.01 | 808.0 | 1 | 4 | 0 | 15 | 296.6 | 932.2 |
| dictionary: 4 numbers | return | 899.9 | 889.3 | 1.02 | 928.0 | 2 | 4 | 0 | 15 | 353.9 | 546.0 |
| dictionary: 12 numbers | argument | 2768.0 | 2746.0 | 1.00 | 1912.0 | 1 | 12 | 0 | 39 | 792.5 | 1975.5 |
| dictionary: 12 numbers | return | 2206.5 | 2189.1 | 1.01 | 2104.0 | 2 | 12 | 0 | 39 | 1064.2 | 1142.3 |
| array: 100 numbers | argument | 1225.0 | 1221.0 | 1.04 | 824.0 | 1 | 0 | 0 | 4 | 734.9 | 490.0 |
| array: 100 numbers | return | 864.3 | 860.7 | 1.01 | 872.0 | 1 | 0 | 0 | 1 | 2589.0 | -1724.7 |
| array: 1,000 numbers | argument | 9928.1 | 9904.9 | 1.00 | 8024.0 | 1 | 0 | 0 | 4 | 6746.9 | 3181.2 |
| array: 1,000 numbers | return | 6255.4 | 6156.9 | 1.02 | 8072.0 | 1 | 0 | 0 | 1 | 25430.3 | -19174.9 |
| array: 100 strings | argument | 14976.6 | 14816.8 | 1.02 | 4024.0 | 101 | 0 | 0 | 303 | 1562.1 | 13414.5 |
| array: 100 strings | return | 17104.1 | 16221.5 | 1.02 | 12120.0 | 102 | 0 | 0 | 303 | 5084.8 | 12019.3 |
| array: 100 records, 4 fields | argument | 18640.3 | 18558.1 | 1.00 | 5624.0 | 101 | 0 | 0 | 303 | 11442.0 | 7198.3 |
| array: 100 records, 4 fields | return | 26415.3 | 25886.3 | 1.03 | 10520.0 | 102 | 0 | 0 | 303 | 27433.9 | -1018.6 |
| array: 100 mixed values | argument | 13149.9 | 13119.9 | 1.01 | 4280.0 | 34 | 67 | 0 | 403 | 1108.3 | 12041.6 |
| array: 100 mixed values | return | 13848.2 | 13649.1 | 1.05 | 10232.0 | 35 | 67 | 0 | 303 | 3606.9 | 10241.3 |
| binary: ArrayBuffer, 1,024 bytes | argument | 175.9 | 174.9 | 1.05 | 128.0 | 0 | 0 | 0 | 4 | 35.2 | 140.7 |
| binary: ArrayBuffer, 1,024 bytes | return | 274.6 | 273.2 | 1.01 | 120.0 | 1 | 0 | 0 | 3 | 141.9 | 132.8 |
| binary: Uint8Array, 1,024 bytes | argument | 1167.5 | 1161.2 | 1.06 | 600.0 | 5 | 3 | 0 | 28 | 192.1 | 975.4 |
| binary: Uint8Array, 1,024 bytes | return | 1081.6 | 1076.0 | 1.00 | 808.0 | 6 | 4 | 0 | 22 | 245.5 | 836.0 |
| binary: Float32Array, 1,024 bytes | argument | 1165.0 | 1159.5 | 1.01 | 600.0 | 5 | 3 | 0 | 28 | 192.5 | 972.5 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1795.4 | 1781.4 | 1.01 | 1144.0 | 9 | 5 | 0 | 44 | 193.8 | 1601.7 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4517.3 | 4484.4 | 1.02 | 3592.0 | 27 | 14 | 0 | 116 | 190.3 | 4327.0 |
| free-form: dictionary, 20 numbers | argument | 10224.2 | 10179.4 | 1.01 | 7216.0 | 49 | 22 | 0 | 223 | 1266.7 | 8957.5 |
| free-form: list, 100 numbers | argument | 13831.2 | 13684.6 | 1.04 | 10096.0 | 26 | 101 | 0 | 471 | 709.2 | 13122.0 |
| parameter: int | argument | 70.4 | 70.3 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.1 | 43.3 |
| union: first case, int before double | argument | 125.6 | 123.7 | 1.06 | 24.0 | 0 | 0 | 0 | 3 | 28.2 | 97.3 |
| parameter: double | argument | 70.0 | 69.8 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 27.2 | 42.8 |
| union: later case, double after int | argument | 125.5 | 122.8 | 1.08 | 24.0 | 0 | 0 | 0 | 3 | 27.3 | 98.2 |
| parameter: record, 2 fields | argument | 160.4 | 159.8 | 1.01 | 32.0 | 0 | 0 | 0 | 1 | 102.3 | 58.0 |
| union: record picked by fields, second of two | argument | 401.6 | 399.6 | 1.01 | 88.0 | 1 | 1 | 0 | 7 | 100.9 | 300.7 |
| parameter: string, 16 characters | argument | 99.8 | 99.3 | 1.01 | 56.0 | 0 | 0 | 0 | 0 | 36.9 | 62.9 |
| union: string refused by Uri case, taken by string case | argument | 243.9 | 242.0 | 1.01 | 136.0 | 0 | 0 | 0 | 3 | 37.0 | 206.9 |
| parameter: list, 100 numbers | argument | 1226.7 | 1220.7 | 1.05 | 824.0 | 1 | 0 | 0 | 4 | 717.2 | 509.5 |
| union: list case next to record case, 100 numbers | argument | 1559.0 | 1555.3 | 1.00 | 1120.0 | 3 | 1 | 0 | 13 | 708.1 | 851.0 |
| union: list of 100, same-kind cases | argument | 12198.7 | 12144.7 | 1.02 | 3224.0 | 1 | 100 | 0 | 503 | 720.3 | 11478.4 |
| parameter: record, 4 fields | argument | 187.5 | 186.6 | 1.01 | 48.0 | 0 | 0 | 0 | 1 | 133.7 | 53.8 |
| union: TypedArray case before a record case, record argument | argument | 591.8 | 589.6 | 1.02 | 392.0 | 3 | 1 | 0 | 12 | 132.5 | 459.4 |
| union: list case before a record case, record argument | argument | 506.4 | 503.4 | 1.01 | 344.0 | 2 | 1 | 0 | 10 | 133.6 | 372.9 |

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
| function: no arguments | - | 57.3 | 56.6 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 22.0 | 35.3 |
| function: two doubles, double result | round trip | 73.2 | 72.5 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 33.1 | 40.1 |
| function: async, no arguments (testhost executor) | - | 13871.7 | 11563.7 | 1.10 | 1048.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 64.0 | 63.5 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 25.7 | 38.3 |
| primitive: int | round trip | 66.5 | 65.8 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 26.6 | 40.0 |
| primitive: double | round trip | 65.3 | 64.7 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 26.3 | 39.0 |
| variadic: no arguments | - | 89.4 | 88.0 | 1.03 | 48.0 | 0 | 1 | 0 | 1 | 21.9 | 67.6 |
| variadic: two doubles, double result | round trip | 134.4 | 133.6 | 1.05 | 48.0 | 0 | 1 | 0 | 3 | 33.3 | 101.1 |
| variadic: eight doubles, double result | round trip | 264.8 | 263.3 | 1.05 | 48.0 | 0 | 1 | 0 | 9 | 66.1 | 198.7 |
| variadic: eight doubles, none read | argument | 135.3 | 133.2 | 1.08 | 48.0 | 0 | 1 | 0 | 1 | 21.9 | 113.4 |
| string: 16 characters | argument | 97.0 | 95.8 | 1.05 | 56.0 | 0 | 0 | 0 | 0 | 37.9 | 59.1 |
| string: 16 characters | return | 104.5 | 103.0 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 33.4 | 71.1 |
| record: 4 fields | argument | 176.5 | 175.6 | 1.00 | 48.0 | 0 | 0 | 0 | 1 | 134.6 | 41.9 |
| record: 4 fields | return | 263.5 | 262.1 | 1.02 | 96.0 | 1 | 0 | 0 | 1 | 267.4 | -3.9 |
| record: 12 fields | argument | 487.2 | 479.0 | 1.01 | 304.0 | 0 | 0 | 0 | 1 | 537.0 | -49.7 |
| record: 12 fields | return | 715.1 | 707.3 | 1.02 | 160.0 | 1 | 0 | 0 | 1 | 1003.8 | -288.7 |
| record: nested, 48 values | argument | 2223.8 | 2194.0 | 1.05 | 1264.0 | 4 | 0 | 0 | 16 | 2197.1 | 26.7 |
| record: nested, 48 values | return | 3038.6 | 2994.0 | 1.03 | 736.0 | 5 | 0 | 0 | 12 | 4267.5 | -1228.9 |
| dictionary: 4 numbers | argument | 1353.3 | 1316.2 | 1.03 | 808.0 | 1 | 4 | 0 | 15 | 300.4 | 1052.9 |
| dictionary: 4 numbers | return | 1062.5 | 1024.9 | 1.02 | 928.0 | 2 | 4 | 0 | 15 | 356.2 | 706.3 |
| dictionary: 12 numbers | argument | 2822.6 | 2795.8 | 1.04 | 1912.0 | 1 | 12 | 0 | 39 | 787.1 | 2035.5 |
| dictionary: 12 numbers | return | 2412.3 | 2397.2 | 1.02 | 2104.0 | 2 | 12 | 0 | 39 | 1065.3 | 1347.0 |
| array: 100 numbers | argument | 1207.4 | 1203.1 | 1.00 | 824.0 | 1 | 0 | 0 | 4 | 711.7 | 495.8 |
| array: 100 numbers | return | 843.3 | 839.5 | 1.00 | 872.0 | 1 | 0 | 0 | 1 | 2633.4 | -1790.2 |
| array: 1,000 numbers | argument | 9954.3 | 9927.0 | 1.02 | 8024.0 | 1 | 0 | 0 | 4 | 6754.1 | 3200.2 |
| array: 1,000 numbers | return | 6286.9 | 6178.2 | 1.04 | 8072.0 | 1 | 0 | 0 | 1 | 25455.2 | -19168.2 |
| array: 100 strings | argument | 14558.0 | 14124.3 | 1.02 | 4024.0 | 101 | 0 | 0 | 303 | 1559.5 | 12998.4 |
| array: 100 strings | return | 17258.5 | 17169.3 | 1.02 | 12120.0 | 102 | 0 | 0 | 303 | 5080.0 | 12178.5 |
| array: 100 records, 4 fields | argument | 17488.5 | 17342.8 | 1.06 | 5624.0 | 101 | 0 | 0 | 303 | 11455.4 | 6033.1 |
| array: 100 records, 4 fields | return | 25797.0 | 25441.8 | 1.02 | 10520.0 | 102 | 0 | 0 | 303 | 27597.4 | -1800.5 |
| array: 100 mixed values | argument | 13098.9 | 13021.1 | 1.02 | 4280.0 | 34 | 67 | 0 | 403 | 1112.9 | 11986.0 |
| array: 100 mixed values | return | 13927.0 | 13786.7 | 1.02 | 10232.0 | 35 | 67 | 0 | 303 | 3537.2 | 10389.8 |
| binary: ArrayBuffer, 1,024 bytes | argument | 166.6 | 164.4 | 1.03 | 128.0 | 0 | 0 | 0 | 4 | 35.2 | 131.4 |
| binary: ArrayBuffer, 1,024 bytes | return | 262.9 | 261.1 | 1.01 | 120.0 | 1 | 0 | 0 | 3 | 142.8 | 120.0 |
| binary: Uint8Array, 1,024 bytes | argument | 1141.4 | 1127.5 | 1.04 | 600.0 | 5 | 3 | 0 | 28 | 194.4 | 947.1 |
| binary: Uint8Array, 1,024 bytes | return | 1092.5 | 1078.7 | 1.03 | 808.0 | 6 | 4 | 0 | 22 | 245.2 | 847.3 |
| binary: Float32Array, 1,024 bytes | argument | 1133.6 | 1127.0 | 1.04 | 600.0 | 5 | 3 | 0 | 28 | 192.9 | 940.7 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1821.9 | 1766.1 | 1.09 | 1144.0 | 9 | 5 | 0 | 44 | 194.3 | 1627.6 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4448.1 | 4415.5 | 1.01 | 3592.0 | 27 | 14 | 0 | 116 | 193.2 | 4254.9 |
| free-form: dictionary, 20 numbers | argument | 10412.0 | 10376.9 | 1.01 | 7216.0 | 49 | 22 | 0 | 223 | 1272.4 | 9139.6 |
| free-form: list, 100 numbers | argument | 13738.7 | 13630.5 | 1.00 | 10096.0 | 26 | 101 | 0 | 471 | 709.4 | 13029.3 |
| parameter: int | argument | 65.0 | 64.7 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.4 | 37.6 |
| union: first case, int before double | argument | 113.0 | 112.4 | 1.02 | 24.0 | 0 | 0 | 0 | 3 | 27.4 | 85.6 |
| parameter: double | argument | 65.0 | 64.3 | 1.08 | 0.0 | 0 | 0 | 0 | 0 | 27.3 | 37.7 |
| union: later case, double after int | argument | 112.5 | 111.2 | 1.04 | 24.0 | 0 | 0 | 0 | 3 | 27.4 | 85.2 |
| parameter: record, 2 fields | argument | 146.7 | 146.3 | 1.01 | 32.0 | 0 | 0 | 0 | 1 | 101.4 | 45.2 |
| union: record picked by fields, second of two | argument | 388.6 | 373.0 | 1.01 | 88.0 | 1 | 1 | 0 | 7 | 102.1 | 286.6 |
| parameter: string, 16 characters | argument | 95.1 | 94.5 | 1.00 | 56.0 | 0 | 0 | 0 | 0 | 37.2 | 57.9 |
| union: string refused by Uri case, taken by string case | argument | 239.3 | 237.3 | 1.02 | 136.0 | 0 | 0 | 0 | 3 | 37.4 | 202.0 |
| parameter: list, 100 numbers | argument | 1206.2 | 1201.7 | 1.00 | 824.0 | 1 | 0 | 0 | 4 | 709.5 | 496.7 |
| union: list case next to record case, 100 numbers | argument | 1528.0 | 1521.3 | 1.04 | 1120.0 | 3 | 1 | 0 | 13 | 709.3 | 818.7 |
| union: list of 100, same-kind cases | argument | 12395.6 | 12301.5 | 1.01 | 3224.0 | 1 | 100 | 0 | 503 | 710.4 | 11685.1 |
| parameter: record, 4 fields | argument | 183.8 | 174.9 | 1.01 | 48.0 | 0 | 0 | 0 | 1 | 134.1 | 49.7 |
| union: TypedArray case before a record case, record argument | argument | 584.9 | 584.2 | 1.03 | 392.0 | 3 | 1 | 0 | 12 | 134.0 | 450.9 |
| union: list case before a record case, record argument | argument | 488.9 | 486.8 | 1.00 | 344.0 | 2 | 1 | 0 | 10 | 136.3 | 352.7 |

async rows use the testhost executor
```

The async row includes the promise bookkeeping of the driver and has no control
row. It creates 2 linked handles, the promise as a value and the retained return
value, and 1 unlinked handle, the `undefined` that resolves the promise. Its time
varies more between runs than the sync rows do.

## What The Snapshot Shows

All numbers in this list are from the NativeAOT table.

- The empty driver loop costs 6.9 ns per iteration. A call with no
  arguments and no result takes 62.4 ns, of which 40.5 ns is above the native
  control.
- The function rows with no arguments, two doubles, and a boolean, int, or
  double allocate no managed memory. They create no counted handle and make no ABI
  call.
- A function without a signature that returns `undefined` takes 89.3 ns. With 8
  numbers that it does not read, it takes 138.9 ns.
- An array of numbers makes 4 ABI calls as an argument and 1 as a return value, with
  100 and with 1,000 numbers. It creates no handle for an element. An array of 100
  strings makes 303 ABI calls, and it takes 12 times as long as an argument.
- A record makes 1 ABI call with 4 fields and with 12 fields, as an argument and as
  a return value. It creates no handle for a field. A record field that is a record
  needs its own calls.
- A dictionary of 4 numbers takes 6.5 times as long as a record of 4 numbers as an
  argument. Each key of a dictionary needs its own calls.
- In 10 record rows, in the 5 rows that pass only a list of numbers, and in the
  `ArrayBuffer` return row, the bridge time is smaller than the native control time. In
  every other row with a control, it is larger. The native control sets each element of
  a returned array by its index, and the bridge adds 64 elements in one engine call. So
  the bridge time of these return rows is negative.
- On the sync rows, NativeAOT and RyuJIT differ by at most 19 percent. The two
  tables are one run each, so a smaller difference says nothing.

## Binary Arguments On A Runtime Without The Detached Check

The decode of a binary argument calls the detached check twice, in
`retainArrayBuffer` and in `tryGetMutableBuffer` in `ExpoJsiBridge.cpp`, through
`isArrayBufferDetached` in `ArrayBufferCapabilities.h`. The pinned Hermes
implements `jsi::Runtime::detached`, so the check returns a value. A runtime
that does not implement it throws an error that says the operation is "not
supported". The helper catches it and treats the buffer as not detached, so each
decode on such a runtime throws and catches two C++ exceptions. A measurement
on a Hermes without the method gave 48,733.6 ns for the `ArrayBuffer` argument
row, about the same at 0, 16, 1,024, and 16,384 bytes.
