# Host Functions And Errors

## Purpose

Specify managed host-function callbacks and error propagation across the C ABI.

## Requirements

### Requirement: Managed Host Functions

`Expo.JSI` SHALL allow managed callbacks to be exposed as JavaScript host
functions through native JSI.

#### Scenario: Host function is created
- **GIVEN** managed code calls `CreateHostFunction`
- **WHEN** native successfully creates the JavaScript function
- **THEN** managed code SHALL receive a `JavaScriptFunction` owned wrapper and
  native SHALL hold a callback context with an explicit release callback

#### Scenario: Host function is invoked
- **GIVEN** JavaScript calls a managed host function
- **WHEN** native enters the callback
- **THEN** managed code SHALL receive a `JavaScriptRuntime`, scoped `this`
  value, `JavaScriptArguments`, and callback state

### Requirement: One Host Function Entry With An Optional Signature

`JavaScriptRuntime.CreateHostFunction` SHALL have an overload that takes an
optional signature, `JavaScriptSlotKind[]?`, and a `JavaScriptTypedHostFunction`
callback, which returns a `JavaScriptResult`. Each other overload SHALL create its
function through it, with no signature. The ABI form is in `### Requirement: Host
Function Calls Pass Slots` (`runtime-and-abi.md`).

`JavaScriptArguments` SHALL read an argument with `GetBool`, `GetDouble`,
`GetString`, `IsUndefined`, `IsNullish`, and `GetValue`. For the same argument,
each reader SHALL give the same result or the same exception with each signature
and without one. So a signature changes the cost of a read and not its meaning.
`GetValue` SHALL work for each argument; for a plain slot it creates the value.

`Count` SHALL be the number of arguments that JavaScript passed. With a
signature, an argument after the last declared parameter cannot be read, and the
read SHALL fail like the read of a missing argument.

`JavaScriptResult` SHALL carry `undefined`, `null`, a boolean, a number, or a
string without a `JavaScriptValue` object, or an owned `JavaScriptValue`, whose
ownership passes to the bridge.

#### Scenario: A plain argument is read
- **GIVEN** a function with the signature `String`, `Number`
- **WHEN** JavaScript passes a string and a number
- **THEN** `GetString(0)` and `GetDouble(1)` SHALL return them with no ABI call

#### Scenario: An argument has the wrong type
- **GIVEN** a function with the signature `Number`
- **WHEN** JavaScript passes `'text'` and the callback calls `GetDouble(0)`
- **THEN** the exception SHALL be the one that a function without a signature gives

#### Scenario: A plain argument outlives the call
- **GIVEN** a function with the signature `String`
- **WHEN** the callback calls `GetValue(0).Retain()`
- **THEN** the retained value SHALL stay usable after the call

### Requirement: Calls After The Runtime Ended

After the end of the runtime, a call of a host function with a signature SHALL
throw a JavaScript `Error` with the message `System.InvalidOperationException:
Native JSI error 2: Runtime connector is invalid.`, and its callback SHALL NOT
run. When the runtime ends during the call, a result that is not a `VALUE` SHALL
become the same error.

A plain call can use no ABI entry, and an ABI entry is what fails after the end.
Without this check in the bridge, such a call would run module code for a runtime
that no longer exists.

The callback of a function without a signature SHALL run also after the end, and
each ABI entry that it uses SHALL fail.

#### Scenario: The runtime ended before the call
- **GIVEN** a host function with a signature and a runtime that is prepared for
  invalidation
- **WHEN** JavaScript calls the function
- **THEN** JavaScript SHALL get the error, and the callback SHALL NOT run

#### Scenario: The runtime ends during the call
- **GIVEN** a callback that returns a number or a string
- **WHEN** the runtime is prepared for invalidation before the callback returns
- **THEN** JavaScript SHALL get the error

### Requirement: Callback Context Lifetime

Managed callback state SHALL be rooted while native owns the host function or
host object, and released exactly once when native destroys it.

Each callback context SHALL be rooted in an active-context registry behind a
nonzero opaque token. Terminal release SHALL atomically remove the registry
entry before cleanup, so repeated or concurrent release attempts are safe
no-ops. A release can come late, on any thread, and also after a failed
creation. A token SHALL NOT be a `GCHandle` value, because the runtime reuses the
slot of a freed handle, and a second release would then free the handle of an
unrelated object.

