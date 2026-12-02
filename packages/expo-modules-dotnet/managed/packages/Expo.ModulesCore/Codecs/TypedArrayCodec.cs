using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a JavaScript typed array of any of the eleven kinds to the sealed <see cref="TypedArray" /> type of its kind, with no copy.</summary>
/// <remarks>
/// Decode first checks that <c>%TypedArray%.prototype</c> is in the prototype chain, then probes the
/// kinds in <see cref="TypedArrayKind" /> order. The prototypes come from the cache that the runtime context owns,
/// so decode throws <see cref="ArgumentNullException" /> for a null context. A <c>DataView</c> is not a typed array and is
/// rejected. Encode builds a new view of the kind of the value.
/// </remarks>
public readonly struct TypedArrayCodec : IJavaScriptCodec<TypedArray>
{
  public static TypedArray Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    var prototypes = TypedArrayCodecCore.PrototypesOf(context);
    if (!value.IsObject || prototypes.ProbeAnyKind(value, runtime) is not { } kind)
    {
      // The probe already ruled out the eleven kinds, so the error text checks only for a DataView.
      throw TypedArrayCodecCore.Reject(value, runtime, prototypes, ExpectedView.AnyTypedArray, probeTypedArrayKinds: false);
    }

    var buffer = TypedArrayCodecCore.RetainBuffer(
        value, runtime, context, ExpectedView.AnyTypedArray, TypedArrayKinds.NameOf(kind),
        out var byteOffset, out var byteLength);
    try
    {
      return Create(kind, buffer, byteOffset, byteLength);
    }
    catch
    {
      buffer.Dispose();
      throw;
    }
  }

  public static TypedArray Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Decode(value.Ref, runtime, context);

  public static JavaScriptValue Encode(TypedArray value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.EncodeTypedArray(value, runtime);

  /// <summary>Disposes <paramref name="value"/>. A null view does nothing.</summary>
  public static void Release(TypedArray value) => value?.Dispose();

  // A switch over the kind, not reflection: every view type is named at build time.
  private static TypedArray Create(TypedArrayKind kind, ArrayBuffer buffer, int byteOffset, int byteLength) => kind switch
  {
    TypedArrayKind.Int8Array => new Int8Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Uint8Array => new Uint8Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Uint8ClampedArray => new Uint8ClampedArray(buffer, byteOffset, byteLength),
    TypedArrayKind.Int16Array => new Int16Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Uint16Array => new Uint16Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Int32Array => new Int32Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Uint32Array => new Uint32Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Float32Array => new Float32Array(buffer, byteOffset, byteLength),
    TypedArrayKind.Float64Array => new Float64Array(buffer, byteOffset, byteLength),
    TypedArrayKind.BigInt64Array => new BigInt64Array(buffer, byteOffset, byteLength),
    TypedArrayKind.BigUint64Array => new BigUint64Array(buffer, byteOffset, byteLength),
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown typed array kind."),
  };
}
