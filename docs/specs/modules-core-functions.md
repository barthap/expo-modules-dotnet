# Modules Core Functions

## Purpose

Define generated sync and async module functions, the JavaScript errors that
module failures become, and the build diagnostics for unsupported signatures.
Generated `[JS]` property accessors and `[Constant]` properties are in
`modules-core-properties.md`. Delegate parameters are in
`modules-core-callbacks.md`.

## Requirements

### Requirement: Generated JavaScript Member Names Are Lower Camel

Generated synchronous and asynchronous `[JS]` methods SHALL default to the
lower-camel form of the authored C# method name. The mapping SHALL lowercase
only the first character invariantly. An explicit `[JS(name)]` name SHALL be
exported verbatim.

#### Scenario: Implicit method name is lower camel
- **GIVEN** a module declares `[JS] public double Add(double a, double b)`
- **WHEN** generated registration installs the method
- **THEN** JavaScript SHALL receive an `add` function
- **AND** it SHALL NOT receive an `Add` compatibility alias

#### Scenario: Explicit method name is preserved
- **GIVEN** a module declares `[JS("ExactName")] public void Add()`
- **WHEN** generated registration installs the method
- **THEN** JavaScript SHALL receive `ExactName` verbatim
- **AND** generated registration SHALL NOT transform the explicit name

### Requirement: Sync Function Generation Uses Direct Calls

Generated sync function glue SHALL decode arguments, call authored methods
directly, and encode return values through typed helpers.

#### Scenario: Generated sync module function is called from JavaScript
- **GIVEN** a generated provider registered a module under a caller-supplied
  modules object
- **WHEN** JavaScript calls a generated sync function with supported arguments
- **THEN** the generated host function SHALL decode arguments through typed
  codecs
- **AND** call the authored method directly
- **AND** return the encoded result through `Expo.JSI`

#### Scenario: Generated sync function accepts JavaScriptValue
- **GIVEN** a generated sync function accepts `JavaScriptValue`
- **WHEN** JavaScript calls that function
- **THEN** generated dispatch SHALL retain the scoped argument into an owned
  wrapper for the invocation
- **AND** generated dispatch SHALL release it in `finally`, after the result is
  encoded or after a failure
- **AND** authored module code SHALL NOT dispose or store the argument wrapper

#### Scenario: Generated sync function returns JavaScriptValue
- **GIVEN** a generated sync function returns `JavaScriptValue`
- **WHEN** JavaScript calls that function
- **THEN** ownership of the returned wrapper SHALL pass to generated glue
- **AND** generated glue SHALL return a retained copy to the host-function
  bridge and release the returned wrapper once

#### Scenario: Module author returns a retained JavaScriptValue copy
- **GIVEN** authored module code owns a `JavaScriptValue`
- **WHEN** it needs to keep that original wrapper or dispose it locally
- **THEN** it SHALL return an explicit retained copy
- **AND** ownership of the retained copy SHALL transfer to generated glue
- **AND** ownership of the original wrapper SHALL remain with the module author

#### Scenario: Enum values use generated codecs
- **GIVEN** a generated function, property, record, collection, callback,
  event, or union uses a C# enum
- **WHEN** the enum's effective representation is `String`
- **THEN** generated dispatch SHALL decode and encode it through a generated
  enum codec, as defined in "String Enums Cross As Declared JavaScript Values"
- **AND** when the effective representation is `Number`, it SHALL decode and
  encode the underlying value through `NumberEnumCodec<T>`

#### Scenario: Usage-level enum representation wins
- **GIVEN** `[JSEnum(EnumRepresentation.Number)] enum Mode` and a parameter
  `[JSEnum(EnumRepresentation.String)] Mode mode`
- **WHEN** JavaScript calls the method with `'Fast'`
- **THEN** the parameter SHALL decode as a string
- **AND** a record field of type `Mode` SHALL still cross as a number, because
  a field has no usage-level attribute

#### Scenario: Usage-level representation reaches a nullable enum
- **GIVEN** `enum Mode { Slow, Fast }` and a parameter
  `[JSEnum(EnumRepresentation.Number)] Mode? mode`
- **WHEN** JavaScript passes `1` and `null`
- **THEN** authored code SHALL receive `Mode.Fast` and `null`

#### Scenario: Simple records use generated codecs
- **GIVEN** a generated sync function accepts or returns a positional C#
  `record`, `record class`, or `record struct`
- **WHEN** JavaScript passes or receives a plain object
- **THEN** generated dispatch SHALL convert known fields through generated
  field codecs
- **AND** construct records through direct constructor calls
- **AND** simple nested records SHALL compose through generated field codecs

#### Scenario: Record with wrapper fields crosses the boundary
- **GIVEN** a record with an `ArrayBuffer` and a `JavaScriptValue` field is a
  parameter or a return
- **WHEN** JavaScript calls the method
- **THEN** each decoded or returned leaf SHALL release exactly once
- **AND** no returned leaf SHALL be disposed before it is encoded

#### Scenario: JavaScript callbacks use generated codecs
- **GIVEN** a generated sync or async function accepts
  `JavaScriptCallback<TResult>` or `JavaScriptCallback<TArgs, TResult>`
- **WHEN** JavaScript passes a function value
- **THEN** generated dispatch SHALL decode it as a retained callback owned by
  the current `DotnetRuntimeContext`
