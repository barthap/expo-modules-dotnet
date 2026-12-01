using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

// What a typed array or DataView codec expects, for its error text. The texts are built only on
// the failure path, so a successful decode allocates no string.
internal readonly record struct ExpectedView(TypedArrayKind? Kind, bool IsDataView)
{
  public static ExpectedView AnyTypedArray => new(null, false);

  public static ExpectedView AnyDataView => new(null, true);

  public static ExpectedView ForKind(TypedArrayKind kind) => new(kind, false);

  public string Text =>
      IsDataView ? "a DataView"
      : Kind is { } kind ? TypedArrayCodecCore.WithArticle(TypedArrayKinds.NameOf(kind))
      : "a typed array, such as a Uint8Array";

  public string ExampleConstructor =>
      IsDataView ? "DataView"
      : Kind is { } kind ? TypedArrayKinds.NameOf(kind)
      : "Uint8Array";
}

// The kind probe, the view-field read, the error text, and encode for the typed array and
// DataView codecs. The codecs are thin structs that call this helper with a constant kind.
internal static class TypedArrayCodecCore
{
  internal const string DataViewName = "DataView";

  // %TypedArray%.prototype has no global name. It is the prototype of Uint8Array.prototype, and
  // Uint8Array is the anchor because the bridge already needs it.
  private const string AnchorName = "Uint8Array";

  internal static string WithArticle(string name) =>
      (name.StartsWith("Int", StringComparison.Ordinal) ? "an " : "a ") + name;

  internal static TView DecodeKind<TView>(
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context,
      TypedArrayKind kind,
      Func<ArrayBuffer, int, int, TView> create)
      where TView : TypedArray
  {
    var name = TypedArrayKinds.NameOf(kind);
    if (!value.IsObject || !IsKind(value, runtime, name))
    {
      throw Reject(value, runtime, ExpectedView.ForKind(kind), probeTypedArrayKinds: true);
    }

    var buffer = RetainBuffer(value, runtime, context, ExpectedView.ForKind(kind), name, out var byteOffset, out var byteLength);
    try
    {
      return create(buffer, byteOffset, byteLength);
    }
    catch
    {
      buffer.Dispose();
      throw;
    }
  }

  // Reads buffer, byteOffset, and byteLength after a passed probe. A field that cannot describe a
  // view throws before the buffer is retained, so a failed decode holds no lease. The received text
  // names the kind that passed the probe and the field, because "Expected a Uint8Array, but got a
  // Uint8Array" would not tell the caller what is wrong.
  internal static ArrayBuffer RetainBuffer(
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context,
      ExpectedView expected,
      string receivedName,
      out int byteOffset,
      out int byteLength)
  {
    var obj = value.AsObject();
    var bufferValue = obj.GetProperty("buffer");
    if (!bufferValue.IsArrayBuffer)
    {
      throw FieldError(expected, receivedName, "buffer is not an ArrayBuffer");
    }

    byteOffset = ReadField(obj.GetProperty("byteOffset"), expected, receivedName, "byteOffset");
    byteLength = ReadField(obj.GetProperty("byteLength"), expected, receivedName, "byteLength");
    return ArrayBufferCodec.Decode(bufferValue, runtime, context);
  }

  // A kind is proved by prototype-chain membership, so a subclass instance passes and the probe
  // keeps no state. The upstream Android probe, which calls
  // the intrinsic %TypedArray%.prototype[Symbol.toStringTag] getter, was rejected: it needs a cached
  // function handle per runtime, and it rejects a prototype spoof that the view-range checks already
  // make safe. A global that is missing or of the wrong type is no match, so an engine without one
  // kind rejects that kind and keeps the others working.
  internal static bool IsKind(JavaScriptValueRef value, JavaScriptRuntime runtime, string constructorName)
  {
    using var global = runtime.Global();
    using var prototype = TryGetPrototype(global, constructorName);
    if (prototype is null)
    {
      return false;
    }
    using var isPrototypeOf = TryGetFunction(prototype, "isPrototypeOf");
    if (isPrototypeOf is null)
    {
      return false;
    }
    using var candidate = value.Retain();
    return IsPrototypeOf(isPrototypeOf, prototype, candidate);
  }