A token SHALL hold the index of a registry slot and the generation of that slot,
so a lookup needs no hash and no lock. A slot SHALL hold one reference to an
immutable pair of the token and the context. A reader SHALL read that reference
once and compare the whole token, so it can never pair a token with the context
of another one. No two contexts of a process SHALL have the same token. A slot
whose generations are used up SHALL NOT be used again. In a 32-bit process a
token has 20 bits for the index and 12 bits for the generation, and an attempt to
add a context when no token is left SHALL throw.

When creation fails, managed code SHALL always run the terminal release. Native
code releases the context itself when the failure occurs after it took
ownership, and managed code cannot see which case occurred.

#### Scenario: Host function or host object creation fails
- **GIVEN** managed code allocated a callback context
- **WHEN** native fails to create a host function or a host object
- **THEN** managed code SHALL invoke the common terminal release operation on
  the failure path

#### Scenario: Native releases the context and then reports a failed creation
- **GIVEN** native took ownership of a callback context and released it
- **WHEN** it reports a failed creation
- **THEN** the managed release SHALL be a no-op
- **AND** no other managed handle SHALL change
- **AND** the caller SHALL get the creation error

#### Scenario: Callback uses a released token
- **GIVEN** a callback context reached terminal release
- **WHEN** a callback runs with its token
- **THEN** the callback SHALL report a failure through its ok flag or a nonzero
  error code
- **AND** it SHALL NOT read the released context

#### Scenario: Host function is released
- **GIVEN** native no longer owns the host function
- **WHEN** it invokes the release callback
- **THEN** the managed callback context SHALL be freed

#### Scenario: Context release is repeated or concurrent
- **GIVEN** one callback context reaches terminal release
- **WHEN** more than one release attempt uses its opaque token
- **THEN** exactly one attempt SHALL remove and clean up the active context
- **AND** every later attempt SHALL be a safe no-op

#### Scenario: Another context took the slot
- **GIVEN** a released token whose slot now has another context
- **WHEN** a callback or a release uses the released token
- **THEN** the callback SHALL fail and the release SHALL be a no-op
- **AND** the other context SHALL stay active

### Requirement: Plain Calls Allocate No Managed Memory

A call of a host function with a signature, plain arguments, and a plain result
SHALL allocate no managed memory in `Expo.JSI` or in the glue of
`Expo.ModulesCore`. The only exception is the `string` object that a read of a
string argument returns.

#### Scenario: A function adds two numbers
- **GIVEN** a host function with two `Number` parameters and a number result
- **WHEN** JavaScript calls it many times
- **THEN** the managed bytes that the thread allocated SHALL NOT change

#### Scenario: A call with numbers only runs managed work
- **GIVEN** a callback whose arguments are all plain
- **WHEN** it calls `JavaScriptRuntime.Execute`
- **THEN** `HasExclusiveRuntimeAccess` SHALL be true and the body SHALL run inline

### Requirement: Owned Callback-State Overload

`CreateHostFunction` SHALL preserve its exact four-parameter method for source
and binary compatibility. It SHALL expose a separate five-parameter overload
that accepts a callback-state disposer without relying on a default parameter.
When a disposer is present, terminal context release SHALL invoke it with the
callback state at most once. The four-parameter overload SHALL keep callback
state externally owned, and `Expo.JSI` SHALL NOT infer disposal from the state
object's type.

`CreateHostFunction` SHALL accept a `JavaScriptErrorFactory` through a separate
six-parameter overload, not through an optional parameter on the five-parameter
overload. An optional parameter would change the five-parameter signature and
break binary compatibility with existing callers. The five-parameter overload
SHALL call the six-parameter overload with no factory. The overload with a
signature is a separate one for the same reason.

The same terminal operation SHALL cover managed creation failure, JavaScript
collection of the function, and runtime teardown of a still-live function.

#### Scenario: One host function owns callback state
- **GIVEN** a caller creates a host function with a callback-state disposer
- **WHEN** the callback context reaches any terminal release path
- **THEN** the context SHALL be removed from the active registry
- **AND** the disposer SHALL run exactly once

