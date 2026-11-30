namespace Expo.ModulesCore;

/// <summary>A JavaScript <c>Uint8ClampedArray</c> over an owned <see cref="ArrayBuffer" />, with <see cref="byte" /> elements.</summary>
/// <remarks>
/// See <see cref="TypedArray" /> for ownership and <see cref="TypedArray{T}" /> for element access.
/// <see cref="TypedArray.Length" /> is the element count.
/// A C# write stores the byte as given. Clamping is a rule of JavaScript writes only.
/// </remarks>
public sealed class Uint8ClampedArray : TypedArray<byte>
{
  internal Uint8ClampedArray(ArrayBuffer buffer, int byteOffset, int byteLength)
      : base(buffer, byteOffset, byteLength)
  {
  }

  /// <inheritdoc />
  public override TypedArrayKind Kind => TypedArrayKind.Uint8ClampedArray;

  /// <summary>Allocates a zero-filled native-backed view with <paramref name="length" /> elements.</summary>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when <paramref name="length" /> is negative or the view would be longer than
  /// <see cref="int.MaxValue" /> bytes.
  /// </exception>
  public static Uint8ClampedArray Allocate(int length) => AllocateView(length, Create);

  /// <summary>Copies the supplied elements into a new native-backed view.</summary>
  /// <remarks>The new view has storage independent from the supplied span.</remarks>
  /// <exception cref="ArgumentOutOfRangeException">Thrown when the view would be longer than <see cref="int.MaxValue" /> bytes.</exception>
  public static Uint8ClampedArray CopyFrom(ReadOnlySpan<byte> elements) => CopyView(elements, Create);

  /// <inheritdoc />
  public override Uint8ClampedArray Retain() => RetainAs(Create);

  private static Uint8ClampedArray Create(ArrayBuffer buffer, int byteOffset, int byteLength) =>
      new(buffer, byteOffset, byteLength);
}
