# Module Authoring Guide

## Overview

This guide walks through writing a .NET-backed Expo module in this repo. It
assumes you know C# and the basic Expo Modules API shape (a native module
exposed to JavaScript through a TypeScript facade), but have never seen this
repo's C# module layer before.

The reference implementation used throughout is `packages/example-module`.
Open it alongside this guide; every section below points at the
concrete file that demonstrates it.

### How it works

The Roslyn generator reads `[ExpoModule]`, `[JS]` and the other attributes at
build time and emits direct-call glue with no runtime reflection. C++ owns JSI,
C# owns module logic, and a C ABI with opaque handles connects them. This guide
describes only the repo-local workflow.

### Differences from upstream

<!-- upstream: expo/expo#53014 docs/pages/modules/v2/overview.mdx -->
Upstream Expo Modules API 2.0 is in beta from SDK 58. This guide follows the
page order of the upstream docs. These parts of the C# API differ from
upstream:

- Lower-camel `[JS]` names. See `### Functions` and `### Naming conventions`
  under `## Modules`.
- Constants: a constant is a getter-only `[JS]` property marked `[Constant]`.
  C# has no implicit constant and rejects a constant whose type holds a leaf or
  a shared object. See `### Constants` under `## Modules`.
- Event names drop the `On` prefix as upstream does, but lowercase only the
  first character after it: `OnURLChange` sends `uRLChange`, as Kotlin does,
  where Swift sends `urlChange`. See `## Events`.
- Unions are `[Union]` abstract records with nested case records, and an
  integer case takes only whole numbers when a later number case exists. See
  `## Unions`.
- Errors: a plain exception gives an `Error` with the `code` `ERR_UNEXPECTED`,
  and `error.message` carries the cause chain in the iOS format. See
  `## Errors`.
- Attributes (`[OnCreate]`, `[OnDestroy]`) take the place of overridable
  methods. See `## Syntax mapping: C# and Swift and Kotlin`.
- There are no generated TypeScript types. See `## Tooling`.

`## Feature support` lists every upstream feature with its Swift, Kotlin and C#
status.

## Get started

### Requirements

A module project targets .NET `net10.0`, as the `<TargetFramework>` element in the
project file below shows.

### Project layout

> **Note**: This section describes the current repo-local workflow — module
> packages living inside this monorepo. Authoring modules as standalone
> libraries in separate repos, or as app-local modules, is a planned future
> workflow and is not supported yet.

A dotnet Expo module package lives at `packages/<name>/dotnet/<AssemblyName>/`
next to its JavaScript facade in `packages/<name>/src/`. The module project is
a plain SDK-style csproj that references `Expo.ModulesCore` (which pulls in
`Expo.JSI`) and wires up the Roslyn source generator:

```xml
<!-- packages/example-module/dotnet/ExampleModule/ExampleModule.csproj -->
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="../../../expo-modules-dotnet/managed/packages/Expo.JSI/Expo.JSI.csproj" />
    <ProjectReference Include="../../../expo-modules-dotnet/managed/packages/Expo.ModulesCore/Expo.ModulesCore.csproj" />
    <ProjectReference
      Include="../../../expo-modules-dotnet/managed/packages/Expo.ModulesCore.Generator/Expo.ModulesCore.Generator.csproj"
      Condition="'$(PublishAot)' != 'true'"
      OutputItemType="Analyzer"
      ReferenceOutputAssembly="false" />
    <Analyzer
      Include="../../../expo-modules-dotnet/managed/packages/Expo.ModulesCore.Generator/bin/Debug/netstandard2.0/Expo.ModulesCore.Generator.dll"
      Condition="'$(PublishAot)' == 'true'" />
  </ItemGroup>

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <GenerateRuntimeConfigurationFiles>true</GenerateRuntimeConfigurationFiles>
    <AssemblyName>ExampleModule</AssemblyName>
    <RootNamespace>ExampleModule</RootNamespace>
  </PropertyGroup>

  <PropertyGroup Condition="'$(PublishAot)' == 'true'">
    <NativeLib>Shared</NativeLib>
  </PropertyGroup>

</Project>
```

The generator reference is conditioned on `PublishAot`: normal builds pull in
the generator as a live analyzer project, while NativeAOT publishes use the
generator's prebuilt DLL so the analyzer itself does not need to be
AOT-compiled. See `docs/specs/dotnet-autolinking.md` for why the aggregator
build (not this csproj) is the actual NativeAOT publish unit.

### Autolinking metadata

`expo-module.config.json` at the package root declares the dotnet platform and
points at the csproj(s):

```json
// packages/example-module/expo-module.config.json
{
  "platforms": ["dotnet"],
  "dotnet": {
    "projects": [
      {
        "path": "dotnet/ExampleModule/ExampleModule.csproj",
        "assemblyName": "ExampleModule"
      }
    ]
  }
}
```

The `expo-modules-dotnet-autolinking` CLI's `resolve` command walks app
dependencies for packages that declare `"dotnet"` in `platforms`, and `generate`
turns the resolved manifest into a single app-level `ExpoDotnetHost` aggregator
project referencing every resolved module. A package without `"dotnet"` in
`platforms` is skipped, and a `dotnet.projects[].path` that does not exist on
disk fails `resolve`/`generate` with an error naming the package and path. See
`packages/expo-modules-dotnet-autolinking/README.md` and
`docs/specs/dotnet-autolinking.md` for the full contract.

A module that reads the app's public Expo config sets `"appConfig": true` under
`dotnet`. On Windows and macOS, the CLI then stages the config as `app.config`
next to the managed artifacts, computed like upstream `expo-constants`, and
the module reads it from `context.AppMetadata.ResourcesDirectory`. The app needs
`expo-constants` among its dependencies. See
`### Requirement: Staging Writes The App Config For Modules That Declare It`
(`dotnet-autolinking.md`).

### Replacing an upstream package on Windows

A module that implements the full native shape of an upstream Expo package can
declare that it replaces the upstream native-accessor file. Upstream code then
reaches the .NET module on Windows, when the app opts in:

```json
// packages/expo-asset-dotnet/expo-module.config.json
{
  "platforms": ["dotnet"],
  "dotnet": {
    "projects": [
      {
        "path": "dotnet/ExpoAssetDotnet/ExpoAssetDotnet.csproj",
        "assemblyName": "ExpoAssetDotnet"
      }
    ],
    "substitutions": [
      {
        "package": "expo-asset",
        "versionRange": "~12.0.13",
        "accessor": "build/ExpoAsset.js",
        "replacement": "src/index.ts"
      }
    ]
  }
}
```

`accessor` is the upstream file that calls `requireNativeModule`, relative to
the upstream package. `replacement` is your entry point, and it must export
what that file exports. Declare only the upstream versions whose native shape
your module matches in full. The app selects substitutions in its Metro config:

```javascript
// metro.config.js
const { makeMetroConfig } = require('expo-desktop-metro-config');
const { withDotnetModules } = require('expo-modules-dotnet/metro');

module.exports = withDotnetModules(makeMetroConfig(__dirname), {
  substitute: ['expo-asset'],
});
```

Only Windows resolution changes. When Metro starts, the wrapper checks that the
installed upstream version is in `versionRange` and that the accessor file
exists. See `### Requirement: Windows Apps Opt In To Substitutions Through Metro`
(`dotnet-autolinking.md`).

### First module

A module is a class attributed with `[ExpoModule("Name")]`. Methods exposed to
JavaScript are attributed with `[JS]` (optionally `[JS("jsName")]` to rename):

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
using Expo.ModulesCore;

namespace ExampleModule;

[ExpoModule("ExampleModule", Classes = new[] { typeof(ExampleCounter) })]
public sealed partial class ExampleMathModule : Module
{
  public ExampleMathModule(DotnetRuntimeContext context)
      : base(context)
  {
  }
// ...
  [JS]
  public double Add(double a, double b)
  {
    return a + b;
  }

  [JS]
  [Constant]
  public bool Ready => true;
// ...
  [JS]
  public ExampleUserSummary DescribeUser(ExampleUser user)
  {
    return new ExampleUserSummary(user.Name, user.Age, $"{user.Name} is {user.Age}");
  }
// ...
}

public readonly record struct ExampleUser(string Name, int Age);

public readonly record struct ExampleUserSummary(string Name, int Age, string Summary);
```

The Roslyn generator (`Expo.ModulesCore.Generator`) reads these attributes at
compile time and emits direct-call dispatch glue; there is no runtime
reflection on the hot path. The module class must be `partial` so the
generator can add its registration members. With parameterless `[JS]`, the
JavaScript name lowercases the first C# character: `Add` becomes `add`,
`DescribeUser` becomes `describeUser`, and `Ready` becomes `ready`. Use
`[JS("ExactName")]` only when JavaScript should receive that exact name.

### TypeScript facade

The TypeScript side in `packages/<name>/src/` declares the native module shape
and wraps it in an ergonomic public API:

```ts
// packages/example-module/src/index.ts
import {
  DotnetModule,
  DotnetSharedObject,
  requireDotnetModule,
  type EventSubscription,
} from 'expo-modules-dotnet';

export type { EventSubscription } from 'expo-modules-dotnet';

const nativeModule = requireDotnetModule<ExampleModule>('ExampleModule');

export type ExampleUser = {
  age: number;
  name: string;
};

export type ExampleUserSummary = ExampleUser & {
  summary: string;
};

type ExampleModuleEvents = {
  status(payload: string): void;
};

type ExampleCounterEvents = {
  change(value: number): void;
};

/**
 * Shared counter handle: the same instance is visible to C# and JavaScript. Call `release()`
 * when done; using a released counter throws a catchable error.
 */
export declare class ExampleCounter extends DotnetSharedObject<ExampleCounterEvents> {
  constructor(start: number);
  readonly count: number;
  increment(by: number): number;
  incrementAndEmitAsync(by: number): Promise<number>;
}

declare class ExampleModuleType extends DotnetModule<ExampleModuleEvents> {
  ExampleCounter: typeof ExampleCounter;
  add(a: number, b: number): number;
  echoCounter(counter: ExampleCounter): ExampleCounter;
  makeCounter(start: number): ExampleCounter;
  describeUser(user: ExampleUser): ExampleUserSummary;
  divide(dividend: number, divisor: number): number;
  divideAsync(dividend: number, divisor: number): Promise<number>;
  emitStatusAsync(label: string): Promise<void>;
  getMessageAsync(): Promise<string>;
  invertBytes(target: Uint8Array): void;
  joinBytes(first: Uint8Array, second: Uint8Array): ArrayBuffer;
  readonly ready: boolean;
  transformWithCallback(value: string, callback: (value: string) => string): string;
}

