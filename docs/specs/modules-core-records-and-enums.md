# Modules Core Records And Enums

## Purpose

Define how authored records, tuples, and string enums cross between C# and
JavaScript.

## Requirements

### Requirement: Generated Record Codecs Use Lower-Camel JavaScript Fields

Generated record codecs SHALL model the authored C# property name separately
from its JavaScript field name. Encoding and decoding SHALL use only the
lower-camel JavaScript name, while generated direct C# access SHALL continue to
use the authored C# name. Decoding SHALL NOT probe or fall back to a PascalCase
JavaScript field. A missing lower-camel field SHALL read as JavaScript
`undefined`. Generated decode SHALL then apply "Record Fields With Defaults Are
Optional In JavaScript" and "Required Record Fields Name The Missing Field".

#### Scenario: Record is encoded for JavaScript
- **GIVEN** a supported C# record has `Name`, `Age`, and `Summary` properties
- **WHEN** generated glue encodes the record
- **THEN** the JavaScript object SHALL have `name`, `age`, and `summary` own
  properties
- **AND** generated C# access SHALL still use `Name`, `Age`, and `Summary`

#### Scenario: Record is decoded from JavaScript
- **GIVEN** a supported record expects a `Name` property in C#
- **WHEN** generated glue decodes a JavaScript object
- **THEN** it SHALL read only the `name` JavaScript property
- **AND** it SHALL NOT read or fall back to `Name`

#### Scenario: Lower-camel record field is missing
- **GIVEN** a JavaScript object supplies only a stale PascalCase field
- **WHEN** generated glue reads the absent lower-camel field as `undefined`
- **THEN** a required field SHALL fail with the required-field error that names
  the lower-camel field, through the normal catchable JavaScript error path
- **AND** a nullable field without a default SHALL decode as `null`
- **AND** a field with a C# default SHALL decode as that default

### Requirement: Record Fields Cross In One Call

A generated codec of a record, of a `record struct`, and of a tuple with names
SHALL read and write the properties through `JavaScriptRecordReader` and
`JavaScriptRecordWriter`, with one static `JavaScriptRecordSchema` for each codec.
The kind of a field SHALL be the `FieldKind` of its codec. A nullable codec has both
flags in it. A field with a default SHALL add `AcceptsUndefined`, because the
generated code uses the default before it uses the codec. A required field SHALL NOT
add it, because `undefined` is an error there and must end the read.

A read SHALL behave as one read and one decode for each field, one after the other:

- Each getter SHALL run at most once, in the order of the fields.
- The first field that fails SHALL end the decode, with its error. No getter of a
  later field SHALL run.

The next getter runs before managed code sees a plain value. So the kind of a field
is a promise: the codec SHALL accept each value that the kind permits. An integer
type SHALL therefore give the range of the numbers that its conversion accepts, and
a codec that can reject a value of the JavaScript type SHALL have the kind `Value`.

A write SHALL set the properties in the order of the fields. A field whose codec has
no plain form can run JavaScript while it encodes, so all earlier properties SHALL
be set before that. When an encode throws, no object reaches JavaScript.

The generated code SHALL use memory of the stack for the slots and for the text. It
SHALL reserve text memory only for a record that has a string field.

Reason to keep next to the requirement: with one ABI entry for each property and
each value, a record with 12 fields needed 50 ABI calls as an argument. The range is
in the schema because an error of managed code comes after the entry. Without the
range, `{ a: 2 ** 40, get b() { ... } }` would run the getter `b` before the error
of the `int` field `a`.

#### Scenario: A record of plain fields
- **GIVEN** a record with the fields `int`, `string`, `bool`, and `double`
- **WHEN** JavaScript passes an object with a value for each field
- **THEN** the decode SHALL use one ABI entry for all fields and create no value
  handle for a field

#### Scenario: A wrong field ends the decode before the next getter
- **GIVEN** a record `Point(int X, int Y)` and an object with a getter for each
  property
- **WHEN** the getter `x` gives `'a'`, `null`, `undefined`, `NaN`, or `2 ** 31`
- **THEN** the call SHALL fail with the error of the field `x`
- **AND** the getter `y` SHALL NOT run

#### Scenario: An integer that the conversion accepts
- **GIVEN** a `byte` field
- **WHEN** the property is `-0.5` or `255.9`
- **THEN** authored code SHALL receive `0` or `255`

#### Scenario: A decode outside of a callback
- **GIVEN** code that has access to the runtime, and no callback that started it
- **WHEN** it decodes a record
- **THEN** the result SHALL be the same as in a callback

### Requirement: Record Fields With Defaults Are Optional In JavaScript

A generated record codec SHALL treat a positional record constructor parameter
that has a C# default value as an optional JavaScript field. When the field
reads as JavaScript `undefined`, because the key is absent or holds explicit
`undefined`, generated decode SHALL use the authored default and SHALL NOT call
the field codec. Any other value, including JavaScript `null`, SHALL decode
through the field codec. The generator SHALL inline the default as a
compile-time C# expression, without reflection, boxing or dynamic invocation.
Both generated `Decode` overloads SHALL behave the same. Encoding SHALL write
every field, including a field whose value equals its default. A record field
that has a default and whose type is `JavaScriptValue`, or a `record struct`
that holds a `JavaScriptValue`, SHALL be a build error: the generator SHALL
report `EXPOJSI007` with a message that says the field cannot have a default
value, and SHALL NOT emit a codec for the record. A method parameter of type
`JavaScriptValue` with a default SHALL keep its current behavior.

#### Scenario: Omitted or undefined defaulted field uses the default
- **GIVEN** a record `Options(string Name, int Count = 5)` is a `[JS]` method
  parameter
- **WHEN** JavaScript passes `{ name: 'a' }` or `{ name: 'a', count: undefined }`
- **THEN** authored code SHALL receive `Count == 5`

