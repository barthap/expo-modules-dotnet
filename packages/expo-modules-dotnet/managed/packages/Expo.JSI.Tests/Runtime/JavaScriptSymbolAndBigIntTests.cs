using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// The bridge reports a symbol and a bigint as their own value kinds. Neither is nullish, the
// readers of the other kinds reject both, and a retained copy carries the value back to JavaScript
// unchanged.
public sealed class JavaScriptSymbolAndBigIntTests
{
  [Theory]
  [InlineData("Symbol('x')", JavaScriptValueKind.Symbol)]
  [InlineData("5n", JavaScriptValueKind.BigInt)]
  public void SymbolAndBigIntHaveTheirOwnKindsAndAreNotNullish(string source, JavaScriptValueKind kind)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(source, "symbol-bigint-kind.js");

      Assert.Equal(kind, value.Kind);
      Assert.Equal(kind, value.Ref.Kind);
      Assert.False(value.IsNullish);
      Assert.False(value.Ref.IsNullish);
      Assert.Equal(kind == JavaScriptValueKind.Symbol, value.IsSymbol);
      Assert.Equal(kind == JavaScriptValueKind.BigInt, value.IsBigInt);
      Assert.Equal(kind == JavaScriptValueKind.Symbol, value.Ref.IsSymbol);
      Assert.Equal(kind == JavaScriptValueKind.BigInt, value.Ref.IsBigInt);
      Assert.Throws<InvalidOperationException>(() => value.AsBool());
      Assert.Throws<InvalidOperationException>(() => value.AsDouble());
      Assert.Throws<InvalidOperationException>(() => value.AsString());
      Assert.Throws<InvalidOperationException>(() => { using var target = value.AsObject(); });
      Assert.Throws<InvalidOperationException>(() => { using var target = value.AsArray(); });
      Assert.Throws<InvalidOperationException>(() => { using var target = value.AsFunction(); });
      return true;
    });
  }

  [Theory]
  [InlineData("Symbol('x')")]
  [InlineData("5n")]
  public void HostFunctionReturnsTheSameValue(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var function = runtime.CreateHostFunction(
          "same",
          1,
          (callbackRuntime, thisValue, arguments, context) => arguments.GetValue(0).Retain(),
          new object()
      );
      using var functionValue = function.AsValue();
      global.SetProperty("same", functionValue);

      using var result = fixture.Evaluate(
          $"(() => {{ const v = {source}; return String(globalThis.same(v) === v); }})()",
          "symbol-bigint-same.js");
      Assert.Equal("true", result.AsString());
      return true;
    });
  }

  // JavaScriptErrorObject reads name, message and stack through CoerceToString when the property
  // is not nullish. A symbol is not nullish, so a symbol name reads as its JavaScript string.
  [Fact]
  public void ErrorNameThatIsASymbolReadsAsItsString()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "Object.defineProperty(new Error('x'), 'name', { value: Symbol('s') })",
          "symbol-error-name.js");
      using var error = value.AsErrorObject();

      Assert.Equal("Symbol(s)", error.Name);
      return true;
    });
  }
}
