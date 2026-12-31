---
name: expo-jsi-managed-handle-lifetime
description: "Use when reviewing, designing, or editing expo-modules-csharp managed JSI handle ownership: Expo.JSI owned wrappers, JavaScriptHandleScope and scoped refs, host-function callback lifetimes, JavaScriptRuntime.Execute reentrancy, JavaScriptValueCodec and generated module JavaScriptValue ownership transfer, ABI opaque-handle ownership, and leak pitfalls such as .AsValue().AsObject() chains that create undisposed owned wrappers."
---

# Expo JSI Managed Handle Lifetime

## Overview

Use this skill to review bridge-handle lifetime. Keep it focused on ownership:
who must dispose, who may retain, what may escape, and where ownership
transfers.

## First Reads

Read only the files touched by the question. Useful ownership entry points:

- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptValue.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/Internal/JavaScriptHandleScope.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptRuntime.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptObject.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptFunction.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptValueRef.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptObjectRef.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptArguments.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.JSI/JavaScriptHostFunction.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.ModulesCore/Codecs/JavaScriptValueCodec.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.ModulesCore/GeneratedFunction.cs`
- `packages/expo-modules-dotnet/managed/packages/Expo.ModulesCore.Generator/ExpoModulesGenerator.cs`

## Ownership Model

Use these terms consistently:

- Owned wrapper: `JavaScriptValue`, `JavaScriptObject`, `JavaScriptArray`,
  `JavaScriptFunction`, promise wrappers, and error wrappers. If an API returns
  one, the caller owns a native bridge handle and must dispose it unless
  ownership is explicitly transferred or detached.
- Scoped ref: `JavaScriptValueRef`, `JavaScriptObjectRef`, `JavaScriptArrayRef`,
  and `JavaScriptArguments` values. These are temporary views valid only inside
  the current runtime access frame. Do not store, capture, dispose, or return
  them.
- Retain: the explicit transition from scoped ref to owned wrapper. After
  `Retain()`, normal dispose rules apply.
- Detach: the explicit transition from managed owned wrapper to native return
  handling. After `Detach()`, the managed wrapper must not be used again.

Do not say wrappers own JavaScript objects. They own bridge handles.

## Native Runtime Lifetime

For native lifetime work, establish this ownership map before changing code:

```text
Host owns Connector; Connector owns or borrows jsi::Runtime by host type.
RuntimeHandle owns shared RuntimeState.
RuntimeState borrows Connector only while Active or Closing.
RuntimeState owns LongLivedObjectCollection.
Collection owns entries; entries retain RuntimeState until collection erase.
```

The collection must erase entries on release or abandonment to break the
entry/state cycle. A host that controls its runtime thread and still has JSI
access tears down in this order:

```text
prepare runtime handle -> invalidate connector -> tear down managed context
-> release runtime handle -> destroy connector
```

A React Native adapter invalidates the connector first and never enters the
runtime, because React Native can drop queued work without an answer. It ends
its record with `endReactNativeRuntime`.

`JsiRuntimeConnector` remains host-owned. `RuntimeState` only borrows it; its
invalidation path must clear that borrow before the connector is destroyed.
When final long-lived release schedules executor work, retain RuntimeState's
connector coordination through the enqueue itself; do not let an executor
reference escape for later use. Task calls (`ScheduleAsync`, `Execute`,
`CanExecuteSync`) do the opposite: they copy the shared executor reference under
that coordination and use the copy with no lock held.

## Handle Scope

`JavaScriptHandleScope` is the lifetime fence for scoped refs and the
same-runtime reentrancy marker:

- Enter one scope for each managed runtime access frame: `Execute`,
  scheduled runtime work, or host-function callback.
  Do this also when no argument has a handle.
- Dispose scopes in strict stack order.
- A thread reuses the scope memory of each depth. A scoped ref keeps the version
  of its scope, and it throws when the version changed. Use `ThrowIfEnded` or the
  `Scope` property of a ref type before each use of its handle.
- Track only traversal-created temporary handles, such as scoped property reads
  or scoped value-to-object/array conversions.
- Do not track root handles behind owned wrappers, `thisValue`, or callback
  arguments. Those are owned or borrowed by another frame.
- If `JavaScriptRuntime.Execute` is called while a scope is already current for
  the same runtime, run inline under a nested handle scope instead of calling
  the host sync scheduler. The nested scope preserves temporary-handle cleanup;
  avoiding scheduler reentry prevents React Native sync deadlocks.

## Traversal Rules

For temporary reads, prefer `Ref` traversal so intermediate values are scoped:

```csharp
var name = value.Ref.AsObject().GetProperty("name").AsString();
```

For an escaping value, retain explicitly:

```csharp
using var name = value.Ref.AsObject().GetProperty("name").Retain();
```

Every owned conversion result is independently owned:

```csharp
using var functionValue = function.AsValue();
using var functionObject = functionValue.AsObject();
```

Flag fluent chains that hide owned intermediates:

```csharp
// Risky: AsValue() returns an owned JavaScriptValue that is never disposed.
using var objectWrapper = function.AsValue().AsObject();

