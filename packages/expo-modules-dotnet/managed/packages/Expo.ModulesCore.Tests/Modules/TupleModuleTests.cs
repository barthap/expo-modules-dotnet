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
