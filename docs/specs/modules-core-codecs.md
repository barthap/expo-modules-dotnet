# Modules Core Codecs

## Purpose

Define the typed conversion policy of the generator, the leaf release
protocol, binary codecs, and named unions.

## Requirements

### Requirement: Generator Conversion Policy Is Typed

Generator analysis and emission SHALL read decode operation, resource
ownership, capabilities, and codec shape from typed `ExpoCodecDescriptor`
fields. Production generator code SHALL
NOT compare, prefix-match, or parse emitted codec-expression text to make a
conversion decision.

#### Scenario: Codec text is opaque
- **GIVEN** the generator source under `Expo.ModulesCore.Generator`
- **WHEN** a reviewer runs
  `rg -n '\.\w*CodecExpression\b|\.Expression *(==|!=| is )|Expression\.(StartsWith|EndsWith|Contains)|StartsWith\("(JavaScriptArrayCodec|JavaScriptDictionaryCodec|SharedObjectCodec)|is "(JavaScriptValueCodec|ArrayBufferCodec)"' packages/expo-modules-dotnet/managed/packages/Expo.ModulesCore.Generator`
- **THEN** it SHALL print no matches

### Requirement: Codecs For Plain Values Use Slots

`IJavaScriptCodec<T>` SHALL declare the static virtual members `SlotKind`, with
the default `Value`, `DecodeArgument(JavaScriptArguments, uint,
JavaScriptRuntime, DotnetRuntimeContext)`, and `EncodeResult(T, JavaScriptRuntime,
DotnetRuntimeContext)`. A codec whose value is one JavaScript boolean, number, or
string SHALL override all three. These are the codecs for `bool`, the numeric
types, `string`, enums, `Guid`, `Uri`, `DateTimeOffset`, and `TimeSpan`. `NullableCodec` and
`NullableReferenceCodec` SHALL use the kind of their child and add both flags.
Only generated glue calls the two methods, and only for a codec with a plain slot.
For each other codec it calls `Decode` and `Encode`, so the default body of the
two methods SHALL throw.

`DecodeArgument` SHALL give the same value or the same exception as `Decode` for
each JavaScript value. The slot kind promises only the JavaScript type. The codec
SHALL make each other check itself, for example the range of an integer, because
a plain number slot can hold `NaN`, a fraction, or a number that is too large.
`EncodeResult` SHALL give the same JavaScript value as `Encode`.

A codec SHALL have a plain result slot only when its encoding runs no JavaScript.
The slot of a result becomes a JavaScript value after the module code and the
release of the leaves, so JavaScript that ran in the encoding would run at another
time.

`FieldKind` is a static virtual member too, with the default `Value`. It is the kind
of a record field with this codec. It SHALL have a plain kind only for the values
that the codec always accepts, for the reason in "Record Fields Cross In One Call".
So `bool`, `string`, `double`, and `float` have the kind of their slot. A `float` takes
each number, because the conversion rounds and gives `Infinity` for a number that is too
large. An integer type has a number range. Each other number type, such as `decimal`,
`Half`, `Int128`, and `BigInteger`, and `Guid`, `Uri`, `DateTimeOffset`, `TimeSpan`, and
enums have the kind `Value`. A nullable codec SHALL use the `FieldKind` of its child and
add both flags. A codec SHALL have a plain `FieldKind` only when it overrides
`DecodeArgument`.

`JavaScriptArrayCodec` uses the `FieldKind` of its element codec too. A codec whose
`FieldKind` permits numbers and nothing else SHALL also override `DecodeNumbers` and
`EncodeNumbers`. They convert several numbers with the results of `Decode` and `Encode`.

#### Scenario: Numbers that the type cannot hold
- **GIVEN** a `byte` parameter
- **WHEN** JavaScript passes `NaN`, `-0.5`, `255.5`, `256`, or `2 ** 63`
- **THEN** the result or the exception SHALL be that of `Decode`

#### Scenario: Nullable plain value
- **GIVEN** an `int?` parameter and result
- **WHEN** JavaScript passes `null`, `undefined`, or `5`
- **THEN** each SHALL arrive in a plain slot, and a `null` result SHALL return in one

### Requirement: Codecs Release Leaves Through One Protocol

The leaf and the ownership contract of a codec are defined in `### Requirement: Boundary Leaf
Ownership Is Explicit` in `ownership-and-scoped-refs.md`.

`IJavaScriptCodec<T>` SHALL declare
`Decode(JavaScriptValueRef, JavaScriptRuntime, DotnetRuntimeContext)`,
`Decode(JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext)`, and
`Encode(T, JavaScriptRuntime, DotnetRuntimeContext)` as static abstract
members. The context SHALL be the `DotnetRuntimeContext` that owns the binding
that runs. A composite SHALL pass the runtime and the context to each child
unchanged. A codec that does not use the context SHALL ignore it.

The context is a parameter because a shared-object codec needs the registry
that the context owns, the typed array and `DataView` codecs need the prototype
cache that it owns, and a codec is a static type that holds no state. A
codec instance that carries the context was rejected: the generator would write
each codec twice, as a type and as a constructor expression, and `default` of
such a codec would compile with a null context. Ambient state was rejected
because settlement code runs after the host-function frame exits.

`IJavaScriptCodec<T>` SHALL also declare `static virtual void Release(T value)`
with an empty default body. There SHALL be no second codec protocol.
`JavaScriptValueCodec`, `JavaScriptObjectCodec`, `ArrayBufferCodec`, the eleven
typed array kind codecs, `TypedArrayCodec`, and `DataViewCodec` SHALL dispose
the leaf. `JavaScriptValueCodec.Encode` SHALL return `value.Retain()`.
`JavaScriptObjectCodec.Encode` SHALL return `value.AsValue()`. The free-form
codecs SHALL keep the default empty `Release`.

Every list, dictionary, nullable, generated union, generated record, and
generated tuple codec whose content holds a leaf SHALL release each child
through the child codec. A generated union codec SHALL release only the payload
of the case it holds. A dictionary codec SHALL do this through both dictionary
interfaces. A composite with more than one child SHALL attempt every child. It
SHALL throw one `AggregateException` with every failure, through the public
`CodecRelease` helper.

A list, dictionary, record, or tuple decode that fails at a child SHALL
release the children it already decoded and rethrow. If that cleanup throws, its
`AggregateException` SHALL replace the decode error. A generated union decode
SHALL rely on this rule for each failed attempt, SHALL propagate an
`AggregateException` from an attempt, and SHALL release a decoded payload whose
case construction throws.

No codec SHALL use finalizers, reflection, or ambient state to release.

Every generated record codec SHALL use one `Encode` text with no null guard.
Encoding a null class record SHALL fail with a catchable JavaScript error.
`Release` SHALL skip a null record. A generated tuple codec is a value-type
codec, so its `Release` has no null guard. `SharedObjectCodec<T>` SHALL be an
ordinary `IJavaScriptCodec<T>` with the default empty `Release`: the registry
owns shared objects. `JavaScriptCallbackCodec`,
`NullableJavaScriptCallbackCodec`, generated delegate codecs and their nullable
forms, and `SharedObjectBaseCodec<TBase>` are static classes with no `Release`:
the runtime context retains callbacks and the registry owns shared objects.
`IgnoredResultCodec` SHALL be an ordinary `IJavaScriptCodec<ValueTuple>` with
the
default empty `Release`. A second callback class without a result was rejected
because it duplicates invoke, dispose and retention; the generator selects
`IgnoredResultCodec` only inside a delegate codec, because a bare `ValueTuple`
is
a tuple value (`EXPOJSI039`).

#### Scenario: Delegate codecs release nothing at invocation end
- **GIVEN** a `[JS]` method with an `Action<ArrayBuffer>` parameter and a
  `Func<int, Task>?` parameter
- **WHEN** the generator runs
- **THEN** the generated binding SHALL contain no `Release` call for either
  parameter
- **AND** the delegates' functions SHALL be released only at context teardown

#### Scenario: A missing override leaks
- **GIVEN** a composite codec over `ArrayBufferCodec`, holding JS-created
  buffers
- **WHEN** a test calls `Release` through the generic `TCodec.Release`
- **THEN** each buffer entry SHALL release exactly once
- **AND** the test SHALL fail if that composite used the empty default

#### Scenario: Release failure is aggregated
- **GIVEN** a list whose second element's release throws
- **WHEN** the list codec releases it
- **THEN** the first and third elements SHALL still release
- **AND** the codec SHALL throw `AggregateException` with that failure

#### Scenario: Later element decode fails
- **GIVEN** a JavaScript array whose first element is an `ArrayBuffer` and
  whose second element is not
- **WHEN** `JavaScriptArrayCodec<ArrayBuffer, ArrayBufferCodec>` decodes it
- **THEN** the first lease SHALL release exactly once
- **AND** the decode error SHALL propagate

#### Scenario: Encode leaves the source usable
- **GIVEN** an author-owned `JavaScriptValue` inside a list
- **WHEN** `JavaScriptArrayCodec<JavaScriptValue, JavaScriptValueCodec>`
  encodes the list
- **THEN** the author's wrapper SHALL stay usable
- **AND** the encoder SHALL release only its own copy

#### Scenario: Null record in a returned list
- **GIVEN** a returned list holds a null class record and records with leaves
- **WHEN** generated glue encodes and releases it
- **THEN** the call SHALL fail with a catchable JavaScript error
- **AND** the leaves of the other records SHALL release exactly once

#### Scenario: Composite over shared objects releases nothing
- **GIVEN** a `[JS]` method takes `IReadOnlyList<Entry?>` and returns
  `IReadOnlyDictionary<string, Entry>` for a concrete shared-object class
  `Entry`
- **WHEN** the method is generated and called
- **THEN** generated glue SHALL NOT emit or call `Release` for the argument or
  the result
- **AND** every instance SHALL stay active after the call

### Requirement: Generated Bindings Release Leaves After Each Call

Generated bindings with no `HoldsLeaves` argument or result SHALL contain no
`Release` call and no leaf-release `try` / `finally`. The generator SHALL emit
`Release` only for a `HoldsLeaves` descriptor.

Sync: a leaf-bearing sync function, property getter or setter, shared-object
member, shared-object constructor factory, or span function SHALL declare its
leaf-bearing arguments and result before one `try`. Its `finally` SHALL release
each of them once. An argument that never decoded is still default and
releases nothing. The span lease SHALL keep its own `using`.

Async: the outer `catch` SHALL release leaf-bearing arguments until the Promise
lambda starts. After that, only the Promise lambda SHALL release them. The
lambda SHALL call the authored method inside the scope that releases them, so a
method that throws before it returns its `Task` releases them once. With a void
result, the lambda SHALL release them when the `Task`
completes. A non-void result SHALL travel to the factory in a `StrongBox` with
the runtime context and the leaf-bearing arguments. The factory SHALL be a
`static` lambda and SHALL read the context only from that state. The factory
SHALL release the leaf-bearing result and arguments after it encodes. If the
Promise is abandoned before the factory runs, the abandon callback SHALL
release them instead, without encoding. A fault or cancel SHALL release them in
the lambda's `catch`.

A `Release` failure SHALL replace the original outcome. In a sync `finally` it
replaces the result or the authored exception. In the async outer `catch` the
host function throws it instead of returning a rejected Promise. In the Promise
lambda the Promise rejects with it.

`ExpoResourceOwnership` is `Borrowed`, `HoldsLeaves`, or `ContextRetained`.
`ExpoCodecShape` is `JavaScriptCodec` or `StaticHelper`. `ExpoCodecDescriptor`
SHALL carry `ValueTypeName`, the codec's `T` with its nullable annotation, for
local declarations and helper type arguments.

| Branch | Shape | ResourceOwnership |
| --- | --- | --- |
| Leaf-free types, including `object` and the free-form list and dictionary types | `JavaScriptCodec` | `Borrowed` |
| `JavaScriptValue`, `JavaScriptObject`, `ArrayBuffer`, the eleven typed array kinds, `TypedArray`, `DataView` | `JavaScriptCodec` | `HoldsLeaves` |
| List, dictionary, or nullable over a `HoldsLeaves` child | `JavaScriptCodec` | `HoldsLeaves` |
| `[Union]` type with any `HoldsLeaves` payload | `JavaScriptCodec` | `HoldsLeaves` |
| Record with any `HoldsLeaves` field | `JavaScriptCodec` | `HoldsLeaves` |
| Tuple with any `HoldsLeaves` element | `JavaScriptCodec` | `HoldsLeaves` |
| `JavaScriptCallback<...>` and `JavaScriptCallback<...>?` | `StaticHelper` | `ContextRetained` |
| Supported `Action` and `Func` delegate parameter and its nullable form | `StaticHelper` | `ContextRetained` |
| `[ExpoSharedObject]` class `T` and `T?`, in every position | `JavaScriptCodec` | `Borrowed` |
| List, dictionary, nullable, record, or tuple over shared objects and no leaf | `JavaScriptCodec` | `Borrowed` |
| Authored abstract base `TBase` (direct parameter only; decode-only `SharedObjectBaseCodec<TBase>`) | `StaticHelper` | `Borrowed` |

