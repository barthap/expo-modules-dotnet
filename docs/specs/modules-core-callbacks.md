# Modules Core Callbacks

## Purpose

Define JavaScript functions as `Action` and `Func` parameters of generated
module and shared-object members: the generated delegate codecs, the thread
that runs a call, how a `Task` delegate awaits a returned thenable, and the
build diagnostics for delegate shapes and positions. `JavaScriptCallback`
parameters and the other generated function rules are in
`modules-core-functions.md`; the nullable form is in
`modules-core-nullable-and-collection-codecs.md`.

## Requirements

### Requirement: Delegate Parameters Wrap JavaScript Functions

A parameter of a generated module method, sync or async, and of a
shared-object `[JS]` constructor or method SHALL accept `Action`,
`Action<T1..T8>`, `Func<R>`, `Func<T1..T8, R>`, `Func<Task>`,
`Func<T1..T8, Task>`, `Func<Task<R>>` and `Func<T1..T8, Task<R>>`. The
generator SHALL emit one static delegate codec for each distinct delegate type.
Its `Decode` SHALL decode the function through `JavaScriptCallbackCodec<...>`
and SHALL return a typed lambda that passes its parameters to the callback as a
`ValueTuple`. The descriptor SHALL be `StaticHelper`, `DecodeOnly` and
`ContextRetained`. Parameter types and the result type SHALL use the generated
codecs that `JavaScriptCallback` type arguments use, and MAY hold leaves and
shared objects at any depth. `Action<...>` and `Func<..., Task>` SHALL ignore
the JavaScript result through `IgnoredResultCodec`, whose `Decode` overloads
return `default` without reading the value and whose `Encode` returns
JavaScript `undefined`. The generated code SHALL NOT use reflection,
`Delegate.DynamicInvoke`, `object?[]` or JSON. The generator SHALL read the
delegate family and arity from a typed model, not from type-name text. Each
decoded delegate SHALL add one context-retained callback, which the context
releases at teardown. Generated glue SHALL NOT release or dispose a delegate at
invocation end.

A delegate reuses `JavaScriptCallbackCodec` and adds no runtime types.
Hand-written generic helpers for every family, arity and nullable form (72
classes) were rejected because of their size and the rule against parallel codec
machinery in the generator. The limit of 8 parameters is the limit of
`ValueTupleCodec` and of the Android implementation. The limit of 16 that
`Action` and `Func` have was rejected because it needs eight more
`ValueTupleCodec` types for no known caller. `IgnoredResultCodec` is a codec for
`ValueTuple` so that no second callback class without a result duplicates the
invoke, dispose and retention code. The generator selects it only inside a
delegate codec, because a bare `ValueTuple` is a tuple value.

A delegate has no early release. It stays retained until context teardown, and
the author cannot dispose it. A method that JavaScript calls in a loop with a
delegate adds one retained entry per call; use `JavaScriptCallback` and
`Dispose` for such a method, because `Dispose` removes the retained entry. A
finalizer or weak sweep is forbidden, so releasing a delegate when it is
collected was rejected.

#### Scenario: Delegate returns the JavaScript result

- **GIVEN** `int Transform(int value, Func<int, int> transform)` that returns
  `transform(value)`
- **WHEN** JavaScript calls `transform(20, (x) => x * 2 + 2)`
- **THEN** the call SHALL return `42`

#### Scenario: Delegate encodes a record argument

- **GIVEN** `string Describe(Options options, Func<Options, string> format)`
  where `Options` is a record with `Label` and `Count`
- **WHEN** JavaScript calls `describe({ label: 'a', count: 2 }, (o) => o.label +
  o.count)`
- **THEN** the call SHALL return `'a2'`

#### Scenario: Action ignores the JavaScript result

- **GIVEN** a method that calls an `Action<string>` parameter
- **WHEN** the JavaScript function returns `5`, an object, or a promise
- **THEN** the delegate SHALL return normally
- **AND** it SHALL NOT decode or await the result

#### Scenario: Stored delegate is called after the method returns

- **GIVEN** `Store(Action<string> onEvent)` keeps the delegate and `Fire(string
  value)` calls it
- **WHEN** JavaScript calls `store(fn)` and later `fire('x')`
- **THEN** `fn` SHALL receive `'x'`

#### Scenario: Delegate has eight parameters

