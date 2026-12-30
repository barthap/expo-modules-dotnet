# Runtime And ABI

## Purpose

Define the native C ABI boundary that lets C# work with JavaScript values
without observing C++ JSI layouts. The ABI lives in
`packages/expo-modules-dotnet/native/include/expo_jsi.h`.

## Requirements

### Requirement: Opaque Handle Boundary

The system SHALL expose JavaScript runtime, value, and promise capability
concepts to C# only as opaque handles. A host function call MAY pass a boolean, a
number, or a string as plain data, as `### Requirement: Host Function Calls Pass
Slots` defines.

#### Scenario: C# receives native handles
- **GIVEN** a native host has a valid `expo_jsi_api` table and runtime handle
- **WHEN** managed code calls `JavaScriptRuntime.FromNative`
- **THEN** managed code validates the table and wraps the runtime without
  taking ownership of the runtime handle

#### Scenario: Raw JSI layouts stay native
- **GIVEN** C# code needs to create, read, retain, or release a JavaScript value
- **WHEN** the operation crosses the bridge
- **THEN** it SHALL call an `expo_jsi_api` function pointer, or read a slot of the
  current host function call, instead of reading a `facebook::jsi::*` layout

### Requirement: ABI Carries Only Host Knowledge

The ABI SHALL carry only what the managed runtime cannot determine by itself:
host identity, host-supplied policy, and host-owned handles. An operation on a
host-owned handle that only the host can perform counts as host-owned handle
surface, and it MAY take arguments that managed code computes. Capabilities
that portable .NET can implement from inputs it already holds SHALL stay in
managed code.

The point of a C#/.NET bridge is that module logic is written in .NET, using
.NET. Growing the ABI for work the base class library already does inverts that
and leaves a C++ project wearing a C# coat.

`object_set_native_state` and `object_set_external_memory_pressure` each take a
host-owned object handle and a value that managed code computes. Only the host
JavaScript runtime can attach native state to an object or change the
collector's accounting for it, so neither has a managed alternative. A reading
of this rule that requires every ABI value to be host knowledge would exclude
both.

The signature, the slots, and the result of a host function call are host-owned
handle surface. An argument is a host-owned value, and only the host can read it
from the JavaScript runtime or make a JavaScript value from a result. A slot
carries a copy of a primitive value in place of its handle. The signature says
which copies the host makes. The release function of a string result returns
memory of managed code to managed code, because only the host knows when it has
copied the text.

The entries for the fields of a record are host-owned handle surface too. Only
the host can read or set a property of its object, and a property name
(`jsi::PropNameID`) is a host-owned value that belongs to one runtime. So the
host keeps the names, and managed code gives the text of each name once. The kind
and the range of a field say which copies the host makes, as in the signature of
a host function. They are the types that managed code already declares, so the
host does not learn a managed type or a rounding rule.

#### Scenario: A capability exists in portable .NET
- **GIVEN** a module needs filesystem I/O, HTTP, hashing, culture, or time
- **WHEN** the capability is designed
- **THEN** it SHALL use .NET APIs in managed code
- **AND** it SHALL NOT add ABI surface

#### Scenario: A value depends on the host
- **GIVEN** a value depends on app identity, app packaging, host policy, or a
  host-owned handle
- **WHEN** managed code needs it
- **THEN** the host SHALL supply it across the ABI
- **AND** managed code SHALL NOT reconstruct it from platform-specific APIs or
  environment heuristics

#### Scenario: A plan proposes new ABI surface
- **GIVEN** a plan or delta spec adds a field, a parameter, or a function to the
  ABI
- **WHEN** it is reviewed
- **THEN** it SHALL name which of the three host-knowledge categories each new
  value or operation falls into and why portable .NET cannot answer it or
  perform it
- **AND** a proposal that cannot pass that test is a STOP condition rather than a
  judgment call

#### Scenario: An operation acts on a host-owned handle
- **GIVEN** managed code must change state that only the host JavaScript runtime
  owns for a host-owned handle, such as the collector's accounting for a
  JavaScript object
- **WHEN** an ABI function is proposed for it
- **THEN** the function SHALL count as host-owned handle surface (ABI-category
  three)
- **AND** its other arguments MAY be values that managed code computes
- **AND** the proposal SHALL still state why portable .NET cannot do the
  operation

#### Scenario: A host needs to override a value it already supplies
- **GIVEN** a host such as a scoped or embedding host must redirect a
  host-supplied value
- **WHEN** the value is resolved
- **THEN** the ABI SHALL let the host supply the final value
- **AND** managed code SHALL NOT compose it from parts in a way that removes the
  host's ability to override it

### Requirement: Value Handle Model

The ABI SHALL use `expo_jsi_value_handle` for ordinary JavaScript values,
objects, arrays, and functions. Promise capability ownership SHALL remain
separate as `expo_jsi_promise_handle`.

An owned value handle that holds a number, boolean, `null`, or `undefined`
holds no runtime pointer and needs no teardown tracking. An owned value handle
that holds an object, string, symbol, or bigint SHALL be tracked by its runtime
state from creation until release, sweep, or abandonment.

#### Scenario: Object and array operations use value handles
- **GIVEN** managed code has an owned object or array wrapper
- **WHEN** it gets/sets a property or array element
- **THEN** native receives an `expo_jsi_value_handle` and validates the expected
  JavaScript shape

#### Scenario: Promise settlement uses capability handle
- **GIVEN** managed code creates a promise capability
- **WHEN** it resolves or rejects the promise
- **THEN** native receives an `expo_jsi_promise_handle` plus an
  `expo_jsi_value_handle` settlement value

### Requirement: Value Kind ABI Classifies Every JSI Value

`expo_jsi_value_kind` SHALL have one value for each of: undefined, null,
boolean, number, string, object, function, `ArrayBuffer`, symbol and BigInt.
`get_value_kind` SHALL return `EXPO_JSI_VALUE_SYMBOL` for a symbol and
`EXPO_JSI_VALUE_BIGINT` for a BigInt. It SHALL NOT report any value that is not
`undefined` as `EXPO_JSI_VALUE_UNDEFINED`. A value it cannot classify SHALL be
an error through the error out-parameter. `create_primitive_value` SHALL keep
rejecting the symbol and BigInt kinds. The ABI SHALL add no function to read a
symbol or a BigInt.

The kind is the classification of a host-owned value handle, which native JSI
reads directly. A managed probe through `Object.prototype.toString` was
rejected: it costs a JavaScript call for each value that reads as `undefined`,
and it leaves `IsNullish` true for a symbol, so every nullable codec would keep
decoding a symbol as `null`.

#### Scenario: A symbol and a BigInt have their own kinds
- **GIVEN** JavaScript evaluates `Symbol("s")` and `10n`
- **WHEN** managed code reads the kind of each value handle
- **THEN** the kinds SHALL be symbol and BigInt
- **AND** neither value SHALL be nullish

### Requirement: Function Call ABI

The ABI SHALL expose JavaScript function invocation through opaque handles.
Managed code SHALL NOT observe `facebook::jsi::Function`, `jsi::Value`, or
`jsi::Object` layouts when calling JavaScript functions.

#### Scenario: Function is called with undefined this
- **GIVEN** managed code owns a JavaScript function value handle
- **WHEN** it calls the ABI function-call entry with zero or more value handles
- **THEN** native SHALL call the underlying JSI function with JavaScript
  `undefined` as `this`
- **AND** return the JavaScript result as an owned value handle

#### Scenario: Function is called with explicit this
- **GIVEN** managed code owns a JavaScript function value handle
- **AND** managed code owns an object value handle to use as `this`
- **WHEN** it calls the ABI function-call-with-this entry
- **THEN** native SHALL call the underlying JSI function with that object as
  `this`
- **AND** return the JavaScript result as an owned value handle

#### Scenario: Function is called as constructor
- **GIVEN** managed code owns a JavaScript function value handle
- **WHEN** it calls the ABI constructor-call entry with zero or more value
  handles
- **THEN** native SHALL call the underlying JSI function as a constructor
- **AND** return the constructed JavaScript object as an owned value handle

### Requirement: JavaScript Class And Prototype ABI

The ABI SHALL expose reusable JavaScript class, subclass,
object-with-prototype, and constructor-call primitives through opaque handles.
These primitives SHALL support module event objects and future shared object
hierarchies without exposing raw JSI layouts to managed code. The ABI SHALL NOT
install Expo ModulesCore-specific classes or own module event listener state.

#### Scenario: Object is created with a prototype
- **GIVEN** managed code owns a JavaScript object wrapper to use as a prototype
- **WHEN** it creates an object with that prototype
- **THEN** native SHALL return an owned object handle whose `[[Prototype]]` is
  the supplied prototype
- **AND** inherited properties SHALL be visible through normal JavaScript
  lookup

#### Scenario: Class constructor is created
- **GIVEN** managed code needs a JavaScript constructor function with a named
  prototype
- **WHEN** it asks the ABI to create a class
- **THEN** native SHALL return an owned function handle that can be used with
  JavaScript `new`
- **AND** instances SHALL inherit from that function's `prototype`

#### Scenario: Subclass constructor is created
- **GIVEN** managed code owns a JavaScript function wrapper to use as a
  superclass
- **WHEN** it asks the ABI to create a class with that superclass
- **THEN** native SHALL return an owned function handle that can be used with
  JavaScript `new`
- **AND** the subclass prototype SHALL inherit from the superclass prototype
- **AND** the subclass constructor SHALL inherit from the superclass
  constructor
