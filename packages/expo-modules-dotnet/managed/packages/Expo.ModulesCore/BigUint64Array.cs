namespace Expo.ModulesCore;

/// <summary>A JavaScript <c>BigUint64Array</c> over an owned <see cref="ArrayBuffer" />, with <see cref="ulong" /> elements.</summary>
/// <remarks>
/// See <see cref="TypedArray" /> for ownership and <see cref="TypedArray{T}" /> for element access.
/// <see cref="TypedArray.Length" /> is the element count.
/// Elements are read and written as 64-bit integers straight from the buffer. No JavaScript BigInt value crosses the bridge.
/// </remarks>
public sealed class BigUint64Array : TypedArray<ulong>
{
  internal BigUint64Array(ArrayBuffer buffer, int byteOffset, int byteLength)
      : base(buffer, byteOffset, byteLength)
  {
  }

  /// <inheritdoc />
  public override TypedArrayKind Kind => TypedArrayKind.BigUint64Array;

  /// <summary>Allocates a zero-filled native-backed view with <paramref name="length" /> elements.</summary>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when <paramref name="length" /> is negative or the view would be longer than
  /// <see cref="int.MaxValue" /> bytes.
  /// </exception>
  public static BigUint64Array Allocate(int length) => AllocateView(length, Create);

  /// <summary>Copies the supplied elements into a new native-backed view.</summary>
  /// <remarks>The new view has storage independent from the supplied span.</remarks>
  /// <exception cref="ArgumentOutOfRangeException">Thrown when the view would be longer than <see cref="int.MaxValue" /> bytes.</exception>
  public static BigUint64Array CopyFrom(ReadOnlySpan<ulong> elements) => CopyView(elements, Create);

  /// <inheritdoc />
  public override BigUint64Array Retain() => RetainAs(Create);

  private static BigUint64Array Create(ArrayBuffer buffer, int byteOffset, int byteLength) =>
      new(buffer, byteOffset, byteLength);
}