- **GIVEN** a method with a `Func<int, int, int, int, int, int, int, int, int>`
  parameter
- **WHEN** authored code calls it with eight values
- **THEN** JavaScript SHALL receive the eight values in order
- **AND** authored code SHALL receive the decoded result

#### Scenario: Delegate has no parameters

- **GIVEN** `Action`, `Func<int>`, `Func<Task>` and `Func<Task<int>>` parameters
- **WHEN** authored code calls them
- **THEN** JavaScript SHALL receive zero arguments

#### Scenario: Each decoded delegate is one retained callback

- **GIVEN** a context with a known retained callback count
- **WHEN** JavaScript passes a function to a delegate parameter three times
- **THEN** the count SHALL rise by three
- **AND** it SHALL be zero after context teardown
- **AND** each JavaScript function SHALL be released exactly once

#### Scenario: Required delegate rejects a non-function

- **GIVEN** a required `Func<int, int>` parameter
- **WHEN** JavaScript passes `null`, `undefined` or `5`
- **THEN** the call SHALL throw a catchable JavaScript error
- **AND** authored code SHALL NOT run
- **AND** the retained callback count SHALL NOT change

#### Scenario: Delegate is called after context teardown

- **GIVEN** authored code holds an `Action<string>` and a `Func<int, Task<int>>`
  from a context that was torn down
- **WHEN** it calls them
- **THEN** the `Action` SHALL throw `InvalidOperationException`
- **AND** the `Func` SHALL return a task faulted with
  `InvalidOperationException`
- **AND** neither SHALL touch released native state

#### Scenario: Shared-object members take delegates

- **GIVEN** a shared-object `[JS]` constructor and method with a delegate
  parameter
- **WHEN** JavaScript passes a function
- **THEN** they SHALL behave as the module positions

#### Scenario: Event properties are not delegate parameters

- **GIVEN** a module with `[Event] public partial Func<string, Task> OnStatus {
  get; }` and a `[JS]` method with a `Func<string, Task>` parameter
- **WHEN** the generator runs
- **THEN** the event SHALL keep its event behavior and its diagnostics
- **AND** the parameter SHALL be a JavaScript callback delegate

### Requirement: Delegate Calls Follow The Calling Thread

A sync delegate (`Action<...>`, `Func<..., R>`) SHALL call the JavaScript
function inline when the caller has runtime access. Without runtime access it
SHALL block through `JavaScriptRuntime.Execute` when `CanExecuteSync` is true,
and SHALL throw `NotSupportedException` when it is false. A `Task` delegate
(`Func<..., Task>`, `Func<..., Task<R>>`) SHALL call the function inline when
the caller has runtime access and SHALL schedule the call through
`ExecuteAsync` otherwise. A `Task` delegate SHALL NOT block the caller and SHALL
NOT throw: every failure SHALL fault the returned task. When the callback or the
context is already disposed, or an inline call fails or returns a value that is
not a thenable, the returned task SHALL already be complete or faulted. Every
other completion SHALL run continuations asynchronously.

A C# delegate can always throw, so a sync delegate blocks off the JavaScript
thread, as both upstream platforms do for a closure that can throw. A `Task`
delegate runs inline under runtime access, as the upstream iOS and Android
implementations do, and as typed events do. Always scheduling the call was
rejected because it does not remove the deadlock it would make uniform: a sync
method that blocks on the task deadlocks in both designs. A detached `Action`
that reports errors to an error sink was rejected because it needs a new sink
and hides failures from the caller; a fire-and-forget call is a
`Func<..., Task>` whose task is discarded, and a discarded faulted task reports
nothing. A sync
`[JS]` method that blocks on a `Task` delegate (`.Result`, `.Wait()`) deadlocks
when the JavaScript function returns a promise, and a sync delegate called from
a thread that the JavaScript thread waits for deadlocks.

#### Scenario: Sync delegate runs inline under runtime access

- **GIVEN** a sync `[JS]` method that calls a `Func<int, int>` parameter
- **WHEN** JavaScript calls the method on a host where `CanExecuteSync` is false
- **THEN** the delegate SHALL return the JavaScript result

#### Scenario: Sync delegate blocks off the JavaScript thread

- **GIVEN** an async `[JS]` method that calls an `Action<string>` parameter from
  a thread-pool thread