export type ExampleModule = ExampleModuleType;

export function add(a: number, b: number): number {
  return nativeModule.add(a, b);
}

export function addStatusListener(listener: (payload: string) => void): EventSubscription {
  return nativeModule.addListener('status', listener);
}
```

`requireDotnetModule` is the dotnet-backed counterpart of Expo's
`requireNativeModule` — it looks up the module by the name passed to
`[ExpoModule("...")]`. Record fields already cross the boundary with
lower-camel JavaScript names, so the facade should declare `name`, `age`, and
`summary` directly. Do not add a PascalCase translation object or rely on a
PascalCase decode fallback.

`DotnetModule` and `DotnetEventEmitter` are type bases, not usable JavaScript
module constructors. Obtain module objects through `requireDotnetModule`, and
do not use `instanceof` with either base because native registry objects do not
inherit their JavaScript prototypes. The event map is explicit until generated
event declarations provide a different authoring input. Release a listener
with the returned subscription's `remove()` method.

## Modules

### Declare a module

<!-- upstream: expo/expo#53016 docs/pages/modules/v2/reference/modules.mdx -->
`[ExpoModule("Name")]` on a `partial` class declares a module. `[ExpoModule]`
without an argument registers the module under the class name, so `MathModule`
registers as `MathModule`.

The `Module` base class is optional. A module without it declares a
parameterless constructor or a constructor that takes `DotnetRuntimeContext`.
Another constructor shape is build error `EXPOJSI003`. `V2MathModule` has no
base class and no constructor.

```csharp
// apps/hermes-console-app/managed/HermesConsoleApp/V2MathModule.cs
using Expo.ModulesCore;

namespace HermesConsoleApp;

[ExpoModule("V2Math")]
internal sealed partial class V2MathModule
{
  [JS("add")]
  public double Add(double a, double b)
  {
    return a + b;
  }
}
```

### Functions

`[JS]` exports a method. The default JavaScript name lowercases the first
character. `[JS("name")]` sets the name.

Two `[JS]` members that resolve to one JavaScript name are build errors
(`EXPOJSI005` for functions, `EXPOJSI016` for members). A C# overload
therefore cannot export one JavaScript function with several shapes.

Omitting a parameter that has a C# default value, or passing `undefined`, uses
the default value. A default can be any C# constant, including an enum member,
`NaN` and `default`, for nullable and non-nullable parameters.

The generated function checks the argument count. The maximum is the number of
parameters. The minimum is the number of parameters minus the trailing run of
parameters that have a default or are nullable (`string?` or `int?`). A call
outside that range throws, and an async function rejects its Promise. The same
rule applies to shared-object methods and constructors.

```csharp
[JS]
public string Greet(string name, string? greeting) => $"{greeting ?? "Hello"}, {name}";
```

JavaScript can call `greet("Ada")`, and `greeting` is `null`. A nullable
parameter before a required parameter stays required, because an argument in the
middle of a call cannot be skipped. The JavaScript `length` of the function is
the minimum. The same holds for a shared-object method and constructor.

Unsupported parameter, return, constructor, method, and property shapes and
duplicate exported names are reported as generator build diagnostics, not
runtime failures.

### Asynchronous functions

A `[JS]` method returning `Task` or `Task<T>` is generated as a
promise-returning JavaScript function instead of a direct-call one:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
  [JS]
  public async Task<string> GetMessageAsync()
  {
    await Task.Yield();
    return "Hello from async C#";
  }
```

Arguments are decoded and captured before the authored method is awaited.
Argument validation/decoding failures, an authored method throwing
synchronously, and a faulted or canceled task all reject the returned
JavaScript Promise instead of throwing synchronously.
The rejection carries the same `code` and `message` as a synchronous throw; see
`## Errors`.

### Properties

Annotate an instance property with `[JS]` to expose an own JavaScript accessor:

```csharp
[JS]
public bool Ready { get; set; }

[JS]
public bool IsReadOnly => true;

[JS("isReady")]
public bool ReadyWithExplicitName => Ready;
```

JavaScript reads and writes these as properties, not functions:

```ts
nativeModule.ready = true;
console.log(nativeModule.ready);
console.log(nativeModule.isReadOnly);
```

The property must be an instance, non-indexed property with a public or
internal getter and a supported codec. `init` accessors are not supported. A
public or internal ordinary setter makes it writable; no setter or an
inaccessible setter makes it read-only. In strict-mode JavaScript, assigning a
getter-only property throws `TypeError`. Getter exceptions and setter codec
failures surface as catchable JavaScript errors.

`JavaScriptValue` properties use the same explicit ownership rule as methods.
The setter receives an invocation-owned wrapper: do not dispose or store that
wrapper. Call `Retain()` if the module needs a copy after the setter returns,
then dispose the retained copy when the module no longer needs it. Disposing a
retained copy after the runtime is torn down is safe and frees only native
memory, so module cleanup code does not need to check whether the runtime is
still alive. Any other use of the copy after teardown fails with an error. A
getter transfers its returned wrapper to generated glue, so return
`stored.Retain()` when the module keeps ownership of `stored`. A getter that
returns a record, list, or dictionary holding a stored wrapper returns a new
value built from `Retain()` copies. `JavaScriptObject` properties follow the
same rules as `JavaScriptValue` properties, with `Retain()` for a stored copy.

### Constants

<!-- upstream: expo/expo#53016 docs/pages/modules/v2/reference/modules.mdx -->
Add `[Constant]` to a getter-only `[JS]` property. The first JavaScript read runs
the getter and stores the value on the JavaScript object as a read-only data
property, so later reads on that object do not call C#. Upstream does the same:
Kotlin `@Constant` and a Swift `lazy var` store the value on the object on the
first read. `ExpoConstantsModule` exposes its values this way:

```csharp
// packages/expo-constants-dotnet/dotnet/ExpoConstantsDotnet/ExpoConstantsModule.cs
  [JS]
  [Constant]
  public string Platform => RequireSupportedPlatform(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

  [JS]
  [Constant]
  public string ExecutionEnvironment => RequireSupportedHostValue("bare");

  [JS]
  [Constant]
  public string SessionId => RequireSupportedHostValue(sessionId);

  [JS]
  [Constant]
  public string? NativeAppVersion => RequireSupportedHostValue(metadata.NativeAppVersion);

  [JS]
  [Constant]
  public string? NativeBuildVersion => RequireSupportedHostValue(metadata.NativeBuildVersion);
```

- A getter that throws caches nothing. JavaScript receives a catchable `Error`,
  and the next read runs the getter again.
- The value is cached on the JavaScript `this`, as upstream iOS does. On a
  module it is an own, enumerable, non-writable property. If `this` is frozen or
  sealed, the read still returns the value and the getter runs again on the
  next read.
- A constant on a shared object is cached on each instance as a non-enumerable
  property, so each instance runs its getter once. If you read it before
  `release()`, it stays readable afterward. A constant that you did not read
  before the release fails like any property.
- There is no implicit constant. A getter-only `[JS]` property without
  `[Constant]` runs its getter on every read, because a getter can return a
  changing value.
- `[Constant]` needs `[JS]` (`EXPOJSI036`), no public or internal setter
  (`EXPOJSI037`), and a type that holds no leaf and no shared object
  (`EXPOJSI038`). A leaf is a `JavaScriptValue`, a `JavaScriptObject`, an
  `ArrayBuffer`, a typed array, or a `DataView`, or a list, record, tuple, or
  union that holds one. A free-form constant is accepted.

### Naming conventions

<!-- upstream: expo/expo packages/expo-sqlite/ios/SQLiteModule.swift; expo/expo packages/expo-crypto/ios/CryptoModule.swift; expo/expo#53016 docs/pages/modules/v2/reference/concurrency.mdx -->
Upstream names an asynchronous function with an Async suffix
(`deleteDatabaseAsync`) and its synchronous twin with a `Sync` suffix
(`deleteDatabaseSync`). Upstream module names carry an `Expo` prefix
(`ExpoCrypto`). In C#, a `Task` method named `GetMessageAsync` already crosses
as `getMessageAsync`, so the .NET and upstream conventions give the same
JavaScript name. New modules follow both conventions. Existing repo modules
keep their names: `ExpoAsset`, `ExponentConstants`, `FileSystem` and
`ExampleModule`.

## Types

### Supported types

Supported parameter and return types, decoded/encoded through generated
compile-time codecs (`Expo.ModulesCore.Codecs`):

- CLR numeric primitives (`int`, `double`, `float`, unsigned integers, and
  friends), including their nullable forms.
- `string`, `bool`.
- String-backed convertible types: `Guid`, `Uri`, `DateTimeOffset`,
  `TimeSpan` — encoded/decoded as JavaScript strings; invalid input throws a
  managed exception that surfaces to JavaScript as a catchable `Error`.
- `Dictionary<string, T>` / `IReadOnlyDictionary<string, T>` where `T` has a
  generated codec, mapped to/from a plain JavaScript object.
- `IReadOnlyList<T>` where `T` has a generated codec, mapped to/from a
  JavaScript array. `List<T>` is not supported. Lists and dictionaries nest in
  each other, in records, in callback types, and in typed event payloads. They
  can hold `JavaScriptValue`, `JavaScriptObject`, `ArrayBuffer`, typed arrays,
  and `DataView`.
- Shared objects, declared as described in `## Shared objects`.
- C# `enum` values. A string enum crosses as each member's C# name, or as the
  `Value` of `[EnumMember]` from `System.Runtime.Serialization` when it is set.
  Matching is exact and case-sensitive. `[JSEnum(EnumRepresentation.Number)]`
  on the enum, or on one parameter or return value, crosses the underlying
  number, and the attribute on the parameter or return value wins. See
  `### Enums`.
- `[Union]` types, for a value that JavaScript passes as one of several shapes.
  See `## Unions`.
- C# tuples with two or more elements. An unlabeled tuple such as
  `(int, string)` crosses as a JavaScript array of exactly that length; a tuple
  with every element named crosses as an object with lower-camel property names.
  See `### Tuples`.
- `JavaScriptValue` directly, for cases the typed codecs don't cover, and
  `JavaScriptObject` for a value that must be a JavaScript object. A
  `JavaScriptObject` accepts every object (a plain object, an array, a
  function, an `ArrayBuffer`, a typed array) and rejects every other value
  before your code runs. See "Leaf ownership" below and
  `docs/specs/managed-jsi-wrappers.md`.
