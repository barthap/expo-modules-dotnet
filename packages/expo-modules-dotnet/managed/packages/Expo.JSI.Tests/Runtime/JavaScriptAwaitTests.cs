using Expo.JSI.Internal;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

[Collection("JavaScriptArrayBuffer")]
public sealed class JavaScriptAwaitTests
{
  private const string Released = "The JavaScript runtime released the thenable callbacks before the thenable settled.";

  private static readonly Func<JavaScriptRuntime, JavaScriptValueRef, double> ReadNumber =
      static (_, value) => value.IsDouble ? value.AsDouble() : 1;

  private static Task<T> Wait<T>(Task<T> task) =>
      task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

  [Fact]
  public async Task APromiseFulfils()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var ranWithAccess = false;

    var task = fixture.Runtime.Execute(runtime =>
    {
      using var promise = fixture.Evaluate("Promise.resolve(42)", "await-fulfil.js");
      return runtime.AwaitAsync(promise, (js, value) =>
      {
        ranWithAccess = js.HasExclusiveRuntimeAccess;
        return value.AsDouble();
      });
    });

    Assert.Equal(42, await Wait(task));
    Assert.True(ranWithAccess);
  }

  [Fact]
  public async Task ARejectionWithAnErrorKeepsMessageCodeAndStack()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var task = Await(
        fixture,
        "(() => { const e = new Error('nope'); e.code = 'E_NOPE'; return Promise.reject(e); })()");

    var error = await Assert.ThrowsAsync<JavaScriptException>(() => Wait(task));
    Assert.Equal("nope", error.Message);
    Assert.Equal("E_NOPE", error.Code);
    Assert.NotNull(error.JavaScriptStack);
    Assert.Contains("nope", error.JavaScriptStack);
  }

  [Theory]
  [InlineData("Promise.reject('plain')", "plain")]
  [InlineData("Promise.reject(7)", "7")]
  public async Task ARejectionWithAPrimitiveUsesItsStringForm(string source, string message)
  {
    using var fixture = HermesRuntimeFixture.Create();

    var error = await Assert.ThrowsAsync<JavaScriptException>(() => Wait(Await(fixture, source)));

    Assert.Equal(message, error.Message);
    Assert.Null(error.Code);
    Assert.Null(error.JavaScriptStack);
  }

  [Fact]
  public async Task ARejectionThatCannotBeReadNormally()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var first = await Assert.ThrowsAsync<JavaScriptException>(
        () => Wait(Await(fixture, "Promise.reject(Object.create(null))")));
    var second = await Assert.ThrowsAsync<JavaScriptException>(
        () => Wait(Await(fixture, "Promise.reject({ get message() { throw new Error('x'); }, code: 'E_X' })")));

    Assert.Equal(JavaScriptRejection.UnconvertibleReason, first.Message);
    Assert.Equal("The JavaScript promise was rejected with a value that cannot be converted to a string.", first.Message);
    Assert.Equal("E_X", second.Code);
    Assert.Equal("[object Object]", second.Message);
  }

  // An empty message counts as absent, as in JSError::setValue: the string form of the reason.
  [Fact]
  public async Task AnEmptyMessageFallsBackToTheStringForm()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var error = await Assert.ThrowsAsync<JavaScriptException>(
        () => Wait(Await(fixture, "Promise.reject(new Error(''))")));

    Assert.Equal("Error", error.Message);
  }

  [Fact]
  public async Task AThrowingOnFulfilledFaultsTheTask()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var thrown = new FormatException("bad");

    var task = fixture.Runtime.Execute(runtime =>
    {
      using var promise = fixture.Evaluate("Promise.resolve(1)", "await-throwing.js");
      return runtime.AwaitAsync<double>(promise, (_, _) => throw thrown);
    });

    var error = await Assert.ThrowsAsync<FormatException>(() => Wait(task));
    Assert.Same(thrown, error);
  }

  [Fact]
  public async Task AThenableThatSettlesThreeTimesSettlesOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var count = 0;

    var task = fixture.Runtime.Execute(runtime =>
    {
      using var thenable = fixture.Evaluate(
          "({ then(resolve, reject) { resolve(1); resolve(2); reject(new Error('late')); } })",
          "await-three.js");
      return runtime.AwaitAsync(thenable, (_, value) =>
      {
        count++;
        return value.AsDouble();
      });
    });

    Assert.Equal(1, await Wait(task));
    Assert.Equal(1, count);
  }

  [Fact]
  public async Task AThenableWhoseThenThrowsAfterResolveFulfils()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var task = Await(fixture, "({ then(resolve) { resolve(3); throw new Error('after'); } })");

    Assert.Equal(3, await Wait(task));
  }

  [Fact]
  public async Task ThenIsReadOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var task = Await(
        fixture,
        "(() => { globalThis.reads = 0; return { get then() { globalThis.reads++; return (resolve) => resolve(5); } }; })()");

    Assert.Equal(5, await Wait(task));
    Assert.Equal(1, ReadReads(fixture));
  }

  [Fact]
  public async Task AThrowingThenGetterFaultsTheTask()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var error = await Assert.ThrowsAsync<JavaScriptException>(
        () => Wait(Await(fixture, "({ get then() { throw new Error('bad then'); } })")));

    Assert.Equal("bad then", error.Message);
  }

  [Theory]
  [InlineData("5", 5)]
  [InlineData("({ v: 7, a: 1 })", 7)]
  [InlineData("({ v: 9, then: 4 })", 9)]
  public void AValueThatIsNotAThenableCompletesAtOnce(string source, double expected)
  {
    using var fixture = HermesRuntimeFixture.Create();

    // onFulfilled gets the awaited value itself: an object returns its own field v.
    var task = fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "await-not-thenable.js");
      return runtime.AwaitAsync(
          value,
          static (_, v) => v.IsDouble ? v.AsDouble() : v.AsObject().GetProperty("v").AsDouble());
    });

    Assert.True(task.IsCompletedSuccessfully);
    Assert.Equal(expected, task.Result);
  }

  [Fact]
  public void ACanceledTokenGivesACanceledTaskWithoutAReadOfThen()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var source = new CancellationTokenSource();
    source.Cancel();

    var task = fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          "(() => { globalThis.reads = 0; return { get then() { globalThis.reads++; return (resolve) => resolve(5); } }; })()",
          "await-canceled.js");
      return runtime.AwaitAsync(value, ReadNumber, source.Token);
    });

    Assert.True(task.IsCanceled);
    Assert.Equal(0, ReadReads(fixture));
  }

  [Fact]
  public async Task CancellationBeforeSettlementCancelsTheTask()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var source = new CancellationTokenSource();
    var count = 0;

    var task = fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          "new Promise(r => { globalThis.settle = r; })", "await-cancel-pending.js");
      return runtime.AwaitAsync(value, (_, v) =>
      {
        count++;
        return v.AsDouble();
      }, source.Token);
    });
    Assert.False(task.IsCompleted);

    source.Cancel();
    fixture.Runtime.Execute(_ =>
    {
      fixture.Evaluate("settle(1)", "await-cancel-settle.js").Dispose();
      return true;
    });

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Wait(task));
    Assert.True(task.IsCanceled);
    Assert.Equal(0, count);
  }

  [Fact]
  public async Task RuntimeTeardownFaultsAPendingTask()
  {
    var fixture = HermesRuntimeFixture.Create();
    Task<double> task;
    try
    {
      task = Await(
          fixture,
          "(() => { globalThis.keep = new Promise(() => {}); return globalThis.keep; })()");
      Assert.False(task.IsCompleted);
    }
    finally
    {
      fixture.Dispose();
    }

    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Wait(task));
    Assert.Equal(Released, error.Message);
  }

  [Fact]
  public void AwaitWithoutRuntimeAccessThrows()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var value = fixture.Runtime.Execute(_ => fixture.Evaluate("Promise.resolve(1)", "await-no-access.js").Retain());

    try
    {
      Assert.Throws<InvalidOperationException>(() => { _ = fixture.Runtime.AwaitAsync(value, ReadNumber); });
    }
    finally
    {
      fixture.Runtime.Execute(_ =>
      {
        value.Dispose();
        return true;
      });
    }
  }

  [Fact]
  public async Task CountersReturnToTheBaseline()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = fixture.Counters.OwnedValuesTracked;

    Assert.Equal(1, await Wait(Await(fixture, "Promise.resolve(1)")));
    await Assert.ThrowsAsync<JavaScriptException>(() => Wait(Await(fixture, "Promise.reject(new Error('x'))")));
    Assert.Equal(5, await Wait(Await(fixture, "5")));

    fixture.WaitUntilIdle();
    Assert.Equal(baseline, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public async Task AThenableInsideAByteCallbackFaultsTheTask()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "await-byte-callback.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    Task<double>? thenableTask = null;
    Task<double>? numberTask = null;
    fixture.Runtime.Execute(runtime =>
    {
      using var thenable = fixture.Evaluate("Promise.resolve(1)", "await-byte-thenable.js");
      using var number = runtime.CreateNumber(5);
      buffer.WithBytes(_ =>
      {
        thenableTask = runtime.AwaitAsync(thenable, ReadNumber);
        numberTask = runtime.AwaitAsync(number, ReadNumber);
      });
      return true;
    });

    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Wait(thenableTask!));
    Assert.Equal("JavaScript cannot run while ArrayBuffer bytes are borrowed.", error.Message);
    Assert.Equal(5, await Wait(numberTask!));
    fixture.Runtime.Execute(_ =>
    {
      buffer.Dispose();
      return true;
    });
  }

  [Fact]
  public async Task TheSecondReleaseFaultsAnUnsettledAwaitOnce()
  {
    var state = new JavaScriptThenableState<int>(static (_, _) => 0);

    state.Release();
    Assert.False(state.Task.IsCompleted);
    state.Release();
    var error = await Assert.ThrowsAsync<InvalidOperationException>(() => state.Task);
    Assert.Equal(Released, error.Message);
    state.Release();
    state.Cancel(CancellationToken.None);
    Assert.True(state.Task.IsFaulted);
  }

  private static double ReadReads(HermesRuntimeFixture fixture) =>
      fixture.Runtime.Execute(_ =>
      {
        using var reads = fixture.Evaluate("globalThis.reads", "await-reads.js");
        return reads.AsDouble();
      });

  private static Task<double> Await(HermesRuntimeFixture fixture, string source) =>
      fixture.Runtime.Execute(runtime =>
      {
        using var value = fixture.Evaluate(source, "await.js");
        return runtime.AwaitAsync(value, ReadNumber);
      });
}