#### Scenario: Supplied value wins over the default
- **GIVEN** the same record
- **WHEN** JavaScript passes `{ name: 'a', count: 41 }`
- **THEN** authored code SHALL receive `Count == 41`

#### Scenario: Explicit null on a nullable defaulted field stays null
- **GIVEN** a record field `string? Label = "x"`
- **WHEN** JavaScript passes `{ label: null }`, and then an object without
  `label`
- **THEN** authored code SHALL receive `null` for the first call
- **AND** it SHALL receive `"x"` for the second call

#### Scenario: Explicit null on a non-nullable defaulted field fails
- **GIVEN** a record field `int Count = 5`
- **WHEN** JavaScript passes `{ count: null }`
- **THEN** the call SHALL fail through the field codec with a catchable
  JavaScript `Error`
- **AND** authored code SHALL NOT run

#### Scenario: Enum and value-type defaults
- **GIVEN** a `readonly record struct Settings(Mode Mode = Mode.Fast, TimeSpan
  Delay = default, Mode? Fallback = Mode.Slow)`
- **WHEN** JavaScript passes `{}`
- **THEN** authored code SHALL receive `Mode.Fast`, `TimeSpan.Zero` and
  `Mode.Slow`

#### Scenario: Owned decode path applies the default
- **GIVEN** a `[JS]` method takes `JavaScriptCallback<Options>`
- **WHEN** the JavaScript callback returns `{ name: 'a' }` and authored code
  calls `Invoke()`
- **THEN** `Invoke()` SHALL return a record with `Count == 5`

#### Scenario: Encoding writes every field
- **GIVEN** an authored method returns `new Options("a")`
- **WHEN** JavaScript reads the result
- **THEN** the object SHALL have own properties `name` and `count`, with
  `count === 5`

#### Scenario: Defaulted leaf field is released exactly once
- **GIVEN** a record `Blob(string Name, ArrayBuffer? Data = null)` is a `[JS]`
  method parameter
- **WHEN** JavaScript passes `{ name: 'a' }`, and then
  `{ name: 'a', data: buffer }`
- **THEN** authored code SHALL receive `null` for the first call, and no leaf
  SHALL be released
- **AND** for the second call the decoded buffer SHALL be released exactly once
  after the call

#### Scenario: Default on a JavaScriptValue record field is a build error
- **GIVEN** a record `Holder(string Name, JavaScriptValue V = null)`, and a
  record `Wrapper(Slot Slot = default)` where `Slot` is a `record struct` that
  holds a `JavaScriptValue`
- **WHEN** the generator runs on a module with a `[JS]` method that takes each
  record
- **THEN** it SHALL report `EXPOJSI007` for `V` with the message
  `Record 'Holder' field 'V' of type 'global::Expo.JSI.JavaScriptValue' cannot have a default value`
- **AND** it SHALL report `EXPOJSI007` for `Slot` with the message
  `Record 'Wrapper' field 'Slot' of type '<Slot type>' cannot have a default value because the type holds a JavaScriptValue`,
  where `<Slot type>` is the `global::`-qualified name of `Slot`
- **AND** it SHALL NOT emit a record codec for either record

