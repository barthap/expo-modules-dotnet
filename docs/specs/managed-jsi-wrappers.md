# Managed JSI Wrappers

## Purpose

Specify the low-level `Expo.JSI` package. This package exposes managed wrappers
over the native ABI and intentionally does not own module DSL or source
generator concerns.

## Requirements

### Requirement: Runtime Wrapper

`Expo.JSI` SHALL expose `JavaScriptRuntime` as the managed access point for a
native JavaScript runtime.

#### Scenario: Runtime creates primitive values
- **GIVEN** managed code has a `JavaScriptRuntime`
- **WHEN** it calls `CreateNumber`, `CreateBool`, `CreateString`,
  `CreateUndefined`, or `CreateNull`
- **THEN** the runtime SHALL call the ABI and return an owned
  `JavaScriptValue`

#### Scenario: Runtime creates compound values
- **GIVEN** managed code has a `JavaScriptRuntime`
- **WHEN** it calls `Global`, `CreateObject`, `CreateArray`,
  `CreateHostFunction`, `CreateHostObject`, or `CreatePromise`
- **THEN** the runtime SHALL return a typed owned wrapper over a native handle

### Requirement: Typed Owned Wrappers

`Expo.JSI` SHALL expose typed owned wrappers for values, objects, arrays,
functions, promises, promise values, and error objects.

#### Scenario: Object wrapper accesses properties
- **GIVEN** a `JavaScriptObject`
- **WHEN** managed code gets or sets a property by name
- **THEN** the wrapper SHALL call the object property ABI functions using UTF-8
  property names

#### Scenario: Object wrapper enumerates own property names
- **GIVEN** a `JavaScriptObject`
- **WHEN** managed code asks for own property names
- **THEN** the wrapper SHALL call the object property-name ABI using opaque
  handles
- **AND** return managed strings that remain valid after the native call
- **AND** inherited prototype properties SHALL NOT be returned

#### Scenario: Object wrapper stores type-indexed native state
- **GIVEN** a managed state type implements `IJavaScriptNativeState<TState>`
- **WHEN** managed code calls `SetNativeState<TState>`, `GetNativeState<TState>`,
  `TryGetNativeState<TState>`, or `ClearNativeState<TState>` on a
  `JavaScriptObject` or `JavaScriptObjectRef`
- **THEN** the wrapper SHALL key the operation by `TState.TypeId`
- **AND** the state type id SHALL come from a handwritten, trim-safe static
  declaration rather than runtime type scanning or hot-path reflection
- **AND** framework-owned state ids SHOULD be derived from `nameof(TState)` at
  the declaring type instead of namespace-qualified runtime type names
- **AND** duplicate live type ids for different managed state types SHALL fail
  loudly

#### Scenario: Object native state is hidden from JavaScript properties
- **GIVEN** managed code attaches native state to a JavaScript object
- **WHEN** JavaScript reads or enumerates the object's own properties
- **THEN** the native state entry SHALL NOT appear as a JavaScript property
- **AND** JavaScript SHALL NOT be able to spoof the state by assigning a
  property with the same conceptual name

#### Scenario: Array wrapper accesses indexes
- **GIVEN** a `JavaScriptArray`
- **WHEN** managed code reads length, gets a value, or sets a value at an index
- **THEN** the wrapper SHALL call the array ABI functions and preserve owned
  wrapper disposal rules

### Requirement: Managed HostObject Wrapper

`Expo.JSI` SHALL expose HostObject as a low-level JavaScript object primitive
on `JavaScriptRuntime`. The managed HostObject API SHALL remain below
`Expo.ModulesCore` and SHALL NOT know about `_expoDotnet`, module names,
autolinking, SharedObject, or SharedRef.

#### Scenario: Runtime creates a HostObject
- **GIVEN** managed code has a live `JavaScriptRuntime`
- **WHEN** it calls `CreateHostObject` with managed callbacks
- **THEN** it SHALL receive an owned `JavaScriptObject`
- **AND** that object SHALL dispatch property access through the supplied
  callbacks

