using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>BigUint64Array</c>, or an instance of a subclass, to a <see cref="BigUint64Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>BigUint64Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>BigUint64Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct BigUint64ArrayCodec : IJavaScriptCodec<BigUint64Array>
{
  public static BigUint64Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.BigUint64Array,
          static (buffer, byteOffset, byteLength) => new BigUint64Array(buffer, byteOffset, byteLength));

  public static BigUint64Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(BigUint64Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(BigUint64Array value) => value?.Dispose();
}
