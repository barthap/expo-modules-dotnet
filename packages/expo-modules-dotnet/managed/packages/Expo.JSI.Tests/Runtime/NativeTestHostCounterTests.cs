using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

public sealed class NativeTestHostCounterTests
{
  [Fact]
  public void ReleaseCountersStayAttachedToTheirRuntime()
  {
    using var first = HermesRuntimeFixture.Create();
    using var second = HermesRuntimeFixture.Create();
    first.ResetCounters();
    second.ResetCounters();

    first.Runtime.Execute(runtime =>
    {
      using (runtime.CreateNumber(1))
      {
      }

      return true;
    });

    Assert.True(first.Counters.ReleasedValues >= 1);
    Assert.Equal(0u, second.Counters.ReleasedValues);
  }

  [Fact]
  public unsafe void ExternalMemoryPressureCallsAreCountedPerRuntime()
  {
    using var first = HermesRuntimeFixture.Create();
    using var second = HermesRuntimeFixture.Create();

    first.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var target = runtime.CreateObject();
      using var targetValue = target.AsValue();
      jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, targetValue.Handle, 4096)
          .GetMessageAndRelease();
      // An amount above 32 bits is rejected by Hermes, but the call is still counted. It also
      // checks that the managed mirror reads all 64 bits of the last amount.
      jsi.Api->SetObjectExternalMemoryPressure(jsi.RuntimeHandle, targetValue.Handle, 1UL << 40)
          .GetMessageAndRelease();
      return true;
    });

    Assert.Equal(2u, first.Counters.ExternalMemoryPressureCalls);
    Assert.Equal(1UL << 40, first.Counters.ExternalMemoryPressureLastAmount);
    Assert.Equal(0u, second.Counters.ExternalMemoryPressureCalls);

    first.ResetCounters();
    Assert.Equal(0u, first.Counters.ExternalMemoryPressureCalls);
    Assert.Equal(0UL, first.Counters.ExternalMemoryPressureLastAmount);
  }
}
