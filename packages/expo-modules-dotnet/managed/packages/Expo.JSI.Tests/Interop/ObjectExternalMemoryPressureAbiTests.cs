using Expo.JSI.Interop;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Interop;

// The amount is a hint. Hermes throws for a proxy and for an amount above 32 bits; the bridge
// ignores both and returns success. Only an invalid handle is an error.
public sealed unsafe class ObjectExternalMemoryPressureAbiTests
{
  [Fact]
  public void AcceptedRejectedAndProxyAmountsReturnSuccess()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var target = runtime.CreateObject();
      using var targetValue = target.AsValue();
      using var proxy = fixture.Evaluate("new Proxy({}, {})", "external-memory-proxy.js");

      AssertOk(jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, targetValue.Handle, 4096));
      AssertOk(jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, targetValue.Handle, 1UL << 32));
      AssertOk(jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, proxy.Handle, 4096));
      return true;
    });
  }

  [Fact]
  public void InvalidHandlesReturnStructuredErrors()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var messages = fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var target = runtime.CreateObject();
      using var targetValue = target.AsValue();
      using var number = runtime.CreateNumber(1);
      return new[]
      {
        ReadError(jsi.Api->SetObjectExternalMemoryPressure(0, targetValue.Handle, 4096)),
        ReadError(jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, 0, 4096)),
        ReadError(jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, number.Handle, 4096)),
      };
    });

    Assert.Equal(
        new[] { "Runtime handle is invalid.", "Value handle is null.", "Value is not an object." },
        messages
    );
  }

  private static void AssertOk(ExpoJsiError error)
  {
    var code = error.Code;
    var message = error.GetMessageAndRelease();
    Assert.True(code == 0, message);
  }

  private static string ReadError(ExpoJsiError error)
  {
    Assert.NotEqual(0, error.Code);
    return error.GetMessageAndRelease();
  }
}
