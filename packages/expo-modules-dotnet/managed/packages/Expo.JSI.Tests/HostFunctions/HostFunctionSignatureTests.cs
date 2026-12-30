using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.HostFunctions;

// A host function with a signature gets plain arguments without native calls and returns plain
// results without a handle. JavaScript must see no difference from a function without a signature.
// @ref docs/specs/host-functions-and-errors.md "One Host Function Entry With An Optional Signature"
public sealed class HostFunctionSignatureTests
{
  private const JavaScriptSlotKind Nullish =
      JavaScriptSlotKind.AcceptsUndefined | JavaScriptSlotKind.AcceptsNull;

  private static readonly JavaScriptSlotKind[] EachKind =
  [
    JavaScriptSlotKind.Bool, JavaScriptSlotKind.Number, JavaScriptSlotKind.String, JavaScriptSlotKind.Value,
  ];

  // Each kind with each combination of the flags gets each JavaScript value. The readers must give
  // the text that they give without a signature, which includes the errors for a wrong type.
  [Fact]
  public void EachReaderGivesTheSameResultForEachDeclaredKind()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var calls = 0;
    fixture.Runtime.Execute(runtime =>
    {
      const string values =
          "[undefined, null, true, false, 0, -0, 1.5, NaN, -Infinity, 2 ** 63, '', 'a', 'zażółć 😀', "
          + "'a\\0b', 'long '.repeat(20), {}, [1], () => 1, Symbol('x'), 5n]";
      Install(runtime, "expected", null, (_, arguments) => JavaScriptResult.FromString(Describe(arguments, 0)));
      foreach (var kind in EachKind)
      {
        foreach (var flags in new[] { default, JavaScriptSlotKind.AcceptsUndefined, JavaScriptSlotKind.AcceptsNull, Nullish })
        {
          calls++;
          Install(runtime, "actual", [kind | flags], (_, arguments) => JavaScriptResult.FromString(Describe(arguments, 0)));
          using var result = fixture.Evaluate(
              $"{values}.map(v => [expected(v), actual(v)]).filter(([e, a]) => e !== a).map(p => p.join(' <> ')).join('\\n')",
              "signature-readers.js");
          Assert.Equal(string.Empty, result.AsString());
        }
      }
      return true;
    });
    Assert.Equal(16, calls);
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The first argument that is not of its kind must not change how the others arrive.
  [Theory]
  [InlineData(8)]
  [InlineData(9)]
  [InlineData(40)]
  public void EachParameterCountKeepsItsArguments(int count)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var signature = Enumerable.Range(0, count).Select(index => EachKind[index % 4]).ToArray();
      Install(runtime, "join", signature, (_, arguments) =>
      {
        Assert.Equal((uint)count, arguments.Count);
        var texts = new List<string>();
        for (uint index = 0; index < count; index++)
        {
          texts.Add((index % 4) switch
          {
            0 => arguments.GetBool(index) ? "true" : "false",
            1 => arguments.GetDouble(index).ToString(System.Globalization.CultureInfo.InvariantCulture),
            2 => arguments.GetString(index),
            _ => arguments.GetValue(index).CoerceToString(),
          });
        }
        return JavaScriptResult.FromString(string.Join(',', texts));
      });
      using var result = fixture.Evaluate(
          $$"""
          const values = Array.from({ length: {{count}} }, (_, i) =>
            [i % 8 === 0, i, i % 8 === 2 ? 's' + i : 'a text that needs its own memory ' + i, { toString: () => 'o' + i }][i % 4]);
          join(...values) === values.map(String).join(',')
          """,
          "signature-count.js");
      Assert.True(result.AsBool());
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The bridge does not check the count. The callback sees the passed count, and it cannot read an
  // argument that the signature does not declare.
  [Theory]
  [InlineData("count()", 0, 0)]
  [InlineData("count('a')", 1, 1)]
  [InlineData("count('a', 1)", 2, 2)]
  [InlineData("count('a', 1, {}, 'd')", 4, 2)]
  [InlineData("count(...Array(1000).fill('x'))", 1000, 2)]
  public void CountIsWhatJavaScriptPassed(string call, int passed, int readable)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "count", [JavaScriptSlotKind.String, JavaScriptSlotKind.Value], (_, arguments) =>
      {
        Assert.Equal((uint)passed, arguments.Count);
        for (uint index = 0; index < 4; index++)
        {
          string? error = null;
          try
          {
            Assert.NotEqual(JavaScriptValueKind.Undefined, arguments.GetValue(index).Kind);
          }
          catch (InvalidOperationException exception)
          {
            error = exception.Message;
          }
          Assert.Equal(index < readable ? null : "Native JSI error 36: Argument index is out of range.", error);
        }
        return JavaScriptResult.FromBool(true);
      });
      using var result = fixture.Evaluate(call, "signature-passed.js");
      Assert.True(result.AsBool());
      return true;
    });
  }

  // A plain argument has no handle until the callback asks for a value, which can then outlive the
  // call like each other value.
  [Fact]
  public void APlainArgumentCanBecomeAValueThatOutlivesTheCall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var kept = new List<JavaScriptValue>();
    fixture.Runtime.Execute(runtime =>
    {
      Install(
          runtime,
          "keep",
          [
            JavaScriptSlotKind.String, JavaScriptSlotKind.Number, JavaScriptSlotKind.Bool,
            JavaScriptSlotKind.Value | Nullish, JavaScriptSlotKind.Value | Nullish,
          ],
          (_, arguments) =>
          {
            for (uint index = 0; index < arguments.Count; index++)
            {
              kept.Add(arguments.GetValue(index).Retain());
            }
            return default;
          });
      using var result = fixture.Evaluate("keep('text', 4.5, true, undefined, null)", "signature-keep.js");
      Assert.Equal(JavaScriptValueKind.Undefined, result.Kind);
      Assert.Equal("text", kept[0].AsString());
      Assert.Equal(4.5, kept[1].AsDouble());
      Assert.True(kept[2].AsBool());
      Assert.Equal(JavaScriptValueKind.Undefined, kept[3].Kind);
      Assert.Equal(JavaScriptValueKind.Null, kept[4].Kind);
      kept.ForEach(value => value.Dispose());
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public void EachResultReachesJavaScript()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var results = new Func<JavaScriptRuntime, JavaScriptResult>[]
      {
        _ => default,
        _ => JavaScriptResult.Undefined,
        _ => JavaScriptResult.Null,
        _ => JavaScriptResult.FromBool(true),
        _ => JavaScriptResult.FromBool(false),
        _ => JavaScriptResult.FromNumber(-0.0),
        _ => JavaScriptResult.FromNumber(double.NaN),
        _ => JavaScriptResult.FromNumber(double.MaxValue),
        _ => JavaScriptResult.FromString(string.Empty),
        _ => JavaScriptResult.FromString("a\0b"),
        _ => JavaScriptResult.FromString("zażółć 😀"),
        _ => JavaScriptResult.FromString(new string('x', 100_000)),
        js => JavaScriptResult.FromValue(js.CreateString("value")),
      };
      Install(runtime, "result", [JavaScriptSlotKind.Number], (js, arguments) => results[(int)arguments.GetDouble(0)](js));
      using var different = fixture.Evaluate(
          """
          [undefined, undefined, null, true, false, -0, NaN, Number.MAX_VALUE, '', 'a\0b', 'zażółć 😀', 'x'.repeat(100000), 'value']
            .map((expected, i) => Object.is(result(i), expected) ? '' : i).join('')
          """,
          "signature-results.js");
      Assert.Equal(string.Empty, different.AsString());
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The ABI passes the arguments and the result with the call, so a plain call makes no other one.
  [Fact]
  public void APlainCallMakesNoAbiCallAndNoHandle()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(
          runtime,
          "plain",
          [JavaScriptSlotKind.String, JavaScriptSlotKind.Number, JavaScriptSlotKind.Bool, JavaScriptSlotKind.Value | Nullish],
          (_, arguments) => JavaScriptResult.FromString(
              $"{arguments.GetString(0)}{arguments.GetDouble(1)}{arguments.GetBool(2)}{arguments.IsUndefined(3)}{arguments.IsNullish(3)}"));
      fixture.ResetCounters();
      using var result = fixture.Evaluate("plain('a', 2, true, undefined)", "signature-plain.js");
      var counters = fixture.Counters;
      Assert.Equal("a2TrueTrueTrue", result.AsString());
      Assert.Equal(0u, counters.AbiCalls);
      Assert.Equal(0u, counters.BorrowedValuesCreated);
      // The completion value of the script.
      Assert.Equal(1u, counters.OwnedValuesCreatedLinked + counters.OwnedValuesCreatedUnlinked);
      return true;
    });
  }

  // An object for each call costs time in the call and work for the garbage collector later.
  [Fact]
  public void APlainCallAllocatesNoManagedMemory()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var calls = 0;
      long first = 0;
      long last = 0;
      Install(runtime, "add", [JavaScriptSlotKind.Number, JavaScriptSlotKind.Number], (_, arguments) =>
      {
        last = GC.GetAllocatedBytesForCurrentThread();
        if (++calls == 10)
        {
          first = last;
        }
        return JavaScriptResult.FromNumber(arguments.GetDouble(0) + arguments.GetDouble(1));
      });
      using var result = fixture.Evaluate(
          "let sum = 0; for (let i = 0; i < 1000; i++) { sum += add(i, 1); } sum", "signature-allocation.js");
      Assert.Equal(500_500, result.AsDouble());
      Assert.Equal(1000, calls);
      Assert.Equal(0, last - first);
      return true;
    });
  }

  // No argument has a handle here, but the call has runtime access. A call through the scheduler
  // of a React Native host would wait for the call that runs now.
  [Fact]
  public void ACallWithNumbersOnlyRunsExecuteInline()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "add", [JavaScriptSlotKind.Number, JavaScriptSlotKind.Number], (js, arguments) =>
      {
        Assert.True(js.HasExclusiveRuntimeAccess);
        var left = arguments.GetDouble(0);
        var right = arguments.GetDouble(1);
        return JavaScriptResult.FromNumber(js.Execute(inner =>
        {
          Assert.True(inner.HasExclusiveRuntimeAccess);
          return left + right;
        }));
      });
      fixture.ResetCounters();
      fixture.DisableSyncExecutionForTesting();
      using var result = fixture.Evaluate("add(2, 3)", "signature-inline.js");
      fixture.SetSyncExecutionSupportedForTesting(true);
      Assert.Equal(5, result.AsDouble());
      Assert.Equal(0u, fixture.Counters.SyncExecuteCalls);
      return true;
    });
  }

  // A wrapper object for each access frame would be an allocation for each call.
  [Fact]
  public async Task EachAccessFrameGetsTheRuntimeObjectOfItsCreator()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var runtimes = new List<JavaScriptRuntime>();
    fixture.Runtime.Execute(runtime =>
    {
      runtimes.Add(runtime);
      runtime.Execute(inner => { runtimes.Add(inner); return true; });
      Install(runtime, "call", [], (js, _) => { runtimes.Add(js); return default; });
      using var fail = runtime.CreateHostFunction(
          "fail",
          0,
          (_, _, _, _) => throw new InvalidOperationException("boom"),
          new object(),
          null,
          (js, _) => { runtimes.Add(js); return js.CreateNull(); });
      using var hostObject = runtime.CreateHostObject(new(
          (js, _, _) => { runtimes.Add(js); return js.CreateNull(); },
          (js, _, _, _) => runtimes.Add(js)));
      using var failValue = fail.AsValue();
      using var hostObjectValue = hostObject.AsValue();
      using var global = runtime.Global();
      global.SetProperty("fail", failValue);
      global.SetProperty("hostObject", hostObjectValue);
      fixture.Evaluate("call(); try { fail(); } catch {} hostObject.x; hostObject.x = 1;", "signature-runtime.js").Dispose();
      return true;
    });
    await fixture.Runtime.ScheduleAsync(runtimes.Add, cancellationToken: TestContext.Current.CancellationToken);

    Assert.Equal(7, runtimes.Count);
    Assert.All(runtimes, runtime => Assert.Same(fixture.Runtime, runtime));
  }

  // Native does not check the text and would cut it, so the call must throw.
  [Fact]
  public void AStringResultThatIsNotValidTextThrows()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "invalid", [], (_, _) => JavaScriptResult.FromString("a\uD800b"));
      Install(runtime, "missing", [], (_, _) => JavaScriptResult.FromString(null!));
      using var result = fixture.Evaluate(
          "[invalid, missing].map(f => { try { return 'no error: ' + f(); } catch (e) { return e.message; } }).join('|')",
          "signature-invalid.js");
      Assert.Contains("System.Text.EncoderFallbackException", result.AsString());
      Assert.Contains("Value cannot be null. (Parameter 'value')", result.AsString());
      Assert.DoesNotContain("no error", result.AsString());
      return true;
    });
  }

  // Each call has its own slots and strings, also when the calls nest and use the heap for them.
  [Fact]
  public void NestedCallsKeepTheirOwnArguments()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var signature = Enumerable.Repeat(JavaScriptSlotKind.String, 11)
          .Prepend(JavaScriptSlotKind.Value)
          .Prepend(JavaScriptSlotKind.Number)
          .ToArray();
      Install(runtime, "nest", signature, (_, arguments) =>
      {
        using var next = arguments.GetValue(1).AsFunction();
        using var inner = next.Call();
        return JavaScriptResult.FromString(
            $"{arguments.GetDouble(0)}{arguments.GetString(2)}{arguments.GetString(arguments.Count - 1)}({inner.AsString()})");
      });
      using var result = fixture.Evaluate(
          "nest(1, () => nest(2, () => nest(3, () => '', 'e', 'f'), ...'abcdefghijk'), 'c', 'd')",
          "signature-nested.js");
      Assert.Equal("1cd(2ak(3ef()))", result.AsString());
      return true;
    });
  }

  [Theory]
  [InlineData("plainResult()")]
  [InlineData("textResult()")]
  public void APlainResultAfterTheRuntimeEndedThrows(string call)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var calls = 0;
      Install(runtime, "plainResult", [], (_, _) =>
      {
        calls++;
        fixture.PrepareRuntimeForInvalidation();
        return JavaScriptResult.FromNumber(1);
      });
      Install(runtime, "textResult", [], (_, _) =>
      {
        calls++;
        fixture.PrepareRuntimeForInvalidation();
        return JavaScriptResult.FromString("text");
      });
      // The second call must not run its callback, because the callback needs no entry that fails.
      var error = Record.Exception(() => fixture.Evaluate(
          $$"""
          (() => {
            const messages = [];
            for (let i = 0; i < 2; i++) {
              try { {{call}}; messages.push('no error'); } catch (e) { messages.push(e.message); }
            }
            throw new Error('messages: ' + messages.join('|'));
          })()
          """,
          "signature-ended.js"));
      const string ended = "System.InvalidOperationException: Native JSI error 2: Runtime connector is invalid.";
      Assert.Contains($"messages: {ended}|{ended}", error?.Message);
      Assert.Equal(1, calls);
      return true;
    });
  }

  // An entry does the releases that wait for the JavaScript thread. A plain call uses no entry, so
  // the call itself must do them.
  [Fact]
  public void APlainCallDoesThePendingReleases()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "plain", [], (_, _) => default);
      return true;
    });
    var promise = fixture.Runtime.Execute(runtime => runtime.CreatePromise());
    fixture.DropNextRuntimeTask(JavaScriptTaskPriority.Normal);
    promise.Dispose();
    fixture.WaitUntilIdle();
    Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);

    fixture.Runtime.Execute(_ =>
    {
      using var function = fixture.Evaluate("plain", "signature-drain.js");
      return true;
    });
    // Reading the function drains nothing, so the call below is what releases the promise.
    Assert.Equal(1u, fixture.Counters.LongLivedObjectsRemaining);
    fixture.Evaluate("plain()", "signature-drain-call.js").Dispose();
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
    Assert.Equal(1u, fixture.Counters.LongLivedPromisesReleased);
  }

  [Fact]
  public void AnUnknownKindFailsTheCreationAndReleasesTheStateOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var releases = 0;
    fixture.Runtime.Execute(runtime =>
    {
      foreach (var kind in new[] { default, (JavaScriptSlotKind)1, (JavaScriptSlotKind)6, JavaScriptSlotKind.AcceptsNull })
      {
        releases = 0;
        var error = Assert.Throws<InvalidOperationException>(() => runtime.CreateHostFunction(
            "bad", 1, [JavaScriptSlotKind.Number, kind], (_, _, _, _) => default, new object(), _ => releases++, null));
        Assert.Equal("Native JSI error 190: Host function signature has an unknown parameter kind.", error.Message);
        Assert.Equal(1, releases);
      }
      return true;
    });
    fixture.CollectGarbageForTesting();
    Assert.Equal(1, releases);
  }

  // The exception reaches JavaScript, so a report on the standard error output would print each
  // expected error of a module a second time.
  [Fact]
  public void AnExceptionThatReachesJavaScriptIsNotReported()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var previous = Console.Error;
    using var output = new StringWriter();
    Console.SetError(output);
    try
    {
      fixture.Runtime.Execute(runtime =>
      {
        Install(runtime, "fail", [], (_, _) => throw new InvalidOperationException("function boom"));
        using var hostObject = runtime.CreateHostObject(new(
            (_, _, _) => throw new InvalidOperationException("getter boom"),
            (_, _, _, _) => throw new InvalidOperationException("setter boom"),
            _ => throw new InvalidOperationException("names boom")));
        using var hostObjectValue = hostObject.AsValue();
        using var global = runtime.Global();
        global.SetProperty("hostObject", hostObjectValue);
        using var result = fixture.Evaluate(
            """
            [() => fail(), () => hostObject.x, () => { 'use strict'; hostObject.x = 1; }, () => Object.keys(hostObject)]
              .map(f => { try { f(); return 'no error'; } catch (e) { return /\w+ boom/.exec(e.message)[0]; } }).join('|')
            """,
            "signature-stderr.js");
        Assert.Equal("function boom|getter boom|setter boom|names boom", result.AsString());
        return true;
      });
    }
    finally
    {
      Console.SetError(previous);
    }
    Assert.Equal(string.Empty, output.ToString());
  }

  // An exception of the error factory is lost, because JavaScript gets the first one.
  [Fact]
  public void AnExceptionOfTheErrorFactoryIsReported()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var previous = Console.Error;
    using var output = new StringWriter();
    Console.SetError(output);
    try
    {
      fixture.Runtime.Execute(runtime =>
      {
        using var function = runtime.CreateHostFunction(
            "fail", 0, [], (_, _, _, _) => throw new InvalidOperationException("first"), new object(), null,
            (_, _) => throw new InvalidOperationException("factory"));
        var error = Assert.ThrowsAny<Exception>(() => function.Call());
        Assert.Contains("first", error.Message);
        return true;
      });
    }
    finally
    {
      Console.SetError(previous);
    }
    Assert.Contains("factory", output.ToString());
    Assert.DoesNotContain("first", output.ToString());
  }

  private static string Describe(JavaScriptArguments arguments, uint index)
  {
    var texts = new List<string>();
    void Add(Func<string> read)
    {
      try
      {
        texts.Add(read());
      }
      catch (Exception exception)
      {
        texts.Add(exception.Message);
      }
    }
    Add(() => arguments.GetBool(index).ToString());
    Add(() => BitConverter.DoubleToInt64Bits(arguments.GetDouble(index)).ToString("x"));
    Add(() => arguments.GetString(index));
    Add(() => arguments.IsUndefined(index).ToString());
    Add(() => arguments.IsNullish(index).ToString());
    Add(() => arguments.GetValue(index).Kind.ToString());
    return string.Join(';', texts);
  }

  private static void Install(
      JavaScriptRuntime runtime,
      string name,
      JavaScriptSlotKind[]? signature,
      Func<JavaScriptRuntime, JavaScriptArguments, JavaScriptResult> body)
  {
    using var global = runtime.Global();
    using var function = runtime.CreateHostFunction(
        name, 0, signature, (js, _, arguments, _) => body(js, arguments), new object(), null, null);
    using var value = function.AsValue();
    global.SetProperty(name, value);
  }
}