- **AND** constructed instances SHALL satisfy `instanceof` checks for both the
  subclass and superclass

#### Scenario: Expo-specific classes stay above the ABI
- **GIVEN** `Expo.ModulesCore` needs `EventEmitter`, `NativeModule`, shared
  object, or future Expo-specific class hierarchies
- **WHEN** it initializes those classes
- **THEN** it SHALL compose them from generic ABI class and prototype
  primitives
- **AND** native `Expo.JSI` code SHALL NOT know `_expoDotnet`, event listener
  names, module objects, observing hooks, or Expo ModulesCore listener state

#### Scenario: JavaScript values are compared by strict equality
- **GIVEN** managed code owns two JavaScript value wrappers
- **WHEN** it asks the ABI to compare them
- **THEN** native SHALL compare the underlying values with JavaScript strict
  equality
- **AND** the operation SHALL NOT expose raw `jsi::Value` layout to managed
  code

### Requirement: HostObject ABI Boundary

The ABI SHALL expose a generic HostObject creation primitive using opaque
runtime and value handles. C++ owns the `facebook::jsi::HostObject`
implementation and JSI mechanics; managed code owns property callback logic.
The ABI SHALL NOT expose raw `jsi::Runtime`, `jsi::Value`, `jsi::Object`, or
`jsi::PropNameID` layouts to C#.

#### Scenario: HostObject gets a string property
- **GIVEN** managed code creates a HostObject with a getter callback
- **WHEN** JavaScript reads a string property on the object
- **THEN** native SHALL call the managed getter through the ABI
- **AND** the getter result SHALL be returned to JavaScript as the property
  value through an owned value handle
- **AND** C# SHALL observe the property name as a managed string

#### Scenario: HostObject setter receives a scoped value
- **GIVEN** managed code creates a HostObject with a setter callback
- **WHEN** JavaScript assigns a property on the object
- **THEN** native SHALL call the managed setter through the ABI
- **AND** managed code SHALL receive the assigned value as an invocation-scoped
  ref
- **AND** managed code SHALL retain an owned copy before storing that value
  beyond the setter callback

#### Scenario: HostObject property names are enumerated
- **GIVEN** managed code creates a HostObject with a property-name callback
- **WHEN** JavaScript enumerates the object's own property names
- **THEN** native SHALL call the managed property-name callback through the ABI
- **AND** native SHALL release the callback-owned property-name buffer exactly
  once after copying the names

#### Scenario: HostObject callback throws
- **GIVEN** a managed HostObject getter, setter, or property-name callback
  throws
- **WHEN** native receives the callback result
- **THEN** native SHALL surface the failure to JavaScript as a catchable
  `Error`
- **AND** no C++ or managed exception SHALL cross an unmanaged boundary
- **AND** callback-owned error buffers SHALL be released exactly once

#### Scenario: HostObject callback context is released
- **GIVEN** a HostObject is destroyed by JavaScript garbage collection or
  runtime teardown
- **WHEN** native releases the managed callback context
- **THEN** cleanup SHALL NOT touch JSI handles
- **AND** cleanup SHALL NOT throw across the unmanaged boundary
- **AND** cleanup SHALL tolerate the owning runtime context already being
  disposed

### Requirement: ABI Results Are Structured

The ABI SHALL report fallible operations through explicit result structs or
error structs. C++ exceptions and managed exceptions SHALL NOT cross unmanaged
frames.

#### Scenario: Value creation fails
- **GIVEN** native cannot create a requested JavaScript value
- **WHEN** an ABI create function returns
- **THEN** it SHALL return `ok = 0` with `expo_jsi_error` populated

#### Scenario: Native error message is consumed after another ABI call
- **GIVEN** a native ABI function returns a nonzero `expo_jsi_error`
- **WHEN** another ABI call is made before managed code reads the first error
  message
- **THEN** the first error message SHALL remain valid until managed code copies
  and releases it

#### Scenario: Managed code consumes a native error
- **GIVEN** managed code receives a nonzero `expo_jsi_error`
- **WHEN** it converts the error into a managed exception or message
- **THEN** it SHALL copy the UTF-8 message
- **AND** it SHALL invoke the native release callback exactly once when present

#### Scenario: Native code consumes a managed host-function error
- **GIVEN** a managed host function fails and reports an `expo_jsi_error`
  whose message is `message_len` bytes and not NUL-terminated
- **WHEN** native converts the error into a JavaScript error
- **THEN** it SHALL copy exactly `message_len` bytes of the message
- **AND** it SHALL NOT read the message as a NUL-terminated string

#### Scenario: Success error result is returned
- **GIVEN** an ABI operation succeeds
- **WHEN** native returns an `expo_jsi_error`
- **THEN** the error SHALL have code zero and no release callback

#### Scenario: Primitive value creation uses a generic slot
- **GIVEN** managed code needs a primitive number, boolean, null, or undefined
  value
- **WHEN** it calls the primitive value creation ABI entry
- **THEN** native SHALL receive the JavaScript value kind ordinal plus an
  8-byte payload
- **AND** null and undefined SHALL ignore the payload
- **AND** number SHALL interpret the payload as double bits
- **AND** boolean SHALL interpret a non-zero payload as true
- **AND** legacy number and boolean create functions SHALL remain in the ABI as
  deprecated compatibility entries

#### Scenario: Boolean read fails
- **GIVEN** a boolean ABI function returns `0`
- **WHEN** the caller needs to distinguish false from failure
- **THEN** it SHALL inspect the structured error out-parameter

### Requirement: Host Function Calls Pass Slots

`create_host_function` SHALL be the only entry that creates a host function, and
`expo_jsi_host_function_callback_fn` SHALL be the only form of its callback. An
argument and a result are each one `expo_jsi_slot`: a tag and a payload. The tags
are `UNDEFINED`, `NULL`, `BOOL`, `NUMBER`, `STRING`, and `VALUE`. A `STRING`
payload is UTF-8 bytes with a length. A `VALUE` payload is a value handle.

The signature is optional. It has one byte for each parameter: the tag `BOOL`,
`NUMBER`, `STRING`, or `VALUE`, plus the flags
`EXPO_JSI_PARAM_ACCEPTS_UNDEFINED` and `EXPO_JSI_PARAM_ACCEPTS_NULL`. The bridge
SHALL copy the signature. It SHALL reject a signature with a missing array or
with an unknown tag.

With a signature:

- The bridge SHALL pass at most one slot for each declared parameter.
- An argument of the declared kind SHALL arrive in the plain slot of that kind.
- `undefined` and `null` SHALL arrive as `UNDEFINED` and `NULL` only when the
  parameter has the flag for them.
- Each other argument SHALL arrive as `VALUE`. The bridge SHALL make no type
  error and SHALL check no range, so managed code has the only implementation of
  the errors.

Without a signature, each argument that JavaScript passed SHALL arrive as
`VALUE`.

`argument_count` SHALL be the number of arguments that JavaScript passed. The
bridge SHALL NOT check it. To fill the slots, the bridge SHALL run no JavaScript.
The slots, the handles in them, and the string bytes SHALL stay valid until the
callback returns. The number of arguments SHALL have no limit in the bridge.
A call with up to 8 slots SHALL need no heap memory for the slots and the handles.

The callback returns a status. With `EXPO_JSI_HOST_FUNCTION_RETURN`, the slot of
the result is the return value, and its tag alone says its kind. The bridge SHALL
call the release function of a `STRING` result exactly once, with each status and
also when the bridge throws. A result without a meaning, such as an unknown tag
or a `VALUE` without a handle, SHALL become a JavaScript `Error`.

Reason to keep next to the requirement: with one handle for each argument and one
ABI entry for each read, the reads of two numbers and the result needed 7 ABI
calls. The flags are two and not one, because `null` for a parameter with a
default that is not nullable is an error, and managed code needs the value to
make that error.

#### Scenario: A call with plain arguments and a plain result
- **GIVEN** a host function with the signature `NUMBER`, `NUMBER`
- **WHEN** JavaScript passes two numbers and the callback returns a number
- **THEN** the call SHALL make no ABI entry call and create no value handle for an
  argument or for the result

#### Scenario: An argument has another type
- **GIVEN** a parameter with the kind `NUMBER` and no flags
- **WHEN** JavaScript passes a string, `undefined`, or `null`
- **THEN** the slot SHALL be a `VALUE` with a borrowed handle

#### Scenario: More arguments than parameters
- **GIVEN** a signature with two parameters
- **WHEN** JavaScript passes 20 arguments
- **THEN** the callback SHALL get 2 slots and the argument count 20

#### Scenario: Many arguments without a signature
- **GIVEN** a host function without a signature
- **WHEN** JavaScript passes 200 arguments
- **THEN** the callback SHALL get 200 `VALUE` slots

### Requirement: Record Fields Cross In One Entry

`schema_register` SHALL copy the names and the kinds of the fields of a record,
and give an id that is not 0. It needs no runtime. The id SHALL be valid until the
process ends, for each runtime of this bridge. Two registrations SHALL NOT get the
same id, also with equal fields. A kind is one of the tags `BOOL`, `NUMBER`,
`STRING`, and `VALUE`, plus the two flags of a signature byte. A `NUMBER` field can
have an `expo_jsi_number_range`, which has a number when
`min <= trunc(number) < end`. So `NaN` is in no range. The bridge SHALL reject
another kind, a range for another kind, and a name that is null or not valid
UTF-8.

