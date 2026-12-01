namespace Expo.ModulesCore;

// Range checks and byte slicing shared by the typed arrays and DataView. DataView cannot derive
// from TypedArray, so the shared parts live here.
internal static class ArrayBufferViews
{
  // @ref docs/specs/modules-core-codecs.md "Typed Arrays And DataView Are Buffer Views"
  // The offset and the length come from JavaScript properties that a value can shadow, so they are
  // checked against the retained buffer before any byte is lent. An element span also needs the
  // offset and the length to be whole elements.
  internal static void CheckRange(ArrayBuffer buffer, int byteOffset, int byteLength, int bytesPerElement)
  {
    ArgumentNullException.ThrowIfNull(buffer);
    ArgumentOutOfRangeException.ThrowIfNegative(byteOffset);
    ArgumentOutOfRangeException.ThrowIfNegative(byteLength);
    if ((long)byteOffset + byteLength > buffer.ByteLength)
    {
      throw new ArgumentOutOfRangeException(
          nameof(byteLength),
          "The view extends past the end of its buffer."
      );
    }
    if (byteOffset % bytesPerElement != 0)
    {
      throw new ArgumentOutOfRangeException(
          nameof(byteOffset),
          $"The byte offset of the view must be a multiple of {bytesPerElement}."
      );
    }
    if (byteLength % bytesPerElement != 0)
    {
      throw new ArgumentOutOfRangeException(
          nameof(byteLength),
          $"The byte length of the view must be a multiple of {bytesPerElement}."
      );
    }
  }

  // The byte length of a view of `length` elements, checked before anything is allocated.
  internal static int CheckedByteLength(int length, int bytesPerElement, string paramName)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(length, paramName);
    var byteLength = (long)length * bytesPerElement;
    if (byteLength > int.MaxValue)
    {
      throw new ArgumentOutOfRangeException(
          paramName,
          length,
          $"A view of {length} elements of {bytesPerElement} bytes is longer than {int.MaxValue} bytes."
      );
    }
    return (int)byteLength;
  }

  internal static TResult WithBytes<TResult>(
      ArrayBuffer buffer, int byteOffset, int byteLength, ArrayBufferBytesFunc<TResult> action) =>
      buffer.WithBytes(bytes => action(bytes.Slice(byteOffset, byteLength)));

  internal static TResult WithReadOnlyBytes<TResult>(
      ArrayBuffer buffer, int byteOffset, int byteLength, ArrayBufferReadOnlyBytesFunc<TResult> action) =>
      buffer.WithReadOnlyBytes(bytes => action(bytes.Slice(byteOffset, byteLength)));

  internal static Task<TResult> WithBytesAsync<TResult>(
      ArrayBuffer buffer,
      int byteOffset,
      int byteLength,
      ArrayBufferBytesFunc<TResult> action,
      CancellationToken cancellationToken) =>
      buffer.WithBytesAsync(bytes => action(bytes.Slice(byteOffset, byteLength)), cancellationToken);

  internal static Task<TResult> WithReadOnlyBytesAsync<TResult>(
      ArrayBuffer buffer,
      int byteOffset,
      int byteLength,
      ArrayBufferReadOnlyBytesFunc<TResult> action,
      CancellationToken cancellationToken) =>
      buffer.WithReadOnlyBytesAsync(bytes => action(bytes.Slice(byteOffset, byteLength)), cancellationToken);
}