A record codec model SHALL store whether the record holds leaves and whether it
is a value type, a union codec model SHALL store whether the union holds
leaves, and a tuple codec model SHALL store whether the tuple holds leaves, so
a cache hit rebuilds the same descriptor.

`ExpoCodecDescriptor` SHALL NOT carry a runtime-context requirement. Every
codec call passes the context.

#### Scenario: Leaf-free member has no release code
- **GIVEN** the leaf-free output contract sources
- **WHEN** the generator runs
- **THEN** the output SHALL equal the pinned leaf-free hashes, and SHALL
  contain no `Release` call

#### Scenario: Free-form member has no release code
- **GIVEN** a method `object? Foo(object? value, IReadOnlyDictionary<string,
  object?> bag)`
- **WHEN** the generator runs
- **THEN** the output SHALL contain a typed codec call for each argument and a
  direct call of `Foo`
- **AND** it SHALL contain no `Release` call, no leaf-release `try` / `finally`,
  and no `object?[]`

#### Scenario: Later field decode fails
- **GIVEN** a record parameter whose first field is an `ArrayBuffer` and whose
  second field fails to decode
- **WHEN** JavaScript calls the method
- **THEN** the first field's lease SHALL release exactly once
- **AND** the call SHALL fail through the catchable JavaScript error path

#### Scenario: Later tuple element decode fails
- **GIVEN** a JavaScript array whose first item is an `ArrayBuffer` and whose
  second item does not decode
- **WHEN** the generated codec of `(ArrayBuffer, int)` decodes it
- **THEN** the first lease SHALL release exactly once
- **AND** the decode error SHALL propagate

#### Scenario: Alias in two returned leaves
- **GIVEN** a method returns a record whose two fields hold the same
  `JavaScriptValue`
- **WHEN** generated glue encodes it
- **THEN** both JavaScript properties SHALL hold the value
- **AND** the source's native handle SHALL release exactly once

#### Scenario: Encode failure releases returned leaves
- **GIVEN** a returned value whose encode throws
- **WHEN** generated glue handles the failure
- **THEN** every leaf of the returned value SHALL release exactly once

#### Scenario: Abandoned async result
- **GIVEN** an async result with leaves whose settlement never reaches the
  runtime
- **WHEN** the scheduler abandons it
- **THEN** every input and result leaf SHALL release exactly once

#### Scenario: Async method throws before returning its task
- **GIVEN** an async method with leaf-bearing arguments throws before it
  returns its `Task`
- **WHEN** JavaScript calls it
- **THEN** the Promise lambda SHALL release each argument exactly once
- **AND** the Promise SHALL reject

### Requirement: Module-facing ArrayBuffer And Binary Codecs

`Expo.ModulesCore.ArrayBuffer` SHALL be the universal module-facing binary
abstraction with exactly two private backing forms: JavaScript-owned storage
and native MutableBuffer-owned storage. `byte[]`, `Memory<byte>`,
`ReadOnlyMemory<byte>`, and span support SHALL be convenience codecs, not
additional backing kinds.

| CLR type | Boundary behavior | Generated-binding constraints |
| --- | --- | --- |
| `ArrayBuffer` | Preserves wrapper ownership semantics | Every codec position, including list elements, dictionary values, callback types, and nested typed-event payloads, each also as `ArrayBuffer?` |
| The eleven typed array kinds and `TypedArray` | A view over one retained buffer lease with its offset and element count; no byte copy in either direction | Every `ArrayBuffer` position, each also nullable, and a union payload |
| `DataView` | A byte view over one retained buffer lease; no byte copy in either direction | The same positions |
| `byte[]` | Copies in both directions | Rank-one arrays only |
| `Memory<byte>` / `ReadOnlyMemory<byte>` | Copies in both directions, encoding exactly the current logical slice | Ordinary codecs |
| `Span<byte>` / `ReadOnlySpan<byte>` | Borrows an input slice or copies a return value | One synchronous parameter only |

In a host without MutableBuffer-backed ArrayBuffers, a native-backed
`ArrayBuffer`, typed array, or `DataView` is copied when it is encoded (see
`#### Scenario: JavaScript and native backing are encoded`).

#### Scenario: Module ArrayBuffer owns storage
- **GIVEN** a module receives or creates an `ArrayBuffer`
- **WHEN** it retains, copies, accesses, or disposes the value
- **THEN** ownership SHALL remain explicit, disposal SHALL atomically relinquish
  the backing lease, and duplicate disposal SHALL be idempotent
- **AND** the wrapper SHALL remain single-owner: concurrent use and disposal
  are unsupported, and a concurrent consumer SHALL receive a retained copy
- **AND** `ByteLength` SHALL be available without entering JSI
- **AND** `Copy`/`ToArray` operations SHALL produce independent storage

#### Scenario: JavaScript and native backing are encoded
- **GIVEN** a JavaScript-backed value is encoded into its originating runtime
- **WHEN** the module returns it
- **THEN** the original JavaScript object identity SHALL be preserved
- **WHEN** a native-backed value is encoded into any live runtime
- **THEN** the returned JavaScript object SHALL be distinct while sharing bytes
- **AND** in a host without MutableBuffer-backed ArrayBuffers, currently
  react-native-windows, it SHALL instead be an independent copy of the bytes at
  the time of the encoding (see `### Requirement: Low-Level ArrayBuffer
  Wrappers` in `managed-jsi-wrappers.md`)

#### Scenario: Byte arrays, memory, and spans cross the module boundary
- **GIVEN** a generated method uses `byte[]`, `Memory<byte>`,
  `ReadOnlyMemory<byte>`, `Span<byte>`, or `ReadOnlySpan<byte>`
- **WHEN** the method is generated
- **THEN** byte arrays SHALL copy in both directions
- **AND** `Memory<byte>` and `ReadOnlyMemory<byte>` SHALL be ordinary codecs
  that copy in both directions
- **AND** memory codecs SHALL be available in ordinary synchronous and
  asynchronous generated-binding positions
- **AND** memory encoding SHALL copy exactly the current logical slice into a
  distinct JavaScript `ArrayBuffer`
- **AND** memory codecs SHALL NOT pin, retain, or alias managed storage as
  JavaScript storage
- **AND** one synchronous scoped span parameter MAY borrow bytes
- **AND** asynchronous or multiple span parameters, and asynchronous span
  results, SHALL produce diagnostics
- **AND** span return values SHALL be copied immediately
- **AND** only rank-one `byte[]` parameters and returns SHALL use the byte-array
  codec; multidimensional byte arrays SHALL produce unsupported-type diagnostics
- **AND** only exact `Memory<byte>` and `ReadOnlyMemory<byte>` specializations
  SHALL use the memory codecs; other `Memory<T>` and `ReadOnlyMemory<T>` types
  SHALL produce unsupported-type diagnostics
- **AND** the one-span limit SHALL not restrict `ArrayBuffer`, `byte[]`,
  `Memory<byte>`, or `ReadOnlyMemory<byte>` arity

### Requirement: JavaScriptObject Is A Module Convertible

`JavaScriptObject` SHALL be accepted in every codec position where
`JavaScriptValue` is, each also as `JavaScriptObject?`, through
`JavaScriptObjectCodec`, an ordinary `IJavaScriptCodec<JavaScriptObject>` that
holds a leaf. Decoding SHALL accept every JavaScript object value (a plain
object, an array, a function, an `ArrayBuffer`, a typed array, a host object)
and SHALL reject every other value before authored code runs. It SHALL retain
one owned wrapper and SHALL NOT read or copy properties. Encoding SHALL return a
new owned value for the same JavaScript object, so identity is preserved, and
SHALL leave the source usable. `Release` SHALL dispose the wrapper.
`JavaScriptObject?` SHALL resolve to `NullableReferenceCodec<JavaScriptObject,
JavaScriptObjectCodec>`. `JavaScriptObject` SHALL NOT be a direct `[Union]`
payload, or the element or value type of a list or dictionary `[Union]` payload.
No native or ABI surface SHALL be added for it.

A `JavaScriptObject` cannot hold `null`, so the reason that rejects
`JavaScriptValue?` does not apply to `JavaScriptObject?`. Handing the argument
to the author to dispose was rejected: every other parameter type is released by
generated glue.

#### Scenario: Parameter is released at invocation end
- **GIVEN** a method `string Describe(JavaScriptObject target)` that reads a
  property
- **WHEN** JavaScript passes a plain object, an array and a function
- **THEN** authored code SHALL read each of them
- **AND** each argument handle SHALL release exactly once when the call ends

#### Scenario: Non-objects are rejected
- **GIVEN** the `Describe` parameter and a `JavaScriptObject?` parameter
- **WHEN** JavaScript passes `5`, `"x"`, `true`, a symbol, `null` and
  `undefined`
- **THEN** `Describe` SHALL throw a catchable error for every input and authored
  code SHALL NOT run
- **AND** the nullable parameter SHALL pass `null` for `null` and `undefined`
  and throw for the rest

#### Scenario: Return and property keep identity
- **GIVEN** a method that returns its `JavaScriptObject` argument, a
  `Task<JavaScriptObject>` method, and a `JavaScriptObject?` property backed by
  a retained copy
- **WHEN** JavaScript calls or reads them
- **THEN** each result SHALL be strictly equal (`===`) to the object that was
  passed in, and `null` for a null property
- **AND** every leaf SHALL release exactly once

#### Scenario: Async argument lives until the task completes
- **GIVEN** an async method with a `JavaScriptObject` parameter whose `Task`
  completes later
- **WHEN** the host function returns the Promise
- **THEN** the argument handle SHALL still be live
- **AND** it SHALL release exactly once when the `Task` completes, faults or is
  cancelled

#### Scenario: Composition follows JavaScriptValue
- **GIVEN** `IReadOnlyList<JavaScriptObject>` and `Dictionary<string,
  JavaScriptObject?>` parameters and returns, a record with a `JavaScriptObject`
  field, a callback whose argument and result are `JavaScriptObject`, and a
  `Func<JavaScriptObject, Task>` event
- **WHEN** JavaScript passes and receives them
- **THEN** each decoded wrapper SHALL release exactly once through `Release`
- **AND** a wrapper passed to the callback or the event SHALL stay with the
  author

