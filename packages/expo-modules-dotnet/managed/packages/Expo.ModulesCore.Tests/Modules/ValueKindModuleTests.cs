using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// A symbol and a bigint are not nullish. A nullable parameter, a defaulted parameter and an optional
// record field pass them to the inner codec, which rejects them, and a union names them.
public sealed class ValueKindModuleTests
{
  [Theory]
  [InlineData("m.text(Symbol('s'))", "Value is not a string.")]
  [InlineData("m.text(10n)", "Value is not a string.")]
  [InlineData("m.count(Symbol('s'))", "Value is not a number.")]
  [InlineData("m.count(10n)", "Value is not a number.")]
  [InlineData("m.nickname({ name: 'a', nickname: Symbol('s') })", "Value is not a string.")]
  [InlineData("m.nickname({ name: Symbol('s') })", "Value is not a string.")]
  [InlineData("m.choose(Symbol('s'))", "but received symbol")]
  [InlineData("m.choose(10n)", "but received bigint")]
  public void SymbolAndBigIntReachTheInnerCodec(string call, string message)
  {
    var text = Read($"t(() => {call})");

    Assert.StartsWith("ERR:", text, StringComparison.Ordinal);
    Assert.Contains(message, text, StringComparison.Ordinal);
    Assert.DoesNotContain("is required, got undefined", text, StringComparison.Ordinal);
  }

  [Fact]
  public void NullishStillDecodesToNullAndTheDefault()
  {
    Assert.Equal("null|null|3|3|null", Read(
        "[m.text(null), m.text(undefined), m.count(undefined), m.count(), m.nickname({ name: 'a' })].join('|')"));
  }

  [Fact]
  public void AJavaScriptValueCaseTakesASymbolAndABigInt()
  {
    Assert.Equal("Symbol|BigInt|text", Read("[m.kindOf(Symbol('s')), m.kindOf(10n), m.kindOf('x')].join('|')"));
  }

  private static string Read(string expression)
  {
    using var host = ExpoModuleTestHost.Create(ExpoModulesProvider_Expo_ModulesCore_Tests.Register);
    return host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "(() => { const m = globalThis._expoDotnet.modules.ValueKinds; " +
          "const t = f => { try { return String(f()); } catch (e) { return 'ERR:' + e.message; } }; " +
          $"return {expression}; }})()",
          "value-kinds.js");
      return value.AsString();
    });
  }
}
