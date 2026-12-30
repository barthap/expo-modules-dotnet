# Ownership And Scoped Refs

## Purpose

Define the lifetime model for owned wrappers and scoped refs in `Expo.JSI`.

## Requirements

### Requirement: Owned Wrappers Release Handles

Owned wrappers SHALL release their native handles exactly once unless ownership
is explicitly detached for native return handling. Disposal SHALL atomically
relinquish the owned handle so duplicate `Dispose` calls are safe. This does not
make disposal concurrent with member access safe: wrappers are single-owner, and
code that needs independent concurrent ownership SHALL call `Retain` first.

Releasing an owned value handle SHALL be safe at any time in the runtime's
life, including after runtime teardown and after the runtime handle is
released. Native code SHALL release the JSI value of every owned non-primitive
handle that is still live when the runtime is prepared for invalidation, on the
runtime executor while JSI is valid. When the runtime becomes invalid without
that sweep, native code SHALL abandon those values without invoking JSI. A
later release of a swept or abandoned handle SHALL free only native memory. Any
other use of a swept or abandoned handle SHALL fail with an error and SHALL NOT
invoke JSI.

#### Scenario: Value wrapper is disposed
- **GIVEN** a `JavaScriptValue` owns a native value handle
- **WHEN** `Dispose` is called
- **THEN** the wrapper SHALL call the ABI release function and mark itself
  disposed

#### Scenario: Value wrapper is detached
- **GIVEN** a host-function callback returns an owned `JavaScriptValue`
- **WHEN** managed code detaches the value for native return handling
- **THEN** the wrapper SHALL stop owning the handle and native code SHALL become
  responsible for releasing it exactly once

#### Scenario: Owned value is disposed after production-order teardown
- **GIVEN** an owned `JavaScriptValue`, `JavaScriptObject`, `JavaScriptFunction`,
  or `JavaScriptArray` holds a non-primitive value
- **AND** the host controls its runtime thread
- **WHEN** the host prepares the runtime, invalidates the connector, and
  releases the runtime handle
- **AND** the wrapper is disposed after that
- **THEN** preparation SHALL have released the JSI value on the runtime executor
- **AND** `Dispose` SHALL NOT invoke JSI

#### Scenario: Owned value is disposed after late invalidation
- **GIVEN** an owned wrapper holds a non-primitive value
- **WHEN** the connector is invalidated without preparation
- **AND** the wrapper is disposed after that
- **THEN** the JSI value SHALL be abandoned without invoking JSI

#### Scenario: Owned value is disposed off the runtime thread
- **GIVEN** the runtime is active and an owned wrapper holds a non-primitive
  value
- **WHEN** a thread other than the runtime thread disposes the wrapper
- **THEN** native code SHALL release the JSI value before `Dispose` returns,
  without queuing work on the runtime executor
- **AND** the release SHALL NOT overlap a concurrent preparation sweep

### Requirement: An Entry Reads An Owned Handle Once

A teardown on another thread can take the value of an owned handle while an ABI
entry runs. An entry SHALL read the value of each handle once and SHALL use that
value until it returns. When the value is already gone at that read, the entry
SHALL fail with "Runtime connector is invalid.". It SHALL NOT report a wrong
type, and SHALL NOT use `undefined` for the missing value.

The pointer to the value SHALL be atomic. A teardown that does not run on the
runtime thread SHALL abandon the value and SHALL NOT free it, so an entry that
already read the pointer can still use it. A sweep frees the value on the runtime
thread. An entry that runs JavaScript SHALL therefore take its own reference to
each value that it uses after that JavaScript. The checks for a `Promise` and an
`Error` SHALL take the object before they read the global constructor, because a
getter of that property can end the runtime.

#### Scenario: The runtime ends before the read
- **GIVEN** an entry got its runtime access
- **WHEN** another thread ends the runtime before the entry reads its handle
- **THEN** the entry SHALL fail with "Runtime connector is invalid."