#### Scenario: Unsupported field type message does not change
- **GIVEN** a record `Bad(decimal Value)` used by a `[JS]` method
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI007` with the message
  `Record 'Bad' field 'Value' uses unsupported type 'System.Decimal'`

#### Scenario: JavaScriptValue field without a default and method parameter default stay accepted
- **GIVEN** a record `Holder(string Name, JavaScriptValue V)` and a `[JS]`
  method `Run(JavaScriptValue value = null)`
- **WHEN** the generator runs
- **THEN** it SHALL report no diagnostic
- **AND** an omitted `v` field SHALL hold a JavaScript `undefined` value

#### Scenario: Generated decode inlines the default
- **GIVEN** a record field `int Count = 5`
- **WHEN** the generator emits the record codec
- **THEN** the codec SHALL contain a check for `undefined` that yields the literal
  `5`, and both `Decode` overloads SHALL use it
- **AND** the generated source SHALL NOT use reflection to read the default

### Requirement: Required Record Fields Name The Missing Field

A generated record field SHALL be required when it has no C# default and its C#
type is not a nullable value type, not an annotated nullable reference type,
and not `JavaScriptValue`. When a required field reads as JavaScript
`undefined`, generated decode SHALL throw before it calls the field codec. The
message SHALL be `Value for property '<field>' is required, got undefined`,
where `<field>` is the lower-camel JavaScript name. The failure SHALL reach
JavaScript through the normal path for its position: a sync `Error`, an async
rejection, or a failed callback `Invoke()`. Leaves that earlier fields already
decoded SHALL be released once. Explicit `null` on a required field SHALL decode
through the field codec. A field that is not required and has no default SHALL
keep its codec's behavior for `undefined`.

#### Scenario: Missing required field is named
- **GIVEN** a record `CodecUser(string Name, int Age)` is a `[JS]` method
  parameter
- **WHEN** JavaScript passes `{ age: 37 }`
- **THEN** JavaScript SHALL catch an `Error` whose message contains
  `Value for property 'name' is required, got undefined`
- **AND** authored code SHALL NOT run

#### Scenario: Async method rejects on a missing required field
- **GIVEN** an async `[JS]` method takes the same record
- **WHEN** JavaScript passes `{ age: 37 }`
- **THEN** the call SHALL return a promise that rejects with an `Error` whose
  message contains `Value for property 'name' is required`
- **AND** the call SHALL NOT throw synchronously

#### Scenario: Nullable and JavaScriptValue fields stay optional
- **GIVEN** records with an `int? LuckyNumber` field and a `JavaScriptValue
  Value` field, neither with a default
- **WHEN** JavaScript omits each field
- **THEN** `LuckyNumber` SHALL decode as `null`
- **AND** `Value` SHALL hold a JavaScript `undefined` value

#### Scenario: Earlier leaf is released when a later required field is missing
- **GIVEN** a record `CountedBuffer(ArrayBuffer Buffer, int Count)` is a `[JS]`
  method parameter
- **WHEN** JavaScript passes `{ buffer: b }`
- **THEN** the call SHALL fail with the required-field error naming `count`
- **AND** the decoded buffer SHALL be released exactly once

### Requirement: Invalid Records Are Build Diagnostics

The generator SHALL report `EXPOJSI007` at error severity, at the field, with
the message `Record '<record>' field '<field>' <reason>`, for a record field
whose type holds the record itself. The type holds the record when it is the
record, or when any type that its codec decodes holds it: a list element, a
dictionary value, a nullable value, a tuple element, a callback type argument, a
union case payload, or a field of another record. The reason is `of type
'<type>' makes the record contain itself, which generated codecs do not
support`. A record that grows at each step, such as
`Grow<T>(T V, Grow<IReadOnlyList<T>>? Next)`, has no finite codec either. A field
whose type leads to a type with more than 128 type nodes SHALL be the same error,
with the reason `of type '<type>' leads to a type with more than 128 parts, which
generated codecs do not support`. The record of that field does not always contain
itself, so the reason SHALL NOT say that it does. A type node is the type, each
type argument, each array element, and the containing types with their type
arguments. A walk that never repeats a type must reach such a type, because a
finite set of type definitions gives a finite number of types up to a given
size. The first such type SHALL end the whole walk, siblings included, in every
walk over the field types of a record that runs before the codecs resolve: for
callbacks, shared objects, event payloads, union payloads, and the cycle check.
The walk SHALL stop at a cost of at most 128 nodes per type, also for a type
that doubles at each step, as `Grow<(T, T)>` does, and for a type that grows
through the type arguments of its containing type. A generic record that holds a
different construction of itself, such as `Box<Box<int>>`, SHALL stay valid.

The generator SHALL check the field from the symbols, before any other check of
the field and before it resolves any field codec. This includes a `record
struct` that contains itself and has a default value: it is the C# error CS0523,
but the generator still runs on that code. The generator SHALL NOT emit a codec
for the record, and the using position SHALL report its own unsupported-type
diagnostic. For a record of a referenced assembly, the diagnostic SHALL be at the
use site. A cycle that passes through a
`[Union]` keeps the diagnostics of `### Requirement: Named Unions Decode Cases
In Declaration Order` (`modules-core-codecs.md`), and a cycle in a typed event
payload keeps `EXPOJSI019`.

A JavaScript object can be cyclic, and a recursive record codec would need a
depth rule for it. Generated record codecs therefore support only records of
finite depth.

Generated code is a different class from the record, so it SHALL use only the
members that it can reach. A member is reachable when it is public, or when it
is internal and the record is declared in the module assembly or in an assembly
that gives the module assembly access with `InternalsVisibleTo`. A record field
whose property getter is not reachable, or whose property does not exist in the
compilation, SHALL be a build error: the generator SHALL report `EXPOJSI007`
with the reason `has no property getter that generated code can read`, and SHALL
NOT emit a codec for the record. When the property is missing because a base
record declares it, the reason SHALL be `reads an inherited property, which
generated codecs do not support`. In a typed event payload the record SHALL
instead be reported as `EXPOJSI019`, and in a union case payload as
`EXPOJSI030`, as for a record that contains itself; those reasons do not name the
getter. The codec SHALL use the constructor with the
most parameters among the reachable constructors, so a build and an IDE choose
the same one. A record with no reachable constructor that takes parameters SHALL
have no codec, and the using position SHALL report its own unsupported-type
diagnostic. Every walk that reads the constructor of a record, for callbacks,
shared objects, event payloads, or union payloads, SHALL use the same rule.

#### Scenario: A record contains itself
- **GIVEN** a record `Node(string Name, IReadOnlyList<Node> Children)` is a
  `[JS]` method parameter, and `Node(string Name, Node? Next)` is a `[JS]`
  return value
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI007` for `Children`, and for `Next`, with the
  reason `makes the record contain itself, which generated codecs do not
  support`
- **AND** it SHALL NOT emit a codec for `Node`
- **AND** the parameter and the return value SHALL report their own diagnostics

#### Scenario: A record contains itself through another type
- **GIVEN** records `A(B? X)` and `B(A? Y)`, and `C((C? P, int Q)? X)`
- **WHEN** the generator runs on a method that uses `A` and one that uses `C`
- **THEN** it SHALL report `EXPOJSI007` for `X` of `A`, and for `X` of `C`

#### Scenario: A growing generic record
- **GIVEN** a record `Grow<T>(T V, Grow<IReadOnlyList<T>>? Next)` is used as
  `Grow<int>` as a parameter, a return value, a property type, and an event
  payload
- **WHEN** the generator runs
- **THEN** it SHALL end and report a diagnostic for each position
- **AND** the record SHALL report `EXPOJSI007` for `Next`

#### Scenario: A getter that generated code cannot read
- **GIVEN** a record from a referenced assembly, with a field whose property has
  an internal getter, or is internal or private, and no `InternalsVisibleTo` for
  the module assembly
- **WHEN** a `[JS]` method uses the record as a parameter or a return value, in
  a build or in an IDE project reference
- **THEN** the generator SHALL report `EXPOJSI007` with `Record '<record>' field
  '<field>' has no property getter that generated code can read`, at the use
  site
- **AND** the generated code SHALL have no C# error

#### Scenario: Internal members with access
- **GIVEN** records with an internal constructor, an internal getter, or an
  internal property, declared in the module assembly, or in an assembly that
  gives the module assembly access
- **WHEN** a `[JS]` method uses each record
- **THEN** the generator SHALL report no diagnostic and emit the codec

#### Scenario: Two constructors with different access
- **GIVEN** a record with a public constructor `(Name)` and an internal
  constructor `(Name, Age)`
- **WHEN** the record is declared in another assembly without access for the
  module assembly
