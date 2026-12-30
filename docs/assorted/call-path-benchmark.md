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
| JS: empty driver loop | - | 6.9 | 6.9 | 1.02 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 143.2 | 141.1 | 1.03 | 152.0 | 0 | 1 | 0 | 3 | 21.8 | 121.4 |
| function: two doubles, double result | round trip | 284.3 | 280.9 | 1.01 | 152.0 | 0 | 1 | 2 | 7 | 32.0 | 252.3 |
| function: async, no arguments (testhost executor) | - | 14520.8 | 12179.3 | 1.09 | 1223.9 | 2 | 1 | 0 | 11 | - | - |
| primitive: boolean | round trip | 227.4 | 219.6 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 25.7 | 201.6 |
| primitive: int | round trip | 213.9 | 212.3 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 27.5 | 186.3 |
| primitive: double | round trip | 212.1 | 211.2 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 26.5 | 185.6 |
| string: 16 characters | argument | 269.2 | 268.7 | 1.01 | 208.0 | 0 | 1 | 1 | 5 | 38.9 | 230.3 |
| string: 16 characters | return | 196.8 | 194.8 | 1.01 | 192.0 | 1 | 0 | 0 | 3 | 32.8 | 164.0 |
| record: 4 fields | argument | 856.6 | 850.8 | 1.00 | 504.0 | 1 | 5 | 1 | 22 | 139.6 | 717.0 |
| record: 4 fields | return | 764.2 | 760.6 | 1.01 | 568.0 | 2 | 4 | 0 | 17 | 270.5 | 493.8 |
| record: 12 fields | argument | 2590.8 | 2520.3 | 1.10 | 1168.0 | 7 | 7 | 1 | 54 | 547.3 | 2043.5 |
| record: 12 fields | return | 2289.4 | 2270.9 | 1.04 | 1464.0 | 8 | 6 | 0 | 41 | 1018.8 | 1270.6 |
| record: nested, 48 values | argument | 9972.8 | 9924.8 | 1.06 | 4224.0 | 33 | 25 | 1 | 218 | 2109.3 | 7863.5 |
| record: nested, 48 values | return | 9305.1 | 9247.1 | 1.01 | 5816.0 | 34 | 24 | 0 | 169 | 4160.8 | 5144.3 |
| dictionary: 4 numbers | argument | 1394.3 | 1378.2 | 1.01 | 1136.0 | 1 | 5 | 1 | 19 | 302.3 | 1092.0 |
| dictionary: 4 numbers | return | 1007.3 | 1003.9 | 1.00 | 1032.0 | 2 | 4 | 1 | 19 | 356.1 | 651.2 |
| dictionary: 12 numbers | argument | 2997.6 | 2964.8 | 1.01 | 2392.0 | 1 | 13 | 1 | 43 | 790.6 | 2207.0 |
| dictionary: 12 numbers | return | 2392.8 | 2372.7 | 1.01 | 2208.0 | 2 | 12 | 1 | 43 | 1135.7 | 1257.2 |
| array: 100 numbers | argument | 9005.5 | 8921.4 | 1.05 | 3168.0 | 1 | 101 | 1 | 307 | 710.6 | 8294.9 |
| array: 100 numbers | return | 10663.7 | 10596.0 | 1.04 | 5824.0 | 2 | 100 | 1 | 307 | 2695.3 | 7968.4 |
| array: 1,000 numbers | argument | 87605.8 | 86697.6 | 1.01 | 24776.0 | 1 | 1001 | 1 | 3007 | 6873.4 | 80732.4 |
| array: 1,000 numbers | return | 101613.1 | 101245.6 | 1.00 | 56224.0 | 2 | 1000 | 1 | 3007 | 26404.7 | 75208.4 |
| array: 100 strings | argument | 15491.2 | 15449.0 | 1.01 | 6368.0 | 101 | 1 | 1 | 307 | 1659.7 | 13831.4 |
| array: 100 strings | return | 16688.1 | 16577.2 | 1.01 | 12224.0 | 102 | 0 | 1 | 307 | 5217.7 | 11470.3 |
| array: 100 records, 4 fields | argument | 71531.5 | 70746.7 | 1.02 | 35176.0 | 201 | 401 | 1 | 2007 | 11311.6 | 60220.0 |
| array: 100 records, 4 fields | return | 71998.7 | 71873.7 | 1.01 | 47424.0 | 202 | 400 | 1 | 1707 | 26101.4 | 45897.3 |
| array: 100 mixed values | argument | 13980.4 | 13837.8 | 1.03 | 6624.0 | 34 | 68 | 1 | 407 | 1141.0 | 12839.4 |
| array: 100 mixed values | return | 13829.2 | 13697.5 | 1.01 | 10336.0 | 35 | 67 | 1 | 307 | 3579.0 | 10250.2 |
| binary: ArrayBuffer, 1,024 bytes | argument | 334.7 | 325.9 | 1.02 | 736.0 | 0 | 1 | 1 | 8 | 36.7 | 298.0 |
| binary: ArrayBuffer, 1,024 bytes | return | 366.2 | 364.8 | 1.00 | 224.0 | 1 | 0 | 1 | 7 | 150.5 | 215.7 |
| binary: Uint8Array, 1,024 bytes | argument | 1389.9 | 1382.1 | 1.01 | 1296.0 | 5 | 4 | 1 | 32 | 200.2 | 1189.7 |
| binary: Uint8Array, 1,024 bytes | return | 1191.8 | 1176.7 | 1.03 | 912.0 | 6 | 4 | 1 | 26 | 249.1 | 942.8 |
| binary: Float32Array, 1,024 bytes | argument | 1399.5 | 1392.4 | 1.00 | 1296.0 | 5 | 4 | 1 | 32 | 191.8 | 1207.6 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 2041.4 | 2037.7 | 1.00 | 1840.0 | 9 | 6 | 1 | 48 | 190.6 | 1850.8 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4816.2 | 4798.6 | 1.01 | 4288.0 | 27 | 15 | 1 | 120 | 194.8 | 4621.4 |
| free-form: dictionary, 20 numbers | argument | 10580.4 | 10500.9 | 1.04 | 7368.0 | 49 | 23 | 1 | 227 | 1273.3 | 9307.0 |
| free-form: list, 100 numbers | argument | 14273.1 | 14175.4 | 1.01 | 10248.0 | 26 | 102 | 1 | 475 | 711.2 | 13562.0 |
| parameter: int | argument | 211.7 | 210.7 | 1.00 | 152.0 | 0 | 1 | 1 | 5 | 28.3 | 183.4 |
| union: first case, int before double | argument | 246.0 | 243.9 | 1.05 | 176.0 | 0 | 1 | 1 | 7 | 27.4 | 218.6 |
| parameter: double | argument | 213.9 | 211.0 | 1.03 | 152.0 | 0 | 1 | 1 | 5 | 28.4 | 185.5 |
| union: later case, double after int | argument | 245.8 | 244.0 | 1.10 | 176.0 | 0 | 1 | 1 | 7 | 27.4 | 218.4 |
| parameter: record, 2 fields | argument | 600.7 | 598.0 | 1.01 | 336.0 | 1 | 3 | 1 | 14 | 102.6 | 498.1 |
| union: record picked by fields, second of two | argument | 871.5 | 865.6 | 1.01 | 480.0 | 2 | 4 | 1 | 20 | 102.6 | 768.9 |
| parameter: string, 16 characters | argument | 263.1 | 262.2 | 1.01 | 208.0 | 0 | 1 | 1 | 5 | 38.2 | 224.9 |
| union: string refused by Uri case, taken by string case | argument | 362.4 | 359.9 | 1.01 | 288.0 | 0 | 1 | 1 | 7 | 38.4 | 324.1 |
| parameter: list, 100 numbers | argument | 9007.1 | 8951.9 | 1.01 | 3168.0 | 1 | 101 | 1 | 307 | 710.7 | 8296.5 |
| union: list case next to record case, 100 numbers | argument | 9456.4 | 9345.2 | 1.03 | 3464.0 | 3 | 102 | 1 | 316 | 709.8 | 8746.6 |
| union: list of 100, same-kind cases | argument | 12955.9 | 12863.4 | 1.03 | 5568.0 | 1 | 101 | 1 | 507 | 710.7 | 12245.2 |
| parameter: record, 4 fields | argument | 849.6 | 843.7 | 1.05 | 504.0 | 1 | 5 | 1 | 22 | 134.0 | 715.6 |
| union: TypedArray case before a record case, record argument | argument | 1271.5 | 1267.2 | 1.02 | 848.0 | 4 | 6 | 1 | 33 | 133.2 | 1138.3 |
| union: list case before a record case, record argument | argument | 1187.2 | 1183.7 | 1.01 | 800.0 | 3 | 6 | 1 | 31 | 133.1 | 1054.1 |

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
| JS: empty driver loop | - | 6.9 | 6.9 | 1.02 | 0.0 | - | - | - | - | - | - |
| function: no arguments | - | 141.0 | 138.5 | 1.01 | 152.0 | 0 | 1 | 0 | 3 | 21.8 | 119.2 |
| function: two doubles, double result | round trip | 262.5 | 259.5 | 1.01 | 152.0 | 0 | 1 | 2 | 7 | 31.9 | 230.5 |
| function: async, no arguments (testhost executor) | - | 15010.5 | 14025.6 | 1.02 | 1272.1 | 2 | 1 | 0 | 11 | - | - |
| primitive: boolean | round trip | 211.5 | 208.7 | 1.01 | 152.0 | 0 | 1 | 1 | 5 | 25.6 | 185.9 |
| primitive: int | round trip | 206.0 | 203.5 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 27.8 | 178.2 |
| primitive: double | round trip | 207.2 | 200.8 | 1.04 | 152.0 | 0 | 1 | 1 | 5 | 26.5 | 180.6 |
| string: 16 characters | argument | 260.8 | 254.9 | 1.01 | 208.0 | 0 | 1 | 1 | 5 | 38.4 | 222.4 |
| string: 16 characters | return | 197.0 | 195.9 | 1.04 | 192.0 | 1 | 0 | 0 | 3 | 34.5 | 162.5 |
| record: 4 fields | argument | 797.8 | 791.7 | 1.02 | 504.0 | 1 | 5 | 1 | 22 | 139.5 | 658.4 |
| record: 4 fields | return | 759.4 | 754.7 | 1.03 | 568.0 | 2 | 4 | 0 | 17 | 271.2 | 488.2 |
| record: 12 fields | argument | 2479.8 | 2441.8 | 1.02 | 1168.0 | 7 | 7 | 1 | 54 | 550.0 | 1929.8 |
| record: 12 fields | return | 2296.1 | 2281.2 | 1.01 | 1464.0 | 8 | 6 | 0 | 41 | 1014.7 | 1281.4 |
| record: nested, 48 values | argument | 9725.0 | 9626.5 | 1.02 | 4224.0 | 33 | 25 | 1 | 218 | 2071.5 | 7653.6 |
| record: nested, 48 values | return | 9354.2 | 9323.0 | 1.02 | 5816.0 | 34 | 24 | 0 | 169 | 4150.6 | 5203.6 |
| dictionary: 4 numbers | argument | 1478.2 | 1462.9 | 1.03 | 1136.0 | 1 | 5 | 1 | 19 | 301.9 | 1176.3 |
| dictionary: 4 numbers | return | 1111.8 | 1104.4 | 1.01 | 1032.0 | 2 | 4 | 1 | 19 | 357.9 | 753.9 |
| dictionary: 12 numbers | argument | 3110.1 | 2956.1 | 1.08 | 2392.0 | 1 | 13 | 1 | 43 | 821.2 | 2288.9 |
| dictionary: 12 numbers | return | 2561.2 | 2550.3 | 1.00 | 2208.0 | 2 | 12 | 1 | 43 | 1136.6 | 1424.7 |
| array: 100 numbers | argument | 8146.6 | 7913.5 | 1.03 | 3168.0 | 1 | 101 | 1 | 307 | 738.0 | 7408.6 |
| array: 100 numbers | return | 12897.6 | 12504.6 | 1.01 | 5824.0 | 2 | 100 | 1 | 307 | 2902.3 | 9995.3 |
| array: 1,000 numbers | argument | 89240.4 | 86044.5 | 1.01 | 24776.0 | 1 | 1001 | 1 | 3007 | 7429.2 | 81811.3 |
| array: 1,000 numbers | return | 101338.4 | 100516.4 | 1.02 | 56224.0 | 2 | 1000 | 1 | 3007 | 25451.2 | 75887.2 |
| array: 100 strings | argument | 14784.8 | 14645.4 | 1.02 | 6368.0 | 101 | 1 | 1 | 307 | 1671.2 | 13113.6 |
| array: 100 strings | return | 17826.1 | 17519.4 | 1.04 | 12224.0 | 102 | 0 | 1 | 307 | 5180.1 | 12646.0 |
| array: 100 records, 4 fields | argument | 66527.2 | 66349.4 | 1.04 | 35176.0 | 201 | 401 | 1 | 2007 | 11693.6 | 54833.6 |
| array: 100 records, 4 fields | return | 74309.0 | 71484.7 | 1.02 | 47424.0 | 202 | 400 | 1 | 1707 | 26862.5 | 47446.4 |
| array: 100 mixed values | argument | 13662.2 | 13613.0 | 1.01 | 6624.0 | 34 | 68 | 1 | 407 | 1148.6 | 12513.6 |
| array: 100 mixed values | return | 14060.5 | 13990.5 | 1.01 | 10336.0 | 35 | 67 | 1 | 307 | 3606.8 | 10453.6 |
| binary: ArrayBuffer, 1,024 bytes | argument | 317.6 | 315.4 | 1.01 | 736.0 | 0 | 1 | 1 | 8 | 36.6 | 281.0 |
| binary: ArrayBuffer, 1,024 bytes | return | 358.0 | 356.0 | 1.00 | 224.0 | 1 | 0 | 1 | 7 | 142.9 | 215.1 |
| binary: Uint8Array, 1,024 bytes | argument | 1292.2 | 1290.7 | 1.01 | 1296.0 | 5 | 4 | 1 | 32 | 192.5 | 1099.7 |
| binary: Uint8Array, 1,024 bytes | return | 1201.1 | 1187.8 | 1.04 | 912.0 | 6 | 4 | 1 | 26 | 245.8 | 955.2 |
| binary: Float32Array, 1,024 bytes | argument | 1302.2 | 1287.7 | 1.00 | 1296.0 | 5 | 4 | 1 | 32 | 191.2 | 1111.0 |
| binary: TypedArray receives a Uint8Array, 1,024 bytes | argument | 1955.3 | 1949.1 | 1.03 | 1840.0 | 9 | 6 | 1 | 48 | 198.0 | 1757.4 |
| binary: TypedArray receives a BigUint64Array, 1,024 bytes | argument | 4682.3 | 4669.4 | 1.05 | 4288.0 | 27 | 15 | 1 | 120 | 191.9 | 4490.3 |
| free-form: dictionary, 20 numbers | argument | 10682.8 | 10632.0 | 1.03 | 7368.0 | 49 | 23 | 1 | 227 | 1276.4 | 9406.4 |
| free-form: list, 100 numbers | argument | 13976.7 | 13878.4 | 1.01 | 10248.0 | 26 | 102 | 1 | 475 | 708.8 | 13267.9 |
| parameter: int | argument | 199.9 | 198.7 | 1.02 | 152.0 | 0 | 1 | 1 | 5 | 27.4 | 172.5 |
| union: first case, int before double | argument | 233.3 | 232.5 | 1.01 | 176.0 | 0 | 1 | 1 | 7 | 27.4 | 205.9 |
| parameter: double | argument | 200.4 | 198.4 | 1.04 | 152.0 | 0 | 1 | 1 | 5 | 27.4 | 173.0 |
| union: later case, double after int | argument | 232.0 | 229.4 | 1.03 | 176.0 | 0 | 1 | 1 | 7 | 28.2 | 203.8 |
| parameter: record, 2 fields | argument | 575.8 | 555.9 | 1.19 | 336.0 | 1 | 3 | 1 | 14 | 117.3 | 458.5 |
| union: record picked by fields, second of two | argument | 839.4 | 809.0 | 1.09 | 480.0 | 2 | 4 | 1 | 20 | 105.9 | 733.5 |
| parameter: string, 16 characters | argument | 258.1 | 256.8 | 1.01 | 208.0 | 0 | 1 | 1 | 5 | 38.1 | 220.0 |
| union: string refused by Uri case, taken by string case | argument | 354.9 | 354.0 | 1.01 | 288.0 | 0 | 1 | 1 | 7 | 38.0 | 316.9 |
| parameter: list, 100 numbers | argument | 7978.8 | 7922.6 | 1.01 | 3168.0 | 1 | 101 | 1 | 307 | 708.8 | 7269.9 |
| union: list case next to record case, 100 numbers | argument | 8304.5 | 8202.9 | 1.00 | 3464.0 | 3 | 102 | 1 | 316 | 709.3 | 7595.2 |
| union: list of 100, same-kind cases | argument | 12797.0 | 12654.5 | 1.00 | 5568.0 | 1 | 101 | 1 | 507 | 710.1 | 12086.8 |
| parameter: record, 4 fields | argument | 796.6 | 790.4 | 1.03 | 504.0 | 1 | 5 | 1 | 22 | 133.1 | 663.5 |
| union: TypedArray case before a record case, record argument | argument | 1238.3 | 1223.4 | 1.04 | 848.0 | 4 | 6 | 1 | 33 | 133.3 | 1104.9 |
| union: list case before a record case, record argument | argument | 1119.8 | 1114.8 | 1.01 | 800.0 | 3 | 6 | 1 | 31 | 134.7 | 985.1 |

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
