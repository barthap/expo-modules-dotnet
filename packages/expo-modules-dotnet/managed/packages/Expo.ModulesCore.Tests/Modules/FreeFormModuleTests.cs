using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Expo.ModulesCore.Tests.Errors;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// Free-form values through generated bindings: plain .NET values in every position, the same rules
// at the top level as inside, and no handle to release in async and event positions.
public sealed class FreeFormModuleTests
{
  private const string NullAtRoot =
      "Cannot convert null or undefined to a free-form value that is not nullable. Declare the type as object? to accept it.";

  [Fact]
  public void EveryAcceptedShapeReachesAuthoredCodeAsPlainValues()
  {
    Assert.Equal(
        "b:true|d:1.5|s:x|null|null|[d:1,s:a,null,[b:true]]|{a=d:1,b={c=[null]}}|{b=null,c=[null]}",
        Read("[m.echo(true), m.echo(1.5), m.echo('x'), m.echo(null), m.echo(undefined), " +
             "m.echo([1, 'a', null, [true]]), m.echo({ a: 1, b: { c: [null] } }), " +
             "m.echo({ a: undefined, b: null, c: [undefined] })].join('|')"));
  }

  [Fact]
  public void ARejectedValueNamesThePathAndAuthoredCodeDoesNotRun()
  {
    FreeFormScenariosModule.Calls = 0;

    var text = Read("t(() => m.echo({ user: { tags: ['a', () => 0] } }))");

    Assert.StartsWith("ERR:Cannot convert a JavaScript function or symbol to a free-form value.", text, StringComparison.Ordinal);
    Assert.EndsWith("(path: user.tags[1])", text, StringComparison.Ordinal);
    Assert.Equal(0, FreeFormScenariosModule.Calls);
  }

  // A read error reaches JavaScript through generated glue with the path, then the cause chain.
  [Fact]
  public void AJavaScriptErrorDuringTheReadReachesJavaScriptWithThePathAndTheCause()
  {
    FreeFormScenariosModule.Calls = 0;

    var text = Read("t(() => m.bag({ user: { get a() { throw new Error('boom'); } } }))");

    const string Expected =
        "ERR:Cannot read a JavaScript value as a free-form value, because JavaScript threw an error. (path: user.a)\n→ Caused by: Native JSI error ";
    Assert.StartsWith(Expected, text, StringComparison.Ordinal);
    Assert.Contains("boom", text, StringComparison.Ordinal);
    Assert.Equal(0, FreeFormScenariosModule.Calls);
  }

  [Fact]
  public void ASharedObjectInstanceDecodesAsAnEmptyDictionary()
  {
    Assert.Equal("{}", Read("m.echo(new m.FreeFormToken())"));
  }

  [Fact]
  public void NonNullableObjectRejectsNullishOnly()
  {
    FreeFormScenariosModule.Calls = 0;

    Assert.Equal($"ERR:{NullAtRoot}|ERR:{NullAtRoot}", Read("[t(() => m.take(null)), t(() => m.take(undefined))].join('|')"));
    Assert.Equal(0, FreeFormScenariosModule.Calls);
    Assert.Equal("{a=null}", Read("m.take({ a: null })"));
  }

  [Fact]
  public void ContainersFollowTheSameRulesAtTheTopLevel()
  {
    Assert.Equal(
        "List`1:[d:1,null]|Dictionary`2:{b=null}|{x=d:1}",
        Read("[m.items([1, undefined]), m.bag({ a: undefined, b: null }), m.concreteBag({ x: 1 })].join('|')"));
    Assert.EndsWith("(path: items[2])", Read("t(() => m.bag({ items: [1, 2, () => 0] }))"), StringComparison.Ordinal);
  }

  [Fact]
  public void AContainerRejectsTheWrongRoot()
  {
    FreeFormScenariosModule.Calls = 0;

    var text = Read(
        "[t(() => m.items({})), t(() => m.items('x')), t(() => m.items(null)), " +
        "t(() => m.bag([1])), t(() => m.bag(() => 0)), t(() => m.bag(new Uint8Array(1))), " +
        "t(() => m.bag(new Date(0))), t(() => m.bag(5)), t(() => m.bag(null))].join('|')");

    // Each message names the kind of value that was received.
    Assert.Equal(
        new[]
        {
            "ERR:Cannot convert a JavaScript object to a free-form list, because it is not an array.",
            "ERR:Cannot convert a JavaScript string to a free-form list, because it is not an array.",
            "ERR:Cannot convert a JavaScript null to a free-form list, because it is not an array.",
            "ERR:Cannot convert a JavaScript array to a free-form dictionary, because it is not a plain object.",
            "ERR:Cannot convert a JavaScript function to a free-form dictionary, because it is not a plain object.",
            "ERR:Cannot convert a typed array, ArrayBuffer or DataView to a free-form value. Convert it to an array first, or declare the type as ArrayBuffer, Uint8Array or JavaScriptValue.",
            "ERR:Cannot convert a JavaScript Date to a free-form value, because it is not a plain object. Convert it first (a Date with toISOString(), a Map with Object.fromEntries, a Set with Array.from), or declare the type as JavaScriptValue.",
            "ERR:Cannot convert a JavaScript number to a free-form dictionary, because it is not a plain object.",
            "ERR:Cannot convert a JavaScript null to a free-form dictionary, because it is not a plain object.",
        },
        text.Split('|'));
    Assert.Equal(0, FreeFormScenariosModule.Calls);
    Assert.Equal(
        "none|none|none|none",
        Read("[m.maybeBag(null), m.maybeBag(undefined), m.maybeItems(null), m.maybeItems(undefined)].join('|')"));
  }