- Free-form values: `object?`, `IReadOnlyList<object?>`,
  `IReadOnlyDictionary<string, object?>`, and `Dictionary<string, object?>`, for
  data whose shape you do not know. They decode to plain managed values and hold
  no handle, so they follow no leaf rule. See `### Free-form values`.
- `Action`, `Action<T1..T8>`, `Func<R>`, `Func<T1..T8, R>`, `Func<..., Task>` and
  `Func<..., Task<R>>` for JS function arguments, each also nullable (parameter
  only; see Closure arguments below).
- `JavaScriptCallback<TResult>` / `JavaScriptCallback<TArgs, TResult>` for
  JS function arguments that you release early with `Dispose` (see Closure
  arguments below). A callback is a parameter type only: it cannot be a return
  value, a collection element, or a record field.
  `JavaScriptCallback<...>?` is accepted as a method or shared-object
  constructor parameter, including with `= null`. JavaScript `null` and
  `undefined` arrive as C# `null`, and a function is retained like a non-null
  callback. Its result and argument types can hold `JavaScriptValue`,
  `JavaScriptObject`, `ArrayBuffer`, typed arrays, `DataView`, and shared
  objects at any depth.

### Free-form values

A free-form parameter, return value, property, record field, list element,
dictionary value, callback argument or result, or event payload has the type
`object?`, `IReadOnlyList<object?>`, `IReadOnlyDictionary<string, object?>`, or
`Dictionary<string, object?>`. A non-nullable `object` rejects `null` and
`undefined` before your code runs; `object?` accepts them. A list or dictionary
of non-nullable `object` in a file with nullable annotations is a build error,
because a free-form container can hold `null` at any depth. `dynamic`,
`object[]`, and `List<object?>` stay unsupported.

Decoding gives these values, at every depth:

| JavaScript value | C# value |
| --- | --- |
| `null`, `undefined` | `null` (a nested `undefined` property is dropped) |
| boolean | `bool` |
| number | `double`, also for a whole number |
| string | `string` |
| array | `List<object?>`, an `undefined` element as `null` |
| plain object | `Dictionary<string, object?>` with ordinal keys |
| function, symbol, bigint, `ArrayBuffer`, typed array, `DataView` | rejected |
| `Date`, `Map`, `Set`, `Error`, boxed primitive, any other built-in object | rejected |

Only the enumerable own string-keyed properties of an object are read, so a
class instance decodes from its fields and an object with a null prototype
decodes. A built-in object is rejected by its `Object.prototype.toString` tag,
also when you add a property to it, so `Object.assign(new Error('x'), { code: 1
})` fails. Convert such a value first: a `Date` with `toISOString()`, a `Map`
with `Object.fromEntries`, a `Set` with `Array.from`. The error names the path
to the value, such as `(path: user.tags[1])`, and a JavaScript error from a
getter or a Proxy trap shows its message after `→ Caused by:`. Nesting deeper
than 64 levels is rejected, which also ends a value that contains itself. The
depth is the only limit: an object that appears in several places is read again
at each place, so a value that doubles at every level (`let v = 1; for (let i =
0; i < 40; i++) v = [v, v];`) has a depth of 40 and needs about 2^40 reads.
`JSON.stringify` behaves the same.

Some values decode with no error, because their tag is `[object Object]`. A
`Promise` decodes from its enumerable own properties. A Proxy over a `Date` or
an `Error` decodes as an empty dictionary. A shared-object instance decodes from
its enumerable own properties, so an instance with none is an empty dictionary.
A Proxy over an array decodes as a list.

Encoding takes `null`, `bool`, `string`, the numeric types `sbyte`, `byte`,
`short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, and `double`,
`IReadOnlyDictionary<string, object?>`, and any list of a reference type
(`List<string>`, `string[]`, `object?[]`, `IReadOnlyList<object?>`). It throws
and names the type for anything else, so these do not encode: a list of a value
type (`List<int>`, `byte[]`), `Dictionary<string, string>`, `decimal`, `char`,
an enum, a record, `DateTimeOffset`, `Guid`, `JavaScriptValue`,
`JavaScriptObject`, and `ArrayBuffer`. A free-form value never holds a handle in
either direction. Use `JavaScriptValue` where you need to pass one through. A
`__proto__` key in a dictionary that you return is not encoded as an own
property: the key sets the prototype of the result instead.

### Enums

<!-- upstream: expo/expo#53016 docs/pages/modules/v2/reference/types.mdx -->
A string enum crosses as the C# member name, so `ImageFormat.Png` crosses as
`"Png"`. To cross as another string, such as one that is not a C# name, set
`[EnumMember(Value = ...)]` from `System.Runtime.Serialization` on the member.
This is the C# form of a Swift raw value:

```csharp
using System.Runtime.Serialization;

public enum DigestAlgorithm
{
  MD5,
  [EnumMember(Value = "SHA-1")]
  SHA1,
  [EnumMember(Value = "SHA-256")]
  SHA256,
}
```

`MD5` crosses as `"MD5"` and `SHA1` as `"SHA-1"`. Decoding accepts only these
strings, compared exactly, so `"SHA1"`, `"sha-1"`, and `"1"` fail. The error
lists what JavaScript may pass:
`'SHA1' is not a valid MyModule.DigestAlgorithm value. It must be one of: 'MD5', 'SHA-1', 'SHA-256'`.
Returning a value that names no member, such as a `[Flags]` combination, fails
too.

`[JSEnum(EnumRepresentation.Number)]` switches to the underlying number. Put it
on the enum, or on one parameter or return value, where it wins over the enum's
own attribute.

The build fails with `EXPOJSI033` for an empty or invalid value, or a value on
an enum that crosses as a number. It fails with `EXPOJSI034` when two members
cross as one string, and with `EXPOJSI035` when two members of a string enum
have one number, such as `Default = Fast`.

### Leaf ownership

**Leaf ownership.** A `JavaScriptValue`, `JavaScriptObject`, `ArrayBuffer`,
typed array, or `DataView` is a leaf. These rules apply at any depth, also
inside records, lists, and dictionaries:

1. A leaf parameter is valid until the call ends (async: until the returned
   `Task` completes). To keep it, call `Retain()`.
2. A leaf you return is no longer yours.
3. A leaf you pass to a callback, a callback delegate or an event stays yours.
   Keep it alive until
   the call or the returned `Task` completes.
4. A leaf you get back from a callback or a callback delegate is yours. Dispose
   it.

Call `JavaScriptValue.Retain()` or `JavaScriptObject.Retain()` on the JavaScript
runtime thread. In an async method, call it before the first `await`. A free-form
value holds no leaf: it is plain managed data. See
`docs/specs/ownership-and-scoped-refs.md`.

### Nullable values

Nullable reference types work for `ArrayBuffer?`, each typed array such as
`Float32Array?`, `TypedArray?`, `DataView?`, `JavaScriptObject?`, and for the
codecs that carry no JSI ownership: `string?`, `Uri?`, `byte[]?`, positional
reference records, `[Union]` types, and the `IReadOnlyList<T>?`,
`Dictionary<string, T>?`, and `IReadOnlyDictionary<string, T>?` containers.
Nullable elements and dictionary values work wherever the nested type is
supported, so `IReadOnlyList<string?>?` composes. `List<T>` stays unsupported
in both forms, because its non-nullable form has no codec either.

`JavaScriptValue?`, `SharedObject?`, and `SharedRef<T>?` are build
diagnostics. `JavaScriptValue` already represents JavaScript `null` and
`undefined`. The others carry shared-object identity, and a null axis
multiplies those states. A nullable concrete `[ExpoSharedObject]` class is
supported; see [Shared objects](#shared-objects).

A JavaScript symbol and a BigInt are not nullish. A nullable parameter, a
parameter with a default, and an optional record field pass them to the inner
codec, which fails for them, so they never arrive as `null` or as the default.

Decoding treats JavaScript `null` and `undefined` alike as C# `null`, and C#
`null` encodes as JavaScript `null`, never `undefined`. A non-nullable reference
stays strict: JavaScript `null` fails the argument decode before your code runs.
For an optional nullable parameter, omission or explicit `undefined` uses your
C# default, while explicit `null` arrives as `null`. Only an explicit `?`
annotation turns any of this on. In a file with `#nullable disable`, an
unannotated reference keeps its strict codec.

### Tuples

A tuple with no element names crosses as a JavaScript array, and a tuple with
every element named crosses as an object. Names cross in lower camel case, as
record fields do:

```csharp
  // JavaScript: swap([1, 'a']) returns ['a', 1]
  [JS]
  public (string, int) Swap((int, string) pair) => (pair.Item2, pair.Item1);

  // JavaScript: scale({ x: 1, y: 2 }, 3) returns { x: 3, y: 6 }
  [JS]
  public (double X, double Y) Scale((double X, double Y) point, double factor) =>
      (point.X * factor, point.Y * factor);
```

A tuple works in every position a record works in: parameters, results,
properties, record fields, lists, dictionaries, nullable values such as
`(int, int)?`, events, shared objects, callback results, and union payloads.
Tuples nest, and there is no upper limit on the element count.

An unlabeled tuple decodes only from an array of exactly its length; any other
length fails with
`Expected an array of 2 elements for '(int, string)', but got 3 elements`. A
labeled tuple reads each property once and ignores other properties. An element
that is not nullable and not `JavaScriptValue` is required, and a missing one
fails with the record message. A tuple with no elements (`ValueTuple`), with one
element, with names on only some elements, or with two names that are equal in
lower camel case fails the build with `EXPOJSI039`. `System.Tuple` and
`KeyValuePair` are not supported.

### Closure arguments

A `[JS]` method or shared-object constructor can take a JavaScript function as
an `Action`, `Action<T1..T8>`, `Func<R>`, `Func<T1..T8, R>`, `Func<..., Task>`
or `Func<..., Task<R>>` parameter, each also nullable (`Action<string>? cb =
null`). It is a parameter type only: it cannot be a return value, a property,
a collection element, a record field, a union payload or an event payload.

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
  [JS]
  public string TransformWithCallback(string value, Func<string, string> callback)
  {
    return callback($"C# sent {value}");
  }
