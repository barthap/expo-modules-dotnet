# Promises

## Purpose

Specify the low-level promise capability and promise value wrappers exposed by
`Expo.JSI`.

## Requirements

### Requirement: Promise Capability

`JavaScriptRuntime.CreatePromise` SHALL create a native promise capability and
return a managed `JavaScriptPromise` wrapper.

#### Scenario: Promise is converted to value
- **GIVEN** managed code has a `JavaScriptPromise`
- **WHEN** it calls `AsValue`
- **THEN** it SHALL receive a `JavaScriptPromiseValue` owning the JavaScript
  promise value

#### Scenario: Promise capability is disposed
- **GIVEN** managed code owns a `JavaScriptPromise`
- **WHEN** it disposes the wrapper before settlement
- **THEN** native SHALL release the promise capability handle

### Requirement: Promise Settlement

Promise settlement SHALL happen through explicit resolve or reject operations
using owned JavaScript values.

#### Scenario: Promise resolves
- **GIVEN** managed code has a promise capability and a settlement value
- **WHEN** it calls resolve
- **THEN** native SHALL resolve the JavaScript promise with that value

#### Scenario: Promise rejects
- **GIVEN** managed code has a promise capability and an error value
- **WHEN** it calls reject
- **THEN** native SHALL reject the JavaScript promise with that value

### Requirement: Async Managed Promise Helper

`JavaScriptRuntime.CreatePromise(Func<CancellationToken,
Task<JavaScriptPromiseResult>>)` SHALL create a JavaScript promise value backed
by an asynchronous managed operation, preserving its settlement scheduling and
scheduled-callback disposal ordering as native capability storage moves into
the runtime-owned long-lived collection. It SHALL accept an optional
`JavaScriptErrorFactory` that builds the rejection reason for a failed
operation.

#### Scenario: Async operation resolves
- **GIVEN** the managed operation returns a resolve result
- **WHEN** the operation completes
- **THEN** the scheduler SHALL settle the native promise on the runtime path

#### Scenario: Async operation throws
- **GIVEN** the managed operation throws, or its result factory throws during
  settlement
- **AND** the promise has no error factory
- **WHEN** the scheduler observes the failure
- **THEN** the JavaScript promise SHALL reject with an `Error` whose message is
  the exception's `Message`

#### Scenario: Async operation throws with an error factory
- **GIVEN** the managed operation throws, or its result factory throws during
  settlement
- **AND** the promise has a `JavaScriptErrorFactory`
- **WHEN** the scheduler observes the failure on the runtime path
- **THEN** it SHALL call the factory once with the runtime and the exception
- **AND** it SHALL reject the promise with the returned value and dispose that
  value after `Reject`

#### Scenario: Error factory throws during rejection
- **GIVEN** the promise has a `JavaScriptErrorFactory` and the factory throws
- **WHEN** the scheduler rejects the promise
- **THEN** it SHALL reject with an `Error` whose message is the original
  exception's `Message`
- **AND** it SHALL report the factory exception to stderr, as a host-function
  error factory failure does
- **AND** a factory that returns `null` SHALL give the same rejection

#### Scenario: Async promise capability is released
- **GIVEN** an asynchronous managed operation created a native promise
  capability
- **WHEN** the operation settles or rejects that promise
- **THEN** the scheduler SHALL release the native promise capability during the
  same runtime access path
- **AND** it SHALL NOT release the capability from an arbitrary managed
  continuation thread

#### Scenario: Scheduled settlement work is dropped
- **GIVEN** asynchronous Promise settlement owns a result state and a native
  Promise capability
- **WHEN** its queued runtime callable is destroyed without invocation
- **THEN** the existing claim-or-abandon behavior for the owned result SHALL
  remain unchanged
- **AND** the Promise capability entry SHALL still reach one terminal release
  or abandonment through runtime teardown

#### Scenario: Async operation finishes after the runtime handle is released
- **GIVEN** the managed operation is still running when the host releases the
  runtime handle
- **WHEN** the operation completes with a result or an exception
- **THEN** the scheduler SHALL NOT access JSI
- **AND** the owned result, if any, SHALL be abandoned as for dropped settlement
  work

