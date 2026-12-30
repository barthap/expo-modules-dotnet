using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.HostFunctions;

// A host function without a signature is variadic: the callback sees every argument that JavaScript
// passed, whatever the declared parameter count is.
public sealed class HostFunctionArgumentsTests
{
  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  [InlineData(8)]
  [InlineData(9)]
  [InlineData(1000)]
  public void CallbackSeesEveryArgument(int count)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "join", (js, arguments) =>
      {
        Assert.Equal((uint)count, arguments.Count);
        var texts = new string[count];
        // Backwards, and each argument twice: a read does not consume an argument.
        for (var index = count - 1; index >= 0; index--)
        {
          texts[index] = arguments.GetValue((uint)index).CoerceToString();
          Assert.Equal(texts[index], arguments.GetValue((uint)index).CoerceToString());
        }
        return js.CreateString(string.Join(',', texts));
      });
      using var result = fixture.Evaluate(
          $$"""
          const values = Array.from({ length: {{count}} }, (_, i) => i % 3 === 0 ? i : i % 3 === 1 ? 's' + i : [i, i]);
          join(...values) === values.map(String).join(',')
          """,
          "arguments-count.js");
      Assert.True(result.AsBool());
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public void ArgumentsKeepTheirKinds()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "kinds", (js, arguments) =>
      {
        var kinds = new List<JavaScriptValueKind>();
        for (uint index = 0; index < arguments.Count; index++)
        {
          kinds.Add(arguments.GetValue(index).Kind);
        }
        return js.CreateString(string.Join(',', kinds));
      });
      using var result = fixture.Evaluate(
          "kinds(undefined, null, false, 0, '', {}, () => 1, Symbol('x'), 1n, new ArrayBuffer(1))",
          "arguments-kinds.js");
      Assert.Equal(
          "Undefined,Null,Bool,Number,String,Object,Function,Symbol,BigInt,ArrayBuffer",
          result.AsString());
      return true;
    });
  }

  [Theory]
  [InlineData(0)]
  [InlineData(2)]
  [InlineData(9)]
  public void ReadingPastTheLastArgumentThrows(int count)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "past", (js, arguments) =>
      {
        foreach (var index in new[] { (uint)count, (uint)count + 1, uint.MaxValue })
        {
          Exception? error = null;
          try
          {
            _ = arguments.GetValue(index);
          }
          catch (Exception exception)
          {
            error = exception;
          }
          Assert.IsType<InvalidOperationException>(error);
          Assert.Equal("Native JSI error 36: Argument index is out of range.", error.Message);
        }
        return js.CreateBool(true);
      });
      using var result = fixture.Evaluate($"past(...Array({count}).fill(1))", "arguments-past.js");
      Assert.True(result.AsBool());
      return true;
    });
  }

  // Each call has its own arguments, also when the calls nest and use the heap for them.
  [Fact]
  public void NestedCallsKeepTheirOwnArguments()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "nest", (js, arguments) =>
      {
        var last = arguments.Count - 1;
        using var next = arguments.GetValue(last).AsFunction();
        using var inner = next.Call();
        return js.CreateString($"{arguments.GetValue(0).AsString()}{arguments.GetValue(last - 1).AsString()}({inner.AsString()})");
      });
      using var result = fixture.Evaluate(
          "nest('a', 'b', () => nest(...'cdefghijklm', () => nest('n', 'o', () => nest(...'pqrstuvwxyz', () => ''))))",
          "arguments-nested.js");
      Assert.Equal("ab(cm(no(pz())))", result.AsString());
      return true;
    });
  }

  // The runtime can end while JavaScript still runs. A callback then still runs, because it can have
  // work that needs no JavaScript, but it cannot read a value.
  [Fact]
  public void CallbackRunsAfterTheRuntimeEndedAndCannotReadAnArgument()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var calls = 0;
      Install(runtime, "end", (js, _) =>
      {
        fixture.PrepareRuntimeForInvalidation();
        return js.CreateUndefined();
      });
      Install(runtime, "read", (js, arguments) =>
      {
        calls++;
        return js.CreateNumber(arguments.GetValue(0).AsDouble());
      });
      var error = Record.Exception(() => fixture.Evaluate(
          """
          (() => {
            let message = 'no error';
            try { end(); } catch {}
            try { read(1); } catch (e) { message = e.message; }
            throw new Error('message: ' + message);
          })()
          """,
          "arguments-ended.js"));
      Assert.Equal(1, calls);
      Assert.Contains(
          "message: System.InvalidOperationException: Native JSI error 2: Runtime connector is invalid.",
          error?.Message);
      return true;
    });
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
}