- **AND** `JavaScriptCallback<TResult>` SHALL represent zero callback arguments
- **AND** `JavaScriptCallback<TArgs, TResult>` SHALL use `ValueTuple` argument
  codecs for one through eight callback arguments
- **AND** callback argument and result values SHALL use generated
  `Expo.ModulesCore` codecs without runtime reflection or dynamic invocation
- **AND** a callback argument or result type MAY hold leaves at any depth
- **AND** names on the elements of `TArgs` SHALL have no effect on the
  JavaScript arguments
- **AND** an element of `TArgs` that is itself a tuple SHALL be one JavaScript
  argument under
  `### Requirement: Tuples Cross As JavaScript Arrays And Objects`
  (`modules-core-records-and-enums.md`)

#### Scenario: Retained callback is invoked from C#
- **GIVEN** managed module code holds a retained `JavaScriptCallback`
- **WHEN** it calls `Invoke` while already executing on the owning JavaScript
  runtime
- **THEN** the callback SHALL invoke the retained JavaScript function
  synchronously and decode the JavaScript result through the configured result
  codec
- **AND** this current-runtime invocation SHALL NOT require generic synchronous
  runtime execution support from the host scheduler
- **AND** `InvokeAndAwaitAsync` SHALL call the function inline under runtime
  access and through the owning runtime otherwise, as defined in
  `### Requirement: Task Delegates Await Returned Thenables`
  (`modules-core-callbacks.md`)
- **AND** `InvokeAsync` SHALL schedule invocation through the owning runtime for
  later event-style use
- **AND** callback invocation after runtime-context teardown SHALL fail loudly
  instead of touching released native state

#### Scenario: String-key dictionaries use JavaScript objects
- **GIVEN** a generated sync function accepts or returns
  `Dictionary<string, T>` or `IReadOnlyDictionary<string, T>`
- **WHEN** `T` has a generated codec
- **THEN** generated dispatch SHALL map the dictionary to a plain JavaScript
  object using own property names

#### Scenario: Generated provider augments an existing native module object
- **GIVEN** a real Expo runtime has already installed a native module object
  under `globalThis.expo.modules`
- **WHEN** a generated provider registers a C# module with the same module name
- **THEN** `Expo.ModulesCore` SHALL reuse the existing JavaScript object instead
  of replacing the `expo.modules` property
- **AND** generated `[JS]` functions SHALL be defined on that existing object

### Requirement: Generated Functions Declare A Signature

Generated glue SHALL give each module function, async function, and shared-object
method a signature with one slot kind for each parameter, and each property
accessor the kind of its setter value. The kind SHALL come from the codec of the
parameter (`### Requirement: Codecs For Plain Values Use Slots` in
`modules-core-codecs.md`). Each parameter whose codec has no plain slot SHALL
have the kind `Value`.

A parameter with a C# default SHALL add the flag `AcceptsUndefined`. It SHALL NOT
add `AcceptsNull`. A nullable codec has both flags. So an explicit `null` for a
parameter that is not nullable reaches its codec, and the codec makes its error.

The glue SHALL check the argument count before it decodes, in managed code. A
count error of an async function rejects its Promise, which the bridge cannot do.
JavaScript SHALL NOT see from the behavior of a function which kinds its signature
has: the error texts, the order of the errors, and the order in which getters run
SHALL be those of a signature with only `Value` kinds.

A function whose result codec has a plain slot SHALL return that slot. A function
without a result SHALL return `undefined` without a `JavaScriptValue`. An async
function SHALL return its Promise as a `Value`. A shared-object constructor gets
its arguments as a JavaScript array and has no signature.

#### Scenario: Plain parameters and a plain result
- **GIVEN** `[JS] public double Add(double a, double b)`
- **WHEN** JavaScript calls it with two numbers
- **THEN** the call SHALL make no ABI call and create no value handle

#### Scenario: Null for a parameter with a default
- **GIVEN** `[JS] public string M(int a = 1)`
- **WHEN** JavaScript calls `m(null)`
- **THEN** the call SHALL fail with the error of the `int` codec
- **AND** `m(undefined)` and `m()` SHALL use the default

#### Scenario: More than eight parameters
- **GIVEN** an async function with 10 parameters of plain and other types
- **WHEN** JavaScript calls it with valid arguments, with a wrong type, and with a
  wrong count
- **THEN** the method SHALL get each argument, and the two failures SHALL reject
  the Promise

### Requirement: Disposing A Callback Ends Its Retention

`JavaScriptCallback.Dispose` SHALL release the JavaScript function and SHALL
remove the callback from the retained collection of its context, without waiting
for context teardown. It SHALL be safe on any thread, and while a call or an
await of the same callback is queued, running, or pending. The callback SHALL
check that it is not disposed and register the call in one atomic step. A
running call SHALL keep the function until it returns. A pending await SHALL
keep only the context entry, so a later context teardown still faults it. Queued
work that has not started SHALL keep neither. A second `Dispose` SHALL do
nothing. The context SHALL NOT keep storage for retained callbacks after its
teardown.

The check and the registration are one step because a `Dispose` between them
could free the native function handle that the call is about to read. Running
calls and pending awaits have separate counts. One count for both would keep the
function, with everything that it captures, alive until a thenable settles,
although no call needs it. Removing the entry in `Dispose` without a count was
rejected because teardown could then not fault a pending await of a disposed
callback. A pending await ends before the task of the author completes, so a
`Dispose` in the continuation of that task removes the entry at once. Queued
work holds nothing, so `Dispose` stops a call that has not started, and work that
the host drops needs no release path.