`object_read_fields` SHALL read the properties of a schema from a given field to
the last one, in their order, into `expo_jsi_slot`s:

- A value of the kind of its field SHALL arrive in the plain slot of that kind.
- `undefined` and `null` SHALL arrive as `UNDEFINED` and `NULL` only when the field
  has the flag for them.
- A string is a plain value only when its UTF-8 bytes fit into the rest of the text
  buffer of the caller, which all strings of one entry share. The bridge SHALL
  copy the bytes there.
- After each other value the entry SHALL stop. The value is an owned `VALUE`
  handle. A number outside of the range of its field, and a string that does not
  fit, are such values.
- When the runtime ended during a read, the entry SHALL stop too, and SHALL give
  also a plain value as a `VALUE`. Its check in managed code then fails.

So one entry gives at most one handle, in its last slot, and managed code checks
that value before the next property is read. The bridge SHALL make no type error.

`object_write_fields` SHALL set the properties of the slots in their order, on a
new object or on the object of the caller. It SHALL stop when the runtime ended
during a set. The caller SHALL keep the handles and the bytes of the strings until
the entry returns. The bridge SHALL make each string directly before it sets it.

Both entries need a callback of the runtime on the stack of the thread. They SHALL
do nothing and give the status `EXPO_JSI_FIELDS_UNAVAILABLE`:

- without such a callback;
- after the end of the runtime;
- for a read of a value that is not an object;
- for a read from the first field of a function or an `ArrayBuffer`, which do not
  have the value kind `Object`.

`UNAVAILABLE` is a normal status and not an error. Managed code SHALL then use the
entries for one property, for the rest of the record, and these entries report
what is wrong. It SHALL do the same when the bridge rejects a schema.

A failed entry SHALL give no handle. An exception of a getter or a setter SHALL
have the code `EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION`.

**Implementation note**: `JavaScriptRecordSchema` keeps the id. When two threads
register one schema at the same time, both use the id that was stored first. The
other failures have the code of the entry for one property: 52 and 53 for a read,
25 and 26 for a set, 43 and 44 for a string, 16 for the new object. The codes 198,
199, and 200 are a null output, a wrong range of fields, and an invalid slot.

**Limit**: a process has one bridge library, because a schema keeps one id for all
API tables.

#### Scenario: A record of numbers
- **GIVEN** a schema with four `NUMBER` fields and an object with four numbers
- **WHEN** managed code reads the object inside a host function
- **THEN** one entry SHALL give all numbers and create no value handle

#### Scenario: A field has another type
- **GIVEN** a schema with three `NUMBER` fields and an object whose second property
  is a string
- **WHEN** managed code reads the object
- **THEN** the entry SHALL give the number and a handle of the string
- **AND** the third property SHALL NOT be read

#### Scenario: A number is outside of its range
- **GIVEN** a field with the range from `0` to `256`
- **WHEN** the property is `-0.5` or `255.9`
- **THEN** it SHALL arrive in a plain slot
- **AND** `-1`, `256`, and `NaN` SHALL arrive as a `VALUE`, which ends the read

#### Scenario: A string does not fit
- **GIVEN** a schema with three `STRING` fields and an object whose second string is
  longer than the text buffer
- **WHEN** managed code reads the object
- **THEN** the first entry SHALL give the first text and a handle of the second
  string
- **AND** the next entry SHALL read the third string, with the whole buffer

#### Scenario: No callback runs
- **GIVEN** code that has access to the runtime on the JavaScript thread, and no
  callback that started it
- **WHEN** it reads a record
- **THEN** the entry SHALL do nothing, and managed code SHALL read each property with
  its own entry

#### Scenario: A getter ends the runtime
- **GIVEN** a schema with two fields and an object whose first getter ends the
  runtime
- **WHEN** managed code reads the object
- **THEN** the second getter SHALL NOT run
- **AND** the read SHALL fail with "Runtime connector is invalid."

### Requirement: Number Arrays Cross In One Entry

`array_read_numbers` SHALL read the elements of an array from a given index, in
their order, into a buffer of `double`s of the caller. It SHALL stop after the first
element that is not a number in the given `expo_jsi_number_range`, or not a number
when there is no range. It gives this element as an owned handle, so managed code
checks it before the next element is read. When the runtime ended during a read, the
entry SHALL stop too, and SHALL give also a number as a handle. Its check in managed
code then fails. The bridge SHALL make no type error for an element.

`array_create_from_numbers` SHALL make an array of the given numbers and give its
owned handle. An index setter of `Array.prototype` or `Object.prototype` SHALL run
once for its element, in the order of the elements, with the value of the element.
The array SHALL have its full length also when such a setter leaves its element out.
When a setter ended the runtime, the handle is null and the status is
`EXPO_JSI_FIELDS_OK`. No element after the current part is then set.

The entry adds the elements with `Array.prototype.push` of the engine, in parts of 64
elements, because one engine call for 64 elements is much faster than 64 calls. This
has one accepted difference from an assignment to each index of an array that already
has its length: a setter can see another `length`. When a setter changes the length or
ends the runtime, the outcome is not specified, but it SHALL be safe.

Both entries are host-owned handle surface: only the engine can read or make a
JavaScript array. They need a callback of the runtime on the stack of the thread. They
SHALL do nothing and give the status `EXPO_JSI_FIELDS_UNAVAILABLE` without such a
callback, after the end of the runtime, and for a read of a value that is not an
object. Managed code SHALL then use the entries for one element.

`JavaScriptNumberReader` reads with the first entry. It SHALL accept only a
`JavaScriptFieldKind` that permits numbers and nothing else.
`JavaScriptRuntime.CreateNumberArray` uses the second entry. Without it, it SHALL set
one element after the other.

A failed entry SHALL give no handle. An exception of a getter or a setter SHALL have
the code `EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION`.

**Implementation note**: the JSI of React Native 0.81 has no `jsi::Array::push`. The
bridge then sets each index of an array that has its length. The other failures have the
codes of the entries for one element: 80 and 81 for a read, 63 and 64 for the new array,
85 and 86 for a set. The codes 201 and 202 are a null output and a wrong range of
elements.

#### Scenario: An array of numbers
- **GIVEN** an array of 100 numbers
- **WHEN** managed code reads it inside a host function
- **THEN** one entry SHALL give all numbers and create no value handle

#### Scenario: An element is not a number
- **GIVEN** the array `[1, 'x', 3]`
- **WHEN** managed code reads it
- **THEN** the entry SHALL give one number and a handle of the string
- **AND** the element at index 2 SHALL NOT be read

#### Scenario: An element is outside of the range
- **GIVEN** a read with the range from `0` to `256`
- **WHEN** an element is `-1`, `256`, or `NaN`
- **THEN** the entry SHALL give a handle of it and read no later element
- **AND** `-0.5` and `255.9` SHALL arrive in the buffer

#### Scenario: A prototype has an index setter
- **GIVEN** a setter for index 64 on `Array.prototype`
- **WHEN** managed code makes an array of 100 numbers
- **THEN** the setter SHALL run once, with the element of index 64
- **AND** the array SHALL have the length 100

#### Scenario: No callback runs
- **GIVEN** no callback of the runtime on the stack of the thread
- **WHEN** managed code calls one of the entries
- **THEN** the entry SHALL do nothing and give `EXPO_JSI_FIELDS_UNAVAILABLE`

### Requirement: Host-Function Results Can Carry A Thrown Value

A host-function callback (`expo_jsi_host_function_callback_fn`) that returns
`EXPO_JSI_HOST_FUNCTION_THROW_VALUE` with an owned handle in a `VALUE` slot SHALL
mean "throw this value". `EXPO_JSI_HOST_FUNCTION_THROW_ERROR` SHALL mean "throw a
new `Error` with the message of the result". This category
is host-owned handles: only native code can raise a JavaScript exception,
because managed exceptions SHALL NOT cross unmanaged frames. The ABI SHALL NOT
carry an error code string; codes and messages are module logic and travel
inside the value. HostObject callback results SHALL keep their message meaning.
A change to this meaning SHALL increase `kApiVersion` and
`ExpoJsiApi.ExpectedVersion` together.

#### Scenario: Native throws a managed-built value
- **GIVEN** a host-function callback returns
  `EXPO_JSI_HOST_FUNCTION_THROW_VALUE` with an owned value handle
- **WHEN** native handles the result
- **THEN** it SHALL throw `jsi::JSError` built from that value, so JavaScript
  catches the same value
- **AND** it SHALL delete the value handle exactly once
- **AND** it SHALL invoke the error release callback when one is present

#### Scenario: Native throws from a message
- **GIVEN** a host-function callback returns
  `EXPO_JSI_HOST_FUNCTION_THROW_ERROR`, or `EXPO_JSI_HOST_FUNCTION_THROW_VALUE`
  without an owned value handle
- **WHEN** native handles the result
- **THEN** it SHALL throw a new JavaScript `Error` from the length-delimited
  message

#### Scenario: HostObject getter returns a value with a failure
- **GIVEN** a HostObject getter returns `ok = 0` with a non-null value handle
- **WHEN** native handles the result
- **THEN** it SHALL delete the value handle and throw from the message

### Requirement: Callback Results Own Their Value Handle

A `VALUE` result of a host-function callback and a result of a HostObject getter
SHALL carry an owned value handle. The bridge SHALL move the JSI value out of that handle into
JavaScript and SHALL free the handle. It SHALL NOT copy the value, because a copy
leaves a second reference in the handle, and the bridge must abandon that one
when the connector became invalid during the call.