- **WHEN** `CanExecuteSync` is true
- **THEN** the JavaScript function SHALL have run when the delegate returns

#### Scenario: Sync delegate fails off the JavaScript thread without sync execution

- **GIVEN** the same method
- **WHEN** `CanExecuteSync` is false
- **THEN** the delegate SHALL throw `NotSupportedException`
- **AND** the JavaScript function SHALL NOT run

#### Scenario: Task delegate runs inline under runtime access

- **GIVEN** a sync `[JS]` method that calls a `Func<int, Task<int>>` parameter
  and does not wait for the task
- **WHEN** JavaScript passes `(x) => { seen = x; return x; }`
- **THEN** `seen` SHALL be set before the method returns
- **AND** the returned task SHALL already be complete

#### Scenario: Task delegate schedules off the JavaScript thread

- **GIVEN** an async `[JS]` method that calls a `Func<int, Task<int>>` parameter
  from a thread-pool thread
- **WHEN** `CanExecuteSync` is true or false
- **THEN** the delegate SHALL return without blocking
- **AND** the task SHALL complete with the decoded result after the runtime runs
  the call

#### Scenario: Queued call is released before it runs

- **GIVEN** a `Task` delegate called off the JavaScript thread
- **WHEN** the runtime is torn down before the queued call runs
- **THEN** the task SHALL fault with an `InvalidOperationException` or a
  subclass of it, which is `ObjectDisposedException` on this path
- **AND** the JavaScript function SHALL NOT run

### Requirement: Task Delegates Await Returned Thenables

`JavaScriptCallback<TArgs, TResult>.InvokeAndAwaitAsync` and the `Task`
delegates built on it SHALL pass the JavaScript result to
`JavaScriptRuntime.AwaitAsync`. The task SHALL complete with the decoded result
when the result is not a thenable. When the result is a thenable, the task SHALL
complete when the thenable settles: with the decoded fulfilment value, or
faulted with a `JavaScriptException` for a rejection. The fulfilment value SHALL
be decoded on the JavaScript thread, from an owned clone that
`InvokeAndAwaitAsync` retains from the scoped value and disposes after the
decode. `Func<..., Task>` SHALL ignore the fulfilment value. Context teardown
SHALL fault a pending task with `InvalidOperationException` at once, through a
teardown cancellation token that `DisposeFromRuntimeContext` cancels as its
first step, also for a callback that was disposed explicitly, before it marks
the callback disposed. A settlement after that SHALL NOT be read: a fulfilment
SHALL NOT be decoded, and a rejection SHALL NOT build a `JavaScriptException`.
The fulfil function SHALL check the callback's teardown state before it
decodes, and SHALL fault the task with `InvalidOperationException` when it is
set. Every context teardown sets that state first, also for a callback that was
disposed explicitly. Explicit `Dispose` of a `JavaScriptCallback` SHALL NOT fault a
pending await; a later context teardown SHALL. `JavaScriptCallback.Invoke` and
`InvokeAsync` SHALL NOT await a returned thenable.

The teardown token exists because a pending settlement has to fail when its
context closes, as it does on Android. Waiting until the thenable settles was
rejected: after teardown with a live runtime a module's `await` could wait for
the life of the runtime, and a settlement that arrives later would decode
against a context that is gone. The token is cancelled first, before the
`disposed` check, because that method returns early for a callback that was
disposed explicitly. The result is a thenable, and not only an `instanceof
Promise`, because JavaScript `await` and the iOS implementation use that rule. A
`Task<R>` result that is an object with a callable `then` is therefore awaited,
not decoded.

#### Scenario: Async JavaScript function resolves

- **GIVEN** `async Task<int> AwaitCallback(Func<int, Task<int>> fetch)` that
  returns `await fetch(20) + 1`
- **WHEN** JavaScript calls `awaitCallback(async (x) => x * 2)`
- **THEN** the Promise SHALL resolve with `41`

#### Scenario: Sync JavaScript function completes a Task delegate

- **GIVEN** the same method
- **WHEN** JavaScript passes `(x) => x * 2`
- **THEN** the Promise SHALL resolve with `41`

#### Scenario: Rejection faults the task

- **GIVEN** the same method
- **WHEN** JavaScript passes `async () => { const e = new Error('nope'); e.code
  = 'E_NOPE'; throw e; }`
