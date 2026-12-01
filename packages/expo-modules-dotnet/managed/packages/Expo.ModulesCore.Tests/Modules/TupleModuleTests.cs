using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Expo.ModulesCore.Tests.Errors;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// Tuples cross through generated per-shape codecs: an unlabeled tuple as an array of exactly its
// length, a labeled tuple as an object with lower-camel names. The fixtures live in
// TupleModuleFixtures.cs.
public sealed class TupleModuleTests
{
  [Fact]
  public async Task UnlabeledTupleIsAnArray()
  {
    using var host = CreateHost();

    Assert.Equal("[[\"a\",1],true]", await ReadAsync(host, "[m.swap([1, 'a']), Array.isArray(m.swap([1, 'a']))]"));
    Assert.Equal("\"1:a\"", await ReadAsync(host, "m.describeLongForm([1, 'a'])"));
  }

  // Two tuples of one CLR type keep their own element names.
  [Fact]
  public async Task TuplesOfOneClrTypeKeepTheirOwnPropertyNames()
  {
    using var host = CreateHost();

    Assert.Equal("[{\"a\":1,\"b\":2},{\"c\":1,\"d\":2}]", await ReadAsync(host, "[m.shapeAb(), m.shapeCd()]"));
  }

  [Fact]
  public async Task LabeledTupleIsAnObjectWithLowerCamelNames()
  {
    using var host = CreateHost();

    Assert.Equal("{\"x\":3,\"y\":6}", await ReadAsync(host, "m.scale({ x: 1, y: 2 }, 3)"));
    // Pascal-case properties are not read.
    Assert.Equal("{\"x\":3,\"y\":6}", await ReadAsync(host, "m.scale({ X: 9, Y: 9, x: 1, y: 2 }, 3)"));
    Assert.Contains(
        "Value for property 'x' is required, got undefined",
        (await CatchAsync(host, "m.scale({ X: 1, Y: 2 }, 3)")).Message,
        StringComparison.Ordinal);
  }

  [Fact]
  public async Task LabeledTupleUsesTheRecordPropertyRules()
  {
    using var host = CreateHost();

    Assert.Equal("\"1:null\"", await ReadAsync(host, "m.describeOptional({ x: 1 })"));
    Assert.Equal("\"1:2\"", await ReadAsync(host, "m.describeOptional({ x: 1, y: 2, z: 3 })"));
    Assert.Contains(
        "Value for property 'x' is required, got undefined",
        (await CatchAsync(host, "m.describeOptional({ y: 2 })")).Message,
        StringComparison.Ordinal);
  }

