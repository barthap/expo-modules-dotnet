using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Xunit;

namespace ExampleModule.Tests;

public sealed class ExampleModuleShowcaseTests
{
  [Fact]
  public async Task ExampleModuleShowcasesAsyncRecordsEventsAndCallbacks()
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExampleModule.Register
    );
    var value = await host.EvaluatePromiseAsync(
        """
        Promise.resolve().then(function () {
          var module = globalThis._expoDotnet.modules.ExampleModule;
          var eventPayload = null;
          var subscription = module.addListener(
            'status',
            function (value) { eventPayload = value; }
          );
          return Promise.resolve().then(function () {
            var add = module.add(20, 22);
            var record = module.describeUser({ name: 'Ada', age: 37 });
            var callbackResult = module.transformWithCallback(
              'JS',
              function (value) { return `callback(${value})`; }
            );
            return module.getMessageAsync().then(function (message) {
              return module.emitStatusAsync('ready').then(function () {
                return {
                  add: add,
                  asyncMessage: message,
                  recordSummary: `${record.name}:${record.age}:${record.summary}`,
                  callbackResult: callbackResult,
                  eventPayload: eventPayload
                };
              });
            });
          }).then(
            function (outcome) {
              subscription.remove();
              return outcome;
            },
            function (error) {
              subscription.remove();
              throw error;
            }
          );
        })
        """,
        TestContext.Current.CancellationToken
    );
    var outcome = host.Runtime.Execute(_ =>
    {
      using (value)
      {
        using var obj = value.AsObject();
        return ReadOutcome(obj);
      }
    });

    Assert.Equal(42, outcome.Add);
    Assert.Equal("Hello from async C#", outcome.AsyncMessage);
    Assert.Equal("Ada:37:Ada is 37", outcome.RecordSummary);
    Assert.Equal("callback(C# sent JS)", outcome.CallbackResult);
    Assert.Equal("C# event: ready", outcome.EventPayload);
  }

  private static ShowcaseOutcome ReadOutcome(JavaScriptObject obj)
  {
    using var add = obj.GetProperty("add");
    using var asyncMessage = obj.GetProperty("asyncMessage");
    using var recordSummary = obj.GetProperty("recordSummary");
    using var callbackResult = obj.GetProperty("callbackResult");
    using var eventPayload = obj.GetProperty("eventPayload");
    return new ShowcaseOutcome(
        checked((int)add.AsDouble()),
        asyncMessage.AsString(),
        recordSummary.AsString(),
        callbackResult.AsString(),
        eventPayload.AsString()
    );
  }

  [Fact]
  public void ExampleCounterSharedObjectRoundTrips()
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExampleModule.Register
    );
    var result = host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "const module = globalThis._expoDotnet.modules.ExampleModule; " +
          "const owned = new module.ExampleCounter(10); " +
          "const fromNative = module.makeCounter(5); " +
          "const echoed = module.echoCounter(fromNative); " +
          "const identity = fromNative === echoed && Object.getPrototypeOf(owned) === module.ExampleCounter.prototype; " +
          "const values = [owned.increment(2), owned.count, fromNative.increment(1), identity]; " +
          "owned.release(); fromNative.release(); " +
          "const afterRelease = (() => { try { owned.increment(1); return 'no error'; } " +
          "catch (error) { return error.message.includes('not an active shared object'); } })(); " +
          "values.concat([afterRelease]).join(':')",
          "example-counter-shared-object.js"
      );
      return value.AsString();
    });
    Assert.Equal("12:12:6:true:true", result);
  }

  [Fact]
  public async Task IncrementAndEmitAsyncSendsTheNewCount()
  {
    var result = await EvaluatePromiseAsync(
        "(function () { " +
        "const counter = module.makeCounter(5); const events = []; " +
        "counter.addListener('change', function (count) { events.push(count); }); " +
        "return counter.incrementAndEmitAsync(2).then(function (count) { " +
        "return [events.join(), count, counter.count].join(':'); }); })()"
    );
    Assert.Equal("7:7:7", result);
  }

  [Fact]
  public void ReadyIsTrue()
  {
    Assert.Equal("true", Evaluate("String(module.ready)"));
  }

  [Fact]
  public void InvertBytesChangesOnlyTheViewInPlace()
  {
    var result = Evaluate(
        "const backing = new Uint8Array([9, 0, 1, 254, 255, 9]); " +
        "module.invertBytes(backing.subarray(1, 5)); " +
        "backing.join()"
    );
    Assert.Equal("9,255,254,1,0,9", result);
  }

  [Fact]
  public void InvertBytesAcceptsAnEmptyArray()
  {
    var result = Evaluate(
        "const empty = new Uint8Array(0); " +
        "module.invertBytes(empty); " +
        "String(empty.length)"
    );
    Assert.Equal("0", result);
  }

  [Fact]
  public void JoinBytesReturnsANewArrayBuffer()
  {
    var result = Evaluate(
        "const first = new Uint8Array([1, 2]); " +
        "const joined = module.joinBytes(first, new Uint8Array([3])); " +
        "const before = new Uint8Array(joined).join(); " +
        "first[0] = 7; " +
        "[joined instanceof ArrayBuffer, before, new Uint8Array(joined).join()].join(':')"
    );
    Assert.Equal("true:1,2,3:1,2,3", result);
  }

  [Fact]
  public void JoinBytesReadsOnlyTheViews()
  {
    var result = Evaluate(
        "const backing = new Uint8Array([9, 1, 2, 9]); " +
        "new Uint8Array(module.joinBytes(backing.subarray(1, 3), new Uint8Array([3]))).join()"
    );
    Assert.Equal("1,2,3", result);
  }

  [Fact]
  public void JoinBytesAcceptsTheSameArrayTwice()
  {
    var result = Evaluate(
        "const bytes = new Uint8Array([1, 2]); " +
        "new Uint8Array(module.joinBytes(bytes, bytes)).join()"
    );
    Assert.Equal("1,2,1,2", result);
  }

  [Fact]
  public async Task DivideReturnsTheQuotient()
  {
    var result = await EvaluatePromiseAsync(
        "module.divideAsync(7, 2).then(function (quotient) { " +
        "return [module.divide(7, 2), quotient].join(':'); })"
    );
    Assert.Equal("3.5:3.5", result);
  }

  [Fact]
  public void DivideByZeroThrowsACodedError()
  {
    var result = Evaluate(
        "(() => { try { module.divide(1, 0); return 'no error'; } " +
        "catch (error) { return [error.code, error.message].join(':'); } })()"
    );
    Assert.Equal("ERR_DIVISION_BY_ZERO:Cannot divide by zero.", result);
  }

  [Fact]
  public async Task DivideAsyncByZeroRejectsWithACodedError()
  {
    var result = await EvaluatePromiseAsync(
        "module.divideAsync(1, 0).then(" +
        "function () { return 'no error'; }, " +
        "function (error) { return [error.code, error.message].join(':'); })"
    );
    Assert.Equal("ERR_DIVISION_BY_ZERO:Cannot divide by zero.", result);
  }

  // Runs `script` with `module` bound to the example module and returns its string result.
  private static string Evaluate(string script)
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExampleModule.Register
    );
    return host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "const module = globalThis._expoDotnet.modules.ExampleModule; " + script,
          "example-module.js"
      );
      return value.AsString();
    });
  }

  // As Evaluate, for an expression that gives a Promise of a string.
  private static async Task<string> EvaluatePromiseAsync(string expression)
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExampleModule.Register
    );
    var value = await host.EvaluatePromiseAsync(
        "(function () { const module = globalThis._expoDotnet.modules.ExampleModule; " +
        $"return {expression}; }})()",
        TestContext.Current.CancellationToken
    );
    return host.Runtime.Execute(_ =>
    {
      using (value)
      {
        return value.AsString();
      }
    });
  }

  private sealed record ShowcaseOutcome(
      int Add,
      string AsyncMessage,
      string RecordSummary,
      string CallbackResult,
      string EventPayload);
}