#### Scenario: Union payload and constant are rejected
- **GIVEN** a `[Union]` case with a `JavaScriptObject` payload and a `[JS]
  [Constant]` property of type `JavaScriptObject`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI030` for the case and `EXPOJSI038` for the
  property

### Requirement: Free-Form Values Decode To Plain Managed Values

`object` SHALL be accepted in every codec position through `FreeFormValueCodec`,
`IReadOnlyList<object?>` through `FreeFormListCodec`, and
`IReadOnlyDictionary<string, object?>` and `Dictionary<string, object?>` through
`FreeFormDictionaryCodec`. All three SHALL be ordinary leaf-free
`IJavaScriptCodec` types with the default `Release`, and SHALL convert through
one shared traversal, so the rules below hold for the whole value. The nullable
form of each SHALL resolve to `NullableReferenceCodec` over the same codec. The
generator SHALL select the list and dictionary codecs when the element or value
type is `object` with a nullable annotation, or `object` in a nullable-oblivious
context. A list or dictionary of non-nullable `object` in a nullable-enabled
context SHALL report the unsupported-type diagnostic of its position, because a
free-form container can hold `null` at any depth. A typed container around a
free-form type SHALL compose through the existing collection codecs, and each
element SHALL be a free-form root. `dynamic`, `object[]` and `List<object?>`
SHALL keep the unsupported-type diagnostic of their position. `object` SHALL NOT
be a direct `[Union]` payload, or the element or value type of a list or
dictionary `[Union]` payload (see `### Requirement: Named Unions Decode Cases In
Declaration Order`).

Decoding SHALL read the value kind once for each value and SHALL produce only:
`bool` for a boolean, `double` for every number, `string` for a string, a new
`List<object?>` for an array, a new `Dictionary<string, object?>` with ordinal
keys for any other accepted object, and `null` for a nested `null` or
`undefined`. The decoded value SHALL hold no JSI handle. At the root, the
non-nullable codecs SHALL reject `null` and `undefined`, `FreeFormListCodec`
SHALL reject every value that is not an array, and `FreeFormDictionaryCodec`
SHALL reject every value that does not decode as a dictionary, including an
array. An array SHALL be detected with `Array.isArray`. Decoding SHALL call
`Array.prototype.slice` once with the array as `this`, and SHALL read each
element of the result from `0` to its length minus one through `AsArray` and an
indexed read. It SHALL NOT call `AsArray` on the value itself and SHALL NOT read
the elements of the value by name. A dictionary SHALL hold the enumerable own
string-keyed properties that `Object.keys` returns, in that order; a property
whose value is `undefined` SHALL be dropped and a `null` one SHALL be kept.

Decoding SHALL throw `InvalidOperationException` for: a function; a symbol; a
BigInt; an `ArrayBuffer`; a typed array or `DataView` (detected with
`ArrayBuffer.isView`); every other object that is not an array and whose
`Object.prototype.toString` tag is not `[object Object]`, with or without
enumerable own keys, which covers `Date`, `Map`, `Set`, `WeakMap`, `WeakSet`,
`RegExp`, `Error`, boxed primitives and an object with a custom
`Symbol.toStringTag`; and an array or object at nesting level 64 or deeper,
where the root value is level 0. A value that contains itself ends at that
limit. The tag check SHALL run on every such object before `Object.keys`. An
object whose tag is `[object Object]` SHALL decode from its enumerable own
properties, whatever its prototype; in the Hermes of the test host this includes
a `Promise` and a Proxy over a `Date` or an `Error`. `FreeFormRuntimeFactsTests`
pins these engine facts. The `Message` SHALL give the reason and, below the
root, SHALL end with ` (path: <path>)`, where the path joins `.key` and
`[index]` parts without the leading dot.

When JavaScript throws during the traversal, from a getter, a Proxy trap, a
`Symbol.toStringTag` getter or a `length` getter, decoding SHALL throw
`InvalidOperationException` with the read-error message and the path of the
value it was reading, and with the exception from `Expo.JSI` as the
`InnerException`, which is a `JavaScriptException` for a JavaScript throw. No
exception from a JavaScript call or property read SHALL
leave the traversal without this wrap. In JavaScript the `Error` message is the
`Message` followed by the cause chain of `### Requirement: Module Failures
Become JavaScript Errors` (`modules-core-functions.md`), so it shows the path
and then the JavaScript message.

The codec SHALL look up `Array.isArray`, `Array.prototype.slice`,
`ArrayBuffer.isView`, `Object.keys` and `Object.prototype.toString` at most once
in a decode call, and only when the value contains an object. A missing one of
them, or one that is not a function, SHALL throw at the first object. The codec
SHALL dispose every wrapper it creates on success and on failure, the copy of an
array included. It SHALL use no `Type.GetType`, `Activator`, `MakeGenericType`,
`MethodInfo`, `dynamic` or JSON, and no native or ABI surface SHALL be added for
it.

The list and dictionary codecs are dedicated because the generic collection
codecs cannot carry these rules: through them a top-level list would be an
array, and a top-level dictionary would read non-enumerable keys, keep
`undefined` properties as `null`, and accept an array, a function, a typed array
or a `Date` with no error. The three `Nullable*` collection codecs are the
precedent for a dedicated adapter. `GetOwnPropertyNames` was rejected for the
free-form walk because it returns non-enumerable keys, and upstream reads
enumerable keys only. Objects whose tag is not `[object Object]` are rejected
because each would otherwise decode as a dictionary of whatever enumerable own
properties it has: an `Error` would lose its `message`, and `new String("ab")`
would become `{ "0": "a", "1": "b" }`. The tag check runs on every object, not
only on an object with no key, so that an `Error`, `Date` or `Map` with an added
property is rejected too. A shared-object instance or a host object with the tag
`[object Object]` decodes from its enumerable own properties, because rejecting
it would need a native-state probe on every object node. A BigInt is rejected
because only upstream iOS converts it.

An array is copied with `Array.prototype.slice` because the result is always a
real array, so JSI `isArray` and the indexed read work on every engine, also for
a Proxy whose target is an array. Neither direct read works everywhere. In the
Hermes that React Native 0.81 ships, JSI `isArray` is false for a Proxy over an
array, so `AsArray` on the value fails with `Value is not an array.` In the
Hermes of the test host, a JSI property read by a decimal name of a Proxy over
an array with no `get` trap returns `undefined`, so a read by name decoded `new
Proxy([1, "a"], {})` as `[null, null]`. `AsArray` with `slice` only when
`AsArray` throws was rejected, because that path never runs on the test host and
no test would cover it. The cost is one JavaScript call and one copy for each
array node, so a Proxy over an array reads correctly on every engine.

#### Scenario: Every accepted shape decodes
- **GIVEN** a method `object? Echo(object? value)` that returns a description of
  the runtime types it received
- **WHEN** JavaScript passes `true`, `1.5`, `"x"`, `null`, `undefined`, `[1,
  "a", null, [true]]` and `{ a: 1, b: { c: [null] } }`
- **THEN** authored code SHALL see `bool`, `double`, `string`, `null`, `null`, a
  list and a dictionary, with the same types at every nested level
- **AND** every number SHALL be a `double`

#### Scenario: Undefined is dropped and null is kept
- **GIVEN** the `Echo` method
- **WHEN** JavaScript passes `{ a: undefined, b: null, c: [undefined] }`
- **THEN** the dictionary SHALL have no key `a`, SHALL have key `b` with `null`,
  and `c` SHALL be a list with one `null`

#### Scenario: Only enumerable own string keys are read
- **GIVEN** an object with an own enumerable property, a non-enumerable own
  property, a symbol-keyed property and an inherited property
- **WHEN** it is decoded as a free-form value
- **THEN** the dictionary SHALL hold only the own enumerable string-keyed
  property
- **AND** a class instance with fields SHALL decode from its fields, and an
  object with a null prototype SHALL decode
- **AND** a shared-object instance SHALL decode from its enumerable own
  properties, as an empty dictionary when it has none

#### Scenario: Values with no free-form form are rejected with the path
- **GIVEN** the `Echo` method
- **WHEN** JavaScript passes `{ user: { tags: ["a", X] } }` where `X` is a
  function, a symbol, `10n`, an `ArrayBuffer`, a `Uint8Array`, a `DataView`, a
  `Date`, a `Map`, a `Set` and an `Error`
- **THEN** each call SHALL throw a catchable error whose message ends with
  `(path: user.tags[1])`
- **AND** the same value passed as the argument itself SHALL throw a message
  with no path part
- **AND** authored code SHALL NOT run

#### Scenario: Built-in objects with keys are rejected
- **GIVEN** the `Echo` method
- **WHEN** JavaScript passes `Object.assign(new Error("x"), { code: 1 })`, a
  `Date` and a `Map` that each have an added property, `new String("ab")`, a
  `WeakMap`, a `WeakSet`, a `RegExp`, `new Number(1)`, and an instance of a
  class whose prototype sets `Symbol.toStringTag` to `"Custom"`
- **THEN** each call SHALL throw the not-a-plain-object error that names the
  tag, such as `Error`, `Date`, `Map`, `String`, `WeakMap`, `WeakSet`, `RegExp`,
  `Number` and `Custom`
- **AND** authored code SHALL NOT run

#### Scenario: Objects tagged as plain decode from their keys
- **GIVEN** the `Echo` method
- **WHEN** JavaScript passes `Promise.resolve(1)` and `new Proxy(new Date(0),
  {})`
- **THEN** each SHALL decode as a dictionary of its enumerable own properties,
  with no error
- **AND** the guide SHALL list both as values that a free-form parameter does
  not reject

#### Scenario: A JavaScript error during the read names the path
- **GIVEN** the `Echo` method
- **WHEN** JavaScript passes `{ user: { tags: ["a", X] } }` where `X` is `{ get
  a() { throw new Error("boom"); } }`, a Proxy whose `ownKeys` trap throws `new
  Error("boom")`, and an object whose `Symbol.toStringTag` getter throws `new
  Error("boom")`
- **THEN** each call SHALL throw a catchable error whose message starts with the
  read error and the path of the value being read (`user.tags[1].a` for the
  getter, `user.tags[1]` for the other two), followed by `→ Caused by:` and a
  message that contains `boom`
- **AND** authored code SHALL NOT run
- **AND** no wrapper SHALL leak

#### Scenario: A Proxy over an array decodes as a list
- **GIVEN** the `Echo` method
- **WHEN** JavaScript passes `new Proxy([1, "a"], {})`
- **THEN** authored code SHALL see a list with `1.0` and `"a"`

#### Scenario: Nesting limit
- **GIVEN** arrays nested 64 deep, arrays nested 65 deep, and an object that
  holds itself
- **WHEN** each is decoded as a free-form value
- **THEN** the first SHALL decode
- **AND** the second and the third SHALL throw the nesting error with the path
  to the rejected container

#### Scenario: Non-nullable free-form parameter rejects nullish
- **GIVEN** a method `void Take(object value)`
- **WHEN** JavaScript passes `null` or `undefined`
- **THEN** the call SHALL throw before authored code runs
- **AND** `{ a: null }` SHALL decode with `a` as `null`

#### Scenario: Free-form containers follow the same rules at the top level
- **GIVEN** parameters `IReadOnlyList<object?>`, `IReadOnlyDictionary<string,
  object?>` and `Dictionary<string, object?>?`
- **WHEN** the generator resolves them and JavaScript calls the methods
- **THEN** they SHALL use `FreeFormListCodec`, `FreeFormDictionaryCodec` and
  `NullableReferenceCodec<Dictionary<string, object?>, FreeFormDictionaryCodec>`
- **AND** authored code SHALL receive a `List<object?>` and a
  `Dictionary<string, object?>`
- **AND** `{ a: undefined, b: null }` SHALL arrive with no key `a` and with `b`
  as `null`
- **AND** a failure at `items[2]` of the dictionary SHALL name `(path:
  items[2])`

#### Scenario: A free-form container rejects the wrong root
- **GIVEN** an `IReadOnlyList<object?>` parameter and an
  `IReadOnlyDictionary<string, object?>` parameter
- **WHEN** JavaScript passes a plain object, a string and `null` to the first,
  and an array, a function, a `Uint8Array`, a `Date`, a number and `null` to the
  second
- **THEN** every call SHALL throw before authored code runs
- **AND** the nullable form of each parameter SHALL pass `null` for `null` and
  `undefined`

#### Scenario: Composed positions
- **GIVEN** a record with an `object?` field and an `IReadOnlyList<object?>`
  field, a parameter `IReadOnlyList<IReadOnlyDictionary<string, object?>>`, a
  callback with an `object?` argument and result, and a
  `Func<IReadOnlyDictionary<string, object?>, Task>` event
- **WHEN** the generator resolves them
- **THEN** each SHALL use the free-form codec of its type inside the existing
  record, list, callback and event paths
- **AND** a parameter `IReadOnlyList<object>` in a nullable-enabled context
  SHALL report `EXPOJSI001`

#### Scenario: Async and event positions need no lifetime rule
- **GIVEN** an async method with an `object?` parameter that it reads after an
  `await`, and an event raised from a background thread with a free-form payload
- **WHEN** the method completes and the event is delivered
- **THEN** the decoded value SHALL be readable on any thread
- **AND** generated source for these members SHALL contain no `Release` call for
  the free-form value

### Requirement: Free-Form Values Encode From A Closed Pattern Set

`FreeFormValueCodec.Encode` SHALL select the JavaScript form with a type-pattern
`switch` over a closed set of patterns, in this order: `null` as JavaScript
`null`; `bool`; `string`; `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`,
`long`, `ulong`, `float` and `double` as a JavaScript number through
`double.CreateChecked`, as `NumberCodec<T>` does; `IReadOnlyDictionary<string,
object?>` as a plain object; `IReadOnlyList<object?>` as an array. Because
`IReadOnlyList<out T>` is covariant, the list pattern SHALL match every value
that implements `IReadOnlyList<T>` for a reference type `T`, such as
`List<string>`, `string[]`, `object?[]` and `List<Dictionary<string, object?>>`,
and each element SHALL encode through the same `switch`.
`IReadOnlyDictionary<TKey, TValue>` is not covariant, so the dictionary pattern
SHALL match only a value that implements `IReadOnlyDictionary<string, object?>`.
A nested `null` SHALL encode as JavaScript `null`. A value that matches no
pattern SHALL throw `InvalidOperationException` that names the type's full name
and the path, including `JavaScriptValue`, `JavaScriptObject`, `ArrayBuffer`,
`Uint8Array`, `byte[]`, `decimal`, `char`, enums, records, `DateTimeOffset`,
`Guid`, a list of a value type such as `List<int>`, and a dictionary with
another value type such as `Dictionary<string, string>`. A list or dictionary at
nesting level 64 or deeper SHALL throw the nesting error, so a managed cycle
ends. `Encode` SHALL dispose every wrapper it creates except the result.
`GetType()` SHALL be used only for the error message. A `__proto__` key in a
dictionary is not encoded as an own property of the result: the key sets the
prototype of the result instead.

The set of patterns is closed so that encoding is trim-safe and has one result
for each type. Covariance adds only lists whose elements go through the same
checks. Non-generic `IDictionary` and `IEnumerable` fallbacks were rejected:
`byte[]` would become a number array, and any lazy sequence would be enumerated.
Handles are rejected so that a free-form value never needs the leaf rules.

#### Scenario: Every accepted type encodes
- **GIVEN** a method `object? Make()` that returns a `Dictionary<string,
  object?>` holding `null`, `true`, `"x"`, one value of each of the ten numeric
  types, a `List<object?>`, a `List<string>`, a `string[]`, an `object?[]` and a
  nested dictionary
- **WHEN** JavaScript calls it
- **THEN** the result SHALL be a plain object with `null`, a boolean, a string,
  ten numbers, four arrays and a plain object

#### Scenario: Unsupported type names itself
- **GIVEN** methods that return a free-form dictionary whose `items` list holds,
  at index 2, a `decimal`, a `DateTimeOffset`, a `List<int>`, a
  `Dictionary<string, string>`, a `byte[]` or a `JavaScriptValue`
- **WHEN** JavaScript calls each
- **THEN** each call SHALL throw a catchable error that names the full type name
  and ends with `(path: items[2])`

#### Scenario: Managed cycle ends
- **GIVEN** a `Dictionary<string, object?>` that holds itself
- **WHEN** generated glue encodes it
- **THEN** the call SHALL throw the nesting error and SHALL NOT overflow the
  stack

### Requirement: Named Unions Decode Cases In Declaration Order

A type with `[Union]` SHALL be a non-generic `abstract record` class with no
parameter list, accessible to generated code, with no generic containing type.
Its cases SHALL be the nested `sealed record` types that derive from it
directly, each with exactly one positional parameter, the payload, which SHALL
have no default value and SHALL NOT be nullable. Case order SHALL be the source
order of the case declarations, which SHALL all be in one partial declaration. A
payload SHALL be a type whose codec is an ordinary `JavaScriptCodec` with
`DecodeAndEncode`, and that is not itself a shared-object class, or another
`[Union]` declared in the same assembly. A shared-object payload stays rejected
because a union picks a case by value kind and first successful decode, and a
record case can decode a shared-object instance of the same kind. A record,
list, dictionary, or tuple payload that contains a shared object is an ordinary
payload of kind `Object` and SHALL be accepted. `object` and `JavaScriptObject`
SHALL NOT be payload types and SHALL report `EXPOJSI030`. A list or dictionary
payload whose element or value type, through nested lists and dictionaries, is
`object` or `JavaScriptObject` SHALL report `EXPOJSI030` with a reason that says
it takes almost every array or object. This covers `IReadOnlyList<object?>`,
`IReadOnlyDictionary<string, object?>`, `Dictionary<string, object?>`,
`IReadOnlyList<IReadOnlyDictionary<string, object?>>`, and
`IReadOnlyList<JavaScriptObject>`. A record or tuple payload that holds one, at
any depth, is an ordinary payload of kind `Object`, treated like a record with
the same field types. Such a list or dictionary takes almost every value of kind
`Object`, so it hides a later case, and no unreachable-case rule can name it
exactly, because free-form decode fails for some values that a later case takes.
A `JavaScriptValue` case SHALL take a symbol and a BigInt, and no other payload
type SHALL. A payload type MAY be declared in a referenced assembly, and then
SHALL decode and encode through the same codec as when that type is a method
parameter: a positional record, an enum, or a list or dictionary of them. A
union SHALL be accepted in every codec position: parameters, returns, async
results, properties, record fields, list elements, dictionary values, nullable
references, callback arguments and results, typed event payloads, and
shared-object constructors and members.

The generator SHALL emit one private codec per used union in each provider. Its
`Decode` SHALL read the value kind once and visit the cases in declaration
order. It SHALL skip a case whose payload kinds do not contain the kind. The
payload kinds are: `String` for `string`, `Guid`, `Uri`, `DateTimeOffset`,
`TimeSpan`, and string-represented enums; `Bool` for `bool`; `Number` for the
`NumberCodec<T>` types and number-represented enums; `ArrayBuffer` for
`ArrayBuffer`, `byte[]`, `Memory<byte>`, and `ReadOnlyMemory<byte>`; `Object`
for records, lists, dictionaries, tuples, the eleven typed array kinds,
`TypedArray`, and `DataView`; every kind for `JavaScriptValue`; and the kinds of
all cases for a nested union. An integer case that is not the last case whose
kinds contain `Number` SHALL take only a whole number that its type holds
exactly. A case that shares the value kind with a later case SHALL first pass
the test of `### Requirement: Union Cases Are Tested Before They Are Attempted`,
and SHALL be skipped when it does not pass. Any other case SHALL be attempted
through its payload codec. The first successful attempt SHALL win. An
`AggregateException` from an attempt SHALL propagate. Any other exception, from
the test or from the payload codec, SHALL fail the attempt and move to the next
case. This wide rule stays because a payload can pass its test and still fail,
for example a record with a wrong field type, and because a getter can throw
during a test. If constructing the case throws, the codec SHALL release the decoded payload and
rethrow. A typed event payload is only encoded, so it attempts no case.