#### Scenario: Callback is disposed in each call
- **WHEN** JavaScript calls a `[JS]` method many times, and each call uses its
  `JavaScriptCallback` parameter and disposes it
- **THEN** the retained callback count SHALL equal its value before the calls

#### Scenario: Callback is disposed while its call runs
- **GIVEN** `InvokeAndAwaitAsync` or `InvokeAsync` was called without runtime
  access, and the call has started on the JavaScript thread
- **WHEN** another thread calls `Dispose`
- **THEN** the call SHALL complete with its result, and the function SHALL be
  released once, after the call returns

#### Scenario: Callback is disposed before its queued call starts
- **WHEN** authored code calls `Dispose` while an `InvokeAndAwaitAsync` or
  `InvokeAsync` call from another thread is still queued
- **THEN** the entry SHALL be gone from the context, and the JavaScript function
  SHALL NOT run
- **AND** the task SHALL fault with `ObjectDisposedException`

#### Scenario: Pending await ends after dispose
- **GIVEN** a disposed callback with one pending await
- **WHEN** the thenable settles
- **THEN** the task SHALL complete with that settlement, and the entry SHALL
  leave the context

### Requirement: Async Function Generation Returns Promises

Generated async function glue SHALL expose authored `[JS]` methods returning
`Task` or `Task<T>` as JavaScript functions that return Promises.
`Task<T>` result types SHALL use the same generated return-codec support as
synchronous return values.

Generated glue SHALL create the Promise before it calls the authored method, and
SHALL call the method inline on the JavaScript thread, before the JavaScript
call returns. When the Promise cannot be created, the authored method SHALL NOT
run, because JavaScript must not see a failure for work that continues.

#### Scenario: Promise creation fails
- **GIVEN** the first call of the global `Promise` constructor throws
- **WHEN** JavaScript calls a generated async function
- **THEN** the authored method SHALL NOT run
- **AND** each decoded leaf SHALL release exactly once
- **AND** the call SHALL return a Promise that rejects with the constructor
  error

#### Scenario: Synchronous part of an async method has runtime access
- **GIVEN** a host where `CanExecuteSync` is false
- **AND** an async method that calls a `JavaScriptCallback` with `Invoke` before
  its first `await`
- **WHEN** JavaScript calls the generated function
- **THEN** the callback SHALL run before the JavaScript call returns

#### Scenario: Task async function resolves undefined
- **GIVEN** a generated provider registers a module with an authored `[JS]`
  method returning `Task`
- **WHEN** JavaScript calls the generated function and the task completes
  successfully
- **THEN** the function SHALL return a JavaScript Promise
- **AND** the Promise SHALL resolve with JavaScript `undefined`

#### Scenario: Task of T async function resolves encoded value
- **GIVEN** a generated provider registers a module with an authored `[JS]`
  method returning `Task<T>`
- **AND** `T` has a supported generated return codec
- **WHEN** JavaScript calls the generated function and the task completes with a
  result
- **THEN** the function SHALL return a JavaScript Promise
- **AND** the Promise SHALL resolve with the result encoded through the
  generated codec for `T`

#### Scenario: Task of JavaScriptValue resolves encoded value
- **GIVEN** a generated provider registers a module with an authored `[JS]`
  method returning `Task<JavaScriptValue>`
- **WHEN** the task completes with a JavaScript value wrapper
- **THEN** ownership of the returned wrapper SHALL pass to generated glue
- **AND** the runtime factory SHALL encode a retained copy and then release
  the returned wrapper and the leaf-bearing arguments
- **AND** abandoning the result SHALL release them without encoding

#### Scenario: Unsupported Task of T result type is reported
- **GIVEN** an authored `[JS]` method returns `Task<T>`
- **AND** `T` does not have a supported generated return codec
- **WHEN** the generator analyzes the method
- **THEN** it SHALL report the same unsupported-return diagnostic shape used for
  unsupported synchronous return types

### Requirement: Async Function Arguments Are Captured Before Await

Generated async function glue SHALL decode JavaScript arguments before the
host-function callback returns and SHALL NOT capture scoped JavaScript argument
or `this` refs across asynchronous continuations.

#### Scenario: Async function receives supported arguments
- **GIVEN** a generated async function has supported authored parameters
- **WHEN** JavaScript calls the generated function
- **THEN** generated dispatch SHALL validate the argument count during the
  host-function callback
- **AND** decode each argument through the generated parameter codec during the
  host-function callback
- **AND** pass only decoded managed values into the authored async method

### Requirement: Trailing Nullable Parameters Are Optional

Generated functions SHALL check the JavaScript argument count before they
decode any argument. The check covers module sync functions, module async
functions, functions with a byte-span parameter, shared-object methods, and
shared-object constructors. The maximum count is the number of parameters. The
minimum count, the required count, is the number of parameters minus the
trailing run of parameters that have a C# default or a nullable type. A
nullable type is a reference type with `?` or `Nullable<T>`. A nullable
parameter before a required parameter is required.