```

Arguments and the result use the same codecs as every other parameter, so a
record, an enum, an `ArrayBuffer` or a shared object works at any depth.
`Action` and `Func<..., Task>` ignore what the JavaScript function returns.
There are at most eight parameters. JavaScript `null` and `undefined` arrive as
`null` for a nullable delegate. A required delegate given a non-function throws
a catchable JavaScript error before your code runs.

A `Task` delegate awaits the value that the JavaScript function returns when
it is a thenable (an object with a callable `then`, such as a promise), so
`await fetch(20)` works with `async (x) => x * 2` and with `(x) => x * 2`.

Which thread runs the call depends on the delegate and on the caller:

| Delegate | Caller has runtime access | Caller has no runtime access |
| --- | --- | --- |
| `Action`, `Func<..., R>` | Runs inline and returns when JavaScript returns | Blocks until the runtime has run it; throws `NotSupportedException` when the host does not support synchronous execution |
| `Func<..., Task>`, `Func<..., Task<R>>` | Calls the function inline | Schedules the call through the runtime and never blocks |

A `Task` delegate never throws: every failure faults the returned task. When
the call ran inline and the function returned a value that is not a thenable,
the task is already complete, so code after the `await` continues at once. In
every other case it completes later and the code after the `await` has no
runtime access.

| What happens | Sync delegate | `Task` delegate |
| --- | --- | --- |
| The JavaScript function throws | `JavaScriptException` with the message | Faulted task with `JavaScriptException` |
| The returned promise rejects | Not awaited | Faulted task with `JavaScriptException` with `Message`, `Code` and `JavaScriptStack` |
| The context is torn down | `InvalidOperationException` | Faulted task with `InvalidOperationException` |

`JavaScriptException` has `Code` and `JavaScriptStack` only for a rejection. A
synchronous throw carries the message alone. If you do not catch the exception,
the JavaScript caller gets an `Error` with the same message, and with the same
`code` when there is one.

A decoded delegate is retained until its runtime context is torn down. You
cannot dispose it, and a pending `Task` delegate faults at teardown. A method
that JavaScript calls in a loop with a delegate adds one retained entry per
call, so use `JavaScriptCallback` and `Dispose` for it. Do not block on a `Task`
delegate (`.Result`, `.Wait()`) from a synchronous method: it deadlocks when the
function returns a promise.

`JavaScriptCallback<TResult>` (zero arguments) and
`JavaScriptCallback<TArgs, TResult>` (one to eight arguments via `ValueTuple`)
are the hand-written form. They have `Dispose` for early release, `Invoke`,
`InvokeAsync` (schedules the call through the runtime) and `InvokeAndAwaitAsync`
(awaits a returned thenable). `JavaScriptCallback<(int, int), int>` passes two
arguments, and names on `TArgs` have no effect.

`Dispose` releases the JavaScript function and its retained entry, on any
thread. You can call it while a call is not finished. A call that runs completes
with its result, and a pending `InvokeAndAwaitAsync` still completes when the
thenable settles. A call that has not started then faults with
`ObjectDisposedException`.

Leaves follow rules 3 and 4 in Leaf ownership above. A leaf you pass as an
argument stays yours; with a `Task` delegate, keep it alive until the returned
task completes. A leaf in the result is yours, so dispose it.

## Shared objects

A shared object is an expensive native resource (file handle, image, crypto
key) held by JavaScript as a class instance while C# keeps the original
managed object. Both sides always see the same instance: converting the same
managed object twice yields strictly equal JavaScript objects, and passing the
JavaScript object back into C# returns the original managed instance.

### Declaring a class

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleCounter.cs
[ExpoSharedObject]
public sealed partial class ExampleCounter : SharedObject
{
  private bool resourcesReleased;

  [JS]
  public ExampleCounter(double start)
  {
    Count = start;
  }

  [JS]
  public double Count { get; private set; }
// ...
  [JS("increment")]
  public double Increment(double by)
  {
    Count += by;
    return Count;
  }
// ...
  protected override void OnRelease()
  {
    if (resourcesReleased)
    {
      return;
    }

    resourcesReleased = true;
    Count = 0;
  }
}
```

Declaration constraints (violations produce `EXPOJSI021`–`EXPOJSI028`
diagnostics):

- The class must be `sealed`, `partial`, top-level, non-generic, and derive
  from `SharedObject` (directly or through `SharedRef<T>`).
- `[ExpoSharedObject]` takes an optional explicit JavaScript class name;
  otherwise the C# type name is used verbatim.
- At most one accessible `[JS]` constructor, with codec-supported parameters.
  A class with a `[JS]` constructor is constructible from JavaScript; without
  one it is native-created-only and never appears as a module property.
- `[JS]` methods and properties follow the same shape, naming (lower-camel
  defaults), async, and codec rules as module members. `release`,
  `constructor`, `__proto__`, and the event-emitter method names are reserved.

Static `[JS]` members are not supported. The generator reports them as an
unsupported shape.

### Per-instance events

Declare shared-object events with the same awaitable typed shape as module
events. They follow the module naming rule, so `OnChange` emits `change`. The
generated delegate becomes available when the object first pairs with its
JavaScript instance:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleCounter.cs
  [Event]
  public partial Func<double, Task> OnChange { get; }
// ...
  [JS]
  public async Task<double> IncrementAndEmitAsync(double by)
  {
    Count += by;
    await OnChange(Count);
    return Count;
  }
```

Listeners belong to one JavaScript shared-object instance. A listener on one
counter never receives another counter's event. The returned subscription has
an idempotent `remove()` method; call it when the listener is no longer needed.
Listeners, including a listener that captures its own shared object, stay in
the JavaScript heap and do not prevent the whole unreachable cycle from being
collected.

### Module ownership

Exactly one module owns each shared class through the retained
`[ExpoModule(Classes = ...)]` shape:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
[ExpoModule("ExampleModule", Classes = new[] { typeof(ExampleCounter) })]
public sealed partial class ExampleMathModule : Module
{
// ...
  [JS]
  public ExampleCounter MakeCounter(double start) => new(start);

  [JS]
  public ExampleCounter EchoCounter(ExampleCounter counter) => counter;
}
```

The owning module exposes each constructible class as a class-name property
(`module.ExampleCounter`). Exposed class names must not collide with the
module's functions, properties, observing hooks, or event-runtime members.
Shared-object parameters, returns, and properties use the exact sealed
authored type, optionally annotated as nullable (`ExampleCounter?`). JavaScript `null` and `undefined` arrive as C# `null`, and
C# `null` returns JavaScript `null`. A parameter may instead use an authored
abstract base of several shared classes: a top-level, non-generic
`abstract class` that derives from `SharedObject` and has no
`[ExpoSharedObject]` attribute. Authored code receives the concrete instance
JavaScript passed. A base parameter cannot be nullable, and returns and
properties still use the exact sealed class. The `SharedObject`/`SharedRef<T>`
bases, with or without `?`, are rejected. `[JS]` members must be declared on the
sealed class; a `[JS]` member declared on the abstract base is a build error
(`EXPOJSI023`).

### Shared objects in lists, dictionaries, and records

The exact sealed class, and its nullable form, also works inside composed
types: as a list element, a dictionary value, or a record field.

```csharp
public record CounterPair(ExampleCounter Primary, ExampleCounter? Backup);

[JS]
public IReadOnlyList<ExampleCounter?> EchoCounters(IReadOnlyList<ExampleCounter?> counters) => counters;

[JS]
public Dictionary<string, ExampleCounter> EchoNamedCounters(Dictionary<string, ExampleCounter> counters) => counters;

[JS]
public CounterPair EchoPair(CounterPair pair) => pair;
```

