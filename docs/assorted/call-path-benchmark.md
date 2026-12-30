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
| JS: empty driver loop | - | 6.8 | 6.7 | 1.02 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 63.2 | 62.9 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 21.8 | 41.4 |
| function: two doubles, double result | round trip | 80.5 | 80.1 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 32.0 | 48.5 |
| function: async, no arguments (testhost executor) | - | 15234.6 | 13807.4 | 1.04 | 1000.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 72.7 | 72.5 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 26.4 | 46.4 |
| primitive: int | round trip | 74.7 | 73.0 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 26.5 | 48.2 |
| primitive: double | round trip | 73.2 | 72.4 | 1.00 | 0.0 | 0 | 0 | 0 | 0 | 26.2 | 46.9 |
| variadic: no arguments | - | 96.0 | 94.0 | 1.02 | 48.0 | 0 | 1 | 0 | 1 | 21.9 | 74.2 |
| variadic: two doubles, double result | round trip | 141.8 | 140.6 | 1.12 | 48.0 | 0 | 1 | 0 | 3 | 32.3 | 109.5 |
| variadic: eight doubles, double result | round trip | 285.3 | 282.8 | 1.01 | 48.0 | 0 | 1 | 0 | 9 | 65.4 | 219.8 |
| variadic: eight doubles, none read | argument | 139.8 | 138.6 | 1.00 | 48.0 | 0 | 1 | 0 | 1 | 21.9 | 117.9 |
| string: 16 characters | argument | 104.7 | 104.6 | 1.00 | 56.0 | 0 | 0 | 0 | 0 | 37.8 | 66.9 |
| string: 16 characters | return | 108.6 | 108.2 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 35.5 | 73.2 |
| record: 4 fields | argument | 190.2 | 187.6 | 1.02 | 48.0 | 0 | 0 | 0 | 1 | 137.4 | 52.8 |
| record: 4 fields | return | 279.5 | 276.5 | 1.03 | 96.0 | 1 | 0 | 0 | 1 | 277.5 | 2.0 |
| record: 12 fields | argument | 485.8 | 482.3 | 1.01 | 304.0 | 0 | 0 | 0 | 1 | 544.4 | -58.6 |
| record: 12 fields | return | 746.4 | 727.6 | 1.03 | 160.0 | 1 | 0 | 0 | 1 | 1009.0 | -262.6 |
| record: nested, 48 values | argument | 2230.9 | 2214.9 | 1.01 | 1264.0 | 4 | 0 | 0 | 16 | 2194.6 | 36.3 |
| record: nested, 48 values | return | 3011.8 | 2983.7 | 1.01 | 736.0 | 5 | 0 | 0 | 12 | 4219.8 | -1208.0 |
| dictionary: 4 numbers | argument | 1235.4 | 1229.2 | 1.01 | 808.0 | 1 | 4 | 0 | 15 | 297.5 | 937.8 |
| dictionary: 4 numbers | return | 907.7 | 905.3 | 1.01 | 928.0 | 2 | 4 | 0 | 15 | 356.5 | 551.2 |
| dictionary: 12 numbers | argument | 2774.1 | 2761.7 | 1.01 | 1912.0 | 1 | 12 | 0 | 39 | 793.7 | 1980.4 |
| dictionary: 12 numbers | return | 2233.1 | 2211.1 | 1.01 | 2104.0 | 2 | 12 | 0 | 39 | 1057.8 | 1175.4 |
| array: 100 numbers | argument | 8348.8 | 8275.3 | 1.02 | 824.0 | 1 | 100 | 0 | 303 | 725.9 | 7622.8 |
| array: 100 numbers | return | 10541.3 | 10394.8 | 1.01 | 5720.0 | 2 | 100 | 0 | 303 | 2594.5 | 7946.8 |
| array: 1,000 numbers | argument | 84146.2 | 82709.3 | 1.03 | 8024.0 | 1 | 1000 | 0 | 3003 | 6819.5 | 77326.6 |
| array: 1,000 numbers | return | 102662.6 | 101000.8 | 1.02 | 56120.0 | 2 | 1000 | 0 | 3003 | 25474.3 | 77188.3 |
| array: 100 strings | argument | 14762.5 | 14722.1 | 1.03 | 4024.0 | 101 | 0 | 0 | 303 | 1557.7 | 13204.8 |
| array: 100 strings | return | 16424.5 | 16304.7 | 1.04 | 12120.0 | 102 | 0 | 0 | 303 | 5088.2 | 11336.3 |
| array: 100 records, 4 fields | argument | 18679.9 | 18566.3 | 1.01 | 5624.0 | 101 | 0 | 0 | 303 | 11421.1 | 7258.8 |
| array: 100 records, 4 fields | return | 26496.6 | 26207.1 | 1.02 | 10520.0 | 102 | 0 | 0 | 303 | 27510.7 | -1014.1 |
| array: 100 mixed values | argument | 13122.7 | 13069.8 | 1.01 | 4280.0 | 34 | 67 | 0 | 403 | 1107.1 | 12015.7 |
| array: 100 mixed values | return | 13768.2 | 13517.0 | 1.02 | 10232.0 | 35 | 67 | 0 | 303 | 3572.3 | 10195.9 |
| binary: ArrayBuffer, 1,024 bytes | argument | 196.4 | 195.6 | 1.01 | 592.0 | 0 | 0 | 0 | 4 | 35.3 | 161.1 |
| binary: ArrayBuffer, 1,024 bytes | return | 284.8 | 269.1 | 1.00 | 120.0 | 1 | 0 | 0 | 3 | 142.4 | 142.5 |
| binary: Uint8Array, 1,024 bytes | argument | 1190.9 | 1182.1 | 1.01 | 1064.0 | 5 | 3 | 0 | 28 | 193.7 | 997.2 |
| binary: Uint8Array, 1,024 bytes | return | 1086.7 | 1077.3 | 1.01 | 808.0 | 6 | 4 | 0 | 22 | 248.0 | 838.8 |
| binary: Float32Array, 1,024 bytes | argument | 1198.9 | 1191.0 | 1.03 | 1064.0 | 5 | 3 | 0 | 28 | 193.0 | 1005.9 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1842.4 | 1840.4 | 1.01 | 1608.0 | 9 | 5 | 0 | 44 | 192.8 | 1649.6 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4628.3 | 4580.4 | 1.04 | 4056.0 | 27 | 14 | 0 | 116 | 194.2 | 4434.1 |
| free-form: dictionary, 20 numbers | argument | 10354.5 | 10308.8 | 1.01 | 7216.0 | 49 | 22 | 0 | 223 | 1268.7 | 9085.8 |
| free-form: list, 100 numbers | argument | 13959.5 | 13822.9 | 1.04 | 10096.0 | 26 | 101 | 0 | 471 | 709.8 | 13249.7 |
| parameter: int | argument | 72.7 | 72.5 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 28.3 | 44.4 |
| union: first case, int before double | argument | 129.7 | 125.9 | 1.04 | 24.0 | 0 | 0 | 0 | 3 | 27.4 | 102.3 |
| parameter: double | argument | 72.7 | 72.3 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 27.3 | 45.3 |
| union: later case, double after int | argument | 126.2 | 124.6 | 1.02 | 24.0 | 0 | 0 | 0 | 3 | 27.4 | 98.8 |
| parameter: record, 2 fields | argument | 161.8 | 160.2 | 1.02 | 32.0 | 0 | 0 | 0 | 1 | 106.1 | 55.6 |
| union: record picked by fields, second of two | argument | 401.5 | 399.5 | 1.01 | 88.0 | 1 | 1 | 0 | 7 | 106.0 | 295.5 |
| parameter: string, 16 characters | argument | 103.2 | 102.1 | 1.01 | 56.0 | 0 | 0 | 0 | 0 | 37.2 | 66.1 |
| union: string refused by Uri case, taken by string case | argument | 258.0 | 256.0 | 1.01 | 136.0 | 0 | 0 | 0 | 3 | 37.1 | 220.8 |
| parameter: list, 100 numbers | argument | 8409.4 | 8353.8 | 1.02 | 824.0 | 1 | 100 | 0 | 303 | 740.4 | 7669.0 |
| union: list case next to record case, 100 numbers | argument | 8809.3 | 8651.7 | 1.01 | 1120.0 | 3 | 101 | 0 | 312 | 708.8 | 8100.5 |
| union: list of 100, same-kind cases | argument | 12260.9 | 12042.6 | 1.04 | 3224.0 | 1 | 100 | 0 | 503 | 710.0 | 11550.9 |
| parameter: record, 4 fields | argument | 187.2 | 185.4 | 1.01 | 48.0 | 0 | 0 | 0 | 1 | 135.1 | 52.1 |
| union: TypedArray case before a record case, record argument | argument | 603.6 | 600.6 | 1.04 | 392.0 | 3 | 1 | 0 | 12 | 135.2 | 468.4 |
| union: list case before a record case, record argument | argument | 511.4 | 510.0 | 1.01 | 344.0 | 2 | 1 | 0 | 10 | 135.4 | 376.1 |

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
| JS: empty driver loop | - | 6.8 | 6.7 | 1.12 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 56.7 | 56.0 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 22.6 | 34.1 |
| function: two doubles, double result | round trip | 75.8 | 72.2 | 1.10 | 0.0 | 0 | 0 | 0 | 0 | 32.0 | 43.8 |
| function: async, no arguments (testhost executor) | - | 14065.1 | 13061.2 | 1.07 | 1048.1 | 2 | 1 | 0 | 9 | - | - |
| primitive: boolean | round trip | 63.3 | 62.8 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 25.7 | 37.6 |
| primitive: int | round trip | 65.7 | 65.4 | 1.02 | 0.0 | 0 | 0 | 0 | 0 | 27.4 | 38.2 |
| primitive: double | round trip | 65.7 | 64.5 | 1.01 | 0.0 | 0 | 0 | 0 | 0 | 26.3 | 39.4 |
| variadic: no arguments | - | 87.1 | 86.2 | 1.06 | 48.0 | 0 | 1 | 0 | 1 | 21.8 | 65.3 |
| variadic: two doubles, double result | round trip | 133.0 | 130.2 | 1.03 | 48.0 | 0 | 1 | 0 | 3 | 32.2 | 100.8 |
| variadic: eight doubles, double result | round trip | 260.9 | 256.4 | 1.03 | 48.0 | 0 | 1 | 0 | 9 | 66.3 | 194.6 |
| variadic: eight doubles, none read | argument | 132.4 | 131.8 | 1.08 | 48.0 | 0 | 1 | 0 | 1 | 21.8 | 110.6 |
| string: 16 characters | argument | 98.0 | 97.4 | 1.04 | 56.0 | 0 | 0 | 0 | 0 | 37.7 | 60.3 |
| string: 16 characters | return | 103.3 | 102.6 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 33.0 | 70.3 |
| record: 4 fields | argument | 178.1 | 175.1 | 1.03 | 48.0 | 0 | 0 | 0 | 1 | 135.9 | 42.3 |
| record: 4 fields | return | 263.7 | 262.1 | 1.01 | 96.0 | 1 | 0 | 0 | 1 | 272.5 | -8.7 |
| record: 12 fields | argument | 494.3 | 480.4 | 1.03 | 304.0 | 0 | 0 | 0 | 1 | 538.6 | -44.3 |
| record: 12 fields | return | 723.6 | 706.9 | 1.04 | 160.0 | 1 | 0 | 0 | 1 | 999.6 | -276.0 |
| record: nested, 48 values | argument | 2201.8 | 2185.2 | 1.02 | 1264.0 | 4 | 0 | 0 | 16 | 2203.3 | -1.5 |
| record: nested, 48 values | return | 2967.5 | 2941.1 | 1.02 | 736.0 | 5 | 0 | 0 | 12 | 4235.6 | -1268.1 |
| dictionary: 4 numbers | argument | 1310.8 | 1303.6 | 1.01 | 808.0 | 1 | 4 | 0 | 15 | 301.9 | 1009.0 |
| dictionary: 4 numbers | return | 1029.7 | 1021.6 | 1.03 | 928.0 | 2 | 4 | 0 | 15 | 352.2 | 677.5 |
| dictionary: 12 numbers | argument | 2791.1 | 2784.2 | 1.01 | 1912.0 | 1 | 12 | 0 | 39 | 793.4 | 1997.7 |
| dictionary: 12 numbers | return | 2409.5 | 2388.9 | 1.04 | 2104.0 | 2 | 12 | 0 | 39 | 1064.4 | 1345.0 |
| array: 100 numbers | argument | 7556.3 | 7447.1 | 1.01 | 824.0 | 1 | 100 | 0 | 303 | 708.1 | 6848.2 |
| array: 100 numbers | return | 10400.2 | 10253.6 | 1.04 | 5720.0 | 2 | 100 | 0 | 303 | 2599.7 | 7800.5 |
| array: 1,000 numbers | argument | 77446.7 | 75901.4 | 1.02 | 8024.0 | 1 | 1000 | 0 | 3003 | 6739.7 | 70707.0 |
| array: 1,000 numbers | return | 101438.3 | 99869.4 | 1.01 | 56120.0 | 2 | 1000 | 0 | 3003 | 25422.2 | 76016.0 |
| array: 100 strings | argument | 14109.2 | 13970.8 | 1.02 | 4024.0 | 101 | 0 | 0 | 303 | 1560.9 | 12548.3 |
| array: 100 strings | return | 17224.9 | 17150.1 | 1.00 | 12120.0 | 102 | 0 | 0 | 303 | 5141.7 | 12083.2 |
| array: 100 records, 4 fields | argument | 17471.1 | 17261.8 | 1.02 | 5624.0 | 101 | 0 | 0 | 303 | 11572.3 | 5898.8 |
| array: 100 records, 4 fields | return | 26209.7 | 26065.0 | 1.04 | 10520.0 | 102 | 0 | 0 | 303 | 27829.9 | -1620.1 |
| array: 100 mixed values | argument | 13311.9 | 12992.7 | 1.03 | 4280.0 | 34 | 67 | 0 | 403 | 1105.2 | 12206.7 |
| array: 100 mixed values | return | 13732.5 | 13634.8 | 1.02 | 10232.0 | 35 | 67 | 0 | 303 | 3561.8 | 10170.7 |
| binary: ArrayBuffer, 1,024 bytes | argument | 191.0 | 190.1 | 1.04 | 592.0 | 0 | 0 | 0 | 4 | 36.4 | 154.6 |
| binary: ArrayBuffer, 1,024 bytes | return | 263.6 | 262.3 | 1.01 | 120.0 | 1 | 0 | 0 | 3 | 140.9 | 122.7 |
| binary: Uint8Array, 1,024 bytes | argument | 1158.8 | 1155.9 | 1.00 | 1064.0 | 5 | 3 | 0 | 28 | 191.5 | 967.3 |
| binary: Uint8Array, 1,024 bytes | return | 1075.1 | 1070.3 | 1.01 | 808.0 | 6 | 4 | 0 | 22 | 242.9 | 832.1 |
| binary: Float32Array, 1,024 bytes | argument | 1155.8 | 1151.2 | 1.01 | 1064.0 | 5 | 3 | 0 | 28 | 192.4 | 963.4 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1774.9 | 1755.7 | 1.01 | 1608.0 | 9 | 5 | 0 | 44 | 194.1 | 1580.9 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4462.3 | 4427.1 | 1.01 | 4056.0 | 27 | 14 | 0 | 116 | 196.7 | 4265.6 |
| free-form: dictionary, 20 numbers | argument | 10392.2 | 10251.2 | 1.01 | 7216.0 | 49 | 22 | 0 | 223 | 1285.3 | 9106.9 |
| free-form: list, 100 numbers | argument | 13766.0 | 13717.3 | 1.01 | 10096.0 | 26 | 101 | 0 | 471 | 710.1 | 13055.9 |
| parameter: int | argument | 65.1 | 64.3 | 1.05 | 0.0 | 0 | 0 | 0 | 0 | 27.2 | 37.9 |
| union: first case, int before double | argument | 115.3 | 114.3 | 1.01 | 24.0 | 0 | 0 | 0 | 3 | 27.2 | 88.1 |
| parameter: double | argument | 64.5 | 63.7 | 1.03 | 0.0 | 0 | 0 | 0 | 0 | 27.3 | 37.2 |
| union: later case, double after int | argument | 113.2 | 112.7 | 1.01 | 24.0 | 0 | 0 | 0 | 3 | 27.3 | 85.9 |
| parameter: record, 2 fields | argument | 147.8 | 146.5 | 1.02 | 32.0 | 0 | 0 | 0 | 1 | 102.3 | 45.5 |
| union: record picked by fields, second of two | argument | 372.6 | 370.9 | 1.01 | 88.0 | 1 | 1 | 0 | 7 | 101.8 | 270.8 |
| parameter: string, 16 characters | argument | 95.6 | 95.4 | 1.01 | 56.0 | 0 | 0 | 0 | 0 | 37.1 | 58.5 |
| union: string refused by Uri case, taken by string case | argument | 239.2 | 237.2 | 1.05 | 136.0 | 0 | 0 | 0 | 3 | 37.8 | 201.4 |
| parameter: list, 100 numbers | argument | 7633.3 | 7553.8 | 1.01 | 824.0 | 1 | 100 | 0 | 303 | 722.3 | 6911.0 |
| union: list case next to record case, 100 numbers | argument | 7841.1 | 7775.4 | 1.02 | 1120.0 | 3 | 101 | 0 | 312 | 708.7 | 7132.4 |
| union: list of 100, same-kind cases | argument | 12579.7 | 12481.8 | 1.00 | 3224.0 | 1 | 100 | 0 | 503 | 709.1 | 11870.6 |
| parameter: record, 4 fields | argument | 174.4 | 173.3 | 1.01 | 48.0 | 0 | 0 | 0 | 1 | 134.0 | 40.5 |
| union: TypedArray case before a record case, record argument | argument | 584.2 | 580.4 | 1.03 | 392.0 | 3 | 1 | 0 | 12 | 133.6 | 450.6 |
| union: list case before a record case, record argument | argument | 489.3 | 486.6 | 1.01 | 344.0 | 2 | 1 | 0 | 10 | 133.8 | 355.6 |