When no case takes the value, `Decode` SHALL throw `UnionCaseMismatchException`
with the message `'<Union>' expected <T1> or <T2> or ..., but received <kind>`:
the union's simple name, the payload types in declaration order in C# minimal
form, and one of `undefined`, `null`, `boolean`, `number`, `string`, `object`,
`function`, `ArrayBuffer`, `symbol`, or `bigint`. A tuple payload SHALL appear
in C# minimal form with its element names. `UnionCaseMismatchException` SHALL
derive from `CodedException`, and its `Code` SHALL be the derived
`ERR_UNION_CASE_MISMATCH`, the code of upstream iOS `UnionCaseMismatch`.
JavaScript SHALL receive it as an `Error` whose `message` is that text followed
by the cause chain of `### Requirement: Module Failures Become JavaScript
Errors`. It SHALL expose `UnionName`, `Received`, and `Expected`, and its
`InnerException` SHALL be the failure of the last attempted case, or `null` when
no case was attempted.

`Encode` SHALL encode the payload of the case it holds through the payload
codec. A `null` union SHALL throw `ArgumentNullException`, and a type that is
not a case SHALL throw `InvalidOperationException` with the message
`Type '<type>' is not a case of union '<Union>'.`, built by
`UnionCodecErrors.NotACase`, so generated union text uses no `GetType` or
`typeof`. A union SHALL hold leaves when a payload does. Its `Release` SHALL
release only the payload of the case it holds and SHALL skip `null`. A
leaf-free union SHALL keep leaf-free generated text.

The generator SHALL report, once per declaration and at error severity:
`EXPOJSI029` for an invalid union declaration, a recursive union, or a union
declared in a referenced assembly (at the using parameter, member, or record
field); `EXPOJSI030` for an invalid case, a type that derives from a union and
is not a valid case, a nullable or defaulted payload, a payload that contains
itself through records, lists, dictionaries, tuples, callbacks, or unions, or a
payload with no union codec; `EXPOJSI031` for two cases with the same payload
type; and `EXPOJSI032` for a case that an earlier case always takes first. A
case type used directly, and every invalid union, SHALL make the using position
report its existing unsupported-type diagnostic. No Roslyn dependency on source
file order, no reflection, and no ABI surface SHALL be added.

A payload that is or holds an invalid tuple SHALL report `EXPOJSI030` with the
reason
`its payload holds tuple '<tuple>', which cannot cross to JavaScript: <reason>`,
where `<reason>` is the `EXPOJSI039` reason of
`### Requirement: Invalid Tuples Are Build Diagnostics`
(`modules-core-records-and-enums.md`), and SHALL NOT report `EXPOJSI039`.

Two tuple payloads SHALL be the same payload type for `EXPOJSI031` when they are
the same type with the same element names at every depth; `(int, int)` and
`ValueTuple<int, int>` are the same, and `(int X, int Y)` and `(int A, int B)`
are not. `EXPOJSI031` ignores reference nullability, as it does for every other
payload, so `(string, int)` followed by `(string?, int)` reports `EXPOJSI031`
though the second case would take `[null, 1]`. Tuples follow the rule every
other payload follows.

A later case is unreachable when:

1. An earlier case has a `JavaScriptValue` payload.
2. Its kinds are only `Number`, and an earlier case has a `double` or `float`
   payload.
3. It is an integer case that is not the last case whose kinds contain
   `Number`, and an earlier integer case's type range contains its type range.
4. Its kinds are only `String`, and an earlier case has a `string` payload.
5. Its kinds are only `ArrayBuffer`, and an earlier case has an `ArrayBuffer`,
   `byte[]`, `Memory<byte>`, or `ReadOnlyMemory<byte>` payload.
6. Its kinds are only `Object`, and an earlier case has a
   `Dictionary<string, JavaScriptValue>` or
   `IReadOnlyDictionary<string, JavaScriptValue>` payload, or a record payload
   whose every field is `JavaScriptValue`, or a labeled tuple payload whose
   every element is `JavaScriptValue`.
7. It has an `IReadOnlyList<T>` or unlabeled tuple payload, and an earlier case
   has an `IReadOnlyList<JavaScriptValue>` payload. Or it has an unlabeled
   tuple payload, an earlier case has an `IReadOnlyList<E>` payload, and every
   element of the tuple has the C# type `E` or the C# type of which `E` is the
   nullable form.
8. It has a record or labeled tuple payload, an earlier case has a record or
   labeled tuple payload, and every field or element of the earlier payload
   that is not `JavaScriptValue` has a field or element in the later payload
   with the same JavaScript name and either the same C# type or the C# type of
   which the earlier one is the nullable form, and, when the earlier one is
   required, the later one is required too. A tuple element is required unless
   its type is nullable or `JavaScriptValue`.
9. It has a payload that is one of the eleven typed array kinds, and an earlier
   case has a `TypedArray` payload.
10. It has an unlabeled tuple payload, an earlier case has an unlabeled tuple
    payload of the same length, and every element of the earlier tuple that is
    not `JavaScriptValue` has, at the same index of the later tuple, either
    the same C# type or the C# type of which it is the nullable form.

In rules 7, 8, and 10, two C# types are the same when their fully qualified text
with nullable reference annotations and tuple element names is equal.

An array is an object, so a later case that decodes only arrays can still follow
an earlier record or labeled tuple whose members are all optional: the array's
own and prototype properties can fail an earlier member's codec. These cases are
not reported, as later list cases after such a record are not.

#### Scenario: Three cases decode by kind
- **GIVEN** `[Union] abstract record NonceInput` with cases `Base64(string)`,
  `Bytes(byte[])`, and `Length(int)`, and a method
  `string Describe(NonceInput nonce)`
- **WHEN** JavaScript passes `'AAEC'`, an `ArrayBuffer` of 3 bytes, and `12`
- **THEN** authored code SHALL receive `Base64("AAEC")`, `Bytes` with the 3
  bytes, and `Length(12)`

#### Scenario: Integer before double
- **GIVEN** a union with cases `Whole(int)` and then `Fraction(double)`
- **WHEN** JavaScript passes `3`, `2.5`, and `3e9`
- **THEN** `3` SHALL decode as `Whole(3)`, and `2.5` and `3e9` SHALL decode as
  `Fraction`

#### Scenario: A lone integer case decodes like its codec
- **GIVEN** a union with cases `Text(string)` and `Count(int)`
- **WHEN** JavaScript passes `2.5`
- **THEN** it SHALL decode as `Count(2)`, as `NumberCodec<int>` decodes `2.5`
  outside a union

#### Scenario: A failed attempt moves to the next case
- **GIVEN** a union with cases `Address(Uri)` and then `Text(string)`
- **WHEN** JavaScript passes `'https://expo.dev/x'` and `'hello'`
- **THEN** the first SHALL decode as `Address` and the second as `Text`

#### Scenario: Records are picked by their fields
- **GIVEN** a union with cases `Round(Circle)` and then `Dot(Point)`, where
  `record Circle(double X, double Y, double Radius)` and
  `record Point(double X, double Y)` are declared outside the union
- **WHEN** JavaScript passes `{ x: 1, y: 1, radius: 2 }`, `{ x: 1, y: 2 }`, and
  `{ x: 1 }`
- **THEN** the first SHALL decode as `Round`, the second as `Dot`
- **AND** the third SHALL throw `UnionCaseMismatchException` whose
  `InnerException` is the `Point` decode failure
- **AND** the mismatch message SHALL end with
  `\n→ Caused by: Value for property 'y' is required, got undefined`

#### Scenario: A list and a record in one union
- **GIVEN** a union with cases `Items(IReadOnlyList<int>)` and `Named(Entry)`,
  where `record Entry(string Name)`
- **WHEN** JavaScript passes `[1, 2]` and `{ name: 'a' }`
- **THEN** the first SHALL decode as `Items` and the second as `Named`

