using System;
using System.Linq;
using System.Threading.Tasks;
using Expo.JSI;
using Expo.ModulesCore;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// What JavaScript sees at the boundary of a generated function: the values, the error texts, and the
// order in which argument code runs. How the bridge passes the arguments must not change any of it.
public sealed class CallBoundaryTests
{
  private const string NotANumber = "ERR:Native JSI error 9: Value is not a number.";
  private const string NotABoolean = "ERR:Native JSI error 9: Value is not a boolean.";
  private const string NotAString = "ERR:Native JSI error 46: Value is not a string.";

  // The message of an exception that the bridge could not turn into an Error object, because the
  // runtime had ended. A managed stack trace can follow it.
  private const string RuntimeEnded =
      "System.InvalidOperationException: Native JSI error 2: Runtime connector is invalid.";

  // `t` gives the result of a call as text, or the message of its error. `types` holds one value of
  // each JavaScript type.
  private const string Helpers =
      "const m = globalThis._expoDotnet.modules.CallBoundary; " +
      "const s = (v) => Object.is(v, -0) ? '-0' : typeof v === 'string' ? `'${v}'` : String(v); " +
      "const t = (f) => { try { return s(f()); } catch (e) { return 'ERR:' + e.message; } }; " +
      "const types = ['1', 1, true, null, undefined, {}, [], 1n, Symbol('x'), () => 1]; ";

  // An integer parameter takes the number without its fraction, and rejects it only when the rest is
  // out of the range of the type.
  [Theory]
  [InlineData("int8", "-128", "128")]
  [InlineData("uint8", "0", "256")]
  [InlineData("int16", "-32768", "32768")]
  [InlineData("uint16", "0", "65536")]
  [InlineData("int32", "-(2 ** 31)", "2 ** 31")]
  [InlineData("uint32", "0", "2 ** 32")]
  [InlineData("int64", "-(2 ** 63)", "2 ** 63")]
  [InlineData("uint64", "0", "2 ** 64")]
  public void IntegerParameterDropsTheFractionAndChecksTheRange(string function, string min, string end)
  {
    var result = Run(
        $$"""
        (() => {
          const min = {{min}}, end = {{end}};
          const values = [
            NaN, Infinity, -Infinity, 0, -0, 0.1, -0.5, -0.99, 1.5, -1, -1.5, 2 ** 63, 2 ** 64, 1e300,
            min, min - 0.5, min - 1, min * 2 - 1, end, end - 0.5, end - 1, end * (1 - 2 ** -53),
          ];
          const wrong = values.filter((v) => {
            const n = Math.trunc(v);
            const expected = n >= min && n < end
              ? String(n)
              : 'ERR:Arithmetic operation resulted in an overflow.';
            return t(() => m.{{function}}(v)) !== expected;
          });
          return wrong.map((v) => `${v} -> ${t(() => m.{{function}}(v))}`).join('|');
        })()
        """);

    Assert.Equal("", result);
  }

  [Fact]
  public void FloatingPointParametersTakeEveryNumber()
  {
    Assert.Equal(
        "NaN,Infinity,-Infinity,-0,-0.5,1e+300,0.1;NaN,Infinity,-Infinity,-0,-0.5,Infinity,0.10000000149011612",
        Run(
            "[m.float64, m.float32].map((f) => " +
            "[NaN, Infinity, -Infinity, -0, -0.5, 1e300, 0.1].map((v) => t(() => f(v))).join(',')).join(';')")
    );
  }

