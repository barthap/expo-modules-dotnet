using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// An author may keep an owned wrapper, such as a Retain() copy, past the call
// that produced it. Runtime teardown must release or abandon its JSI value, so
// a later Dispose never runs JSI code against a destroyed runtime.
public sealed class JavaScriptValueTeardownTests
{
  public static TheoryData<string> OwnedWrapperKinds =>
    new() { "value", "object", "function", "array", "string" };

  private static IDisposable CreateRetained(HermesRuntimeFixture fixture, string kind) =>
    fixture.Runtime.Execute<IDisposable>(runtime => kind switch
    {
      "value" => fixture.Evaluate("({ payload: 'x'.repeat(64) })", "retained-teardown.js"),
      "object" => runtime.CreateObject(),
      "function" => runtime.CreateHostFunction(
          "retained", 0, (callbackRuntime, _, _, _) => callbackRuntime.CreateUndefined(), new object()),
      "array" => runtime.CreateArray(1),
      "string" => runtime.CreateString("retained"),
      _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    });

  [Theory]
  [MemberData(nameof(OwnedWrapperKinds))]
  public void OwnedWrapperIsSweptByProductionOrderTeardown(string kind)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var retained = CreateRetained(fixture, kind);

    // Production order: prepare -> invalidate connector (destroys Hermes)
    // -> release runtime handle.
    fixture.PrepareRuntimeForInvalidation();
    fixture.InvalidateRuntime();
    fixture.ReleaseBridgeRuntimeHandle();