When a teardown took the value during the call, the result SHALL be `undefined`.

The bridge owns borrowed handles, such as the `this` handle and the argument
handles. A result with a borrowed handle SHALL count as a result without a value,
and the bridge SHALL NOT delete that handle.

#### Scenario: A callback returns a borrowed handle
- **GIVEN** a callback result carries the `this` handle or an argument handle,
  with a success status or a failure status
- **WHEN** native handles the result
- **THEN** JavaScript SHALL get an `Error` with the message of the result, or with
  the fallback message when the result has none
- **AND** the borrowed handle SHALL stay usable until its call returns

#### Scenario: The connector becomes invalid before the result returns
- **GIVEN** a callback created its result and the connector became invalid after
  that, while the runtime state is still active
- **WHEN** the callback returns the result
- **THEN** JavaScript SHALL get the value
- **AND** the counter of abandoned owned values SHALL NOT change

#### Scenario: The runtime ends before the result returns
- **GIVEN** a callback created an object or string result
- **WHEN** the runtime is prepared for invalidation before the callback returns
- **THEN** JavaScript SHALL get `undefined`

### Requirement: UTF-8 String Contract

The ABI SHALL represent strings as UTF-8 pointer plus byte length and SHALL
provide a release callback for owned native string buffers.
Native SHALL validate managed-provided string, property-name, and host-function-name
byte spans as strict UTF-8 before constructing `jsi::String` or `jsi::PropNameID`
values. One case is different: native SHALL NOT validate a `STRING` slot, which is
the result of a host function or a field for `object_write_fields`. Managed code
SHALL encode that text strictly, so invalid UTF-16 is an exception before native
gets the slot.

These strings are on the path of each call that returns text, and the encoder of
.NET already makes the check. A second check in native would find nothing.

#### Scenario: Managed code reads a JavaScript string
- **GIVEN** native returns `expo_jsi_string_result`
- **WHEN** managed code converts it to a C# `string`
- **THEN** managed code copies the UTF-8 bytes and releases the native buffer
  through the provided callback

#### Scenario: Managed code supplies invalid UTF-8

- **GIVEN** managed code supplies invalid UTF-8 bytes for a JavaScript string,
  property name, or host-function name
- **WHEN** native receives the bytes through the ABI or a HostObject callback
- **THEN** native SHALL reject them before constructing the corresponding JSI
  string or property-name value

#### Scenario: A host function returns invalid UTF-16
- **GIVEN** a callback returns a C# string with a lone surrogate
- **WHEN** managed code writes the result
- **THEN** the call SHALL throw, and JavaScript SHALL NOT get a changed or shorter
  text

### Requirement: ABI Version And Size Validation

The managed interop layer SHALL validate the native API table before using it.
The host-context struct on the runtime-context create ABI SHALL check `size`
before `version` or payload fields and require exact version equality. It SHALL
accept compatible appended fields by using `size` to read only complete known
fields. The native API table retains its own validation policy.

#### Scenario: Runtime is created from native handles
- **GIVEN** an API table pointer is passed into managed code
- **WHEN** `JavaScriptRuntime.FromNative` runs
- **THEN** it SHALL reject null handles and validate the native API table before
  returning a runtime wrapper

#### Scenario: API versions differ
- **GIVEN** native `kApiVersion` and managed `ExpoJsiApi.ExpectedVersion`
  disagree
- **WHEN** managed code validates the API table
- **THEN** managed code SHALL reject the table before calling ABI functions
- **AND** the rejection message SHALL include both versions as
  `native=X managed=Y`

### Requirement: Loader Choice Preserves ABI Shape

The Hermes console app and desktop React Native macOS/Windows example apps MAY
load managed module logic through HostFXR or a NativeAOT shared library, but
the loader choice SHALL NOT change the C ABI shape passed into managed code.

#### Scenario: NativeAOT example app runs against the same ABI
- **GIVEN** the Hermes console app is built with `EXPO_JSI_DOTNET_LOADER=nativeaot`
- **WHEN** native code resolves the NativeAOT managed exports and invokes the
  app
- **THEN** managed code SHALL receive the same `expo_jsi_api` table and opaque
  runtime handle shape used by the HostFXR path

#### Scenario: Mobile NativeAOT entry point runs against React Native Hermes
- **GIVEN** a React Native Hermes runtime is exposed to the native connector
- **WHEN** native code invokes a NativeAOT module registration export
- **THEN** managed code SHALL receive only the `expo_jsi_api` table pointer and
  opaque runtime handle needed for registration
- **AND** the registration path SHALL NOT depend on HostFXR, runtime assembly
  scanning, JSON, or hot-path reflection

#### Scenario: Desktop HostFXR entry point runs against React Native macOS Hermes
- **GIVEN** `apps/demo-app` stages `ExpoDotnetHost.dll`,
  `ExpoDotnetHost.runtimeconfig.json`, `ExpoDotnetHost.deps.json`, managed bridge
  assemblies, module assemblies such as `ExampleModule.dll`, and
  `libnethost.dylib` into the macOS app bundle
- **WHEN** the macOS adapter selects the `hostfxr` loader
- **THEN** native code SHALL initialize HostFXR from the staged runtime config
- **AND** resolve the `[UnmanagedCallersOnly]` registration method using
  `UNMANAGEDCALLERSONLY_METHOD`
- **AND** call the resolved entry point with the same `expo_jsi_api` table and
  opaque runtime handle shape used by NativeAOT

#### Scenario: Desktop HostFXR entry point runs against React Native Windows Hermes
- **GIVEN** `apps/demo-app` stages `ExpoDotnetHost.dll`,
  `ExpoDotnetHost.runtimeconfig.json`, `ExpoDotnetHost.deps.json`, managed bridge
  assemblies, module assemblies such as `ExampleModule.dll`, and
  `nethost.dll` into the Windows app `Managed` directory
- **WHEN** the Windows adapter selects the `hostfxr` loader
- **THEN** native code SHALL initialize HostFXR from the staged runtime config
- **AND** resolve the `[UnmanagedCallersOnly]` registration method using
  `UNMANAGEDCALLERSONLY_METHOD`
- **AND** call the resolved entry point with the same `expo_jsi_api` table and
  opaque runtime handle shape used by macOS

#### Scenario: ArrayBuffer support follows the selected JSI declaration
- **GIVEN** a native target selects a `jsi::ArrayBuffer` declaration that
  provides `detached(jsi::Runtime&)` and `tryGetMutableBuffer(jsi::Runtime&)`
- **WHEN** the common JSI bridge compiles
- **THEN** it SHALL use those APIs for detachment validation and MutableBuffer
  access
- **AND** it SHALL not use a React Native version macro to select that behavior

#### Scenario: Older JSI declarations omit ArrayBuffer extensions
- **GIVEN** a native target selects a `jsi::ArrayBuffer` declaration without
  `detached(jsi::Runtime&)` or `tryGetMutableBuffer(jsi::Runtime&)`
- **WHEN** the common JSI bridge compiles
- **THEN** it SHALL compile without referring to the missing member
- **AND** MutableBuffer discovery SHALL report no backing MutableBuffer
- **AND** detachment probing SHALL treat the buffer as not introspectable

#### Scenario: Windows `ReactNativeDir` comes from expo-desktop prebuild
- **GIVEN** a Windows app lists `expo-modules-dotnet` as an Expo config plugin
- **WHEN** `expo-desktop prebuild --platform windows` runs
- **THEN** the plugin's `windows` mod SHALL write
  `.expo/dotnet/windows/ExpoDotnetReactNativeDir.props` from Node resolution
  of `react-native` at the app root
- **AND** the app-root `Directory.Build.props` SHALL import that file
- **AND** the adapter project SHALL keep
  `Condition="'$(ReactNativeDir)' == ''"`, so a value that a host supplies wins
- **AND** the adapter project SHALL NOT derive `ReactNativeDir` from its own
  package directory or from a directory walk

#### Scenario: Windows host without `windows` mods
- **GIVEN** a Windows app that is not generated by expo-desktop prebuild
- **WHEN** the adapter project builds
- **THEN** the app SHALL supply `ReactNativeDir` itself
- **AND** standard Expo prebuild and the RNW CLI SHALL NOT be documented as
  hosts that run the plugin's `windows` mods

#### Scenario: Windows bridge proves a build-host-provided core-header path
- **GIVEN** a Windows build host supplies `ReactNativeDir` before the adapter
  project evaluates
- **WHEN** the adapter compiles for either HostFXR or NativeAOT
- **THEN** it SHALL compile a dedicated `ReactNativeVersion.h` translation
  unit through `$(ReactNativeDir)\\ReactCommon`
- **AND** that translation unit SHALL use a React Native version macro only as
  a compile-time assertion with no runtime behavior
- **AND** imported RNW property sheets SHALL continue to provide the JSI and
  CallInvoker include paths used by the adapter

#### Scenario: Windows core-header resolution does not change ArrayBuffer selection
- **GIVEN** the Windows adapter compiles its app-scoped header proof
- **WHEN** the shared JSI bridge selects ArrayBuffer behavior
- **THEN** `ArrayBufferCapabilities.h` and `ExpoJsiBridge.cpp` SHALL continue
  to use selected-JSI C++20 capability checks
- **AND** neither file SHALL include `ReactNativeVersion.h`, use
  `REACT_NATIVE_VERSION_*`, or introduce a preprocessor version gate