- **THEN** the codec SHALL use the public constructor and have no `age` field
- **AND** with access, or in the module assembly, the codec SHALL use the
  internal constructor and have the `age` field

#### Scenario: A record whose only constructor is out of reach
- **GIVEN** a record from a referenced assembly with one internal constructor and
  no access for the module assembly
- **WHEN** a `[JS]` method uses it as a parameter, and as a return value
- **THEN** the generator SHALL report `EXPOJSI001`, and `EXPOJSI002`
- **AND** it SHALL NOT emit a codec for the record

#### Scenario: A record grows in more than one way
- **GIVEN** `Grow<T>(Grow<IReadOnlyList<T>>? A, Grow<Box<T>>? B)`,
  `Grow<T>(T V, Grow<(T, T)>? Next)`, and `Inner(string N,
  Outer<IReadOnlyList<T>>.Inner? Next)` declared in `Outer<T>`
- **WHEN** the generator runs on a method that uses each one as a parameter, a
  return value, a property, a constant, a callback type argument, an event
  payload, and a union case payload
- **THEN** it SHALL end in each position within the time of a normal run, and
  report the diagnostics of that position

#### Scenario: A struct contains itself and has a default
- **GIVEN** `record struct Node(string Name, Node Next = default)`
- **WHEN** the generator runs on a method that uses `Node`
- **THEN** it SHALL end and report `EXPOJSI007` for `Next` with the reason that
  the record contains itself

#### Scenario: A generic record holds a different construction of itself
- **GIVEN** a record `Box<T>(T Value)` and a parameter of type `Box<Box<int>>`
- **WHEN** the generator runs
- **THEN** it SHALL report no diagnostic and emit the codec

### Requirement: String Enums Cross As Declared JavaScript Values

The effective representation of an enum at a codec position SHALL be the
usage-level `[JSEnum]` on the parameter or return value when present, else the
enum type's `[JSEnum]` when present, else `String`. The usage-level attribute
SHALL apply to the enum inside `Nullable<TEnum>` at that position, and a return
attribute SHALL apply to the result of a `Task<T>` return value, with or without
`Nullable<TEnum>` inside it. It SHALL NOT reach into a collection, record,
tuple, callback, event, or union. A usage-level `[JSEnum]` stops at a tuple, as
it stops at a record field or a list element, because the shape key of a tuple
carries no enum representation, and an element codec depends only on the element
type.

Each member of a string enum SHALL have one JavaScript string: the `Value` of
its `System.Runtime.Serialization.EnumMemberAttribute` when the attribute sets
`Value`, otherwise its C# member name verbatim. The generator SHALL read these
strings at build time, from source or from metadata, and SHALL emit one private
codec per string enum in each provider. The codec SHALL use constant `switch`
expressions only, with no runtime reflection, `Enum.TryParse`,
`Enum.IsDefined`, or `Enum.ToString`.

Decode SHALL accept exactly the declared strings, compared by ordinal and
case-sensitively. Any other string SHALL throw `ArgumentException` with the
message below, where the received and declared strings appear verbatim, the
declared strings are in declaration order, and `<Enum>` is the enum's full C#
name without `global::`, with `.` before a nested enum:

`'<value>' is not a valid <Enum> value. It must be one of: '<s1>', '<s2>', ...`

A value that is not a string SHALL fail as it does for `string`. Encode SHALL
produce the member's declared string. A value that names no member, including a
`[Flags]` combination, SHALL throw `InvalidOperationException` with the message
`<number> is not a member of <Enum>, so it has no JavaScript value.`, where the
number is the underlying value in the invariant culture. JavaScript SHALL
receive these errors as catchable `Error`s with the `code` `ERR_UNEXPECTED` from
sync members, and as rejected promises from async members.

The generated enum codec SHALL compose in every codec position where an enum is
accepted, SHALL hold no leaves, and SHALL ignore the runtime context. As a union
payload, a string enum SHALL have the kind `String`; a string it does not
declare SHALL fail that case's attempt, so decoding moves to the next case.

#### Scenario: Declared strings cross both ways
- **GIVEN** `enum DigestAlgorithm { MD5, [EnumMember(Value = "SHA-1")] SHA1 }`
  and `[JS] DigestAlgorithm Echo(DigestAlgorithm algorithm)`
- **WHEN** JavaScript calls `echo('SHA-1')` and `echo('MD5')`
- **THEN** authored code SHALL receive `SHA1` and `MD5`
- **AND** JavaScript SHALL receive `'SHA-1'` and `'MD5'`

#### Scenario: Only declared strings decode
- **GIVEN** the same enum
- **WHEN** JavaScript passes `'SHA1'`, `'sha-1'`, `' SHA-1'`, `'1'`, or `1`
- **THEN** the call SHALL throw a catchable `Error` with `code`
  `ERR_UNEXPECTED` before authored code runs
- **AND** for each string, the message SHALL contain the received string,
  `DigestAlgorithm`, `'MD5'`, and `'SHA-1'`

#### Scenario: Number strings no longer decode plain enums
- **GIVEN** `enum Mode { Slow, Fast }` with no attributes
- **WHEN** JavaScript passes `'Fast'` and then `'0'`
- **THEN** `'Fast'` SHALL decode to `Mode.Fast`
- **AND** `'0'` SHALL throw a catchable `Error`

#### Scenario: A value with no member does not encode
- **GIVEN** a method that returns `(DigestAlgorithm)42`, and a method that
  returns the `[Flags]` combination `Upper | Spaced` of a string enum
- **WHEN** JavaScript calls them
- **THEN** each call SHALL throw a catchable `Error` whose message contains the
  number (`42`, `3`) and the enum's name

#### Scenario: Async functions reject for a bad string
- **GIVEN** `[JS] Task<string> HashAsync(DigestAlgorithm algorithm)`
- **WHEN** JavaScript calls it with `'MD2'`
- **THEN** it SHALL return a rejected promise and SHALL NOT throw synchronously