Each element follows the same identity rule as a single value. JavaScript
passes live instances, and your code receives the original managed objects, in
order. A `null` element arrives as C# `null` only where the element type is
nullable. Returning instances gives JavaScript objects that are strictly equal
to the ones it already holds, and the first time an instance is returned, the
generated code pairs it with its JavaScript class. The same instance twice in
one list gives the same JavaScript object twice. The collection does not own
its instances: the registry does, and releasing follows
[Lifetime and release](#lifetime-and-release). A plain object, a released
instance, or an instance of another shared class in an array fails the call
before your code runs.

The same types work as a callback argument or result, as an async result, and
in a typed event payload.

Three cases stay unsupported, and the generator reports each one:

- `SharedObject`, `SharedRef<T>`, and an authored abstract base inside a
  composed type. A base has no JavaScript class to encode to.
- A shared object as the payload of a `[Union]` case. A record, list, or
  dictionary payload that contains a shared object works.
- A callback as a list element, dictionary value, or record field. A nullable
  callback parameter is accepted.

### Lifetime and release

- `OnRelease()` runs exactly once per instance — on explicit JavaScript
  `release()`, deterministic garbage collection, or context teardown,
  whichever comes first. It runs synchronously and must be thread-agnostic:
  keep it short, idempotent, and free of JavaScript/runtime calls.
- JavaScript `release()` is idempotent; repeated calls are no-ops.
- Override `GetAdditionalMemoryPressure()` when the instance holds native
  memory that the JavaScript garbage collector cannot see, such as a decoded
  image, and return the byte count:
  `protected override long GetAdditionalMemoryPressure() => pixels.LongLength;`.
  The runtime calls it once, when it first pairs the instance with its
  JavaScript object, and reports a positive result to the JavaScript runtime.
  The value is a snapshot: a later change of the native size is not reported.
  Zero or a negative number reports nothing. Return a stored number, and do not
  call JavaScript, use JSI wrappers, or return the same instance to JavaScript
  from it.
- If `GetAdditionalMemoryPressure()` throws, the pairing fails and JavaScript
  gets the exception as an error. An instance from a `[JS]` constructor is then
  released, and `OnRelease` runs once. An instance that a module returns stays
  unpaired, and the next return calls the method again.
- The amount is a hint. Hermes ignores an amount of 4 GiB or more, and an
  amount above its maximum heap size, without an error. The amount stays until
  the collector frees the JavaScript object, also after `release()`. A host
  JavaScript runtime that does not track external memory ignores it; the JSI
  ABI runtime of `react-native-windows` 0.81.37 is one.
- Calling a method on a released instance, or reading a property that is not a
  cached constant, throws a catchable error before any authored code runs. A
  constant that you read before the release stays readable. See `### Constants`
  under `## Modules`.

### `SharedRef<T>`

`SharedRef<T>` is a non-owning shared wrapper: releasing the shared object
does NOT dispose or clean up `Ref`. Derive a sealed class and add explicit
cleanup in `OnRelease` only if your subclass owns the resource.
`SharedRef<T>` does not compute memory pressure from `Ref`; override
`GetAdditionalMemoryPressure()` in the subclass that owns the resource.

### TypeScript facade and cleanup recipe

The facade class extends `DotnetSharedObject` and types the module's class
property, as the `ExampleCounter` declaration in `## Get started` shows.

Release deterministically with `try`/`finally`:

```ts
const counter = new module.ExampleCounter(40);
const subscription = counter.addListener('change', value => {
  console.log(value);
});
try {
  await counter.incrementAndEmitAsync(2);
} finally {
  subscription.remove();
  counter.release();
}
```

`Symbol.dispose` / `using` support is deferred pending a TypeScript/runtime
compatibility review; use explicit `release()`.

## Records

Positional `record`, `record class` and `record struct` types (including simple
nested records) map to and from plain JavaScript objects with lower-camel field
names. For example, `ExampleUser.Name` and `ExampleUser.Age` map to `name` and
`age`. Decode reads only those lower-camel names; there is no PascalCase
compatibility fallback.

```csharp
public record Options(string Name, int Count = 5, string? Label = null);
```

A field with a C# default is optional: when JavaScript omits it or passes
`undefined`, the record gets the default. A field of a nullable type without a
default is optional too and decodes as `null`. Every other field is required.
In `Options`, `name` is required, `count` is `5` when omitted or `undefined`,
and `label` is `null` when omitted. Explicit `null` goes to the field's codec,
so `label: null` stays `null` even when the default is not `null`, and
`count: null` throws. A missing required field throws an `Error` whose message
contains `Value for property 'name' is required, got undefined`. Encoding writes
every field, also one equal to its default.

A `JavaScriptValue` field is optional and holds a JavaScript `undefined` value
when omitted. A default on a `JavaScriptValue` field, or on a `record struct`
field that holds one, is build error `EXPOJSI007`.

A record cannot contain itself, directly or through a list, a tuple, or another
record, such as `record Node(string Name, IReadOnlyList<Node> Children)`. The
generator reports `EXPOJSI007` for the field.

## Unions

A union is a value that JavaScript passes as one of several shapes, such as
`string | ArrayBuffer | number`. Declare it as an `abstract record` with
`[Union]`. Each case is a nested `sealed record` that derives from the union
and has one positional parameter, the payload. The payload's own codec decides
the JavaScript shape. Read a union with `switch` or `is` patterns:

```csharp
[Union]
public abstract record NonceInput
{
  public sealed record Base64(string Value) : NonceInput;
  public sealed record Bytes(byte[] Value) : NonceInput;
  public sealed record Length(int Value) : NonceInput;
}

[JS]
public int NonceSize(NonceInput nonce) => nonce switch
{
  NonceInput.Base64(var text) => Convert.FromBase64String(text).Length,
  NonceInput.Bytes(var bytes) => bytes.Length,
  NonceInput.Length(var length) => length,
  _ => throw new ArgumentOutOfRangeException(nameof(nonce)),
};
```

The cases are tried in declaration order, and the first case whose payload
decodes wins. Put the more specific case first: `Uri` before `string`, `int`
before `double`, and the record with more required fields first. A case must
not have the same name as its payload type, because inside the union body the
name means the case: write `Address(Uri Value)`, not `Uri(Uri Value)`.

A case is tried only when its payload can decode the JavaScript kind of the
value:

| Payload | JavaScript kind |
| --- | --- |
| `string`, `Guid`, `Uri`, `DateTimeOffset`, `TimeSpan`, string enum | string |
| `bool` | boolean |
| numeric types, number enum | number |
| `ArrayBuffer`, `byte[]`, `Memory<byte>`, `ReadOnlyMemory<byte>` | `ArrayBuffer` |
| record, `IReadOnlyList<T>`, dictionary, tuple, typed array, `TypedArray`, `DataView` | object (an array is an object) |
| `JavaScriptValue` | any, including a symbol and a bigint |
| another `[Union]` | the kinds of its cases |

An integer case followed by another number case takes only a whole number
that its type holds. With `Whole(int)` and then `Fraction(double)`, `3`
decodes as `Whole`, and `2.5` and `3e9` as `Fraction`. The last number case
decodes like its codec, so a lone `int` case still truncates `2.5` to `2`.

When a later case has the same kind, a case is tested before it is decoded. A
record is tested for its required properties, a list for `Array.isArray`, a
`Uri` or a `Guid` for a valid string, and an enum for its declared values. A
refused case is skipped without an exception. A case that a later case does not
share a kind with is decoded without a test, and so is a nested union. Because
of this, a property getter on the argument can run twice, once for the test and
once for the decode.

When no case takes the value, JavaScript gets an `Error` with `code`
`ERR_UNION_CASE_MISMATCH` and a message such as
`'NonceInput' expected string or byte[] or int, but received boolean`. If a
case was tried and failed, its error follows after `→ Caused by:`. JavaScript
`null` and `undefined` fail the same way. A `NonceInput?` turns them into C#
`null`.

A union holds the leaves of the case it holds and follows the rules in
`### Leaf ownership`. A case that is tried and fails releases what it decoded
before the next case is tried. A union works in every position: parameters,
returns, properties, record fields, list elements, dictionary values,
callbacks, events, and shared-object members.

The build reports `EXPOJSI029` for an invalid union declaration, a union that
contains itself, or a union from a referenced assembly. Declare a union in the
project that uses it. `EXPOJSI030` reports an invalid case, `EXPOJSI031` two
cases with the same payload type, and `EXPOJSI032` a case that an earlier case
always takes first, such as a `Float32Array` case after a `TypedArray` case.

`object` and `JavaScriptObject` are not payloads, because they take every value
of their kinds (`EXPOJSI030`). A list or dictionary that holds one, such as
`IReadOnlyList<object?>`, `IReadOnlyDictionary<string, object?>`, or
`IReadOnlyList<JavaScriptObject>`, is not a payload either, because it takes
almost every array or object and would hide later cases. Use a `JavaScriptValue`
case, or a record with a free-form field. A record or tuple that holds a
free-form value is a valid payload. The received name in the mismatch message
can also be `symbol` or `bigint`; only a `JavaScriptValue` case takes them. Tag
cases, discriminators, shared-object payloads, and callback payloads are not
supported.

## Binary data

The binary types are `ArrayBuffer`, plus `byte[]`, `Memory<byte>` and
`ReadOnlyMemory<byte>` as convenience types. These copy in both directions.
`Span<byte>` and `ReadOnlySpan<byte>` borrow one synchronous input parameter,
and a returned span is copied. `ArrayBuffer` and `ArrayBuffer?` work in every
position. `byte[]` decodes only from and encodes only to `ArrayBuffer`. See
`### Requirement: Module-facing ArrayBuffer And Binary Codecs` in
`docs/specs/modules-core-codecs.md`.

Do not use a buffer as shared memory after you return it or send it to
JavaScript. When C# created the buffer, JavaScript shares its bytes on macOS,
iOS and Android, but gets a copy on Windows, because react-native-windows
cannot wrap native memory in an `ArrayBuffer`. A later write on one side is then
not visible on the other. Finish all writes before you return the buffer. A
buffer that JavaScript created is shared on every platform during the call.

### Typed arrays and DataView

A typed array is a view over a JavaScript buffer with its offset and length,
and nothing is copied: your writes are visible to JavaScript after the call.
Each JavaScript kind has a C# type in `Expo.ModulesCore`:

| C# type | Element type |
| --- | --- |
| `Int8Array` | `sbyte` |
| `Uint8Array`, `Uint8ClampedArray` | `byte` |
| `Int16Array` | `short` |
| `Uint16Array` | `ushort` |
| `Int32Array` | `int` |
| `Uint32Array` | `uint` |
| `Float32Array` | `float` |
| `Float64Array` | `double` |
| `BigInt64Array` | `long` |
| `BigUint64Array` | `ulong` |

Declare the kind that JavaScript sends. Any instance of the kind is accepted,
including a subclass such as a `Buffer` polyfill. Declare `TypedArray` to
accept any kind: the value is the C# type of its kind, so switch on the type
or on `Kind`. `DataView` is a byte view with no element type, and a
`TypedArray` parameter does not accept it. Each of these types, and its
nullable form, works in every position where `ArrayBuffer` works, and as a
union payload. `byte[]` and `ArrayBuffer` parameters do not accept a view.

The kind check reads the JavaScript globals `Int8Array` to `BigUint64Array` and
`DataView` once per runtime context, at the first typed array or `DataView`
argument. Install a polyfill for a missing kind before that.

A callback borrows the elements as a span:

```csharp
// apps/hermes-console-app/managed/HermesConsoleApp/ShowcaseModule.cs
  [JS("normalizeSamples")]
  public void NormalizeSamples(Float32Array samples) =>
      samples.WithElements(elements =>
      {
        var peak = 0f;
        foreach (var sample in elements)
        {
          peak = MathF.Max(peak, MathF.Abs(sample));
        }
        if (peak > 0f)
        {
          for (var index = 0; index < elements.Length; index++)
          {
            elements[index] /= peak;
          }
        }
      });
```

A typed array has `WithElements` and `WithReadOnlyElements`, every view has
`WithBytes` and `WithReadOnlyBytes`, and each has an async form. `ToArray`
copies, and `Retain` gives a second owner. `Allocate` and `CopyFrom` create a
view in C#, for example to return one. There is no indexer: every access to
JavaScript-backed bytes is one bridge call on the JavaScript thread.

`Uint8Array` has one byte per element, so `WithBytes` is enough to change it in
place:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
  [JS]
  public void InvertBytes(Uint8Array target) =>
      target.WithBytes(bytes =>
      {
        for (var index = 0; index < bytes.Length; index++)
        {
          bytes[index] = (byte)~bytes[index];
        }
      });
```

Rules for a borrowed span:

- The span is valid only inside the callback. To keep the data, call
  `Retain()` or `ToArray()` during the call.
- Do not run JavaScript inside the callback. While it borrows a buffer that
  JavaScript created, a JavaScript callback, a property read, or any other
  call that can run JavaScript throws `InvalidOperationException` with
  `JavaScript cannot run while ArrayBuffer bytes are borrowed.`, because
  JavaScript could detach or resize the buffer under the span. The same rule
  holds for the body of a method with a `Span<byte>` or `ReadOnlySpan<byte>`
  parameter.
- `WithElements` checks that the storage address is a multiple of the
  element size and throws `InvalidOperationException` when it is not. Storage
  that JavaScript or `Allocate` created passes. For a buffer that other native
  code made, use `WithBytes` or `ToArray` when the check fails.
- Elements use the byte order of the CPU, as JavaScript does for the same
  array. For multi-byte values in a `DataView` or in raw bytes, pick the order
  with `System.Buffers.Binary.BinaryPrimitives`; JavaScript `DataView`
  getters default to big-endian.
- A C# write to a `Uint8ClampedArray` stores the byte as given. Clamping is a
  rule of JavaScript writes only.

A wrong value fails before your method runs, with an `Error` such as
`Expected a Float32Array, but got a Uint8Array`. Its `code` is
`ERR_TYPED_ARRAY_KIND_MISMATCH` for a view of another kind and
`ERR_NOT_TYPED_ARRAY` for any other value. A bare `ArrayBuffer` gets
``Expected a Float32Array, but got an ArrayBuffer. Pass a view of the buffer, for example `new Float32Array(buffer)` ``.
A returned view is a new JavaScript object over the same buffer. On Windows, a
view that C# created is returned over a copy of its whole buffer.

`Expo.ModulesCore.DataView` has the same name as `System.Data.DataView`. A
file that imports both namespaces writes `Expo.ModulesCore.DataView`. See
`### Requirement: Typed Arrays And DataView Are Buffer Views` and the three
requirements after it in `docs/specs/modules-core-codecs.md`.

## Events

Use a typed `[Event]` member for new events. It declares both the JavaScript
event name and its one payload type, then the generator supplies one cached,
awaitable delegate per module instance. Declare a payload-less event as
`Func<Task>` and a one-payload event as `Func<T, Task>`:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
[ExpoModule("ExampleModule", Classes = new[] { typeof(ExampleCounter) })]
public sealed partial class ExampleMathModule : Module
{
// ...
  [JS]
  public Task EmitStatusAsync(string label) => OnStatus($"C# event: {label}");

  [Event]
  public partial Func<string, Task> OnStatus { get; }
// ...
}
```

A bare `[Event]` drops a leading `On` or `on` from the C# property name when an
uppercase letter follows it, then lowercases the first character of the rest,
as the upstream Swift and Kotlin `@Event` macros do. `OnStatus` emits `status`
and `OnProgress` emits `progress`. Any other name only gets its first character
lowercased, so `Online` emits `online` and `Changed` emits `changed`. Only the
first character after the prefix changes, so `OnURLChange` emits `uRLChange`;
write `[Event("urlChange")]` for `urlChange`. An explicit name is used
verbatim, so `[Event("StatusChanged")]` emits `StatusChanged` and
`[Event("onStatus")]` keeps an `onStatus` wire name. The delegate returns the
real dispatch task. Await it when the calling code needs to observe target
lookup, payload encoding, scheduling, or teardown failures; a `[JS]` method
returning that task exposes the result as a JavaScript Promise.

Generated registration initializes typed event members before `[OnCreate]`
runs. Reading one from an authored constructor fails with a clear
`InvalidOperationException`, because registration has not initialized it yet.
`[OnCreate]` can read and invoke the member, although dispatch there can still
fail if JavaScript has not attached the event target yet.

### Event payload ownership

For ordinary payloads, keep mutable payload state stable until the event task
completes. Direct `ArrayBuffer` and `JavaScriptValue` payloads have different
lifetime rules:

- An `ArrayBuffer` original may be disposed after event invocation returns, but
  it must not race that invocation. The dispatcher retains its own lease before
  returning the task.
- A `JavaScriptValue` original stays alive until the event task completes. Its
  invocation copy can only be retained while running on the owning JavaScript
  runtime.
- A `Func<ArrayBuffer?, Task>` event delivers C# `null` as one JavaScript `null`
  argument and retains no lease. A non-null buffer follows the `ArrayBuffer`
  rule.
- A direct typed array or `DataView`, or its nullable form, gets no lease; keep
  it alive until the task completes.

Records, lists, and dictionaries that hold `JavaScriptValue`, `JavaScriptObject`,
`ArrayBuffer`, `ArrayBuffer?`, or a typed array or `DataView` are valid
payloads, and so is a direct `JavaScriptObject`, `JavaScriptObject?`, typed
array or `DataView`, or its nullable form. These leaves stay yours (rule 3 in
Leaf ownership under `## Types`): keep them alive until the event task
completes. A `JavaScriptObject` payload follows the `JavaScriptValue` rules.
Callback payloads and a nullable `JavaScriptValue` are build diagnostics. A
free-form payload (`object?` and collections of it) holds no leaf and can be
raised from any thread.

### Observing hooks

To react when JavaScript adds or removes listeners, declare hook methods with
`[OnStartObserving]` / `[OnStopObserving]` (optionally naming a specific event,
for example `[OnStopObserving("change")]`):

```csharp
[OnStartObserving]
public void Start(string eventName) { /* first listener for eventName added */ }

[OnStopObserving("change")]
public void Stop() { /* last listener for change removed */ }
```

A hook names the JavaScript event name, so a hook for a typed `OnChange` event
names `change`. A hook that names an event the module does not declare, such
as the old `onChange`, is build error `EXPOJSI010`.

Typed events are registered as `_expoDotnet.NativeModule` instances, so the
inherited `EventEmitter`/`addListener` JavaScript methods work through the
prototype chain. You don't need (and can't declare) `[JS]` members named
`startObserving` or `stopObserving` — those names are reserved for generated
observing hooks.