- **AND** `EXPO_JSI_NO_MUTABLE_BUFFER_BACKED_ARRAY_BUFFER` in
  `ArrayBufferCreation.h` SHALL name a missing host capability, not a version,
  and only the Windows adapter project SHALL set it

#### Scenario: Desktop NativeAOT entry point uses the same registration ABI
- **GIVEN** `apps/demo-app` selects the `nativeaot` loader and stages a
  platform `ExpoDotnetHost` native library
- **WHEN** the macOS adapter registers modules
- **THEN** native code SHALL resolve the app-composed `expo_dotnet_register_modules`
  entry point
- **AND** call it with the same `expo_jsi_api` table and opaque runtime handle
  shape used by HostFXR

### Requirement: React Native Runtime Connector Preserves ABI Ownership

`packages/expo-modules-dotnet/native/packages/jsi` SHALL provide a React Native
runtime connector that adapts an already-created Hermes
`facebook::jsi::Runtime` to the existing `expo_jsi.h` ABI without exposing raw
JSI layouts to managed code. The connector MAY store the borrowed runtime as a
raw pointer, but it SHALL keep that pointer inside an owned holder that models
invalidation separately from React Native runtime ownership. The current
implementation evidence is `apps/mobile-app` for the newest React Native
version and `apps/demo-app` for Android, iOS, macOS, and Windows; this
requirement does not by itself define a production adapter lifecycle.

#### Scenario: React Native connector creates managed runtime handle
- **GIVEN** React Native provides an active Hermes runtime and `CallInvoker`
- **WHEN** platform glue creates a React Native runtime handle
- **THEN** the handle SHALL be created through `ExpoJsiBridge` and
  `packages/expo-modules-dotnet/native/include/expo_jsi.h`
- **AND** managed code SHALL observe only the ABI table and opaque handle

#### Scenario: Borrowed runtime lifetime is bounded by native host
- **GIVEN** React Native invokes a TurboModule installer or JSI bindings
  installer
- **WHEN** the installer registers module bindings into the borrowed runtime
- **THEN** it SHALL keep the borrowed runtime connector and opaque runtime handle
  alive at least as long as those bindings can run
- **AND** invalidation SHALL clear the holder before downstream code can use the
  borrowed runtime pointer again

### Requirement: Managed Runtime Lifecycle Entry Points

The generated `ExpoDotnetHost` aggregator SHALL expose a runtime context
creation entry point and an idempotent teardown entry point that native host
adapters can call for one JavaScript runtime. HostFXR loaders SHALL resolve the
stable managed type name
`Expo.ModulesCore.Generated.EntryPoints, ExpoDotnetHost`.

The create entry point SHALL take one host-context pointer between the opaque
runtime handle and the structured result out parameter. It SHALL have four
arguments, be exported as the NativeAOT symbol
`expo_dotnet_create_runtime_context_result_v3`, and be resolved through HostFXR
as `CreateRuntimeContextResultV3`. The native function-pointer typedef and the
loader entry-point field SHALL carry matching v3 names. Compatible new host
inputs SHALL be appended to the struct, not added as create arguments.

No v2 alias SHALL remain, and no loader SHALL probe it. A
rename is the only thing that makes a stale adapter and host pairing fail before
invocation. The version field inside the struct guards the contents of a call
whose signature already matches, so it cannot guard a call made through the wrong
function type. Teardown SHALL keep its current name, because its signature did
not change.

The native ABI keeps `expo_jsi_runtime_handle` opaque. The managed runtime context
handle is also opaque to native code and SHALL be passed back only to the
matching managed teardown entry point.

#### Scenario: Native adapter creates a managed runtime context
- **GIVEN** a host adapter has an `expo_jsi_api` table and opaque runtime handle
- **WHEN** it calls the managed create-runtime-context entry point
- **THEN** managed code SHALL register modules through a runtime-scoped context
- **AND** the adapter SHALL pass one host-context pointer, using null when it
  has no host inputs to supply
- **AND** native SHALL retain only the opaque managed runtime context handle and teardown
  function pointer

#### Scenario: Mismatched adapter and generated host fail to resolve
- **GIVEN** a native adapter and a generated host built on opposite sides of the
  v3 rename
- **WHEN** the loader resolves the create symbol or the HostFXR method
- **THEN** resolution SHALL fail
- **AND** the adapter SHALL NOT call any create function pointer

#### Scenario: Built artifacts carry only the v3 create symbol
- **GIVEN** a generated host is published for NativeAOT
- **WHEN** its exported symbols are inspected with the platform symbol tool
- **THEN** the v3 create symbol SHALL be present
- **AND** the v2 create symbol SHALL be absent

#### Scenario: Native adapter tears down a managed runtime context
- **GIVEN** the host reports runtime or module invalidation
- **WHEN** the adapter tears down the runtime context
- **THEN** it SHALL invalidate the runtime holder, also in the order of
  `### Requirement: React Native Adapter Teardown Does Not Enter The Runtime`
- **AND** call the managed teardown entry point exactly once for that native
  install record
- **AND** release the opaque runtime handle
- **AND** drop borrowed runtime and scheduler references

#### Scenario: Host reports late invalidation
- **GIVEN** a host cannot report invalidation while JSI access is still valid
- **WHEN** the adapter tears down the managed runtime context
- **THEN** teardown SHALL avoid JSI access
- **AND** still release managed pins and non-JSI module state
- **AND** stale scheduled work SHALL not touch the runtime

### Requirement: Host-Supplied Context Crosses The Create ABI

The host-context struct, both runtime-context result types, and both
runtime-context function-pointer typedefs SHALL be declared exactly once, in the
shared native header
`packages/expo-modules-dotnet/native/include/expo_dotnet_host.h`. No platform
adapter SHALL redeclare them locally. Everything here crosses through a function
pointer, so drift between duplicated declarations is invisible at compile time
and corrupts memory at runtime.

`expo_dotnet_host_context` SHALL begin with `uint32_t size` and
`uint32_t version`. The next fields SHALL keep the existing directory pointer/length
layout: cache directory, then persistent-files directory. Three optional UTF-8
pointer/`int32_t` byte-length pairs SHALL follow: native app version, native
build version, then resources directory. The complete directory prefix is 40
bytes on 64-bit hosts and 24 bytes on 32-bit hosts. Each appended pair adds 16
or 8 bytes, respectively, so the complete struct is 88 or 48 bytes.

Each string SHALL follow `### Requirement: UTF-8 String Contract` and SHALL NOT
be NUL-terminated. The host SHALL keep supplied buffers valid for the duration of the
create call only. Managed code SHALL copy each value into a `string` before the
call returns, so no release callback is needed. Managed decoding SHALL use strict
UTF-8 that throws on invalid bytes and SHALL NOT repair invalid input.

Unconfigured has one exact encoding. A null struct pointer SHALL mean all fields
are unconfigured. At field level, `(null pointer, zero length)` SHALL mean that
field is unconfigured, `(null pointer, nonzero length)` SHALL be rejected as an
invalid pair, and `(non-null pointer, zero length)` SHALL decode as a supplied
empty string, which managed validation then rejects. A negative byte length
SHALL be rejected. All five fields SHALL be independent.

Managed decoding SHALL validate `size` before it reads `version`, and both before
it reads payload fields. It SHALL reject a struct smaller than the complete
directory prefix or whose size ends inside a known optional pointer/length pair.
It SHALL read each optional pair only when `size` covers that whole pair and
ignore unknown trailing fields. Decoding SHALL compare `size` with one explicit
end offset per known optional pair, not with the size of its own struct
declaration, which grows with every appended pair and would move the earlier
boundaries. Version 1 SHALL remain valid for compatible
append-only fields; incompatible layout or meaning changes require a new struct
version. Every rejection SHALL report through the existing structured
`RuntimeContextResult` error channel before module registration.

The shared header SHALL pin standard layout, every field offset, and the total
size with `static_assert` for both 4-byte and 8-byte pointer targets. The Android
adapter compiles that header for its configured 32-bit ABIs (`armeabi-v7a` and
`x86`) alongside the 64-bit ones, so the 32-bit half is checked rather than
assumed.

#### Scenario: Host passes a valid struct
- **GIVEN** a native adapter fills `size` and `version` and supplies both
  directories
- **WHEN** it calls the create entry point
- **THEN** managed code SHALL decode both strings before it constructs the
  runtime context
- **AND** module registration SHALL observe both configured directories

#### Scenario: Undersized or wrong-versioned struct is rejected
- **GIVEN** a struct whose `size` is below the directory prefix, or whose
  `version` differs from the managed expected version
- **WHEN** managed decoding runs
- **THEN** it SHALL fail with a structured error naming the native and the
  managed value
- **AND** it SHALL NOT read either directory pointer

#### Scenario: Compatible optional fields are decoded by size
- **GIVEN** a version-1 struct containing only the directory prefix, the prefix
  and one, two, or three complete optional pairs, or all three pairs plus future
  trailing fields
- **WHEN** managed decoding runs
- **THEN** it SHALL decode only the complete known fields and ignore the tail
- **AND** it SHALL reject a size ending inside any known optional pair

#### Scenario: Invalid UTF-8 fails loudly
- **GIVEN** a directory field holds bytes that are not valid UTF-8
- **WHEN** managed decoding runs
- **THEN** decoding SHALL fail with a structured error
- **AND** it SHALL NOT substitute a replacement character

#### Scenario: Invalid pointer and length pairs are rejected
- **GIVEN** a directory field has a negative byte length, or a null pointer with
  a nonzero length