#### Scenario: Nested union
- **GIVEN** a union `Outer` with cases `Flag(bool)` and `Nested(Inner)`, where
  `Inner` is a union declared outside `Outer` with cases `Text(string)` and
  `Count(int)`
- **WHEN** JavaScript passes `true`, `'a'`, `3`, and `{}`
- **THEN** they SHALL decode as `Flag`, `Nested(Text)`, `Nested(Count)`, and
  throw `'Outer' expected bool or Inner, but received object`

#### Scenario: Kind gating skips without decoding
- **GIVEN** a union with cases `Text(string)` and `View(Uint8Array)`
- **WHEN** JavaScript passes an `ArrayBuffer`
- **THEN** it SHALL throw
  `'<Union>' expected string or Uint8Array, but received ArrayBuffer`
- **AND** `InnerException` SHALL be `null`, because no case was attempted

#### Scenario: Mismatch message and nullish input
- **GIVEN** `[Union] abstract record UnionSource` with cases `Text(string)` and
  `Options(UnionSourceOptions)` and a non-nullable parameter
- **WHEN** JavaScript passes `42`, `null`, and `undefined`
- **THEN** the call SHALL fail with a catchable JavaScript `Error` whose
  message contains
  `'UnionSource' expected string or UnionSourceOptions, but received number`,
  then `received null`, then `received undefined`
- **AND** authored code SHALL NOT run

#### Scenario: Mismatch has the upstream code
- **GIVEN** any union
- **WHEN** no case takes the value
- **THEN** JavaScript SHALL catch an `Error` with
  `code === 'ERR_UNION_CASE_MISMATCH'`
- **AND** when a case was attempted, its failure SHALL follow the message as
  `\n→ Caused by: <failure>`

#### Scenario: Nullable union
- **GIVEN** a `UnionSource?` parameter and a `UnionSource?` return
- **WHEN** JavaScript passes `null` and `undefined`, and authored code returns
  `null`
- **THEN** authored code SHALL receive C# `null` for both inputs, and
  JavaScript SHALL receive `null`

#### Scenario: Encode each case
- **GIVEN** methods that return `Base64("a")`, `Bytes([1, 2])`, `Length(3)`,
  and a `null` non-nullable union
- **WHEN** JavaScript calls them
- **THEN** JavaScript SHALL receive `'a'`, an `ArrayBuffer` with bytes `1, 2`,
  and `3`
- **AND** the `null` call SHALL fail with a catchable JavaScript error
- **AND** the generated `Encode` SHALL end with the `InvalidOperationException`
  throw for a type that is not a case

#### Scenario: Union in every position
- **GIVEN** a union with cases `Text(string)` and `Buffer(ArrayBuffer)`, used
  as a record field, a list element, a dictionary value, a sync return, a
  `Task` result, a property, a typed event payload on a module and on a shared
  object, a callback argument, a callback result, a shared-object constructor
  parameter, and a shared-object method parameter
- **WHEN** JavaScript passes and receives values through each position
- **THEN** each SHALL decode and encode the case that matches the value
- **AND** a returned buffer SHALL keep its JavaScript identity and release
  exactly once
- **AND** an event payload or callback argument SHALL stay with the author, and
  a callback result SHALL belong to the author

#### Scenario: Union payload holds a shared object inside a record
- **GIVEN** a `[Union]` with a case `Opened(OpenResult Value)`, where
  `OpenResult` is a record with an `Entry` shared-object field
- **WHEN** the generator runs and JavaScript passes and receives the union
- **THEN** the generator SHALL report no diagnostic
- **AND** the field SHALL decode to the managed instance and encode to the
  strictly equal JavaScript object

#### Scenario: Leaf payload releases once
- **GIVEN** `string Write(Content content)` where `Content` has cases
  `Text(string)` and `Buffer(ArrayBuffer)`, on a module and on a shared object
- **WHEN** JavaScript passes a string and then an `ArrayBuffer`
- **THEN** the buffer lease SHALL release exactly once at invocation end
- **AND** the string call SHALL hold no lease

#### Scenario: A failed attempt releases what it decoded
- **GIVEN** a union with cases `Packed(Pair)` and then `Raw(JavaScriptValue)`,
  where `record Pair(ArrayBuffer Data, int Count)` is declared outside the
  union
- **WHEN** JavaScript passes `{ data: buffer, count: 'x' }`
- **THEN** the `Packed` attempt SHALL release its `Data` lease exactly once
- **AND** the value SHALL decode as `Raw`, whose leaf SHALL release exactly
  once at invocation end

#### Scenario: Case construction fails after its payload decoded
- **GIVEN** a case whose constructor throws for a decoded `ArrayBuffer`, before
  a `Raw(JavaScriptValue)` case
- **WHEN** JavaScript passes a buffer that the constructor rejects
- **THEN** the lease SHALL release exactly once
- **AND** the call SHALL fail with the constructor's error, and the `Raw` case
  SHALL NOT be attempted

#### Scenario: A release failure in an attempt propagates
- **GIVEN** the generated codec of a union whose first case has a leaf-bearing
  record payload
- **WHEN** the generator runs
- **THEN** each attempt SHALL catch `AggregateException` and rethrow it before
  the catch that moves to the next case
- **AND** a release failure during a failed attempt SHALL therefore propagate,
  and the later case SHALL NOT be attempted

#### Scenario: Leaf-free union keeps leaf-free glue
- **GIVEN** `int Pick(Choice value)` where `Choice` has cases `Number(double)`
  and `Flag(bool)`
- **WHEN** the generator runs
- **THEN** the generated text SHALL NOT contain `CodecRelease`, and the union
  codec SHALL have no `Release`

#### Scenario: Invalid declarations report EXPOJSI029
- **GIVEN** `[Union]` on a non-record class, on a generic abstract record, on
  an abstract record with a parameter list, on a private nested union, on a
  union with no cases, on a union whose cases are in two partial declarations,
  and on a union with a case `Many(IReadOnlyList<Self>)` that contains the
  union itself
- **WHEN** the generator runs, with or without a member that uses each union
- **THEN** it SHALL report `EXPOJSI029` once per declaration, naming the union
  and the reason

#### Scenario: Payload record from a referenced assembly
- **GIVEN** an assembly that declares
  `public record ExternalRecord(string Name, int Count)`, and a project that
  references it and declares `[Union] abstract record Sth` with cases
  `Foo(ExternalRecord Bar)` and `Text(string Value)`, and a method
  `string Describe(Sth value)`
- **WHEN** JavaScript passes `{ name: 'a', count: 2 }` and `'x'`
- **THEN** the generator SHALL report no diagnostic
- **AND** the first value SHALL decode as `Foo` whose `Bar` is
  `ExternalRecord("a", 2)`, and the second as `Text("x")`
- **AND** a method that returns `new Sth.Foo(new ExternalRecord("a", 2))` SHALL
  give JavaScript the object `{ name: 'a', count: 2 }`

#### Scenario: A union from a referenced assembly reports EXPOJSI029
- **GIVEN** a `[Union]` declared in a referenced assembly and a method
  parameter of that type
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI029` at the parameter, naming the union and
  its assembly
- **AND** the parameter SHALL report `EXPOJSI001`, and no binding SHALL be
  emitted for the method

#### Scenario: Invalid cases report EXPOJSI030
- **GIVEN** a union with a case that has no positional parameter, a case with
  two, a non-sealed case, a case with `string Value = ""`, a case with
  `string? Value`, a case with a shared-object payload, a case with a
  `JavaScriptCallback<int>` payload, a case `Address(Uri Value)` declared next
  to a case named `Uri`, a case with a `Func<int>` payload, and a top-level
  record that derives from the union
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI030` for each, naming the case or type, the
  union, and the reason
- **AND** the `Func<int>` case SHALL report the reason `its payload type
  'System.Func<int>' contains a delegate, which is supported only as a method or
  constructor parameter`
- **AND** the no-parameter message SHALL point to an `enum` payload, the
  two-parameter message SHALL point to a record payload, and the nullable
  message SHALL point to a nullable union at the use site
- **AND** a case declared as `Uri(Uri Value)` SHALL also report `EXPOJSI030`,
  next to the C# error CS8910

#### Scenario: A payload that contains itself is rejected
- **GIVEN** a case `Tree(Node)` where
  `record Node(string Name, IReadOnlyList<Node> Children)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI030` for the case before any payload codec
  resolves, and the build SHALL NOT crash

#### Scenario: Duplicate payloads report EXPOJSI031
- **GIVEN** a union with cases `A(string)` and `B(string)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI031` naming the union, the payload type, and
  both cases

