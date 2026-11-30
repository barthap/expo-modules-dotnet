namespace Expo.ModulesCore;

/// <summary>The kind of a JavaScript typed array.</summary>
/// <remarks>
/// The eleven kinds that upstream iOS and Android support. <c>Float16Array</c> and other kinds are
/// not supported, and a view of such a kind is rejected as another object.
/// </remarks>
public enum TypedArrayKind
{
  Int8Array,
  Uint8Array,
  Uint8ClampedArray,
  Int16Array,
  Uint16Array,
  Int32Array,
  Uint32Array,
  Float32Array,
  Float64Array,
  BigInt64Array,
  BigUint64Array,
}
