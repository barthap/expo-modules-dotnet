using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// JavaScriptObjectCodec is a leaf codec: decode retains one owned wrapper and reads no property,
// encode returns a new value for the same object, and Release disposes the wrapper once.
public sealed class JavaScriptObjectCodecTests
{
  [Theory]
  [InlineData("({ tag: 'object' })", "object")]
  [InlineData("Object.assign([1], { tag: 'array' })", "array")]
  [InlineData("Object.assign(function () {}, { tag: 'function' })", "function")]
  [InlineData("Object.assign(new Uint8Array(1), { tag: 'view' })", "view")]
  public void DecodeRetainsOneWrapperForEveryObject(string source, string tag)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "object-codec-decode.js");
      fixture.ResetCounters();
      using var decoded = JavaScriptObjectCodec.Decode(value.Ref, runtime, CodecTestContext.Unused);
      var created = fixture.Counters;
      Assert.Equal(1u, created.OwnedValuesCreatedLinked + created.OwnedValuesCreatedUnlinked);

      using var owned = JavaScriptObjectCodec.Decode(value, runtime, CodecTestContext.Unused);
      using var read = decoded.GetProperty("tag");
      Assert.Equal(tag, read.AsString());
      return true;
    });
  }

  [Theory]
  [InlineData("5")]
  [InlineData("'x'")]
  [InlineData("true")]
  [InlineData("null")]
  [InlineData("undefined")]
  [InlineData("Symbol('s')")]
  [InlineData("10n")]
  public void DecodeRejectsEveryOtherValue(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "object-codec-reject.js");
      var error = Assert.Throws<InvalidOperationException>(
          () => JavaScriptObjectCodec.Release(JavaScriptObjectCodec.Decode(value.Ref, runtime, CodecTestContext.Unused)));
      Assert.Matches("^Native JSI error [0-9]+: Value is not an object\\.$", error.Message);
      return true;
    });
  }

  [Fact]
  public void EncodeKeepsIdentityAndLeavesTheSourceUsable()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("({ tag: 'x' })", "object-codec-encode.js");
      using var source = value.AsObject();
      using (var encoded = JavaScriptObjectCodec.Encode(source, runtime, CodecTestContext.Unused))
      {
        Assert.True(runtime.StrictEquals(encoded, value));
      }
      using var tag = source.GetProperty("tag");
      Assert.Equal("x", tag.AsString());
      return true;
    });
  }

  [Fact]
  public void ReleaseDisposesOnceAndAcceptsNull()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var decoded = fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("({})", "object-codec-release.js");
      return JavaScriptObjectCodec.Decode(value.Ref, runtime, CodecTestContext.Unused);
    });

    fixture.ResetCounters();
    ReleaseVia<JavaScriptObject, JavaScriptObjectCodec>(decoded);
    ReleaseVia<JavaScriptObject, JavaScriptObjectCodec>(decoded);
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.ReleasedValues);
    ReleaseVia<JavaScriptObject, JavaScriptObjectCodec>(null!);
  }

  // A composite releases each element through the child codec. With the empty default Release the
  // three handles would stay tracked.
  [Fact]
  public void ACompositeReleasesEveryObject()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.WaitUntilIdle();
    var before = fixture.Counters.OwnedValuesTracked;
    var decoded = fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("[{}, [], function () {}]", "object-codec-list.js");
      return JavaScriptArrayCodec<JavaScriptObject, JavaScriptObjectCodec>.Decode(value.Ref, runtime, CodecTestContext.Unused);
    });
    fixture.WaitUntilIdle();
    Assert.Equal(before + 3u, fixture.Counters.OwnedValuesTracked);

    ReleaseVia<IReadOnlyList<JavaScriptObject>, JavaScriptArrayCodec<JavaScriptObject, JavaScriptObjectCodec>>(decoded);
    fixture.WaitUntilIdle();

    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
  }

  private static void ReleaseVia<T, TCodec>(T value)
      where TCodec : IJavaScriptCodec<T> => TCodec.Release(value);
}
