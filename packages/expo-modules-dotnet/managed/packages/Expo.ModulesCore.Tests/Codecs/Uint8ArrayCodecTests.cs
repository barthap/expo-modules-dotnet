using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

public sealed class Uint8ArrayCodecTests
{
  private const string Buffer16 =
      "globalThis.buf = new Uint8Array(16).map((_, i) => i).buffer";

  private const string Sub =
      "(() => { function Sub() {} Sub.prototype = Object.create(Uint8Array.prototype); "
      + "Sub.prototype.constructor = Sub; const v = new Uint8Array(4); "
      + "Object.setPrototypeOf(v, Sub.prototype); return v; })()";

  [Fact]
  public void DecodeSharesBytesWithJavaScript()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate("globalThis.v = new Uint8Array(4); v", "u8-share.js");
      using var view = Uint8ArrayCodec.Decode(source.Ref, runtime, context);

      Assert.Equal(0, view.ByteOffset);
      Assert.Equal(4, view.Length);
      Assert.Equal(4, view.Buffer.ByteLength);

      view.WithBytes(bytes => bytes.Fill(0x42));
      Assert.Equal("66,66,66,66", EvaluateString(fixture, "Array.from(v).join(',')"));

      fixture.Evaluate("v[1] = 7", "u8-share-write.js").Dispose();
      Assert.Equal(new byte[] { 66, 7, 66, 66 }, view.ToArray());
      return 0;
    });
  }

  [Fact]
  public void DecodeKeepsSubViewOffsetAndLength()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      fixture.Evaluate(Buffer16, "u8-sub-buffer.js").Dispose();
      using var source = fixture.Evaluate("globalThis.s = new Uint8Array(buf, 4, 8); s", "u8-sub.js");
      using var view = Uint8ArrayCodec.Decode(source.Ref, runtime, context);

      Assert.Equal(4, view.ByteOffset);
      Assert.Equal(8, view.Length);
      Assert.Equal(16, view.Buffer.ByteLength);
      Assert.Equal(new byte[] { 4, 5, 6, 7, 8, 9, 10, 11 }, view.ToArray());
      Assert.Equal(8, view.WithReadOnlyBytes(b => b.Length));

      view.WithBytes(b => b[0] = 99);
      Assert.Equal(
          "3:99:12",
          EvaluateString(
              fixture,
              "[new Uint8Array(buf)[3], new Uint8Array(buf)[4], new Uint8Array(buf)[12]].join(':')"));
      return 0;
    });
  }

  [Fact]
  public void EmptyViewsDecodeAndEncode()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using (var emptySource = fixture.Evaluate("new Uint8Array(0)", "u8-empty.js"))
      {
        using var empty = Uint8ArrayCodec.Decode(emptySource.Ref, runtime, context);
        Assert.Equal(0, empty.ByteOffset);
        Assert.Equal(0, empty.Length);
        Assert.Empty(empty.ToArray());
      }

      fixture.Evaluate(Buffer16, "u8-empty-buffer.js").Dispose();
      using var endSource = fixture.Evaluate("new Uint8Array(buf, 16, 0)", "u8-empty-end.js");
      using var end = Uint8ArrayCodec.Decode(endSource.Ref, runtime, context);
      // Hermes's byteOffset getter returns 0 when the view length is 0, so offset 16 is not
      // observable from JavaScript; the codec passes the engine's value through unchanged.
      Assert.Equal(0, end.ByteOffset);
      Assert.Equal(0, end.Length);

      using var encoded = Uint8ArrayCodec.Encode(end, runtime, CodecTestContext.Unused);
      using var global = runtime.Global();
      global.SetProperty("r", encoded);
      Assert.Equal(
          "true:0:0",
          EvaluateString(fixture, "[r instanceof Uint8Array, r.byteOffset, r.length].join(':')"));

      using var copied = Uint8Array.CopyFrom(ReadOnlySpan<byte>.Empty);
      Assert.Equal(0, copied.Length);

      using var encodedCopy = Uint8ArrayCodec.EncodeCopy(ReadOnlySpan<byte>.Empty, runtime);
      global.SetProperty("r", encodedCopy);
      Assert.Equal(
          "true:0:0",
          EvaluateString(fixture, "[r instanceof Uint8Array, r.byteOffset, r.length].join(':')"));
      return 0;
    });
  }

  [Fact]
  public void EncodeBuildsAUint8ArrayOverTheSameBuffer()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      fixture.Evaluate(Buffer16, "u8-encode-buffer.js").Dispose();
      using var source = fixture.Evaluate("globalThis.s = new Uint8Array(buf, 4, 8); s", "u8-encode.js");
      using var view = Uint8ArrayCodec.Decode(source.Ref, runtime, context);
      using var encoded = Uint8ArrayCodec.Encode(view, runtime, CodecTestContext.Unused);
      using var global = runtime.Global();
      global.SetProperty("r", encoded);

      Assert.Equal(
          "true:true:true:4:8:false",
          EvaluateString(
              fixture,
              "[r instanceof Uint8Array, r.constructor === Uint8Array, r.buffer === buf, "
              + "r.byteOffset, r.length, r === s].join(':')"));
      return 0;
    });
  }

  [Fact]
  public void NativeViewsAllocateCopyRetainAndEncode()
  {
    using var fixture = HermesRuntimeFixture.Create();

    using (var allocated = Uint8Array.Allocate(4))
    {
      Assert.Equal(0, allocated.ByteOffset);
      Assert.Equal(4, allocated.Length);
      Assert.Equal(new byte[4], allocated.ToArray());
    }
    Assert.Throws<ArgumentOutOfRangeException>(() => Uint8Array.Allocate(-1));

    var original = Uint8Array.CopyFrom(new byte[] { 1, 2, 3 });
    using var copy = original.Retain();
    original.Dispose();
    Assert.Equal(new byte[] { 1, 2, 3 }, copy.ToArray());
    Assert.Equal(0, copy.ByteOffset);
    Assert.Equal(3, copy.Length);

    fixture.Runtime.Execute(runtime =>
    {
      using var encoded = Uint8ArrayCodec.Encode(copy, runtime, CodecTestContext.Unused);
      using var global = runtime.Global();
      global.SetProperty("r", encoded);
      Assert.Equal(
          "true:0:3:1,2,3",
          EvaluateString(
              fixture,
              "[r instanceof Uint8Array, r.byteOffset, r.length, Array.from(r).join(',')].join(':')"));

      using var copied = Uint8ArrayCodec.EncodeCopy(new byte[] { 5, 6 }, runtime);
      global.SetProperty("c", copied);
      Assert.Equal(
          "true:0:2:2:5,6",
          EvaluateString(
              fixture,
              "[c instanceof Uint8Array, c.byteOffset, c.length, c.buffer.byteLength, "
              + "Array.from(c).join(',')].join(':')"));
      return 0;
    });
  }

  [Fact]
  public async Task ViewSlicesNativeStorageSyncAndAsync()
  {
    var ct = TestContext.Current.CancellationToken;
    using var buffer = ArrayBuffer.CopyFrom(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 });
    using var view = new Uint8Array(buffer, 2, 3);

    Assert.Equal(new byte[] { 2, 3, 4 }, view.ToArray());
    view.WithBytes(b => b[0] = 9);
    Assert.Equal(9, buffer.ToArray()[2]);
    Assert.Equal(new byte[] { 9, 3, 4 }, await view.ToArrayAsync(ct));
    Assert.Equal(3, await view.WithReadOnlyBytesAsync(b => b.Length, ct));
    await view.WithBytesAsync(b => b[2] = 8, ct);
    Assert.Equal(8, buffer.ToArray()[4]);
  }

  [Theory]
  [InlineData(0, 4, true)]
  [InlineData(4, 0, true)]
  [InlineData(-1, 0, false)]
  [InlineData(0, -1, false)]
  [InlineData(2, 3, false)]
  [InlineData(int.MaxValue, 1, false)]
  public void ViewConstructorChecksBounds(int byteOffset, int length, bool valid)
  {
    using var buffer = ArrayBuffer.CopyFrom(new byte[4]);

    if (valid)
    {
      using var view = new Uint8Array(buffer, byteOffset, length);
      Assert.Equal(byteOffset, view.ByteOffset);
      Assert.Equal(length, view.Length);
    }
    else
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => new Uint8Array(buffer, byteOffset, length));
      Assert.Equal(4, buffer.ByteLength);
    }
  }

  [Fact]
  public void DisposedViewThrowsAndReleasesTheLeaseOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var view = fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate("new Uint8Array(4)", "u8-dispose.js");
      return Uint8ArrayCodec.Decode(source.Ref, runtime, context);
    });

    fixture.ResetCounters();
    view.Dispose();
    view.Dispose();
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Throws<ObjectDisposedException>(() => _ = view.Buffer);
    Assert.Throws<ObjectDisposedException>(() => _ = view.ByteOffset);
    Assert.Throws<ObjectDisposedException>(() => _ = view.Length);
    Assert.Throws<ObjectDisposedException>(() => view.ToArray());
    Assert.Throws<ObjectDisposedException>(() => view.Retain());
    Assert.Throws<ObjectDisposedException>(() => view.WithBytes(_ => { }));
  }

  [Fact]
  public void ReleaseDisposesTheViewOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var decoded = fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate("new Uint8Array(4)", "u8-release.js");
      var decoded = Uint8ArrayCodec.Decode(source.Ref, runtime, context);
      Assert.Equal(4, decoded.Length);
      return decoded;
    });

    fixture.ResetCounters();
    Uint8ArrayCodec.Release(decoded);
    Uint8ArrayCodec.Release(decoded);
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Throws<ObjectDisposedException>(() => _ = decoded.Length);
  }

  [Fact]
  public void EncodeLeavesTheViewUsableAndReleaseOfNullDoesNothing()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var view = fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      Uint8ArrayCodec.Release(null!);

      using var source = fixture.Evaluate("new Uint8Array(2)", "u8-encode-usable.js");
      var view = Uint8ArrayCodec.Decode(source.Ref, runtime, context);
      Uint8ArrayCodec.Encode(view, runtime, CodecTestContext.Unused).Dispose();
      Uint8ArrayCodec.Encode(view, runtime, CodecTestContext.Unused).Dispose();
      Assert.Equal(2, view.Length);
      return view;
    });

    fixture.ResetCounters();
    Uint8ArrayCodec.Release(view);
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Theory]
  [InlineData("new ArrayBuffer(4)", "an ArrayBuffer. Pass a view of the buffer, for example `new Uint8Array(buffer)`", false)]
  [InlineData("new Int32Array(2)", "an Int32Array", true)]
  [InlineData("new Float32Array(2)", "a Float32Array", true)]
  [InlineData("new DataView(new ArrayBuffer(4))", "a DataView", true)]
  [InlineData("({})", "another object", false)]
  [InlineData("[]", "another object", false)]
  [InlineData("({ constructor: Uint8Array })", "another object", false)]
  [InlineData("Object.create(Object.getPrototypeOf(Uint8Array.prototype))", "another object", false)]
  [InlineData("5", "a number", false)]
  [InlineData("'x'", "a string", false)]
  [InlineData("true", "a boolean", false)]
  [InlineData("(function () {})", "a function", false)]
  [InlineData("null", "null", false)]
  [InlineData("undefined", "undefined", false)]
  [InlineData("Symbol('x')", "a symbol", false)]
  [InlineData("5n", "a bigint", false)]
  public void DecodeRejectsEverythingButAUint8Array(string input, string received, bool kindMismatch)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(input, "u8-reject.js");
      fixture.ResetCounters();

      AssertRejected(Assert.ThrowsAny<CodedException>(
          () => Uint8ArrayCodec.Decode(source.Ref, runtime, context)), received, kindMismatch);
      AssertRejected(Assert.ThrowsAny<CodedException>(
          () => Uint8ArrayCodec.Decode(source, runtime, context)), received, kindMismatch);
      return 0;
    });

    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public void DecodeAcceptsAUint8ArraySubclassInstance()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate("globalThis.v = " + Sub + "; v", "u8-subclass.js");
      using var view = Uint8ArrayCodec.Decode(source.Ref, runtime, context);

      Assert.Equal(0, view.ByteOffset);
      Assert.Equal(4, view.Length);
      view.WithBytes(b => b.Fill(0x42));
      Assert.Equal(
          "true:false:66,66,66,66",
          EvaluateString(
              fixture,
              "[v instanceof Uint8Array, v.constructor === Uint8Array, Array.from(v).join(',')].join(':')"));
      return 0;
    });
  }

  [Fact]
  public void DecodeAcceptsAPrototypeSpoofWithinItsBuffer()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var accepted = fixture.Evaluate(Spoof(4), "u8-spoof-ok.js");
      using var view = Uint8ArrayCodec.Decode(accepted.Ref, runtime, context);
      Assert.Equal(2, view.ByteOffset);
      Assert.Equal(4, view.Length);
      Assert.Equal(new byte[] { 2, 3, 4, 5 }, view.ToArray());

      using var rejected = fixture.Evaluate(Spoof(9), "u8-spoof-bad.js");
      Assert.Throws<ArgumentOutOfRangeException>(() => Uint8ArrayCodec.Decode(rejected.Ref, runtime, context));
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(2u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Theory]
  [InlineData("byteOffset", "1.5", "a Uint8Array whose byteOffset is not a whole number from 0 to 2147483647", 0u)]
  [InlineData("byteLength", "-1", "a Uint8Array whose byteLength is not a whole number from 0 to 2147483647", 0u)]
  [InlineData("buffer", "5", "a Uint8Array whose buffer is not an ArrayBuffer", 0u)]
  [InlineData("byteOffset", "8", null, 1u)]
  public void DecodeRejectsShadowedViewFields(string name, string value, string? received, uint released)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          $"Object.defineProperty(new Uint8Array(4), '{name}', {{ value: {value} }})",
          "u8-shadow.js");
      if (received is null)
      {
        Assert.Throws<ArgumentOutOfRangeException>(() => Uint8ArrayCodec.Decode(source.Ref, runtime, context));
      }
      else
      {
        AssertRejected(Assert.Throws<NotTypedArrayException>(
            () => Uint8ArrayCodec.Decode(source.Ref, runtime, context)), received, kindMismatch: false);
      }
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(released, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  private static string Spoof(int byteLength) =>
      "Object.defineProperties(Object.create(Uint8Array.prototype), { "
      + "buffer: { value: new Uint8Array([0, 1, 2, 3, 4, 5, 6, 7]).buffer }, "
      + "byteOffset: { value: 2 }, "
      + $"byteLength: {{ value: {byteLength} }} }})";

  private static string EvaluateString(HermesRuntimeFixture fixture, string source)
  {
    using var value = fixture.Evaluate(source, "u8-result.js");
    return value.AsString();
  }

  private static void AssertRejected(CodedException exception, string received, bool kindMismatch)
  {
    Assert.Equal($"Expected a Uint8Array, but got {received}", exception.Message);
    if (kindMismatch)
    {
      Assert.IsType<TypedArrayKindMismatchException>(exception);
      Assert.Equal("ERR_TYPED_ARRAY_KIND_MISMATCH", exception.Code);
    }
    else
    {
      Assert.IsType<NotTypedArrayException>(exception);
      Assert.Equal("ERR_NOT_TYPED_ARRAY", exception.Code);
    }
  }
}