On the JS facade side, subscribe with `addListener`:

```ts
// packages/example-module/src/index.ts
export function addStatusListener(listener: (payload: string) => void): EventSubscription {
  return nativeModule.addListener('status', listener);
}
```

A typed `OnStatus` event emits `status`. This changes the JavaScript name for
modules written when a bare `[Event]` kept the prefix, and for a module that
moves a legacy `[Events("onStatus")]` event to a typed `OnStatus` member.
Rename the JavaScript listeners and event-map keys to `status`, or keep the old
name with `[Event("onStatus")]`. `addListener` accepts any name, so a listener
left on the old name raises no error and receives no events.

### Legacy `[Events]` and `SendEventAsync`

`[Events("name1", "name2", ...)]` and the inherited `SendEventAsync` methods
remain supported for migration and interop. The event list must be non-empty
and non-duplicated:

```csharp
// apps/hermes-console-app/managed/HermesConsoleApp/ShowcaseModule.cs
[ExpoModule("Showcase")]
[Events("onStatus")]
internal sealed partial class ShowcaseModule : Module
{
  public ShowcaseModule(DotnetRuntimeContext context)
      : base(context)
  {
  }
// ...
  [JS("emitStatusAsync")]
  public Task EmitStatusAsync(string label)
  {
    return SendEventAsync<StringCodec, string>("onStatus", $"C# event: {label}");
  }
// ...
}
```

Emitting a name outside the declared list fails loudly; an async `[JS]` caller
observes that failure as a rejected Promise. Prefer typed `[Event]` members for
new events so the name and payload type are checked at compile time.

## Errors

Throw a subclass of `CodedException` to give JavaScript a stable `code`. A
synchronous `[JS]` function, property getter or setter, shared-object method
or shared-object constructor throws an `Error`; an async method rejects its
Promise with the same `Error`. JavaScript reads `error.code` and
`error.message`, as it does for upstream Swift and Kotlin modules.

```csharp
// apps/hermes-console-app/managed/HermesConsoleApp/ShowcaseModule.cs
  [JS("failWithCode")]
  public void FailWithCode(string label)
  {
    throw new InvalidLabelException(label);
  }

  [JS("failWithCodeAsync")]
  public async Task FailWithCodeAsync(string label)
  {
    await Task.Yield();
    throw new InvalidLabelException(label);
  }
}

// JavaScript reads error.code === 'ERR_INVALID_LABEL', derived from the class name.
internal sealed class InvalidLabelException(string label)
    : CodedException($"Invalid label: {label}");
```

```js
const Showcase = globalThis._expoDotnet.modules.Showcase;

try {
  Showcase.failWithCode('blank');
} catch (error) {
  if (error.code === 'ERR_INVALID_LABEL') {
    // error.message === 'Invalid label: blank'
  }
}

Showcase.failWithCodeAsync('blank').catch((error) => {
  console.log(error.code); // 'ERR_INVALID_LABEL'
});
```

The example module rejects a zero divisor the same way. `divide` throws, and
`divideAsync`, which calls `Divide` after an `await`, rejects with code
`ERR_DIVISION_BY_ZERO`:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
  [JS]
  public double Divide(double dividend, double divisor)
  {
    if (divisor == 0)
    {
      throw new DivisionByZeroException();
    }
    return dividend / divisor;
  }
// ...
public sealed class DivisionByZeroException() : CodedException("Cannot divide by zero.");
```

### Codes

Without an explicit code, the code comes from the class name, with the iOS
rule: remove a generic arity suffix and one trailing `Exception` or `Error`,
put `_` before each uppercase letter that follows another character (pairs do
not overlap), uppercase, and prefix `ERR_`.

| Class name | `error.code` |
| --- | --- |
| `InvalidPathException` | `ERR_INVALID_PATH` |
| `NotFoundError` | `ERR_NOT_FOUND` |
| `HTTPException` | `ERR_H_TT_P` |
| `PathException<T>` | `ERR_PATH` |
| `Outer.InvalidPathException` (nested) | `ERR_INVALID_PATH` |
| `CodedException` | `ERR_CODED` |

Pass an explicit code as the first constructor argument. A `null` code derives
the code from the class name. An empty code, or a `Code` override that returns
an empty string, gives an `Error` without a `code` property.

```csharp
public sealed class SaveFailedException(string path, Exception inner)
    : CodedException("ERR_SAVE", $"Unable to save {path}", inner);

public sealed class RephrasedException() : CodedException("original")
{
  public override string Code => "ERR_REPHRASED";

  public override string Message => "rephrased";
}
```

### Plain exceptions and cancellation

Any other exception gives an `Error` with the `code` `ERR_UNEXPECTED` and with
the same message rules. So do argument-count, argument-decode and result-encode
failures. A canceled `Task` rejects with the same `code`, and the message is the
`OperationCanceledException` message. An error that a JavaScript callback throws
keeps its own `code`, or has none.

### The cause chain

`error.message` is the thrown exception's `Message`, followed by the message
of each inner exception, from the direct inner exception to the root, each
after a line feed and `→ Caused by: `. This is the iOS format. Only the thrown
exception gives the `code`; the .NET type name and the stack trace do not reach
JavaScript, with one exception. If the converter itself fails on the sync path,
JavaScript gets an `Error` whose message is that exception's `ToString()` text,
which holds the type name and the stack trace. The async path rejects with the
plain `Message` instead.

```csharp
throw new CodedException(
    "ERR_SAVE",
    "outer",
    new InvalidOperationException("middle", new IOException("root")));
