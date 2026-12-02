using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Uint32Array</c>, or an instance of a subclass, to a <see cref="Uint32Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Uint32Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Uint32Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Uint32ArrayCodec : IJavaScriptCodec<Uint32Array>
{
  public static Uint32Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Uint32Array,
          static (buffer, byteOffset, byteLength) => new Uint32Array(buffer, byteOffset, byteLength));

  public static Uint32Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Uint32Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Uint32Array value) => value?.Dispose();
}