  // The kind of a value that passes the %TypedArray% pre-check and then one kind probe, in
  // TypedArrayKind order, or null. The pre-check makes a value that is not a typed array cost one
  // check instead of eleven, which matters for a union whose TypedArray case comes before a record
  // case. No kind's prototype is in the chain of another kind, so the order changes only the cost.
  internal static TypedArrayKind? ProbeAnyKind(JavaScriptValueRef value, JavaScriptRuntime runtime)
  {
    using var global = runtime.Global();
    using var anchor = TryGetPrototype(global, AnchorName);
    if (anchor is null)
    {
      return null;
    }
    using var isPrototypeOf = TryGetFunction(anchor, "isPrototypeOf");
    if (isPrototypeOf is null)
    {
      return null;
    }
    using var typedArrayPrototype = TryGetTypedArrayPrototype(global, anchor);
    if (typedArrayPrototype is null)
    {
      return null;
    }
    using var candidate = value.Retain();
    if (!IsPrototypeOf(isPrototypeOf, typedArrayPrototype, candidate))
    {
      return null;
    }

    foreach (var kind in TypedArrayKinds.All)
    {
      using var prototype = TryGetPrototype(global, TypedArrayKinds.NameOf(kind));
      if (prototype is not null && IsPrototypeOf(isPrototypeOf, prototype, candidate))
      {
        return kind;
      }
    }
    return null;
  }

  internal static bool IsDataView(JavaScriptValueRef value, JavaScriptRuntime runtime) =>
      IsKind(value, runtime, DataViewName);

  // Runs on the failure path only. A view of another kind is a kind mismatch; every other value is
  // not a typed array. `probeTypedArrayKinds` is false when the caller's own probe already ruled
  // out the eleven kinds.
  internal static CodedException Reject(
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      ExpectedView expected,
      bool probeTypedArrayKinds)
  {
    var received = value.Kind switch
    {
      JavaScriptValueKind.ArrayBuffer =>
          $"an ArrayBuffer. Pass a view of the buffer, for example `new {expected.ExampleConstructor}(buffer)`",
      JavaScriptValueKind.Undefined => DescribeUndefinedKind(value, runtime),
      JavaScriptValueKind.Null => "null",
      JavaScriptValueKind.Bool => "a boolean",
      JavaScriptValueKind.Number => "a number",
      JavaScriptValueKind.String => "a string",
      JavaScriptValueKind.Function => "a function",
      _ => null,
    };
    if (received is not null)
    {
      return new NotTypedArrayException(expected.Text, received);
    }

    var view = DescribeView(value, runtime, probeTypedArrayKinds);
    return view is null
        ? new NotTypedArrayException(expected.Text, "another object")
        : new TypedArrayKindMismatchException(expected.Text, view);
  }

  internal static JavaScriptValue EncodeTypedArray(TypedArray value, JavaScriptRuntime runtime)
  {
    ArgumentNullException.ThrowIfNull(value);
    return EncodeView(value.Buffer, value.ByteOffset, value.Length, TypedArrayKinds.NameOf(value.Kind), runtime);
  }

  internal static JavaScriptValue EncodeDataView(DataView value, JavaScriptRuntime runtime)
  {
    ArgumentNullException.ThrowIfNull(value);
    return EncodeView(value.Buffer, value.ByteOffset, value.ByteLength, DataViewName, runtime);
  }