### Requirement: Promise Detection

`JavaScriptValue` SHALL expose promise detection before wrapping a value as a
promise value.

#### Scenario: Non-promise is wrapped
- **GIVEN** a `JavaScriptValue` is not a JavaScript Promise
- **WHEN** managed code calls `AsPromiseValue`
- **THEN** managed code SHALL throw `InvalidOperationException`

### Requirement: Promise Settlement Can Abandon Owned Results

Promise settlement results that own managed state SHALL use a claim-or-abandon
guard. Successful runtime settlement claims the state exactly once; every
other scheduler exit, including dropped settlement work, SHALL abandon it
exactly once.

#### Scenario: Settlement work is dropped
- **GIVEN** an owned promise result is queued for runtime settlement
- **WHEN** the queued callable is destroyed without invocation
- **THEN** the result state SHALL be abandoned exactly once
- **AND** no managed continuation SHALL release it a second time

### Requirement: Runtime-Owned Promise Capability State

Every successfully created native Promise capability SHALL have one
`PromiseEntry` registered in its runtime's long-lived object collection until
explicit disposal or runtime teardown removes that entry. Settlement SHALL NOT
remove the entry.

The opaque Promise handle SHALL coordinate the registered entry without
exposing a raw JSI object or changing an existing `expo_jsi.h` Promise entry
signature.

#### Scenario: Promise capability is registered
- **GIVEN** the JavaScript `Promise` constructor completes while the runtime's
  long-lived collection remains active
- **WHEN** native Promise capability creation succeeds
- **THEN** the capability's `PromiseEntry` SHALL be registered in that
  runtime-owned collection
- **AND** the returned opaque handle SHALL refer to that registered entry

#### Scenario: Settled capability remains registered
- **GIVEN** a registered Promise capability resolves or rejects successfully
- **WHEN** managed code retains the capability without disposing it
- **THEN** its Promise entry SHALL remain in the runtime-owned collection
- **AND** its Promise object SHALL remain available to `AsValue`
- **AND** the remaining-entry count SHALL continue to include that entry

#### Scenario: Capability reaches runtime teardown
- **GIVEN** a settled or unresolved Promise capability remains undisposed
- **WHEN** runtime teardown drains the long-lived object collection while JSI
  access remains available
- **THEN** the collection SHALL release the Promise entry on the runtime path
- **AND** the capability SHALL NOT retain JSI state beyond that teardown

#### Scenario: Runtime is invalidated without JSI access
- **GIVEN** a Promise capability remains registered
- **WHEN** the long-lived collection is invalidated without runtime access
- **THEN** the collection SHALL abandon the Promise entry without accessing
  JSI
- **AND** the capability SHALL NOT retain an entry-to-runtime reference cycle

### Requirement: Terminal Promise Registration

The long-lived object collection SHALL expose a failable `tryAdd` operation
for Promise registration. It SHALL become terminal under the same lock that
guards a sweep or invalidation, and `tryAdd` SHALL reject registration after
that terminal transition.

`tryAdd` SHALL be the only registration operation. ArrayBuffer retention and
weak-object creation SHALL register through it too, and each SHALL return a
structured error when it rejects the entry.

#### Scenario: User Promise constructor triggers coordinated preparation
- **GIVEN** a user-replaced JavaScript `Promise` constructor re-enters the
  bridge's coordinated `PrepareRuntimeForInvalidation` path during Promise
  creation
- **AND** that preparation terminalizes and drains the runtime's long-lived
  collection
- **WHEN** construction returns and native code attempts to register the new
  Promise entry
- **THEN** `tryAdd` SHALL reject registration because the collection is
  terminal
- **AND** Promise capability creation SHALL fail
- **AND** zero Promise entries SHALL remain registered
- **AND** no entry-to-runtime reference cycle SHALL remain

#### Scenario: Registration or opaque-handle allocation fails
- **GIVEN** the JavaScript Promise object and resolver functions have been
  captured
- **WHEN** registration fails or registration or opaque-handle allocation
  throws
- **THEN** native code SHALL roll back every partially created Promise entry
  and handle
