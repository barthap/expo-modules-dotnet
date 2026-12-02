using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Int32Array</c>, or an instance of a subclass, to a <see cref="Int32Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Int32Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Int32Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Int32ArrayCodec : IJavaScriptCodec<Int32Array>
{
  public static Int32Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Int32Array,
          static (buffer, byteOffset, byteLength) => new Int32Array(buffer, byteOffset, byteLength));

  public static Int32Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Int32Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Int32Array value) => value?.Dispose();
}