    Assert.Equal(1u, fixture.Counters.OwnedValuesSwept);
    Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    retained.Dispose();
  }

  [Fact]
  public void ControlOwnedValueDisposedBeforeTeardownIsNeitherSweptNorAbandoned()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var retained = CreateRetained(fixture, "value");
    retained.Dispose();
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);

    fixture.PrepareRuntimeForInvalidation();
    fixture.InvalidateRuntime();
    fixture.ReleaseBridgeRuntimeHandle();

    Assert.Equal(0u, fixture.Counters.OwnedValuesSwept);
    Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
  }

  // Without preparation, JSI is gone before native code can sweep. Dispose
  // must leak the JSI value instead of destroying it.
  [Fact]
  public void LateInvalidationAbandonsOwnedValueOnDispose()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var retained = CreateRetained(fixture, "object");

    fixture.InvalidateRuntime();
    retained.Dispose();

    Assert.Equal(0u, fixture.Counters.OwnedValuesSwept);
    Assert.Equal(1u, fixture.Counters.OwnedValuesAbandoned);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public void RuntimeHandleReleaseAbandonsUndisposedOwnedValue()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var retained = CreateRetained(fixture, "object");

    fixture.ReleaseBridgeRuntimeHandle();

    Assert.Equal(0u, fixture.Counters.OwnedValuesSwept);
    Assert.Equal(1u, fixture.Counters.OwnedValuesAbandoned);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    retained.Dispose();
  }

  // A teardown test can evaluate a script after it released the bridge runtime
  // handle. The testhost must report an error, because a crash there ends the
  // whole test process.
  [Fact]
  public void EvaluateAfterRuntimeHandleReleaseFailsWithError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ReleaseBridgeRuntimeHandle();

    var error = Assert.Throws<InvalidOperationException>(() => fixture.Evaluate("1 + 1"));
    Assert.Contains("Runtime handle is released", error.Message);
  }

  [Fact]
  public void PropertyReadAfterTeardownFailsWithError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var retained = (JavaScriptObject)CreateRetained(fixture, "object");
    PrepareAndAssertPropertyReadFails(fixture, retained);
    fixture.InvalidateRuntime();

    AssertPropertyReadFails(retained);
    retained.Dispose();
  }

  [Fact]
  public void NumberReadAfterTeardownFailsWithError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var retained = fixture.Runtime.Execute(runtime => runtime.CreateNumber(42));
    // The read must work before teardown, and the error must name the teardown.
    // Otherwise the test also passes for a value that is not a number, or for a
    // read on the wrong thread.
    Assert.Equal(42, fixture.Runtime.Execute(_ => retained.AsDouble()));
    fixture.PrepareRuntimeForInvalidation();
    fixture.InvalidateRuntime();

    var error = Assert.Throws<InvalidOperationException>(() => retained.AsDouble());
    Assert.Contains("Runtime connector is invalid", error.Message);
    retained.Dispose();
  }

  // Wrappers copy the runtime handle pointer and cannot learn that the host
  // released the handle. Each later call must give the invalid error.
  [Fact]
  public async Task CallsAfterHandleReleaseFailWithError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (number, value) = fixture.Runtime.Execute(runtime =>
        (runtime.CreateNumber(42), runtime.CreateObject()));

    PrepareAndAssertPropertyReadFails(fixture, value);
    fixture.InvalidateRuntime();
    fixture.ReleaseBridgeRuntimeHandle();

    AssertValueCallsFail(fixture.Runtime, number, value);
    await AssertTaskCallsFail(fixture.Runtime);
    number.Dispose();
    value.Dispose();
  }

  // Without preparation, only the release itself can make the handle invalid.
  // The value calls run on the runtime thread of a connector that is still
  // valid, so they would succeed if the released handle stayed usable.
  [Fact]
  public async Task CallsAfterHandleReleaseWithoutPreparationFailWithError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (number, value, promise) = fixture.Runtime.Execute(runtime =>
        (runtime.CreateNumber(42), runtime.CreateObject(), runtime.CreatePromise()));

    fixture.Runtime.Execute(runtime =>
    {
      fixture.ReleaseBridgeRuntimeHandle();
      AssertValueCallsFail(runtime, number, value);
      return true;
    });

    await AssertTaskCallsFail(fixture.Runtime);
    // The native handle outlives the release, so it must not hold the promise
    // entry or the object.
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    number.Dispose();
    value.Dispose();
    promise.Dispose();
  }

  // The allocator gives the address of a freed handle to a later runtime. An
  // old wrapper would then create its value in that runtime.
  [Fact]
  public void ReleasedHandleNeverReachesANewRuntime()
  {
    for (var round = 0; round < 200; round++)
    {
      // Keep the old fixture until the end of the round: it owns the API table
      // that the old wrapper calls.
      using var released = HermesRuntimeFixture.Create();
      released.ReleaseBridgeRuntimeHandle();
      using var next = HermesRuntimeFixture.Create();

      // On the runtime thread of the new runtime, a call that reaches it works.
      next.Runtime.Execute(_ =>
      {
        var error = Assert.Throws<InvalidOperationException>(
            () => released.Runtime.CreateNumber(round));
        Assert.Contains("Runtime connector is invalid", error.Message);
        return true;
      });
    }
  }

  // An asynchronous operation can end after its host is gone. Its settlement then calls through the
  // API table of a released testhost, on a thread-pool thread. In every second round the operation
  // ends during the release instead of after it.
  // @ref docs/specs/hermes-testhost.md "Released Testhost Stays Readable"
  [Fact]
  public async Task PendingPromiseSettlesSafelyAfterTheHostIsReleased()
  {
    for (var round = 0; round < 100; round++)
    {
      var fixture = HermesRuntimeFixture.Create();
      var runtime = fixture.Runtime;
      var pending = new TaskCompletionSource<JavaScriptPromiseResult>();
      var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
      runtime.Execute(js =>
      {
        using var promise = js.CreatePromise(_ => pending.Task);
        return true;
      });
      // SettleAsync runs inside SetException, so its call has returned when this task ends.
      void End()
      {
        pending.SetException(new InvalidOperationException("ended late"));
        settled.SetResult();
      }

      if (round % 2 == 0)
      {
        fixture.Dispose();
        _ = Task.Run(End, TestContext.Current.CancellationToken);
      }
      else
      {
        _ = Task.Run(End, TestContext.Current.CancellationToken);
        fixture.Dispose();
      }

      await settled.Task.WaitAsync(
          TimeSpan.FromSeconds(30),
          TestContext.Current.CancellationToken);
      await AssertTaskCallsFail(runtime);
    }
  }

  // The paused call already found the testhost and took the executor. The release must not wait for
  // it, must let it continue, and must not free what it still uses.
  // @ref docs/specs/hermes-testhost.md "Released Testhost Stays Readable"
  [Fact]
  public async Task HostReleaseLetsAPausedTaskCallReturn()
  {
    var fixture = HermesRuntimeFixture.Create();
    var runtime = fixture.Runtime;
    fixture.PauseNextBridgeCall(NativeTestHost.BridgeCallOperation.ScheduleTask);
    var call = Task.Run(
        () => runtime.ScheduleAsync(_ => { }, cancellationToken: CancellationToken.None),
        TestContext.Current.CancellationToken);
    Assert.True(fixture.WaitUntilBridgeCallBlocked());

    fixture.Dispose();

    // The task can still run before the queue stops. Otherwise the queue drops it or refuses it. A
    // call that never returns gives a TimeoutException.
    var error = await Record.ExceptionAsync(
        () => call.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
    Assert.True(error is null or InvalidOperationException, error?.ToString());
    await AssertTaskCallsFail(runtime);
  }

  // A property read reports the same error for a wrong thread as for a teardown.
  // Only a read on the runtime thread, where it works until the preparation,
  // proves that the teardown makes it fail.
  private static void PrepareAndAssertPropertyReadFails(
      HermesRuntimeFixture fixture,
      JavaScriptObject value) =>
    fixture.Runtime.Execute(_ =>
    {
      value.GetProperty("payload").Dispose();
      fixture.PrepareRuntimeForInvalidation();
      AssertPropertyReadFails(value);
      return true;
    });

  private static void AssertPropertyReadFails(JavaScriptObject value)
  {
    var error = Assert.Throws<InvalidOperationException>(() => value.GetProperty("payload"));
    Assert.Contains("Runtime handle is invalid", error.Message);
  }

  internal static void AssertValueCallsFail(
      JavaScriptRuntime runtime,
      JavaScriptValue number,
      JavaScriptObject value)
  {
    var readError = Assert.Throws<InvalidOperationException>(() => number.AsDouble());
    Assert.Contains("Runtime connector is invalid", readError.Message);
    AssertPropertyReadFails(value);
    var createError = Assert.Throws<InvalidOperationException>(() => runtime.CreateNumber(1));
    Assert.Contains("Runtime connector is invalid", createError.Message);
  }

  internal static async Task AssertTaskCallsFail(JavaScriptRuntime runtime)
  {
    var ran = false;
    var error = await Assert.ThrowsAsync<InvalidOperationException>(
        () => runtime.ScheduleAsync(
            _ => ran = true,
            cancellationToken: TestContext.Current.CancellationToken));
    Assert.Contains("Runtime connector is invalid", error.Message);
    Assert.False(runtime.CanExecuteSync);
    Assert.Throws<NotSupportedException>(() => runtime.Execute(_ => ran = true));
    Assert.False(ran);
  }

  // The connector can become invalid while the handle is still active. The
  // capability check has no error output, so it must answer false.
  [Fact]
  public void CanExecuteSyncIsFalseAfterConnectorInvalidation()
  {
    using var fixture = HermesRuntimeFixture.Create();
    Assert.True(fixture.Runtime.CanExecuteSync);

    fixture.InvalidateRuntime();

    Assert.False(fixture.Runtime.CanExecuteSync);
  }

  // A host function's callback state can own a retained value. When the
  // connector is invalidated without preparation, Hermes releases that state
  // while it destroys the runtime. The release must abandon the value and must
  // not wait on the executor that is destroying the runtime.
  [Fact]
  public void CallbackStateReleasesOwnedValueWhileRuntimeIsDestroyed()
  {
    var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      var retained = runtime.CreateObject();
      using var function = runtime.CreateHostFunction(
          "ownsRetained",
          0,
          (callbackRuntime, _, _, _) => callbackRuntime.CreateUndefined(),
          retained,
          state => ((JavaScriptObject)state).Dispose());
      using var functionValue = function.AsValue();
      global.SetProperty("ownsRetained", functionValue);
      return true;
    });

    var invalidation = Task.Run(fixture.InvalidateRuntime);
    // On a deadlock, leave the fixture undisposed: disposal would wait on the
    // same blocked executor thread.
    Assert.True(
        invalidation.Wait(TimeSpan.FromSeconds(10)),
        "Runtime invalidation deadlocked while it released host-function state.");

    Assert.Equal(0u, fixture.Counters.OwnedValuesSwept);
    Assert.Equal(1u, fixture.Counters.OwnedValuesAbandoned);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    fixture.Dispose();
  }

  // A release must not overlap a concurrent preparation sweep. The runtime is
  // valid while it is closing, so nothing may be abandoned.
  [Fact]
  public async Task OffThreadDisposeDuringPreparationNeverOverlapsSweep()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var values = fixture.Runtime.Execute(runtime =>
        Enumerable.Range(0, 64).Select(_ => runtime.CreateObject()).ToArray());

    var disposer = Task.Run(() =>
    {
      foreach (var value in values)
      {
        value.Dispose();
      }
    });
    fixture.PrepareRuntimeForInvalidation();
    await disposer;
    fixture.InvalidateRuntime();

    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
    Assert.InRange(fixture.Counters.OwnedValuesSwept, 0u, 64u);
  }
}
