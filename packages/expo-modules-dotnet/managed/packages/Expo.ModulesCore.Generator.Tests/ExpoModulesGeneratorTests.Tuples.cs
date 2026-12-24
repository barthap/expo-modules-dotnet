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
  [InlineData("[JS] public int M((int a, decimal) value) => 0;", "(int a, decimal)", "it names some elements but not all; name every element to cross as an object, or none to cross as an array", "EXPOJSI001", "value")]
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

  private static string TupleCodecDeclaration(string key) =>
      $"private readonly struct {TupleCodecName(key)} : global::Expo.ModulesCore.Codecs.IJavaScriptCodec<{key}>";

  [Fact]
  public void UnlabeledTupleEmitsAnArrayTupleCodec()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public (string, int) Swap((int, string) pair) => (pair.Item2, pair.Item1);"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration("(int, string)"), text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration("(string, int)"), text, StringComparison.Ordinal);
    Assert.Contains("Expected an array of 2 elements for '(int, string)', but got ", text, StringComparison.Ordinal);
    Assert.Contains("runtime.CreateArray(2)", text, StringComparison.Ordinal);
    // A leaf-free tuple has no Release and no release try.
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
    Assert.DoesNotContain("public static void Release((", text, StringComparison.Ordinal);
  }

  [Fact]
  public void LabeledTupleEmitsAnObjectTupleCodecWithLowerCamelNames()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public (double X, double Y) Scale((double X, double Y) point, double factor) => (point.X * factor, point.Y * factor);"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration("(double X, double Y)"), text, StringComparison.Ordinal);
    Assert.Contains("obj.GetProperty(\"x\")", text, StringComparison.Ordinal);
    Assert.Contains("obj.SetProperty(\"y\", ", text, StringComparison.Ordinal);
    Assert.Contains("Value for property 'x' is required, got undefined", text, StringComparison.Ordinal);
    Assert.DoesNotContain("\"X\"", text, StringComparison.Ordinal);
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
  }

  // The long generic form is the same type as tuple syntax, also past the TRest boundary.
  [Fact]
  public void LongFormAndTupleSyntaxShareOneTupleCodec()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public int A(ValueTuple<int, string> value) => 0; [JS] public int B((int, string) value) => 0; " +
        "[JS] public int C(ValueTuple<int, int, int, int, int, int, int, ValueTuple<int, int>> value) => 0; " +
        "[JS] public int D((int, int, int, int, int, int, int, int, int) value) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Equal(1, CountOccurrences(text, TupleCodecDeclaration("(int, string)")));
    Assert.Equal(1, CountOccurrences(text, TupleCodecDeclaration("(int, int, int, int, int, int, int, int, int)")));
  }

  // Two shapes of one CLR type keep two codecs: names (also the default names Item1 and Item2,
  // which Roslyn marks as explicit) and nullable reference annotations are part of the key.
  [Fact]
  public void TupleNamesGiveSeparateTupleCodecs()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public (int A, int B) Ab() => (1, 2); [JS] public (int C, int D) Cd() => (1, 2); " +
        "[JS] public (int, int) Plain() => (1, 2); [JS] public (int Item1, int Item2) Items() => (1, 2);"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    foreach (var key in new[] { "(int A, int B)", "(int C, int D)", "(int, int)", "(int Item1, int Item2)" })
    {
      Assert.Equal(1, CountOccurrences(text, TupleCodecDeclaration(key)));
    }
    Assert.Contains("obj.SetProperty(\"a\", ", text, StringComparison.Ordinal);
    Assert.Contains("obj.SetProperty(\"c\", ", text, StringComparison.Ordinal);
    Assert.Contains("obj.SetProperty(\"item1\", ", text, StringComparison.Ordinal);
  }

  [Fact]
  public void TupleNullableAnnotationsGiveSeparateTupleCodecs()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public int M((string A, int B) one, (string? A, int B) two) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration("(string A, int B)"), text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration("(string? A, int B)"), text, StringComparison.Ordinal);
    Assert.Contains("NullableReferenceCodec<string, StringCodec>", text, StringComparison.Ordinal);
  }

  [Fact]
  public void TupleNamesInsideAListGiveSeparateOuterTupleCodecs()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public int M((IReadOnlyList<(int X, int Y)> L, int N) one, (IReadOnlyList<(int A, int B)> L, int N) two) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration("(global::System.Collections.Generic.IReadOnlyList<(int X, int Y)> L, int N)"), text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration("(global::System.Collections.Generic.IReadOnlyList<(int A, int B)> L, int N)"), text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration("(int X, int Y)"), text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration("(int A, int B)"), text, StringComparison.Ordinal);
  }

  // Generated record codecs accept a generic record. The tuple codecs rely on it for a record such
  // as Box<(int A, int B)>, and no other test covers a generic record.
  [Fact]
  public void GenericRecordHasARecordCodec()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Box<T>(T Value);",
        "[JS] public Box<int> Echo(Box<int> box) => box;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains("IJavaScriptCodec<global::Expo.TestModules.Box<int>>", GeneratedText(result), StringComparison.Ordinal);
  }

  // RecordTypeName keeps tuple names, so a generic record over two tuple shapes has two codecs.
  [Fact]
  public void GenericRecordOverTwoTupleShapesHasTwoRecordCodecs()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Box<T>(T Value);",
        "[JS] public Box<(int A, int B)> Ab() => new((1, 2)); [JS] public Box<(int C, int D)> Cd() => new((1, 2));"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains("IJavaScriptCodec<global::Expo.TestModules.Box<(int A, int B)>>", text, StringComparison.Ordinal);
    Assert.Contains("IJavaScriptCodec<global::Expo.TestModules.Box<(int C, int D)>>", text, StringComparison.Ordinal);
  }

  [Fact]
  public void NineLabeledTuplesThatDifferInTheLastNameHaveTwoTupleCodecs()
  {
    const string first = "(int A1, int A2, int A3, int A4, int A5, int A6, int A7, int A8, int A9)";
    const string second = "(int A1, int A2, int A3, int A4, int A5, int A6, int A7, int A8, int Z9)";
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        $"[JS] public int M({first} one, {second} two) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration(first), text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration(second), text, StringComparison.Ordinal);
    Assert.Contains("obj.GetProperty(\"z9\")", text, StringComparison.Ordinal);
  }

  // The codec type name is a fixed-length digest of the key, so a long key cannot pass the
  // 512-character identifier limit (CS0645). A long containing class gives each element a fully
  // qualified name of about 100 characters, so the key has about 900.
  [Fact]
  public void LongTupleTypeNamesKeepAFixedLengthTupleCodecName()
  {
    const string holder = "AnUnusuallyLongContainingTypeNameForTupleElementRecordsThatKeepsGoing";
    var records = string.Join(" ", Enumerable.Range(1, 9).Select(index => $"public sealed record R{index}(int V);"));
    var elements = string.Join(", ", Enumerable.Range(1, 9).Select(index => $"global::Expo.TestModules.{holder}.R{index}"));
    var source = ModuleSource(
        $"public static class {holder} {{ {records} }}",
        $"[JS] public ({elements}) Echo(({elements}) value) => value;");

    var result = GeneratorTestHost.Run(source);

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id == "CS0645");
    var key = "(" + elements + ")";
    Assert.Contains(TupleCodecDeclaration(key), GeneratedText(result), StringComparison.Ordinal);
  }

  [Fact]
  public void SameTupleInTwoModulesIsEmittedOnce()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("First")]
        public sealed partial class FirstModule { [JS] public (int A, int B) M() => (1, 2); }

        [ExpoModule("Second")]
        public sealed partial class SecondModule { [JS] public (int A, int B) M() => (1, 2); }
        """);

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Equal(1, CountOccurrences(GeneratedText(result), TupleCodecDeclaration("(int A, int B)")));
  }

  // A record from another assembly keeps its tuple names, so its tuple field crosses as an object.
  [Fact]
  public void ReferencedAssemblyRecordKeepsItsTupleNames()
  {
    var reference = GeneratorTestHost.CompileReference(
        "namespace Ref; public sealed record Seg(string Name, (int Start, int End) Range);",
        "Tuples.Ref");
    var result = GeneratorTestHost.Run(
        ModuleSource(string.Empty, "[JS] public Ref.Seg Echo(Ref.Seg segment) => segment;"),
        additionalReferences: new[] { reference });

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration("(int Start, int End)"), text, StringComparison.Ordinal);
    Assert.Contains("obj.GetProperty(\"start\")", text, StringComparison.Ordinal);
  }

  // Elements are read and built by position, and locals are item<n>, so element
  // names never need escaping and never clash with generated locals.
  [Fact]
  public void TupleElementNamesNeedNoEscaping()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public (int Value, string Obj, bool @class) Echo((int Value, string Obj, bool @class) value) => value;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains("obj.GetProperty(\"value\")", text, StringComparison.Ordinal);
    Assert.Contains("obj.GetProperty(\"class\")", text, StringComparison.Ordinal);
  }

  // A usage-level [JSEnum] reaches a Nullable<T> inner type but stops at a tuple, so the enum
  // element keeps its type's string representation.
  [Fact]
  public void UsageLevelEnumRepresentationStopsAtATuple()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public enum Color { Red, Green }",
        "[JS] public string M([JSEnum(EnumRepresentation.Number)] (Color, int)? pair) => string.Empty;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    // EnumCodecName is the existing helper in ExpoModulesGeneratorTests.Enums.cs.
    Assert.Contains($"{EnumCodecName("Color", "global::Expo.TestModules.Color")}.Decode(", text, StringComparison.Ordinal);
    Assert.DoesNotContain("NumberEnumCodec<global::Expo.TestModules.Color>", text, StringComparison.Ordinal);
  }

  // The emitted partial reproduces the authored delegate type, so the payload keeps its names.
  [Fact]
  public void TypedEventTuplePayloadKeepsItsNames()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[Event] public partial Func<(int X, int Y), Task> OnMoved { get; }"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains("global::System.Func<(int X, int Y), global::System.Threading.Tasks.Task>", text, StringComparison.Ordinal);
    Assert.Contains(TupleCodecDeclaration("(int X, int Y)"), text, StringComparison.Ordinal);
  }

  // Names on a callback's TArgs have no effect; an element of TArgs that is a tuple is a value.
  [Fact]
  public void TupleElementOfCallbackArgumentsIsOneValue()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public string M(JavaScriptCallback<ValueTuple<(int X, int Y)>, string> body) => string.Empty;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains($"ValueTupleCodec<(int X, int Y), {TupleCodecName("(int X, int Y)")}>", GeneratedText(result), StringComparison.Ordinal);
  }


  // A tuple holds leaves when an element does. Its codec releases each leaf-bearing element through
  // the element codec, attempting every one, and a failed decode releases the elements it decoded.
  [Theory]
  [InlineData("(global::Expo.ModulesCore.ArrayBuffer, int)", "(ArrayBuffer, int)")]
  [InlineData("(global::Expo.ModulesCore.ArrayBuffer Data, int Count)", "(ArrayBuffer Data, int Count)")]
  public void LeafBearingTupleReleasesEachLeafElement(string key, string written)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        $"[JS] public {written} Echo({written} pair) => pair;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result).Replace("\r\n", "\n", StringComparison.Ordinal);
    var codec = TupleCodecName(key);
    var start = text.IndexOf($"private readonly struct {codec}", StringComparison.Ordinal);
    Assert.True(start >= 0);
    var body = text[start..text.IndexOf("\n  }\n", start, StringComparison.Ordinal)];
    Assert.Contains($"public static void Release({key} value)", body, StringComparison.Ordinal);
    Assert.Contains("CodecRelease.Release<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>(value.Item1, ref __expoReleaseFailures);", body, StringComparison.Ordinal);
    Assert.DoesNotContain("value.Item2, ref", body, StringComparison.Ordinal);
    // A tuple is a value type: no null guard.
    Assert.DoesNotContain("if (value is null)", body, StringComparison.Ordinal);
    // A failed decode releases the elements it already decoded, in both Decode overloads.
    Assert.Equal(2, CountOccurrences(body, "catch\n"));
    // Generated glue releases the decoded argument and the result through the tuple codec.
    Assert.Contains($"CodecRelease.Release<{key}, {codec}>(", text, StringComparison.Ordinal);
  }

  // A shared object is registry-owned, so a tuple over one emits no release.
  [Fact]
  public void TupleOverASharedObjectEmitsNoRelease()
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource(
        "[JS] public Entry() { } [JS] public (Entry, int) Echo((Entry, int) pair) => pair;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain("CodecRelease", GeneratedText(result), StringComparison.Ordinal);
  }

  // A property whose tuple holds a callback gets the callback rule before codec resolution, so the
  // partly named tuple below reports only EXPOJSI015, not EXPOJSI039 as well.
  [Fact]
  public void PropertyTupleWithACallbackReportsOnlyThePropertyDiagnostic()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public (int a, JavaScriptCallback<int>) Bad { get; set; }"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI015" }, GeneratorDiagnosticIds(result));
  }

  // The event payload check runs before codec resolution and returns first.
  [Theory]
  [InlineData("(int a, JavaScriptCallback<ValueTuple, int>)", "it contains JavaScriptCallback, which is decode-only")]
  [InlineData("(JavaScriptValue? V, int N)", "it applies a nullable annotation to a transfer-sensitive wrapper")]
  public void EventTuplePayloadGetsTheEventReason(string payload, string reason)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        $"[Event] public partial Func<{payload}, Task> OnBad {{ get; }}"));

    AssertNoCompilerErrors(result);
    var diagnostic = Assert.Single(result.GeneratorDiagnostics!);
    Assert.Equal("EXPOJSI019", diagnostic.Id);
    Assert.EndsWith(reason, diagnostic.GetMessage(), StringComparison.Ordinal);
  }

  // Any other invalid tuple payload passes EXPOJSI039 through with the event diagnostic.
  [Fact]
  public void InvalidTupleEventPayloadReportsEXPOJSI039AndTheEventDiagnostic()
  {
    var module = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[Event] public partial Func<(int a, int), Task> OnBad { get; }"));
    var shared = GeneratorTestHost.Run(SharedObjectMemberSource(
        "[Event] public partial Func<(int a, int), Task> OnBad { get; }"));

    AssertNoCompilerErrors(module);
    Assert.Equal(new[] { "EXPOJSI039", "EXPOJSI019" }, GeneratorDiagnosticIds(module));
    AssertNoCompilerErrors(shared);
    Assert.Equal(new[] { "EXPOJSI039", "EXPOJSI027" }, GeneratorDiagnosticIds(shared));
  }

  // A tuple default is default(T); a JavaScriptValue element of it is C# null, which
  // JavaScriptValueCodec.Encode rejects, as for a record struct that holds one.
  [Fact]
  public void RecordFieldTupleThatHoldsAJavaScriptValueCannotHaveADefault()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Holder((JavaScriptValue V, int N) Pair = default);",
        "[JS] public int M(Holder holder) => 0;"));

    AssertNoCompilerErrors(result);
    var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI007");
    Assert.Equal(
        "Record 'Holder' field 'Pair' of type '(global::Expo.JSI.JavaScriptValue V, int N)' cannot have a default value because the type holds a JavaScriptValue",
        diagnostic.GetMessage());
  }

  private static string TupleUnion(string cases, string declarations = "") =>
      declarations + " [Union] public abstract record Pick { " + cases + " }";

  [Fact]
  public void TuplePayloadsAreUnionCasesOfKindObject()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        TupleUnion("public sealed record Pair((double, double) Value) : Pick; public sealed record Label(string Value) : Pick; " +
                   "public sealed record Point((double X, double Y) Value) : Pick;"),
        "[JS] public Pick Echo(Pick value) => value;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains(TupleCodecDeclaration("(double, double)"), text, StringComparison.Ordinal);
    // EmitUnionCodec passes the payload names as a string array to UnionCaseMismatchException.
    Assert.Contains("new[] { \"(double, double)\", \"string\", \"(double X, double Y)\" }", text, StringComparison.Ordinal);
  }

  // EXPOJSI031 compares payload types with SymbolEqualityComparer.Default: the long form is the same
  // type, different names are different types.
  [Theory]
  [InlineData("public sealed record A((int, int) Value) : Pick; public sealed record B(ValueTuple<int, int> Value) : Pick;", "EXPOJSI031")]
  [InlineData("public sealed record A((int X, int Y) Value) : Pick; public sealed record B((int A, int B) Value) : Pick;", null)]
  public void DuplicateTuplePayloadsCompareByTypeAndNames(string cases, string? expected)
  {
    var result = GeneratorTestHost.Run(ModuleSource(TupleUnion(cases), "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(expected is null ? Array.Empty<string>() : new[] { expected }, GeneratorDiagnosticIds(result));
  }

  // Unreachable rules 6, 7, 8, and 10 for tuple payloads. Each later case decodes only values that
  // the earlier case also decodes.
  [Theory]
  [InlineData("public sealed record A((JavaScriptValue X, JavaScriptValue Y) Value) : Pick; public sealed record B(Xy Value) : Pick;")]
  [InlineData("public sealed record A(IReadOnlyList<JavaScriptValue> Value) : Pick; public sealed record B((int, int) Value) : Pick;")]
  [InlineData("public sealed record A(IReadOnlyList<int> Value) : Pick; public sealed record B((int, int) Value) : Pick;")]
  [InlineData("public sealed record A(IReadOnlyList<int?> Value) : Pick; public sealed record B((int, int) Value) : Pick;")]
  [InlineData("public sealed record A((int X, int Y) Value) : Pick; public sealed record B((int X, int Y, string Z) Value) : Pick;")]
  [InlineData("public sealed record A((int X, int Y) Value) : Pick; public sealed record B(Xy Value) : Pick;")]
  [InlineData("public sealed record A(Xy Value) : Pick; public sealed record B((int X, int Y) Value) : Pick;")]
  [InlineData("public sealed record A((int X, int? Y) Value) : Pick; public sealed record B((int X, int Y) Value) : Pick;")]
  [InlineData("public sealed record A((int, int?) Value) : Pick; public sealed record B((int, int) Value) : Pick;")]
  [InlineData("public sealed record A((JavaScriptValue, int) Value) : Pick; public sealed record B((string, int) Value) : Pick;")]
  public void LaterTupleCaseThatTheEarlierCaseAlwaysTakesIsUnreachable(string cases)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        TupleUnion(cases, "public sealed record Xy(int X, int Y);"),
        "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI032" }, GeneratorDiagnosticIds(result));
    Assert.Contains("'B'", result.GeneratorDiagnostics![0].GetMessage(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("public sealed record A(IReadOnlyList<string> Value) : Pick; public sealed record B((int, int) Value) : Pick;")]
  [InlineData("public sealed record A((int, int) Value) : Pick; public sealed record B((int, int, int) Value) : Pick;")]
  [InlineData("public sealed record A((double X, double Y) Value) : Pick; public sealed record B((double, double) Value) : Pick;")]
  [InlineData("public sealed record A((int X, int Y) Value) : Pick; public sealed record B((int X, string Y) Value) : Pick;")]
  [InlineData("public sealed record A((int, int) Value) : Pick; public sealed record B((int, int?) Value) : Pick;")]
  [InlineData("public sealed record A(IReadOnlyList<(int X, int Y)> Value) : Pick; public sealed record B(IReadOnlyList<(int A, int B)> Value) : Pick;")]
  public void LaterTupleCaseThatCanStillBeChosenIsReachable(string cases)
  {
    var result = GeneratorTestHost.Run(ModuleSource(TupleUnion(cases), "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Empty(GeneratorDiagnosticIds(result));
  }

  // An invalid tuple in a payload reports only EXPOJSI030 for the case, once per union declaration,
  // also when no member uses the union. The tuple can be the payload, in a list, or in a record field.
  [Theory]
  [InlineData("public sealed record Bad((int a, int) Value) : Pick;")]
  [InlineData("public sealed record Bad(IReadOnlyList<(int a, int)> Value) : Pick;")]
  [InlineData("public sealed record Bad(Holder Value) : Pick;")]
  public void InvalidTupleInAUnionPayloadIsAnInvalidCase(string badCase)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        TupleUnion(badCase + " public sealed record Text(string Value) : Pick;", "public sealed record Holder((int a, int) Pair);"),
        "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI030" }, GeneratorDiagnosticIds(result));
    Assert.Equal(
        "Type 'Expo.TestModules.Pick.Bad' is not a valid case of union 'Expo.TestModules.Pick': its payload holds tuple '(int a, int)', which cannot cross to JavaScript: it names some elements but not all; name every element to cross as an object, or none to cross as an array",
        result.GeneratorDiagnostics![0].GetMessage());
  }

  [Fact]
  public void UsedUnionWithAnInvalidTuplePayloadReportsNoEXPOJSI039()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        TupleUnion("public sealed record Bad((int a, int) Value) : Pick; public sealed record Text(string Value) : Pick;"),
        "[JS] public int M(Pick value) => 0;"));

    AssertNoCompilerErrors(result);
    var ids = GeneratorDiagnosticIds(result);
    Assert.Single(ids, id => id == "EXPOJSI030");
    Assert.Contains("EXPOJSI001", ids);
    Assert.DoesNotContain("EXPOJSI039", ids);
  }
}
