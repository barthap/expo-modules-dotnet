using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The free-form codecs classify an object with Array.isArray, ArrayBuffer.isView,
// Object.prototype.toString and Object.keys, and copy an array with Array.prototype.slice. A
// JavaScript exception from a property read or a call reaches managed code as an
// InvalidOperationException with the JavaScript message. These tests pin the engine facts that
// design relies on, so an engine update that changes one fails here first.
public sealed class FreeFormRuntimeFactsTests
{
  // "<tag>|<Object.keys joined with commas>" for each value.
  [Theory]
  [InlineData("({ a: 1 })", "[object Object]|a")]
  [InlineData("Object.assign(Object.create(null), { a: 1 })", "[object Object]|a")]
  [InlineData("(() => { function Point() { this.x = 1; } return new Point(); })()", "[object Object]|x")]
  [InlineData("Object.defineProperty({ a: 1 }, 'hidden', { value: 2, enumerable: false })", "[object Object]|a")]
  [InlineData("(() => { const o = Object.create({ inherited: 1 }); o.own = 2; o[Symbol('s')] = 3; return o; })()", "[object Object]|own")]
  [InlineData("Object.assign(new Error('x'), { code: 1 })", "[object Error]|code")]
  [InlineData("Object.assign(new Date(0), { a: 1 })", "[object Date]|a")]
  [InlineData("Object.assign(new Map(), { a: 1 })", "[object Map]|a")]
  [InlineData("new Set()", "[object Set]|")]
  [InlineData("new String('ab')", "[object String]|0,1")]
  [InlineData("new Number(1)", "[object Number]|")]
  [InlineData("new WeakMap()", "[object WeakMap]|")]
  [InlineData("new WeakSet()", "[object WeakSet]|")]
  [InlineData("/x/", "[object RegExp]|")]
  [InlineData("(() => { function Custom() {} Custom.prototype[Symbol.toStringTag] = 'Custom'; return new Custom(); })()", "[object Custom]|")]
  [InlineData("Promise.resolve(1)", "[object Object]|_x,_y,_z,_A")]
  [InlineData("new Proxy(new Date(0), {})", "[object Object]|")]
  [InlineData("new Proxy(new Error('x'), {})", "[object Object]|")]
  [InlineData("new Proxy(new Map(), {})", "[object Map]|")]
  public void TagAndKeysMatchTheFreeFormDesign(string source, string expected)
  {
    using var fixture = HermesRuntimeFixture.Create();

    var text = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          $"(() => {{ const v = {source}; return Object.prototype.toString.call(v) + '|' + Object.keys(v).join(','); }})()",
          "free-form-facts.js");
      return value.AsString();
    });

    Assert.Equal(expected, text);
  }

  // Array.isArray sees through a Proxy, and JavaScript reads its elements. The managed JSI reads do
  // not all work on a Proxy over an array: the test host Hermes returns undefined for a read by
  // decimal name, and the Hermes that React Native 0.81 ships fails AsArray. The free-form codecs
  // therefore copy an array with Array.prototype.slice and read the copy by index.
  [Fact]
  public void AProxyOverAnArrayIsAnArrayWithPropertyElements()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var text = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "(() => { const p = new Proxy([1, 'a'], {}); return [Array.isArray(p), p.length, p['0'], p['1']].join(','); })()",
          "free-form-proxy-array.js");
      return value.AsString();
    });

    Assert.Equal("true,2,1,a", text);
  }

  [Fact]
  public void AThrowingGetterReachesManagedCodeWithItsMessage()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("({ get a() { throw new Error('boom'); } })", "free-form-getter.js");
      using var target = value.AsObject();

      var error = Assert.Throws<InvalidOperationException>(() => target.GetProperty("a"));

      Assert.StartsWith("Native JSI error 52: ", error.Message, StringComparison.Ordinal);
      Assert.Contains("boom", error.Message, StringComparison.Ordinal);
      return true;
    });
  }

  [Fact]
  public void AThrowingProxyTrapReachesManagedCodeThroughACall()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          "new Proxy({}, { ownKeys() { throw new Error('boom'); } })",
          "free-form-trap.js");
      using var target = value.AsObject();
      using var global = runtime.Global();
      using var objectValue = global.GetProperty("Object");
      using var objectConstructor = objectValue.AsObject();
      using var keysValue = objectConstructor.GetProperty("keys");
      using var keys = keysValue.AsFunction();

      var error = Assert.Throws<InvalidOperationException>(() => keys.Call(target));

      Assert.StartsWith("Native JSI error ", error.Message, StringComparison.Ordinal);
      Assert.Contains("boom", error.Message, StringComparison.Ordinal);
      return true;
    });
  }

  // JavaScriptErrorObject and the test host read a code through CoerceToString. Once a symbol is
  // no longer nullish, that coercion runs for it.
  [Fact]
  public void StringCoercionOfASymbolNamesIt()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var text = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("Symbol('s')", "free-form-symbol.js");
      return value.Ref.CoerceToString();
    });

    Assert.Equal("Symbol(s)", text);
  }

  // A shared-object instance has the tag [object Object] and no enumerable own key, so a free-form
  // parameter decodes it as an empty dictionary.
  [Fact]
  public void ASharedObjectInstanceIsTaggedAsAPlainObjectWithNoKeys()
  {
    using var host = ExpoModuleTestHost.Create(ExpoModulesProvider_Expo_ModulesCore_Tests.Register);

    var text = host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "(() => { const m = globalThis._expoDotnet.modules.TupleScenarios; const v = new m.TupleCanvas({ width: 1, height: 2 }); " +
          "return Object.prototype.toString.call(v) + '|' + Object.keys(v).join(','); })()",
          "free-form-shared-object.js");
      return value.AsString();
    });

    Assert.Equal("[object Object]|", text);
  }
}