#### Scenario: Shared callback state remains externally owned
- **GIVEN** several host functions receive the same callback state
- **WHEN** their creation calls use the four-parameter overload
- **THEN** each function SHALL release only its own callback context
- **AND** ownership of the shared state SHALL remain with the caller

Passing the same state to several host functions with a disposer on each call
is caller error unless the caller supplies its own shared, idempotent ownership
policy.

### Requirement: Owned Callback-State Thread Contract

An owned callback-state disposer MAY run on the managed creation-failure thread
or any native thread that destroys the host function, including a garbage
collection or runtime-teardown thread. It SHALL NOT call into JSI, require a
runtime access frame, or synchronously schedule JavaScript runtime work.

`JavaScriptWeakObject.Dispose` SHALL be safe for this contract because it
atomically detaches its opaque handle, requires no access frame, does not enter
JSI, and delegates release or abandonment to native runtime-lifetime
coordination.

#### Scenario: Disposer runs on a native release thread
- **GIVEN** callback state owns a `JavaScriptWeakObject`
- **WHEN** native host-function destruction invokes its disposer
- **THEN** the wrapper SHALL detach its handle without entering JSI
- **AND** native lifetime coordination SHALL release or abandon the weak entry
  without retaining it beyond terminal cleanup

### Requirement: Owned Callback-State Exception Containment

Callback-state disposer exceptions SHALL be caught and reported on a
best-effort basis. Reporting failure SHALL also be contained. No managed
exception from owned-state disposal or reporting SHALL cross an unmanaged
release callback, and captured-error storage and remaining context cleanup
SHALL still complete.

#### Scenario: Callback-state disposer throws
- **GIVEN** a host-function callback context has a disposer that throws
- **WHEN** the context reaches terminal release
- **THEN** the exception SHALL be contained
- **AND** other callback contexts and internal cleanup SHALL continue

`HostObjectContext` does not yet expose owned callback-state disposal. A future
consumer SHOULD mirror this contract instead of inferring ownership from
`IDisposable`.

### Requirement: Managed Exceptions Become Structured Errors

Managed exceptions SHALL NOT cross unmanaged callback frames. A host function
created without an error factory SHALL report a failure as a message. A host
function created with an error factory SHALL report a failure as a JavaScript
value that the factory built.

Managed code SHALL NOT write an exception that reaches JavaScript to stderr. This
covers host functions and the getter, the setter, and the property-name callback
of a HostObject. JavaScript has the error, and the module decides what it logs.
An exception that reaches nobody SHALL be reported to stderr: the exception of an
error factory, and the exception of a context release.

#### Scenario: Module error is thrown
- **GIVEN** a host function or a HostObject callback throws
- **WHEN** JavaScript catches the error
- **THEN** managed code SHALL have written nothing to stderr

#### Scenario: Callback throws
- **GIVEN** a managed host-function callback created without an error factory
  throws an exception
- **WHEN** control returns to native
- **THEN** managed code SHALL return `EXPO_JSI_HOST_FUNCTION_THROW_ERROR` with an
  error captured through the callback context
- **AND** the captured error message SHALL include managed exception stack-trace
  context

#### Scenario: Callback with an error factory throws
- **GIVEN** a managed host-function callback created with a
  `JavaScriptErrorFactory` throws an exception
- **WHEN** control returns to native
- **THEN** managed code SHALL call the factory once with the runtime and the
  original exception, under a handle scope
- **AND** it SHALL return `EXPO_JSI_HOST_FUNCTION_THROW_VALUE` with the detached
  factory value and an empty `expo_jsi_error`
- **AND** JavaScript SHALL catch that same value

#### Scenario: Error factory throws
- **GIVEN** a host-function callback with a `JavaScriptErrorFactory` throws
- **AND** the factory throws too
- **WHEN** control returns to native
- **THEN** managed code SHALL report the factory exception to stderr
- **AND** it SHALL return the message result for the original exception, as
  for a callback without a factory

### Requirement: Host-Function Error Factories Own No Pending Value

