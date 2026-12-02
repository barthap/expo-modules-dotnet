using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript <c>BigInt64Array</c>, or an instance of a subclass, to a <see cref="BigInt64Array" /> view with no copy.</summary>
/// <remarks>
/// Decode proves the kind with <c>BigInt64Array.prototype.isPrototypeOf</c> and rejects every other
/// value before authored code runs, with <see cref="NotTypedArrayException" /> or
/// <see cref="TypedArrayKindMismatchException" />. Encode builds a new <c>BigInt64Array</c> over the
/// encoded buffer.
/// </remarks>
public readonly struct BigInt64ArrayCodec : IJavaScriptCodec<BigInt64Array>
{
  public static BigInt64Array Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.DecodeKind(
          value,
          runtime,
          context,
          TypedArrayKind.BigInt64Array,
          static (buffer, byteOffset, byteLength) => new BigInt64Array(buffer, byteOffset, byteLength));

  public static BigInt64Array Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(BigInt64Array value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(BigInt64Array value) => value?.Dispose();
}
