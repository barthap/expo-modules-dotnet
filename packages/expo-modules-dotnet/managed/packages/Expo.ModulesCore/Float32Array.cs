namespace Expo.ModulesCore;

/// <summary>A JavaScript <c>Float32Array</c> over an owned <see cref="ArrayBuffer" />, with <see cref="float" /> elements.</summary>
/// <remarks>
/// See <see cref="TypedArray" /> for ownership and <see cref="TypedArray{T}" /> for element access.
/// <see cref="TypedArray.Length" /> is the element count.
/// </remarks>
public sealed class Float32Array : TypedArray<float>
{
  internal Float32Array(ArrayBuffer buffer, int byteOffset, int byteLength)
      : base(buffer, byteOffset, byteLength)
  {
  }

  /// <inheritdoc />
  public override TypedArrayKind Kind => TypedArrayKind.Float32Array;

  /// <summary>Allocates a zero-filled native-backed view with <paramref name="length" /> elements.</summary>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when <paramref name="length" /> is negative or the view would be longer than
  /// <see cref="int.MaxValue" /> bytes.
  /// </exception>
  public static Float32Array Allocate(int length) => AllocateView(length, Create);

  /// <summary>Copies the supplied elements into a new native-backed view.</summary>
  /// <remarks>The new view has storage independent from the supplied span.</remarks>
  /// <exception cref="ArgumentOutOfRangeException">Thrown when the view would be longer than <see cref="int.MaxValue" /> bytes.</exception>
  public static Float32Array CopyFrom(ReadOnlySpan<float> elements) => CopyView(elements, Create);

  /// <inheritdoc />
  public override Float32Array Retain() => RetainAs(Create);

  private static Float32Array Create(ArrayBuffer buffer, int byteOffset, int byteLength) =>
      new(buffer, byteOffset, byteLength);
}