When the required count equals the maximum, the check SHALL be an exact count
and the message SHALL read `<name> expects <n> arguments, got <count>.`
Otherwise the check SHALL be a range and the message SHALL read
`<name> expects between <min> and <max> arguments, got <count>.` A failing
sync call throws and a failing async call rejects its Promise. A constructor
message starts with `new <class>` instead of the function name.

When JavaScript omits a trailing nullable parameter that has no default, the
generated glue SHALL pass C# `null` without reading the missing argument.
Explicit `undefined` and explicit `null` keep decoding through the parameter's
codec. The JavaScript `length` of a module function, a shared-object method,
or a shared-object constructor SHALL be the required count.

Both upstream platforms let a trailing nullable parameter be left out of a
call, so a module written for them accepts the same calls. The required count is
computed at build time from the parameter types and defaults, so the glue needs
no reflection and no new ABI. A nullable parameter that comes before a required
one stays required, because JavaScript has no way to skip an argument in the
middle of a call.

#### Scenario: Trailing nullable arguments are omitted
- **GIVEN** a function `Describe(string first, string? second, int? third)`
- **WHEN** JavaScript calls it with one argument, with two, and with three
- **THEN** authored code SHALL receive `null` for each omitted parameter
- **AND** the function's `length` SHALL be `1`

#### Scenario: Required parameter cannot be omitted
- **GIVEN** the same function and a function `RequiredOnly(string first)`
- **WHEN** JavaScript calls `Describe()` and `RequiredOnly()`
- **THEN** the first call SHALL fail with `expects between 1 and 3 arguments,
  got 0.`
- **AND** the second call SHALL fail with `expects 1 arguments, got 0.`

#### Scenario: Extra arguments fail
- **GIVEN** the same function
- **WHEN** JavaScript calls it with four arguments
- **THEN** a sync call SHALL throw and an async call SHALL reject, with
  `expects between 1 and 3 arguments, got 4.`

#### Scenario: Nullable parameter before a required parameter stays required
- **GIVEN** a function `Run(string? first, string second)`
- **WHEN** JavaScript calls it with no argument and with one argument
- **THEN** both calls SHALL fail with `expects 2 arguments`
- **AND** the function's `length` SHALL be `2`
- **WHEN** JavaScript calls it with `undefined` or `null` and a string
- **THEN** authored code SHALL receive `null` for `first`

#### Scenario: Shared-object members use the same rule
- **GIVEN** a shared-object constructor and an async method that each end in
  nullable parameters
- **WHEN** JavaScript omits those parameters
- **THEN** the constructor and the method SHALL accept the call and pass `null`

#### Scenario: Constructor length is the required count
- **GIVEN** a shared-object constructor
  `OptionalBox(string first, string? second, int? third)`
- **WHEN** JavaScript reads `OptionalBox.length`
- **THEN** it SHALL be `1`

### Requirement: Coded Exceptions

`Expo.ModulesCore` SHALL expose a public, non-sealed
`CodedException : Exception` with constructors
`(string message, Exception? innerException = null)` and
`(string? code, string message, Exception? innerException = null)`, and a
virtual `string Code`. `Code` SHALL return a non-null explicit code as given,
and otherwise the code derived from `GetType().Name`: remove a generic arity
suffix, remove one trailing `Error` or `Exception`, insert `_` per the
`(.)([A-Z])` to `$1_$2` replacement, uppercase invariantly, and prefix `ERR_`.
Derivation SHALL run only when `Code` is read and SHALL NOT use reflection
beyond `GetType().Name`. `Message` SHALL NOT include the cause chain.

#### Scenario: Code is derived from the class name
- **GIVEN** `class InvalidPathException : CodedException` constructed with a
  message only
- **WHEN** `Code` is read
- **THEN** it SHALL be `ERR_INVALID_PATH`

#### Scenario: Derivation keeps upstream edge cases
- **GIVEN** coded exception types named `NotFoundError`, `HTTPException`,
  `PathException<T>`, a nested `Outer.InvalidPathException`, and
  `CodedException` itself
- **WHEN** `Code` is read on each
- **THEN** the codes SHALL be `ERR_NOT_FOUND`, `ERR_H_TT_P`, `ERR_PATH`,
  `ERR_INVALID_PATH`, and `ERR_CODED`

#### Scenario: Explicit code
- **GIVEN** `new CodedException("ERR_CUSTOM", "m")`
- **WHEN** `Code` is read
- **THEN** it SHALL be `ERR_CUSTOM`

#### Scenario: Null explicit code derives
- **GIVEN** a subclass passes a null code to the three-argument constructor
- **WHEN** `Code` is read
- **THEN** it SHALL be the derived code

#### Scenario: Same code under both loaders
- **GIVEN** the console showcase throws a coded exception
- **WHEN** it runs under the hostfxr loader and under the NativeAOT loader
- **THEN** JavaScript SHALL read the same `code` in both runs

### Requirement: Module Failures Become JavaScript Errors

