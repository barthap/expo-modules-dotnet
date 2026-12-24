using System.Runtime.CompilerServices;
using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// @ref docs/specs/modules-core-functions.md "Disposing A Callback Ends Its Retention"
public sealed class JavaScriptCallbackLifetimeTests
{
  private const string ContextDisposed = "The JavaScript runtime context has been disposed.";
  private const string PendingPromise =
      "() => new Promise((r, f) => { globalThis.settle = r; globalThis.fail = f; })";

  [Theory]
  [InlineData("for (let i = 0; i < 1000; i++) { m.callAndDispose(() => i); } globalThis.done = 1000;")]
  [InlineData(
      "Promise.all(Array.from({ length: 1000 }, (_, i) => m.callAndDisposeAsync(async () => i)))" +
      ".then(all => { globalThis.done = all.length; }, e => { globalThis.done = -1; });")]
  public async Task DisposingTheCallbackInEachCallKeepsTheRetainedCount(string script)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = fixture.Runtime.Execute(runtime =>
    {
      var created = new DotnetRuntimeContext(runtime);
      using var modules = created.ModuleRegistry.GetOrCreateDotnetModulesObject();
      ExpoModulesProvider_Expo_ModulesCore_Tests.Register(created, modules);
      return created;
    });
    var baseline = context.RetainedCallbackCount;

    Run(fixture, "globalThis.m = globalThis._expoDotnet.modules.GeneratedCallbacks; globalThis.done = 0;" + script);
    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
    while (ReadNumber(fixture, "done") == 0 && DateTime.UtcNow < deadline)
    {
      await Task.Delay(5, TestContext.Current.CancellationToken);
    }

    Assert.Equal(1000, ReadNumber(fixture, "done"));
    Assert.Equal(baseline, context.RetainedCallbackCount);
    Teardown(fixture, context);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task DisposeDuringACallKeepsTheFunctionUntilTheCallReturns(bool awaits)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    var baseline = Tracked(fixture);
    uint trackedBeforeDispose = 0;
    uint trackedAfterDispose = 0;
    JavaScriptCallback<ValueTuple, int> callback = null!;
    callback = CreateCallback(fixture, context, "() => 5", encode: () =>
    {
      trackedBeforeDispose = fixture.Counters.OwnedValuesTracked;
      DisposeOnAnotherThread(callback);
      trackedAfterDispose = fixture.Counters.OwnedValuesTracked;
    });

    var task = awaits ? callback.InvokeAndAwaitAsync(default) : callback.InvokeAsync(default, TestContext.Current.CancellationToken);

