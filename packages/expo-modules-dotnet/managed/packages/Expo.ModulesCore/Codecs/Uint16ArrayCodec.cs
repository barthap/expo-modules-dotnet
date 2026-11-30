using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Uint16Array</c>, or an instance of a subclass, to a <see cref="Uint16Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Uint16Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Uint16Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Uint16ArrayCodec : IJavaScriptCodec<Uint16Array>
{
  public static Uint16Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Uint16Array,
          static (buffer, byteOffset, byteLength) => new Uint16Array(buffer, byteOffset, byteLength));

  public static Uint16Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Uint16Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Uint16Array value) => value?.Dispose();
}
