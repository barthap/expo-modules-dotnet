using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Uint8ClampedArray</c>, or an instance of a subclass, to a <see cref="Uint8ClampedArray" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Uint8ClampedArray.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Uint8ClampedArray</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Uint8ClampedArrayCodec : IJavaScriptCodec<Uint8ClampedArray>
{
  public static Uint8ClampedArray Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Uint8ClampedArray,
          static (buffer, byteOffset, byteLength) => new Uint8ClampedArray(buffer, byteOffset, byteLength));

  public static Uint8ClampedArray Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Uint8ClampedArray value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Uint8ClampedArray value) => value?.Dispose();
}