    Assert.Equal(5, await Wait(task));
    Assert.Equal(trackedBeforeDispose, trackedAfterDispose);
    Assert.Equal(baseline, Tracked(fixture));
    Assert.Equal(0, context.RetainedCallbackCount);
    Teardown(fixture, context);
  }

  [Fact]
  public async Task TeardownFaultsAnAwaitThatStartedAfterDisposeInTheSameCall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    JavaScriptCallback<ValueTuple, int> callback = null!;
    callback = CreateCallback(fixture, context, PendingPromise, encode: () => DisposeOnAnotherThread(callback));

    var task = callback.InvokeAndAwaitAsync(default);
    fixture.WaitUntilIdle();
    Teardown(fixture, context);

    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Wait(task));
    Assert.Equal(ContextDisposed, error.Message);
  }

  [Fact]
  public async Task TeardownDuringACallKeepsTheFunctionUntilTheCallReturns()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = Tracked(fixture);
    var context = CreateContext(fixture);
    var callback = CreateCallback(fixture, context, "() => 5", encode: () => DisposeOnAnotherThread(context));

    var task = callback.InvokeAsync(default, TestContext.Current.CancellationToken);

    Assert.Equal(5, await Wait(task));
    Assert.Equal(baseline, Tracked(fixture));
  }

  // The teardown is over when the await starts, so the start of the await must detect it.
  [Fact]
  public async Task TeardownDuringACallFaultsTheAwaitThatStartsAfterIt()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = Tracked(fixture);
    var context = CreateContext(fixture);
    var callback = CreateCallback(fixture, context, PendingPromise, encode: () => DisposeOnAnotherThread(context));

    var task = callback.InvokeAndAwaitAsync(default);

    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Wait(task));
    Assert.Equal(ContextDisposed, error.Message);
    Assert.Equal(baseline, Tracked(fixture));
  }

  [Fact]
  public void AFunctionThatDisposesItsOwnCallbackCompletesTheCall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    var baseline = Tracked(fixture);
    uint trackedInside = 0;
    JavaScriptCallback<ValueTuple, int> callback = null!;
    using var dispose = fixture.Runtime.Execute(runtime =>
    {
      var host = runtime.CreateHostFunction("disposeCallback", 0, (js, _, _, _) =>
      {
        var before = fixture.Counters.OwnedValuesTracked;
        callback.Dispose();
        trackedInside = before - fixture.Counters.OwnedValuesTracked;
        return js.CreateUndefined();
      }, new object());
      using var setter = fixture.Evaluate("(f) => { globalThis.disposeCallback = f; }", "callback-lifetime-set.js");
      using var setterFunction = setter.AsFunction();
      setterFunction.Call(host).Dispose();
      return host;
    });
    callback = CreateCallback(fixture, context, "() => { disposeCallback(); return 5; }");

    Assert.Equal(5, fixture.Runtime.Execute(_ => callback.Invoke(default)));

    Assert.Equal(0u, trackedInside);
    Assert.Equal(0, context.RetainedCallbackCount);
    // The host function handle that this test holds is the one above the baseline.
    Assert.Equal(baseline + 1, Tracked(fixture));
    Teardown(fixture, context);
  }

  // When the disposed check and the registration of the call are two steps, native code gets a null
  // or a freed function handle here.
  [Fact]
  public async Task DisposeRacesAQueuedOrRunningCall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    var baseline = Tracked(fixture);
    var completed = 0;
    var disposed = 0;

    for (var round = 0; round < 4000; round++)
    {
      var callback = CreateCallback(fixture, context, "() => 5");
      var task = callback.InvokeAndAwaitAsync(default);
      Thread.SpinWait(round % 200);
      callback.Dispose();

      try
      {
        Assert.Equal(5, await Wait(task));
        completed++;
      }
      catch (ObjectDisposedException error)
      {
        // The callback refuses the call. An error from the function means that the call began and then
        // found its function released.
        Assert.StartsWith(typeof(JavaScriptCallback<,>).FullName!, error.ObjectName);
        disposed++;
      }
    }

    Assert.Equal(4000, completed + disposed);
    Assert.Equal(0, context.RetainedCallbackCount);
    Assert.Equal(baseline, Tracked(fixture));
    Teardown(fixture, context);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task DisposeStopsAQueuedCallAndRemovesTheEntryAtOnce(bool awaits)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    var baseline = Tracked(fixture);
    Run(fixture, "globalThis.calls = 0;");
    var callback = CreateCallback(fixture, context, "() => ++globalThis.calls");

    int countAfterDispose;
    Task<int> task;
    fixture.PauseRuntimeExecutor();
    try
    {
      task = awaits ? callback.InvokeAndAwaitAsync(default) : callback.InvokeAsync(default, TestContext.Current.CancellationToken);
      fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      callback.Dispose();
      countAfterDispose = context.RetainedCallbackCount;
    }
    finally
    {
      fixture.ResumeRuntimeExecutor();
    }

    await Assert.ThrowsAsync<ObjectDisposedException>(() => Wait(task));
    Assert.Equal(0, ReadNumber(fixture, "calls"));
    Assert.Equal(0, countAfterDispose);
    Assert.Equal(baseline, Tracked(fixture));
    Teardown(fixture, context);
  }

  [Theory]
  [InlineData("settle(3)")]
  [InlineData("fail(new Error('late'))")]
  [InlineData("globalThis.settle = globalThis.fail = undefined;")]
  public async Task ADisposedCallbackStaysInTheContextUntilItsAwaitEnds(string end)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    var callback = CreateCallback(fixture, context, PendingPromise);
    var beforeCall = Tracked(fixture);

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync(default));
    callback.Dispose();

    Assert.Equal(1, context.RetainedCallbackCount);
    // The entry stays for teardown, but the function and everything it captures does not.
    Assert.Equal(beforeCall - 1, Tracked(fixture));

    Run(fixture, end);
    fixture.CollectGarbageForTesting();
    var error = await Record.ExceptionAsync(() => Wait(task));

    Assert.Equal(0, context.RetainedCallbackCount);
    if (end.StartsWith("settle", StringComparison.Ordinal))
    {
      Assert.Null(error);
      Assert.Equal(3, await task);
    }
    else
    {
      Assert.IsType(
          end.StartsWith("fail", StringComparison.Ordinal)
              ? typeof(JavaScriptException)
              : typeof(InvalidOperationException),
          error);
    }
    Teardown(fixture, context);
  }

  // The await must end before the author's task completes. In the other order the entry can still be
  // in the context when the continuation disposes the callback.
  [Fact]
  public async Task DisposeInTheContinuationOfAnAwaitRemovesTheEntryAtOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);

    for (var round = 0; round < 500; round++)
    {
      var callback = CreateCallback(fixture, context, "() => Promise.resolve(5)");
      Assert.Equal(5, await Wait(callback.InvokeAndAwaitAsync(default)));
      callback.Dispose();
      Assert.Equal(0, context.RetainedCallbackCount);
    }
    Teardown(fixture, context);
  }

  public enum Failure
  {
    Encoder,
    Function,
    ThenGetter,
    Decoder,
  }

  [Theory]
  [InlineData(Failure.Encoder)]
  [InlineData(Failure.Function)]
  [InlineData(Failure.ThenGetter)]
  [InlineData(Failure.Decoder)]
  public async Task DisposeAfterAFailedCallRemovesTheEntry(Failure failure)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    var baseline = Tracked(fixture);
    var source = failure switch
    {
      Failure.Function => "() => { throw new Error('nope'); }",
      Failure.ThenGetter => "() => ({ get then() { throw new Error('nope'); } })",
      _ => "() => 5",
    };
    var callback = CreateCallback(
        fixture,
        context,
        source,
        encode: failure == Failure.Encoder ? static () => throw new FormatException("encode") : null,
        decode: failure == Failure.Decoder ? static _ => throw new FormatException("decode") : null);

    Assert.NotNull(Record.Exception(() => fixture.Runtime.Execute(_ => callback.Invoke(default))));
    Assert.NotNull(await Record.ExceptionAsync(() => Wait(callback.InvokeAsync(default, TestContext.Current.CancellationToken))));
    Assert.NotNull(await Record.ExceptionAsync(() => Wait(callback.InvokeAndAwaitAsync(default))));
    Assert.NotNull(await Record.ExceptionAsync(
        () => Wait(fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync(default)))));
    Assert.Equal(1, context.RetainedCallbackCount);
    callback.Dispose();

    Assert.Equal(0, context.RetainedCallbackCount);
    Assert.Equal(baseline, Tracked(fixture));
    Teardown(fixture, context);
  }

  [Fact]
  public void ATornDownContextKeepsNoStorageForRetainedCallbacks()
  {
    using var fixture = HermesRuntimeFixture.Create();
    // The first context pays for one-time allocations.
    Teardown(fixture, RetainMany(fixture, 100));

    var before = GC.GetTotalMemory(forceFullCollection: true);
    var context = RetainMany(fixture, 100_000);
    Teardown(fixture, context);
    var growth = GC.GetTotalMemory(forceFullCollection: true) - before;

    // 100,000 references alone take 800,000 bytes.
    Assert.InRange(growth, long.MinValue, 200_000);
    GC.KeepAlive(context);
  }

  [Fact]
  public void ATornDownContextRefusesACallbackAndReleasesItsFunction()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    Teardown(fixture, context);
    var baseline = Tracked(fixture);

    Assert.Throws<ObjectDisposedException>(() => CreateCallback(fixture, context, "() => 5"));

    Assert.Equal(0, context.RetainedCallbackCount);
    Assert.Equal(baseline, Tracked(fixture));
  }

  // This test looks for crashes, lost tasks and double releases. It is not a proof: an incorrect
  // order can pass by chance.
  [Fact]
  public async Task TeardownRacesCallsAndDisposes()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = Tracked(fixture);
    var completed = 0;

    for (var round = 0; round < 300; round++)
    {
      var context = CreateContext(fixture);
      var callbacks = Enumerable.Range(0, 8)
          .Select(index => CreateCallback(
              fixture,
              context,
              index % 2 == 0 ? "() => 5" : "() => (globalThis.kept ??= new Promise(() => {}))"))
          .ToArray();
      using var start = new Barrier(3);

      var teardown = Task.Run(() =>
      {
        start.SignalAndWait();
        Thread.SpinWait(round * 7 % 1000);
        if (round % 2 == 0)
        {
          Teardown(fixture, context);
        }
        else
        {
          context.Dispose();
        }
      }, TestContext.Current.CancellationToken);
      var workers = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
      {
        start.SignalAndWait();
        var tasks = callbacks.Select(callback => callback.InvokeAndAwaitAsync(default)).ToList();
        // Time for some of the calls to start before their callback is disposed.
        Thread.SpinWait(round * 11 % 700);
        foreach (var callback in callbacks)
        {
          callback.Dispose();
        }
        return tasks;
      }, TestContext.Current.CancellationToken)).ToArray();

      await teardown.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
      foreach (var worker in workers)
      {
        foreach (var task in await Wait(worker))
        {
          var error = await Record.ExceptionAsync(() => Wait(task));
          Assert.True(
              error is null or ObjectDisposedException or InvalidOperationException { Message: ContextDisposed },
              error?.ToString());
          // As in the race above: a call that began must not find its function released.
          Assert.NotEqual(typeof(JavaScriptFunction).FullName, (error as ObjectDisposedException)?.ObjectName);
          completed += error is null ? 1 : 0;
        }
      }
      Assert.Equal(0, context.RetainedCallbackCount);
    }

    Run(fixture, "globalThis.kept = undefined;");
    fixture.CollectGarbageForTesting();
    Assert.Equal(baseline, Tracked(fixture));
    // Without a completed call this test would not race teardown with a running call at all.
    Assert.True(completed > 0, "No call returned a result.");
  }

  private static Task<T> Wait<T>(Task<T> task) =>
      task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

  private static void DisposeOnAnotherThread(IDisposable disposable) =>
      Assert.True(Task.Run(disposable.Dispose).Wait(TimeSpan.FromSeconds(10)), "Dispose did not return.");

  private static uint Tracked(HermesRuntimeFixture fixture)
  {
    fixture.WaitUntilIdle();
    return fixture.Counters.OwnedValuesTracked;
  }

  private static DotnetRuntimeContext CreateContext(HermesRuntimeFixture fixture) =>
      fixture.Runtime.Execute(runtime => new DotnetRuntimeContext(runtime));

  private static JavaScriptCallback<ValueTuple, int> CreateCallback(
      HermesRuntimeFixture fixture,
      DotnetRuntimeContext context,
      string source,
      Action? encode = null,
      Func<double, int>? decode = null) =>
      fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate(source, "callback-lifetime.js");
        using var function = value.AsFunction();
        return JavaScriptCallback<ValueTuple, int>.FromFunction(
            context,
            function,
            (_, _, _) =>
            {
              encode?.Invoke();
              return [];
            },
            (result, _, _) => decode is null ? (int)result.AsDouble() : decode(result.AsDouble()));
      });

  // Not inlined, so no local of this method keeps a callback alive in the caller.
  [MethodImpl(MethodImplOptions.NoInlining)]
  private static DotnetRuntimeContext RetainMany(HermesRuntimeFixture fixture, int count)
  {
    var context = CreateContext(fixture);
    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("() => 5", "callback-lifetime-many.js");
      using var function = value.AsFunction();
      for (var index = 0; index < count; index++)
      {
        JavaScriptCallback<int>.FromFunction(context, function, static (result, _, _) => (int)result.AsDouble());
      }
      return true;
    });
    Assert.Equal(count, context.RetainedCallbackCount);
    return context;
  }

  private static void Run(HermesRuntimeFixture fixture, string script) =>
      fixture.Runtime.Execute(_ =>
      {
        fixture.Evaluate(script, "callback-lifetime-run.js").Dispose();
        return true;
      });

  private static double ReadNumber(HermesRuntimeFixture fixture, string name) =>
      fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate($"globalThis.{name}", "callback-lifetime-read.js");
        return value.AsDouble();
      });

  private static void Teardown(HermesRuntimeFixture fixture, DotnetRuntimeContext context) =>
      fixture.Runtime.Execute(_ =>
      {
        context.Dispose();
        return true;
      });
}
