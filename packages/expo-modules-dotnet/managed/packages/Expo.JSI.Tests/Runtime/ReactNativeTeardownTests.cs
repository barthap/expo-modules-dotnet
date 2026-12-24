using System.Threading;
using System.Threading.Tasks;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// React Native stops the JavaScript queue before or while it ends its modules, and
// drops queued work without an answer. One wait for that queue blocks an app
// reload forever, so the end of an install record must not enter the runtime.
// @ref docs/specs/runtime-and-abi.md "React Native Adapter Teardown Does Not Enter The Runtime"
public sealed class ReactNativeTeardownTests
{
  private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

  [Fact]
  public async Task EndReturnsWhenTheQueueIsStopped()
  {
    var testCancellation = TestContext.Current.CancellationToken;
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    using var retained = fixture.Runtime.Execute(runtime => runtime.CreateObject());
    var syncCalls = fixture.ReactNativeReport.SyncCalls;
    var teardowns = 0;
    fixture.StopReactNativeQueue();

    // A thread of its own, because an end that waits blocks it until the fixture is disposed.
    var end = Task.Factory.StartNew(
        () => fixture.EndReactNativeRuntime(() => teardowns++),
        testCancellation,
        TaskCreationOptions.LongRunning,
        TaskScheduler.Default);
    await end.WaitAsync(Limit, testCancellation);

    Assert.Equal(syncCalls, fixture.ReactNativeReport.SyncCalls);
    Assert.Equal(1, teardowns);
  }

  [Fact]
  public void EndAbandonsRetainedValues()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    fixture.ResetCounters();
    var retained = CreateRetained(fixture);

    fixture.EndReactNativeRuntime();
    AssertAbandoned(fixture.Counters);

    // The runtime is gone now, so a Dispose that touches it crashes.
    fixture.InvalidateRuntime();
    foreach (var wrapper in retained)
    {
      wrapper.Dispose();
    }
    AssertAbandoned(fixture.Counters);

    static void AssertAbandoned(NativeTestHost.Counters counters)
    {
      Assert.Equal(2u, counters.OwnedValuesAbandoned);
      Assert.Equal(1u, counters.LongLivedArrayBuffersAbandoned);
      Assert.Equal(1u, counters.LongLivedWeakObjectsAbandoned);
      Assert.Equal(1u, counters.LongLivedPromisesAbandoned);
      Assert.Equal(0u, counters.OwnedValuesSwept);
      Assert.Equal(0u, counters.LongLivedArrayBuffersReleased);
      Assert.Equal(0u, counters.LongLivedWeakObjectsReleased);
      Assert.Equal(0u, counters.LongLivedPromisesReleased);
      Assert.Equal(0u, counters.OwnedValuesTracked);
      Assert.Equal(0u, counters.LongLivedObjectsRemaining);
    }
  }

  // Cleanup code of a module runs in the managed teardown, and it can use any wrapper.
  [Fact]
  public async Task CallsFromTheManagedTeardownFail()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    var (number, value) = fixture.Runtime.Execute(runtime =>
        (runtime.CreateNumber(42), runtime.CreateObject()));
    var taskCalls = Task.CompletedTask;

    fixture.EndReactNativeRuntime(() =>
    {
      JavaScriptValueTeardownTests.AssertValueCallsFail(fixture.Runtime, number, value);
      taskCalls = JavaScriptValueTeardownTests.AssertTaskCallsFail(fixture.Runtime);
      number.Dispose();
      value.Dispose();
    });

    await taskCalls;
  }

  // The rounds let the end meet the calls at any point. The runtime is destroyed
  // while the calls still run, as in an app, so the end must wait for each call
  // that uses the runtime or the connector at that moment. Each thread disposes
  // one kind of wrapper, because the kinds wait for different locks.
  [Fact]
  public async Task BackgroundCallsSurviveTheEndAndTheDestructionOfTheRuntime()
  {
    var testCancellation = TestContext.Current.CancellationToken;
    for (var round = 0; round < 200; round++)
    {
      using var fixture = HermesRuntimeFixture.CreateReactNative();
      var retained = Enumerable.Range(0, 32).Select(_ => CreateRetained(fixture)).ToArray();
      using var calling = new CountdownEvent(retained[0].Length);
      var callers = Enumerable.Range(0, calling.InitialCount).Select(kind =>
          Task.Factory.StartNew(() =>
          {
            calling.Signal();
            return retained.Select(wrappers =>
            {
              wrappers[kind].Dispose();
              return Record.ExceptionAsync(() => fixture.Runtime.ScheduleAsync(
                  _ => { }, cancellationToken: testCancellation)).AsTask();
            }).ToArray();
          }, testCancellation, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

      Assert.True(calling.Wait(Limit, testCancellation));
      fixture.EndReactNativeRuntime();
      fixture.InvalidateRuntime();

      foreach (var scheduled in await Task.WhenAll(callers).WaitAsync(Limit, testCancellation))
      {
        foreach (var error in await Task.WhenAll(scheduled).WaitAsync(Limit, testCancellation))
        {
          Assert.True(error is null or InvalidOperationException, error?.ToString());
        }
      }
    }
  }

  // On Apple platforms the new instance can start before the old one ends.
  [Fact]
  public void EndLeavesAnotherRuntimeUsable()
  {
    using var old = HermesRuntimeFixture.CreateReactNative();
    using var next = HermesRuntimeFixture.CreateReactNative();
    var teardowns = new List<string>();

    old.EndReactNativeRuntime(() => teardowns.Add("old"));

    Assert.False(old.Runtime.CanExecuteSync);
    Assert.Equal(42, next.Runtime.Execute(runtime =>
    {
      using var value = runtime.CreateNumber(42);
      return value.AsDouble();
    }));

    next.EndReactNativeRuntime(() => teardowns.Add("next"));
    Assert.Equal(["old", "next"], teardowns);
  }

  // An install can fail before the managed context exists.
  [Fact]
  public async Task EndWithoutAManagedContextInvalidatesTheHandle()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    var (number, value) = fixture.Runtime.Execute(runtime =>
        (runtime.CreateNumber(42), runtime.CreateObject()));

    fixture.EndReactNativeRuntime();

    JavaScriptValueTeardownTests.AssertValueCallsFail(fixture.Runtime, number, value);
    await JavaScriptValueTeardownTests.AssertTaskCallsFail(fixture.Runtime);
    number.Dispose();
    value.Dispose();
  }

  // Two owned values and one entry of each long-lived kind.
  private static IDisposable[] CreateRetained(HermesRuntimeFixture fixture)
  {
    // The script runs on the thread that Execute parks, so it must run first.
    using var buffer = fixture.Evaluate("new ArrayBuffer(8)", "react-native-teardown.js");
    return fixture.Runtime.Execute<IDisposable[]>(runtime =>
    {
      var value = runtime.CreateObject();
      return
      [
        value,
        runtime.CreateString("retained"),
        buffer.Ref.AsArrayBuffer().Retain(),
        value.CreateWeak(),
        runtime.CreatePromise(),
      ];
    });
  }
}
