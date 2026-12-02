using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

// @ref docs/specs/modules-core-codecs.md "Typed Array Codecs Prove The Kind By Prototype"
// The prototypes that the typed array and DataView probes test against. The runtime context owns
// one cache. The first probe reads, from the globals, the prototype of each kind and of DataView,
// the isPrototypeOf function of each of those prototypes, and %TypedArray%.prototype. Every later
// probe is one isPrototypeOf call. A probe that read the globals on every decode would make a
// TypedArray parameter that receives the last kind cost more than 5 times a Uint8Array parameter
// on the testhost.
//
// A kind is proved by prototype-chain membership, so a subclass instance passes. The upstream
// Android probe, which calls the intrinsic %TypedArray%.prototype[Symbol.toStringTag] getter, was
// rejected: it rejects a prototype spoof that the view-range checks already make safe. A global that
// is missing or of the wrong type at the first probe is no match for the life of the cache, so an
// engine without one kind rejects that kind and keeps the others working. The exception is
// ProbeAnyKind, which needs the Uint8Array anchor and %TypedArray%.prototype: without either, it
// finds no kind at all. A global replaced or added after the first probe is not seen.
//
// Every member runs with runtime access, on the thread that runs JavaScript, so the cache takes no
// lock.
internal sealed class TypedArrayPrototypes : IDisposable
{
  private Snapshot? snapshot;
  private bool disposed;

  internal bool IsKind(JavaScriptValueRef value, JavaScriptRuntime runtime, TypedArrayKind kind) =>
      GetSnapshot(runtime).Kinds[(int)kind].Contains(value);

  internal bool IsDataView(JavaScriptValueRef value, JavaScriptRuntime runtime) =>
      GetSnapshot(runtime).DataViewEntry.Contains(value);

  // The kind of a value that passes the %TypedArray% pre-check and then one kind probe, in
  // TypedArrayKind order, or null. The pre-check makes a value that is not a typed array cost one
  // call instead of eleven, which matters for a union whose TypedArray case comes before a record
  // case. All twelve calls use the isPrototypeOf function of the Uint8Array anchor. No kind's
  // prototype is in the chain of another kind, so the order changes only the cost.
  internal TypedArrayKind? ProbeAnyKind(JavaScriptValueRef value, JavaScriptRuntime runtime)
  {
    var current = GetSnapshot(runtime);
    if (current.Kinds[(int)TypedArrayKind.Uint8Array].IsPrototypeOf is not { } isPrototypeOf
        || current.TypedArrayPrototype is not { } typedArrayPrototype)
    {
      return null;
    }

    using var candidate = value.Retain();
    if (!IsInChain(isPrototypeOf, typedArrayPrototype, candidate))
    {
      return null;
    }

    foreach (var kind in TypedArrayKinds.All)
    {
      if (current.Kinds[(int)kind].Prototype is { } prototype && IsInChain(isPrototypeOf, prototype, candidate))
      {
        return kind;
      }
    }
    return null;
  }

  public void Dispose()
  {
    if (disposed)
    {
      return;
    }

    disposed = true;
    var current = snapshot;
    snapshot = null;
    current?.Dispose();
  }

  private Snapshot GetSnapshot(JavaScriptRuntime runtime)
  {
    ObjectDisposedException.ThrowIf(disposed, this);
    return snapshot ?? Fill(runtime);
  }

  // The read runs JavaScript (property getters and Object.getPrototypeOf), which can start another
  // probe with this cache, and that probe fills the cache first. A snapshot is published only when it
  // is whole, and a snapshot that lost that race is released, so the cache holds one set of handles.
  private Snapshot Fill(JavaScriptRuntime runtime)
  {
    var read = Snapshot.Read(runtime);
    if (disposed || snapshot is not null)
    {
      read.Dispose();
      ObjectDisposedException.ThrowIf(disposed, this);
      return snapshot!;
    }

    snapshot = read;
    return read;
  }