  // An array is an object, so it reaches the property reads and fails there.
  [Theory]
  [InlineData("m.scale(3, 1)", "Value is not an object.")]
  [InlineData("m.scale(null, 1)", "Value is not an object.")]
  [InlineData("m.scale([1, 2], 3)", "Value for property 'x' is required, got undefined")]
  public async Task LabeledTupleRejectsNonObjectsAndArrays(string expression, string message)
  {
    using var host = CreateHost();

    var outcome = await CatchAsync(host, expression);

    Assert.Equal("sync", outcome.Mode);
    Assert.True(outcome.IsError);
    Assert.Contains(message, outcome.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("[1]", 1)]
  [InlineData("[1, 'a', 2]", 3)]
  [InlineData("[]", 0)]
  public async Task WrongArrayLengthNamesTheTupleType(string input, int length)
  {
    using var host = CreateHost();
    var calls = TupleScenariosModule.SwapCalls;

    var outcome = await CatchAsync(host, $"m.swap({input})");

    Assert.Equal("sync", outcome.Mode);
    Assert.Contains(
        $"Expected an array of 2 elements for '(int, string)', but got {length} elements",
        outcome.Message,
        StringComparison.Ordinal);
    Assert.Equal(calls, TupleScenariosModule.SwapCalls);
  }

  [Theory]
  [InlineData("{ 0: 1, 1: 'a' }")]
  [InlineData("'ab'")]
  [InlineData("3")]
  public async Task NonArrayFailsTheArrayConversion(string input)
  {
    using var host = CreateHost();

    Assert.Contains("Value is not an array.", (await CatchAsync(host, $"m.swap({input})")).Message, StringComparison.Ordinal);
  }

  // An element that reads as undefined goes to its codec; a short array is a length error.
  [Fact]
  public async Task UndefinedElementsGoToTheElementCodec()
  {
    using var host = CreateHost();

    Assert.Equal("[\"1:null\",\"1:null\"]", await ReadAsync(host, "[m.describeMaybeText([1, undefined]), m.describeMaybeText([1, null])]"));
    Assert.Contains(
        "Expected an array of 2 elements for '(int, string?)', but got 1 elements",
        (await CatchAsync(host, "m.describeMaybeText([1])")).Message,
        StringComparison.Ordinal);
  }

  [Fact]
  public async Task NullableTupleTakesNullUndefinedAndAnOmittedArgument()
  {
    using var host = CreateHost();

    Assert.Equal("[null,null,[2,3],null]", await ReadAsync(host, "[m.maybe(null), m.maybe(undefined), m.maybe([2, 3]), m.maybe()]"));
  }

  // Eight elements end at the first TRest element; nine go past it.
  [Fact]
  public async Task EightAndNineElementsRoundTrip()
  {
    using var host = CreateHost();

    Assert.Equal("[1,2,3,4,5,6,7,8]", await ReadAsync(host, "m.eight([1, 2, 3, 4, 5, 6, 7, 8])"));
    Assert.Equal("[1,2,3,4,5,6,7,8,9]", await ReadAsync(host, "m.nine([1, 2, 3, 4, 5, 6, 7, 8, 9])"));
    Assert.Contains(
        "Expected an array of 9 elements for '(int, int, int, int, int, int, int, int, int)', but got 8 elements",
        (await CatchAsync(host, "m.nine([1, 2, 3, 4, 5, 6, 7, 8])")).Message,
        StringComparison.Ordinal);
  }

  [Fact]
  public async Task TuplesNestInBothDirections()
  {
    using var host = CreateHost();

    Assert.Equal("[{\"name\":\"a\",\"range\":[1,4]}]", await ReadAsync(host, "m.echoRanges([{ name: 'a', range: [1, 4] }])"));
    Assert.Equal("{\"a\":[1,2],\"b\":null}", await ReadAsync(host, "m.spans()"));
    Assert.Equal(
        "{\"values\":[1,2],\"segment\":{\"name\":\"s\",\"range\":{\"start\":1,\"end\":2}}}",
        await ReadAsync(host, "m.bundle({ values: [1, 2], segment: { name: 's', range: { start: 1, end: 2 } } })"));
  }

  [Fact]
  public async Task TupleCrossesAsARecordFieldPropertyConstantAndAsyncResult()
  {
    using var host = CreateHost();

    Assert.Equal(
        "{\"name\":\"a\",\"range\":{\"start\":1,\"end\":4}}",
        await ReadAsync(host, "m.echoSegment({ name: 'a', range: { start: 1, end: 4 } })"));
    Assert.Equal(
        "[null,{\"start\":1,\"end\":3},null]",
        await ReadAsync(host, "(() => { const before = m.selection; m.selection = { start: 1, end: 3 }; const set = m.selection; m.selection = null; return [before, set, m.selection]; })()"));
    Assert.Equal("{\"major\":1,\"minor\":2}", await ReadAsync(host, "m.version"));
    Assert.Equal("[{\"name\":\"a\",\"range\":[1,4]}]", await ReadAsync(host, "m.listRangesAsync()"));
  }

  [Fact]
  public async Task TupleCrossesAsAModuleEventPayload()
  {
    using var host = CreateHost();

    Assert.Equal(
        "[{\"x\":1,\"y\":2}]",
        await ReadAsync(host, "(() => { const seen = []; m.addListener('moved', value => seen.push(value)); return m.emitMovedAsync(1, 2).then(() => seen); })()"));
  }

  [Fact]
  public async Task TupleCrossesThroughASharedObject()
  {
    using var host = CreateHost();

    Assert.Equal(
        "[{\"width\":2,\"height\":3},{\"width\":4,\"height\":9},{\"width\":1,\"height\":1},[{\"width\":5,\"height\":6}]]",
        await ReadAsync(
            host,
            "(() => { const c = new m.TupleCanvas({ width: 2, height: 3 }); const first = c.size; const scaled = c.scale({ x: 2, y: 3 }); " +
            "c.size = { width: 1, height: 1 }; const set = c.size; const seen = []; c.addListener('resized', value => seen.push(value)); " +
            "return c.resizeAsync(5, 6).then(() => [first, scaled, set, seen]); })()"));
  }

  [Fact]
  public async Task CallbackArgumentListStaysAListAndATupleArgumentIsOneValue()
  {
    using var host = CreateHost();

    Assert.Equal("212", await ReadAsync(host, "m.addWith((...args) => args.length * 100 + args[0] * 10 + args[1])"));
    Assert.Equal("\"1:[1,2]\"", await ReadAsync(host, "m.oneTupleArgument((...args) => args.length + ':' + JSON.stringify(args[0]))"));
    Assert.Equal("\"2:[\\\"a\\\",2]\"", await ReadAsync(host, "m.namedArguments((...args) => args.length + ':' + JSON.stringify(args))"));
    Assert.Equal("\"2:1\"", await ReadAsync(host, "m.tupleResult(([a, b]) => ({ x: b, y: a }))"));
  }

  [Fact]
  public async Task UsageLevelEnumRepresentationStopsAtATuple()
  {
    using var host = CreateHost();

    Assert.Equal("[\"Red:1\",\"none\"]", await ReadAsync(host, "[m.describeColorPair(['Red', 1]), m.describeColorPair(null)]"));
  }

  [Fact]
  public async Task TuplePayloadsDecodeAndEncodeInUnions()
  {
    using var host = CreateHost();

    Assert.Equal(
        "[\"pair:1.5,2\",\"label:abc\",[3,0]]",
        await ReadAsync(host, "[m.describePairOrLabel([1.5, 2]), m.describePairOrLabel('abc'), m.makePair()]"));
    // An array is an object, so Point is tried first and fails on the missing x.
    Assert.Equal(
        "[\"point:1,2\",\"range:1,2\"]",
        await ReadAsync(host, "[m.describePointOrRange({ x: 1, y: 2 }), m.describePointOrRange([1, 2])]"));
    Assert.Equal("\"ab:1,2\"", await ReadAsync(host, "m.describeNamedLists([{ a: 1, b: 2 }])"));
  }

  [Fact]
  public async Task UnionMismatchShowsTuplePayloadsWithTheirNames()
  {
    using var host = CreateHost();

    Assert.Contains(
        "'TuplePointOrRange' expected (double X, double Y) or (double, double), but received string",
        (await CatchAsync(host, "m.describePointOrRange('x')")).Message,
        StringComparison.Ordinal);
  }

  private static ExpoModuleTestHost CreateHost() =>
      ExpoModuleTestHost.Create(ExpoModulesProvider_Expo_ModulesCore_Tests.Register);

  // Runs the expression with `m` bound to the TupleScenarios module, waits for it when it is a
  // promise, and returns JSON.stringify of the result, so one string pins strings, numbers, null,
  // arrays, and objects exactly.
  private static async Task<string> ReadAsync(ExpoModuleTestHost host, string expression)
  {
    var value = await host.EvaluatePromiseAsync(
        $$"""
        (() => {
          const m = globalThis._expoDotnet.modules.TupleScenarios;
          return Promise.resolve({{expression}}).then(result => JSON.stringify(result));
        })()
        """,
        TestContext.Current.CancellationToken
    );
    return CodedErrorModuleTests.ReadString(host, value);
  }

  // Runs the expression and describes the error it throws ("sync") or rejects with ("async").
  private static async Task<ErrorOutcome> CatchAsync(ExpoModuleTestHost host, string expression)
  {
    var value = await host.EvaluatePromiseAsync(
        $$"""
        (() => {
          const m = globalThis._expoDotnet.modules.TupleScenarios;
          const describe = (e, mode) => [
            mode,
            e instanceof Error,
            e && e.name,
            e !== null && typeof e === 'object' && 'code' in e,
            String(e && e.code),
            e && e.message
          ].join('\u001f');
          let result;
          try { result = {{expression}}; } catch (e) { return Promise.resolve(describe(e, 'sync')); }
          return Promise.resolve(result).then(() => 'no error', e => describe(e, 'async'));
        })()
        """,
        TestContext.Current.CancellationToken
    );
    return ErrorOutcome.Parse(CodedErrorModuleTests.ReadString(host, value));
  }


}