  // Known limit. The decode reads an own "__proto__" key, but the encode assigns each key as an
  // ordinary property, so the key sets the prototype of the result instead of becoming an own
  // property. This test pins that behavior until the encoder defines own properties.
  [Fact]
  public void AProtoKeyIsDecodedButNotEncodedAsAnOwnProperty()
  {
    Assert.Equal(
        "Dictionary`2:{__proto__={x=d:1},a=d:2}|false|1|2|a",
        Read(
            "(() => { const v = JSON.parse('{\"__proto__\":{\"x\":1},\"a\":2}'); const r = m.same(v); " +
            "return [m.bag(v), Object.prototype.hasOwnProperty.call(r, '__proto__'), r.x, r.a, Object.keys(r).join(',')].join('|'); })()"));
  }

  [Fact]
  public void ComposedPositionsUseTheFreeFormCodecs()
  {
    Assert.Equal(
        "{a=d:1}|{b=[d:2]}#1:null#1:{a=d:1}#n:[d:1]:[s:t]#{got=d:1}",
        Read("[m.rows([{ a: 1 }, { b: [2] }]), m.optional(1), m.optional(1, { a: 1 }), " +
             "m.settings({ name: 'n', extra: [1], tags: ['t'] }), " +
             "m.transform({ a: 1 }, v => ({ got: v.a }))].join('#')"));
    Assert.Equal(
        "{\"name\":\"n\",\"extra\":{\"a\":1},\"tags\":[\"t\",null]}",
        Read("JSON.stringify(m.makeSettings())"));
    Assert.Equal(
        "{\"a\":[1]}|null",
        Read("(() => { m.stored = { a: [1] }; const first = JSON.stringify(m.stored); m.stored = null; return first + '|' + String(m.stored); })()"));
    Assert.Equal(
        "{\"a\":[1,\"x\",null,{\"b\":true}]}",
        Read("JSON.stringify(m.same({ a: [1, 'x', null, { b: true }] }))"));
  }

  [Theory]
  [InlineData(0, "System.Decimal")]
  [InlineData(1, "System.DateTimeOffset")]
  [InlineData(2, "System.Collections.Generic.List`1[[System.Int32")]
  [InlineData(3, "System.Collections.Generic.Dictionary`2[[System.String")]
  [InlineData(4, "System.Byte[]")]
  public void AnUnsupportedReturnTypeNamesItselfAndThePath(int which, string typeStart)
  {
    var text = Read($"t(() => m.makeBad({which}))");

    Assert.StartsWith($"ERR:Cannot convert a value of type '{typeStart}", text, StringComparison.Ordinal);
    Assert.EndsWith("(path: items[2])", text, StringComparison.Ordinal);
  }

  [Fact]
  public void AManagedCycleFailsWithTheNestingError()
  {
    Assert.StartsWith("ERR:Cannot convert a value nested more than 64 levels deep", Read("t(() => m.makeCycle())"), StringComparison.Ordinal);
  }

  [Fact]
  public async Task AsyncAndEventPositionsNeedNoLifetimeRule()
  {
    using var host = CreateHost();

    Assert.Equal("{\"key\":\"k\",\"tags\":[\"a\",1]}", await ReadAsync(host, "m.loadAsync('k')"));
    Assert.Equal("\"{a=[d:1]}\"", await ReadAsync(host, "m.readAfterAwaitAsync({ a: [1] })"));
    Assert.Equal(
        "\"background:1\"",
        await ReadAsync(host, "(async () => { let seen = 'none'; m.addListener('bag', v => { seen = v.from + ':' + v.list.length; }); await m.emitBagFromBackgroundAsync(); return seen; })()"));
  }

  private static ExpoModuleTestHost CreateHost() =>
      ExpoModuleTestHost.Create(ExpoModulesProvider_Expo_ModulesCore_Tests.Register);

  private static string Read(string expression)
  {
    using var host = CreateHost();
    return host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "(() => { const m = globalThis._expoDotnet.modules.FreeFormScenarios; " +
          "const t = f => { try { return String(f()); } catch (e) { return 'ERR:' + e.message; } }; " +
          $"return {expression}; }})()",
          "free-form-module.js");
      return value.AsString();
    });
  }

  private static async Task<string> ReadAsync(ExpoModuleTestHost host, string expression)
  {
    var value = await host.EvaluatePromiseAsync(
        $$"""
        (() => {
          const m = globalThis._expoDotnet.modules.FreeFormScenarios;
          return Promise.resolve({{expression}}).then(result => JSON.stringify(result));
        })()
        """,
        TestContext.Current.CancellationToken
    );
    return CodedErrorModuleTests.ReadString(host, value);
  }
}
