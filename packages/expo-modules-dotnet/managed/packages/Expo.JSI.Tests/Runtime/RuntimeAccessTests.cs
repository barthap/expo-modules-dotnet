using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Expo.JSI.Interop;
using Expo.JSI.Internal;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// The bridge has a short path with no lock for an ABI entry inside a callback. These tests hold what
// that path must share with the locked path, and what a teardown or another thread does to a call
// that already runs.
// @ref docs/specs/runtime-and-abi.md "Runtime Access Inside A Callback Takes No Lock"
public sealed class RuntimeAccessTests
{
  private const string InvalidConnector = "Native JSI error 2: Runtime connector is invalid.";
  private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

  // Each source enters managed code through another kind of callback. The evaluation itself opens no
  // frame, so a callback site without a frame takes locks and fails here. Each result is a primitive,
  // because the release of another value outside a callback takes a lock.
  public static TheoryData<string> CallbackSources => new()
  {
    "empty()",
    "add(1, 2)",
    "readProperty({ x: 1 })",
    "nested(throws)",
    "hostObject.x",
    "hostObject.x = 1",
    "Object.keys(hostObject).length",
    // The callback runs with no other JavaScript frame of the bridge below it.
    "queueMicrotask(() => { empty(); hostObject.x; }); 0",
  };

