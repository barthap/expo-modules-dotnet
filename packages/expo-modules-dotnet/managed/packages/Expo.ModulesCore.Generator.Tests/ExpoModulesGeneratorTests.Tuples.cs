using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  // A tuple that has no clear JavaScript shape is a build error at the position that uses it, with
  // a reason that says what to change. The position still reports its own unsupported-type error.
  [Theory]
  [InlineData("[JS] public int M(ValueTuple value) => 0;", "System.ValueTuple", "it has no elements; a tuple value needs two or more", "EXPOJSI001", "value")]
  [InlineData("[JS] public ValueTuple<int> M() => default;", "System.ValueTuple<int>", "it has one element; a tuple value needs two or more", "EXPOJSI002", "M")]
  [InlineData("[JS] public int M((int a, int) value) => 0;", "(int a, int)", "it names some elements but not all; name every element to cross as an object, or none to cross as an array", "EXPOJSI001", "value")]
  [InlineData("[JS] public int M((int Width, int width) value) => 0;", "(int Width, int width)", "elements 'Width' and 'width' both cross to JavaScript as \"width\"", "EXPOJSI001", "value")]
  public void InvalidTupleReportsEXPOJSI039AndThePositionDiagnostic(
      string member, string tuple, string reason, string positionId, string locationText)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI039", positionId }, GeneratorDiagnosticIds(result));
    var diagnostic = result.GeneratorDiagnostics![0];
    Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    Assert.Equal($"Tuple '{tuple}' cannot cross to JavaScript: {reason}", diagnostic.GetMessage());
    Assert.Equal(locationText, diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
  }

  // A record is resolved again at each use, so its invalid tuple field is found twice. The
  // provider reports an equal EXPOJSI039 once, at the field.
  [Fact]
  public void InvalidTupleInARecordFieldUsedTwiceReportsOnce()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Holder((int a, int) Pair);",
        "[JS] public int M(Holder holder) => 0; [JS] public int N(Holder holder) => 0;"));

    AssertNoCompilerErrors(result);
    var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI039");
    Assert.Equal("Pair", diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan));
  }

  // An element type with no codec reports only the position diagnostic, and System.Tuple and
  // KeyValuePair stay unsupported types.
  [Theory]
  [InlineData("[JS] public int M((int, decimal) value) => 0;")]
  [InlineData("[JS] public int M(System.Tuple<int, int> value) => 0;")]
  [InlineData("[JS] public int M(KeyValuePair<string, int> value) => 0;")]
  public void TupleLikeTypesWithoutACodecReportOnlyThePositionDiagnostic(string member)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI001" }, GeneratorDiagnosticIds(result));
  }

  // TArgs of a callback is an argument list, not a value: zero and one elements stay valid, and
  // names on it are ignored.
  [Fact]
  public void CallbackArgumentListsAreNotTupleValues()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public int M(JavaScriptCallback<ValueTuple, int> a, JavaScriptCallback<ValueTuple<int>, int> b, JavaScriptCallback<(string Path, int Size), int> c, JavaScriptCallback<(int a, int), int> d) => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Empty(GeneratorDiagnosticIds(result));
  }

  // The codec type name of a tuple shape: the first 16 bytes of the SHA-256 of the key's UTF-8
  // bytes, as uppercase hex. The key is the codec type-argument text of the tuple.
  private static string TupleCodecName(string key) =>
      "TupleCodec_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 16);
}
