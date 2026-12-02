using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Float64Array</c>, or an instance of a subclass, to a <see cref="Float64Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Float64Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Float64Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Float64ArrayCodec : IJavaScriptCodec<Float64Array>
{
  public static Float64Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Float64Array,
          static (buffer, byteOffset, byteLength) => new Float64Array(buffer, byteOffset, byteLength));

  public static Float64Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Float64Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Float64Array value) => value?.Dispose();
}
