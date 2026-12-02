using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Int16Array</c>, or an instance of a subclass, to a <see cref="Int16Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Int16Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Int16Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Int16ArrayCodec : IJavaScriptCodec<Int16Array>
{
  public static Int16Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Int16Array,
          static (buffer, byteOffset, byteLength) => new Int16Array(buffer, byteOffset, byteLength));

  public static Int16Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Int16Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Int16Array value) => value?.Dispose();
}
