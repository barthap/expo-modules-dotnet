using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>DataView</c>, or an instance of a subclass, to a <see cref="DataView" /> with no copy.</summary>
/// <remarks>
/// Decode proves the value with <c>DataView.prototype.isPrototypeOf</c>. A typed array is rejected
/// with <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>DataView</c> over the
/// encoded buffer with the byte offset and the byte length.
/// </remarks>
public readonly struct DataViewCodec : IJavaScriptCodec<DataView>
{
  public static DataView Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    var prototypes = TypedArrayCodecCore.PrototypesOf(context);
    if (!value.IsObject || !prototypes.IsDataView(value, runtime))
    {
      throw TypedArrayCodecCore.Reject(value, runtime, prototypes, ExpectedView.AnyDataView, probeTypedArrayKinds: true);
    }

    var buffer = TypedArrayCodecCore.RetainBuffer(
        value, runtime, context, ExpectedView.AnyDataView, TypedArrayCodecCore.DataViewName,
        out var byteOffset, out var byteLength);
    try
    {
      return new DataView(buffer, byteOffset, byteLength);
    }
    catch
    {
      buffer.Dispose();
      throw;
    }
  }

  public static DataView Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(DataView value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeDataView(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(DataView value) => value?.Dispose();
}