#### Scenario: The runtime ends after the read
- **GIVEN** an entry read its handle
- **WHEN** another thread ends the runtime before the entry returns
- **THEN** the entry SHALL work with the value that it read, or fail because the
  runtime ended

#### Scenario: A constructor getter ends the runtime
- **GIVEN** a getter for the global `Error` that ends the runtime and returns the
  constructor
- **WHEN** managed code checks if an error object is an `Error`
- **THEN** the check SHALL answer `true`

### Requirement: Property Names Belong To Their Runtime

The bridge SHALL make the property names of a record schema at the first use of the
schema in a runtime, and SHALL keep them until the end of that runtime. The names
of a runtime SHALL be one long-lived object of its state. The end of the runtime
SHALL release them on the JavaScript thread while JSI is valid, or abandon them
without a JSI call. No name SHALL be in a static, a thread-local, or a closure,
because a name of one runtime is not valid in another one, and two runtimes can
live at the same time.

A read or a write of a record can run JavaScript, which can end the runtime or use
more schemas. The names that the read or the write uses SHALL stay valid until it
returns.

**Implementation note**: a running entry has a shared pointer to the names of its
schema. After a release it can be the last owner, and then it destroys them on the
JavaScript thread. Abandoned names are never destroyed and their memory is never
freed, because the teardown can run on another thread while an entry uses them. So
each ended React Native runtime leaves its names in memory: one row for each schema
that it used. The schemas have no JSI value, and live until the process ends.

#### Scenario: Two runtimes use one record type
- **GIVEN** two runtimes that used the same record type
- **WHEN** one of them ends
- **THEN** the record type SHALL still work in the other one

#### Scenario: A getter ends the runtime
- **GIVEN** a record whose first property has a getter that ends the runtime
- **WHEN** managed code reads the record
- **THEN** no name SHALL be used after it was destroyed

### Requirement: Scoped Refs Are Temporary

Scoped refs SHALL be valid only during an active runtime access frame, such as
`JavaScriptRuntime.Execute`, scheduled runtime work, or a host-function
callback.

Each access frame SHALL enter one handle scope, also when no argument has a
handle, because the scope is also what shows that managed code has runtime
access. A thread SHALL reuse the memory of its scopes, one for each nesting
depth, so a scope allocates nothing after the first use of its depth. A ref SHALL
hold the version of its scope and SHALL compare it at each use. So it fails after
its scope ended, also when a later scope uses the same memory. A scope SHALL end
once and in stack order.

#### Scenario: Host function reads an argument
- **GIVEN** a managed host-function callback receives `JavaScriptArguments`
- **WHEN** it calls `GetValue`
- **THEN** it SHALL receive a `JavaScriptValueRef` that is valid only inside
  the callback frame

#### Scenario: Scoped ref escapes intentionally
- **GIVEN** managed code needs a value ref after the current frame returns
- **WHEN** it calls `Retain`
- **THEN** it SHALL receive an owned `JavaScriptValue` that follows owned
  wrapper disposal rules

### Requirement: Scoped Traversal Uses Handle Scope

Temporary handles produced by ref traversal SHALL be tracked by the active
handle scope and released when that scope exits.

#### Scenario: Object ref reads a property
- **GIVEN** a `JavaScriptObjectRef` inside an active handle scope
- **WHEN** it reads a property
- **THEN** the returned `JavaScriptValueRef` SHALL be tracked by the active
  scope instead of requiring a disposable intermediate wrapper

#### Scenario: Invalid ref is used
- **GIVEN** a default ref or a ref whose scope has ended
- **WHEN** managed code tries to use it
- **THEN** managed code SHALL throw `ObjectDisposedException` before touching
  native memory

#### Scenario: A later scope uses the memory of an ended scope
- **GIVEN** a ref whose scope has ended
- **WHEN** another scope of the same depth is active on the thread and managed
  code uses the ref