- **THEN** the task SHALL fault with a `JavaScriptException` whose `Message` is
  `nope`, whose `Code` is `E_NOPE` and whose `JavaScriptStack` is not null
- **AND** when the method does not catch it, the Promise SHALL reject with an
  `Error` whose `message` is `nope` and whose `code` is `E_NOPE`

#### Scenario: Synchronous throw faults the task

- **GIVEN** the same method
- **WHEN** JavaScript passes `() => { throw new Error('nope') }`
- **THEN** the delegate SHALL return a faulted task and SHALL NOT throw
- **AND** the exception SHALL be a `JavaScriptException` whose `Message` is
  `nope`

#### Scenario: Non-Task result is ignored for a Task delegate without a result

- **GIVEN** a `Func<string, Task>` parameter
- **WHEN** the JavaScript function returns `5`, or a promise that resolves with
  `5`
- **THEN** the task SHALL complete without a decode

#### Scenario: Thenable that is not a Promise is awaited

- **GIVEN** a `Func<Task<int>>` parameter
- **WHEN** the JavaScript function returns `{ then(resolve) { resolve(7) } }`
- **THEN** the task SHALL complete with `7`

#### Scenario: Then getter throws

- **GIVEN** a `Func<Task<int>>` parameter
- **WHEN** the JavaScript function returns `{ get then() { throw new Error('bad
  then') } }`
- **THEN** the task SHALL fault with a `JavaScriptException` whose `Message` is
  `bad then`

#### Scenario: Context teardown faults a pending task

- **GIVEN** a `Func<Task<int>>` delegate whose JavaScript function returned a
  promise that has not settled
- **WHEN** the context is torn down and the runtime stays alive
- **THEN** the task SHALL fault with `InvalidOperationException` before the
  promise settles
- **AND** when JavaScript later resolves the promise, the result codec SHALL NOT
  run
- **AND** when JavaScript later rejects it instead, the task SHALL keep its
  `InvalidOperationException`

#### Scenario: Explicit dispose keeps a pending await

- **GIVEN** a hand-written `JavaScriptCallback<int>` parameter whose
  `InvokeAndAwaitAsync` task is pending on a promise
- **WHEN** authored code calls `Dispose` and JavaScript then resolves the
  promise with `3`
- **THEN** the task SHALL complete with `3`

#### Scenario: Context teardown faults a pending await after explicit dispose

- **GIVEN** the same callback with a pending `InvokeAndAwaitAsync` task, and
  authored code has called `Dispose`
- **WHEN** the context is torn down before the promise settles
- **THEN** the task SHALL fault with `InvalidOperationException`
- **AND** a later resolve SHALL NOT run the result codec

### Requirement: Delegate Shapes And Positions Are Build Diagnostics

The generator SHALL report `EXPOJSI040` for a delegate parameter whose type is
not a supported shape, with the reason in the message: a delegate type that is
not `System.Action` or `System.Func`; more than 8 parameters; a parameter or
result that is a delegate or a `JavaScriptCallback`; a `ValueTask` or
`ValueTask<R>` result; a nullable `Task` result; or a parameter or result type
without a codec. A type contains a delegate when it is a delegate type, or an
`IReadOnlyList<T>`, `Dictionary<string, T>` or `IReadOnlyDictionary<string, T>`,
non-null or nullable, whose `T` contains a delegate. The generator SHALL report
`EXPOJSI041` for a return type, an async result type or a `[JS]` property type
that contains a delegate, and for a parameter type that contains a delegate and
is not itself a delegate, on module members and on shared-object members.
`List<T>` SHALL keep the existing unsupported-type diagnostic whatever its
element is. A record field or a union case payload that contains a delegate, and
a typed event payload that contains a delegate at any depth, SHALL report the
diagnostic that owns that position, with a reason that names the delegate, and
the using member SHALL report its unsupported-type diagnostic as for a
callback. A tuple element whose type contains a delegate SHALL report
`EXPOJSI039` with the reason `element '<name>' uses delegate type '<type>',
which is supported only as a method or constructor parameter`, where `<name>`
is the element name, or `Item<n>` for an unlabeled tuple, and the using member
SHALL report its unsupported-type diagnostic. The generator SHALL NOT emit a
member that has one of these diagnostics. `JavaScriptCallback` SHALL keep its
current diagnostics in every position.