Every JavaScript-callable function that `Expo.ModulesCore` creates SHALL convert
a managed exception through `GeneratedFunction.CreateJavaScriptError`. The
result SHALL be a JavaScript `Error`. Its `message` SHALL be the thrown
exception's `Message`, followed, for each exception in its `InnerException`
chain from the direct inner exception to the root, by `\n→ Caused by: ` and that
exception's `Message`. When the thrown exception is a `CodedException` or a
`JavaScriptException`, the `Error` SHALL have a string `code` property with its
`Code`, or no `code` property when that `Code` is null or empty. For any other
exception, `code` SHALL be `ERR_UNEXPECTED`. The published Expo modules wrap
such an error in `UnexpectedException`, which has this code on iOS and Android,
so a .NET module that stands in for one of them gives the same `code`. A
`JavaScriptException` keeps the JavaScript error as it was, so it gets no code
that the JavaScript code did not set. The converter SHALL NOT add
`JavaScriptStack`, the .NET type name, the stack trace, or the code of a cause
to the message, and SHALL NOT filter, shorten, or limit the chain. A module that
must keep data out of JavaScript SHALL keep it out of every exception in the
chain it throws.

#### Scenario: Sync member throws a coded exception
- **GIVEN** a sync module method, property getter, property setter,
  shared-object method, or shared-object constructor throws
  `InvalidPathException("bad path")`
- **WHEN** JavaScript calls it
- **THEN** JavaScript SHALL catch an `Error` with `e instanceof Error`,
  `e.code === 'ERR_INVALID_PATH'`, and `e.message === 'bad path'`

#### Scenario: JavaScript exception from a delegate reaches the JavaScript caller
- **GIVEN** a sync member that calls a `Func<int, int>` parameter and does not
  catch
- **WHEN** JavaScript passes `() => { throw new Error('nope') }`
- **THEN** JavaScript SHALL catch an `Error` with `e.message === 'nope'`
- **AND** `'code' in e` SHALL be `false`

#### Scenario: Rejection code reaches the JavaScript caller
- **GIVEN** an async member that awaits a `Func<Task>` parameter and does not
  catch
- **WHEN** the JavaScript function rejects with an `Error` whose `code` is
  `E_NOPE`
- **THEN** the Promise SHALL reject with an `Error` with `code === 'E_NOPE'` and
  the same `message`

#### Scenario: Plain exception has the unexpected code
- **GIVEN** a module member throws `InvalidOperationException("plain")`
- **WHEN** JavaScript calls it
- **THEN** `e.code` SHALL be `ERR_UNEXPECTED`
- **AND** `e.message` SHALL be `plain`

#### Scenario: Empty or overridden code
- **GIVEN** a coded exception whose `Code` returns an empty string, and another
  whose overridden `Code` and `Message` return `ERR_REPHRASED` and `rephrased`
- **WHEN** JavaScript calls members that throw them
- **THEN** the first `Error` SHALL have no `code` property
- **AND** the second SHALL have `code === 'ERR_REPHRASED'` and
  `message === 'rephrased'`

#### Scenario: Cause chain is appended
- **GIVEN** a member throws
  `new CodedException("outer", new IOException("inner"))`
- **WHEN** JavaScript calls it
- **THEN** `e.message` SHALL be `'outer\n→ Caused by: inner'`
- **AND** `e.code` SHALL be `ERR_CODED`

#### Scenario: Chain walks to the root through coded and plain causes
- **GIVEN** a member throws
  `new InvalidOperationException("outer", new InvalidPathException("middle", new IOException("root")))`
- **WHEN** JavaScript calls it
- **THEN** `e.message` SHALL be
  `'outer\n→ Caused by: middle\n→ Caused by: root'`
- **AND** `e.code` SHALL be `ERR_UNEXPECTED`, because the code of a cause is
  not used

#### Scenario: Overridden message keeps the chain
- **GIVEN** a coded exception whose overridden `Message` returns `rephrased` and
  whose inner exception has the message `inner`
- **WHEN** JavaScript calls a member that throws it
- **THEN** `e.message` SHALL be `'rephrased\n→ Caused by: inner'`

#### Scenario: Sync and async give the same error
- **GIVEN** the same exception type, message, and inner exception thrown from a
  sync member and from an async member's task
- **WHEN** JavaScript catches the throw and the rejection
- **THEN** both errors SHALL have equal `code` presence, `code`, and `message`,
  cause chain included

#### Scenario: Core functions follow the same contract
- **GIVEN** an `EventEmitterPrototype` function, a subscription `remove`
  function, or a shared-object `release` function throws
- **WHEN** JavaScript calls it
- **THEN** the function SHALL convert the exception through
  `GeneratedFunction.CreateJavaScriptError`
- **AND** JavaScript SHALL catch an `Error` whose message holds no .NET type
  name or stack trace

#### Scenario: Converter failure falls back
- **GIVEN** `CreateJavaScriptError` throws while converting a sync member
  failure
- **WHEN** control returns to native
- **THEN** JavaScript SHALL still catch an `Error`, built from the original
  exception's message result, which is its `ToString()` text and so holds the
  .NET type name and the stack trace

### Requirement: Async Function Failures Reject Promises

Generated async function glue SHALL reject the returned Promise for generated
dispatch failures, authored-method failures, faulted tasks, canceled tasks, and
result-encoding failures. Every rejection reason SHALL come from
`GeneratedFunction.CreateJavaScriptError`, so it follows "Module Failures Become
JavaScript Errors", cause chain included.

#### Scenario: Argument validation fails
- **GIVEN** JavaScript calls a generated async function with an unsupported
  argument count or value
- **WHEN** generated dispatch validates or decodes the arguments
- **THEN** the generated function SHALL return a JavaScript Promise
- **AND** the Promise SHALL reject with a JavaScript `Error` whose `code` is
  `ERR_UNEXPECTED`, unless the exception carries its own code
