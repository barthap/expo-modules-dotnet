using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Float32Array</c>, or an instance of a subclass, to a <see cref="Float32Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Float32Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Float32Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Float32ArrayCodec : IJavaScriptCodec<Float32Array>
{
  public static Float32Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Float32Array,
          static (buffer, byteOffset, byteLength) => new Float32Array(buffer, byteOffset, byteLength));

  public static Float32Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Float32Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Float32Array value) => value?.Dispose();
}