  // A new view over the encoded buffer: a view holds a buffer lease, not a handle to the JavaScript
  // view object, so a JavaScript-backed buffer keeps its identity and the view object does not. The
  // third argument is the element count for a typed array and the byte length for a DataView.
  private static JavaScriptValue EncodeView(
      ArrayBuffer buffer,
      int byteOffset,
      int lengthArgument,
      string constructorName,
      JavaScriptRuntime runtime)
  {
    using var global = runtime.Global();
    using var constructorValue = global.GetProperty(constructorName);
    if (!constructorValue.IsFunction)
    {
      throw new InvalidOperationException(
          $"The JavaScript runtime has no global {constructorName} constructor.");
    }
    using var constructor = constructorValue.AsFunction();
    using var bufferValue = buffer.Encode(runtime);
    using var offset = runtime.CreateNumber(byteOffset);
    using var length = runtime.CreateNumber(lengthArgument);
    return constructor.CallAsConstructor(bufferValue, offset, length);
  }

  private static string? DescribeView(JavaScriptValueRef value, JavaScriptRuntime runtime, bool probeTypedArrayKinds)
  {
    if (probeTypedArrayKinds && ProbeAnyKind(value, runtime) is { } kind)
    {
      return WithArticle(TypedArrayKinds.NameOf(kind));
    }
    return IsDataView(value, runtime) ? "a DataView" : null;
  }

  // The bridge reads the kind of a symbol and of a bigint as Undefined. Object.prototype.toString
  // tells them apart from undefined with existing calls; it runs only on the failure path.
  private static string DescribeUndefinedKind(JavaScriptValueRef value, JavaScriptRuntime runtime)
  {
    using var global = runtime.Global();
    using var objectValue = global.GetProperty("Object");
    if (!objectValue.IsFunction)
    {
      return "undefined";
    }
    using var objectConstructor = objectValue.AsObject();
    using var prototypeValue = objectConstructor.GetProperty("prototype");
    if (!prototypeValue.IsObject)
    {
      return "undefined";
    }
    using var objectPrototype = prototypeValue.AsObject();
    using var toStringValue = objectPrototype.GetProperty("toString");
    if (!toStringValue.IsFunction)
    {
      return "undefined";
    }
    using var toString = toStringValue.AsObject();
    using var call = TryGetFunction(toString, "call");
    if (call is null)
    {
      return "undefined";
    }
    using var candidate = value.Retain();
    using var tag = call.CallWithThis(toString, candidate);
    return !tag.IsString ? "undefined" : tag.AsString() switch
    {
      "[object Symbol]" => "a symbol",
      "[object BigInt]" => "a bigint",
      _ => "undefined",
    };
  }

  private static int ReadField(JavaScriptValueRef field, ExpectedView expected, string receivedName, string fieldName)
  {
    if (field.IsDouble)
    {
      var number = field.AsDouble();
      if (number >= 0 && number <= int.MaxValue && number == Math.Truncate(number))
      {
        return (int)number;
      }
    }
    throw FieldError(expected, receivedName, $"{fieldName} is not a whole number from 0 to 2147483647");
  }

  private static NotTypedArrayException FieldError(ExpectedView expected, string receivedName, string problem) =>
      new(expected.Text, $"{WithArticle(receivedName)} whose {problem}");

  private static JavaScriptObject? TryGetPrototype(JavaScriptObject global, string constructorName)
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

  internal static JavaScriptFunction? TryGetFunction(JavaScriptObject owner, string name)
  {
    using var value = owner.GetProperty(name);
    return value.IsFunction ? value.AsFunction() : null;
  }

  private static JavaScriptObject? TryGetTypedArrayPrototype(JavaScriptObject global, JavaScriptObject anchor)
  {
    using var objectValue = global.GetProperty("Object");
    if (!objectValue.IsFunction)
    {
      return null;
    }
    using var objectConstructor = objectValue.AsObject();
    using var getPrototypeOf = TryGetFunction(objectConstructor, "getPrototypeOf");
    if (getPrototypeOf is null)
    {
      return null;
    }
    using var result = getPrototypeOf.CallWithThis(objectConstructor, anchor);
    return result.IsObject ? result.AsObject() : null;
  }

  private static bool IsPrototypeOf(JavaScriptFunction isPrototypeOf, JavaScriptObject prototype, JavaScriptValue candidate)
  {
    using var verdict = isPrototypeOf.CallWithThis(prototype, candidate);
    return verdict.IsBool && verdict.AsBool();
  }
}