- **WHEN** managed decoding runs
- **THEN** it SHALL fail with a structured error naming the field
- **AND** it SHALL NOT treat the field as unconfigured

#### Scenario: Empty supplied string is not unconfigured
- **GIVEN** a directory field has a non-null pointer and a zero length
- **WHEN** managed decoding runs
- **THEN** it SHALL decode an empty string rather than an unconfigured value
- **AND** managed path validation SHALL reject that empty string

#### Scenario: Malformed native version fails startup
- **GIVEN** a supplied version is empty, whitespace-only, contains NUL, or has
  invalid UTF-8
- **WHEN** managed decoding runs
- **THEN** it SHALL fail through the structured result before module registration
- **AND** it SHALL NOT substitute another version source

#### Scenario: Malformed resources directory fails startup
- **GIVEN** a supplied resources directory is empty, whitespace-only, relative,
  contains NUL, or has invalid UTF-8
- **WHEN** managed decoding runs
- **THEN** it SHALL fail through the structured result before module
  registration

#### Scenario: Native layout is locked at compile time
- **GIVEN** the shared header is compiled for a 32-bit or a 64-bit pointer target
- **WHEN** the target builds
- **THEN** static assertions SHALL fix standard layout, each field offset, and the
  total size
- **AND** a field reorder or type change SHALL fail the build instead of
  corrupting memory at runtime

### Requirement: Platform Adapters Follow A Defined App-Directory Policy

The packaged Windows example adapter and the macOS example adapter SHALL supply
real app-scoped paths for both directories. The iOS adapter, the Android adapter,
and the development console app SHALL pass the unconfigured value. No module on
those hosts consumes app-scoped storage through this bridge yet, upstream's own
`expo-asset` serves iOS and Android, and the console app has no app identity at
all. Passing a guessed path there would invent a contract with no consumer to
check it.

A supplying adapter SHALL resolve the paths in the same stack frame that makes the
create call, because the struct borrows the strings only for that call. On both
desktop adapters that frame is `registerModules`. Neither needs the host's
`ReactContext` to resolve a path.

A supplying adapter SHALL validate its resolved paths on every launch, not only in
a build-time check, and SHALL fall back to unconfigured when a path is not
absolute, not distinct from the other, or not app-scoped. Unconfigured is a
defined state that fails loudly, so falling back to it is safe. Falling back to a
bare user-wide root is the defect this ABI exists to remove, and SHALL NOT happen.

Desktop hosts today are both-or-nothing: if either directory fails to resolve or
fails validation, the adapter SHALL report both as unconfigured. Per-directory
independence stays fully supported by the ABI and the managed model, and tests
cover the mixed case. It is only that no shipped desktop adapter exercises it.

Each platform validates against what its own API guarantees:

- macOS resolves `NSCachesDirectory` and `NSApplicationSupportDirectory` in
  `NSUserDomainMask` and appends the main bundle identifier, giving shapes like
  `<user-home>/Library/Caches/<bundle-id>`. It requires each path to be absolute,
  free of NUL, and to end in the bundle identifier, so a bare user-wide root
  cannot pass. A nil bundle identifier SHALL yield unconfigured.
- Windows reads `ApplicationData::Current().LocalCacheFolder()` and
  `.LocalFolder()`, giving shapes like
  `<local-app-data>/Packages/<package-family>/LocalCache`. It requires each path
  to be non-empty, fully qualified as a drive-rooted or UNC path, and distinct.
  It deliberately does not require a package-family component.
  `ApplicationData::Current()` throws without package identity, so app scoping
  comes from the API contract, and matching the on-disk package layout would
  assert an undocumented implementation detail.

An unpackaged Windows process with no app-model identity SHALL pass the
unconfigured value for both directories. No executable-name fallback SHALL be
introduced, because two unrelated apps can share an executable name, which
reproduces the collision this ABI removes. No `%LOCALAPPDATA%` fallback SHALL be
introduced either.

The packaged and unpackaged Windows adapter and the macOS adapter SHALL also
supply `resources_directory`: the absolute directory that contains the managed
host artifact they loaded (`ExpoDotnetHost.dll` under HostFXR, the NativeAOT
library under NativeAOT). They SHALL convert it to UTF-8 and keep the buffer
alive in the frame that makes the create call. On every launch they SHALL check
that it is non-empty, absolute, free of NUL, and an existing directory, and
SHALL pass the unconfigured value and log a path-free message when a check
fails. The field is independent of the two app-scoped directories, and the
both-or-nothing rule does not apply to it. It needs no app identity: it is the
location of the app's own read-only binaries, not writable storage, so the
collision the directory rules prevent cannot occur. iOS, Android, and the
development console app SHALL leave it unconfigured.

Portable .NET cannot find this directory by itself: under HostFXR,
`hostfxr_initialize_for_runtime_config` sets no application path, so
`AppContext.BaseDirectory` is empty, and under NativeAOT `Assembly.Location` is
empty. That makes it host identity under `ABI Carries Only Host Knowledge`.

After validation a supplying adapter SHALL emit one durable marker that carries no
raw path and no app identity. Committed artifacts SHALL record only sanitized path
shapes, never a real user profile, machine path, or package identity.

#### Scenario: Packaged host supplies app-scoped paths
- **GIVEN** the packaged Windows example or the macOS example starts
- **WHEN** the adapter resolves its directories
- **THEN** both SHALL be app-scoped and distinct from each other
- **AND** the adapter SHALL emit the path-free configured marker

#### Scenario: A resolved path fails validation at launch
- **GIVEN** a supplying adapter resolves a path that is relative, equal to the
  other directory, or a bare user-wide root
- **WHEN** it checks the resolved values before the create call
- **THEN** it SHALL log the failure and pass the unconfigured value
- **AND** it SHALL NOT pass that path as app-scoped

#### Scenario: Unpackaged Windows has no app identity
- **GIVEN** the Windows adapter cannot obtain app-model identity
- **WHEN** it prepares the create call
- **THEN** it SHALL log the missing host identity and pass the unconfigured value
  for both directories
- **AND** it SHALL NOT derive a path from an executable name or a user-wide root

#### Scenario: Desktop adapters supply the resources directory
- **GIVEN** the packaged Windows example, an unpackaged Windows run, or the macOS
  example starts
- **WHEN** the adapter creates the managed runtime context
- **THEN** `HostAppMetadata.ResourcesDirectory` SHALL be the directory that
  contains the managed host artifact the adapter loaded

#### Scenario: Mobile and console hosts are unconfigured
- **GIVEN** the iOS adapter, the Android adapter, or the development console app
  creates a runtime context
- **WHEN** it prepares the create call
- **THEN** it SHALL pass the defined unconfigured value
- **AND** module registration SHALL still succeed

The macOS adapter and the packaged Windows adapter have been built and run in
both HostFXR and NativeAOT modes against these directory rules.

### Requirement: Desktop Hosts Supply Native App Versions

Native app versions are host identity under `ABI Carries Only Host Knowledge`.
`HostAppMetadata` also carries the host-supplied resources directory under
`### Requirement: Platform Adapters Follow A Defined App-Directory Policy`; it is
null when the host does not supply it.
Portable .NET SHALL NOT derive them from the generated host assembly, process
working directory, or environment variables. The desktop adapters SHALL
borrow UTF-8 buffers for the create call, and the generated host SHALL copy
them before returning. Neither adapter SHALL log version values.

The macOS adapter SHALL read string values from the main bundle's
`CFBundleShortVersionString` and `CFBundleVersion`; absent keys SHALL be null,
and present non-string values SHALL fail startup. The Windows adapter SHALL
format `Package::Current().Id().Version()` as four decimal parts for the native
build version. Windows native app version SHALL be null. If the Windows process
is unpackaged, both versions SHALL be null. Other host API failures SHALL
surface as startup errors, not trigger fallback values. iOS, Android, and
headless hosts SHALL pass no native version metadata.

#### Scenario: macOS bundle values are supplied
- **GIVEN** the main bundle contains string app and build versions
- **WHEN** the adapter creates the managed runtime context
- **THEN** `HostAppMetadata` SHALL contain those exact strings

#### Scenario: Packaged Windows build version is supplied
- **GIVEN** a Windows app has package identity
- **WHEN** the adapter creates the managed runtime context
- **THEN** `HostAppMetadata.NativeBuildVersion` SHALL contain its four-part
  package version
- **AND** `NativeAppVersion` SHALL be null

#### Scenario: Unpackaged Windows has no native versions
- **GIVEN** `Package::Current()` reports no package identity
- **WHEN** the adapter creates the managed runtime context
- **THEN** both native versions SHALL be null
- **AND** no process or assembly version SHALL be substituted

### Requirement: Object NativeState ABI

The ABI SHALL expose generic object-associated native state operations through
opaque object handles. Native `Expo.JSI` SHALL install at most one generic JSI
NativeState holder on a JavaScript object and multiplex managed entries by
handwritten managed state type id. The holder SHALL store opaque managed token
tuples and release callbacks; it SHALL NOT know EventEmitter names, listener
storage, module objects, SharedObject semantics, or other ModulesCore behavior.

#### Scenario: State entry is attached
- **GIVEN** managed code owns a JavaScript object wrapper
- **AND** managed code has registered a managed state object in the current
  runtime context's NativeState registry
- **WHEN** managed code attaches that state to the object for `TState`
- **THEN** native SHALL create or reuse the object's generic NativeState holder
- **AND** native SHALL store the `type_id`, `registry_id`, `generation`, release
  context, and release callback for `TState`
