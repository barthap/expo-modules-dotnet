using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// Hermes reports the sum of all external memory in the runtime, so an exact check reads the
// count only after collection and an idle executor, runs no JavaScript between the two reads,
// and keeps the object strongly reachable until the second read. Collection and the reads run
// outside Runtime.Execute.
[Collection("JavaScriptArrayBuffer")]
public sealed class JavaScriptExternalMemoryPressureTests
{
  [Fact]
  public void ExternalByteCountIncludesArrayBufferStorage()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = ReadSettledExternalBytes(fixture);

    fixture.Runtime.Execute(_ =>
    {
      fixture.Evaluate(
          "globalThis.__externalBuffer = new ArrayBuffer(1048576); true",
          "external-bytes-array-buffer.js"
      ).Dispose();
      return true;
    });

    Assert.True(fixture.ReadExternalMemoryBytes() >= baseline + 1048576);
  }

  private static ulong ReadSettledExternalBytes(HermesRuntimeFixture fixture)
  {
    fixture.CollectGarbageForTesting();
    fixture.WaitUntilIdle();
    return fixture.ReadExternalMemoryBytes();
  }
}