- **AND** no Promise entry SHALL remain in the collection
- **AND** no entry-to-runtime reference cycle SHALL remain

#### Scenario: Registration races with collection termination
- **GIVEN** Promise creation and collection termination proceed concurrently
- **WHEN** registration and the terminal transition contend for the collection
  lock
- **THEN** the entry SHALL either be registered before termination and drained
  by it, or registration SHALL fail
- **AND** the entry SHALL NOT be added after the terminal collection has been
  drained

### Requirement: Promise Settlement State

Promise settlement SHALL use state separate from entry lifetime termination.
The entry SHALL transition from Active to Settling before resolver invocation.
No Promise-entry mutex or other entry lock SHALL remain held while JavaScript
resolver code runs.

Successful settlement without pending lifetime cleanup SHALL clear the resolve
and reject functions, retain the Promise object, transition settlement state
to Settled, and leave the entry registered until disposal or runtime teardown.

#### Scenario: Promise settles successfully
- **GIVEN** a registered Promise capability in Active settlement state
- **WHEN** native code resolves or rejects it on the runtime path
- **THEN** the entry SHALL transition to Settling before calling the selected
  JavaScript resolver
- **AND** the resolver SHALL run without an entry lock held
- **AND** successful completion SHALL clear both resolver functions
- **AND** settlement state SHALL become Settled
- **AND** the Promise object and collection entry SHALL remain available until
  disposal or runtime teardown

#### Scenario: Thenable getter re-enters settlement
- **GIVEN** a Promise is resolved with a thenable whose getter synchronously
  re-enters the same capability
- **WHEN** the reentrant call observes Settling state
- **THEN** the reentrant call SHALL complete without blocking or deadlock
- **AND** it SHALL NOT invoke either resolver again
- **AND** the outer resolver SHALL remain responsible for completing the
  settlement transition

#### Scenario: Resolver throws without pending cleanup
- **GIVEN** a Promise entry transitions from Active to Settling
- **WHEN** its JavaScript resolver throws and no release or abandonment is
  pending
- **THEN** settlement state SHALL return to Active after the resolver call
  unwinds
- **AND** the resolver error SHALL be surfaced with the existing semantics
- **AND** a later settlement attempt SHALL be allowed to retry

#### Scenario: Resolver throws with pending cleanup
- **GIVEN** a resolver is executing in Settling state
- **WHEN** release or abandonment becomes pending and the resolver then throws
- **THEN** JSI state SHALL remain intact until the resolver call unwinds
- **AND** the pending lifetime-terminal action SHALL complete afterward,
  outside entry locks
- **AND** the resolver error SHALL still be surfaced with the existing
  semantics

#### Scenario: Re-entry behavior is verified
- **GIVEN** Promise resolution may convert a JavaScript callback exception
  into Promise rejection
- **WHEN** a test exercises synchronous thenable re-entry
- **THEN** the callback SHALL record its outcomes instead of relying on
  assertions thrown from inside the callback
- **AND** the test SHALL assert those recorded outcomes after the outer
  resolver returns

### Requirement: Managed Promise Handle Leasing

Without changing its public API, `JavaScriptPromise` SHALL synchronize access
to its native opaque handle. `AsValue`, `Resolve`, and `Reject` SHALL acquire an
in-flight handle lease before calling native code and release that lease when
the native call exits.

Disposal SHALL atomically reject new leases and SHALL forward native handle
release exactly once, either immediately when no lease is active or after the
last in-flight lease exits.

#### Scenario: Dispose races with an in-flight call
- **GIVEN** `AsValue`, `Resolve`, or `Reject` holds a native-handle lease
- **WHEN** another thread disposes the same `JavaScriptPromise`
- **THEN** disposal SHALL reject subsequent lease attempts
- **AND** it SHALL defer native opaque-handle release until the in-flight call
  exits
- **AND** the in-flight native call SHALL NOT observe a released handle

#### Scenario: Dispose re-enters from resolver execution
- **GIVEN** `Resolve` or `Reject` holds a lease while its JavaScript resolver
  executes
