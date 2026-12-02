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

  [Fact]
  public void ReportedAmountReachesHermesExactly()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    var baseline = ReadSettledExternalBytes(fixture);
    fixture.ResetCounters();

    Report(fixture, target, 4096);

    Assert.Equal(baseline + 4096, fixture.ReadExternalMemoryBytes());
    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(4096UL, counters.ExternalMemoryPressureLastAmount);
  }

  [Fact]
  public void LaterAmountReplacesEarlierAmount()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    var baseline = ReadSettledExternalBytes(fixture);
    fixture.ResetCounters();

    Report(fixture, target, 8192);
    Assert.Equal(baseline + 8192, fixture.ReadExternalMemoryBytes());
    Report(fixture, target, 1024);
    Assert.Equal(baseline + 1024, fixture.ReadExternalMemoryBytes());
    // Zero is valid and reaches the ABI entry.
    Report(fixture, target, 0);
    Assert.Equal(baseline, fixture.ReadExternalMemoryBytes());

    var counters = fixture.Counters;
    Assert.Equal(3u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(0UL, counters.ExternalMemoryPressureLastAmount);
  }

  [Fact]
  public void RejectedAmountChangesNothingAndIsNotAnError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    var baseline = ReadSettledExternalBytes(fixture);
    fixture.ResetCounters();

    Report(fixture, target, 1L << 32);

    Assert.Equal(baseline, fixture.ReadExternalMemoryBytes());
    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(1UL << 32, counters.ExternalMemoryPressureLastAmount);
  }

  [Fact]
  public void CollectionRemovesTheAmount()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = ReadSettledExternalBytes(fixture);

    fixture.Runtime.Execute(runtime =>
    {
      using var target = runtime.CreateObject();
      target.SetExternalMemoryPressure(4096);
      return true;
    });

    Assert.Equal(baseline + 4096, fixture.ReadExternalMemoryBytes());
    Assert.Equal(baseline, ReadSettledExternalBytes(fixture));
  }

  [Fact]
  public void ReportCreatesNoValueHandle()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    fixture.ResetCounters();
    // An empty Execute first, so the comparison covers only the report.
    fixture.Runtime.Execute(_ => true);
    var before = fixture.Counters;

    Report(fixture, target, 4096);

    var after = fixture.Counters;
    Assert.Equal(before.OwnedValuesCreatedLinked, after.OwnedValuesCreatedLinked);
    Assert.Equal(before.OwnedValuesCreatedUnlinked, after.OwnedValuesCreatedUnlinked);
    Assert.Equal(before.BorrowedValuesCreated, after.BorrowedValuesCreated);
    Assert.Equal(before.ReleasedValues, after.ReleasedValues);
  }

  [Fact]
  public void ReportAddsNoVisibleProperty()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var (before, after) = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "globalThis.__pressureTarget = { a: 1 }; globalThis.__pressureTarget",
          "external-memory-target.js"
      );
      using var target = value.AsObject();
      using var keysBefore = fixture.Evaluate(OwnKeysScript, "external-memory-keys-before.js");
      var beforeKeys = keysBefore.AsString();
      target.SetExternalMemoryPressure(4096);
      using var keysAfter = fixture.Evaluate(OwnKeysScript, "external-memory-keys-after.js");
      return (beforeKeys, keysAfter.AsString());
    });

    Assert.Equal("a", before);
    Assert.Equal(before, after);
  }

  [Fact]
  public void NegativeAmountThrowsBeforeTheAbi()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    fixture.ResetCounters();

    fixture.Runtime.Execute(_ =>
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => target.SetExternalMemoryPressure(-1));
      return true;
    });

    Assert.Equal(0u, fixture.Counters.ExternalMemoryPressureCalls);
  }

  [Fact]
  public void DisposedWrapperThrowsBeforeTheAbi()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    target.Dispose();
    fixture.ResetCounters();

    fixture.Runtime.Execute(_ =>
    {
      // The disposed check runs before the amount check.
      Assert.Throws<ObjectDisposedException>(() => target.SetExternalMemoryPressure(-1));
      Assert.Throws<ObjectDisposedException>(() => target.SetExternalMemoryPressure(4096));
      return true;
    });

    Assert.Equal(0u, fixture.Counters.ExternalMemoryPressureCalls);
  }

  [Fact]
  public void CallWithoutAMatchingAccessFrameThrowsBeforeTheAbi()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var other = HermesRuntimeFixture.Create();
    using var target = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    fixture.ResetCounters();

    Assert.Throws<InvalidOperationException>(() => target.SetExternalMemoryPressure(4096));

    Exception? fromOtherThread = null;
    fixture.Runtime.Execute(_ =>
    {
      var thread = new Thread(() =>
      {
        try
        {
          target.SetExternalMemoryPressure(4096);
        }
        catch (Exception exception)
        {
          fromOtherThread = exception;
        }
      });
      thread.Start();
      thread.Join();
      return true;
    });
    Assert.IsType<InvalidOperationException>(fromOtherThread);

    other.Runtime.Execute(_ =>
    {
      Assert.Throws<InvalidOperationException>(() => target.SetExternalMemoryPressure(4096));
      return true;
    });

    Assert.Equal(0u, fixture.Counters.ExternalMemoryPressureCalls);
  }

  private const string OwnKeysScript =
      "Reflect.ownKeys(globalThis.__pressureTarget).map(String).join(',')";

  private static void Report(HermesRuntimeFixture fixture, JavaScriptObject target, long amount) =>
      fixture.Runtime.Execute(_ =>
      {
        target.SetExternalMemoryPressure(amount);
        return true;
      });

  private static ulong ReadSettledExternalBytes(HermesRuntimeFixture fixture)
  {
    fixture.CollectGarbageForTesting();
    fixture.WaitUntilIdle();
    return fixture.ReadExternalMemoryBytes();
  }
}
