namespace Expo.ModulesCore;

// The JavaScript global name and the element size of each kind. A switch instead of
// Enum.ToString keeps the names free of runtime metadata under NativeAOT.
internal static class TypedArrayKinds
{
  // In TypedArrayKind order, which is also the probe order of TypedArrayCodec.
  internal static readonly TypedArrayKind[] All =
  [
    TypedArrayKind.Int8Array,
    TypedArrayKind.Uint8Array,
    TypedArrayKind.Uint8ClampedArray,
    TypedArrayKind.Int16Array,
    TypedArrayKind.Uint16Array,
    TypedArrayKind.Int32Array,
    TypedArrayKind.Uint32Array,
    TypedArrayKind.Float32Array,
    TypedArrayKind.Float64Array,
    TypedArrayKind.BigInt64Array,
    TypedArrayKind.BigUint64Array,
  ];

  internal static string NameOf(TypedArrayKind kind) => kind switch
  {
    TypedArrayKind.Int8Array => "Int8Array",
    TypedArrayKind.Uint8Array => "Uint8Array",
    TypedArrayKind.Uint8ClampedArray => "Uint8ClampedArray",
    TypedArrayKind.Int16Array => "Int16Array",
    TypedArrayKind.Uint16Array => "Uint16Array",
    TypedArrayKind.Int32Array => "Int32Array",
    TypedArrayKind.Uint32Array => "Uint32Array",
    TypedArrayKind.Float32Array => "Float32Array",
    TypedArrayKind.Float64Array => "Float64Array",
    TypedArrayKind.BigInt64Array => "BigInt64Array",
    TypedArrayKind.BigUint64Array => "BigUint64Array",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown typed array kind."),
  };

  internal static int BytesPerElementOf(TypedArrayKind kind) => kind switch
  {
    TypedArrayKind.Int8Array or TypedArrayKind.Uint8Array or TypedArrayKind.Uint8ClampedArray => 1,
    TypedArrayKind.Int16Array or TypedArrayKind.Uint16Array => 2,
    TypedArrayKind.Int32Array or TypedArrayKind.Uint32Array or TypedArrayKind.Float32Array => 4,
    TypedArrayKind.Float64Array or TypedArrayKind.BigInt64Array or TypedArrayKind.BigUint64Array => 8,
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown typed array kind."),
  };
}