`Expo.JSI` SHALL expose `JavaScriptErrorFactory(JavaScriptRuntime runtime,
Exception exception)` as the only way for a host function to throw a
managed-built JavaScript value. The factory SHALL return a new owned
`JavaScriptValue`. The caller of the factory SHALL take ownership at once: the
host-function trampoline detaches it into the callback result, and the promise
scheduler disposes it after `Reject`. No managed object SHALL hold a
built-but-unthrown value.

#### Scenario: Thrown value releases exactly once
- **GIVEN** a host function with a factory that returns a value JavaScript can
  identify
- **WHEN** JavaScript calls it and the callback throws
- **THEN** JavaScript SHALL catch the identical value
- **AND** native SHALL release its value handle exactly once

#### Scenario: Callback catches its own exception
- **GIVEN** a host-function callback that throws and catches an exception
  before it returns normally
- **WHEN** the callback returns
- **THEN** the factory SHALL NOT be called
- **AND** no value handle SHALL be created for the caught exception

#### Scenario: HostObject callbacks ignore factories
- **GIVEN** a HostObject getter, setter, or property-name callback throws
- **WHEN** control returns to native
- **THEN** native SHALL throw from the captured message as today

### Requirement: JavaScript Error Objects

`Expo.JSI` SHALL support creating and recognizing JavaScript Error objects.

#### Scenario: Error object is created
- **GIVEN** managed code calls `CreateErrorObject`
- **WHEN** native creates the JavaScript Error
- **THEN** managed code SHALL receive a `JavaScriptErrorObject` owned wrapper

#### Scenario: Error object fields are inspected
- **GIVEN** a `JavaScriptValue` is a JavaScript Error object
- **WHEN** managed code wraps it as `JavaScriptErrorObject`
- **THEN** accessors SHOULD tolerate JavaScript-visible mutation of ordinary
  error fields

### Requirement: JavaScript Throws Become JavaScriptException

`Expo.JSI` SHALL expose `JavaScriptException` with `Message`, `Code` and
`JavaScriptStack`. A managed operation that fails because JavaScript code threw
SHALL throw `JavaScriptException` whose `Message` is the message of a thrown
object, or the string form of a thrown primitive, without the native error
prefix and without the stack. This covers a function call, a property get or
set, an own-property-name listing, an array element get or set, a string
coercion, and a Promise or Error check, which run getters, setters, Proxy traps,
`toString`, `valueOf` and `Symbol.hasInstance`. For a synchronous throw, `Code`
and `JavaScriptStack` SHALL be null. Every other native failure SHALL keep
`InvalidOperationException`.

Android has the same type and members. Deriving from `InvalidOperationException`
was rejected because a JavaScript throw is not an invalid operation, and no
production
code depends on the old type. `Code` and `JavaScriptStack` are set only for a
rejection that `JavaScriptRuntime.AwaitAsync` reads (`promises.md`); the native
bridge carries only the message of a synchronous throw.

#### Scenario: Called function throws an Error

- **GIVEN** managed code calls a `JavaScriptFunction` whose body is `throw new
  Error('nope')`
- **WHEN** the call returns to managed code
- **THEN** it SHALL throw `JavaScriptException` with `Message == "nope"`

#### Scenario: Called function throws a non-Error

- **GIVEN** a function whose body is `throw 'plain'`, and another whose body is
  `throw 7`
- **WHEN** managed code calls them
- **THEN** `Message` SHALL be `plain` and `7`

#### Scenario: Property access runs JavaScript that throws

- **GIVEN** an object whose `x` getter throws `new Error('get')`, whose `y`
  setter throws `new Error('set')`, and whose `toString` throws `new
  Error('str')`
- **WHEN** managed code reads `x`, writes `y`, and coerces the object to a
  string
- **THEN** each SHALL throw `JavaScriptException` with the `Message` `get`,
  `set` and `str`

#### Scenario: Native failure keeps its type

- **GIVEN** managed code calls a function through a value that is not a function
- **WHEN** the call fails
- **THEN** it SHALL throw `InvalidOperationException`, not `JavaScriptException`

#### Scenario: Nested host function failure

- **GIVEN** a managed host function calls a JavaScript function that calls a
  second managed host function, which throws a value built by its error factory
- **WHEN** JavaScript does not catch the value
- **THEN** the first host function SHALL receive a `JavaScriptException` whose
  `Message` is the message of that value