  private static bool IsInChain(JavaScriptFunction isPrototypeOf, JavaScriptObject prototype, JavaScriptValue candidate)
  {
    using var verdict = isPrototypeOf.CallWithThis(prototype, candidate);
    return verdict.IsBool && verdict.AsBool();
  }

  // One prototype with the isPrototypeOf function read from it. The prototype is null when its
  // constructor was missing or of the wrong type. The function is null when the prototype's
  // isPrototypeOf was not a function; ProbeAnyKind still uses the prototype with the anchor function.
  private readonly struct Entry(JavaScriptObject? prototype, JavaScriptFunction? isPrototypeOf)
  {
    public JavaScriptObject? Prototype { get; } = prototype;

    public JavaScriptFunction? IsPrototypeOf { get; } = isPrototypeOf;

    public bool Contains(JavaScriptValueRef value)
    {
      if (Prototype is not { } held || IsPrototypeOf is not { } check)
      {
        return false;
      }

      using var candidate = value.Retain();
      return IsInChain(check, held, candidate);
    }

    public void Dispose()
    {
      Prototype?.Dispose();
      IsPrototypeOf?.Dispose();
    }
  }

  private sealed class Snapshot : IDisposable
  {
    public Entry[] Kinds { get; } = new Entry[TypedArrayKinds.All.Length];

    public Entry DataViewEntry { get; private set; }

    public JavaScriptObject? TypedArrayPrototype { get; private set; }

    // Reads every entry. On a failure it releases what it read and rethrows.
    public static Snapshot Read(JavaScriptRuntime runtime)
    {
      var read = new Snapshot();
      try
      {
        using var global = runtime.Global();
        foreach (var kind in TypedArrayKinds.All)
        {
          read.Kinds[(int)kind] = ReadEntry(global, TypedArrayKinds.NameOf(kind));
        }
        read.DataViewEntry = ReadEntry(global, TypedArrayCodecCore.DataViewName);

        // %TypedArray%.prototype has no global name. It is the prototype of Uint8Array.prototype, and
        // Uint8Array is the anchor because the bridge already needs it.
        if (read.Kinds[(int)TypedArrayKind.Uint8Array].Prototype is { } anchor)
        {
          read.TypedArrayPrototype = ReadTypedArrayPrototype(global, anchor);
        }
        return read;
      }
      catch
      {
        read.Dispose();
        throw;
      }
    }

    public void Dispose()
    {
      foreach (var entry in Kinds)
      {
        entry.Dispose();
      }
      DataViewEntry.Dispose();
      TypedArrayPrototype?.Dispose();
    }

    private static Entry ReadEntry(JavaScriptObject global, string constructorName)
    {
      var prototype = ReadPrototype(global, constructorName);
      if (prototype is null)
      {
        return default;
      }

      try
      {
        return new Entry(prototype, TypedArrayCodecCore.TryGetFunction(prototype, "isPrototypeOf"));
      }
      catch
      {
        prototype.Dispose();
        throw;
      }
    }

    private static JavaScriptObject? ReadPrototype(JavaScriptObject global, string constructorName)
    {
      using var constructorValue = global.GetProperty(constructorName);
      if (!constructorValue.IsFunction)
      {
        return null;
      }
      using var constructor = constructorValue.AsObject();
      using var prototypeValue = constructor.GetProperty("prototype");
      return prototypeValue.IsObject ? prototypeValue.AsObject() : null;
    }

    private static JavaScriptObject? ReadTypedArrayPrototype(JavaScriptObject global, JavaScriptObject anchor)
    {
      using var objectValue = global.GetProperty("Object");
      if (!objectValue.IsFunction)
      {
        return null;
      }
      using var objectConstructor = objectValue.AsObject();
      using var getPrototypeOf = TypedArrayCodecCore.TryGetFunction(objectConstructor, "getPrototypeOf");
      if (getPrototypeOf is null)
      {
        return null;
      }
      using var result = getPrototypeOf.CallWithThis(objectConstructor, anchor);
      return result.IsObject ? result.AsObject() : null;
    }
  }
}