#### Scenario: Runtime creates a typed HostObject wrapper
- **GIVEN** managed code has a live `JavaScriptRuntime`
- **AND** managed code has typed reference state for HostObject callbacks
- **WHEN** it calls `CreateHostObject<TState>` with that state and managed
  typed callbacks
- **THEN** it SHALL receive an owned `JavaScriptHostObject<TState>`
- **AND** HostObject getter, setter, and property-name callbacks SHALL receive
  `TState` directly instead of requiring casts from `object`
- **AND** the wrapper SHALL expose the typed `State`
- **AND** the wrapper SHALL expose the composed `JavaScriptObject`
- **AND** `AsValue` and `Dispose` SHALL delegate to the composed
  `JavaScriptObject`
- **AND** `JavaScriptObject` SHALL NOT inherit or know HostObject internals
- **AND** disposing the typed wrapper SHALL release the composed object wrapper
  but SHALL NOT guarantee callback state is released while JavaScript still
  retains the HostObject

#### Scenario: HostObject getter returns an owned value
- **GIVEN** JavaScript reads a property on a managed HostObject
- **WHEN** the managed getter returns a `JavaScriptValue`
- **THEN** ownership of that value SHALL transfer to the HostObject bridge
- **AND** the bridge SHALL return the value to JavaScript

#### Scenario: HostObject setter receives invocation-scoped input
- **GIVEN** JavaScript assigns a property on a managed HostObject with a setter
- **WHEN** the setter callback runs
- **THEN** the assigned value SHALL be exposed as a `JavaScriptValueRef` valid
  only for that setter invocation
- **AND** managed code SHALL retain an owned copy before storing it beyond the
  callback

#### Scenario: HostObject callback fails
- **GIVEN** a managed HostObject getter, setter, or property-name callback
  throws
- **WHEN** JavaScript initiated the operation
- **THEN** JavaScript SHALL observe a catchable `Error`
- **AND** unmanaged callback cleanup SHALL log and swallow cleanup failures
  rather than throwing across the ABI

### Requirement: Function Wrapper Invocation

`JavaScriptFunction` SHALL expose managed function invocation over the native
function-call ABI. `Call`, `CallWithThis` and `CallAsConstructor` SHALL throw
`JavaScriptException` when the JavaScript function throws, as defined in
`### Requirement: JavaScript Throws Become JavaScriptException`
(`host-functions-and-errors.md`).

#### Scenario: Function is called
- **GIVEN** managed code owns a `JavaScriptFunction`
- **WHEN** it calls `Call` with zero or more representable JavaScript values
- **THEN** the wrapper SHALL call the ABI function-call entry
- **AND** return the JavaScript result as an owned `JavaScriptValue`

#### Scenario: Function call throws in JavaScript
- **GIVEN** managed code owns a `JavaScriptFunction` that throws
- **WHEN** it calls `Call`, `CallWithThis` or `CallAsConstructor`
- **THEN** each SHALL throw `JavaScriptException` with the thrown message

#### Scenario: Function is called with explicit this
- **GIVEN** managed code owns a `JavaScriptFunction`
- **AND** managed code owns a `JavaScriptObject` to use as `this`
- **WHEN** it calls `CallWithThis`
- **THEN** the wrapper SHALL call the ABI function-call-with-this entry
- **AND** return the JavaScript result as an owned `JavaScriptValue`

#### Scenario: Function is called as constructor
- **GIVEN** managed code owns a `JavaScriptFunction`
- **WHEN** it calls `CallAsConstructor`
- **THEN** the wrapper SHALL call the ABI constructor-call entry
- **AND** return the constructed object as an owned `JavaScriptObject`

### Requirement: Explicit Value Conversions

Owned wrapper conversions SHALL be explicit and SHALL return independently
owned wrappers when they cross from one owned type to another.

#### Scenario: Value converts to object
- **GIVEN** a `JavaScriptValue` containing an object
- **WHEN** managed code calls `AsObject`
- **THEN** the returned `JavaScriptObject` SHALL own a retained handle and must
  be disposed independently

#### Scenario: Object converts to value
- **GIVEN** a `JavaScriptObject`
- **WHEN** managed code calls `AsValue`
- **THEN** the returned `JavaScriptValue` SHALL own a retained handle and must
  be disposed independently