#### Scenario: Declared strings in composite positions
- **GIVEN** echo methods for `record Options(DigestAlgorithm Algorithm)`,
  `IReadOnlyList<DigestAlgorithm>`, `DigestAlgorithm?`, and
  `Dictionary<string, DigestAlgorithm>`
- **WHEN** JavaScript passes `{ algorithm: 'SHA-1' }`, `['SHA-1', 'MD5']`,
  `'SHA-1'`, `null`, and `{ a: 'SHA-1' }`
- **THEN** each call SHALL return the same JavaScript value it received, with
  the declared strings
- **AND** `null` SHALL reach authored code as `null`

#### Scenario: Declared strings in other positions
- **GIVEN** a `DigestAlgorithm` property, a getter-only constant, an async
  method returning `Task<DigestAlgorithm>`, a callback that receives a
  `(DigestAlgorithm, int)` argument tuple and returns a `DigestAlgorithm`, a
  typed event whose payload is a `DigestAlgorithm` and one whose payload record
  has a `DigestAlgorithm` field, and a shared object whose constructor, method,
  and property take or return `DigestAlgorithm`
- **WHEN** each crosses with the member `SHA1`
- **THEN** JavaScript SHALL see `'SHA-1'` in each, and `'SHA-1'` passed from
  JavaScript SHALL reach authored code as `SHA1`

#### Scenario: Defaults are members
- **GIVEN** `[JS] DigestAlgorithm Pick(DigestAlgorithm algorithm = DigestAlgorithm.SHA1)`
  and `record Settings(string Label, DigestAlgorithm Algorithm = DigestAlgorithm.SHA1)`
- **WHEN** JavaScript omits the argument and the field
- **THEN** authored code SHALL receive `SHA1`, rendered as a cast of its
  underlying value and never decoded from a string
- **AND** JavaScript SHALL receive `'SHA-1'` back

#### Scenario: String enums as union payloads
- **GIVEN** a union with cases `Algorithm(DigestAlgorithm)`,
  `Output(DigestEncoding)` where `DigestEncoding` declares `'hex'` and
  `'base64'`, and `Text(string)`
- **WHEN** JavaScript passes `'SHA-1'`, `'hex'`, and `'SHA1'`
- **THEN** they SHALL decode as `Algorithm(SHA1)`, `Output(Hex)`, and
  `Text("SHA1")`
- **AND** a union with only the two enum cases SHALL reject `'nope'` with
  `UnionCaseMismatchException` whose cause is the `DigestEncoding` decode error

#### Scenario: Number enums do not change
- **GIVEN** `[JSEnum(EnumRepresentation.Number)] enum Level { [EnumMember] Low = 1, High = 2 }`
- **WHEN** JavaScript passes `2`
- **THEN** authored code SHALL receive `Level.High` and JavaScript SHALL receive
  `2` back

#### Scenario: Usage-level representation stops at a tuple
- **GIVEN** an enum `Color` with no `[JSEnum]` and a parameter
  `[JSEnum(EnumRepresentation.Number)] (Color, int)? pair`
- **WHEN** JavaScript passes `['Red', 1]`
- **THEN** authored code SHALL receive `(Color.Red, 1)`
- **AND** the generator SHALL report no diagnostic, as for the attribute on
  `IReadOnlyList<Color>`

#### Scenario: One codec per enum per provider
- **GIVEN** two modules and a shared object in one assembly that all use
  `DigestAlgorithm` in several positions
- **WHEN** the project is compiled
- **THEN** the provider SHALL contain exactly one generated codec for
  `DigestAlgorithm`
- **AND** it SHALL contain no `Enum.TryParse` or `Enum.IsDefined`

#### Scenario: An enum from a referenced assembly
- **GIVEN** a string enum with `[EnumMember(Value = "SHA-1")]` declared in a
  referenced assembly
- **WHEN** a module in the consuming project uses it
- **THEN** the generated codec SHALL use `'SHA-1'`, read from metadata

### Requirement: Invalid String Enum Declarations Are Build Diagnostics

The generator SHALL report, at error severity, for each enum that reaches a
codec position, including a union payload and a typed event payload:
`EXPOJSI033` for an `EnumMember` `Value` that is `null`, empty, or holds a lone
surrogate, for an `EnumMember` `Value` on an enum whose own `[JSEnum]` is
`Number`, and, at the parameter or return value, for a usage-level
`[JSEnum(EnumRepresentation.Number)]` on an enum where a member sets `Value`;
`EXPOJSI034` for two members of a string enum that cross as the same string by
ordinal comparison; `EXPOJSI035` for two members of a string enum with the same
underlying value. `[EnumMember]` without `Value` SHALL NOT be reported. The
string checks (an invalid `Value`, `EXPOJSI034`, and `EXPOJSI035`) SHALL run
only where the enum crosses as a string, so a number enum MAY alias members.

A diagnostic about a member of an enum declared in the compiling assembly SHALL
be reported at the member. For an enum from a referenced assembly it SHALL be
reported at the using parameter, return, property, record field, or event, and
SHALL name the enum's assembly. A pair diagnostic SHALL be reported at the later
member and name the earlier one, and a pair with the same underlying value SHALL
report only `EXPOJSI035`. The provider SHALL report equal diagnostics with these
IDs (same ID, location, and arguments) once, so each is reported once per
declaration however many positions use the enum, and once per using position
for an enum from a referenced assembly. The `[Union]` declaration pipeline SHALL
NOT report them; a union case whose payload is such an enum SHALL report
`EXPOJSI030` with a reason that names the enum and these IDs. An enum with any
of these errors SHALL resolve to no codec where the error applies, so the using
position SHALL also report its existing unsupported-type diagnostic, and no
binding SHALL be emitted for it.

