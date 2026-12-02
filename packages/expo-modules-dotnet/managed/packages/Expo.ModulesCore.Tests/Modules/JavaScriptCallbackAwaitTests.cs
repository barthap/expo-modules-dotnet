using System.Runtime.CompilerServices;
using Expo.JSI;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

public sealed class JavaScriptCallbackAwaitTests
{
  private const string ContextDisposed = "The JavaScript runtime context has been disposed.";

  private static Task<T> Wait<T>(Task<T> task) =>
      task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

  [Fact]
  public async Task AnInlineCallReturningAValueIsAlreadyComplete()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => 4");

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync());

    Assert.True(task.IsCompletedSuccessfully);
    Assert.Equal(4, await Wait(task));
    Dispose(fixture, context);
  }

  [Fact]
  public async Task APromiseResultCompletesAtSettlement()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => new Promise(r => { globalThis.settle = r; })");

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync());
    Assert.False(task.IsCompleted);

    Run(fixture, "settle(3)");

    Assert.Equal(3, await Wait(task));
    Dispose(fixture, context);
  }

  [Fact]
  public async Task AnInlineThrowFaultsAndDoesNotThrow()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => { throw new Error('nope'); }");

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync());

    var error = await Assert.ThrowsAsync<JavaScriptException>(() => Wait(task));
    Assert.Equal("nope", error.Message);
    Dispose(fixture, context);
  }

  [Fact]
  public async Task AnOffThreadCallIsScheduled()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => 7");

    try
    {
      Assert.Equal(7, await Wait(Task.Run(() => callback.InvokeAndAwaitAsync(), TestContext.Current.CancellationToken)));

      fixture.DisableSyncExecutionForTesting();
      Assert.Equal(7, await Wait(Task.Run(() => callback.InvokeAndAwaitAsync(), TestContext.Current.CancellationToken)));
    }
    finally
    {
      fixture.SetSyncExecutionSupportedForTesting(true);
    }
    Dispose(fixture, context);
  }

  [Fact]
  public async Task AQueuedCallDroppedByTheExecutorFaults()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => { globalThis.calls++; return 1; }");
    Run(fixture, "globalThis.calls = 0");

    fixture.PauseRuntimeExecutor();
    var scheduled = Task.Run(() => callback.InvokeAndAwaitAsync(), TestContext.Current.CancellationToken);
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    fixture.DropQueuedRuntimeTask(JavaScriptTaskPriority.Immediate);
    fixture.ResumeRuntimeExecutor();

    await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Wait(scheduled));
    var calls = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("globalThis.calls", "await-calls.js");
      return value.AsDouble();
    });
    Assert.Equal(0, calls);
    Dispose(fixture, context);
  }

  [Theory]
  [InlineData("settle(3)")]
  [InlineData("fail(new Error('late'))")]
  public async Task ContextTeardownFaultsAPendingAwait(string lateScript)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, decodes) = Create(
        fixture,
        "() => new Promise((r, f) => { globalThis.settle = r; globalThis.fail = f; })");

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync());
    Assert.False(task.IsCompleted);

    Dispose(fixture, context);
    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Wait(task));
    Assert.Equal(ContextDisposed, error.Message);

    Run(fixture, lateScript);
    Assert.Equal(0, decodes.Value);
    Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => Wait(task)));
  }

  [Fact]
  public async Task ExplicitDisposeKeepsAPendingAwait()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, decodes) = Create(fixture, "() => new Promise(r => { globalThis.settle = r; })");

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync());
    Assert.False(task.IsCompleted);
    fixture.Runtime.Execute(_ =>
    {
      callback.Dispose();
      return true;
    });

    Run(fixture, "settle(3)");

    Assert.Equal(3, await Wait(task));
    Assert.Equal(1, decodes.Value);
    Dispose(fixture, context);
  }

  [Fact]
  public async Task TeardownAfterExplicitDisposeFaultsAPendingAwait()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, decodes) = Create(fixture, "() => new Promise(r => { globalThis.settle = r; })");

    var task = fixture.Runtime.Execute(_ => callback.InvokeAndAwaitAsync());
    fixture.Runtime.Execute(_ =>
    {
      callback.Dispose();
      return true;
    });
    Dispose(fixture, context);

    await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Wait(task));
    Run(fixture, "settle(3)");
    Assert.Equal(0, decodes.Value);
  }

  [Fact]
  public async Task CallingAfterTeardownReturnsAFaultedTask()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => 1");
    Dispose(fixture, context);

    var task = callback.InvokeAndAwaitAsync();

    Assert.True(task.IsFaulted);
    await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Wait(task));
  }

  [Fact]
  public async Task CallingAfterDisposeReturnsAFaultedTask()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (context, callback, _) = Create(fixture, "() => 1");
    fixture.Runtime.Execute(_ =>
    {
      callback.Dispose();
      return true;
    });

    var task = callback.InvokeAndAwaitAsync();

    Assert.True(task.IsFaulted);
    await Assert.ThrowsAsync<ObjectDisposedException>(() => Wait(task));
    Dispose(fixture, context);
  }

  private static (DotnetRuntimeContext Context, JavaScriptCallback<int> Callback, StrongBox<int> Decodes) Create(
      HermesRuntimeFixture fixture,
      string source)
  {
    var decodes = new StrongBox<int>();
    var (context, callback) = fixture.Runtime.Execute(runtime =>
    {
      var created = new DotnetRuntimeContext(runtime);
      using var value = fixture.Evaluate(source, "callback-await.js");
      using var function = value.AsFunction();
      var built = JavaScriptCallback<int>.FromFunction(created, function, (result, _, _) =>
      {
        decodes.Value++;
        return (int)result.AsDouble();
      });
      return (created, built);
    });
    return (context, callback, decodes);
  }

  private static void Run(HermesRuntimeFixture fixture, string script) =>
      fixture.Runtime.Execute(_ =>
      {
        fixture.Evaluate(script, "callback-await-run.js").Dispose();
        return true;
      });

  private static void Dispose(HermesRuntimeFixture fixture, DotnetRuntimeContext context) =>
      fixture.Runtime.Execute(_ =>
      {
        context.Dispose();
        return true;
      });
}
