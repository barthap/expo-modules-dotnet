using System.Threading;
using System.Threading.Tasks;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// The React Native connector on a fake host. React Native reports an exception
// that leaves a callable as a fatal JavaScript error and returns normally, so the
// user would see a crash report and the caller would see success. For that reason
// every test here also checks that the host reported nothing.
// @ref docs/specs/runtime-scheduling.md "React Native Runtime Scheduling Adapter"
public sealed class ReactNativeRuntimeConnectorTests
{
  private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

  [Fact]
  public async Task WorkRunsWithRuntimeAccess()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();

    var executed = fixture.Runtime.Execute(ReadString);
    var scheduled = await fixture.Runtime.ExecuteAsync(
        ReadString,
        cancellationToken: TestContext.Current.CancellationToken
    ).WaitAsync(Limit, TestContext.Current.CancellationToken);

    Assert.Equal("text", executed);
    Assert.Equal("text", scheduled);
    AssertNoHostFailure(fixture);

    static string ReadString(JavaScriptRuntime js)
    {
      using var value = js.CreateString("text");
      return value.AsString();
    }
  }

  [Fact]
  public async Task ExecuteFailsWhenTheConnectorIsInvalidatedBeforeTheWorkRuns()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();

    var error = await ExecuteWhileQueued(fixture, () =>
    {
      fixture.InvalidateRuntime();
      fixture.ResumeRuntimeExecutor();
    });

    Assert.Contains("React Native runtime is invalid.", error.Message);
    AssertNoHostFailure(fixture);
  }

  [Fact]
  public async Task ExecuteFailsWhenTheSchedulerDropsTheWork()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();

    var error = await ExecuteWhileQueued(
        fixture,
        () => fixture.DropQueuedRuntimeTask(JavaScriptTaskPriority.Immediate));

    Assert.Contains("React Native did not run the synchronous work.", error.Message);
    AssertNoHostFailure(fixture);
  }

  // The host destroys the connector without an invalidation, so the destructor
  // must invalidate. The executor lives longer here, because the call holds it.
  [Fact]
  public async Task ExecuteFailsWhenTheConnectorIsDestroyedWhileTheCallWaits()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();

    var error = await ExecuteWhileQueued(fixture, () =>
    {
      fixture.ReleaseBridgeRuntimeHandle();
      fixture.DestroyConnector();
      fixture.ResumeRuntimeExecutor();
    });

    Assert.Contains("React Native runtime is invalid.", error.Message);
    AssertNoHostFailure(fixture);
  }

  // A jsi::JSError holds a JavaScript value. The caller gets only its message,
  // because the caller has no access to the runtime when it destroys the error.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void TheCallerGetsTheErrorOfTheWork(bool javaScriptError)
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();

    var error = Assert.Throws<InvalidOperationException>(
        () => fixture.ExecuteThrowingWork(javaScriptError));

    Assert.Contains("The work failed.", error.Message);
    AssertNoHostFailure(fixture);
  }

  [Fact]
  public async Task QueuedAsyncWorkIsDroppedWhenTheConnectorIsInvalidated()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    var ran = false;
    fixture.PauseRuntimeExecutor();
    var scheduled = fixture.Runtime.ScheduleAsync(_ => ran = true);

    fixture.InvalidateRuntime();
    fixture.ResumeRuntimeExecutor();

    await AssertDropped(fixture, scheduled);
    Assert.False(ran);
    AssertNoHostFailure(fixture);
  }

  // The gate stops the call after it took the executor. A later call would get
  // the error of the bridge and never reach the executor.
  [Fact]
  public async Task AsyncWorkIsDroppedWhenItReachesAnInvalidatedExecutor()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    var ran = false;
    fixture.PauseNextBridgeCall(NativeTestHost.BridgeCallOperation.ScheduleTask);
    var caller = Task.Run(
        () => fixture.Runtime.ScheduleAsync(_ => ran = true),
        TestContext.Current.CancellationToken);
    try
    {
      Assert.True(fixture.WaitUntilBridgeCallBlocked());
      fixture.InvalidateRuntime();
    }
    finally
    {
      fixture.ResumeBridgeCall();
    }

    await AssertDropped(fixture, caller);
    Assert.False(ran);
    AssertNoHostFailure(fixture);
  }

  // The rounds let the invalidation meet the calls at any point, because the
  // calls read the runtime and the call invoker that the invalidation clears. An
  // unguarded read passes most of the time in a plain build. AddressSanitizer
  // reports it in most runs. Each caller gets its own thread, because the callers
  // wait for each other and the thread pool of a small machine cannot hold all of
  // them.
  [Fact]
  public async Task CallsSurviveInvalidationOnAnotherThread()
  {
    var testCancellation = TestContext.Current.CancellationToken;
    for (var round = 0; round < 1000; round++)
    {
      using var fixture = HermesRuntimeFixture.CreateReactNative();
      using var calling = new CountdownEvent(4);
      var callers = Enumerable.Range(0, calling.InitialCount).Select(_ => Task.Factory.StartNew(() =>
      {
        Assert.True(fixture.Runtime.CanExecuteSync);
        calling.Signal();
        while (fixture.Runtime.CanExecuteSync)
        {
        }
      }, testCancellation, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

      Assert.True(calling.Wait(Limit, testCancellation));
      fixture.InvalidateRuntime();
      await Task.WhenAll(callers).WaitAsync(Limit, testCancellation);

      AssertNoHostFailure(fixture);
    }
  }

  // Calls Execute on another thread, acts while its work waits in the queue of
  // the host, and returns the error of the call. The work must not run, and the
  // call must not wait forever.
  private static async Task<InvalidOperationException> ExecuteWhileQueued(
      HermesRuntimeFixture fixture,
      Action act)
  {
    var testCancellation = TestContext.Current.CancellationToken;
    fixture.ResetCounters();
    fixture.PauseRuntimeExecutor();
    var ran = false;
    var caller = Task.Run(() => fixture.Runtime.Execute(_ => ran = true), testCancellation);
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);

    act();

    var error = await Assert.ThrowsAsync<InvalidOperationException>(
        () => caller.WaitAsync(Limit, testCancellation));
    Assert.False(ran);
    Assert.Equal(1u, fixture.Counters.ReleasedTaskContexts);
    return error;
  }

  private static async Task AssertDropped(HermesRuntimeFixture fixture, Task scheduled)
  {
    await Assert.ThrowsAsync<ObjectDisposedException>(
        () => scheduled.WaitAsync(Limit, TestContext.Current.CancellationToken));
    Assert.Equal(1u, fixture.Counters.ReleasedTaskContexts);
  }

  private static void AssertNoHostFailure(HermesRuntimeFixture fixture)
  {
    Assert.Equal(0u, fixture.ReactNativeReport.FatalErrors);
    Assert.Equal(0u, fixture.ReactNativeReport.CallInvokersDestroyedUnderLock);
  }
}
