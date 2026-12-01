using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// Engine and compiler facts that awaiting a JavaScript thenable from C# relies on. If one of them
// changes, the thenable tests and the delegate tests that use the same shapes change with it.
public sealed class HermesThenableFactsTests
{
  // The delegate tests pass async arrow functions; the test host must compile them.
  [Fact]
  public void AnAsyncArrowFunctionReturnsAPromise()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var text = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "(() => { const f = async (x) => x * 2; const p = f(21); return (p instanceof Promise) + ':' + typeof p.then; })()",
          "facts-async-arrow.js");
      return value.AsString();
    });

    Assert.Equal("true:function", text);
  }

  // The rejection reader falls back to a fixed message when the reason has no string form.
  [Fact]
  public void AnObjectWithoutAPrototypeHasNoStringForm()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var text = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "(() => { try { String(Object.create(null)); return 'converted'; } catch (e) { return e instanceof TypeError ? 'TypeError' : 'other'; } })()",
          "facts-null-prototype.js");
      return value.AsString();
    });

    Assert.Equal("TypeError", text);
  }

  // AwaitAsync takes Func<JavaScriptRuntime, JavaScriptValueRef, T>: Func allows a ref struct
  // type argument since .NET 9.
  [Fact]
  public void AFuncCanTakeAScopedValueRef()
  {
    using var fixture = HermesRuntimeFixture.Create();
    Func<JavaScriptRuntime, JavaScriptValueRef, double> read = static (_, value) => value.AsDouble();

    var number = fixture.Runtime.Execute(runtime =>
    {
      using var value = runtime.CreateNumber(42);
      return read(runtime, value.Ref);
    });

    Assert.Equal(42, number);
  }
}