  public static TheoryData<string, string> WrongTypes => new()
  {
    // The order of `types`: string, number, boolean, null, undefined, object, array, bigint, symbol,
    // function.
    { "int32", Errors(NotANumber, (1, "1")) },
    { "float64", Errors(NotANumber, (1, "1")) },
    { "not", Errors(NotABoolean, (2, "false")) },
    { "text", Errors(NotAString, (0, "'1'")) },
    { "maybeInt", Errors(NotANumber, (1, "1"), (3, "null"), (4, "null")) },
    { "maybeBool", Errors(NotABoolean, (2, "true"), (3, "null"), (4, "null")) },
    { "maybeText", Errors(NotAString, (0, "'1'"), (3, "null"), (4, "null")) },
    { "code", Errors(NotANumber, (1, "1")) },
    { "level", Errors(NotAString, (0, NotALevel)) },
    { "maybeLevel", Errors(NotAString, (0, NotALevel), (3, "null"), (4, "null")) },
    { "id", Errors(NotAString, (0, "ERR:Unrecognized Guid format.")) },
    { "link", Errors(NotAString, (0, "ERR:Invalid URI: The format of the URI could not be determined.")) },
    { "span", Errors(NotAString, (0, "'1.00:00:00'")) },
    // undefined selects the default. null does not, and the codec rejects it.
    { "defaults", Errors(NotANumber, (1, "'1|d|True|High'"), (4, "'7|d|True|High'")) },
    { "nullableDefaults", Errors(NotANumber, (1, "'1|d'"), (3, "'null|d'"), (4, "'7|d'")) },
  };

  [Theory]
  [MemberData(nameof(WrongTypes))]
  public void AParameterAcceptsItsTypeAndRejectsEachOtherOneWithItsText(string function, string expected)
  {
    Assert.Equal(expected, Run($"types.map((v) => t(() => m.{function}(v))).join('\\n')"));
  }

  [Fact]
  public void NullForANonNullableParameterWithADefaultIsAnError()
  {
    Assert.Equal(
        string.Join('\n', NotANumber, NotAString, NotABoolean, NotAString, "'7|d|True|High'", "'7|d|True|High'"),
        Run(
            "[() => m.defaults(null), () => m.defaults(1, null), () => m.defaults(1, 'a', null), " +
            "() => m.defaults(1, 'a', true, null), () => m.defaults(), " +
            "() => m.defaults(undefined, undefined, undefined, undefined)].map(t).join('\\n')")
    );
  }

  [Fact]
  public void NullForANullableParameterWithADefaultIsNull()
  {
    Assert.Equal(
        "'null|null';'7|d';'7|d';'1|null'",
        Run(
            "[() => m.nullableDefaults(null, null), () => m.nullableDefaults(undefined, undefined), " +
            "() => m.nullableDefaults(), () => m.nullableDefaults(1, null)].map(t).join(';')")
    );
  }

  [Fact]
  public void StringsKeepEveryCharacter()
  {
    Assert.Equal(
        "'';'0061,0000,0062';'D83D,DE00';true;true",
        Run(
            "[() => m.codes(''), () => m.codes('a\\0b'), () => m.codes('\\u{1F600}'), " +
            "() => m.text('Zo\\u00eb \\u{1F600}\\0x') === 'Zo\\u00eb \\u{1F600}\\0x', " +
            "() => m.text('\\u00eb'.repeat(100000)) === '\\u00eb'.repeat(100000)].map(t).join(';')")
    );
  }

  // JavaScript strings can hold half of a surrogate pair, and UTF-8 cannot.
  [Fact]
  public void AStringArgumentWithALoneSurrogateGetsAReplacementCharacter()
  {
    Assert.Equal("'0061,FFFD,0062'", Run("t(() => m.codes('a\\uD800b'))"));
  }

  [Fact]
  public void AStringResultWithALoneSurrogateIsAnErrorAndNotACutText()
  {
    Assert.Equal(
        @"ERR:Unable to translate Unicode character \\uD800 at index 1 to specified code page.",
        Run("t(() => m.loneSurrogate())")
    );
  }

  [Fact]
  public void ANullStringResultIsAnError()
  {
    Assert.Equal("ERR:Value cannot be null. (Parameter 'value')", Run("t(() => m.nullText())"));
  }

  [Fact]
  public void AVoidFunctionReturnsUndefinedAndChecksItsCount()
  {
    Assert.Equal(
        "undefined;ERR:CallBoundary.nothing expects 0 arguments, got 1.",
        Run("[() => m.nothing(), () => m.nothing(1)].map(t).join(';')")
    );
  }

