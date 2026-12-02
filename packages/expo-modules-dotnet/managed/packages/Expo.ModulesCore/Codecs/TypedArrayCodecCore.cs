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

// The view-field read, the error text, and encode for the typed array and DataView codecs. The
// codecs are thin structs that call this helper with a constant kind. The kind probes are in
// TypedArrayPrototypes, which the runtime context owns.
internal static class TypedArrayCodecCore
{
  internal const string DataViewName = "DataView";

  internal static string WithArticle(string name) =>
      (name.StartsWith("Int", StringComparison.Ordinal) ? "an " : "a ") + name;

  // The typed array and DataView codecs probe against the prototype cache of the context, so a
  // decode needs a live context, as a shared-object decode does.
  internal static TypedArrayPrototypes PrototypesOf(DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return context.TypedArrayPrototypes;
  }

  internal static TView DecodeKind<TView>(
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context,
      TypedArrayKind kind,
      Func<ArrayBuffer, int, int, TView> create)
      where TView : TypedArray
  {
    var prototypes = PrototypesOf(context);
    if (!value.IsObject || !prototypes.IsKind(value, runtime, kind))
    {
      throw Reject(value, runtime, prototypes, ExpectedView.ForKind(kind), probeTypedArrayKinds: true);
    }

    var buffer = RetainBuffer(
        value, runtime, context, ExpectedView.ForKind(kind), TypedArrayKinds.NameOf(kind),
        out var byteOffset, out var byteLength);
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

  // @ref docs/specs/modules-core-codecs.md "Typed Array Decode Errors Name Both Kinds"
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

  // @ref docs/specs/modules-core-codecs.md "Typed Array Decode Errors Name Both Kinds"
  // Runs on the failure path only. A view of another kind is a kind mismatch; every other value is
  // not a typed array. `probeTypedArrayKinds` is false when the caller's own probe already ruled
  // out the eleven kinds.
  internal static CodedException Reject(
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      TypedArrayPrototypes prototypes,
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

    var view = DescribeView(value, runtime, prototypes, probeTypedArrayKinds);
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

  // @ref docs/specs/modules-core-codecs.md "Typed Array Codecs Prove The Kind By Prototype"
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

  private static string? DescribeView(
      JavaScriptValueRef value, JavaScriptRuntime runtime, TypedArrayPrototypes prototypes, bool probeTypedArrayKinds)
  {
    if (probeTypedArrayKinds && prototypes.ProbeAnyKind(value, runtime) is { } kind)
    {
      return WithArticle(TypedArrayKinds.NameOf(kind));
    }
    return prototypes.IsDataView(value, runtime) ? "a DataView" : null;
  }

  // @ref docs/specs/modules-core-codecs.md "Typed Array Decode Errors Name Both Kinds"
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

  internal static JavaScriptFunction? TryGetFunction(JavaScriptObject owner, string name)
  {
    using var value = owner.GetProperty(name);
    return value.IsFunction ? value.AsFunction() : null;
  }
}