- **THEN** managed code SHALL throw `ObjectDisposedException`

### Requirement: Runtime Handles Are Borrowed

`JavaScriptRuntime` SHALL NOT own the native runtime handle. It SHALL hold no
state of a call. An access frame SHALL get the `JavaScriptRuntime` object that
created its host function, host object, or scheduled work, and not a new object.

#### Scenario: Runtime wrapper is created
- **GIVEN** native creates or owns a JavaScript runtime
- **WHEN** managed code wraps it
- **THEN** native remains responsible for keeping the runtime and API table
  valid for the wrapper lifetime

### Requirement: NativeState Registry Owns Managed State Tokens

Each managed runtime context SHALL own an internal NativeState registry that
maps `(type id, registry id, generation)` token tuples to managed state objects.
Native object state SHALL store only those token tuples and release callbacks,
not raw managed object pointers.

#### Scenario: Managed state is resolved
- **GIVEN** native returns a NativeState token tuple for a JavaScript object
- **WHEN** managed code resolves it as `TState`
- **THEN** the registry SHALL validate runtime liveness, type id, registry id,
  generation, and managed object type before returning the state object
- **AND** `GetNativeState<TState>()` SHALL fail loudly when the entry is missing
  or stale
- **AND** `TryGetNativeState<TState>()` SHALL return `false` and `null` when the
  entry is missing or stale

#### Scenario: Managed state is released by native callback
- **GIVEN** a native object state entry is destroyed, replaced, or cleared
- **WHEN** native invokes the managed release callback
- **THEN** the registry SHALL remove the matching token idempotently
- **AND** duplicate or late release callbacks after registry disposal SHALL be
  safe no-ops
- **AND** the callback SHALL swallow managed exceptions before returning across
  the unmanaged boundary

#### Scenario: Runtime context disposes native state registry
- **GIVEN** a runtime context owns live NativeState registry entries
- **WHEN** the runtime context is disposed
- **THEN** the registry SHALL invalidate all entries
- **AND** stale native tokens SHALL no longer resolve to managed state

### Requirement: Binary Borrowing And Ownership

ArrayBuffer byte callbacks SHALL borrow native storage only for the duration of
the synchronous callback. A typed array or `DataView` decoded from JavaScript
SHALL hold one retained lease on the JavaScript buffer, with no byte copy, and
its byte and element callbacks SHALL borrow only its slice for the duration of
the synchronous callback. While a callback borrows JavaScript-backed storage, no
JavaScript SHALL run on that runtime: every `Expo.JSI` operation that can run
JavaScript SHALL throw `InvalidOperationException` (see `### Requirement:
Low-Level ArrayBuffer Wrappers` in `managed-jsi-wrappers.md`, whose `####
Scenario: The host has no MutableBuffer-backed ArrayBuffer` is the one
exception). Managed `byte[]`, `Memory<byte>`, and
`ReadOnlyMemory<byte>` values SHALL be copied at codec boundaries. Memory
decoding SHALL produce independent managed storage, and memory encoding SHALL
copy exactly the current logical slice into JavaScript storage. Span return
values SHALL be copied immediately because a span has no owner that JavaScript
can retain. No managed array or memory storage SHALL be pinned, retained, or
aliased as JavaScript storage for a long-lived or asynchronous operation.

The native bridge checks that a JavaScript-backed buffer is attached and has
its length when the bytes are fetched, not while a callback holds the span, and
an engine can report the detach check as unsupported. JavaScript that ran
inside the callback could detach or resize the buffer and leave the span over
freed memory, so `Expo.JSI` refuses JavaScript for the length of the borrow. A
generated span method encodes its codec return after the borrow for the same
reason, because an encode reads and writes properties.

#### Scenario: A span is projected into a module call
- **GIVEN** a generated synchronous method has one `Span<byte>` or
  `ReadOnlySpan<byte>` parameter