  [Fact]
  public void AFunctionTakesMoreThanEightParameters()
  {
    Assert.Equal(
        string.Join(
            '\n',
            "'1|b|True|2.5|e|3,4|False|h|9|j'",
            "'1|b|True|2.5|e|3,4|False|h|null|last'",
            "'1|b|True|2.5|e|3,4|False|h|null|last'",
            NotANumber,
            NotAString,
            "ERR:CallBoundary.ten expects between 8 and 10 arguments, got 7.",
            "ERR:CallBoundary.ten expects between 8 and 10 arguments, got 11."),
        Run(
            "(() => { const a = [1, 'b', true, 2.5, 'e', { x: 3, y: 4 }, false, 'h']; " +
            "return [() => m.ten(...a, 9, 'j'), () => m.ten(...a), () => m.ten(...a, null, undefined), " +
            "() => m.ten(...a, 'x', 'j'), () => m.ten(...a, 9, 10), () => m.ten(...a.slice(0, 7)), " +
            "() => m.ten(...a, 9, 'j', 11)].map(t).join('\\n'); })()")
    );
  }

  // The getters of the first record run before the check of the second argument, and the getters of
  // the third argument do not run after an error.
  [Fact]
  public void ArgumentCodeRunsInDeclarationOrderAndStopsAtTheFirstError()
  {
    Assert.Equal(
        "'1,2|3|4,5|d' a.x a.y c.x c.y;"
          + $"{NotANumber} a.x a.y;"
          + $"{NotAString} a.x a.y c.x c.y;"
          + "ERR:CallBoundary.mixed expects 4 arguments, got 3. ",
        Run(
            """
            (() => {
              const log = [];
              const record = (name, x, y) => ({
                get x() { log.push(name + '.x'); return x; },
                get y() { log.push(name + '.y'); return y; },
              });
              const run = (...rest) => {
                log.length = 0;
                const result = t(() => m.mixed(record('a', 1, 2), ...rest));
                return result + ' ' + log.join(' ');
              };
              return [
                run(3, record('c', 4, 5), 'd'),
                run('3', record('c', 4, 5), 6),
                run(3, record('c', 4, 5), 6),
                run('3', record('c', 4, 5)),
              ].join(';');
            })()
            """)
    );
  }

  [Fact]
  public void PropertiesKeepTheirValuesAndErrors()
  {
    Assert.Equal(
        string.Join('\n', "1", "2.7", "2", NotANumber, NotAString, "'q'", "null", "true", "null",
            "ERR:the getter failed"),
        Run(
            "[() => m.number, () => m.number = 2.7, () => m.number, () => m.number = 'x', " +
            "() => m.label = null, () => { m.label = 'q'; return m.label; }, () => m.flag, " +
            "() => { m.flag = true; return m.flag; }, () => { m.flag = undefined; return m.flag; }, " +
            "() => m.bad].map(t).join('\\n')")
    );
  }

  [Fact]
  public async Task AnAsyncFunctionTakesMoreThanEightParametersAndRejectsEveryError()
  {
    var result = await RunAsync(
        "(() => { const a = [1, 'b', true, 2.5, 'e', { x: 3, y: 4 }, false, 'h']; " +
        "const calls = [() => m.tenAsync(...a, 9, 'j'), () => m.tenAsync(...a), () => m.tenAsync(1), " +
        "() => m.tenAsync(...a, 9, 'j', 11), () => m.tenAsync('1', ...a.slice(1)), " +
        "() => m.tenAsync(...a, 9, null), () => m.loneSurrogateAsync(), () => m.loneSurrogateAsync(1)]; " +
        "return Promise.all(calls.map((f) => { try { return f().then(s, (e) => 'REJECTED:' + e.message); } " +
        "catch (e) { return 'THROWN:' + e.message; } })).then((v) => v.join('\\n')); })()");

    Assert.Equal(
        string.Join(
            '\n',
            "'1|b|True|2.5|e|3,4|False|h|9|j'",
            "'1|b|True|2.5|e|3,4|False|h|null|last'",
            "REJECTED:CallBoundary.tenAsync expects between 8 and 10 arguments, got 1.",
            "REJECTED:CallBoundary.tenAsync expects between 8 and 10 arguments, got 11.",
            NotANumber.Replace("ERR", "REJECTED"),
            NotAString.Replace("ERR", "REJECTED"),
            @"REJECTED:Unable to translate Unicode character \\uD800 at index 1 to specified code page.",
            "REJECTED:CallBoundary.loneSurrogateAsync expects 0 arguments, got 1."),
        result
    );
  }