#### Scenario: Invalid values report EXPOJSI033
- **GIVEN** string enum members with `[EnumMember(Value = "")]`,
  `[EnumMember(Value = null)]`, and `[EnumMember(Value = "\uD800")]`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI033` once for each member, naming
  the enum, the member, and the reason

#### Scenario: Values on a number enum report EXPOJSI033
- **GIVEN** `[JSEnum(EnumRepresentation.Number)] enum Level { [EnumMember(Value = "low")] Low }`
  used by a method
- **AND** a string enum with `[EnumMember(Value = "SHA-1")]` used by a parameter
  with `[JSEnum(EnumRepresentation.Number)]`
- **WHEN** the project is compiled
- **THEN** the generator SHALL report `EXPOJSI033` at `Low` and at the parameter
- **AND** a parameter of `Level` with `[JSEnum(EnumRepresentation.String)]`
  SHALL still have no codec, and a string parameter of the string enum SHALL
  still bind

#### Scenario: Duplicate strings report EXPOJSI034
- **GIVEN** `enum E { [EnumMember(Value = "B")] A, B }`
- **WHEN** a method uses `E`
- **THEN** the generator SHALL report `EXPOJSI034` once, naming `A`, `B`, and
  `"B"`

#### Scenario: Aliased members report EXPOJSI035
- **GIVEN** `enum Mode { Slow, Fast, Default = Fast }` as a string enum
- **WHEN** a method uses `Mode`
- **THEN** the generator SHALL report `EXPOJSI035` once, naming `Fast`,
  `Default`, and the value `1`
- **AND** the same enum with `[JSEnum(EnumRepresentation.Number)]` SHALL report
  nothing, unless a parameter uses it with
  `[JSEnum(EnumRepresentation.String)]`

#### Scenario: One report for many uses
- **GIVEN** an enum with a duplicate string, used by two modules, a record
  field, a list, a union payload, and a shared-object method
- **WHEN** the project is compiled
- **THEN** `EXPOJSI034` SHALL be reported exactly once

#### Scenario: A bad enum from a referenced assembly
- **GIVEN** a referenced assembly declares a string enum with two members that
  share one string
- **WHEN** a consuming module uses it as a parameter
- **THEN** the generator SHALL report `EXPOJSI034` at the parameter, naming the
  enum and its assembly
- **AND** the parameter SHALL report `EXPOJSI001`, and no binding SHALL be
  emitted for the method

#### Scenario: A bad enum as a union payload
- **GIVEN** a union case `Pick(Bad Value)` where `Bad` has a duplicate string
- **WHEN** a method uses the union
- **THEN** the case SHALL report `EXPOJSI030` naming `Bad` and `EXPOJSI034`,
  `EXPOJSI034` SHALL be reported once, and the method SHALL report `EXPOJSI001`
- **AND** when no member uses the union, only `EXPOJSI030` SHALL be reported

### Requirement: Tuples Cross As JavaScript Arrays And Objects

A tuple value SHALL be a `System.ValueTuple` type with two or more elements, in
tuple syntax or in the long generic form. A tuple in which no element has a name
SHALL encode to a JavaScript array with one item per element, in order, and
SHALL decode only from a JavaScript array of exactly that length. A tuple in
which every element has a name SHALL encode to a JavaScript object with one own
property per element, in element order, and SHALL decode from a JavaScript
object by those property names. The property name SHALL be the lower-camel form
of the element name, the rule of
`### Requirement: Generated Record Codecs Use Lower-Camel JavaScript Fields`.
There SHALL be no upper bound on the element count.

Generated bindings SHALL accept a tuple wherever an ordinary codec is accepted:
parameters, returns, async results, `[JS]` properties, `[Constant]` properties
(when the tuple holds no leaf and no shared object), record fields, list
elements, dictionary values, `Nullable<T>`, callback results, elements of a
callback argument list, typed event payloads, shared-object constructors and
members, and `[Union]` case payloads. An element SHALL be any type with an
ordinary encode-capable codec, including another tuple, a record, a list, a
dictionary, a nullable type, a union, a concrete shared-object class, and a leaf
type.

The generator SHALL emit one private codec per tuple shape in each provider. The
shape SHALL be the fully qualified C# type text of the tuple with its nullable
reference annotations and the element names of the tuple and of every tuple
nested in it. Two tuples that differ only in element names at any depth, or only
in nullable reference annotations, SHALL have two codecs. The codec type name
SHALL have the same length for every tuple, and SHALL be a function of the shape
alone. The name SHALL be `TupleCodec_` followed by the first 16 bytes of the
SHA-256 of the shape's UTF-8 text, as 32 uppercase hexadecimal characters. Two
shapes SHALL never share a codec. The codec SHALL call each element codec
directly with the runtime and the context, SHALL read and build elements by
position, and SHALL use no reflection, no `ITuple`, no `object` values, and no
new ABI entry.

One generated codec per shape covers arrays and objects with one emission path
and keeps element names in the generated text. A library family of generic tuple
codecs would need one public type per arity next to the callback argument
codecs, could not go past a fixed arity, and could not know element names.

The shape is the codec type-argument text of the tuple because it already keeps
element names at every depth and nullable reference annotations. Two tuples of
one CLR type, such as `(int A, int B)` and `(int C, int D)`, cross with
different property names, and `(string, int)` and `(string?, int)` use different
element codecs, so either difference needs its own codec. The fully qualified
record text drops nullable annotations and would merge the second pair.

The codec name is a digest because the name is fixed while one module is
analyzed, before the provider sees the others, so it can depend only on the
shape. The record naming scheme writes four characters per character of the type
text and passes the 512-character identifier limit (CS0645) for a long tuple.
`string.GetHashCode` is not stable between runs. The provider removes duplicates
by the full shape text, so two shapes with one digest fail the build with CS0102
instead of sharing a codec.

Property names use the lower-camel rule of record fields, so a labeled tuple and
a record with the same members give the same JavaScript object. Swift uses
labels verbatim; Swift labels are lower camel by convention, and C# tuple names
are often Pascal case.