- **AND** the validation or codec failure SHALL NOT escape as a synchronous
  JavaScript throw

#### Scenario: Authored async method throws before returning a task
- **GIVEN** JavaScript calls a generated async function
- **WHEN** the authored method throws a `CodedException` before returning its
  task
- **THEN** the generated function SHALL return a JavaScript Promise
- **AND** the Promise SHALL reject with a JavaScript `Error` that carries the
  exception's `code` and its message with the cause chain

#### Scenario: Authored async task faults
- **GIVEN** JavaScript calls a generated async function
- **WHEN** the authored task faults after an `await` with a `CodedException`
- **THEN** the Promise SHALL reject with a JavaScript `Error` that carries the
  exception's `code` and its message with the cause chain

#### Scenario: Authored async task is canceled
- **GIVEN** JavaScript calls a generated async function
- **WHEN** the authored task is canceled
- **THEN** the Promise SHALL reject with a JavaScript `Error` whose `code` is
  `ERR_UNEXPECTED`, unless the exception carries its own code

#### Scenario: Result encoding fails
- **GIVEN** a generated async function's task completes
- **WHEN** encoding its result throws on the runtime path
- **THEN** the Promise SHALL reject with the converted `Error`

#### Scenario: Sync function does not use async promise dispatch
- **GIVEN** a generated provider registers a module with a non-`Task` `[JS]`
  method
- **WHEN** JavaScript calls the generated function
- **THEN** the function SHALL keep the existing synchronous direct-call behavior
- **AND** generated dispatch SHALL NOT wrap the result in a JavaScript Promise

### Requirement: Unsupported Signatures Are Build Diagnostics

Unsupported generated function signatures SHALL fail at build time with
actionable diagnostics. Unsupported shapes SHALL fail the consuming compilation
instead of silently skipping affected modules or emitting invalid generated C#.
Invalid property shapes SHALL use `EXPOJSI014`; unsupported readable property
types SHALL use `EXPOJSI015`; duplicate JavaScript names involving at least one
property SHALL use `EXPOJSI016`; and property use of a reserved observing-hook
name SHALL use `EXPOJSI017`. `[Constant]` on a property that is not exported as
a `[JS]` property, including a property without `[JS]` and an `[Event]`
property, SHALL use `EXPOJSI036`. `[Constant]` on a property that has a public
or internal ordinary setter SHALL use `EXPOJSI037`; a private or protected
setter SHALL NOT, because `[JS]` does not see it. `[Constant]` on a property
whose type holds a leaf, or is or contains a shared-object type, SHALL use
`EXPOJSI038`. These three IDs SHALL be the same on modules and on shared-object
classes. An invalid tuple SHALL report `EXPOJSI039` under
`### Requirement: Invalid Tuples Are Build Diagnostics`
(`modules-core-records-and-enums.md`) and the unsupported-type diagnostic of the
position. Method-only meanings SHALL remain stable:
`EXPOJSI004` covers unsupported or reserved method shapes, and `EXPOJSI005`
covers duplicate method names.

#### Scenario: Unsupported parameter type is used
- **GIVEN** a `[JS]` method has an unsupported parameter type
- **WHEN** the project is compiled
- **THEN** the generator SHALL report a diagnostic naming the unsupported type
- **AND** generated runtime glue SHALL NOT attempt dynamic invocation

#### Scenario: Unsupported callback codec type is used
- **GIVEN** a `[JS]` method has a `JavaScriptCallback` parameter whose argument
  or result type lacks an `Expo.ModulesCore` codec
- **WHEN** the project is compiled
- **THEN** the generator SHALL report a callback-specific diagnostic naming the
  unsupported callback type
- **AND** the message SHALL name `Action` and `Func` parameters as the plain
  form
- **AND** generated runtime glue SHALL NOT emit a dynamic callback fallback

#### Scenario: Unsupported return type is used
- **GIVEN** a `[JS]` method has an unsupported return type
- **WHEN** the project is compiled
- **THEN** the generator SHALL report a diagnostic naming the unsupported type
- **AND** generated runtime glue SHALL NOT attempt dynamic invocation

#### Scenario: Unsupported module constructor is used
- **GIVEN** a module cannot be constructed by a public or internal
  parameterless constructor
- **WHEN** the project is compiled
- **THEN** the generator SHALL report a diagnostic naming the exported module
- **AND** generated code SHALL NOT rely on runtime reflection to create the
  module

#### Scenario: Unsupported method shape is used
- **GIVEN** a `[JS]` method is static or generic
- **WHEN** the project is compiled
- **THEN** the generator SHALL report a diagnostic naming the method and
  unsupported shape
- **AND** generated source SHALL NOT emit a fallback dispatch path

#### Scenario: Unsupported property shape is used
- **GIVEN** a `[JS]` property is static, indexed, lacks a public or internal
  getter, is setter-only, or has an `init` accessor
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI014` naming the property and
  unsupported shape
- **AND** generated source SHALL NOT omit the member silently

#### Scenario: Unsupported property type is used
- **GIVEN** a readable `[JS]` property has no generated codec for its type
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI015` naming the property and type
- **AND** generated source SHALL NOT emit reflection or dynamic conversion