#### Scenario: Value converts to retained value
- **GIVEN** a `JavaScriptValue`
- **WHEN** managed code calls `Retain` or `AsValue`
- **THEN** the returned `JavaScriptValue` SHALL own a retained handle and must
  be disposed independently

#### Scenario: Value converts to function
- **GIVEN** a `JavaScriptValue` or scoped `JavaScriptValueRef` containing a
  JavaScript function
- **WHEN** managed code calls `AsFunction`
- **THEN** the returned `JavaScriptFunction` SHALL own a retained handle and
  must be disposed independently

### Requirement: Low-Level Package Boundary

`Expo.JSI` SHALL remain below the module DSL layer.

#### Scenario: Generated-looking module coverage lives in ModulesCore.Tests
- **GIVEN** generated-looking module behavior is covered by
  `Expo.ModulesCore.Tests`
- **WHEN** `Expo.JSI.Tests` changes
- **THEN** `Expo.JSI.Tests` SHALL remain focused on low-level wrapper, ABI,
  runtime, value, ownership, host-function, scheduler, and promise behavior
  instead of owning module-layer architecture

### Requirement: Value Kind Covers Symbol And BigInt

`JavaScriptValueKind` SHALL have `Symbol` and `BigInt` members with the numeric
values of the ABI kinds. `JavaScriptValue` and `JavaScriptValueRef` SHALL expose
`IsSymbol` and `IsBigInt`. `IsNullish` SHALL be true only for `Undefined` and
`Null`. `AsBool`, `AsDouble`, `AsString`, `AsObject`, `AsArray` and `AsFunction`
SHALL fail for a symbol and a BigInt. `Retain` SHALL work for both.

#### Scenario: A symbol is not nullish
- **GIVEN** a `JavaScriptValue` that holds a symbol
- **WHEN** managed code reads `Kind`, `IsSymbol` and `IsNullish`
- **THEN** they SHALL be `Symbol`, `true` and `false`

#### Scenario: A BigInt passes through as a value
- **GIVEN** a host function receives a BigInt argument
- **WHEN** it retains the argument and returns it
- **THEN** JavaScript SHALL receive the same BigInt

### Requirement: Object Wrappers Retain In One Step

`JavaScriptValueRef.RetainAsObject()` SHALL return an owned `JavaScriptObject`
for a value that is a JavaScript object, with one ABI call, and SHALL fail for
any other value. `JavaScriptObject.Retain()` SHALL return a second owned
`JavaScriptObject` for the same JavaScript object, with one ABI call. Each
returned wrapper SHALL be disposed independently, and disposing one SHALL NOT
affect the other.

`value.AsObject().Retain()` gives the same result as `RetainAsObject()` with
four ABI calls and one scoped handle. Generated glue makes this conversion once
for each `JavaScriptObject` argument, so the one-call method exists for that
path. It is the counterpart of the existing
`JavaScriptObjectRef.RetainAsValue()`. `JavaScriptObjectRef.Retain()` keeps its
behavior.

#### Scenario: Scoped value becomes an owned object
- **GIVEN** a host function receives an object, an array, a function and an
  `ArrayBuffer`
- **WHEN** it calls `RetainAsObject()` on each argument ref
- **THEN** each call SHALL return an owned `JavaScriptObject` that stays usable
  after the callback frame ends
- **AND** the same call on a number, a string, `null` or `undefined` SHALL throw

#### Scenario: Retained copy outlives the source
- **GIVEN** an owned `JavaScriptObject`
- **WHEN** managed code calls `Retain()` and disposes the source
- **THEN** the copy SHALL still read the properties of the object
- **AND** each wrapper SHALL release its handle exactly once

### Requirement: Generated Module Value Ownership

`JavaScriptValue` and `JavaScriptObject` SHALL document the ownership
conventions used when generated module glue passes or receives owned wrappers.

#### Scenario: Generated module receives JavaScriptValue argument
- **GIVEN** generated module glue passes a `JavaScriptValue` argument to
  authored module code
