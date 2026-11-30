using System.Runtime.InteropServices;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

public sealed class TypedArrayViewTests
{
  [Fact]
  public void Uint8ArrayIsTheByteKind()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var view = Uint8Array.CopyFrom(new byte[] { 1, 2, 3 });

    TypedArray<byte> typed = view;
    TypedArray untyped = view;
    Assert.Equal(TypedArrayKind.Uint8Array, untyped.Kind);
    Assert.Equal(1, untyped.BytesPerElement);
    Assert.Equal(3, untyped.Length);
    Assert.Equal(3, untyped.ByteLength);
    Assert.Equal(new byte[] { 1, 2, 3 }, typed.ToArray());
    Assert.IsType<Uint8Array>(untyped.Retain()).Dispose();
  }

  [Fact]
  public async Task Uint8ArrayElementsAreItsBytesSyncAndAsync()
  {
    var ct = TestContext.Current.CancellationToken;
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = ArrayBuffer.CopyFrom(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 });
    using var view = new Uint8Array(buffer, 2, 3);

    view.WithElements(elements => elements[0] = 9);
    Assert.Equal(9, buffer.ToArray()[2]);
    Assert.Equal(3, view.WithReadOnlyElements(elements => elements.Length));
    await view.WithElementsAsync(elements => elements[2] = 8, ct);
    Assert.Equal(new byte[] { 9, 3, 8 }, await view.ToArrayAsync(ct));
    Assert.Equal(3, await view.WithReadOnlyElementsAsync(elements => elements.Length, ct));
  }

  // MemoryMarshal.Cast is supported only for aligned memory on targets that do not allow misaligned
  // access. A jsi::MutableBuffer from other native code can start at any address, so every element
  // borrow checks it, on every target, before the callback runs.
  [Fact]
  public unsafe void ElementBorrowChecksTheStorageAddress()
  {
    var memory = (byte*)NativeMemory.AlignedAlloc(64, 16);
    try
    {
      var aligned = (nint)memory;
      Assert.Equal(2, TypedArrayElements.Cast<double>(new Span<byte>((void*)aligned, 16), "Float64Array").Length);

      var error = Assert.Throws<InvalidOperationException>(
          () => TypedArrayElements.Cast<double>(new Span<byte>((void*)(aligned + 1), 16), "Float64Array").Length);
      Assert.Equal(
          "The storage of this Float64Array is not aligned to 8 bytes. Use WithBytes or ToArray.",
          error.Message);
      Assert.Throws<InvalidOperationException>(
          () => TypedArrayElements.Cast<double>(new ReadOnlySpan<byte>((void*)(aligned + 1), 16), "Float64Array").Length);

      Assert.Equal(0, TypedArrayElements.Cast<double>(new Span<byte>((void*)(aligned + 1), 0), "Float64Array").Length);
      Assert.Equal(16, TypedArrayElements.Cast<byte>(new Span<byte>((void*)(aligned + 1), 16), "Uint8Array").Length);
    }
    finally
    {
      NativeMemory.AlignedFree(memory);
    }
  }

  [Theory]
  [InlineData(0, 4, true)]
  [InlineData(4, 0, true)]
  [InlineData(-1, 0, false)]
  [InlineData(0, -1, false)]
  [InlineData(2, 3, false)]
  [InlineData(int.MaxValue, 1, false)]
  public void RangeCheckRejectsAViewPastTheBuffer(int byteOffset, int byteLength, bool valid)
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = ArrayBuffer.CopyFrom(new byte[4]);

    if (valid)
    {
      ArrayBufferViews.CheckRange(buffer, byteOffset, byteLength, 1);
    }
    else
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => ArrayBufferViews.CheckRange(buffer, byteOffset, byteLength, 1));
    }
  }

  [Theory]
  [InlineData(2, 4, "byteOffset")]
  [InlineData(0, 6, "byteLength")]
  public void RangeCheckRejectsAnOffsetOrLengthThatIsNotAMultipleOfTheElementSize(
      int byteOffset, int byteLength, string parameter)
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = ArrayBuffer.CopyFrom(new byte[8]);

    var error = Assert.Throws<ArgumentOutOfRangeException>(
        () => ArrayBufferViews.CheckRange(buffer, byteOffset, byteLength, 4));
    Assert.Equal(parameter, error.ParamName);
  }

  [Fact]
  public void CheckedByteLengthRejectsNegativeAndOverflowingLengths()
  {
    Assert.Equal(24, ArrayBufferViews.CheckedByteLength(3, 8, "length"));
    Assert.Throws<ArgumentOutOfRangeException>(() => ArrayBufferViews.CheckedByteLength(-1, 8, "length"));
    Assert.Throws<ArgumentOutOfRangeException>(
        () => ArrayBufferViews.CheckedByteLength(int.MaxValue / 8 + 1, 8, "length"));
    Assert.Equal(int.MaxValue, ArrayBufferViews.CheckedByteLength(int.MaxValue, 1, "length"));
  }
}