An unlabeled tuple decode SHALL fail for a value that is not an array with the
error of the array conversion, and for an array of another length with
`ArgumentException` and the message
`Expected an array of <n> elements for '<tuple>', but got <m> elements`, where
`<tuple>` is the tuple type in C# minimal form, the form of the union mismatch
message. A labeled tuple decode SHALL read each property once and SHALL ignore
other properties. An element whose type is not nullable and not
`JavaScriptValue` is required: `undefined` SHALL throw `ArgumentException` with
`Value for property '<name>' is required, got undefined` before the element
codec runs. Every other element SHALL go to its codec. A tuple element has no
default value. A non-nullable tuple SHALL fail for `null` and `undefined`;
`Nullable<T>` of a tuple SHALL decode both to `null`.

A missing required property fails with the record message before the element
codec runs, so the error names the property. Passing `undefined` to every
element codec, as Swift does, accepts and rejects the same values with a less
useful message. The length error is an `ArgumentException`, as other bad
argument values are; `InvalidOperationException` is for shared-object state
errors.

`JavaScriptCallback<TArgs, TResult>` SHALL keep `TArgs` as an argument list:
each element of `TArgs` is one JavaScript argument, and names on `TArgs` SHALL
have no effect and report no diagnostic. A tuple that is an element of `TArgs`,
or the callback result, is a value under this requirement.

Names on a callback's `TArgs` are ignored because JavaScript arguments have no
names, and the names still help the C# author.

A tuple SHALL hold leaves when an element does. Its codec SHALL then follow
`### Requirement: Codecs Release Leaves Through One Protocol`
(`modules-core-codecs.md`). A leaf-free tuple SHALL emit no `Release` and no
release `try`.

#### Scenario: Unlabeled tuple is an array
- **GIVEN** `(string, int) Swap((int, string) pair)`
- **WHEN** JavaScript calls `swap([1, 'a'])`
- **THEN** `JSON.stringify` of the result SHALL equal `["a",1]`
- **AND** `Array.isArray` of the result SHALL be `true`

#### Scenario: Labeled tuple is an object with lower-camel names
- **GIVEN**
  `(double X, double Y) Scale((double X, double Y) point, double factor)`
- **WHEN** JavaScript calls `scale({ x: 1, y: 2 }, 3)`
- **THEN** `JSON.stringify` of the result SHALL equal `{"x":3,"y":6}`
- **AND** decode SHALL NOT read a `X` or `Y` property

#### Scenario: Long form and tuple syntax are one type
- **GIVEN** a method takes `ValueTuple<int, string>`
- **WHEN** JavaScript passes `[1, 'a']`
- **THEN** authored code SHALL receive `(1, "a")`

#### Scenario: Two shapes with one CLR type
- **GIVEN** one module has a method that returns `(int A, int B)` and a method
  that returns `(int C, int D)`
- **WHEN** the generator runs and JavaScript calls both
- **THEN** the provider SHALL hold two tuple codecs
- **AND** the results SHALL be `{"a":1,"b":2}` and `{"c":1,"d":2}`
- **AND** a generic record `Box<T>(T Value)` used as `Box<(int A, int B)>` and
  `Box<(int C, int D)>` SHALL have two record codecs with the same two shapes

#### Scenario: Long tuple of long type names
- **GIVEN** a tuple of nine fully qualified record types, each with a type name
  of about 100 characters
- **WHEN** the generator runs and the output compiles
- **THEN** the tuple codec type name SHALL be `TupleCodec_` and 32 hex
  characters

#### Scenario: Wrong array length
- **GIVEN** a `(int, string)` parameter
- **WHEN** JavaScript passes `[1]`, `[1, 'a', 2]`, and `[]`
- **THEN** each call SHALL fail with a catchable JavaScript error whose message
  contains
  `Expected an array of 2 elements for '(int, string)', but got 1 elements`,
  then `got 3 elements`, then `got 0 elements`
- **AND** authored code SHALL NOT run

#### Scenario: Value is not an array
- **GIVEN** a `(int, string)` parameter
- **WHEN** JavaScript passes `{ 0: 1, 1: 'a' }`, `'ab'`, and `3`
- **THEN** each call SHALL fail with a catchable JavaScript error whose message
  contains `Value is not an array.`

#### Scenario: Labeled tuple property is missing
- **GIVEN** a `(double X, double? Y)` parameter
- **WHEN** JavaScript passes `{ x: 1 }` and `{ y: 2 }`
- **THEN** the first SHALL decode with `Y` as `null`
- **AND** the second SHALL fail with a message that contains
  `Value for property 'x' is required, got undefined`

#### Scenario: Nullable tuple
- **GIVEN** `(int, int)? Maybe((int, int)? pair)` that returns its input
- **WHEN** JavaScript passes `null`, `undefined`, and `[2, 3]`
- **THEN** the results SHALL be `null`, `null`, and `[2,3]`

#### Scenario: Nine elements
- **GIVEN** a method takes and returns a tuple of nine `int` elements
- **WHEN** JavaScript passes an array of nine numbers
- **THEN** the result SHALL be the same nine numbers in order
- **AND** an array of eight numbers SHALL fail with the length error

#### Scenario: Tuples nest in both directions
- **GIVEN** a method takes `IReadOnlyList<(string Name, (int, int) Range)>` and
  a method returns `IReadOnlyDictionary<string, (int, int)?>`
- **WHEN** JavaScript passes `[{ name: 'a', range: [1, 4] }]` and reads
  `{ a: [1, 2], b: null }`
- **THEN** every level SHALL decode and encode with its own shape

#### Scenario: Tuple in every position
- **GIVEN** a labeled tuple is a record field, a `[JS]` property with a setter,
  a sync return, a `Task` result, a typed event payload on a module and on a
  shared object, a callback result, a shared-object constructor parameter, and a
  shared-object method parameter