- **WHEN** authored module code receives that wrapper
- **THEN** generated glue SHALL own the wrapper for the invocation lifetime
- **AND** authored module code SHALL NOT dispose it
- **AND** authored module code SHALL NOT store it beyond the invocation unless
  it first retains an explicit owned copy

#### Scenario: Authored module returns JavaScriptValue
- **GIVEN** authored module code returns a `JavaScriptValue`
- **WHEN** generated module glue receives that wrapper
- **THEN** ownership of the returned wrapper SHALL transfer to generated glue
- **AND** authored module code SHALL NOT dispose the wrapper after returning it
- **AND** authored module code that needs to keep an original wrapper SHALL
  return a retained copy instead

#### Scenario: Generated module receives JavaScriptObject argument
- **GIVEN** generated module glue passes a `JavaScriptObject` argument to
  authored module code
- **WHEN** authored module code receives that wrapper
- **THEN** generated glue SHALL own the wrapper for the invocation lifetime
- **AND** authored module code SHALL NOT dispose it
- **AND** authored module code SHALL call `Retain()` to keep an owned copy
  beyond the invocation

#### Scenario: Authored module returns JavaScriptObject
- **GIVEN** authored module code returns a `JavaScriptObject`
- **WHEN** generated module glue receives that wrapper
- **THEN** ownership of the returned wrapper SHALL transfer to generated glue
- **AND** authored code that keeps the original SHALL return `Retain()` instead

### Requirement: Low-Level ArrayBuffer Wrappers

`Expo.JSI` SHALL expose owned `JavaScriptArrayBuffer` and runtime-neutral
`JavaScriptMutableBuffer` wrappers. `ByteLength` SHALL be the immutable length
captured when the handle is acquired. Byte callbacks SHALL expose borrowed
`Span<byte>` or `ReadOnlySpan<byte>` values only for the synchronous callback;
while a byte callback of a JavaScript-backed `JavaScriptArrayBuffer` runs, every
operation on the same runtime that can run JavaScript SHALL throw
`InvalidOperationException` before it reaches native code: function calls and
construction, property and element reads and writes, own-property names, array
length, string coercion, promise settlement, and creating a promise, an error,
an object with a prototype, or a class, and the promise and error checks, which
run a global constructor or `Symbol.hasInstance`. Creating a primitive, a
string, a plain object, an array, a host function, or a host object, kind reads,
byte access, and handle release SHALL stay allowed, and nested byte callbacks
SHALL work. `JavaScriptMutableBuffer` callbacks need no guard because the
wrapper holds its own reference to the storage. Async access SHALL retain a
scheduling lease and release it on success, failure, cancellation, dropped work,
or teardown. Each wrapper SHALL own one lease, atomically relinquish it during
`Dispose`, and tolerate duplicate `Dispose` calls. It SHALL NOT support
concurrent member access and disposal; callers that need independent concurrent
ownership SHALL call `Retain`. Neither wrapper SHALL have a finalizer or
SafeHandle backing. An undisposed JavaScript-backed wrapper SHALL leak its raw
native handle; runtime teardown can only release the tracked JSI storage during
an early sweep or abandon it after late invalidation. An undisposed
runtime-neutral MutableBuffer handle also leaks because it is not owned by
runtime teardown.

The guard is a check at each `Expo.JSI` call site of a bridge entry that can run
JavaScript, matched by runtime on the borrowing thread. A new wrapper operation
that can run JavaScript needs the same check and its own test row. The one
exception is `JavaScriptMutableBuffer.AsValue` in a host without
MutableBuffer-backed ArrayBuffers (see `#### Scenario: The host has no
MutableBuffer-backed ArrayBuffer`).

#### Scenario: A byte callback blocks JavaScript on its runtime
- **GIVEN** a retained JavaScript-backed `JavaScriptArrayBuffer` and a
  JavaScript function
- **WHEN** managed code calls the function, reads a property, and calls
  `WithBytes` on a second buffer inside `WithBytes`
- **THEN** the call and the property read SHALL throw
  `InvalidOperationException` with
  `JavaScript cannot run while ArrayBuffer bytes are borrowed.`, and the nested
  `WithBytes` SHALL lend its bytes
