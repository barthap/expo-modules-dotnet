using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

public sealed class JavaScriptPromiseTests
{
  [Fact]
  public void UnresolvedPromiseIsRegisteredAndAbruptTeardownAbandonsItExactlyOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var promise = fixture.Runtime.Execute(runtime => runtime.CreatePromise());

    Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);

    fixture.ReleaseBridgeRuntimeHandle();
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);

    promise.Dispose();
    promise.Dispose();
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  [Fact]
  public void PromiseConstructorReenteringPreparationCannotRegisterAfterTerminalSweep()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var prepareRuntime = runtime.CreateHostFunction(
          "prepareRuntime",
          0,
          (_, _, _, _) =>
          {
            var result = runtime.CreateUndefined();
            fixture.PrepareRuntimeForInvalidation();
            return result;
          },
          new object()
      );
      using var prepareRuntimeValue = prepareRuntime.AsValue();
      global.SetProperty("prepareRuntime", prepareRuntimeValue);
      using var replace = fixture.Evaluate(
          "globalThis.Promise = function(executor) { prepareRuntime(); executor(() => {}, () => {}); return {}; }; undefined;",
          "promise-reentrant-prepare.js"
      );
      Assert.Throws<InvalidOperationException>(() => runtime.CreatePromise());
      return true;
    });

    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  [Fact]
  public void PromiseHandleAllocationFailureRollsBackTheRegisteredEntry()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    fixture.FailNextPromiseHandleAllocation();

    fixture.Runtime.Execute(runtime =>
    {
      Assert.Throws<InvalidOperationException>(() => runtime.CreatePromise());
      return true;
    });

    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  [Fact]
  public async Task PromiseRegistrationRacingPreparationIsEitherRejectedOrSwept()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var created = false;
    Task? preparation = null;
    Task creation = Task.CompletedTask;
    fixture.PauseNextLongLivedRegistration();
    try
    {
      creation = Task.Run(() => fixture.Runtime.Execute(runtime =>
      {
        try { using var promise = runtime.CreatePromise(); created = true; }
        catch (InvalidOperationException) { }
        return true;
      }), TestContext.Current.CancellationToken);
      Assert.True(fixture.WaitUntilLongLivedRegistrationPaused());
      preparation = Task.Run(
          fixture.PrepareRuntimeForInvalidation,
          TestContext.Current.CancellationToken
      );
      fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      fixture.ResumeLongLivedRegistration();
      await Task.WhenAll(creation, preparation);
    }
    finally
    {
      fixture.ResumeLongLivedRegistration();
      await Task.WhenAll(creation, preparation ?? Task.CompletedTask);
    }

    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(created ? 1u : 0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  [Fact]
  public async Task PromiseRegistrationGateCancelsWhenConstructionFailsBeforeRegistration()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(_ =>
    {
      using var setup = fixture.Evaluate(
          "globalThis.Promise = function() { throw new Error('before registration'); }; undefined;",
          "promise-registration-pre-gate-failure.js"
      );
      return true;
    });

    fixture.PauseNextLongLivedRegistration();
    var waiter = Task.Run(
        fixture.WaitUntilLongLivedRegistrationPaused,
        TestContext.Current.CancellationToken
    );
    var creation = Task.Run(() => fixture.Runtime.Execute(runtime =>
    {
      Assert.Throws<JavaScriptException>(() => runtime.CreatePromise());
      return true;
    }), TestContext.Current.CancellationToken);

    try
    {
      await creation;
      fixture.ResumeLongLivedRegistration();
      Assert.False(await waiter.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
    }
    finally
    {
      fixture.ResumeLongLivedRegistration();
      await Task.WhenAll(creation, waiter);
    }
  }

  [Fact]
  public void ResolveKeepsPromiseEntryRegisteredAndAsValueUsable()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var promise = runtime.CreatePromise();
      using var value = runtime.CreateNumber(1);
      promise.Resolve(value);

      Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
      Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
      Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);

      using var first = promise.AsValue();
      using var second = promise.AsValue();
      Assert.True(runtime.StrictEquals(first, second));
      return true;
    });

    fixture.WaitUntilIdle();
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void RejectKeepsPromiseEntryRegisteredAndAsValueUsable()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var promise = runtime.CreatePromise();
      using var value = runtime.CreateString("boom");
      promise.Reject(value);

      Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
      Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
      Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);

      using var asValue = promise.AsValue();
      Assert.True(asValue.IsPromise);
      return true;
    });

    fixture.WaitUntilIdle();
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void ThrowingResolverReturnsToActiveAndCanBeRetried()
  {
    using var fixture = HermesRuntimeFixture.Create();

    // Replace globalThis.Promise with a constructor whose captured "resolve"
    // function increments a JS counter, throws "resolver boom" on the first
    // call, and succeeds on the second call. Because createPromise captures
    // whatever functions the executor is invoked with, this makes the native
    // PromiseEntry's stored resolver itself throw synchronously.
    fixture.Runtime.Execute(runtime =>
    {
      using var setup = fixture.Evaluate(
          """
          globalThis.__resolverCalls = 0;
          globalThis.Promise = function (executor) {
            const resolve = (value) => {
              globalThis.__resolverCalls += 1;
              if (globalThis.__resolverCalls === 1) {
                throw new Error("resolver boom");
              }
            };
            const reject = () => {};
            executor(resolve, reject);
            return {};
          };
          undefined;
          """,
          "promise-throw-retry-setup.js"
      );

      using var promise = runtime.CreatePromise();
      using var value = runtime.CreateNumber(1);

      Assert.Throws<JavaScriptException>(() => promise.Resolve(value));
      promise.Resolve(value);

      using var callCount = fixture.Evaluate(
          "globalThis.__resolverCalls",
          "promise-throw-retry-call-count.js"
      );
      Assert.Equal(2, callCount.AsDouble());
      return true;
    });
  }

  [Fact]
  public void ThenableGetterReenteringResolveIsANonBlockingNoOp()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var reentrantInvocationCount = 0;
    var reentrantReturned = false;
    var reentrantExceptionText = string.Empty;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();

      using var reenter = runtime.CreateHostFunction(
          "reenterResolve",
          0,
          (_, _, _, _) =>
          {
            reentrantInvocationCount++;
            try
            {
              using var again = runtime.CreateNumber(2);
              promise.Resolve(again);
              reentrantReturned = true;
            }
            catch (Exception ex)
            {
              reentrantExceptionText = ex.Message;
            }
            return runtime.CreateUndefined();
          },
          new object()
      );
      using var reenterValue = reenter.AsValue();
      global.SetProperty("reenterResolve", reenterValue);

      using var thenable = fixture.Evaluate(
          """
          ({
            get then() {
              globalThis.reenterResolve();
              return undefined;
            }
          });
          """,
          "promise-thenable-reenter-resolve.js"
      );

      using var value = runtime.CreateNumber(1);
      promise.Resolve(thenable);

      Assert.Equal(1, reentrantInvocationCount);
      Assert.True(reentrantReturned);
      Assert.Equal(string.Empty, reentrantExceptionText);
      return true;
    });
  }

  [Fact]
  public void PreparationDuringResolverDefersReleaseUntilResolverReturns()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var ranAfterPreparation = false;
    uint releasedCountObservedDuringResolver = uint.MaxValue;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      var promise = runtime.CreatePromise();
      try
      {
        using var prepare = runtime.CreateHostFunction(
            "prepareDuringResolve",
            0,
            (_, _, _, _) =>
            {
              var undefinedResult = runtime.CreateUndefined();
              fixture.PrepareRuntimeForInvalidation();
              releasedCountObservedDuringResolver = fixture.Counters.LongLivedPromisesReleased;
              ranAfterPreparation = true;
              return undefinedResult;
            },
            new object()
        );
        using var prepareValue = prepare.AsValue();
        global.SetProperty("prepareDuringResolve", prepareValue);

        using var thenable = fixture.Evaluate(
            """
            ({
              get then() {
                globalThis.prepareDuringResolve();
                return undefined;
              }
            });
            """,
            "promise-prepare-during-resolve.js"
        );

        promise.Resolve(thenable);
        Assert.True(ranAfterPreparation);
      }
      finally
      {
        promise.Dispose();
      }
      return true;
    });

    Assert.Equal(0u, releasedCountObservedDuringResolver);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void PreparationDuringThrowingResolverCompletesPendingReleaseAndSurfacesTheError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var ranAfterPreparation = false;
    string? capturedErrorText = null;
    uint releasedCountObservedDuringResolver = uint.MaxValue;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var prepare = runtime.CreateHostFunction(
          "prepareThenThrow",
          0,
          (_, _, _, _) =>
          {
            var undefinedResult = runtime.CreateUndefined();
            fixture.PrepareRuntimeForInvalidation();
            releasedCountObservedDuringResolver = fixture.Counters.LongLivedPromisesReleased;
            ranAfterPreparation = true;
            return undefinedResult;
          },
          new object()
      );
      using var prepareValue = prepare.AsValue();
      global.SetProperty("prepareThenThrow", prepareValue);

      // Replace globalThis.Promise so the executor receives a custom "resolve"
      // function. createPromise captures that function as the entry's stored
      // resolver, so calling PromiseEntry::resolve invokes this JS code
      // directly and its throw propagates synchronously.
      using var setup = fixture.Evaluate(
          """
          globalThis.Promise = function (executor) {
            const resolve = (value) => {
              globalThis.prepareThenThrow();
              throw new Error("resolver after teardown");
            };
            const reject = () => {};
            executor(resolve, reject);
            return {};
          };
          undefined;
          """,
          "promise-prepare-then-throw-setup.js"
      );

      var promise = runtime.CreatePromise();
      try
      {
        using var value = runtime.CreateNumber(1);
        try
        {
          promise.Resolve(value);
        }
        catch (JavaScriptException ex)
        {
          capturedErrorText = ex.Message;
        }
        Assert.True(ranAfterPreparation);
      }
      finally
      {
        promise.Dispose();
      }
      return true;
    });

    Assert.NotNull(capturedErrorText);
    Assert.Contains("resolver after teardown", capturedErrorText);
    Assert.Equal(0u, releasedCountObservedDuringResolver);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void StateInvalidationDuringResolverDefersAbandonUntilResolverReturns()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var ranAfterInvalidation = false;
    uint abandonedCountObservedDuringResolver = uint.MaxValue;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      var promise = runtime.CreatePromise();
      try
      {
        using var invalidate = runtime.CreateHostFunction(
            "invalidateDuringResolve",
            0,
            (_, _, _, _) =>
            {
              var undefinedResult = runtime.CreateUndefined();
              fixture.InvalidateBridgeRuntimeStateWithoutDeletingHandle();
              abandonedCountObservedDuringResolver = fixture.Counters.LongLivedPromisesAbandoned;
              ranAfterInvalidation = true;
              return undefinedResult;
            },
            new object()
        );
        using var invalidateValue = invalidate.AsValue();
        global.SetProperty("invalidateDuringResolve", invalidateValue);

        using var thenable = fixture.Evaluate(
            """
            ({
              get then() {
                globalThis.invalidateDuringResolve();
                return undefined;
              }
            });
            """,
            "promise-invalidate-during-resolve.js"
        );

        promise.Resolve(thenable);
        Assert.True(ranAfterInvalidation);
      }
      finally
      {
        promise.Dispose();
      }
      return true;
    });

    Assert.Equal(0u, abandonedCountObservedDuringResolver);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);

    fixture.ReleaseBridgeRuntimeHandle();
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  [Fact]
  public void StateInvalidationDuringThrowingResolverCompletesPendingAbandonAndSurfacesTheError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var ranAfterInvalidation = false;
    string? capturedErrorText = null;
    uint abandonedCountObservedDuringResolver = uint.MaxValue;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var invalidate = runtime.CreateHostFunction(
          "invalidateThenThrow",
          0,
          (_, _, _, _) =>
          {
            var undefinedResult = runtime.CreateUndefined();
            fixture.InvalidateBridgeRuntimeStateWithoutDeletingHandle();
            abandonedCountObservedDuringResolver = fixture.Counters.LongLivedPromisesAbandoned;
            ranAfterInvalidation = true;
            return undefinedResult;
          },
          new object()
      );
      using var invalidateValue = invalidate.AsValue();
      global.SetProperty("invalidateThenThrow", invalidateValue);

      // Replace globalThis.Promise so the executor receives a custom "resolve"
      // function captured directly as the entry's stored resolver, making its
      // throw propagate synchronously through PromiseEntry::resolve.
      using var setup = fixture.Evaluate(
          """
          globalThis.Promise = function (executor) {
            const resolve = (value) => {
              globalThis.invalidateThenThrow();
              throw new Error("abandoned resolver");
            };
            const reject = () => {};
            executor(resolve, reject);
            return {};
          };
          undefined;
          """,
          "promise-invalidate-then-throw-setup.js"
      );

      var promise = runtime.CreatePromise();
      try
      {
        using var value = runtime.CreateNumber(1);
        try
        {
          promise.Resolve(value);
        }
        catch (JavaScriptException ex)
        {
          capturedErrorText = ex.Message;
        }
        Assert.True(ranAfterInvalidation);
      }
      finally
      {
        promise.Dispose();
      }
      return true;
    });

    Assert.NotNull(capturedErrorText);
    Assert.Contains("abandoned resolver", capturedErrorText);
    Assert.Equal(0u, abandonedCountObservedDuringResolver);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);

    fixture.ReleaseBridgeRuntimeHandle();
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  public enum GatedPromiseOperation
  {
    AsValue,
    Resolve,
    Reject,
  }

  [Theory]
  [InlineData(GatedPromiseOperation.AsValue)]
  [InlineData(GatedPromiseOperation.Resolve)]
  [InlineData(GatedPromiseOperation.Reject)]
  public async Task DisposeDuringBlockedPromiseCallDefersNativeRelease(GatedPromiseOperation operation)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    var gateOperation = operation switch
    {
      GatedPromiseOperation.AsValue => NativeTestHost.PromiseCallOperation.AsValue,
      GatedPromiseOperation.Resolve => NativeTestHost.PromiseCallOperation.Resolve,
      GatedPromiseOperation.Reject => NativeTestHost.PromiseCallOperation.Reject,
      _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    var promise = fixture.Runtime.Execute(runtime => runtime.CreatePromise());
    fixture.PauseNextPromiseCall(gateOperation);

    var operationTask = Task.Run(() => fixture.Runtime.Execute(runtime =>
    {
      switch (operation)
      {
        case GatedPromiseOperation.AsValue:
          using (var value = promise.AsValue()) { }
          break;
        case GatedPromiseOperation.Resolve:
          using (var value = runtime.CreateNumber(1)) { promise.Resolve(value); }
          break;
        case GatedPromiseOperation.Reject:
          using (var value = runtime.CreateString("failed")) { promise.Reject(value); }
          break;
      }
      return true;
    }), TestContext.Current.CancellationToken);

    Assert.True(fixture.WaitUntilPromiseCallBlocked());

    Exception? disposeException = null;
    try
    {
      promise.Dispose();
    }
    catch (Exception ex)
    {
      disposeException = ex;
    }
    var releasedBeforeResume = fixture.Counters.ReleasedPromises;

    Exception? resumeException = null;
    Exception? operationException = null;
    Exception? drainException = null;
    try
    {
      fixture.ResumePromiseCall();
    }
    catch (Exception ex)
    {
      resumeException = ex;
    }
    try
    {
      await operationTask;
    }
    catch (Exception ex)
    {
      operationException = ex;
    }
    try
    {
      fixture.WaitUntilIdle();
    }
    catch (Exception ex)
    {
      drainException = ex;
    }

    Assert.Null(disposeException);
    Assert.Null(resumeException);
    Assert.Null(operationException);
    Assert.Null(drainException);
    Assert.Equal(0u, releasedBeforeResume);
    Assert.Equal(1u, fixture.Counters.ReleasedPromises);
    Assert.Equal(
        1u,
        fixture.Counters.LongLivedPromisesReleased + fixture.Counters.LongLivedPromisesAbandoned
    );
  }

  [Fact]
  public void ResolverReenteringDisposeReturnsWithoutWaitingForItsOwnLease()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var reentrantReturned = false;
    string? reentrantExceptionText = null;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      var promise = runtime.CreatePromise();

      using var disposeFromResolver = runtime.CreateHostFunction(
          "disposeFromResolver",
          0,
          (_, _, _, _) =>
          {
            var undefinedResult = runtime.CreateUndefined();
            try
            {
              promise.Dispose();
              reentrantReturned = true;
            }
            catch (Exception ex)
            {
              reentrantExceptionText = ex.Message;
            }
            return undefinedResult;
          },
          new object()
      );
      using var disposeValue = disposeFromResolver.AsValue();
      global.SetProperty("disposeFromResolver", disposeValue);

      using var thenable = fixture.Evaluate(
          """
          ({
            get then() {
              globalThis.disposeFromResolver();
              return undefined;
            }
          });
          """,
          "promise-resolver-reenters-dispose.js"
      );

      promise.Resolve(thenable);

      Assert.True(reentrantReturned);
      Assert.Null(reentrantExceptionText);
      return true;
    });

    Assert.Equal(1u, fixture.Counters.ReleasedPromises);

    fixture.WaitUntilIdle();
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void OffRuntimeDisposeAlwaysForwardsAndTerminatesTheEntry()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    var promise = fixture.Runtime.Execute(runtime => runtime.CreatePromise());
    promise.Dispose();
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.ReleasedPromises);
    Assert.Equal(1u, fixture.Counters.ReleasedPromisesOffRuntimeThread);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void DoubleDisposeAfterSettlementCountsOneTerminalOutcome()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    var promise = fixture.Runtime.Execute(runtime =>
    {
      var created = runtime.CreatePromise();
      using var value = runtime.CreateNumber(1);
      created.Resolve(value);
      return created;
    });

    promise.Dispose();
    promise.Dispose();
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.ReleasedPromises);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void LateDisposeAfterPreparedTeardownDoesNotCountAgain()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    var promise = fixture.Runtime.Execute(runtime =>
    {
      var created = runtime.CreatePromise();
      using var value = runtime.CreateNumber(1);
      created.Resolve(value);
      return created;
    });

    fixture.PrepareRuntimeForInvalidation();
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);

    promise.Dispose();
    promise.Dispose();

    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void LateDisposeAfterAbruptTeardownDoesNotCountAgain()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    JavaScriptPromise? promise = null;
    fixture.Runtime.Execute(runtime =>
    {
      using var value = runtime.CreateNumber(1);
      promise = runtime.CreatePromise();
      promise.Resolve(value);
      return true;
    });

    fixture.ReleaseBridgeRuntimeHandle();
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);

    promise!.Dispose();
    promise.Dispose();

    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  [Fact]
  public void OwnedPromiseResultClaimsStateExactlyOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new DisposableProbe();
    var result = JavaScriptPromiseResult.ResolveOwned(
        probe,
        static (runtime, _) => runtime.CreateUndefined(),
        static state => state.Dispose()
    );

    using var value = fixture.Runtime.Execute(runtime => result.CreateValue(runtime));
    result.Abandon();

    Assert.Equal(0, probe.DisposeCount);
  }

  [Fact]
  public void OwnedPromiseResultAbandonsUnclaimedState()
  {
    var probe = new DisposableProbe();
    var result = JavaScriptPromiseResult.ResolveOwned(
        probe,
        static (runtime, _) => runtime.CreateUndefined(),
        static state => state.Dispose()
    );

    result.Abandon();
    result.Abandon();

    Assert.Equal(1, probe.DisposeCount);
  }

  [Fact]
  public async Task DroppedSettlementAbandonsOwnedResult()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    var abandoned = new TaskCompletionSource(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    var probe = new DisposableProbe(() => abandoned.TrySetResult());
    var operation = new TaskCompletionSource<JavaScriptPromiseResult>(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    using var promiseValue = fixture.Runtime.Execute(_ =>
        fixture.Runtime.CreatePromise(_ => operation.Task)
    );
    fixture.PauseRuntimeExecutor();
    operation.SetResult(JavaScriptPromiseResult.ResolveOwned(
        probe,
        static (runtime, _) => runtime.CreateUndefined(),
        static state => state.Dispose()
    ));
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    fixture.DropQueuedRuntimeTask(JavaScriptTaskPriority.Immediate);

    await abandoned.Task.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
    fixture.ResumeRuntimeExecutor();
    fixture.WaitUntilIdle();

    Assert.Equal(1, probe.DisposeCount);

    fixture.ReleaseBridgeRuntimeHandle();
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  // The settlement cannot run after the host released the runtime handle. The
  // error must reach the scheduler, because only its exit path abandons the
  // value that the result owns.
  [Fact]
  public async Task OwnedResultAfterHandleReleaseIsAbandoned()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var settled = false;
    var (promise, retained) = fixture.Runtime.Execute(runtime =>
        (runtime.CreatePromise(), runtime.CreateObject()));
    var probe = new DisposableProbe(retained.Dispose);
    var operation = new TaskCompletionSource<JavaScriptPromiseResult>(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    var settlement = JavaScriptPromiseScheduler.SettleAsync(
        fixture.Runtime, promise, _ => operation.Task, null, CancellationToken.None);

    ReleaseInProductionOrder(fixture);
    operation.SetResult(JavaScriptPromiseResult.ResolveOwned(
        probe,
        (runtime, _) =>
        {
          settled = true;
          return runtime.CreateUndefined();
        },
        static state => state.Dispose()
    ));

    await AssertSettlementFails(settlement);
    Assert.False(settled);
    Assert.Equal(1, probe.DisposeCount);
    promise.Dispose();
  }

  [Fact]
  public async Task OperationFailureAfterHandleReleaseDoesNotReject()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var rejected = false;
    var promise = fixture.Runtime.Execute(runtime => runtime.CreatePromise());
    var operation = new TaskCompletionSource<JavaScriptPromiseResult>(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    var settlement = JavaScriptPromiseScheduler.SettleAsync(
        fixture.Runtime,
        promise,
        _ => operation.Task,
        (runtime, _) =>
        {
          rejected = true;
          return runtime.CreateUndefined();
        },
        CancellationToken.None);

    ReleaseInProductionOrder(fixture);
    operation.SetException(new InvalidOperationException("operation failed"));

    await AssertSettlementFails(settlement);
    Assert.False(rejected);
    promise.Dispose();
  }

  private static void ReleaseInProductionOrder(HermesRuntimeFixture fixture)
  {
    fixture.PrepareRuntimeForInvalidation();
    fixture.InvalidateRuntime();
    fixture.ReleaseBridgeRuntimeHandle();
  }

  private static async Task AssertSettlementFails(Task settlement)
  {
    var error = await Assert.ThrowsAsync<InvalidOperationException>(
        () => settlement.WaitAsync(
            TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    Assert.Contains("Runtime connector is invalid", error.Message);
  }

  private sealed class DisposableProbe : IDisposable
  {
    private readonly Action? onDispose;

    public DisposableProbe(Action? onDispose = null) => this.onDispose = onDispose;

    public int DisposeCount { get; private set; }
    public void Dispose()
    {
      DisposeCount++;
      onDispose?.Invoke();
    }
  }

  [Fact]
  public void CreatePromiseCreatesJavaScriptVisiblePromise()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedPromise", promiseValue);

      using var isPromise = fixture.Evaluate(
          "globalThis.managedPromise instanceof Promise",
          "promise-create.js"
      );

      Assert.True(isPromise.AsBool());
      return true;
    });
  }

  [Fact]
  public void ResolveFulfillsPromiseWithProvidedValue()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.promiseResult = 0;
          globalThis.managedPromise.then(value => {
            globalThis.promiseResult = value;
          });
          undefined;
          """,
          "promise-resolve-setup.js"
      );

      using var value = runtime.CreateNumber(42);
      promise.Resolve(value);
      return true;
    });

    fixture.WaitUntilIdle();

    fixture.Runtime.Execute(_ =>
    {
      using var result = fixture.Evaluate("globalThis.promiseResult", "promise-resolve-result.js");
      Assert.Equal(42, result.AsDouble());
      return true;
    });
  }

  [Fact]
  public void RejectRejectsPromiseWithProvidedValue()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.rejectionReason = "";
          globalThis.managedPromise.catch(reason => {
            globalThis.rejectionReason = reason;
          });
          undefined;
          """,
          "promise-reject-setup.js"
      );

      using var reason = runtime.CreateString("failed");
      promise.Reject(reason);
      return true;
    });

    fixture.WaitUntilIdle();

    fixture.Runtime.Execute(_ =>
    {
      using var result = fixture.Evaluate(
          "globalThis.rejectionReason",
          "promise-reject-result.js"
      );
      Assert.Equal("failed", result.AsString());
      return true;
    });
  }

  [Fact]
  public void ResolveThenResolveInvokesThenOnceWithFirstValue()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.promiseResult = "";
          globalThis.promiseFulfillmentCount = 0;
          globalThis.managedPromise.then(value => {
            globalThis.promiseResult = value;
            globalThis.promiseFulfillmentCount += 1;
          });
          undefined;
          """,
          "promise-second-settlement-setup.js"
      );

      using var first = runtime.CreateString("first");
      using var second = runtime.CreateString("second");
      promise.Resolve(first);
      promise.Resolve(second);
      return true;
    });

    fixture.WaitUntilIdle();

    fixture.Runtime.Execute(_ =>
    {
      using var result = fixture.Evaluate(
          "globalThis.promiseResult",
          "promise-second-settlement-result.js"
      );
      using var fulfillmentCount = fixture.Evaluate(
          "globalThis.promiseFulfillmentCount",
          "promise-second-settlement-count.js"
      );
      Assert.Equal("first", result.AsString());
      Assert.Equal(1, fulfillmentCount.AsDouble());
      return true;
    });
  }

  [Fact]
  public void ResolveThenRejectInvokesThenOnceAndDoesNotInvokeCatch()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.promiseResult = "";
          globalThis.promiseFulfillmentCount = 0;
          globalThis.promiseRejectionCount = 0;
          globalThis.managedPromise.then(value => {
            globalThis.promiseResult = value;
            globalThis.promiseFulfillmentCount += 1;
          });
          globalThis.managedPromise.catch(() => {
            globalThis.promiseRejectionCount += 1;
          });
          undefined;
          """,
          "promise-resolve-then-reject-setup.js"
      );

      using var value = runtime.CreateString("resolved");
      using var reason = runtime.CreateString("rejected");
      promise.Resolve(value);
      promise.Reject(reason);
      return true;
    });

    fixture.WaitUntilIdle();

    fixture.Runtime.Execute(_ =>
    {
      using var result = fixture.Evaluate(
          "globalThis.promiseResult",
          "promise-resolve-then-reject-result.js"
      );
      using var fulfillmentCount = fixture.Evaluate(
          "globalThis.promiseFulfillmentCount",
          "promise-resolve-then-reject-fulfillment-count.js"
      );
      using var rejectionCount = fixture.Evaluate(
          "globalThis.promiseRejectionCount",
          "promise-resolve-then-reject-rejection-count.js"
      );
      Assert.Equal("resolved", result.AsString());
      Assert.Equal(1, fulfillmentCount.AsDouble());
      Assert.Equal(0, rejectionCount.AsDouble());
      return true;
    });
  }

  [Fact]
  public void RejectThenResolveInvokesCatchOnceWithFirstReason()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.rejectionReason = "";
          globalThis.promiseFulfillmentCount = 0;
          globalThis.promiseRejectionCount = 0;
          globalThis.managedPromise.then(
            () => {
              globalThis.promiseFulfillmentCount += 1;
            },
            () => {}
          );
          globalThis.managedPromise.catch(reason => {
            globalThis.rejectionReason = reason;
            globalThis.promiseRejectionCount += 1;
          });
          undefined;
          """,
          "promise-reject-then-resolve-setup.js"
      );

      using var reason = runtime.CreateString("rejected");
      using var value = runtime.CreateString("resolved");
      promise.Reject(reason);
      promise.Resolve(value);
      return true;
    });

    fixture.WaitUntilIdle();

    fixture.Runtime.Execute(_ =>
    {
      using var reason = fixture.Evaluate(
          "globalThis.rejectionReason",
          "promise-reject-then-resolve-reason.js"
      );
      using var fulfillmentCount = fixture.Evaluate(
          "globalThis.promiseFulfillmentCount",
          "promise-reject-then-resolve-fulfillment-count.js"
      );
      using var rejectionCount = fixture.Evaluate(
          "globalThis.promiseRejectionCount",
          "promise-reject-then-resolve-rejection-count.js"
      );
      Assert.Equal("rejected", reason.AsString());
      Assert.Equal(0, fulfillmentCount.AsDouble());
      Assert.Equal(1, rejectionCount.AsDouble());
      return true;
    });
  }

  [Fact]
  public void DisposingPromiseIncrementsReleaseCounter()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using (runtime.CreatePromise())
      {
      }

      return true;
    });

    Assert.True(fixture.Counters.ReleasedPromises >= 1);
  }

  [Fact]
  public void UsingDisposedPromiseThrows()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var promise = runtime.CreatePromise();
      promise.Dispose();

      Assert.Throws<ObjectDisposedException>(() =>
      {
        using var _ = promise.AsValue();
      });
      return true;
    });
  }

  [Fact]
  public async Task CreatePromiseFromManagedTaskResolvesWithRuntimeCreatedValue()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var unblock = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise(async cancellationToken =>
      {
        var result = await unblock.Task.WaitAsync(cancellationToken);
        return JavaScriptPromiseResult.Resolve(js => js.CreateString(result));
      }, TestContext.Current.CancellationToken);
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedTaskPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.managedTaskPromiseResult = "";
          globalThis.managedTaskPromise.then(value => {
            globalThis.managedTaskPromiseResult = value;
          });
          undefined;
          """,
          "promise-managed-task-resolve-setup.js"
      );

      return true;
    });

    unblock.SetResult("done");

    await EventuallyAsync(
        fixture,
        "globalThis.managedTaskPromiseResult",
        value => value.AsString() == "done"
    );
  }

  [Fact]
  public async Task CreatePromiseFromManagedTaskReleasesCapabilityOnRuntimeThread()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var unblock = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise(async cancellationToken =>
      {
        var result = await unblock.Task.WaitAsync(cancellationToken);
        return JavaScriptPromiseResult.Resolve(js => js.CreateString(result));
      }, TestContext.Current.CancellationToken);
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedTaskPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.managedTaskPromiseResult = "";
          globalThis.managedTaskPromise.then(value => {
            globalThis.managedTaskPromiseResult = value;
          });
          undefined;
          """,
          "promise-managed-task-release-thread-setup.js"
      );

      return true;
    });

    unblock.SetResult("done");

    await EventuallyAsync(
        fixture,
        "globalThis.managedTaskPromiseResult",
        value => value.AsString() == "done"
    );
    await EventuallyCounterAsync(
        fixture,
        counters => counters.ReleasedPromises > 0 || counters.ReleasedPromisesOffRuntimeThread > 0
    );
    await EventuallyCounterAsync(
        fixture,
        counters => counters.LongLivedObjectsRemaining == 0
    );

    Assert.Equal(0u, fixture.Counters.ReleasedPromisesOffRuntimeThread);
    Assert.True(fixture.Counters.ReleasedPromises >= 1);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public async Task CreatePromiseFromManagedTaskRejectsThrownExceptionWithJavaScriptErrorObject()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise(_ =>
        Task.FromException<JavaScriptPromiseResult>(
            new InvalidOperationException("managed failure")
        )
      );
      using var promiseValue = promise.AsValue();
      global.SetProperty("managedTaskPromise", promiseValue);

      using var setup = fixture.Evaluate(
          """
          globalThis.managedTaskPromiseRejectedWithError = false;
          globalThis.managedTaskPromiseRejectionMessage = "";
          globalThis.managedTaskPromise.catch(reason => {
            globalThis.managedTaskPromiseRejectedWithError = reason instanceof Error;
            globalThis.managedTaskPromiseRejectionMessage = reason.message;
          });
          undefined;
          """,
          "promise-managed-task-reject-setup.js"
      );

      return true;
    });

    await EventuallyAsync(
        fixture,
        "globalThis.managedTaskPromiseRejectedWithError",
        value => value.AsBool()
    );

    fixture.Runtime.Execute(_ =>
    {
      using var message = fixture.Evaluate(
          "globalThis.managedTaskPromiseRejectionMessage",
          "promise-managed-task-reject-message.js"
      );
      Assert.Equal("managed failure", message.AsString());
      return true;
    });
  }

  // A promise with an error factory rejects with the factory's value and disposes it after Reject.
  [Fact]
  public async Task CreatePromiseWithErrorFactoryRejectsWithTheFactoryValue()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var failure = new InvalidOperationException("operation failed");
    var calls = 0;
    Exception? received = null;

    StartFactoryPromise(
        fixture,
        _ => Task.FromException<JavaScriptPromiseResult>(failure),
        (runtime, exception) =>
        {
          calls++;
          received = exception;
          using var global = runtime.Global();
          return global.GetProperty("marker");
        }
    );

    Assert.Equal("marker", await ReadFactoryRejectionAsync(fixture));
    Assert.Equal(1, calls);
    Assert.Same(failure, received);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // A failing result factory (for example result encoding) also goes through the error factory.
  [Fact]
  public async Task CreatePromiseResultFactoryFailureUsesTheErrorFactory()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var encodeFailure = new InvalidOperationException("encode failed");
    Exception? received = null;

    StartFactoryPromise(
        fixture,
        _ => Task.FromResult(JavaScriptPromiseResult.Resolve(_ => throw encodeFailure)),
        (runtime, exception) =>
        {
          received = exception;
          using var global = runtime.Global();
          return global.GetProperty("marker");
        }
    );

    Assert.Equal("marker", await ReadFactoryRejectionAsync(fixture));
    Assert.Same(encodeFailure, received);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // A throwing factory falls back to an Error from the original Message, with no chain.
  [Fact]
  public async Task CreatePromiseThrowingErrorFactoryRejectsWithTheOriginalMessage()
  {
    using var fixture = HermesRuntimeFixture.Create();

    StartFactoryPromise(
        fixture,
        _ => Task.FromException<JavaScriptPromiseResult>(
            new InvalidOperationException("operation failed", new InvalidOperationException("inner"))
        ),
        (runtime, _) =>
        {
          using var partial = runtime.CreateObject();
          throw new InvalidOperationException("factory failed");
        }
    );

    Assert.Equal("Error:operation failed", await ReadFactoryRejectionAsync(fixture));
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // A factory that returns null owns nothing, so the promise rejects with the plain message.
  [Fact]
  public async Task CreatePromiseNullErrorFactoryResultRejectsWithTheOriginalMessage()
  {
    using var fixture = HermesRuntimeFixture.Create();

    StartFactoryPromise(
        fixture,
        _ => Task.FromException<JavaScriptPromiseResult>(new InvalidOperationException("operation failed")),
        (_, _) => null!
    );

    Assert.Equal("Error:operation failed", await ReadFactoryRejectionAsync(fixture));
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  private static void StartFactoryPromise(
      HermesRuntimeFixture fixture,
      Func<CancellationToken, Task<JavaScriptPromiseResult>> operation,
      JavaScriptErrorFactory createError
  )
  {
    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var promise = runtime.CreatePromise(operation, createError: createError);
      using var promiseValue = promise.AsValue();
      global.SetProperty("factoryPromise", promiseValue);
      using var setup = fixture.Evaluate(
          """
          globalThis.marker = { tag: 'rejection' };
          globalThis.factoryRejection = 'pending';
          globalThis.factoryPromise.catch(reason => {
            globalThis.factoryRejection = reason === globalThis.marker
              ? 'marker'
              : `${reason instanceof Error ? 'Error' : typeof reason}:${reason && reason.message}`;
          });
          true;
          """,
          "promise-factory-setup.js"
      );
      return true;
    });
  }

  private static async Task<string> ReadFactoryRejectionAsync(HermesRuntimeFixture fixture)
  {
    await EventuallyAsync(fixture, "globalThis.factoryRejection !== 'pending'", value => value.AsBool());
    fixture.WaitUntilIdle();
    return fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("globalThis.factoryRejection", "promise-factory-read.js");
      return value.AsString();
    });
  }

  [Fact]
  public void CreateErrorObjectCreatesJavaScriptErrorObject()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var error = runtime.CreateErrorObject("boom");

      Assert.Equal("Error", error.Name);
      Assert.Equal("boom", error.Message);
      var stack = error.Stack;
      Assert.NotNull(stack);
      Assert.Contains("boom", stack);

      using var errorValue = error.AsValue();
      global.SetProperty("managedError", errorValue);

      using var isError = fixture.Evaluate(
          "globalThis.managedError instanceof Error",
          "javascript-error-instanceof.js"
      );
      using var message = fixture.Evaluate(
          "globalThis.managedError.message",
          "javascript-error-message.js"
      );

      Assert.True(isError.AsBool());
      Assert.Equal("boom", message.AsString());
      return true;
    });
  }

  [Fact]
  public void JavaScriptValueCanBeCheckedAndWrappedAsPromiseValue()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var promise = runtime.CreatePromise();
      using var promiseValue = promise.AsValue();

      Assert.True(promiseValue.IsPromise);

      using var wrappedPromise = promiseValue.AsPromiseValue();
      using var wrappedPromiseValue = wrappedPromise.AsValue();
      using var global = runtime.Global();
      global.SetProperty("wrappedPromise", wrappedPromiseValue);

      using var isPromise = fixture.Evaluate(
          "globalThis.wrappedPromise instanceof Promise",
          "promise-value-checked-wrap.js"
      );

      Assert.True(isPromise.AsBool());
      return true;
    });
  }

  [Fact]
  public void NonPromiseValueCannotBeWrappedAsPromiseValue()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var notPromise = runtime.CreateString("not a promise");

      Assert.False(notPromise.IsPromise);
      Assert.Throws<InvalidOperationException>(() => notPromise.AsPromiseValue());
      return true;
    });
  }

  private static async Task EventuallyAsync(
      HermesRuntimeFixture fixture,
      string expression,
      Func<JavaScriptValue, bool> predicate
  )
  {
    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
    while (DateTime.UtcNow < deadline)
    {
      fixture.WaitUntilIdle();
      var matched = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate(expression, "promise-eventually.js");
        return predicate(value);
      });
      if (matched)
      {
        return;
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.Fail($"Timed out waiting for JavaScript expression to match: {expression}");
  }

  private static async Task EventuallyCounterAsync(
      HermesRuntimeFixture fixture,
      Func<NativeTestHost.Counters, bool> predicate
  )
  {
    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
    while (DateTime.UtcNow < deadline)
    {
      fixture.WaitUntilIdle();
      if (predicate(fixture.Counters))
      {
        return;
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.Fail("Timed out waiting for native testhost counters to match.");
  }
}
