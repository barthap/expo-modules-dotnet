using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Uint8Array</c>, or an instance of a subclass, to a <see cref="Uint8Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Uint8Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Uint8Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Uint8ArrayCodec : IJavaScriptCodec<Uint8Array>
{
  public static Uint8Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Uint8Array,
          static (buffer, byteOffset, byteLength) => new Uint8Array(buffer, byteOffset, byteLength));

  public static Uint8Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Uint8Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Uint8Array value) => value?.Dispose();

  public static JavaScriptValue EncodeCopy(ReadOnlySpan<byte> bytes, JavaScriptRuntime runtime)
  {
    using var view = Uint8Array.CopyFrom(bytes);
    return TypedArrayCodecCore.EncodeTypedArray(view, runtime);
  }
}