  [Theory]
  [MemberData(nameof(CallbackSources))]
  public void EntriesInsideACallbackTakeNoLock(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var calls = 0;
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "empty", (js, _) => Count(js.CreateUndefined()));
      Install(runtime, "add", (js, arguments) => Count(js.CreateNumber(
          arguments.GetValue(0).AsDouble() + arguments.GetValue(1).AsDouble())));
      Install(runtime, "readProperty", (js, arguments) => Count(js.CreateNumber(
          arguments.GetValue(0).AsObject().GetProperty("x").AsDouble())));
      Install(runtime, "throws", (_, _) => throw new InvalidOperationException("inner"));
      Install(runtime, "nested", (js, arguments) =>
      {
        using var inner = arguments.GetValue(0).AsFunction();
        Assert.Throws<JavaScriptException>(() => inner.Call());
        // After the inner callback ended with an error, the outer one still has its access.
        return Count(js.CreateNumber(1));
      });
      InstallHostObject(
          runtime,
          (js, _, _) => Count(js.CreateNumber(1)),
          (_, _, value, _) =>
          {
            Assert.Equal(1, value.AsDouble());
            calls++;
          },
          _ =>
          {
            UseRuntime(fixture.Runtime);
            calls++;
            return ["x"];
          });
      return true;
    });
    fixture.ResetCounters();

    fixture.Evaluate(source, "runtime-access.js").Dispose();
    fixture.WaitUntilIdle();

    Assert.True(calls > 0, "no callback ran");
    Assert.Equal(0u, fixture.Counters.LockedRuntimeAccesses);

    JavaScriptValue Count(JavaScriptValue result)
    {
      calls++;
      return result;
    }
  }

  [Fact]
  public async Task EntriesInsideATaskTakeNoLock()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(UseRuntime);
    await fixture.Runtime.ScheduleAsync(
        runtime => UseRuntime(runtime),
        cancellationToken: TestContext.Current.CancellationToken);

    Assert.Equal(0u, fixture.Counters.LockedRuntimeAccesses);
  }

  // After the callback, an entry must ask the connector again. The React Native connector runs
  // synchronous work on the calling thread and does not check the thread, so this thread can call.
  [Fact]
  public void AccessEndsWithTheCallback()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    fixture.Runtime.Execute(UseRuntime);
    fixture.ResetCounters();

    // A primitive value needs no JSI call.
    fixture.Runtime.CreateUndefined().Dispose();

    Assert.Equal(1u, fixture.Counters.LockedRuntimeAccesses);
  }

  [Fact]
  public void OuterCallContinuesAfterNestedCallbacks()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var log = new List<string>();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "returns", (js, _) => js.CreateString("returned"));
      Install(runtime, "throws", (_, _) => throw new InvalidOperationException("inner"));
      InstallHostObject(
          runtime,
          (js, name, _) => name == "bad"
              ? throw new InvalidOperationException("bad property")
              : js.CreateString(name),
          (_, _, _, _) => throw new InvalidOperationException("read-only"),
          _ => ["one", "two"]);
      Install(runtime, "outer", (js, _) =>
      {
        foreach (var source in new[]
        {
          "returns()",
          "throws()",
          "hostObject.good",
          "hostObject.bad",
          "hostObject.x = 1",
          "Object.keys(hostObject).join('+')",
        })
        {
          try
          {
            using var result = Eval(js, source);
            log.Add(result.AsString());
          }
          catch (JavaScriptException error)
          {
            log.Add(error.Message.Split('\n')[0].TrimEnd());
          }
          UseRuntime(js);
        }
        return js.CreateUndefined();
      });
      Eval(runtime, "outer()").Dispose();
      return true;
    });

    Assert.Collection(
        log,
        entry => Assert.Equal("returned", entry),
        entry => Assert.EndsWith("inner", entry),
        entry => Assert.Equal("good", entry),
        entry => Assert.EndsWith("bad property", entry),
        entry => Assert.EndsWith("read-only", entry),
        entry => Assert.Equal("one+two", entry));
  }

  // One thread can be inside calls of two runtimes. Each entry must reach the runtime of its own
  // handle, not the runtime of the innermost call. The React Native connector runs synchronous work
  // on the calling thread, so both calls are on this thread.
  [Fact]
  public void CallsNestedAcrossTwoRuntimesUseTheirOwnRuntime()
  {
    using var first = HermesRuntimeFixture.CreateReactNative();
    using var second = HermesRuntimeFixture.CreateReactNative();
    var names = new List<string>();
    first.ResetCounters();
    second.ResetCounters();

    first.Runtime.Execute(outer =>
    {
      SetName(outer, "first");
      second.Runtime.Execute(inner =>
      {
        SetName(inner, "second");
        Install(inner, "nested", (_, _) =>
        {
          AddNames(inner, outer);
          // A callback of the first runtime, inside the call of the second one.
          Install(outer, "innermost", (js, _) =>
          {
            AddNames(outer, inner);
            return js.CreateUndefined();
          });
          Eval(outer, "innermost()").Dispose();
          AddNames(inner, outer);
          // The error unwinds through the call of the second runtime only.
          throw new InvalidOperationException("unwinds");
        });
        Assert.Throws<JavaScriptException>(() => Eval(inner, "nested()"));
        AddNames(inner, outer);
        return true;
      });
      AddNames(outer);
      return true;
    });

    Assert.Equal(
        ["second", "first", "first", "second", "second", "first", "second", "first", "first"],
        names);
    // Each runtime had a callback on this thread the whole time, so no entry took a lock.
    Assert.Equal(0u, first.Counters.LockedRuntimeAccesses);
    Assert.Equal(0u, second.Counters.LockedRuntimeAccesses);

    void AddNames(params JavaScriptRuntime[] runtimes)
    {
      foreach (var runtime in runtimes)
      {
        using var name = Eval(runtime, "name");
        names.Add(name.AsString());
      }
    }

    static void SetName(JavaScriptRuntime runtime, string name)
    {
      using var global = runtime.Global();
      using var value = runtime.CreateString(name);
      global.SetProperty("name", value);
    }
  }

  // A call in progress gives access only to its own thread.
  [Fact]
  public void AnotherThreadGetsNoAccessDuringACall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var error = OnAnotherThread(() => Record.Exception(() => UseRuntime(runtime)));
      Assert.IsType<InvalidOperationException>(error);
      Assert.Contains("not on the executor thread", error.Message);
      return UseRuntime(runtime);
    });
  }

  // The connector alone decides, also before the runtime state changes.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void EntriesFailInARunningCallAfterTheConnectorIsInvalid(bool onAnotherThread)
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    var javaScriptCalls = 0;
    var errors = new List<Exception?>();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "countCall", (js, _) =>
      {
        javaScriptCalls++;
        return js.CreateUndefined();
      });
      using var countCallValue = Eval(runtime, "countCall");
      using var countCall = countCallValue.AsFunction();
      using var number = runtime.CreateNumber(4);
      Install(runtime, "invalidates", (js, _) =>
      {
        UseRuntime(js);
        if (onAnotherThread)
        {
          OnAnotherThread(() =>
          {
            fixture.InvalidateRuntime();
            return true;
          });
        }
        else
        {
          fixture.InvalidateRuntime();
        }
        errors.Add(Record.Exception(() => UseRuntime(js)));
        errors.Add(Record.Exception(() => countCall.Call()));
        errors.Add(Record.Exception(() => number.AsDouble()));
        throw new InvalidOperationException("done");
      });
      Assert.Throws<JavaScriptException>(() => Eval(runtime, "invalidates()"));
      return true;
    });

    Assert.Equal(3, errors.Count);
    Assert.All(errors, error => Assert.Equal(InvalidConnector, error?.Message));
    Assert.Equal(0, javaScriptCalls);
  }

  // The Hermes connector waits for the running call while it stops, and the React Native connector
  // does not wait. The call sees the change in both cases.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void EntriesFailInARunningCallWhileAnotherThreadInvalidatesTheConnector(bool reactNative)
  {
    using var fixture = Create(reactNative);
    var invalidation = fixture.Runtime.Execute(runtime =>
    {
      var thread = StartThread(fixture.InvalidateRuntime);
      WaitUntilAccessFails(runtime);
      Assert.Equal(InvalidConnector, Record.Exception(() => UseRuntime(runtime))?.Message);
      return thread;
    });
    Assert.True(invalidation.Join(Limit));
  }

  // React Native: the teardown does not wait for the call.
  [Fact]
  public void AnotherThreadEndsAReactNativeRuntimeDuringACall()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    fixture.Runtime.Execute(runtime =>
    {
      UseRuntime(runtime);
      OnAnotherThread(() =>
      {
        fixture.EndReactNativeRuntime();
        return true;
      });
      Assert.Equal(InvalidConnector, Record.Exception(() => UseRuntime(runtime))?.Message);
      return true;
    });
  }

  // Hermes: the teardown closes the state, then waits for the call before it sweeps. The runtime is
  // still there, so the call can release a value and must not abandon it.
  [Fact]
  public void ValueIsReleasedInACallWhileThePreparationWaits()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var teardown = fixture.Runtime.Execute(runtime =>
    {
      var value = runtime.CreateObject();
      var thread = StartThread(fixture.PrepareRuntimeForInvalidation);
      WaitUntilAccessFails(runtime);
      Assert.Equal(1u, fixture.Counters.OwnedValuesTracked);
      value.Dispose();
      Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
      Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
      return thread;
    });
    Assert.True(teardown.Join(Limit));
    Assert.Equal(0u, fixture.Counters.OwnedValuesSwept);
  }

  // With an invalid connector, the bridge must not destroy a JSI value, also inside a call.
  [Fact]
  public void ValueIsAbandonedInACallAfterTheConnectorIsInvalid()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    fixture.Runtime.Execute(runtime =>
    {
      var value = runtime.CreateString("abandoned");
      fixture.InvalidateRuntime();
      value.Dispose();
      return true;
    });

    Assert.Equal(1u, fixture.Counters.OwnedValuesAbandoned);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // A call that ends its own runtime gets errors from then on, and it still returns to JavaScript.
  // The teardown took the value that the call returns, so JavaScript gets undefined.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void CallEndsItsOwnRuntime(bool reactNative)
  {
    using var fixture = Create(reactNative);
    Exception? entryError = null;
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "ends", (js, _) =>
      {
        var result = js.CreateString("early");
        if (reactNative)
        {
          fixture.EndReactNativeRuntime();
        }
        else
        {
          fixture.PrepareRuntimeForInvalidation();
        }
        entryError = Record.Exception(() => UseRuntime(js));
        return result;
      });
      // JavaScript reports the result, because no entry can read it any more.
      using var report = EvalFunction(runtime, "(() => { throw new Error('got ' + ends()); })");
      var error = Assert.Throws<JavaScriptException>(() => report.Call());
      Assert.Equal("got undefined", error.Message);
      return true;
    });

    Assert.Equal(InvalidConnector, entryError?.Message);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  // The bridge moves the result to JavaScript. A copy would leave a second reference in the handle,
  // and with an invalid connector the bridge must abandon that one, which leaks it.
  [Fact]
  public void ResultIsMovedOutOfItsHandle()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "invalidates", (js, _) =>
      {
        var result = js.CreateString("early");
        fixture.InvalidateRuntime();
        return result;
      });
      using var report = EvalFunction(
          runtime, "(() => { throw new Error('got ' + invalidates()); })");
      fixture.ResetCounters();
      var error = Assert.Throws<JavaScriptException>(() => report.Call());
      Assert.Equal("got early", error.Message);
      Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
      return true;
    });
  }

  [Fact]
  public void CallbackResultsKeepIdentityAndLeaveNoHandle()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Eval(runtime, "globalThis.kept = {}").Dispose();
      Install(runtime, "returnsKept", (js, _) => Eval(js, "kept"));
      Install(runtime, "returnsText", (js, _) => js.CreateString("text"));
      InstallHostObject(runtime, (js, _, _) => Eval(js, "kept"), null, null);
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);

    using var result = fixture.Evaluate(
        "[returnsKept() === kept, hostObject.x === kept, returnsText()].join()",
        "callback-results.js");

    Assert.Equal("true,true,text", fixture.Runtime.Execute(_ => result.AsString()));
    Assert.Equal(1u, fixture.Counters.OwnedValuesTracked);
    Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
  }

  // The release of a value works on any thread, also while a call runs in the runtime.
  [Fact]
  public void OwnedValueIsReleasedOnAnotherThreadDuringACall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var value = runtime.CreateObject();
      OnAnotherThread(() =>
      {
        value.Dispose();
        return true;
      });
      Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
      Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
      return UseRuntime(runtime);
    });
  }

  // The scheduled release cannot run before the call ends, so the next entry of the call does it.
  [Fact]
  public void QueuedReleaseRunsAtTheNextEntry()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      using var kept = runtime.CreatePromise();
      var dropped = runtime.CreatePromise();
      OnAnotherThread(() =>
      {
        dropped.Dispose();
        return true;
      });
      Assert.Equal(2u, fixture.Counters.LongLivedObjectsRemaining);
      Assert.Equal(0u, fixture.Counters.LongLivedPromisesReleased);

      UseRuntime(runtime);
      Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);
      Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);

      // The kept promise is still there, and an entry after the drain looks for nothing.
      var locked = fixture.Counters.LockedRuntimeAccesses;
      kept.AsValue().Dispose();
      Assert.Equal(locked, fixture.Counters.LockedRuntimeAccesses);
      return true;
    });

    // The scheduled release finds no entry, and the kept promise is released once.
    fixture.WaitUntilIdle();
    fixture.Runtime.Execute(UseRuntime);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(2u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  // The host can drop the task of a scheduled release. The next entry then does the release.
  [Fact]
  public void DroppedReleaseRunsAtTheNextEntry()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var promise = fixture.Runtime.Execute(runtime => runtime.CreatePromise());
    fixture.DropNextRuntimeTask(JavaScriptTaskPriority.Normal);
    promise.Dispose();
    fixture.WaitUntilIdle();
    Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);

    fixture.Runtime.Execute(UseRuntime);

    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
  }

  // A teardown ends a release that still waits for the JavaScript thread, exactly once. The Hermes
  // teardown releases it on the JavaScript thread, and the React Native one abandons it.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void TeardownEndsPendingReleases(bool reactNative)
  {
    using var fixture = Create(reactNative);
    fixture.Runtime.Execute(runtime =>
    {
      for (var index = 0; index < 3; index++)
      {
        var promise = runtime.CreatePromise();
        // The last one stays pending, because no other entry follows.
        OnAnotherThread(() =>
        {
          promise.Dispose();
          return true;
        });
      }
      Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);
      if (reactNative)
      {
        fixture.EndReactNativeRuntime();
      }
      else
      {
        fixture.PrepareRuntimeForInvalidation();
      }
      return true;
    });

    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(reactNative ? 2u : 3u, fixture.Counters.LongLivedPromisesReleased);
    Assert.Equal(reactNative ? 1u : 0u, fixture.Counters.LongLivedPromisesAbandoned);
  }

  // Pending promises must cost the other entries nothing, and a drain must look only at the
  // releases that wait.
  [Fact]
  public void ManyPendingPromisesCostOtherEntriesNothing()
  {
    const int count = 400;
    using var fixture = HermesRuntimeFixture.Create();
    var promises = fixture.Runtime.Execute(runtime =>
        Enumerable.Range(0, count).Select(_ => runtime.CreatePromise()).ToArray());
    fixture.ResetCounters();

    fixture.Runtime.Execute(UseRuntime);
    Assert.Equal((uint)count, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(0u, fixture.Counters.LockedRuntimeAccesses);
    Assert.Equal(0u, fixture.Counters.ReleaseDrainVisits);

    fixture.Runtime.Execute(runtime =>
    {
      foreach (var promise in promises)
      {
        promise.Dispose();
        UseRuntime(runtime);
      }
      return true;
    });

    fixture.WaitUntilIdle();
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal((uint)count, fixture.Counters.LongLivedPromisesReleased);
    Assert.InRange(fixture.Counters.ReleaseDrainVisits, 1u, (uint)count);
  }

  // Nothing orders the two threads, so a sanitizer sees each unprotected access of the bridge here.
  [Fact]
  public void AnotherThreadReleasesWhileACallUsesTheRuntime()
  {
    const int count = 300;
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      using var used = runtime.CreateObject();
      using var usedValue = used.AsValue();
      var releases = Enumerable.Range(0, count)
          .Select(_ => new IDisposable[] { runtime.CreatePromise(), runtime.CreateObject() })
          .ToArray();
      var worker = StartThread(() =>
      {
        foreach (var release in releases)
        {
          release[0].Dispose();
          release[1].Dispose();
        }
      });
      while (worker.IsAlive)
      {
        Assert.Equal(JavaScriptValueKind.Object, usedValue.Kind);
      }
      // This entry drains the releases that came after the last one.
      UseRuntime(runtime);
      Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
      Assert.Equal((uint)count, fixture.Counters.LongLivedPromisesReleased);
      Assert.Equal(2u, fixture.Counters.OwnedValuesTracked);
      Assert.Equal(0u, fixture.Counters.OwnedValuesAbandoned);
      return true;
    });
  }

  public static TheoryData<string> HandleReads => new(ReadEntries.Keys);

  // The entries that read an owned handle: the source of the value, and the work on it.
  private static readonly Dictionary<
      string,
      (string Source, Action<JavaScriptRuntime, JavaScriptValue, JavaScriptValue> Work)> ReadEntries =
    new()
    {
      ["kind"] = ("'text'", (_, value, _) => _ = value.Kind),
      ["string"] = ("'text'", (_, value, _) => value.AsString()),
      ["coerce"] = ("'text'", (_, value, _) => value.CoerceToString()),
      ["retain"] = ("'text'", (_, value, _) => value.Retain().Dispose()),
      ["is error"] = ("new Error('x')", (_, value, _) => Assert.True(value.IsError)),
      ["is promise"] = ("Promise.resolve()", (_, value, _) => Assert.True(value.IsPromise)),
      ["strict equals"] = ("({})", (js, value, other) => Assert.False(js.StrictEquals(value, other))),
      ["as object"] = ("({})", (_, value, _) => value.AsObject().Dispose()),
      ["as array"] = ("[1]", (_, value, _) => value.AsArray().Dispose()),
      ["as function"] = ("(() => 1)", (_, value, _) => value.AsFunction().Dispose()),
      ["get property"] = ("({ x: {} })", (_, value, _) =>
      {
        using var target = value.AsObject();
        target.GetProperty("x").Dispose();
      }
      ),
      ["set property"] = ("({})", (_, value, other) =>
      {
        using var target = value.AsObject();
        target.SetProperty("x", other);
      }
      ),
      ["property names"] = ("({ x: 1 })", (_, value, _) =>
      {
        using var target = value.AsObject();
        target.GetOwnPropertyNames();
      }
      ),
      ["call"] = ("(() => 1)", (_, value, other) =>
      {
        using var function = value.AsFunction();
        function.Call(other).Dispose();
      }
      ),
      ["call with this"] = ("(() => 1)", (_, value, other) =>
      {
        using var function = value.AsFunction();
        using var receiver = other.AsObject();
        function.CallWithThis(receiver, other).Dispose();
      }
      ),
      ["construct"] = ("(function () {})", (_, value, other) =>
      {
        using var function = value.AsFunction();
        function.CallAsConstructor(other).Dispose();
      }
      ),
      ["array"] = ("[{}]", (_, value, other) =>
      {
        using var array = value.AsArray();
        Assert.Equal(1u, array.Length);
        array.GetValue(0).Dispose();
        array.SetValue(0, other);
      }
      ),
      ["array buffer"] = ("new ArrayBuffer(8)", (_, value, _) => value.AsArrayBuffer().Dispose()),
      ["weak object"] = ("({})", (_, value, _) =>
      {
        using var target = value.AsObject();
        target.CreateWeak().Dispose();
      }
      ),
      ["settle"] = ("({})", (js, value, _) =>
      {
        using var promise = js.CreatePromise();
        promise.Resolve(value);
      }
      ),
    };

  // An entry reads a handle once. So it works with the value that it had at the read, or it says that
  // the runtime ended. It never reports a wrong type, and never uses an undefined value that
  // JavaScript did not give. The runtime ends at each read in turn, on another thread.
  // @ref docs/specs/ownership-and-scoped-refs.md "An Entry Reads An Owned Handle Once"
  [Theory]
  [MemberData(nameof(HandleReads))]
  public void AnEntryReadsAnOwnedHandleOnce(string name)
  {
    var (source, work) = ReadEntries[name];
    for (var at = 0; ; at++)
    {
      using var fixture = HermesRuntimeFixture.CreateReactNative();
      var ended = fixture.Runtime.Execute(runtime =>
      {
        using var value = Eval(runtime, $"({source})");
        using var other = Eval(runtime, "({})");
        var (error, ended) = EndAtHandleRead(fixture, at, () => work(runtime, value, other));
        if (at == 0)
        {
          // The handle was empty before the first read, so nothing could work with its value.
          Assert.True(ended, "the entry reads no value");
          Assert.IsType<InvalidOperationException>(error);
        }
        if (error is not null)
        {
          Assert.True(ended, error.ToString());
          Assert.True(
              error.Message.Contains("Runtime connector is invalid.")
                || error.Message.Contains("Runtime handle is invalid."),
              $"read {at}: {error}");
        }
        return ended;
      });
      if (!ended)
      {
        return;
      }
      Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    }
  }

  // A sanitizer sees a race here when a read of the handle is not atomic.
  [Fact]
  public void ATeardownRacesWithReadsOfAHandle()
  {
    for (var round = 0; round < 20; round++)
    {
      using var fixture = HermesRuntimeFixture.CreateReactNative();
      var teardown = fixture.Runtime.Execute(runtime =>
      {
        using var target = runtime.CreateObject();
        using var text = runtime.CreateString("text");
        target.SetProperty("x", text);
        var thread = StartThread(() => fixture.EndReactNativeRuntime());
        while (thread.IsAlive)
        {
          Check(() => target.GetProperty("x").Dispose());
          Check(() => target.SetProperty("y", text));
          Check(() => Assert.Equal("text", text.AsString()));
          Check(() => Assert.Equal(JavaScriptValueKind.String, text.Kind));
        }
        return thread;
      });
      Assert.True(teardown.Join(Limit));
      Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    }

    static void Check(Action read)
    {
      var error = Record.Exception(read);
      Assert.True(
          error is null
            || (error is InvalidOperationException
              && (error.Message.Contains("Runtime connector is invalid.")
                || error.Message.Contains("Runtime handle is invalid."))),
          error?.ToString());
    }
  }

  // A getter of the global constructor can end the runtime, which frees the value in the handle.
  // The check must hold the object before it reads the constructor.
  [Fact]
  public void InstanceCheckReadsTheObjectBeforeTheConstructor()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var ended = false;
      Install(runtime, "end", (js, _) =>
      {
        fixture.PrepareRuntimeForInvalidation();
        ended = true;
        return js.CreateUndefined();
      });
      using var error = Eval(
          runtime,
          """
          (() => {
            const RealError = Error;
            const error = new RealError('x');
            Object.defineProperty(globalThis, 'Error', {
              get() { try { end(); } catch {} return RealError; },
            });
            return error;
          })()
          """);

      Assert.True(error.IsError);
      Assert.True(ended);
      return true;
    });
  }

  // The bridge owns borrowed handles, and one can be on the stack of a call that still runs. A
  // callback that returns one gives no result, and the bridge must not delete the handle. The managed
  // wrappers cannot return one, so the callbacks here use the C ABI.
  // @ref docs/specs/runtime-and-abi.md "Callback Results Own Their Value Handle"
  [Fact]
  public unsafe void BorrowedCallbackResultsAreRejectedAndNotDeleted()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      InstallRawFunction(runtime, "returnsThis", &ReturnThis);
      InstallRawFunction(runtime, "throwsThis", &ThrowThis);
      InstallRawFunction(runtime, "returnsArgument", &ReturnArgument);
      InstallRawHostObject(runtime, "returnsBorrowed", ok: 1);
      InstallRawHostObject(runtime, "failsBorrowed", ok: 0);
      InstallRawFunction(runtime, "keepArgument", &KeepArgument);
      return true;
    });
    fixture.ResetCounters();
    var tracked = fixture.Counters.OwnedValuesTracked;

    for (var round = 0; round < 2; round++)
    {
      using var result = fixture.Evaluate(
          """
          (() => {
            const message = (f) => {
              try { return 'no error: ' + f(); } catch (e) { return e.message; }
            };
            return keepArgument({}, () => [
              () => returnsThis.call({}),
              () => throwsThis.call({}),
              () => returnsArgument({}),
              () => returnsBorrowed.x,
              () => failsBorrowed.x,
            ].map(message).join('|'));
          })()
          """,
          "borrowed-results.js");
      Assert.Equal(
          "Managed host function failed.|Managed host function failed.|"
            + "Managed host function failed.|Managed host object getter failed.|"
            + "Managed host object getter failed.|Object",
          fixture.Runtime.Execute(_ => result.AsString()));
    }
    Assert.Equal(tracked, fixture.Counters.OwnedValuesTracked);
  }

  private static HermesRuntimeFixture Create(bool reactNative) =>
      reactNative ? HermesRuntimeFixture.CreateReactNative() : HermesRuntimeFixture.Create();

  // An entry that needs runtime access and calls JSI.
  private static bool UseRuntime(JavaScriptRuntime runtime)
  {
    runtime.CreateObject().Dispose();
    return true;
  }

  private static void WaitUntilAccessFails(JavaScriptRuntime runtime) =>
    Assert.True(
        SpinWait.SpinUntil(() => Record.Exception(() => UseRuntime(runtime)) is not null, Limit),
        "the call kept its access");

  // Evaluates a script through the bridge. The evaluation of the fixture deadlocks inside a call of a
  // React Native runtime, whose Hermes thread waits for the call.
  private static JavaScriptValue Eval(JavaScriptRuntime runtime, string source)
  {
    using var global = runtime.Global();
    using var evalValue = global.GetProperty("eval");
    using var eval = evalValue.AsFunction();
    using var argument = runtime.CreateString(source);
    return eval.Call(argument);
  }

  private static JavaScriptFunction EvalFunction(JavaScriptRuntime runtime, string source)
  {
    using var value = Eval(runtime, source);
    return value.AsFunction();
  }

  private static void Install(
      JavaScriptRuntime runtime,
      string name,
      Func<JavaScriptRuntime, JavaScriptArguments, JavaScriptValue> body)
  {
    using var global = runtime.Global();
    using var function = runtime.CreateHostFunction(
        name, 0, (js, _, arguments, _) => body(js, arguments), new object());
    using var value = function.AsValue();
    global.SetProperty(name, value);
  }

  private static void InstallHostObject(
      JavaScriptRuntime runtime,
      JavaScriptHostObjectGetter get,
      JavaScriptHostObjectSetter? set,
      JavaScriptHostObjectPropertyNamesGetter? getPropertyNames)
  {
    using var global = runtime.Global();
    using var hostObject = runtime.CreateHostObject(new(get, set, getPropertyNames));
    using var value = hostObject.AsValue();
    global.SetProperty("hostObject", value);
  }

  private static Thread StartThread(Action body)
  {
    var thread = new Thread(() => body()) { IsBackground = true };
    thread.Start();
    return thread;
  }

  private static T OnAnotherThread<T>(Func<T> body)
  {
    T result = default!;
    Exception? failure = null;
    var thread = StartThread(() => failure = Record.Exception(() => { result = body(); }));
    Assert.True(thread.Join(Limit), "the other thread did not finish");
    Assert.Null(failure);
    return result;
  }

  // The read hook of the testhost has no context argument, and one test at a time uses it.
  private static int readsUntilEnd;
  private static bool endedAtRead;
  private static HermesRuntimeFixture? fixtureOfRead;

  private static unsafe (Exception? Error, bool Ended) EndAtHandleRead(
      HermesRuntimeFixture fixture, int at, Action work)
  {
    readsUntilEnd = at;
    endedAtRead = false;
    fixtureOfRead = fixture;
    NativeTestHost.SetValueReadHook(&CountHandleRead);
    try
    {
      return (Record.Exception(work), endedAtRead);
    }
    finally
    {
      NativeTestHost.SetValueReadHook(null);
      fixtureOfRead = null;
    }
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void CountHandleRead()
  {
    if (readsUntilEnd-- == 0)
    {
      var fixture = fixtureOfRead!;
      var thread = StartThread(() => fixture.EndReactNativeRuntime());
      endedAtRead = thread.Join(Limit);
    }
  }

  // The API table of the raw callbacks, and the borrowed argument of the running keepArgument call.
  private static unsafe ExpoJsiApi* rawApi;
  private static nint keptArgument;

  private static unsafe void InstallRawFunction(
      JavaScriptRuntime runtime,
      string name,
      delegate* unmanaged[Cdecl]<
        nint, nint, nint, ExpoJsiSlot*, uint, uint, ExpoJsiHostFunctionResult*, ExpoJsiHostFunctionStatus> callback)
  {
    var jsi = runtime.Context;
    rawApi = jsi.Api;
    var result = jsi.Api->CreateHostFunctionValue(
        jsi.RuntimeHandle, Encoding.UTF8.GetBytes(name), 0, null, callback, 0, &ReleaseNothing);
    Assert.True(result.IsOk);
    using var function = new JavaScriptFunction(jsi, result.Value);
    using var value = function.AsValue();
    using var global = runtime.Global();
    global.SetProperty(name, value);
  }

  private static unsafe void InstallRawHostObject(JavaScriptRuntime runtime, string name, int ok)
  {
    var jsi = runtime.Context;
    // The context carries the `ok` of the result.
    var result = jsi.Api->CreateHostObjectValue(
        jsi.RuntimeHandle, &GetKeptArgument, null, &NoPropertyNames, ok, &ReleaseNothing);
    Assert.True(result.IsOk);
    using var hostObject = new JavaScriptObject(jsi, result.Value);
    using var value = hostObject.AsValue();
    using var global = runtime.Global();
    global.SetProperty(name, value);
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static unsafe ExpoJsiHostFunctionStatus ReturnThis(
      nint context,
      nint runtime,
      nint thisValue,
      ExpoJsiSlot* slots,
      uint slotCount,
      uint argumentCount,
      ExpoJsiHostFunctionResult* result)
  {
    result->Slot = new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Value, Value = thisValue };
    return ExpoJsiHostFunctionStatus.Return;
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static unsafe ExpoJsiHostFunctionStatus ThrowThis(
      nint context,
      nint runtime,
      nint thisValue,
      ExpoJsiSlot* slots,
      uint slotCount,
      uint argumentCount,
      ExpoJsiHostFunctionResult* result)
  {
    result->Slot = new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Value, Value = thisValue };
    return ExpoJsiHostFunctionStatus.ThrowValue;
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static unsafe ExpoJsiHostFunctionStatus ReturnArgument(
      nint context,
      nint runtime,
      nint thisValue,
      ExpoJsiSlot* slots,
      uint slotCount,
      uint argumentCount,
      ExpoJsiHostFunctionResult* result)
  {
    result->Slot = slots[0];
    return ExpoJsiHostFunctionStatus.Return;
  }

  // Calls the function in its second argument while the first one is borrowed. Then it reads the
  // borrowed handle again, which fails when a callback in between deleted it.
  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static unsafe ExpoJsiHostFunctionStatus KeepArgument(
      nint context,
      nint runtime,
      nint thisValue,
      ExpoJsiSlot* slots,
      uint slotCount,
      uint argumentCount,
      ExpoJsiHostFunctionResult* result)
  {
    keptArgument = slots[0].Value;
    var messages = rawApi->CallFunction(runtime, slots[1].Value, []);
    var text = rawApi->ReadString(runtime, messages.Value);
    rawApi->ReleaseValueHandle(runtime, messages.Value);
    ExpoJsiError error;
    var kind = rawApi->GetKind(runtime, keptArgument, &error);
    result->Slot.Value = rawApi->CreateStringValue(runtime, $"{text}|{kind}").Value;
    result->Slot.Tag = ExpoJsiSlotTag.Value;
    return ExpoJsiHostFunctionStatus.Return;
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static unsafe ExpoJsiValueResult GetKeptArgument(
      nint context, nint runtime, byte* name, int nameLength) =>
    new((int)context, keptArgument, default);

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static unsafe ExpoJsiPropertyNamesResult NoPropertyNames(nint context, nint runtime) =>
      new(1, null, 0, 0, null, default);

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void ReleaseNothing(nint context)
  {
  }
}