- **WHEN** the method is invoked
- **THEN** the generator SHALL borrow bytes through one scoped callback
- **AND** it SHALL encode a codec return value after that callback returns, so
  the encode runs outside the borrow
- **AND** a JavaScript callback that the method calls while the borrow is open
  over JavaScript-backed storage SHALL throw `InvalidOperationException`
- **AND** it SHALL reject asynchronous span parameters and more than one span
  parameter with diagnostics

#### Scenario: Element span is borrowed
- **GIVEN** a method takes a `Float32Array` and calls `WithElements`
- **WHEN** the callback returns
- **THEN** the module SHALL NOT use the span again
- **AND** a module that needs the elements later SHALL call `Retain()` or
  `ToArray()` inside the call

#### Scenario: JavaScript cannot run during a borrow
- **GIVEN** a method takes a `Float32Array` and a JavaScript callback, and
  calls the callback inside `WithElements`
- **WHEN** JavaScript calls the method with a JavaScript-created array
- **THEN** the callback call SHALL throw `InvalidOperationException` with
  `JavaScript cannot run while ArrayBuffer bytes are borrowed.` before any
  JavaScript runs
- **AND** the same callback called after `WithElements` returns SHALL run
- **AND** the lease SHALL be released once at invocation end

#### Scenario: A native-backed wrapper is retained
- **GIVEN** a module holds a native-backed `ArrayBuffer`
- **WHEN** it calls `Retain`
- **THEN** the new wrapper SHALL retain the shared MutableBuffer storage
- **AND** mutation through either wrapper SHALL remain visible to the other
- **AND** whether a returned JavaScript object shares that storage SHALL depend
  on the host (see `### Requirement: Low-Level ArrayBuffer Wrappers` in
  `managed-jsi-wrappers.md`)

#### Scenario: Managed memory crosses the module boundary
- **GIVEN** a generated method receives or returns `Memory<byte>` or
  `ReadOnlyMemory<byte>`
- **WHEN** the codec decodes or encodes the value
- **THEN** it SHALL copy bytes into independent storage at that boundary
- **AND** later mutation of source managed or JavaScript storage SHALL NOT
  change the copied value
- **AND** encoding a sliced memory value SHALL copy only its current logical
  slice

### Requirement: Weak Object Handles Are Opaque Owned Wrappers

`JavaScriptWeakObject` SHALL own a bridge handle, not its JavaScript referent.
The handle SHALL be disposed exactly once or transferred only within the
native bridge. Locking it produces a separate owned `JavaScriptObject` wrapper
whose caller must dispose or transfer it independently.

#### Scenario: Weak release races with teardown
- **GIVEN** managed code disposes a weak wrapper while release work is queued
- **WHEN** the runtime remains valid
- **THEN** native may release the weak payload on the runtime executor
- **WHEN** JSI is no longer safe
- **THEN** native SHALL abandon the payload without JSI access
- **AND** both terminal paths SHALL erase the long-lived collection entry

### Requirement: Boundary Leaf Ownership Is Explicit

A leaf is a `JavaScriptValue`, a `JavaScriptObject`, an `ArrayBuffer`, a
`TypedArray` of any kind, or a `DataView` wrapper. A `TypedArray` or `DataView`
owns one `ArrayBuffer` lease, and disposing it releases that lease. Every
`IJavaScriptCodec<T>` SHALL follow this contract: `Decode` SHALL give the caller
every leaf in the result. `Encode` SHALL return a new owned JavaScript value and
SHALL NOT dispose `value` or any leaf in it. `Release` SHALL dispose every leaf
in `value`, and SHALL do nothing for null or default. A decoded nullable
`ArrayBuffer`, typed array, `DataView`, or `JavaScriptObject` that is `null`
holds no leaf. A free-form value (`object`, and the lists and dictionaries
inside it) holds no leaf: it is plain managed data. A `[Union]` value holds only
the leaves of the payload of the case it holds, under these same rules: an
`ArrayBuffer`, typed array, `DataView`, or `JavaScriptValue` payload is a leaf,
a list, dictionary, record, or union payload holds the leaves it contains, and
other payloads hold none. A failed case attempt during decode holds nothing
after it fails. A tuple value holds the leaves of its elements under these same
rules. A nullable callback parameter that decodes to `null` holds nothing. A
non-null one is context-retained by `DotnetRuntimeContext`, never a leaf holder.
A concrete `[ExpoSharedObject]` value, in a direct position or inside a list,
dictionary, record, tuple, or nullable, is a borrowed shared object owned by the
registry, never a leaf holder; a `null` one holds nothing.