- **WHEN** JavaScript passes and receives values through each position
- **THEN** each position SHALL use the object shape with lower-camel names

#### Scenario: Callback argument list stays a list
- **GIVEN** `JavaScriptCallback<(int, int), int>` and
  `JavaScriptCallback<ValueTuple<(int, int)>, int>`
- **WHEN** C# invokes each with the values `1` and `2`
- **THEN** the first JavaScript function SHALL receive two arguments, `1` and
  `2`
- **AND** the second SHALL receive one argument, the array `[1, 2]`

#### Scenario: Names on a callback argument list are ignored
- **GIVEN** `JavaScriptCallback<(string Path, int Size), bool>`
- **WHEN** the generator runs and C# invokes the callback
- **THEN** the generator SHALL report no diagnostic
- **AND** JavaScript SHALL receive two positional arguments

#### Scenario: Tuple with a buffer releases once
- **GIVEN** a method takes `(ArrayBuffer, int)` and returns it
- **WHEN** JavaScript passes `[buffer, 1]`
- **THEN** the decoded lease SHALL release exactly once after the call
- **AND** the returned array SHALL hold the same buffer

#### Scenario: Later element decode fails
- **GIVEN** a `(ArrayBuffer, int)` parameter
- **WHEN** JavaScript passes `[buffer, 'x']`
- **THEN** the buffer lease SHALL release exactly once
- **AND** the call SHALL fail through the catchable JavaScript error path

#### Scenario: Leaf-free tuple has no release code
- **GIVEN** a module that uses only `(int, string)` and `(double X, double Y)`
- **WHEN** the generator runs
- **THEN** the output SHALL contain no `CodecRelease` call and no `Release`
  method in a tuple codec

### Requirement: Invalid Tuples Are Build Diagnostics

The generator SHALL report `EXPOJSI039` at error severity, at the parameter,
member, or record field that uses the tuple, with the message
`Tuple '<tuple>' cannot cross to JavaScript: <reason>`, for a
`System.ValueTuple` value with no elements, with one element, with names on some
elements but not all, with two element names that give the same lower-camel
JavaScript name, or with an element whose type contains a delegate. The delegate
reason is `element '<name>' uses delegate type '<type>', which is supported only
as a method or constructor parameter`, where `<name>` is the element name, or
`Item<n>` for an unlabeled tuple; the walk is the one of `### Requirement:
Delegate Shapes And Positions Are Build Diagnostics`
(`modules-core-callbacks.md`). An equal `EXPOJSI039` SHALL be reported once.
Such a tuple
SHALL have no codec, and the using position SHALL also report its existing
unsupported-type diagnostic. Typed event analysis SHALL pass `EXPOJSI039`
through to the build when its own payload check accepts the payload. In a
`[Union]` case payload, the invalid tuple SHALL be reported only as `EXPOJSI030`
for the case, under
`### Requirement: Named Unions Decode Cases In Declaration Order`
(`modules-core-codecs.md`). `System.Tuple<...>` and `KeyValuePair<,>` SHALL stay
unsupported types. `ValueTuple` and `ValueTuple<T>` SHALL stay valid as the
`TArgs` of `JavaScriptCallback<TArgs, TResult>`.

The generator SHALL check the tuple shape before it resolves element codecs, so
a tuple with an invalid shape and an element type with no codec SHALL report
`EXPOJSI039`. The delegate element is checked after the whole shape and before
the element codecs, so a tuple with a wrong shape and a delegate element reports
the shape reason, and no delegate codec resolves for a tuple element. A tuple is
a value like a record, so a delegate element follows the record-field rule. The
shape reason is what the author has to fix first, and it needs
no codec work. A tuple with a valid shape whose element type has no ordinary
encode-capable codec SHALL report only the unsupported-type diagnostic of the
position.

A partly named tuple has no clear JavaScript shape. Treating it as unlabeled
would drop a name the author wrote with no message. Zero and one element tuples
are not values because C# has no tuple syntax for fewer than two elements (error
CS8124), and upstream Swift needs two or more elements.

One diagnostic ID with a reason keeps the rule in one place. A union case
payload reports the reason through `EXPOJSI030` instead, because a union is
checked once per declaration, also when no member uses it, while `EXPOJSI039` is
reported at a using position.

#### Scenario: A tuple element holds a delegate
- **GIVEN** a method parameter of type `(int, Action)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` with `element 'Item2' uses delegate type
  'global::System.Action', which is supported only as a method or constructor
  parameter`
- **AND** the parameter SHALL report `EXPOJSI001`

#### Scenario: One element
- **GIVEN** a method returns `ValueTuple<int>`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` with
  `it has one element; a tuple value needs two or more`

#### Scenario: Partly named
- **GIVEN** a parameter of type `(int a, int)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` with
  `it names some elements but not all; name every element to cross as an object, or none to cross as an array`

#### Scenario: Names collide in JavaScript
- **GIVEN** a parameter of type `(int Width, int width)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` with
  `elements 'Width' and 'width' both cross to JavaScript as "width"`

#### Scenario: Invalid tuple in a record field used twice
- **GIVEN** a record with a field of type `(int a, int)` and two methods that
  take the record
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` once, at the field

#### Scenario: Invalid shape wins over an element with no codec
- **GIVEN** a parameter of type `(int a, decimal)`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` for the partly named tuple
- **AND** it SHALL also report the unsupported-parameter diagnostic

#### Scenario: Element has no codec
- **GIVEN** a parameter of type `(int, decimal)`
- **WHEN** the generator runs
- **THEN** it SHALL report the unsupported-parameter diagnostic for the tuple
  type
- **AND** it SHALL NOT report `EXPOJSI039`

#### Scenario: Invalid tuple in an event payload
- **GIVEN** `[Event] Func<(int a, int), Task>`
- **WHEN** the generator runs
- **THEN** it SHALL report `EXPOJSI039` and the unsupported event payload
  diagnostic