  // The runtime ends while the function runs, so there is nothing left that can make the result.
  // Each function then fails, and JavaScript gets the reason.
  [Theory]
  [InlineData("m.runThenNumber()")]
  [InlineData("m.runThenText()")]
  [InlineData("m.runThenNothing()")]
  [InlineData("m.runThenRecord()")]
  [InlineData("m.runThenAsync()")]
  public void TheRuntimeEndsDuringACall(string call)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var calls = 0;
    CallBoundaryModule.During = () =>
    {
      calls++;
      fixture.PrepareRuntimeForInvalidation();
    };
    try
    {
      Assert.Contains($"message: {RuntimeEnded}", MessageAfterEnd(fixture, call));
    }
    finally
    {
      CallBoundaryModule.During = null;
    }
    Assert.Equal(1, calls);
  }

  // JavaScript can still run after the end of the runtime. A call then fails before the module runs.
  [Theory]
  [InlineData("m.nothing()")]
  [InlineData("m.nothing(1)")]
  [InlineData("m.float64(1)")]
  [InlineData("m.text('text')")]
  [InlineData("m.text(1)")]
  [InlineData("m.runThenNumber()")]
  [InlineData("m.runThenAsync()")]
  [InlineData("m.number")]
  [InlineData("m.label = 'x'")]
  public void TheRuntimeEndedBeforeACall(string call)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var calls = 0;
    CallBoundaryModule.During = () =>
    {
      calls++;
      fixture.PrepareRuntimeForInvalidation();
    };
    try
    {
      Assert.Contains(
          $"message: {RuntimeEnded}",
          MessageAfterEnd(fixture, $"(() => {{ try {{ m.runThenNothing(); }} catch {{}} {call}; }})()"));
    }
    finally
    {
      CallBoundaryModule.During = null;
    }
    Assert.Equal(1, calls);
  }

  private static string NotALevel =>
      "ERR:'1' is not a valid Expo.ModulesCore.Tests.Modules.CallBoundaryLevel value. "
        + "It must be one of: 'Low', 'High'";

  // The results for `types`: the same error for each type, apart from the given ones.
  private static string Errors(string error, params (int Index, string Result)[] others)
  {
    var results = Enumerable.Repeat(error, 10).ToArray();
    foreach (var (index, result) in others)
    {
      results[index] = result;
    }
    return string.Join('\n', results);
  }

  // No handle can carry a text out of a runtime that ended, so the script throws the text.
  private static string MessageAfterEnd(HermesRuntimeFixture fixture, string call) =>
      fixture.Runtime.Execute(runtime =>
      {
        var context = new DotnetRuntimeContext(runtime);
        Register(context);
        var error = Record.Exception(() => fixture.Evaluate(
            Helpers +
            $"(() => {{ let message = 'no error'; try {{ {call}; }} catch (e) {{ message = e.message; }} " +
            "throw new Error('message: ' + message); })()",
            "call-boundary-end.js"));
        return error?.Message ?? "the script did not throw";
      });

  private static void Register(DotnetRuntimeContext context)
  {
    using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
    ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
  }

  private static string Run(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();
    return fixture.Runtime.Execute(runtime =>
    {
      using var context = new DotnetRuntimeContext(runtime);
      Register(context);
      using var result = fixture.Evaluate(Helpers + expression, "call-boundary.js");
      return result.AsString();
    });
  }

  private static async Task<string> RunAsync(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Register(new DotnetRuntimeContext(runtime));
      using var started = fixture.Evaluate(
          Helpers +
          $"{expression}.then(v => {{ globalThis.__boundary = v; }}, e => {{ globalThis.__boundary = 'FAILED:' + e.message; }}); true;",
          "call-boundary-async.js"
      );
      return true;
    });

    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
    while (DateTime.UtcNow < deadline)
    {
      fixture.DrainTasks();
      var settled = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate("globalThis.__boundary", "call-boundary-read.js");
        return value.IsNullish ? null : value.AsString();
      });
      if (settled is not null)
      {
        return settled;
      }
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.Fail("Timed out waiting for the Promise to settle.");
    return string.Empty;
  }
}