async rows use the testhost executor
```

The async row includes the promise bookkeeping of the driver and has no control
row. It creates 2 linked handles, the promise as a value and the retained return
value, and 1 unlinked handle, the `undefined` that resolves the promise. Its time
varies more between runs than the sync rows do.

## What The Snapshot Shows

All numbers in this list are from the NativeAOT table.

- The empty driver loop costs 6.8 ns per iteration. A call with no
  arguments and no result takes 63.2 ns, of which 41.4 ns is above the native
  control.
- The function rows with no arguments, two doubles, and a boolean, int, or
  double allocate no managed memory. They create no counted handle and make no ABI
  call.
- A function without a signature that returns `undefined` takes 96.0 ns. With 8
  numbers that it does not read, it takes 139.8 ns.
- An array of 100 numbers makes 303 ABI calls as an argument and as a return
  value, and an array of 1,000 numbers makes 3,003.
- A record makes 1 ABI call with 4 fields and with 12 fields, as an argument and as
  a return value. It creates no handle for a field. A record field that is a record
  needs its own calls.
- A dictionary of 4 numbers takes 6.5 times as long as a record of 4 numbers as an
  argument. Each key of a dictionary needs its own calls.
- In 10 record rows, the bridge time is smaller than the native control time. In
  every other row with a control, it is larger.
- On the sync rows, NativeAOT and RyuJIT differ by at most 15 percent. The two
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