- **WHEN** resolver code synchronously disposes the same managed Promise
- **THEN** disposal SHALL mark native handle release as pending
- **AND** it SHALL return without waiting for the active lease
- **AND** the last lease exit SHALL forward native handle release exactly once

#### Scenario: Operation starts after disposal
- **GIVEN** a `JavaScriptPromise` has rejected new handle leases for disposal
- **WHEN** managed code calls `AsValue`, `Resolve`, or `Reject`
- **THEN** the operation SHALL fail through the existing disposed-wrapper
  behavior
- **AND** it SHALL NOT call native code with the released handle

### Requirement: Exactly-Once Promise Entry Lifetime Termination

Explicit disposal, runtime release, and abandonment SHALL share one atomic
lifetime-terminal transition distinct from settlement state. Exactly one
terminal source SHALL remove or abandon the entry and account for its outcome;
later release sources SHALL be no-ops.

#### Scenario: Promise is disposed before or after settlement
- **GIVEN** a registered Promise capability in Active or Settled state
- **WHEN** managed code disposes its wrapper and no resolver call is active
- **THEN** native code SHALL request entry removal through `RuntimeState` and
  its executor
- **AND** the runtime callback SHALL remove and release the entry exactly once
- **AND** disposal SHALL NOT destroy JSI state synchronously on an arbitrary
  managed thread

#### Scenario: Teardown begins during resolver execution
- **GIVEN** a Promise entry is in Settling state
- **WHEN** runtime release or abandonment reaches it
- **THEN** lifetime cleanup SHALL become pending
- **AND** the Promise object and resolver state SHALL remain intact until the
  active resolver call exits
- **AND** the pending release or abandonment SHALL then clear JSI state and
  terminate the entry exactly once outside entry locks

#### Scenario: Promise is disposed more than once
- **GIVEN** a Promise capability has already reached a lifetime-terminal state
- **WHEN** the managed wrapper is disposed again or disposed after teardown
- **THEN** the later release SHALL be a no-op
- **AND** the entry SHALL NOT be freed or counted twice

#### Scenario: Settlement races with teardown
- **GIVEN** Promise settlement is queued while runtime teardown begins
- **WHEN** settlement, release, or abandonment reaches the entry
- **THEN** settlement state and lifetime state SHALL coordinate without
  clearing JSI state used by an active resolver call
- **AND** exactly one lifetime operation SHALL remove or abandon the entry
- **AND** the race SHALL NOT double-free JSI state or leave a registered entry

### Requirement: Off-Runtime Promise Disposal

Managed Promise disposal SHALL be supported when the calling thread cannot
access `connector.runtime()`. Native opaque-handle release SHALL only request
collection removal through `RuntimeState` and its executor; it SHALL NOT
require direct JSI access from the disposing thread.

The testhost `countedReleasePromise` wrapper SHALL record both the release call
and any off-runtime observation, then SHALL always forward the release to the
underlying native API.

#### Scenario: Promise is disposed off the runtime thread
- **GIVEN** a managed Promise wrapper is disposed while
  `connector.runtime()` is unavailable to the calling thread
- **WHEN** `countedReleasePromise` observes the release
- **THEN** it SHALL increment its Promise-release call observation
- **AND** it SHALL record the off-runtime observation
- **AND** it SHALL forward the native handle release instead of returning
  early
- **AND** `RuntimeState` SHALL arrange one runtime release or abandonment
  according to its teardown state

#### Scenario: Off-runtime disposal is verified
- **GIVEN** a Promise capability is disposed from outside runtime access
- **WHEN** the testhost reports disposal and long-lived entry counters
- **THEN** the native release call and off-runtime observation SHALL both be
  visible
- **AND** the entry SHALL reach exactly one release or abandonment
- **AND** no Promise entry SHALL remain after executor drain or teardown

### Requirement: Promise Entry Accounting

The native runtime test hooks SHALL expose dedicated Promise-entry release and
abandonment counters. The native testhost and both managed testhost fixtures
SHALL carry those counters without combining them with other long-lived entry
kinds. Settlement SHALL NOT increment either counter or reduce the
remaining-entry count. Counters SHALL record lifetime-terminal release or
abandonment only.

