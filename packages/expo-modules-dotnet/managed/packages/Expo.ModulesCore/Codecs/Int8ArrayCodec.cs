using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>Int8Array</c>, or an instance of a subclass, to a <see cref="Int8Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>Int8Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>Int8Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct Int8ArrayCodec : IJavaScriptCodec<Int8Array>
{
  public static Int8Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.Int8Array,
          static (buffer, byteOffset, byteLength) => new Int8Array(buffer, byteOffset, byteLength));

  public static Int8Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(Int8Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(Int8Array value) => value?.Dispose();
}