- **AND** after the outer callback returns or throws, the same call SHALL run
- **AND** inside a `JavaScriptMutableBuffer` callback the same call SHALL run

#### Scenario: Mutable storage outlives its originating runtime
- **GIVEN** a `JavaScriptMutableBuffer` created through an API table whose
  storage belongs to a JavaScript runtime or host
- **WHEN** that originating runtime or host is destroyed while the mutable
  buffer remains owned by managed code
- **THEN** `Retain`, byte access, and `Dispose` SHALL remain valid without
  dereferencing the destroyed API-table storage
- **AND** later `Allocate` and `CopyFrom` calls SHALL use the retained
  MutableBuffer dispatch after one runtime has initialized it

#### Scenario: JavaScript-backed access is validated
- **GIVEN** a retained JavaScript ArrayBuffer wrapper
- **WHEN** managed code accesses bytes or encodes it
- **THEN** managed code SHALL require an active matching runtime access scope
- **AND** native SHALL validate runtime affinity, detachment, and unchanged
  byte length on that operation, when the bytes are fetched
- **AND** a disposed or invalidated wrapper SHALL fail before exposing bytes

#### Scenario: JavaScript storage has a changed current length
- **GIVEN** a retained JavaScript ArrayBuffer wrapper
- **WHEN** its current logical length differs from the retained snapshot because
  it grew or shrank
- **THEN** the wrapper SHALL reject `WithBytes` and `WithReadOnlyBytes` access

#### Scenario: The host lacks detached-state or MutableBuffer introspection
- **GIVEN** the host engine exposes `ArrayBuffer::detached` but reports that
  the capability is unsupported, or the bridge is compiled against React
  Native earlier than 0.86 where `ArrayBuffer::detached` and
  `ArrayBuffer::tryGetMutableBuffer` do not exist
- **WHEN** managed code accesses a JavaScript-backed buffer
- **THEN** the bridge SHALL retain the capability limitation rather than claim
  detached-state coverage
- **AND** when compiled against React Native earlier than 0.86, the bridge
  SHALL NOT compile calls to either unavailable API and
  `TryGetMutableBuffer` SHALL report no native backing
- **AND** it SHALL still reject any changed logical byte length
- **AND** the testhost snapshot-validation hook SHALL cover detached, resize,
  and managed ABI-overflow predicates independently of engine support

#### Scenario: Mutable storage is encoded into a runtime
- **GIVEN** a `JavaScriptMutableBuffer` wrapper and an active access scope for
  any live JavaScript runtime whose host supports MutableBuffer-backed
  ArrayBuffers
- **WHEN** managed code calls `AsValue`
- **THEN** native SHALL create a distinct ArrayBuffer object over the shared
  MutableBuffer storage
- **AND** mutations through either object SHALL observe the same bytes

#### Scenario: The host has no MutableBuffer-backed ArrayBuffer
- **GIVEN** the bridge is compiled with
  `EXPO_JSI_NO_MUTABLE_BUFFER_BACKED_ARRAY_BUFFER`, which only the
  react-native-windows adapter sets
- **WHEN** managed code calls `AsValue` on a `JavaScriptMutableBuffer`
- **THEN** native SHALL create the ArrayBuffer with the global `ArrayBuffer`
  constructor and copy the bytes into it at that time
- **AND** each call SHALL return an independent copy: a later write in C# or in
  JavaScript SHALL NOT be visible in the other, and disposal of the wrapper
  SHALL NOT change the copy
- **AND** a constructor that throws, or that returns anything other than an
  ArrayBuffer of the same byte length, SHALL fail the call with a structured
  error
- **AND** when the copy comes back to C#, `TryGetMutableBuffer` SHALL report no
  native backing
- **AND** the conversion SHALL stay allowed while a byte callback of a
  JavaScript-backed buffer runs, although a global `ArrayBuffer` constructor
  that a script replaced would then run JavaScript
- **AND** a testhost hook SHALL cover this conversion on every platform, and
  only the testhost build SHALL contain the hook