// Preferred when an owned object must escape.
using var value = function.AsValue();
using var objectWrapper = value.AsObject();

// Preferred for temporary inspection.
using var value = function.AsValue();
var objectRef = value.Ref.AsObject();
```

Search for chained owned conversions:

```sh
rg "\\.AsValue\\(\\)\\.(AsObject|AsArray|AsFunction)\\(" packages/expo-modules-dotnet
rg "\\.(AsObject|AsArray|AsFunction)\\(\\)\\.(AsValue|AsObject|GetProperty)\\(" packages/expo-modules-dotnet
```

Treat each match as suspicious until a named `using var` or scoped-ref path
proves all owned handles are released.

## Host Functions

`thisValue`, `JavaScriptArguments`, and argument refs are callback-scoped. Do
not capture them after the callback returns. `JavaScriptArguments` points to
memory of the native call, so a later read is a read of freed memory. Decode
before leaving the callback; for async generated functions, validate and decode
before `await`.

Host functions return an owned `JavaScriptValue`, or a `JavaScriptResult`, which
can own one. After return, native bridge code takes that handle. Do not dispose
it after returning it.

## Generated Module Ownership

Every `IJavaScriptCodec<T>` follows one contract. A leaf is a
`JavaScriptValue`, a `JavaScriptObject`, an `ArrayBuffer`, a typed array, or a
`DataView` wrapper. A
typed array or `DataView` owns one `ArrayBuffer` lease. While a byte or element
callback borrows JavaScript-backed bytes, `Expo.JSI` refuses every call that
can run JavaScript on that runtime. The runtime context owns the prototype cache
of the typed array codecs, filled at the first decode and released at context
teardown.

- `Decode` gives the caller every leaf in the result.
- `Encode` returns a new JavaScript value. It never disposes `value` or a leaf
  in it.
- `Release` disposes every leaf in `value`. Null or default releases nothing.

Generated glue calls `Release` in a `finally` for leaf-bearing arguments and
results. Authored code follows four rules, at any depth:

1. A leaf parameter is valid until the call ends (async: until the returned
   `Task` completes). To keep it, call `Retain()`.
2. A leaf you return is no longer yours.
3. A leaf you pass to a callback or an event stays yours. Keep it alive until
   the call or the returned `Task` completes.
4. A leaf you get back from a callback is yours. Dispose it.

Only mention `_expoDotnet`, `EventEmitter`, `NativeModule`, or class/prototype
ABI when they affect ownership of retained handles or callback/listener state.
Otherwise leave module-boundary guidance to the specs.

## Review Checklist

Before accepting a change in this area, verify:

- Every owned wrapper returned by an API is disposed, transferred, or detached.
- Handle scopes are entered for runtime access and disposed in stack order.
- Fluent chains do not hide undisposed owned wrappers.
- Scoped refs do not escape the runtime frame, host-function callback, or
  generated async pre-await decode phase.
- Codecs follow the `Decode` / `Encode` / `Release` contract, and every
  leaf-bearing codec overrides `Release`.
- Callback/listener state has a clear owner and exactly one release path.