#### Scenario: Property export name collides
- **GIVEN** two properties, or one property and one method, resolve to the same
  JavaScript name
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI016` naming the module and
  duplicate JavaScript member name
- **AND** it SHALL NOT resolve the collision by declaration order

#### Scenario: Property uses a reserved observing-hook name
- **GIVEN** an event-capable module has a `[JS]` property that resolves to
  `startObserving` or `stopObserving`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI017` naming the property and
  reserved hook name
- **AND** it SHALL NOT generate the conflicting accessor

#### Scenario: Duplicate exported names are used
- **GIVEN** two generated modules have the same exported module name, or two
  generated functions in one module have the same exported JavaScript name
- **WHEN** the project is compiled
- **THEN** the generator SHALL report a diagnostic naming the duplicate export
- **AND** duplicate names SHALL NOT be resolved by source order

#### Scenario: Decode-only codec is used where a value is encoded
- **GIVEN** a `[JS]` method returns `JavaScriptCallback<...>` directly, as a
  `Task` result, or from a span function
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI002` naming the method and type,
  or `EXPOJSI023` on a shared-object class
- **AND** generated source SHALL NOT call a missing `Encode` method

#### Scenario: Static helper codec is used as a generic codec argument
- **GIVEN** a list element, dictionary value, tuple element, `Nullable<T>` inner
  type, callback result, or callback-argument tuple element is a
  `JavaScriptCallback` or a type that holds one, a nullable-reference inner
  type holds a `JavaScriptCallback` inside a list, dictionary, or record, or
  the annotated type is `JavaScriptValue?`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report the using member's unsupported-type
  diagnostic: `EXPOJSI001`, `EXPOJSI002`, `EXPOJSI008`, `EXPOJSI015`, or
  `EXPOJSI023`
- **AND** generated source SHALL NOT pass a static codec class as a type
  argument
- **AND** a type that holds a leaf is not in this scenario in any of these
  positions
- **AND** a list element or dictionary value that contains a callback delegate,
  in a parameter, return, async result or property type, SHALL instead report
  `EXPOJSI041`, as defined in `### Requirement: Delegate Shapes And Positions
  Are Build Diagnostics` (`modules-core-callbacks.md`)
- **AND** `List<T>` SHALL keep its unsupported-type diagnostic whatever its
  element is

#### Scenario: Record field holds a callback
- **GIVEN** a generated record has a `JavaScriptCallback` field, or a field
  whose codec the generic-argument rule rejects
- **WHEN** a `[JS]` method parameter, return, async result, or shared-object
  constructor parameter uses the record
- **THEN** the generator SHALL report `EXPOJSI007` naming the record and field
- **AND** the using member SHALL report its unsupported-type diagnostic
- **AND** a record field whose type contains a callback delegate SHALL report
  `EXPOJSI007` with the reason `uses delegate type '<type>', which is supported
  only as a method or constructor parameter`, and the using member SHALL report
  its unsupported-type diagnostic, as for a `JavaScriptCallback` field
- **AND** a `[JS]` property whose type contains a callback SHALL keep
  reporting only `EXPOJSI015`
- **AND** a record with a concrete shared-object field SHALL be accepted

#### Scenario: Async method returns a byte span
- **GIVEN** an async `[JS]` method returns `Task<Span<byte>>` or
  `Task<ReadOnlySpan<byte>>`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI002` naming the method and type
- **AND** the generator SHALL NOT fail or drop its other output

#### Scenario: Constant without `[JS]`
- **GIVEN** a module declares `[Constant] public int Count => 1;` without
  `[JS]`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI036` naming the property
- **AND** generated source SHALL NOT export the property

#### Scenario: Constant on an event property
- **GIVEN** an `[Event]` property also has `[Constant]`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI036` naming the property

#### Scenario: Constant with a public or internal setter
- **GIVEN** a `[JS] [Constant]` property has a `set` that is public or
  internal
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI037` naming the property
- **AND** the same SHALL hold on a shared-object class

#### Scenario: Constant with a private setter
- **GIVEN** a `[JS] [Constant]` property has a `private set`
- **WHEN** the project is compiled
- **THEN** the generator SHALL accept it and SHALL emit a cached constant

#### Scenario: Constant of a leaf-bearing type
- **GIVEN** a `[JS] [Constant]` property returns `ArrayBuffer`, `Uint8Array`,
  `JavaScriptValue`, `JavaScriptObject`, or a list, record, tuple, or union that
  holds one
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI038` naming the property and
  type
- **AND** a `byte[]`, a `Memory<byte>`, and a `string` SHALL NOT report it