- **AND** native SHALL NOT observe the managed state object's layout or module
  semantics

#### Scenario: State entry is retrieved
- **GIVEN** a JavaScript object has a native state entry for `TState`
- **WHEN** managed code requests the entry by `TState`'s type id
- **THEN** native SHALL return the matching opaque token tuple when found
- **AND** return a structured not-found result when missing
- **AND** native SHALL NOT expose raw `facebook::jsi::NativeState` or managed
  object addresses

#### Scenario: State entry is replaced or cleared
- **GIVEN** a JavaScript object has native state entries for multiple managed
  state types
- **WHEN** managed code replaces or clears the entry for `TState`
- **THEN** native SHALL affect only the entry whose type id matches `TState`
- **AND** entries for other managed state types SHALL remain attached
- **AND** the replaced or cleared entry SHALL invoke its release callback
  exactly once

#### Scenario: State attach fails before ownership transfers
- **GIVEN** managed code passes a registered state token and release context to
  the native `set` operation
- **WHEN** native fails before storing and arming the entry in the object's
  NativeState holder
- **THEN** native SHALL NOT invoke the release callback for that new entry
- **AND** managed code SHALL remain responsible for releasing the registry entry
  and release context on the failed attach path

#### Scenario: NativeState release callback runs
- **GIVEN** a native state entry is replaced, cleared, destroyed with the
  JavaScript object, or released during runtime teardown
- **WHEN** native invokes the managed release callback
- **THEN** the callback SHALL be no-throw and idempotent
- **AND** it SHALL only release or invalidate the managed registry entry
- **AND** it SHALL NOT call JavaScript, touch JSI handles, schedule runtime
  work, block on runtime work, or throw across the unmanaged boundary

### Requirement: Native runtime lifetime ownership

The host SHALL own each `JsiRuntimeConnector`; the connector owns or borrows
`jsi::Runtime` according to its host implementation. The opaque ABI
`RuntimeHandle` SHALL own its shared `RuntimeState`. `RuntimeState` SHALL borrow
the connector only while it is Active or Closing, and SHALL own the
`LongLivedObjectCollection`. The collection SHALL own its entries; an entry MAY
retain `RuntimeState` until collection erase, at which point that cycle SHALL be
broken. A final entry release SHALL retain RuntimeState's connector coordination
through executor enqueue; it SHALL NOT use an executor reference after that
coordination is released. `RuntimeState` SHALL also track every live owned
non-primitive value handle without owning it. Each such handle SHALL stay safe
to release after its `RuntimeState` is invalidated.

Releasing the opaque runtime handle SHALL invalidate it and SHALL NOT free it.
The handle and its `RuntimeState` SHALL stay readable for the life of the
process, and each later ABI call through the handle SHALL return a structured
error or, for the sync capability check, `false`. The release operations of the
ABI SHALL still succeed. Managed wrappers copy the handle pointer and cannot
report when the last copy is gone, so a freed handle would leave them with a
stale pointer, or with the address of a newer runtime. A released handle SHALL
NOT keep JSI values, long-lived entries, managed contexts, or the connector
alive.

The connector SHALL give out its executor as a shared reference. An ABI task
call SHALL take that reference while it holds RuntimeState's connector
coordination, and SHALL keep it until the call returns. It SHALL NOT hold a
RuntimeState lock while the executor accepts or runs work, because synchronous
work calls back into the runtime state and a host may run asynchronous work
inline.

A host that controls its runtime thread SHALL preserve this teardown order while
its connector can still use JSI:

```text
prepare runtime handle -> invalidate connector -> tear down managed context
-> release runtime handle -> destroy connector
```

A React Native adapter does not control the runtime thread. It SHALL use the
order of
`### Requirement: React Native Adapter Teardown Does Not Enter The Runtime`.

#### Scenario: Production adapter tears down a runtime with retained bridge objects
- **GIVEN** a production adapter still owns a runtime handle and connector
- **AND** its host controls the runtime thread
- **WHEN** the host begins teardown
- **THEN** it SHALL prepare the runtime handle before invalidating the connector
- **AND** preparation SHALL sweep JSI-backed long-lived entries and live owned
  value handles on the runtime executor when JSI remains valid
- **AND** runtime-handle release after connector invalidation SHALL not
  dereference the connector
- **AND** the host SHALL destroy the connector only after releasing the runtime
  handle

#### Scenario: Managed code uses a handle after the host released it
- **GIVEN** a managed wrapper or `JavaScriptRuntime` holds a runtime handle
- **AND** the host prepared, invalidated, and released that handle
- **WHEN** managed code reads a value, creates a value, or schedules work
  through it
- **THEN** the call SHALL fail with the same error as after connector
  invalidation, which says that the runtime connector or the runtime handle is
  invalid
- **AND** `CanExecuteSync` SHALL be `false`, so `Execute` SHALL throw
  `NotSupportedException`
- **AND** `Dispose` of a wrapper SHALL succeed

#### Scenario: A new runtime follows a released one
- **GIVEN** the host released a runtime handle and created a new runtime
- **WHEN** managed code calls through the old handle
- **THEN** the call SHALL fail and SHALL NOT reach the new runtime

#### Scenario: A task call overlaps teardown
- **GIVEN** managed code calls `ScheduleAsync`, `Execute`, or `CanExecuteSync`
  on a thread that is not the runtime thread
- **WHEN** the host tears down the runtime and destroys the connector during
  that call
- **THEN** the call SHALL complete, fail with an error, or be canceled
- **AND** it SHALL NOT use a destroyed executor
- **AND** the managed task context SHALL be released exactly once

### Requirement: Runtime Access Inside A Callback Takes No Lock

An ABI entry that runs inside a callback of its runtime, on the thread of that
callback, SHALL get and check its runtime access with atomic reads only. It
SHALL NOT take a lock of the runtime state, of the long-lived collection, or of
the connector while no release is pending. This applies to these callbacks, which
are all the callbacks in which JSI or the runtime executor enters managed code
with a runtime:

- a host function;
- the property getter, the property setter, and the property-names callback of a
  HostObject;
- a scheduled task and a synchronous task.

Each of these callbacks SHALL open an access frame for its runtime state on its
thread before it does anything else. The frames of a thread nest, also across
runtimes. An entry SHALL use only a frame of its own runtime state. An entry
without such a frame SHALL take the locks of the state and the connector.

Both forms SHALL give the same answer. An entry SHALL fail with an error that is
not a JavaScript exception, and SHALL NOT call JSI, when it starts after the
runtime state stopped being active or after the connector became invalid. Neither
form waits for an entry that already runs.

Each connector SHALL give out one shared validity flag, and SHALL write it in the
critical section that changes the answer of `isRuntimeValid()`. A connector
without a flag SHALL be rejected when the runtime handle is created.

A release that waits for the runtime SHALL be in a list of pending releases with
one atomic flag. The next entry with runtime access SHALL drain that list, and
SHALL look only at the entries that wait. A host function call with a signature
SHALL drain it as an entry does, because such a call can use no entry.

The creation and the release of an owned non-primitive handle still take the
process-wide lock of the owned-value lists.

#### Scenario: A host function reads two numbers
- **GIVEN** no release is pending
- **WHEN** JavaScript calls a host function that reads two numbers and returns a
  number
- **THEN** no ABI entry of the call SHALL take a lock

#### Scenario: Calls nest across two runtimes
- **GIVEN** a callback of a second runtime runs inside a callback of a first
  runtime, on one thread
- **WHEN** managed code calls entries with the handle of each runtime
- **THEN** each entry SHALL reach the runtime of its own handle

#### Scenario: Another thread calls during a callback
- **GIVEN** a callback runs on the runtime thread
- **WHEN** another thread calls an entry of the same runtime
- **THEN** the entry SHALL use the locked form, and the connector SHALL decide
  whether that thread has access

#### Scenario: The runtime ends during a callback
- **GIVEN** a callback runs
- **WHEN** a teardown starts on the same thread or on another thread
- **THEN** each entry that the callback starts after that SHALL fail with
  "Runtime connector is invalid." or "Runtime handle is invalid."
- **AND** the callback SHALL still return to JavaScript

#### Scenario: A pending release waits during a callback
- **GIVEN** another thread disposes a promise while a callback runs
- **WHEN** the callback calls its next entry
- **THEN** that entry SHALL release the promise once
- **AND** other long-lived entries SHALL stay

### Requirement: React Native Adapter Teardown Does Not Enter The Runtime

A React Native adapter SHALL keep one install record for each React Native
instance, and SHALL NOT keep a record in a process-wide variable or in an object
that React Native uses for more than one instance. It SHALL end the record with
the shared teardown function, in this order:

```text
invalidate connector -> prepare runtime handle -> tear down managed context
-> release runtime handle -> destroy connector
```

The end SHALL NOT call JSI, SHALL NOT use the `CallInvoker`, and SHALL NOT hold a
lock of the adapter while managed code runs. The reason: React Native stops the
JavaScript queue before or while it ends its modules, and it drops queued work
without an answer, so a wait can last forever.

#### Scenario: The queue is already stopped
- **GIVEN** a React Native host that stopped its JavaScript queue and drops
  queued work
- **WHEN** the adapter ends the install record
- **THEN** the end SHALL return without waiting
- **AND** the managed context SHALL be torn down once, and the runtime handle
  released

#### Scenario: Retained values exist at the end
- **GIVEN** live value wrappers, a retained `ArrayBuffer`, a weak object, and a
  pending promise