The messages are:

- `EXPOJSI040`: `Callback parameter '{0}' on '{1}' uses unsupported delegate
  type '{2}': {3}`.
- `EXPOJSI041`: `'{0}' uses delegate type '{1}' as {2}. A JavaScript callback
  delegate is supported only as the type of a method or constructor parameter,
  optionally nullable.` The position is `a return type`, `an async result type`,
  `a property type`, or `a type argument of parameter '<name>'`.
- `EXPOJSI008` names `Action` and `Func` parameters as the plain form of a
  callback.

The reasons of `EXPOJSI040` are checked from the symbol before any codec
resolves, in this order: delegate kind, arity, nested callbacks, `ValueTask`,
nullable `Task`. A record field reports `uses delegate type '<type>', which is
supported only as a method or constructor parameter`, a union case reports `its
payload type '<type>' contains a delegate, which is supported only as a method
or constructor parameter`, and an event payload reports `it contains a
delegate, which is decode-only`. The type names print with their nullable
annotations, as in `### Requirement: Diagnostic Type Names Keep Nullable
Annotations` (`modules-core-functions.md`).

The fixed texts of `EXPOJSI001`, `EXPOJSI002` and `EXPOJSI015` cannot say why a
delegate is rejected, so reusing them was rejected. Both upstream platforms
reject a callback inside a composite, and a tuple is a value like a record, so a
tuple gets the record-field rule. The walk does not enter records, unions,
tuples or `List<T>`, and does not enter `Nullable<T>`, because a delegate is a
reference type. `[Event]` properties are not `[JS]` properties: `Func<Task>` and
`Func<T, Task>` stay the event shapes.

#### Scenario: Custom delegate type

- **GIVEN** `delegate int Transform(int value)` and a `[JS]` method with a
  `Transform` parameter
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI040` with a reason that names `System.Action`
  and `System.Func`

#### Scenario: Nine parameters

- **GIVEN** a `Func` parameter with nine parameters and a result
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI040` with the parameter count and the limit
  of 8

#### Scenario: Delegate takes or returns a callback

- **GIVEN** parameters of type `Action<Action>`, `Func<Func<int>>` and
  `Func<JavaScriptCallback<int>, int>`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI040` for each

#### Scenario: ValueTask result

- **GIVEN** a `Func<int, ValueTask<int>>` parameter
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI040` with a reason that says to use `Task`

#### Scenario: Delegate argument has no codec

- **GIVEN** a `Func<System.IO.Stream, int>` parameter
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI040` with a reason that names
  `System.IO.Stream`

#### Scenario: Delegate in a return or a property

- **GIVEN** a `[JS]` method that returns `Func<int>`, an async method that
  returns `Task<Action>`, a `[JS]` property of type `Action`, and a
  shared-object method that returns `Action`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI041` for each, with the position in the
  message
- **AND** it SHALL NOT report `EXPOJSI002`, `EXPOJSI015` or `EXPOJSI023` for
  them

#### Scenario: Delegate nested in a parameter type

- **GIVEN** parameters of type `IReadOnlyList<Func<int>>`, `Dictionary<string,
  Action>`, `IReadOnlyDictionary<string, Action>` and `IReadOnlyList<Action>?`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI041` for each

#### Scenario: List of delegates keeps the list diagnostic

- **GIVEN** a parameter of type `List<Action>`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI001`
- **AND** it SHALL NOT report `EXPOJSI041`

#### Scenario: Delegate in a record, a union or an event payload

- **GIVEN** a record with an `Action` field, a union case with a `Func<int>`
  payload, a module `[Event]` property of type `Func<Action, Task>`, and a
  shared-object `[Event]` property of the same type
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI007`, `EXPOJSI030`, `EXPOJSI019` and
  `EXPOJSI027`, each with the delegate reason above

#### Scenario: Delegate in a tuple element

- **GIVEN** parameters of type `(int, Action)` and `(int Count, Func<int> Make)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` with the reason `element 'Item2' uses
  delegate type 'global::System.Action', which is supported only as a method or
  constructor parameter`, and the reason `element 'Make' uses delegate type
  'global::System.Func<int>', which is supported only as a method or constructor
  parameter`
- **AND** each parameter SHALL report `EXPOJSI001`
