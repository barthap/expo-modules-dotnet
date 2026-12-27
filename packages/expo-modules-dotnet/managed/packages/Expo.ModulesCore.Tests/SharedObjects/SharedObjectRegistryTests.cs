using System.Runtime.CompilerServices;
using Expo.JSI;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.SharedObjects;

public sealed class SharedObjectRegistryTests
{
  [Fact]
  public void ContextDisposeContinuesAfterAPlainFailureAndRunsEachCleanupOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var context = new DotnetRuntimeContext(runtime);
      var registry = context.SharedObjects;
      using var registration = SharedObjectClassRegistration.Create(registry, typeof(ClassSharedObject));
      var shared = new ClassSharedObject();
      using var value = registry.GetOrCreateJavaScriptObject(shared, registration);
      var trackers = new[] { new FailingCleanupTracker(), new FailingCleanupTracker(), new FailingCleanupTracker() };
      foreach (var tracker in trackers)
      {
        context.RegisterRetainedCallback(tracker);
      }

      var thrown = Assert.Throws<AggregateException>(context.Dispose);

      Assert.Equal(3, thrown.InnerExceptions.Count);
      Assert.All(trackers, tracker => Assert.Equal(1, tracker.DisposeCount));
      registry.Dispose();
      Assert.Equal(1, shared.ReleaseCount);
      return true;
    });
  }

  [Fact]
  public async Task SecondDisposeReturnsOnlyAfterTheCleanup()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var enteredCleanup = new ManualResetEventSlim();
    using var allowCleanupToFinish = new ManualResetEventSlim();
    var context = fixture.Runtime.Execute(runtime =>
    {
      var created = new DotnetRuntimeContext(runtime);
      created.RegisterRetainedCallback(new BlockingCleanupTracker(enteredCleanup, allowCleanupToFinish));
      return created;
    });
    var first = Task.Run(
        () => fixture.Runtime.Execute(_ =>
        {
          context.Dispose();
          return true;
        }),
        TestContext.Current.CancellationToken
    );
    enteredCleanup.Wait(TestContext.Current.CancellationToken);

    var second = Task.Run(context.Dispose, TestContext.Current.CancellationToken);
    var returnedEarly = await Task.WhenAny(second, Task.Delay(200, TestContext.Current.CancellationToken)) == second;
    allowCleanupToFinish.Set();
    await first;
    await second;

    Assert.False(returnedEarly);
  }

  [Fact]
  public async Task ConcurrentDisposeWaitsForTerminalState()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var enteredCleanup = new ManualResetEventSlim();
    using var allowCleanupToFinish = new ManualResetEventSlim();
    var context = fixture.Runtime.Execute(runtime =>
    {
      var created = new DotnetRuntimeContext(runtime);
      created.RegisterRetainedCallback(new BlockingCleanupTracker(enteredCleanup, allowCleanupToFinish));
      return created;
    });
    Task? second = null;
    var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var secondReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var first = Task.Run(
        () => fixture.Runtime.Execute(_ =>
        {
          context.Dispose();
          return true;
        }),
        TestContext.Current.CancellationToken
    );
    var failures = new List<Exception>();
    try
    {
      enteredCleanup.Wait(TestContext.Current.CancellationToken);
      second = Task.Run(
          () =>
          {
            secondEntered.SetResult();
            context.Dispose();
            secondReturned.SetResult();
          },
          TestContext.Current.CancellationToken
      );
      await secondEntered.Task.WaitAsync(TestContext.Current.CancellationToken);
      Assert.Throws<ObjectDisposedException>(() => _ = context.SharedObjects);
      Assert.False(secondReturned.Task.IsCompleted);
    }
    catch (Exception exception)
    {
      failures.Add(exception);
    }
    finally
    {
      allowCleanupToFinish.Set();
      try { await first; } catch (Exception exception) { failures.Add(exception); }
      if (second is not null)
      {
        try { await second; } catch (Exception exception) { failures.Add(exception); }
      }
    }

    if (failures.Count == 1)
    {
      System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
    }
    if (failures.Count > 1)
    {
      throw new AggregateException(failures);
    }
    Assert.Throws<ObjectDisposedException>(() => _ = context.SharedObjects);
  }

  [Fact]
  public void ARetainedReleaseFunctionDoesNotKeepTheRegistryAlive()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var registry = CreateRegistryWithARetainedReleaseFunction(fixture);

    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();

    Assert.False(registry.IsAlive);
    fixture.Runtime.Execute(_ =>
    {
      using var kind = fixture.Evaluate("typeof globalThis.__retainedRelease", "retained-release-function.js");
      Assert.Equal("function", kind.AsString());
      return true;
    });
  }

  [MethodImpl(MethodImplOptions.NoInlining)]
  private static WeakReference CreateRegistryWithARetainedReleaseFunction(HermesRuntimeFixture fixture)
  {
    WeakReference? result = null;
    fixture.Runtime.Execute(runtime =>
    {
      result = RetainReleaseFunctionOfARegistry(runtime);
      return true;
    });
    return result!;
  }

  [MethodImpl(MethodImplOptions.NoInlining)]
  private static WeakReference RetainReleaseFunctionOfARegistry(JavaScriptRuntime runtime)
  {
    var registry = new SharedObjectRegistry(runtime);
    var registration = SharedObjectClassRegistration.Create(registry, typeof(ClassSharedObject));
    using (var value = registry.GetOrCreateJavaScriptObject(new ClassSharedObject(), registration))
    using (var global = runtime.Global())
    using (var release = value.GetProperty("release"))
    {
      global.SetProperty("__retainedRelease", release);
    }
    registration.Dispose();
    registry.Dispose();
    return new WeakReference(registry);
  }

  [Fact]
  public void RegistryDisposeAfterPreparedInvalidationReleasesTheInstanceOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    SharedObjectRegistry? registry = null;
    ClassSharedObject? instance = null;

    fixture.Runtime.Execute(runtime =>
    {
      registry = new SharedObjectRegistry(runtime);
      using var registration = SharedObjectClassRegistration.Create(registry, typeof(ClassSharedObject));
      instance = new ClassSharedObject();
      using var value = registry.GetOrCreateJavaScriptObject(instance, registration);
      return true;
    });

    var before = fixture.Counters;
    fixture.PrepareRuntimeForInvalidation();
    registry!.Dispose();
    Assert.Equal(1, instance!.ReleaseCount);
    fixture.InvalidateRuntimeForTesting();

    Assert.Equal(1, instance.ReleaseCount);
    Assert.Equal(0, registry.Count);
    Assert.Equal(before.LongLivedWeakObjectsReleased + 1u, fixture.Counters.LongLivedWeakObjectsReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  private sealed class ClassSharedObject : SharedObject
  {
    public int ReleaseCount { get; private set; }

    protected override void OnRelease() => ReleaseCount++;
  }

  private sealed class FailingCleanupTracker : IDisposable
  {
    public int DisposeCount { get; private set; }

    public void Dispose()
    {
      DisposeCount++;
      throw new InvalidOperationException("cleanup failure");
    }
  }

  private sealed class BlockingCleanupTracker(
      ManualResetEventSlim enteredCleanup,
      ManualResetEventSlim allowCleanupToFinish) : IDisposable
  {
    public void Dispose()
    {
      enteredCleanup.Set();
      allowCleanupToFinish.Wait();
    }
  }
}