#### Scenario: Settled entry remains accounted as live
- **GIVEN** a registered Promise capability settles successfully
- **WHEN** long-lived counters are observed before disposal or teardown
- **THEN** neither the Promise release counter nor the Promise abandonment
  counter SHALL increase for that entry
- **AND** the remaining-entry count SHALL still include that Promise entry

#### Scenario: Promise entry is released on the runtime path
- **GIVEN** a settled or unsettled Promise entry is removed while runtime
  access remains available
- **WHEN** its terminal release runs
- **THEN** the Promise release counter SHALL increase exactly once
- **AND** the Promise abandonment counter SHALL remain unchanged for that
  entry
- **AND** the remaining-entry count SHALL no longer include that entry

#### Scenario: Promise entry is abandoned
- **GIVEN** a Promise entry cannot be released with runtime access
- **WHEN** its terminal abandonment runs
- **THEN** the Promise abandonment counter SHALL increase exactly once
- **AND** the Promise release counter SHALL remain unchanged for that entry
- **AND** the remaining-entry count SHALL no longer include that entry

#### Scenario: Late disposal follows a terminal outcome
- **GIVEN** release or abandonment has already been counted for a Promise
  entry
- **WHEN** its opaque or managed handle is disposed later
- **THEN** neither Promise counter SHALL increase again
- **AND** the remaining-entry count SHALL stay at zero

### Requirement: JavaScript Thenables Complete Managed Tasks

`JavaScriptRuntime.AwaitAsync<T>(value, onFulfilled, cancellationToken)` SHALL
require runtime access and SHALL throw `InvalidOperationException` without it.
It SHALL NOT take ownership of `value`, and every other failure SHALL fault the
returned task. A canceled token SHALL give a canceled task without a read of
`value`. A primitive `value` SHALL complete the task with `onFulfilled(value)`.
For any other `value`, `AwaitAsync` SHALL read `then` exactly once. A read that
throws SHALL fault the task with that exception. A `then` that is not a function
SHALL complete the task with `onFulfilled(value)`. A `then` that is a function
SHALL be called with `value` as `this` and two managed host functions that share
one state object. The state SHALL hold one settlement flag that the fulfil
function, the reject function, the cancellation callback, a throwing `then`
call, a failure before `then` is called, and the second host-function release
each take atomically before they do anything else; only the one that takes it
SHALL read the settlement value and complete the task, and every later attempt
SHALL read nothing. On fulfilment it SHALL run `onFulfilled` on the JavaScript
thread with a scoped ref to the value and complete the task with the result, or
fault the task with the exception that `onFulfilled` throws. On rejection it
SHALL fault the task with a `JavaScriptException`: `Message` is the string form
of the reason's `message` property when the reason is not a primitive value and
that property is not `undefined`, else the string form of the reason; `Code` is
the `code` property when it is a string; `JavaScriptStack` is the `stack`
property when it is a string. A property read that throws SHALL count as an
absent property. When the string form throws, `Message` SHALL be `The JavaScript
promise was rejected with a value that cannot be converted to a string.` The
host functions SHALL NOT throw to JavaScript. Cancellation SHALL complete the
task as canceled on the canceling thread without entering JSI. Each host
function SHALL be created with a callback-state disposer over the shared state;
the state SHALL count two releases, SHALL act only on the second, and SHALL
then, when the settlement is not taken, fault the task with
`InvalidOperationException` without entering JSI. The task source SHALL run
continuations asynchronously. `AwaitAsync` SHALL hold no owned JavaScript value
after it returns. It SHALL use existing ABI entries only.

`then` is read once because a getter can return a different value or throw on a
second read, so a public `IsThenable` check before the await was rejected. The
value is
a thenable, and not only an `instanceof Promise`, because JavaScript `await` and
the iOS implementation use that rule and a promise from a polyfill would
otherwise be missed. The shared state takes the settlement before it reads, so a
second `resolve` decodes no leaf. The state is the shared, idempotent ownership
policy that `### Requirement: Owned Callback-State Overload`
(`host-functions-and-errors.md`) asks for when one state backs several host
functions.