The JSI ABI of react-native-windows does not implement
`jsi::Runtime::createArrayBuffer`: the call stops the process, so the bridge
cannot detect the gap at run time. A patch of react-native-windows was rejected,
because every app would need it.

The conversion has no borrow guard, because a generated method with a span
parameter and a span return encodes its result inside the borrow, and a guard
would break it. This is safe: the bytes are in native storage before the
constructor runs, and the borrowed span is not read again. The built-in
constructor runs no script. Module code that borrows bytes itself SHOULD convert
buffers after the callback, because its span is not protected from a replaced
constructor.

### Requirement: Weak Object Wrapper

`JavaScriptObject.CreateWeak()` SHALL return an owned, opaque,
runtime-affine `JavaScriptWeakObject`. It SHALL require an active access frame
for the originating runtime and shall not keep the JavaScript object alive.
`JavaScriptWeakObject.Lock()` SHALL require the same access frame and return a
fresh owned `JavaScriptObject` or `null` when the referent was collected.

`JavaScriptWeakObject.Dispose()` SHALL atomically detach and release only its
opaque bridge handle. It SHALL be idempotent, require neither an access frame
nor JSI access, and SHALL NOT synchronously schedule runtime work. A disposed
weak wrapper SHALL fail loudly before `Lock()` reaches the ABI.

#### Scenario: Weak locks are independent
- **GIVEN** a live weak wrapper
- **WHEN** managed code locks it more than once
- **THEN** each successful lock SHALL return an independently owned object
  wrapper for the same JavaScript object

#### Scenario: Weak wrapper crosses a runtime boundary
- **GIVEN** a weak wrapper created for runtime `A`
- **WHEN** code tries to create or lock it through runtime `B`, or after its
  runtime is invalidated
- **THEN** the operation SHALL fail loudly without dereferencing invalid JSI

### Requirement: Object Wrapper Reports External Memory Pressure

`JavaScriptObject` SHALL expose `SetExternalMemoryPressure(long byteCount)`,
which calls the object external-memory-pressure ABI entry with the object's
opaque handle. Like `CreateWeak()`, it SHALL require an active access frame for
the originating runtime on the calling thread. Before any ABI call, and in this
order, a disposed wrapper SHALL throw `ObjectDisposedException`, a negative
amount SHALL throw `ArgumentOutOfRangeException`, and a call with no matching
access frame SHALL throw `InvalidOperationException`. Zero SHALL be a valid
amount, and the wrapper SHALL pass it to the ABI entry. A structured ABI error
SHALL become a managed exception. A runtime rejection of the amount SHALL NOT
be visible to the caller. The method SHALL NOT create, retain, or release a
value handle.

The call changes collector state inside the runtime, so a call from another
thread, or for another runtime, must fail in managed code before it reaches
JSI. The current access frame is thread-static, so the frame check covers both
cases. `SetNativeState` has no frame check and is not the model here.

#### Scenario: Managed code reports an amount
- **GIVEN** a live `JavaScriptObject` in a valid access frame
- **WHEN** managed code calls `SetExternalMemoryPressure(4096)`
- **THEN** the wrapper SHALL call the ABI entry once with amount `4096`
- **AND** the number of owned value handles SHALL NOT change

#### Scenario: Managed code passes a negative amount
- **GIVEN** a live `JavaScriptObject`
- **WHEN** managed code calls `SetExternalMemoryPressure(-1)`
- **THEN** the wrapper SHALL throw `ArgumentOutOfRangeException`
- **AND** it SHALL NOT call the ABI entry

#### Scenario: Managed code calls outside an access frame
- **GIVEN** a live `JavaScriptObject` for runtime `R`
- **WHEN** managed code calls `SetExternalMemoryPressure(4096)` with no active
  access frame for `R` on the calling thread, for example from another thread
- **THEN** the wrapper SHALL throw `InvalidOperationException`
- **AND** it SHALL NOT call the ABI entry

#### Scenario: The amount is not a JavaScript property
- **GIVEN** managed code has reported an amount for an object
- **WHEN** JavaScript reads `Reflect.ownKeys` of the object
- **THEN** the result SHALL be the same as before the report