#### Scenario: Unreachable cases report EXPOJSI032
- **GIVEN** unions where a case follows a `JavaScriptValue` case; an `int` case
  follows a `double` case; an `int` case followed by a `double` case follows a
  `long` case; a `Uri` case follows a `string` case; a `byte[]` case follows an
  `ArrayBuffer` case; a record case follows a
  `Dictionary<string, JavaScriptValue>` case; an `IReadOnlyList<int>` case
  follows an `IReadOnlyList<JavaScriptValue>` case; a case with record
  payload `Circle(double X, double Y, double Radius)` follows a case with
  record payload `Point(double X, double Y)`; and a `Float32Array` case follows
  a `TypedArray` case
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI032` for each later case, naming it, the
  union, and the earlier case
- **AND** it SHALL NOT report `EXPOJSI032` for `int` then `double`, `Uri` then
  `string`, payload `Circle` then payload `Point`, `Dictionary<string, int>`
  then `IReadOnlyList<int>`, payload `Point` then a record payload
  `Line(string X, double Y)`, `Float32Array` then `TypedArray`, or
  `Float32Array` then `Int16Array`

#### Scenario: Reachable through record defaults
- **GIVEN** a union with cases `Dot(Point)` and then `Relaxed(Partial)`, where
  `record Point(double X, double Y)` and
  `record Partial(double X, double Y = 0, double Z = 0)`
- **WHEN** the generator runs and JavaScript passes `{ x: 1 }`
- **THEN** it SHALL NOT report `EXPOJSI032`
- **AND** the value SHALL decode as `Relaxed`

#### Scenario: A JavaScriptValue dictionary takes every object
- **GIVEN** a union with cases `Bag(Dictionary<string, JavaScriptValue>)` and
  then `Text(string)`
- **WHEN** JavaScript passes a plain object, an array, a `Uint8Array`, an
  object with a null prototype, a `Map`, a `Date`, and an object with a
  non-enumerable property
- **THEN** every value SHALL decode as `Bag`

#### Scenario: A case type outside its union is rejected
- **GIVEN** a method `int M(NonceInput.Bytes bytes)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI001` naming `NonceInput.Bytes`, and SHALL NOT
  generate a record codec for it

#### Scenario: Generated union codecs avoid reflection
- **GIVEN** the generated provider of a project that uses unions
- **WHEN** a reviewer searches it for `GetType(`, `typeof(`, `MethodInfo`,
  `Activator`, `DynamicInvoke`, and `object?[]`
- **THEN** the union codecs SHALL contain none of them

#### Scenario: Either is gone
- **GIVEN** the repository after this change
- **WHEN** a reviewer runs
  `git grep -n -e "Either[<]" -e "Either[C]odec" -e "IJavaScriptValueKind[C]odec" -- packages apps docs/specs docs/module-authoring-guide.md`
- **THEN** it SHALL print nothing

#### Scenario: Tuple payload in a union
- **GIVEN** a union with cases `Pair((double, double) Value)` and
  `Label(string Value)`
- **WHEN** JavaScript passes `[1.5, 2]` and `'abc'`, and authored code returns
  `Pair((3, 0))`
- **THEN** the inputs SHALL decode as `Pair` and `Label`
- **AND** JavaScript SHALL receive `[3,0]`

#### Scenario: Labeled and unlabeled tuple cases
- **GIVEN** a union with cases `Point((double X, double Y) Value)` and then
  `Range((double, double) Value)`
- **WHEN** JavaScript passes `{ x: 1, y: 2 }` and `[1, 2]`
- **THEN** the first SHALL decode as `Point` and the second as `Range`, because
  the `Point` test finds no `x` in the array

#### Scenario: Later tuple case is unreachable
- **GIVEN** a union with cases `Any(IReadOnlyList<JavaScriptValue> Value)` and
  then `Pair((int, int) Value)`, a union with cases
  `Ints(IReadOnlyList<int> Value)` and then `Pair((int, int) Value)`, and a
  union with cases `A((int, int) Value)` and then
  `B(ValueTuple<int, int> Value)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI032` for both `Pair` cases and `EXPOJSI031`
  for `B`

#### Scenario: Tuple names make payloads different
- **GIVEN** a union with cases `A(IReadOnlyList<(int X, int Y)> Value)` and then
  `B(IReadOnlyList<(int A, int B)> Value)`
- **WHEN** the generator runs and JavaScript passes `[{ a: 1, b: 2 }]`
- **THEN** it SHALL report no `EXPOJSI031` and no `EXPOJSI032`
- **AND** the value SHALL decode as `B`

#### Scenario: Invalid tuple in a union payload
- **GIVEN** a union that no member uses, with cases
  `Bad(IReadOnlyList<(int a, int)> Value)` and `Text(string Value)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI030` once for `Bad` with
  `its payload holds tuple '(int a, int)', which cannot cross to JavaScript: it names some elements but not all; name every element to cross as an object, or none to cross as an array`
- **AND** it SHALL NOT report `EXPOJSI039`

#### Scenario: A symbol reaches no typed case
- **GIVEN** a union with cases `Text(string)` and `Count(int)`
- **WHEN** JavaScript passes `Symbol("s")` and then `10n`
- **THEN** `Decode` SHALL throw `UnionCaseMismatchException` whose message ends
  with `but received symbol` and `but received bigint`

#### Scenario: Lists and dictionaries of free-form values are not union payloads
- **GIVEN** a union with cases `Bag(IReadOnlyDictionary<string, object?>)`,
  `Items(IReadOnlyList<object?>)`, `Targets(IReadOnlyList<JavaScriptObject>)`,
  `Options(Settings)` and `Pair((object? First, object? Second))`, where `record
  Settings(string Name, object? Extra)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI030` for `Bag`, `Items` and `Targets`, with
  the reason that the payload holds free-form values or `JavaScriptObject` in a
  list or dictionary
- **AND** it SHALL accept `Options` and `Pair`

### Requirement: Union Cases Are Tested Before They Are Attempted

A generated union `Decode` SHALL test the value before it attempts a case, when
a later case of the same union decodes the same value kind. The last case of a
kind SHALL be attempted with no test, so that its own error is the cause of the
mismatch error. A case that no later case shares a kind with SHALL have no test.
Without a test, a valid call pays for one thrown and caught exception for each
earlier case of its kind, which costs several times the call itself.

A test SHALL NOT refuse a value that the payload codec accepts. It MAY pass a
value that the codec then refuses. The tests are:

- A record or a labeled tuple: no required property reads as `undefined`. The
  test SHALL read the properties in field order and SHALL stop at the first
  `undefined`. It SHALL read a property as the codec does and SHALL NOT ask
  whether the property exists, because a Proxy can return a value for a
  property that it reports as absent. A record with no required property has no
  test.
- `IReadOnlyList<T>` or an unlabeled tuple: `Array.isArray` does not return
  `false`.
- A typed array kind, `TypedArray`, or `DataView`: the prototype probe of its
  codec.
- `Uri`, `Guid`, `DateTimeOffset`, or `TimeSpan`: the `Try` form of the parse
  that its codec uses, with the same arguments.
- A string enum: the string is one of the declared strings. A number enum: the
  number is one of the declared values. An enum with no member has no test.

A nested union SHALL have no test. Its codec attempts the last case of each kind
with no test and continues after a case that throws, so a test from outside
would have to repeat its decode to keep the winning case.

A dictionary SHALL have no test, and a record test SHALL NOT refuse an array. An
array decodes as a dictionary, and an array that has the required properties
decodes as a record, so such a test would change the winning case. The other
payload types accept every ordinary value of their kind and have no test.

A test SHALL run inside the attempt, so an exception from a getter or a Proxy
fails that case only. A test and a successful attempt each read the required
properties, so a getter on the value can run twice. A getter that returns
another value on the second read can change the winning case. A decode path that
reads each property once was rejected, because each record codec would then have
two decode paths that must agree.

Each `DotnetRuntimeContext` SHALL own one `Array.isArray` function for these
tests. The first list or tuple test SHALL read it from the globals, and the
context SHALL release it once when it is disposed. The test SHALL trust the
function that it reads, as the typed array probes trust the prototypes. A
function replaced after that read SHALL NOT change a test. When `Array` or
`Array.isArray` is not a function at that read, the test SHALL pass for the life
of the context, and the codec decides. The tests use no new ABI surface and no
reflection.

#### Scenario: A refused case throws no exception
- **GIVEN** the unions `Address(Uri)` then `Text(string)`, `Round(Circle)` then
  `Dot(Point)`, and `Items(IReadOnlyList<int>)` then `Named(Entry)`
- **WHEN** JavaScript passes `'hello'`, `{ x: 1, y: 2 }`, and `{ name: 'a' }`
- **THEN** they SHALL decode as `Text`, `Dot`, and `Named`
- **AND** no managed exception SHALL be thrown on the JavaScript thread during
  the calls

#### Scenario: A dictionary case takes an array
- **GIVEN** a union with cases `Map(Dictionary<string, int>)` and then
  `Items(IReadOnlyList<int>)`
- **WHEN** JavaScript passes `[1, 2]`
- **THEN** it SHALL decode as `Map`

#### Scenario: Optional record fields are not tested
- **GIVEN** a union with cases `Note(UnionNote)` and then `Named(Entry)`, where
  `record UnionNote(string Title, string? Detail, int Count = 3)`
- **WHEN** JavaScript passes `{ title: 'a' }`
- **THEN** it SHALL decode as `Note` with a `null` detail and a count of `3`

#### Scenario: Inherited and Proxy properties pass the record test
- **GIVEN** a union with cases `Round(Circle)` and then `Dot(Point)`
- **WHEN** JavaScript passes an object that inherits `x`, `y`, and `radius`, and
  a Proxy that returns them from `get` and returns `false` from `has`
- **THEN** both SHALL decode as `Round`

#### Scenario: A getter throws during a test
- **GIVEN** the same union
- **WHEN** JavaScript passes `{ x: 1, y: 2 }` with a `radius` getter that throws
- **THEN** it SHALL decode as `Dot`

#### Scenario: A getter runs in the test and in the decode
- **GIVEN** the same union
- **WHEN** JavaScript passes a value with `x`, `y`, and `radius`, where `x` is a
  getter that counts its calls
- **THEN** it SHALL decode as `Round`, and the count SHALL be 2

#### Scenario: Enum tests accept what the codec accepts
- **GIVEN** a union with a number enum case and then a `double` case, where two
  members of the enum have the value `1` and one has the value `2`
- **WHEN** JavaScript passes `1`, `3`, and `2.5`
- **THEN** `1` SHALL decode as the enum case, and `3` and `2.5` SHALL decode as
  the `double` case
- **AND** no managed exception SHALL be thrown on the JavaScript thread during
  the calls

#### Scenario: A nested union decides for itself
- **GIVEN** a union with cases `In(Inner)` and then `Num(double)`, where the
  last number case of `Inner` is a number enum with the values `1` and `2`
- **WHEN** JavaScript passes `1.4`
- **THEN** it SHALL decode as `In`, because the enum codec rounds the number

#### Scenario: A getter throws inside a nested union
- **GIVEN** a union with cases `In(Shape)` and then `Named(Entry)`, where
  `Shape` has the cases `Round(Circle)` and `Dot(Point)`
- **WHEN** JavaScript passes `{ x: 1, y: 2, name: 'a' }` with a `radius` getter
  that throws
- **THEN** it SHALL decode as `In(Dot)`

#### Scenario: Cases of different kinds have no test
- **GIVEN** a union with cases `Text(string)`, `Items(IReadOnlyList<int>)`, and
  `Flag(bool)`
- **WHEN** the generator runs
- **THEN** each attempt SHALL call its payload codec directly after the kind
  condition

### Requirement: Typed Arrays And DataView Are Buffer Views

`Expo.ModulesCore` SHALL provide `TypedArray`, `TypedArray<T>`,
`TypedArrayKind`, the eleven sealed kinds `Int8Array`, `Uint8Array`,
`Uint8ClampedArray`, `Int16Array`, `Uint16Array`, `Int32Array`, `Uint32Array`,
`Float32Array`, `Float64Array`, `BigInt64Array`, and `BigUint64Array` with
element types `sbyte`, `byte`, `byte`, `short`, `ushort`, `int`, `uint`,
`float`, `double`, `long`, and `ulong`, and the sealed `DataView`, which SHALL
NOT derive from `TypedArray`. An author SHALL NOT be able to derive a new kind.
Each view SHALL own one `ArrayBuffer` lease plus a byte offset and a byte
length, SHALL copy no bytes when it is decoded or encoded, and SHALL release the
lease once on `Dispose`, which is idempotent. The one exception is the encoding
of a native-backed view in a host without MutableBuffer-backed ArrayBuffers: it
copies the whole buffer of the view (see `#### Scenario: JavaScript and native
backing are encoded`). The `TypedArray` base constructor
and the `DataView` constructor SHALL take the byte offset and the byte length,
and SHALL reject a negative offset or length and a range past the end of the
buffer with `ArgumentOutOfRangeException`. The `TypedArray` base constructor
SHALL also reject an offset that is not a multiple of the element size and a
byte length that is not a multiple of the element size, with the same exception.
`Length` SHALL be the element count and `ByteLength` SHALL be `Length *
BytesPerElement`. `WithElements` and `WithReadOnlyElements` SHALL lend a
`Span<T>` or `ReadOnlySpan<T>` over exactly the view's bytes for the synchronous
callback only, and a write SHALL be visible to JavaScript. Before each element
borrow of a non-empty view, they SHALL check that the storage address is a
multiple of `BytesPerElement`, on every target, and SHALL throw
`InvalidOperationException` before the callback runs when it is not. Byte
callbacks, `ToArray`, `ToArrayAsync`, and `CopyFrom` SHALL work on storage at
any address. `Allocate` and `CopyFrom` on each sealed kind and on `DataView`
SHALL create a native-backed view. They SHALL throw
`ArgumentOutOfRangeException` and allocate nothing for a negative length or for
a byte length above `int.MaxValue`. `Retain` SHALL return a view of the same
sealed type with its own lease. `Uint8Array` SHALL have `Buffer`, `ByteOffset`,
`Length` (the byte count), `Allocate`, `CopyFrom`, `Retain` returning
`Uint8Array`, `ToArray`, `ToArrayAsync`, the `WithBytes` and `WithReadOnlyBytes`
families, and `Dispose`. A JavaScript-backed view SHALL check, each time it
fetches its bytes, that the buffer is attached where the engine can tell and
that its length did not change. While a callback borrows JavaScript-backed
storage, no JavaScript SHALL run on that runtime (see `### Requirement:
Low-Level ArrayBuffer Wrappers` in `managed-jsi-wrappers.md`, whose `####
Scenario: The host has no MutableBuffer-backed ArrayBuffer` is the one
exception). No reflection
SHALL be used to create a view.

Element access is a callback that lends a span, not an indexer as on upstream
iOS and Android. Each borrow of JavaScript-backed bytes is one bridge call that
must run on the JavaScript thread, so an indexer would hide one bridge call per
element. Upstream holds a raw pointer for the life of the object; this bridge
lends it only inside a callback.

`DataView` is not a `TypedArray`, unlike upstream Android. A `DataView` has no
element type and no `length` in JavaScript, so a `TypedArray` parameter that
accepted one would receive a value with no `Kind` and no elements.

The view constructors check the offset and the length against the retained
buffer, because both come from JavaScript properties that a value can shadow,
and a spoofed value passes the prototype check. The storage address is checked
at each element borrow, on every target, because `MemoryMarshal.Cast` is
supported only where misaligned access is allowed or the memory is aligned, and
a `jsi::MutableBuffer` from other native code can start at any address. Running
the check on every target makes CI prove that JavaScript-created and
bridge-allocated storage pass it. Copying misaligned storage was rejected: it
hides a copy behind an API that promises none, and a write would reach
JavaScript only after the callback. A typed element and the JavaScript array
read the same bytes in the same process, so no byte-order rule applies to
elements.

#### Scenario: In-place write for every kind
- **GIVEN** for each of the eleven kinds a method that takes that kind and
  writes the largest and the smallest value of its element type to elements 0
  and 1
- **WHEN** JavaScript passes a new array of 4 elements of that kind and reads it
  after the call
- **THEN** elements 0 and 1 SHALL hold those values, and elements 2 and 3 SHALL
  be zero
- **AND** `BigInt64Array` SHALL read `-(2n ** 63n)` and `2n ** 63n - 1n`, and
  `BigUint64Array` SHALL read `2n ** 64n - 1n`
- **AND** the lease SHALL be released once at invocation end

#### Scenario: Sub-view keeps offset and length
- **GIVEN** a method `string Describe(Float32Array samples)`
- **WHEN** JavaScript passes `new Float32Array(buffer, 8, 3)` over a 32-byte
  buffer
- **THEN** authored code SHALL see `ByteOffset 8`, `Length 3`, `ByteLength 12`,
  `BytesPerElement 4`, and exactly those three elements

#### Scenario: Empty view
- **GIVEN** a method that takes and returns each kind, and one for `DataView`
- **WHEN** JavaScript passes a view of length 0
- **THEN** authored code SHALL get `Length 0` and an empty span, and JavaScript
  SHALL receive a view of the same kind with length 0

#### Scenario: Shadowed view fields cannot reach outside the buffer
- **GIVEN** an object with `Float32Array.prototype` and its own `buffer`,
  `byteOffset`, and `byteLength` properties, over an 8-byte buffer
- **WHEN** JavaScript passes it with `byteOffset 0` and `byteLength 8`, then
  `byteOffset 0` and `byteLength 16`, then `byteOffset 2` and `byteLength 4`,
  then `byteOffset 0` and `byteLength 6`
- **THEN** the first SHALL decode as two elements
- **AND** each of the others SHALL throw `ArgumentOutOfRangeException`, SHALL
  release its lease once, and authored code SHALL NOT run
- **AND** the `byteOffset 2` row SHALL fail only because of offset alignment,
  since its range fits in the buffer

#### Scenario: Element borrow rejects misaligned storage
- **GIVEN** the internal helper that turns borrowed bytes into an element span,
  and native memory from `NativeMemory.AlignedAlloc(64, 16)`
- **WHEN** it is called for `double` with a 16-byte span that starts at that
  address, then at that address plus 1, then with an empty span at that address
  plus 1, and for `byte` at that address plus 1
- **THEN** the first SHALL lend two elements, the second SHALL throw
  `InvalidOperationException` before the callback runs, the third SHALL lend an
  empty span, and the `byte` call SHALL lend 16 elements

#### Scenario: Allocation length overflow
- **GIVEN** `Float64Array.Allocate(int.MaxValue / 8 + 1)`,
  `BigInt64Array.Allocate(-1)`, and `Float64Array.CopyFrom` with a span of
  `int.MaxValue / 8 + 1` elements that `MemoryMarshal.CreateReadOnlySpan` builds
  over a reference that is never read
- **WHEN** each runs
- **THEN** each SHALL throw `ArgumentOutOfRangeException` and SHALL allocate no
  buffer

#### Scenario: Native-backed views
- **GIVEN** `Int16Array.Allocate(3)`, `Float64Array.CopyFrom([1.5, 2.5])`, and
  `DataView.Allocate(4)`
- **WHEN** authored code writes through `WithElements` or `WithBytes`, retains,
  and disposes the original
- **THEN** the retained view SHALL read the written values and SHALL have the
  same sealed type
- **AND** `Allocate` SHALL be zero-filled, and `CopyFrom` SHALL not alias its
  source

#### Scenario: Uint8Array source compatibility
- **GIVEN** code that uses `Uint8Array.Allocate`, `CopyFrom`, `Buffer`,
  `ByteOffset`, `Length`, `Retain`, `ToArray`, `ToArrayAsync`, and the
  `WithBytes` and `WithReadOnlyBytes` families
- **WHEN** it is compiled
- **THEN** it SHALL compile, and `Retain()` SHALL return `Uint8Array`

### Requirement: Typed Array Codecs Prove The Kind By Prototype

Each of the eleven kinds SHALL have its own codec struct named `<Kind>Codec`,
`TypedArray` SHALL have `TypedArrayCodec`, and `DataView` SHALL have
`DataViewCodec`. Each SHALL be an ordinary `IJavaScriptCodec<T>` that holds a
leaf. A kind codec SHALL prove the kind by prototype-chain membership
(`<Kind>.prototype.isPrototypeOf`), SHALL accept a subclass instance, and SHALL
reject every other value before authored code runs. `TypedArrayCodec` SHALL
first test membership of `%TypedArray%.prototype`, found as
`Object.getPrototypeOf(Uint8Array.prototype)`, and SHALL reject a value that
fails it without running the kind probes. It SHALL then test the eleven kinds in
`TypedArrayKind` order, SHALL stop at the first match, and SHALL return the
sealed type of that kind. The pre-check and these probes SHALL call
`Uint8Array.prototype.isPrototypeOf`. The failure description SHALL run the
eleven kind probes only after a passed `%TypedArray%` pre-check. `DataViewCodec`
SHALL use `DataView.prototype.isPrototypeOf`. A typed array of a kind outside
the eleven SHALL be rejected as another object.

Each `DotnetRuntimeContext` SHALL own one prototype cache for these codecs. The
first typed-array or `DataView` decode with a context SHALL read from the
globals the prototype of each of the eleven kinds and of `DataView`, the
`isPrototypeOf` function of each of those prototypes, and
`%TypedArray%.prototype`. The cache SHALL hold each as an owned handle until the
context is disposed. A later decode with the context SHALL read no global and no
property to probe a kind: each probe SHALL be one `isPrototypeOf` call. A global
constructor that is not a function, a `prototype` that is not an object, or an
`isPrototypeOf` that is not a function at that first read SHALL make each probe
that needs it report no match, and SHALL NOT throw. That result SHALL hold for
the life of the context, and a global replaced or added after the first read
SHALL NOT change a probe. If the first read throws, the cache SHALL release
every handle it read and SHALL stay empty, and the next decode SHALL read again.
If JavaScript that the first read runs starts another decode with the same
context, the cache SHALL end with one set of handles. Disposing the context
SHALL release each held handle once. A decode SHALL throw
`ArgumentNullException` for a null context, and `ObjectDisposedException` for a
context that is disposed or being disposed, before it runs JavaScript. Two
contexts, on one runtime or on two, SHALL NOT share a cache.

Encode SHALL ignore the context and SHALL read the global constructor of the
kind on each call. Encode of a kind whose global constructor is not a function
SHALL throw `InvalidOperationException` that names the kind. Decoding SHALL
retain the backing buffer without copying bytes and SHALL read `buffer`,
`byteOffset`, and `byteLength` from the value. Encoding SHALL build a new
JavaScript view over the encoded buffer through the global constructor of the
kind, with the byte offset and the element count, or the byte length for
`DataView`, and SHALL leave the managed view usable. A JavaScript-backed buffer
SHALL keep its JavaScript identity. The view object SHALL be new, and a subclass
instance SHALL come back as its base kind. `Release` SHALL dispose the view and
SHALL accept `null`. `byte[]`, `ArrayBuffer`, `Memory<byte>`, and
`ReadOnlyMemory<byte>` SHALL NOT accept a typed array or a `DataView`. No native
or ABI surface SHALL be added for typed arrays or `DataView`. No codec struct
SHALL hold state: the prototype cache of the context SHALL be the only
per-context state of these codecs.

Prototype-chain membership accepts a subclass instance. The upstream Android
check, which calls the intrinsic `%TypedArray%.prototype[Symbol.toStringTag]`
getter, was rejected: it rejects a prototype spoof that the view checks already
make safe. The `%TypedArray%` pre-check makes a value that is not a typed array
cost one check instead of eleven, which matters for a union whose `TypedArray`
case comes before a record case.

The runtime context caches the prototypes and their `isPrototypeOf` functions,
because a probe that read the globals on every decode would make a `TypedArray`
parameter that receives the last kind cost more than 5 times a `Uint8Array`
parameter on the testhost. The cache tests the same prototypes with the same
functions, so it accepts the same values. On the testhost, a `TypedArray`
parameter that receives the last kind costs at most 5 times a `Uint8Array`
parameter, and a `Float32Array` parameter at most 1.25 times. The cache is
filled at the first decode, not when the context is created, so an app that
passes no typed array pays nothing. A returned view is a new JavaScript object,
because a view holds a buffer lease and not a handle to the JavaScript view.

#### Scenario: Subclass instance
- **GIVEN** a method `void Fill(Float32Array samples)` that writes `0.5` to
  every element
- **WHEN** JavaScript passes `Reflect.construct(Float32Array, [4], Audio)`,
  where `Audio` is a function whose `prototype` is
  `Object.create(Float32Array.prototype)` (the testhost has no `class` syntax)
- **THEN** every element SHALL be `0.5` after the call
- **AND** the same value passed to a `TypedArray` parameter SHALL decode as
  `Float32Array`

#### Scenario: An absent global constructor is no match
- **GIVEN** `globalThis.BigUint64Array = undefined` in the testhost before the
  first typed-array decode with a context, a `BigUint64Array` parameter, a
  `TypedArray` parameter, and a method that returns `BigUint64Array.Allocate(1)`
- **WHEN** JavaScript passes `{}` to the `BigUint64Array` parameter and a
  `Float32Array` to the `TypedArray` parameter, and calls the method
- **THEN** the first SHALL throw `NotTypedArrayException` with `Expected a
  BigUint64Array, but got another object`, the second SHALL decode as
  `Float32Array`, and the third SHALL throw `InvalidOperationException` with
  `The JavaScript runtime has no global BigUint64Array constructor.`
- **AND** no wrapper error SHALL escape from a probe

#### Scenario: A plain object costs one pre-check
- **GIVEN** a `TypedArray` parameter and a union with cases
  `Samples(TypedArray)` and `Point(Point)`, where `Point` is a record
- **WHEN** JavaScript passes `{ x: 1, y: 2 }` to each
- **THEN** the parameter SHALL throw `Expected a typed array, such as a
  Uint8Array, but got another object`, and the union SHALL decode as `Point`
- **AND** after a first decode has filled the context's cache, the testhost
  owned-handle counters (the pattern of `HandleCountTests.cs`) SHALL show that
  the `TypedArray` call with `{}` creates fewer owned handles than the same call
  with `Object.create(Object.getPrototypeOf(Uint8Array.prototype))`, which
  passes the pre-check and runs all eleven probes

#### Scenario: The globals are read once per context
- **GIVEN** a context and a `Float32Array` argument
- **WHEN** `Float32ArrayCodec` decodes it three times
- **THEN** the second and the third decode SHALL create the same number of owned
  handles, fewer than the first
- **AND** after the first decode, a `TypedArray` decode of an `Int8Array` SHALL
  create, in the testhost counters, the handles of one `isPrototypeOf` call more
  than an `Int8ArrayCodec` decode of it: 2 linked and 1 unlinked
- **AND** a `TypedArray` decode of a `BigUint64Array` SHALL create ten times
  that more than a `TypedArray` decode of an `Int8Array`

#### Scenario: Context teardown releases the cached prototypes
- **GIVEN** a context that has decoded a typed array, and on another runtime a
  context that has not
- **WHEN** each context is disposed on its runtime thread
- **THEN** the first SHALL release 25 more value handles than the second: the
  eleven kind prototypes and `DataView.prototype`, the `isPrototypeOf` function
  of each, and `%TypedArray%.prototype`
- **AND** a second `Dispose` SHALL release no more
- **AND** a later decode with the first context SHALL throw
  `ObjectDisposedException` and SHALL hold no lease

#### Scenario: Production-order teardown sweeps the cached prototypes
- **GIVEN** a filled prototype cache, and a host that controls its runtime thread
- **WHEN** the host prepares the runtime for invalidation, invalidates it, and
  then disposes the cache off the runtime thread
- **THEN** preparation SHALL sweep every owned handle that the cache held
- **AND** the dispose SHALL NOT throw, and no owned handle SHALL be abandoned

#### Scenario: A failed or nested first read leaves one set of handles
- **GIVEN** a `DataView` global whose getter throws, and separately an
  `Int8Array` global whose getter decodes a `Float32Array` with the same cache
  once
- **WHEN** the first probe runs in each case
- **THEN** the throwing read SHALL throw, the cache SHALL hold no handle, and a
  probe after the getter is restored SHALL fill it
- **AND** the nested read SHALL leave the cache with 25 held handles, and both
  probes SHALL return `true`

#### Scenario: Each context has its own cache
- **GIVEN** two contexts on one runtime and a third context on a second runtime
- **WHEN** each decodes a `Float32Array`
- **THEN** the first decode with each context SHALL read the globals, so each
  SHALL create the same number of owned handles, more than a second decode with
  the first context
- **AND** disposing the second and the third context SHALL NOT change a later
  decode with the first

#### Scenario: A global changed after the first decode is not seen
- **GIVEN** a context, a `BigUint64Array` created before
  `globalThis.BigUint64Array = undefined`, and a first decode of a
  `Float32Array` with the context
- **WHEN** JavaScript then restores `BigUint64Array`, sets
  `globalThis.Float32Array = undefined`, and passes the same `Float32Array` and
  the `BigUint64Array`
- **THEN** `Float32ArrayCodec` and `TypedArrayCodec` SHALL decode the
  `Float32Array` as `Float32Array`
- **AND** `BigUint64ArrayCodec` SHALL throw `NotTypedArrayException` with
  `Expected a BigUint64Array, but got another object`
- **AND** encode of a `Float32Array` SHALL throw `InvalidOperationException`
  with `The JavaScript runtime has no global Float32Array constructor.`, because
  encode reads the global on each call

#### Scenario: A typed-array decode needs a live context
- **GIVEN** `Float32ArrayCodec`, `TypedArrayCodec`, and `DataViewCodec`, and a
  matching view for each
- **WHEN** each decodes with a null context, and then with a disposed context
- **THEN** each SHALL throw `ArgumentNullException`, and then
  `ObjectDisposedException`
- **AND** no lease SHALL be taken

#### Scenario: Abstract parameter receives the sealed kind
- **GIVEN** a method `string KindOf(TypedArray array)` that returns `array.Kind`
  and the name of the C# type
- **WHEN** JavaScript passes one array of each of the eleven kinds
- **THEN** each call SHALL return the matching `TypedArrayKind` and the matching
  sealed type

#### Scenario: Return, async result, and property
- **GIVEN** a method `Int32Array Make()`, a `Task<Float64Array>` method, a
  `TypedArray` method that returns a `Uint16Array`, a `DataView` method, and a
  `BigInt64Array?` property
- **WHEN** JavaScript reads them
- **THEN** each SHALL be an instance of the matching JavaScript constructor with
  matching elements, `byteOffset`, and `length`, and `null` for a null property
- **AND** each returned view SHALL release its lease exactly once

#### Scenario: Returned JavaScript-backed view shares the buffer
- **GIVEN** a method `Float32Array Echo(Float32Array samples)` that returns its
  argument
- **WHEN** JavaScript passes `a` and receives `b`
- **THEN** `b.buffer === a.buffer` SHALL be `true`, and `b === a` SHALL be
  `false`

#### Scenario: Binary copy codecs reject views
- **GIVEN** `byte[]`, `ArrayBuffer`, `Memory<byte>`, and `ReadOnlyMemory<byte>`
  parameters
- **WHEN** JavaScript passes a `Float32Array` or a `DataView`
- **THEN** each call SHALL fail with the same exception and message as for a
  `Uint8Array`

#### Scenario: Codecs avoid reflection
- **GIVEN** the typed-array and `DataView` codec sources
- **WHEN** a reviewer runs `rg -n
  "MethodInfo|DynamicInvoke|Activator|MakeGenericType|GetType\(\)"
  packages/expo-modules-dotnet/managed/packages/Expo.ModulesCore/Codecs`
- **THEN** it SHALL print no match in those sources

### Requirement: Typed Array Decode Errors Name Both Kinds

A rejected value SHALL throw before authored code runs, with the message
`Expected <expected>, but got <received>` and no trailing period. `<expected>`
SHALL be the kind name with its article (`an` when the name starts with `Int`,
otherwise `a`), `a typed array, such as a Uint8Array` for `TypedArray`, and `a
DataView` for `DataView`. `<received>` SHALL be the kind name with its article
for a typed array of another kind; `a DataView`; ``an ArrayBuffer. Pass a view
of the buffer, for example `new <Kind>(buffer)` `` for an `ArrayBuffer`, where
`<Kind>` is the expected kind, `Uint8Array` for `TypedArray`, and `DataView` for
`DataView`; `another object` for any other object; `<a kind> whose buffer is not
an ArrayBuffer`, `<a kind> whose byteOffset is not a whole number from 0 to
2147483647`, or the same for `byteLength`, for a value that passed the probe as
that kind or as `a DataView`; `<a kind> whose <field> cannot be read`, with the
engine error as the cause, when reading `buffer`, `byteOffset`, or `byteLength`
of such a value throws; and `undefined`, `null`, `a boolean`, `a number`,
`a string`, `a function`, `a symbol`, or `a bigint` otherwise. A symbol and a
bigint SHALL be named from their value kinds. A view of the wrong kind SHALL
throw `TypedArrayKindMismatchException` with `Expected` and `Received`. Every
other rejected value SHALL throw `NotTypedArrayException` with `Expected`. A
field failure SHALL be found before the buffer is retained, so it SHALL hold no
lease. Both SHALL derive from `CodedException`, and their codes SHALL be the
derived `ERR_TYPED_ARRAY_KIND_MISMATCH` and `ERR_NOT_TYPED_ARRAY`, the codes of
upstream iOS. A nullable position SHALL decode `null` and `undefined` to C#
`null` and SHALL reject every other wrong value, a symbol and a bigint included,
with the same errors.

The text is the upstream Android text, for all twelve types including
`Uint8Array`, because it names both kinds and tells the caller how to fix a bare
`ArrayBuffer`. The codes are the upstream iOS codes; upstream Android has none.
A symbol and a bigint are not nullish, so a nullable position rejects them as
every nullable codec does (see `### Requirement: Value Kind ABI Classifies Every
JSI Value` in `runtime-and-abi.md`).

#### Scenario: Wrong kind
- **GIVEN** a method `void Fill(Float32Array samples)`
- **WHEN** JavaScript passes `new Uint8Array(4)`, `new Int16Array(2)`, and `new
  DataView(new ArrayBuffer(4))`
- **THEN** JavaScript SHALL catch `Expected a Float32Array, but got a
  Uint8Array`, `Expected a Float32Array, but got an Int16Array`, and `Expected a
  Float32Array, but got a DataView`
- **AND** each error SHALL have `code === 'ERR_TYPED_ARRAY_KIND_MISMATCH'`

#### Scenario: Bare buffer and other values
- **GIVEN** the same `Fill` method and a `Float32Array?` parameter
- **WHEN** JavaScript passes `new ArrayBuffer(8)`, `{}`, `[1, 2]`, `5`, `'x'`,
  `null`, and `undefined`
- **THEN** `Fill` SHALL throw ``Expected a Float32Array, but got an ArrayBuffer.
  Pass a view of the buffer, for example `new Float32Array(buffer)` ``, then
  `another object` twice, then `a number`, `a string`, `null`, and `undefined`
- **AND** each error SHALL have `code === 'ERR_NOT_TYPED_ARRAY'`
- **AND** the nullable parameter SHALL pass C# `null` for `null` and `undefined`
  and SHALL throw for the rest

#### Scenario: Symbol and bigint
- **GIVEN** the same `Fill` method and a `Float32Array?` parameter
- **WHEN** JavaScript passes `Symbol('x')` and `5n` to each
- **THEN** `Fill` SHALL throw `Expected a Float32Array, but got a symbol` and
  `Expected a Float32Array, but got a bigint`, each with `code ===
  'ERR_NOT_TYPED_ARRAY'`
- **AND** the nullable parameter SHALL throw the same errors

#### Scenario: Unusable view fields after a passed probe
- **GIVEN** the same `Fill` method and `Float32Array` objects whose own
  `buffer`, `byteOffset`, or `byteLength` property is shadowed with
  `Object.defineProperty`
- **WHEN** JavaScript passes one with `buffer` `5`, one with `byteOffset` `1.5`,
  one with `byteLength` `-1`, and one with `byteLength` `2 ** 31`
- **THEN** the messages SHALL be `Expected a Float32Array, but got a
  Float32Array whose buffer is not an ArrayBuffer`, then `... whose byteOffset
  is not a whole number from 0 to 2147483647`, then the `byteLength` form twice
- **AND** each SHALL be a `NotTypedArrayException` with `code ===
  'ERR_NOT_TYPED_ARRAY'` and SHALL hold no lease

#### Scenario: Objects that only look like a view
- **GIVEN** `void Fill(Float32Array samples)` and `void View(DataView view)`
- **WHEN** JavaScript passes `Object.create(Float32Array.prototype)` to `Fill`,
  and `Object.create(DataView.prototype)` and `new Proxy(new DataView(new
  ArrayBuffer(4)), {})` to `View`
- **THEN** the messages SHALL be `Expected a Float32Array, but got a Float32Array
  whose buffer cannot be read` and `Expected a DataView, but got a DataView whose
  buffer cannot be read`
- **AND** each SHALL be a `NotTypedArrayException` with `code ===
  'ERR_NOT_TYPED_ARRAY'`, SHALL have the engine error as its cause, and SHALL
  hold no lease

#### Scenario: A view field whose getter throws
- **GIVEN** `void Fill(Float32Array samples)` and a `Float32Array` whose own
  `byteOffset` property is a getter that throws
- **WHEN** JavaScript passes it, and then one with a throwing `byteLength`
- **THEN** the messages SHALL be `Expected a Float32Array, but got a Float32Array
  whose byteOffset cannot be read`, and the same for `byteLength`
- **AND** each SHALL have the thrown error as its cause and SHALL hold no lease

#### Scenario: Abstract and DataView parameters
- **GIVEN** `void Any(TypedArray array)` and `void View(DataView view)`
- **WHEN** JavaScript passes a `DataView` to `Any`, an `ArrayBuffer` to `Any`, a
  `Uint8Array` to `View`, and an `ArrayBuffer` to `View`
- **THEN** the messages SHALL be `Expected a typed array, such as a Uint8Array,
  but got a DataView`, ``Expected a typed array, such as a Uint8Array, but got
  an ArrayBuffer. Pass a view of the buffer, for example `new
  Uint8Array(buffer)` ``, `Expected a DataView, but got a Uint8Array`, and
  ``Expected a DataView, but got an ArrayBuffer. Pass a view of the buffer, for
  example `new DataView(buffer)` ``

#### Scenario: Uint8Array errors name both kinds
- **GIVEN** a method `void Fill(Uint8Array bytes)`
- **WHEN** JavaScript passes `new Int32Array(1)` and `{}`
- **THEN** the messages SHALL be `Expected a Uint8Array, but got an Int32Array`
  and `Expected a Uint8Array, but got another object`

### Requirement: Typed Arrays Compose In Every Codec Position

Each of the eleven kinds, `TypedArray`, and `DataView` SHALL be accepted in
every codec position where `ArrayBuffer` is: parameters, returns, async results,
properties, record fields, list elements, dictionary values, callback arguments
and results, typed event payloads, and shared-object constructors and members,
each also in its nullable form, and as a `[Union]` payload of kind `Object`. The
generator SHALL pick the codec from one fixed table from CLR type to codec,
SHALL give each descriptor `HoldsLeaves`, and SHALL read the union payload kind
from the same table. `TypedArray<T>`, and `Span<T>`, `ReadOnlySpan<T>`, and
`T[]` for an element type other than `byte`, SHALL have no codec, and the using
position SHALL report its existing unsupported-type diagnostic. No diagnostic ID
SHALL be added.

`TypedArray<T>` has no codec, because `Uint8Array` and `Uint8ClampedArray`
share `byte`, so the element type does not name one kind. Unsupported shapes
use the diagnostic of their position, because its message already names the
type.

#### Scenario: Generator picks the codec
- **GIVEN** a method `void Play(Float32Array samples, DataView? header)`
- **WHEN** the generator runs
- **THEN** the binding SHALL decode `samples` through `Float32ArrayCodec` and
  `header` through a `NullableReferenceCodec` over `DataViewCodec`, and SHALL
  release both through `CodecRelease`

#### Scenario: Unsupported shapes
- **GIVEN** parameters of type `TypedArray<float>`, `Span<float>`, and `float[]`
- **WHEN** the generator runs
- **THEN** each SHALL report `EXPOJSI001` naming the type, and no binding SHALL
  be emitted for the method

#### Scenario: Composition releases each lease once
- **GIVEN** `IReadOnlyList<Float32Array>` and `Dictionary<string, Int16Array>`
  parameters and returns, and a record with a `Float64Array` field and a
  `DataView?` field
- **WHEN** JavaScript passes and receives them
- **THEN** each view SHALL release its lease exactly once through `Release`

#### Scenario: Callback, event, and shared object
- **GIVEN** a callback whose argument and result are `Float32Array?`, a
  `Func<Int32Array?, Task>` event on a module and on a shared object, and a
  shared-object method `int Sum(Int32Array values)`
- **WHEN** JavaScript passes a view or `null`
- **THEN** a view passed to the callback or the event SHALL stay with the
  author, and a view returned by the callback SHALL belong to the author
- **AND** the shared-object method SHALL release its argument once at invocation
  end

#### Scenario: Union with two typed-array cases
- **GIVEN** a union `Samples` with cases `Floats(Float32Array)`,
  `Shorts(Int16Array)`, and `Text(string)`
- **WHEN** JavaScript passes a `Float32Array`, an `Int16Array`, a string, a
  `Uint8Array`, and an `ArrayBuffer`
- **THEN** the first three SHALL decode as `Floats`, `Shorts`, and `Text`
- **AND** the `Uint8Array` SHALL throw `'Samples' expected Float32Array or
  Int16Array or string, but received object`, and the JavaScript message SHALL
  end with `\n→ Caused by: Expected an Int16Array, but got a Uint8Array`
- **AND** the `ArrayBuffer` SHALL throw with `received ArrayBuffer` and a `null`
  `InnerException`
- **AND** a failed attempt SHALL hold no lease