// error.code === 'ERR_SAVE'
// error.message === 'outer\n→ Caused by: middle\n→ Caused by: root'
```

The bridge does not filter or shorten the chain. Every inner exception's
`Message` reaches JavaScript, so a module that must keep data (for example a
local path) out of JavaScript throws without an inner exception that carries
it, or with a cause whose message the module wrote.

## Lifecycle and runtime context

### Lifecycle hooks

`[OnCreate]` and `[OnDestroy]` mark parameterless instance methods called once
per module instance:

```csharp
// packages/example-module/dotnet/ExampleModule/ExampleMathModule.cs
  [OnCreate]
  public void OnCreate()
  {
    Console.WriteLine("ExampleModule created");
  }

  [OnDestroy]
  public void OnDestroy()
  {
    Console.WriteLine("ExampleModule destroyed");
  }
```

`OnCreate` runs once, right after the module instance is stored in the owning
`DotnetRuntimeContext`'s module registry. `OnDestroy` runs once when that
runtime context is disposed, before `IDisposable.Dispose`; all modules'
destroy/dispose callbacks run even if one throws, with failures aggregated
into a single `AggregateException` after cleanup finishes. Neither hook is
exposed as a JavaScript-visible module property.

A module instance is scoped to one `DotnetRuntimeContext` (one JavaScript
runtime); a second runtime gets its own instance.

On a reload, `[OnCreate]` of the new instance can run before `[OnDestroy]` of
the old one. If a module keeps process-wide state, `[OnDestroy]` must not undo
state that a newer instance uses.

`[OnDestroy]`, `Dispose`, and the release of a shared object run on the thread
that ends the React Native instance, so code that blocks there also blocks the
reload. Such code must not wait for a lock that another thread holds during
`Execute`: React Native can drop that work without an answer, and then `Execute`
waits forever.

### Runtime context

`DotnetRuntimeContext` is the module's context. `Module` exposes it as the
`protected RuntimeContext` property, and a module without the base class takes
it in its constructor. `CacheDirectory` and `PersistentFilesDirectory` come
from the host through `AppDirectories` and throw
`AppDirectoryNotConfiguredException` when the host supplied no value.
`AppMetadata` returns `HostAppMetadata` with `NativeAppVersion`,
`NativeBuildVersion`, and `ResourcesDirectory`, each null when the host supplied
no value. `ExpoConstantsModule` reads `context.AppMetadata`:

```csharp
// packages/expo-constants-dotnet/dotnet/ExpoConstantsDotnet/ExpoConstantsModule.cs
[ExpoModule("ExponentConstants")]
public sealed partial class ExpoConstantsModule : Module
{
  private readonly HostAppMetadata metadata;
  private readonly string sessionId;
  private readonly object manifestLock = new();
  private bool manifestLoaded;
  private string? manifest;