Authored code SHALL follow four rules:

1. A leaf received as a parameter is valid until the call ends, or until the
   returned `Task` completes for an async method. Authored code SHALL call
   `Retain()` to keep it.
2. A returned leaf belongs to generated glue.
3. A leaf passed to a callback, a callback delegate or an event stays with the
   author, who SHALL keep it alive until the call or the returned `Task`
   completes.
4. A leaf returned by a callback or a callback delegate belongs to the author,
   who SHALL dispose it.

#### Scenario: Delegate argument and result leaves follow the callback rules
- **GIVEN** a `Func<ArrayBuffer, ArrayBuffer>` parameter and a
  `Func<ArrayBuffer, Task<ArrayBuffer>>` parameter
- **WHEN** authored code calls each with a buffer and disposes the returned
  buffer
- **THEN** the passed buffer SHALL stay usable after the call and after the task
  completes
- **AND** the leases of the passed buffer and of the returned buffer SHALL
  release exactly once each, and the retained fulfilment clone of the `Task`
  delegate SHALL be disposed after its decode

#### Scenario: Retained object argument outlives the call
- **GIVEN** a method stores `argument.Retain()` for a `JavaScriptObject`
  parameter
- **WHEN** the call ends and a later call reads the stored copy
- **THEN** the stored copy SHALL read the object
- **AND** the argument wrapper SHALL have released exactly once at the end of
  the first call
- **AND** disposing the stored copy SHALL release exactly once

#### Scenario: Stored state is returned
- **GIVEN** a getter exposes a stored record with a `JavaScriptValue` field
- **WHEN** JavaScript reads it
- **THEN** the getter SHALL return a new record built from `Retain()` copies
- **AND** the stored record SHALL stay usable

#### Scenario: Method returns its own input leaf
- **GIVEN** a sync or async method returns one of its `JavaScriptValue`
  inputs, or a record that contains one
- **WHEN** JavaScript calls it
- **THEN** the call or the Promise SHALL produce that value
- **AND** the leaf SHALL release exactly once

#### Scenario: Returned tuple leaf belongs to generated glue
- **GIVEN** a method returns `(JavaScriptValue, int)` built from one of its
  inputs
- **WHEN** JavaScript calls it
- **THEN** the array SHALL hold that value
- **AND** the leaf SHALL release exactly once

#### Scenario: Async inputs live until settlement
- **GIVEN** an async method has a leaf-bearing parameter and a leaf-bearing
  result
- **WHEN** the Task completes
- **THEN** the input leaf SHALL stay alive until the factory has encoded the
  result or the result is abandoned
- **AND** it SHALL release exactly once

#### Scenario: Callback argument stays with the author
- **GIVEN** authored code invokes a callback with a `JavaScriptValue` or a
  record holding an `ArrayBuffer`
- **WHEN** the invocation returns
- **THEN** the author's leaves SHALL stay usable
- **AND** each encoded copy SHALL release exactly once

#### Scenario: Callback result belongs to the author
- **GIVEN** a callback result type holds an `ArrayBuffer`
- **WHEN** the author disposes the decoded leaves
- **THEN** each SHALL release exactly once
