using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

public sealed class ScalarCodecTests
{
  // An int parameter must not receive a number that it cannot hold.
  [Theory]
  [InlineData("3000000000")]
  [InlineData("NaN")]
  [InlineData("-Infinity")]
  public void NumberOutsideTheTypeIsRejected(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "number-outside-type.js");

      Assert.Throws<OverflowException>(() => NumberCodec<int>.Decode(value.Ref, runtime, CodecTestContext.Unused));
      Assert.Throws<OverflowException>(() => NumberCodec<int>.Decode(value, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  [Fact]
  public void UriEncodesTheAbsoluteForm()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = UriCodec.Encode(new Uri("https://EXAMPLE.com/a b"), runtime, CodecTestContext.Unused);

      Assert.Equal("https://example.com/a%20b", value.AsString());
      return true;
    });
  }
}