  public ExpoConstantsModule(DotnetRuntimeContext context)
      : base(context)
  {
    metadata = context.AppMetadata;
    sessionId = Guid.NewGuid().ToString("D");
  }
```

`ModuleRegistry` is the context-owned registry that holds one instance of each
module per runtime. Authored code has no supported way to look up another
module yet. `GetOrCreateModule` is the registration helper that the
generator calls.

<!-- upstream: expo/expo#53016 docs/pages/modules/v2/reference/lifecycle.mdx -->
Upstream reads directories and other modules through the app context. Swift
uses `appContext?.config.cacheDirectory` and
`appContext?.moduleRegistry.get(moduleWithName:)`. Kotlin uses `androidContext`
and `context.module<T>()`.

## Threading

A synchronous `[JS]` function runs inside the current JavaScript call, on the
JavaScript thread. It does not hop threads.

An async `[JS]` method is called on the JavaScript thread, and its arguments are
decoded there. It runs there until its first `await` that yields. Code after
that `await` can run on another thread. The Promise settles on the runtime.

<!-- upstream: expo/expo#53016 docs/pages/modules/v2/reference/concurrency.mdx -->
To move work off the JavaScript thread, `await Task.Run(...)` inside the `Task`
method. C# has no option like Swift `@JS(.concurrent)`. Kotlin moves work with
`withContext(Dispatchers.IO)` in a `suspend fun`.

A typed event dispatches inline when invoked with runtime access. Otherwise it
schedules. It never blocks the caller.

`JavaScriptCallback.Invoke` runs synchronously on the owning runtime.
`InvokeAsync` schedules the call. An `Action` or `Func<..., R>` delegate runs
inline under runtime access and blocks otherwise. A `Task` delegate runs inline
under runtime access and schedules otherwise; it never blocks.

`OnRelease()` must not depend on a thread.

`JavaScriptValue.Retain()` and `JavaScriptObject.Retain()` run on the JavaScript
thread, so in an async method call them before the first `await`. Use a
`JavaScriptObject` argument before the first `await` that can leave the runtime
thread. A free-form value holds no handle and can be read on any thread.

See `docs/specs/runtime-scheduling.md` for how each platform host (React Native,
headless Hermes testhost) executes scheduled work, and `docs/specs/promises.md`
for how the underlying promise capability is settled.

## Tooling

The `expo-modules-dotnet-autolinking` CLI has these commands:

- `resolve`: discovers dotnet Expo module packages and prints the linking
  manifest.
- `generate`: generates the .NET host project for linked Expo modules.
- `build`: builds the generated .NET host project.
- `stage`: stages built .NET host artifacts into the app's managed directory.
- `link`: resolves, generates, builds and stages .NET-backed Expo modules in one
  step.
- `sync-windows`: runs app-local RNW autolinking, then projects the generated
  managed host, core packages and linked C# modules into an RNW `.sln`.

Run `expo-modules-dotnet-autolinking <command> --help` for command options, and
see `packages/expo-modules-dotnet-autolinking/README.md` for the full command
reference. The "Inspecting Generated Output" section of
`docs/assorted/modules-core-generator-authoring.md` shows how to read the
generator output. TypeScript type generation is not built yet.

## Feature support

The C# column uses four values. `Supported` means the feature works as upstream
does. `Differs` means it works with the stated difference. `Partial` means a
subset works. `Not yet` means it is not built.

<!-- upstream: expo/expo#53014 and expo/expo#53016 docs/components/plugins/modules-v2-support/data.ts -->
| Feature | Swift macros (`expo-modules-macros` 0.33.0) | Kotlin (`expo-modules-v2-react` 0.2.7) | C# |
| --- | --- | --- | --- |
| Modules | Supported | Supported | Supported |
| Synchronous functions | Supported | Supported | Differs: overloads are build errors; the argument count is checked |
| Asynchronous functions | Supported | Supported | Supported: `Task` and `Task<T>` |
| Properties | Supported | Supported | Supported |
| Constants | Supported | Supported | Differs: `[JS] [Constant]` on a getter-only property; no implicit constants; a type that holds a leaf or a shared object is a build error |
| Functions that run off the JavaScript thread | Supported | Supported | Differs: no option; `await Task.Run(...)` in a `Task` method moves the work, and the Promise settles on the runtime |
| Asynchronous variants of synchronous functions | Supported | Not supported yet | Not yet |
| Events | Supported | Supported | Differs: only the first character after the `On` prefix is lowercased, so `OnURLChange` sends `uRLChange` where Swift sends `urlChange` |
| Inline and blocking events | Supported | Not supported yet | Not yet: no opt-in mode like Swift `@Event(.inline)` or `@Event(.blocking)`; typed events already dispatch inline when invoked with runtime access |
| Shared objects | Supported | Supported | Supported; see "Shared objects in lists, dictionaries, and records" for composed types |
| Static members of shared objects | Supported | Not supported yet | Not yet |
| Records | Supported | Supported | Partial: positional records only |
| Enums | Supported | Supported | Supported: `[EnumMember(Value = ...)]` sets the string; `[JSEnum]` selects numbers |
| Unions | Supported | Not supported yet | Differs: `[Union]` on an `abstract record` with nested `sealed record` cases; an integer case takes only whole numbers when a later number case exists; no tag cases |
| Byte arrays | Supported | Supported | Differs: `byte[]` decodes from and encodes to `ArrayBuffer` only |
| Array buffers | Supported | Not supported yet (in Kotlin, use a byte array) | Supported: `ArrayBuffer` |
| Typed arrays | Supported | Supported | Differs: the eleven kinds, `TypedArray`, and `DataView`, which is a separate type; elements through span callbacks instead of an indexer |
| Tuples | Supported | Supported (`Pair` and `Triple`) | Differs: unlabeled tuples cross as arrays and labeled tuples as objects; names cross in lower camel case, and a missing required property fails before the element codec runs |
| Closure arguments | Supported | Supported | Supported: `Action` and `Func` parameters |
| JavaScript values as arguments | Supported | Supported | Supported: `JavaScriptValue` and `JavaScriptObject` |
| Free-form values | Supported | Supported | Differs: `object?`, `IReadOnlyList<object?>`, `IReadOnlyDictionary<string, object?>`; numbers decode as `double`; `Date`, `Map`, `Set`, `Error` and bigint are rejected |

## Syntax mapping: C# and Swift and Kotlin

<!-- upstream: expo/expo#53016 docs/pages/modules/v2/reference/; expo/expo#53039 docs/pages/modules/v2/migrate/from-v1.mdx -->
| Concept | C# | Swift | Kotlin |
| --- | --- | --- | --- |
| Module | `[ExpoModule("Name")]` on a `partial` class; the `Module` base class is optional | `@ExpoModule("Name")` on a `public final class` that subclasses `Module` | `@ExpoModule("Name")` on a class |
| Exported shared classes | `Classes = new[] { typeof(X) }` | `classes: [X.self]` | `classes = [X::class]` |
| Function | `[JS]` method, `[JS("name")]` | `@JS func`, `@JS("name")` | `@JS fun`, `@JS("name")` |
| Asynchronous function | `Task` or `Task<T>` result | `async` function or `Task` result | `suspend fun` or `Promise<T>` result |
| Run off the JavaScript thread | `await Task.Run(...)` in a `Task` method | `@JS(.concurrent)` | `withContext(Dispatchers.IO)` in a `suspend fun` |
| Async variant of a sync function | Not yet | `@JS("textSync", .withAsync("text"))` | Not supported yet |
| Property | `[JS]` property | `@JS var` | `@JS val` or `@JS var` |
| Constant | `[JS] [Constant]` getter-only property | `@JS lazy var` | `@JS @Constant val` |
| Event | `[Event] public partial Func<T, Task> OnX { get; }` | `@Event var onX: (T) -> Void` | `@Event` on a property created with `event<T>()` |
| First or last listener | `[OnStartObserving]`, `[OnStopObserving]` | `didStartListening(event:)`, `didStopListening(event:)` | `onStartObserving` and `onStopObserving` of `event<T>()` |
| After create | `[OnCreate]` method | `didCreate()` | Not available, use `by lazy` properties |
| Before destroy | `[OnDestroy]` method | `willDestroy()` | `override fun onDestroy()` |
| Shared object | `[ExpoSharedObject]` on a `sealed partial` class | `@SharedObject` | `@ExpoSharedObject` |
| Shared object constructor | `[JS]` constructor | `@JS init` | `@JS constructor` |
| Shared object release | override `OnRelease()` | override `sharedObjectDidRelease()` | override `sharedObjectDidRelease()` |
| Shared object memory pressure | override `GetAdditionalMemoryPressure()` | override `getAdditionalMemoryPressure()` | override `getAdditionalMemoryPressure()` |
| Coded error | subclass `CodedException` | subclass `Exception` | subclass `CodedException` |
| Record | positional `record` | `@Record` on a struct | `@Record` on a data class |
| Enum | `enum`, `[EnumMember(Value = ...)]` for a raw value, `[JSEnum]` for numbers | enum that implements `Enumerable` | enum class that implements `Enumerable` |
| Union | `[Union]` on an `abstract record` with nested `sealed record` cases | `@Union` on an enum | Not supported yet |
| Closure argument | `Action` or `Func` parameter | closure | `JavaScriptFunction<T>` parameter |
| Free-form value | `object?`, `IReadOnlyDictionary<string, object?>` | `Any`, `[String: Any]` | `Any?`, `Map<String, Any?>` |
| App context | `DotnetRuntimeContext` | `appContext` | `androidContext`, `reactContext`, `context` |
| Another module | Not yet | `appContext?.moduleRegistry.get(moduleWithName:)` | `context.module<T>()` |

C# uses attributes (`[OnCreate]`, `[OnDestroy]`, `[OnStartObserving]`,
`[OnStopObserving]`) where Swift and Kotlin override methods (`didCreate()`,
`willDestroy()`, `onDestroy()`).

## Platform matrix

| Platform | HostFXR (dev loader) | NativeAOT | Mono AOT |
|---|---|---|---|
| Windows | yes | yes | no |
| macOS | yes | yes | no |
| Android | no | yes | planned |
| iOS | no | yes | planned |

HostFXR is a development-time loader; every platform's production build path
currently uses NativeAOT, with Mono AOT planned as a future option for the
mobile platforms. NativeAOT constraints that affect module authors:

- No runtime reflection in generated bindings or module code on the hot
  path — the generator and codecs are all compile-time.
- The `Expo.ModulesCore.Generator` project reference itself is excluded from
  NativeAOT builds (see the csproj snippet in `## Get started`); only its generator
  output participates in the AOT-published binary.

.NET cryptography and HTTPS with `HttpClient` work on Android with no setup in
the module or the app. The adapter initializes the library, and it brings the
Java classes and the R8 rule.

HTTPS on Android uses the trust rules of .NET, not those of the app. It also
trusts certificate authorities that the user of the device added, and it ignores
the network security configuration of the app, with its trust anchors and pins.
A module that needs stricter rules must check the certificate itself, for
example with `SslOptions.RemoteCertificateValidationCallback` of
`SocketsHttpHandler`.

See the root `README.md`'s "Platform support" section and
`docs/specs/runtime-and-abi.md` for how HostFXR and NativeAOT loaders differ.

## Verification

Each repo-local authored package owns a non-packable `.Tests` project. Follow
the `ExampleModule.Tests.csproj` reference shape:

```xml
<!-- packages/example-module/dotnet/ExampleModule.Tests/ExampleModule.Tests.csproj -->
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" />
    <PackageReference Include="xunit.v3" Version="3.2.0" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="../ExampleModule/ExampleModule.csproj" />
    <ProjectReference Include="../../../expo-modules-dotnet/managed/packages/Expo.ModulesCore.Testing/Expo.ModulesCore.Testing.csproj" />
  </ItemGroup>
```

Disable xUnit parallel execution for an authored module test project in v1:

```csharp
// packages/example-module/dotnet/ExampleModule.Tests/AssemblyInfo.cs
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]
```

Keep direct C# unit tests in the same project for behavior that does not need
JavaScript or Hermes. Use `Expo.ModulesCore.Testing` only when testing the
generated module surface. Register the generated provider explicitly; TestCore
does not scan assemblies for providers:

```csharp
// packages/example-module/dotnet/ExampleModule.Tests/ExampleModuleShowcaseTests.cs
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExampleModule.Register
    );
```

`ExpoModuleTestHost` owns the Hermes runtime and module context. Keep it in a
`using` scope. Read and dispose `JavaScriptValue` instances inside
`host.Runtime.Execute(...)`, including values fulfilled by
`EvaluatePromiseAsync`, so all JSI access and release occurs on the runtime
executor.

For synchronous evaluation:

```csharp
// packages/example-module/dotnet/ExampleModule.Tests/ExampleModuleShowcaseTests.cs
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExampleModule.Register
    );
    var result = host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "const module = globalThis._expoDotnet.modules.ExampleModule; " +
          "const owned = new module.ExampleCounter(10); " +
          "const fromNative = module.makeCounter(5); " +
          "const echoed = module.echoCounter(fromNative); " +
          "const identity = fromNative === echoed && Object.getPrototypeOf(owned) === module.ExampleCounter.prototype; " +
          "const values = [owned.increment(2), owned.count, fromNative.increment(1), identity]; " +
          "owned.release(); fromNative.release(); " +
          "const afterRelease = (() => { try { owned.increment(1); return 'no error'; } " +
          "catch (error) { return error.message.includes('not an active shared object'); } })(); " +
          "values.concat([afterRelease]).join(':')",
          "example-counter-shared-object.js"
      );
      return value.AsString();
    });
    Assert.Equal("12:12:6:true:true", result);
```

For a Promise-returning method, await settlement first, then consume and
dispose the owned fulfillment value on the executor:

```csharp
// packages/example-module/dotnet/ExampleModule.Tests/ExampleModuleShowcaseTests.cs
    var value = await host.EvaluatePromiseAsync(
        """
        Promise.resolve().then(function () {
// ...
        })
        """,
        TestContext.Current.CancellationToken
    );
    var outcome = host.Runtime.Execute(_ =>
    {
      using (value)
      {
        using var obj = value.AsObject();
        return ReadOutcome(obj);
      }
    });
```

Run the canonical runners for the full suite or a selected mixed project:

```sh
scripts/test-managed.sh
scripts/test-managed.sh --project packages/example-module/dotnet/ExampleModule.Tests/ExampleModule.Tests.csproj
```

```powershell
scripts/test-managed.ps1
scripts/test-managed.ps1 -Project packages/example-module/dotnet/ExampleModule.Tests/ExampleModule.Tests.csproj
```

Direct `dotnet test` is valid for a project containing only pure C# tests, or
for a pure-test filter in a project that also contains Hermes-backed tests. An
unfiltered mixed project requires the canonical runner so it can build and
provide the native testhost.

## Troubleshooting

- **A new module doesn't show up in the app**: confirm
  `expo-module.config.json` lists `"dotnet"` in `platforms` and the
  `dotnet.projects[].path` is correct; run the CLI's `resolve` command to see
  the manifest the aggregator will be generated from.
- **Aggregator output looks stale**: `generate` writes the `ExpoDotnetHost`
  aggregator to `<appRoot>/.expo/dotnet/` by default (this is the current, not
  a permanent, location — see the output-directory migration note in
  `docs/specs/dotnet-autolinking.md`); it only rewrites files whose content
  changed.
- **Duplicate assembly name error**: two resolved dotnet projects share the
  same effective `assemblyName`; make each module's `assemblyName` unique.
- **iOS staging**: `stage --platform ios` copies
  `<appRoot>/ios/Managed/libExpoDotnetHost.dylib`. **Android staging**:
  `stage --platform android` copies to
  `<appRoot>/android/app/src/main/jniLibs/arm64-v8a/libExpoDotnetHost.so`.
  The Android folder also gets the .NET cryptography jar,
  `libSystem.Security.Cryptography.Native.Android.jar`. Mobile NativeAOT staging
  does not stage `nethost` or managed `.dll` files.
- **Desktop staging**: `stage --platform macos` and `stage --platform windows`
  copy into `<appRoot>/macos/Managed` and `<appRoot>/windows/Managed`. A HostFXR
  build stages the managed assemblies, the runtime config, the deps file and
  the platform `nethost` library. A NativeAOT build stages the single native
  library. Both also write an `ExpoDotnetHost.loader` file that records which
  loader the packaged app uses.
- **`Failed to initialize .NET cryptography` on Android**: the Android adapter
  gives this error when it cannot set up the .NET cryptography library. An error
  with a symbol name, such as `expo_dotnet_initialize_android_crypto`, means
  that the staged host is outdated. Run the link command or a full app build. An
  error with `ClassNotFoundException` means that the app lacks the jar, or that
  a build step removed the classes.
- **Android NativeAOT publish fails looking for the NDK**: set
  `ANDROID_NDK_HOME` (or ensure an NDK is discoverable under `ANDROID_HOME`/
  `ANDROID_SDK_ROOT`).
- For the full command reference, see
  `packages/expo-modules-dotnet-autolinking/README.md`.

## Further reading

- The `modules-core-*.md` specs listed in `docs/specs/README.md` — the
  normative specs behind `## Modules` to `## Lifecycle and runtime context`
  above (attributes, codecs, lifecycle, events, callbacks).
- `docs/specs/dotnet-autolinking.md` — the normative spec behind
  `## Get started`, `## Platform matrix` and `## Troubleshooting` above.
- `docs/specs/promises.md`, `docs/specs/runtime-scheduling.md` — the async/
  threading model behind `## Threading`.
- `## Feature support` — which upstream features exist in C#.
- `## Syntax mapping: C# and Swift and Kotlin` — the same concept in each language.
- `docs/roadmap.md` — direction and what's still planned.