#### Scenario: Constant of a shared-object type
- **GIVEN** a `[JS] [Constant]` property whose type is a concrete shared
  object, or a list, dictionary, nullable, record, or tuple that contains one
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI038` naming the property and
  type

#### Scenario: A valid constant emits no reflection
- **GIVEN** a valid `[JS] [Constant]` property
- **WHEN** the generator emits its getter
- **THEN** the source SHALL call `GeneratedProperty.CacheConstant` after the
  codec `Encode`
- **AND** it SHALL NOT contain a reflection, dynamic invocation, or
  leaf-release call for the property
- **AND** the generated text of a getter without `[Constant]` SHALL NOT change

### Requirement: Diagnostic Type Names Keep Nullable Annotations

A generator diagnostic that names an unsupported type SHALL print the type as
the author wrote it, with the `?` of each nullable reference type, at the top
level and inside type arguments. A type and its nullable form can differ in
support: `JavaScriptValue` is a supported parameter type and `JavaScriptValue?`
is not. A message that drops the `?` names a type that the generator accepts,
so the author cannot see what to change.

#### Scenario: Nullable form is the unsupported one
- **GIVEN** a module declares `[JS] public int Take(JavaScriptValue? value)`
- **WHEN** the generator runs
- **THEN** `EXPOJSI001` SHALL name the type `global::Expo.JSI.JavaScriptValue?`

#### Scenario: Nullable type argument
- **GIVEN** a module declares a parameter of an unsupported generic type with a
  nullable reference type argument, such as `List<string?>`
- **WHEN** the generator runs
- **THEN** the diagnostic SHALL name
  `global::System.Collections.Generic.List<string?>`

#### Scenario: Dynamic and untyped collections stay unsupported
- **GIVEN** `[JS]` methods with a `dynamic` parameter, an `object[]` parameter
  and a `List<object?>` return
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI001` for each parameter and
  `EXPOJSI002` for the return
- **AND** it SHALL NOT select `FreeFormValueCodec` for them

### Requirement: Generated Bindings Avoid Hot-Path Reflection

Generated v2 runtime bindings SHALL avoid runtime hot-path reflection and
dynamic invocation. In every spec, "dynamic conversion" means a conversion that
is selected at run time by reflection or by the `dynamic` keyword. This
definition applies to the scenarios "Unsupported property type is used" in this
spec, "Typed event payload is unsupported" and "Unsupported payload is
diagnosed" in `modules-core-events.md`, and "Constructor parameter has no codec"
in `modules-core-shared-objects.md`. A codec that the generator resolves at
build time, and that switches on the JavaScript value kind or on the runtime
type with type patterns to build .NET or JavaScript values, is neither dynamic
conversion nor dynamic invocation. The free-form codecs are such codecs, like a
generated `[Union]` codec: generated glue calls them with a static call, and the
authored method receives a typed `object?` argument through a direct call.
`object?[]` is forbidden as the argument container of a call; an
`IReadOnlyList<object?>` free-form value is data, not that container.

#### Scenario: Module provider invokes a method
- **GIVEN** generated provider code handles a JavaScript call
- **WHEN** it invokes the authored module method
- **THEN** it SHALL NOT use `Assembly.GetTypes`, `MethodInfo.Invoke`,
  `Delegate.DynamicInvoke`, `object?[]` as the normal argument container, or
  JSON serialization for ordinary JSI values

#### Scenario: Free-form parameter keeps the direct call path
- **GIVEN** a `[JS]` method `Foo(object? value)`
- **WHEN** the generator emits its glue
- **THEN** the glue SHALL decode the argument with
  `NullableReferenceCodec<object, FreeFormValueCodec>` and SHALL call `Foo`
  directly
- **AND** the generated text and the free-form codec source SHALL contain no
  `MethodInfo`, `DynamicInvoke`, `Activator`, `MakeGenericType`, `Type.GetType`,
  `object?[]`, or JSON serializer

### Requirement: Generated Parameter Defaults Render Every Constant

The generator SHALL render each C# parameter default that a parameter type it
accepts can hold as a C# expression that compiles in generated glue and gives
the same constant. This SHALL apply to module method parameters, shared-object
constructor and method parameters, and record fields. It SHALL cover `null`,
`bool`, `string`, the ten numeric primitives (including `NaN`, the infinities
and negative zero for `float` and `double`), enum values (including a nullable
enum, a `[Flags]` combination and a value that names no member) as a cast of the
underlying constant, and `default(T)` for a non-nullable value type, including
a byte span, whose default is `default` or `new()`. The generator SHALL NOT
throw for a default value, SHALL NOT emit `null` for a non-nullable value type,
and its output SHALL NOT depend on the culture or runtime that hosts the
compiler.

#### Scenario: Enum parameter default
- **GIVEN** a module declares `[JS] public string Pick(Mode mode = Mode.Fast)`
  and a shared object declares `[JS] public Picker(Mode mode = Mode.Fast)`
- **WHEN** the project is compiled and JavaScript calls `pick()` and
  `new Picker()`
- **THEN** the generator SHALL report no diagnostic and SHALL NOT fail
- **AND** authored code SHALL receive `Mode.Fast`

#### Scenario: Value-type default
- **GIVEN** a module declares `[JS] public string Wait(TimeSpan delay = default)`
- **WHEN** JavaScript calls `wait()`
- **THEN** generated glue SHALL compile and authored code SHALL receive
  `TimeSpan.Zero`

#### Scenario: Small integer default
- **GIVEN** a module declares `[JS] public int Small(byte value = 5)`
- **WHEN** JavaScript calls `small()`
- **THEN** generated glue SHALL compile and authored code SHALL receive `5`

#### Scenario: Non-finite and negative-zero defaults
- **GIVEN** a module declares `[JS] public double Edge(int which, double nan =
  double.NaN, double low = double.NegativeInfinity, double zero = -0.0)` that
  returns the chosen parameter
- **WHEN** JavaScript calls `edge(0)`, `edge(1)` and `edge(2)`
- **THEN** JavaScript SHALL receive `NaN`, `-Infinity` and a value for which
  `Object.is(value, -0)` is true