#### Scenario: Promise fulfils

- **GIVEN** managed code calls `AwaitAsync` with a promise and a function that
  reads a number
- **WHEN** JavaScript resolves the promise with `42`
- **THEN** the task SHALL complete with `42`
- **AND** the function SHALL have run with runtime access

#### Scenario: Promise rejects with an Error

- **GIVEN** the same call
- **WHEN** JavaScript rejects with an `Error` that has `message`, `code` and
  `stack`
- **THEN** the task SHALL fault with a `JavaScriptException` with the same
  `Message`, `Code` and `JavaScriptStack`

#### Scenario: Promise rejects with a non-Error

- **GIVEN** the same call
- **WHEN** JavaScript rejects with `'plain'` or `7`
- **THEN** `Message` SHALL be `plain` or `7`, and `Code` and `JavaScriptStack`
  SHALL be null

#### Scenario: Rejection reason cannot be read normally

- **GIVEN** the same call
- **WHEN** JavaScript rejects with `Object.create(null)`, and then in a second
  call with an object whose `message` getter throws and whose `code` is `'E_X'`
- **THEN** the first task SHALL fault with a `JavaScriptException` whose
  `Message` is the fallback text
- **AND** the second SHALL fault with a `JavaScriptException` whose `Code` is
  `E_X` and whose `Message` is the string form of the object
- **AND** JavaScript SHALL observe no exception from the reject function

#### Scenario: Fulfil function throws

- **GIVEN** `onFulfilled` throws `FormatException`
- **WHEN** the promise fulfils
- **THEN** the task SHALL fault with that `FormatException`
- **AND** JavaScript SHALL observe no unhandled rejection from the `then` call

#### Scenario: Thenable settles more than once

- **GIVEN** a thenable that calls `resolve(1)`, then `resolve(2)`, then
  `reject(new Error('late'))`
- **WHEN** managed code awaits it with an `onFulfilled` that counts its calls
- **THEN** the task SHALL complete with `1`
- **AND** `onFulfilled` SHALL have run exactly once

#### Scenario: Then is read once

- **GIVEN** an object whose `then` getter counts its reads and returns a
  function that resolves with `5`
- **WHEN** managed code awaits it
- **THEN** the task SHALL complete with `5`
- **AND** the getter SHALL have run exactly once

#### Scenario: Then getter throws

- **GIVEN** an object whose `then` getter throws `new Error('bad then')`
- **WHEN** managed code awaits it
- **THEN** the task SHALL fault with a `JavaScriptException` whose `Message` is
  `bad then`

#### Scenario: Value is not a thenable

- **GIVEN** a number, a plain object, and an object whose `then` is not a
  function
- **WHEN** managed code awaits each
- **THEN** the task SHALL already be complete with `onFulfilled` applied to that
  value

#### Scenario: Cancellation before settlement

- **GIVEN** a pending task from `AwaitAsync` with a cancellation token
- **WHEN** the token is canceled and JavaScript then resolves the promise
- **THEN** the task SHALL be canceled
- **AND** `onFulfilled` SHALL NOT run

#### Scenario: Runtime is torn down before settlement

- **GIVEN** a pending task from `AwaitAsync`
- **WHEN** the runtime is destroyed
- **THEN** the task SHALL fault with `InvalidOperationException`
- **AND** both callback contexts SHALL be released exactly once
- **AND** the shared state SHALL fault the task once, on the second release

#### Scenario: Wrappers and counters return to the baseline

- **GIVEN** a settled `AwaitAsync` call
- **WHEN** the caller has disposed its own value wrapper
- **THEN** the tracked owned-value count SHALL equal its value before the call

#### Scenario: Bytes are borrowed

- **GIVEN** a thenable passed to `AwaitAsync` inside a byte callback of a
  JavaScript-backed `JavaScriptArrayBuffer`
- **WHEN** the call runs
- **THEN** the task SHALL fault with `InvalidOperationException` and the message
  `JavaScript cannot run while ArrayBuffer bytes are borrowed.`
- **AND** a primitive value awaited inside the same callback SHALL complete with
  `onFulfilled(value)`
