using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

public sealed class IgnoredResultCodecTests
{
  // A Proxy whose every trap throws proves that Decode reads nothing.
  [Fact]
  public void DecodeReadsNothingAndEncodeReturnsUndefined()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          "new Proxy({}, { get() { throw new Error('read'); }, has() { throw new Error('read'); } })",
          "ignored-result.js");

      Assert.Equal(default, IgnoredResultCodec.Decode(value.Ref, runtime, CodecTestContext.Unused));
      Assert.Equal(default, IgnoredResultCodec.Decode(value, runtime, CodecTestContext.Unused));
      using var encoded = IgnoredResultCodec.Encode(default, runtime, CodecTestContext.Unused);
      Assert.Equal(JavaScriptValueKind.Undefined, encoded.Kind);
      return true;
    });
  }
}
