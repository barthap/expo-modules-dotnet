using System.Runtime.CompilerServices;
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

  // Allocate for each of the ten new kinds, by name, without reflection.
  private static TypedArray Allocate(string kind, int length) => kind switch
  {
    "Int8Array" => Int8Array.Allocate(length),
    "Uint8ClampedArray" => Uint8ClampedArray.Allocate(length),
    "Int16Array" => Int16Array.Allocate(length),
    "Uint16Array" => Uint16Array.Allocate(length),
    "Int32Array" => Int32Array.Allocate(length),
    "Uint32Array" => Uint32Array.Allocate(length),
    "Float32Array" => Float32Array.Allocate(length),
    "Float64Array" => Float64Array.Allocate(length),
    "BigInt64Array" => BigInt64Array.Allocate(length),
    "BigUint64Array" => BigUint64Array.Allocate(length),
    _ => throw new ArgumentOutOfRangeException(nameof(kind)),
  };

  [Theory]
  [InlineData("Int8Array", 1)]
  [InlineData("Uint8ClampedArray", 1)]
  [InlineData("Int16Array", 2)]
  [InlineData("Uint16Array", 2)]
  [InlineData("Int32Array", 4)]
  [InlineData("Uint32Array", 4)]
  [InlineData("Float32Array", 4)]
  [InlineData("Float64Array", 8)]
  [InlineData("BigInt64Array", 8)]
  [InlineData("BigUint64Array", 8)]
  public void AllocateMakesAZeroFilledViewOfItsKind(string kind, int size)
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var view = Allocate(kind, 3);

    Assert.Equal(kind, TypedArrayKinds.NameOf(view.Kind));
    Assert.Equal(size, view.BytesPerElement);
    Assert.Equal(3, view.Length);
    Assert.Equal(3 * size, view.ByteLength);
    Assert.Equal(0, view.ByteOffset);
    Assert.Equal(new byte[3 * size], view.Buffer.ToArray());
    using var retained = view.Retain();
    Assert.Same(view.GetType(), retained.GetType());
  }

  [Fact]
  public void AllocationLengthOverflowThrowsBeforeAllocating()
  {
    // No fixture: an allocation would fail with "No JavaScript runtime has initialized the
    // MutableBuffer ABI." if the length check did not come first.
    Assert.Throws<ArgumentOutOfRangeException>(() => Float64Array.Allocate(int.MaxValue / 8 + 1));
    Assert.Throws<ArgumentOutOfRangeException>(() => BigInt64Array.Allocate(-1));
    Assert.Throws<ArgumentOutOfRangeException>(() => Float64Array.CopyFrom(
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.NullRef<double>(), int.MaxValue / 8 + 1)));
  }

  [Fact]
  public void NativeBackedViewsWriteRetainAndCopy()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var shorts = Int16Array.Allocate(3);
    shorts.WithElements(elements =>
    {
      elements[0] = short.MaxValue;
      elements[2] = short.MinValue;
    });
    using var retainedShorts = shorts.Retain();
    shorts.Dispose();
    Assert.IsType<Int16Array>(retainedShorts);
    Assert.Equal(new short[] { short.MaxValue, 0, short.MinValue }, retainedShorts.ToArray());

    var source = new[] { 1.5, 2.5 };
    using var doubles = Float64Array.CopyFrom(source);
    source[0] = 9;
    Assert.Equal(new[] { 1.5, 2.5 }, doubles.ToArray());
    Assert.Equal(2.5, doubles.WithReadOnlyElements(elements => elements[1]));
  }

  [Theory]
  [InlineData(2, 4)]
  [InlineData(0, 6)]
  [InlineData(0, 16)]
  public void KindConstructorChecksRangeAndAlignment(int byteOffset, int byteLength)
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = ArrayBuffer.CopyFrom(new byte[8]);

    Assert.Throws<ArgumentOutOfRangeException>(() => new Float32Array(buffer, byteOffset, byteLength));
    Assert.Equal(8, buffer.ByteLength);
  }

  [Fact]
  public void DataViewIsAByteViewThatIsNotATypedArray()
  {
    using var fixture = HermesRuntimeFixture.Create();

    Assert.False(typeof(TypedArray).IsAssignableFrom(typeof(DataView)));
    var view = DataView.Allocate(4);
    Assert.Equal(new byte[4], view.ToArray());
    view.WithBytes(bytes => bytes[1] = 7);
    using var retained = view.Retain();
    view.Dispose();
    view.Dispose();
    Assert.Equal(new byte[] { 0, 7, 0, 0 }, retained.ToArray());
    Assert.Equal(4, retained.ByteLength);
    Assert.Throws<ObjectDisposedException>(() => view.ByteLength);
    Assert.Throws<ArgumentOutOfRangeException>(() => DataView.Allocate(-1));

    var source = new byte[] { 1, 2 };
    using var copied = DataView.CopyFrom(source);
    source[0] = 9;
    Assert.Equal(new byte[] { 1, 2 }, copied.ToArray());
  }

  [Theory]
  [InlineData(3, 5, true)]
  [InlineData(0, 0, true)]
  [InlineData(4, 5, false)]
  [InlineData(-1, 1, false)]
  public void DataViewConstructorChecksBoundsOnly(int byteOffset, int byteLength, bool valid)
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = ArrayBuffer.CopyFrom(new byte[8]);

    if (valid)
    {
      using var view = new DataView(buffer.Retain(), byteOffset, byteLength);
      Assert.Equal(byteOffset, view.ByteOffset);
      Assert.Equal(byteLength, view.ByteLength);
    }
    else
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => new DataView(buffer, byteOffset, byteLength));
    }
  }

  [Fact]
  public async Task DataViewByteAccessIsSyncAndAsync()
  {
    var ct = TestContext.Current.CancellationToken;
    using var fixture = HermesRuntimeFixture.Create();
    using var view = DataView.CopyFrom(new byte[] { 0, 1, 2 });

    Assert.Equal(3, view.WithReadOnlyBytes(bytes => bytes.Length));
    await view.WithBytesAsync(bytes => bytes[0] = 5, ct);
    Assert.Equal(new byte[] { 5, 1, 2 }, await view.ToArrayAsync(ct));
    Assert.Equal(1, await view.WithReadOnlyBytesAsync(bytes => bytes[1], ct));
  }
}
