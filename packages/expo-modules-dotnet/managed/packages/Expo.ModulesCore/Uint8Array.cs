namespace Expo.ModulesCore;

/// <summary>A JavaScript <c>Uint8Array</c> over an owned <see cref="ArrayBuffer" />, accepted by generated Expo module bindings.</summary>
/// <remarks>
/// See <see cref="TypedArray" /> for ownership. One element is one byte, so
/// <see cref="TypedArray.Length" /> is the byte count. A parameter accepts any <c>Uint8Array</c>
/// instance, including a subclass such as a <c>Buffer</c> polyfill.
/// </remarks>
public sealed class Uint8Array : TypedArray<byte>
{
  /// <summary>Creates a view over <paramref name="buffer" />; the view owns the buffer only when this constructor succeeds.</summary>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="buffer" /> is <see langword="null" />.</exception>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when an argument is negative or the view extends past the end of the buffer.
  /// </exception>
  internal Uint8Array(ArrayBuffer buffer, int byteOffset, int length)
      : base(buffer, byteOffset, length)
  {
  }

  /// <inheritdoc />
  public override TypedArrayKind Kind => TypedArrayKind.Uint8Array;

  /// <summary>Allocates a zero-filled native-backed view with the requested length.</summary>
  /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="length" /> is negative.</exception>
  public static Uint8Array Allocate(int length) => AllocateView(length, Create);

  /// <summary>Copies the supplied bytes into a new native-backed view.</summary>
  /// <remarks>The new view has storage independent from the supplied span.</remarks>
  public static Uint8Array CopyFrom(ReadOnlySpan<byte> bytes) => CopyView(bytes, Create);

  /// <inheritdoc />
  public override Uint8Array Retain() => RetainAs(Create);

  private static Uint8Array Create(ArrayBuffer buffer, int byteOffset, int byteLength) =>
      new(buffer, byteOffset, byteLength);
}
