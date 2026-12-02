namespace Expo.ModulesCore;

/// <summary>A JavaScript <c>Uint16Array</c> over an owned <see cref="ArrayBuffer" />, with <see cref="ushort" /> elements.</summary>
/// <remarks>
/// See <see cref="TypedArray" /> for ownership and <see cref="TypedArray{T}" /> for element access.
/// <see cref="TypedArray.Length" /> is the element count.
/// </remarks>
public sealed class Uint16Array : TypedArray<ushort>
{
  internal Uint16Array(ArrayBuffer buffer, int byteOffset, int byteLength)
      : base(buffer, byteOffset, byteLength)
  {
  }

  /// <inheritdoc />
  public override TypedArrayKind Kind => TypedArrayKind.Uint16Array;

  /// <summary>Allocates a zero-filled native-backed view with <paramref name="length" /> elements.</summary>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when <paramref name="length" /> is negative or the view would be longer than
  /// <see cref="int.MaxValue" /> bytes.
  /// </exception>
  public static Uint16Array Allocate(int length) => AllocateView(length, Create);

  /// <summary>Copies the supplied elements into a new native-backed view.</summary>
  /// <remarks>The new view has storage independent from the supplied span.</remarks>
  /// <exception cref="ArgumentOutOfRangeException">Thrown when the view would be longer than <see cref="int.MaxValue" /> bytes.</exception>
  public static Uint16Array CopyFrom(ReadOnlySpan<ushort> elements) => CopyView(elements, Create);

  /// <inheritdoc />
  public override Uint16Array Retain() => RetainAs(Create);

  private static Uint16Array Create(ArrayBuffer buffer, int byteOffset, int byteLength) =>
      new(buffer, byteOffset, byteLength);
}