- **WHEN** the adapter ends the install record
- **THEN** their JSI values SHALL be abandoned and not released through JSI
- **AND** a later `Dispose` SHALL succeed and SHALL NOT touch the runtime

#### Scenario: A new instance starts before the old one ends
- **GIVEN** an install record of an old instance and one of a new instance
- **WHEN** the old instance ends
- **THEN** only its record SHALL end, and calls on the new runtime SHALL work

### Requirement: Runtime-owned ArrayBuffer ABI

The ABI SHALL expose ArrayBuffer and MutableBuffer storage through opaque
handles and SHALL report version `22`. The native runtime state SHALL own a
generic long-lived-object collection whose first consumer is JavaScript-backed
ArrayBuffer storage. Successful handle results SHALL carry a checked `int32`
logical byte length; managed callers SHALL never recover that length by a later
JSI access. MutableBuffer ABI function targets SHALL remain callable for the
lifetime of any retained managed MutableBuffer dispatch, even when the storage
containing the original API table no longer exists.

#### Scenario: ArrayBuffer handles cross the ABI
- **GIVEN** native retains, allocates, copies, or clones ArrayBuffer storage
- **WHEN** the operation returns
- **THEN** it SHALL return an opaque handle and captured logical byte length
- **AND** the managed API table SHALL validate every ArrayBuffer function
  pointer before use
- **AND** no JSI object layout or raw runtime pointer SHALL cross into C#

#### Scenario: Runtime teardown has a JSI-safe phase
- **GIVEN** a host can report invalidation while JSI remains usable
- **WHEN** the host prepares runtime teardown
- **THEN** the long-lived collection SHALL sweep retained JSI objects on the
  runtime executor before connector invalidation
- **AND** late invalidation SHALL abandon retained payloads without invoking JSI
- **AND** each entry SHALL transition exactly once

### Requirement: Opaque Weak Object ABI

The ABI SHALL report version `23` and expose weak JavaScript-object references
only through an opaque weak-object handle. Native code owns the JSI weak
reference; managed code receives structured create and lock results plus an
idempotent opaque-handle release operation.

#### Scenario: Weak object is created and locked
- **GIVEN** managed code has an object value belonging to runtime `R`
- **WHEN** it creates and then locks an opaque weak-object handle in a valid
  access frame for `R`
- **THEN** the lock result SHALL contain a new owned object value handle when
  the referent is live
- **AND** it SHALL report no value when the referent has been collected

#### Scenario: Weak object reaches teardown
- **GIVEN** a weak-object handle has queued runtime-affine release work
- **WHEN** the host prepares teardown while JSI remains valid
- **THEN** native SHALL release the weak JSI payload on the runtime executor
- **AND** remove its long-lived collection entry
- **WHEN** connector invalidation has already made JSI unavailable
- **THEN** native SHALL abandon the payload without dereferencing JSI and
  remove that same collection entry

### Requirement: Object External Memory Pressure ABI

The ABI SHALL expose one operation, `object_set_external_memory_pressure`, that
reports to the JavaScript runtime a byte count of native memory that a
JavaScript object keeps alive. The operation SHALL take the opaque runtime
handle, an opaque object value handle, and a `uint64_t` amount. This is
host-owned handle surface: only the host JavaScript runtime can change the
collector's accounting for a JavaScript object, and portable .NET has no API
for it; `GC.AddMemoryPressure` informs only the .NET collector. Native code
SHALL pass the amount to `jsi::Object::setExternalMemoryPressure`. The amount
is a hint: an amount that the runtime rejects, or that does not fit `size_t`,
SHALL be ignored and SHALL NOT be an error. A host runtime MAY implement the
operation as a no-op; the entry SHALL then return success in the same way, and
the amount has no effect on that host. Native code SHALL keep no state for the
amount. The managed API table validation SHALL reject a table whose entry is
null.

Reasons to keep these as they are:

- Hermes throws a C++ exception for a proxy object, for an amount of 4 GiB or
  more, and for an amount above its maximum heap size. The bridge catches every
  C++ exception from this one call and returns success, as upstream iOS does.
  Clamping the amount in managed code looks simpler, but Hermes can still
  reject a clamped amount, and the rule would then need Hermes limits in C#.
- The amount is a `uint64_t`, not a `size_t`, so the table layout does not
  depend on the pointer size.
- Hermes stores the amount on the object and stops counting it when it collects
  the object, so native code has nothing to release.

#### Scenario: An amount is reported
- **GIVEN** managed code owns an object value handle that belongs to runtime `R`
- **WHEN** it calls the entry with an amount that the runtime accepts
- **THEN** native SHALL call `setExternalMemoryPressure` on that object with the
  same amount
- **AND** return an `expo_jsi_error` with code zero

#### Scenario: A later amount replaces an earlier amount
- **GIVEN** a host runtime that implements `setExternalMemoryPressure`, such as
  Hermes, and an object with an accepted amount `A`
- **WHEN** managed code calls the entry for the same object with an accepted
  amount `B`
- **THEN** native SHALL call `setExternalMemoryPressure` with `B`
- **AND** the runtime SHALL count `B` for the object and SHALL NOT count `A + B`

#### Scenario: The runtime rejects the amount
- **GIVEN** the runtime throws a C++ exception from `setExternalMemoryPressure`,
  for example for an amount above 32 bits in Hermes
- **WHEN** the entry returns
- **THEN** it SHALL return an `expo_jsi_error` with code zero
- **AND** no C++ exception SHALL cross the ABI
- **AND** native SHALL NOT call `setExternalMemoryPressure` again with another
  amount

#### Scenario: The host runtime ignores the operation
- **GIVEN** a host runtime whose `setExternalMemoryPressure` does nothing
- **WHEN** managed code calls the entry with any amount for a valid object
- **THEN** the entry SHALL return an `expo_jsi_error` with code zero
- **AND** callers SHALL NOT depend on an effect on the collector

#### Scenario: The handle is invalid
- **GIVEN** the runtime handle is invalid, the value handle is null, or the
  value is not an object
- **WHEN** managed code calls the entry
- **THEN** native SHALL return a nonzero structured error
- **AND** it SHALL NOT call `setExternalMemoryPressure`

#### Scenario: The object is collected
- **GIVEN** a host runtime that implements `setExternalMemoryPressure`, and an
  object with an accepted amount and no strong reference
- **WHEN** the runtime collects the object
- **THEN** the runtime SHALL stop counting the amount
- **AND** native and managed code SHALL have no release work for the amount

### Requirement: ABI Entries Report JavaScript Exceptions Distinctly

`expo_jsi.h` SHALL declare the error code `EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION`
with the value 1000. Every ABI entry whose JSI work ends with a `jsi::JSError`
SHALL return this code with the message of the exception:
`JSError::getMessage()`
for a thrown object, and the string form of the value for a thrown primitive,
because `getMessage()` has no usable text for a number. Each `try` block that
guards JSI work SHALL catch `jsi::JSError` before `std::exception`. This
includes the entries that pass their error codes as arguments (`is_promise`,
`is_error`). No other failure SHALL return this code, and no other code SHALL
use the value 1000. Both managed error mappers SHALL map this code, and only
this code, to `JavaScriptException`. This adds no field, parameter, struct or
function. The fact it carries is host knowledge of the host-owned-handle kind:
only native code can observe that JSI work through a host-owned handle ended
with a JavaScript exception, because a C++ exception SHALL NOT cross the ABI and
portable .NET cannot catch it. The ABI SHALL NOT carry the thrown value, its
`code` or its `stack` on this path. This change SHALL increase `kApiVersion` and
`ExpoJsiApi.ExpectedVersion` together, under `### Requirement: ABI Version And
Size Validation`.

Carrying the thrown value was rejected: entries without a value slot would need
a second mechanism, managed code would release a handle on every failure, and
reading
`code` and `stack` runs JavaScript on the error path. The cost is that a
synchronous throw has no `Code` and no `JavaScriptStack`. The code 1000 is far
above the sequential codes, so a new entry never takes it.

#### Scenario: JavaScript throws during a call entry

- **GIVEN** a function handle whose function throws `new Error('nope')`
- **WHEN** managed code calls each of the three call entries
- **THEN** each result SHALL have `ok == 0`, a null `value`, the code
  `EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION` and the message `nope`

#### Scenario: JavaScript throws a primitive

- **GIVEN** functions that throw `7`, `true`, `undefined`, `null` and
  `Symbol('s')`
- **WHEN** managed code calls them
- **THEN** the messages SHALL be `7`, `true`, `undefined` and `null`, and a
  non-empty message for the symbol

#### Scenario: JavaScript throws during another entry

- **GIVEN** an object with a throwing getter, a throwing setter, a throwing
  `toString`, a Proxy whose `ownKeys` trap throws, an array with a throwing
  index getter, and a global `Promise` getter that throws
- **WHEN** managed code calls `object_get_property`, `object_set_property`,
  `coerce_to_string`, `object_get_own_property_names`,
  `array_get_value_at_index` and `is_promise`
- **THEN** each SHALL report `EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION` with the
  thrown message

#### Scenario: Entry fails for another reason

- **GIVEN** a null handle or a handle that is not a function
- **WHEN** managed code calls a call entry
- **THEN** the result SHALL keep its current code and message

#### Scenario: Version mismatch is rejected

- **GIVEN** a managed assembly and a native library with different API versions
- **WHEN** the runtime is created
- **THEN** the existing version check SHALL fail the load
