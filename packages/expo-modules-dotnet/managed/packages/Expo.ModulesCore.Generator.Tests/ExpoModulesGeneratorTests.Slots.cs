using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// The signatures and the results of generated host functions.
// @ref docs/specs/modules-core-functions.md "Generated Functions Declare A Signature"
public sealed partial class ExpoModulesGeneratorTests
{
  private const string Kind = "global::Expo.JSI.JavaScriptSlotKind";
  private const string SlotDeclarations =
      "public enum Mode { Slow, Fast } public sealed record Point(int X);";

  // A plain type passes the kind of its codec. A default accepts only undefined, so an explicit null
  // of a parameter that is not nullable still reaches the codec, which makes its error.
  [Theory]
  [InlineData("[JS] public void M() { }", "")]
  [InlineData("[JS] public void M(bool a, double b, string c) { }", "BoolCodec.SlotKind, NumberCodec<double>.SlotKind, StringCodec.SlotKind")]
  [InlineData("[JS] public void M(System.Guid a, System.TimeSpan b, System.Uri c, System.DateTimeOffset d) { }", "GuidCodec.SlotKind, TimeSpanCodec.SlotKind, UriCodec.SlotKind, DateTimeOffsetCodec.SlotKind")]
  [InlineData("[JS] public void M([JSEnum(EnumRepresentation.Number)] Mode a) { }", "NumberEnumCodec<global::Expo.TestModules.Mode>.SlotKind")]
  [InlineData("[JS] public void M(int? a, string? b) { }", "NullableCodec<int, NumberCodec<int>>.SlotKind, NullableReferenceCodec<string, StringCodec>.SlotKind")]
  [InlineData("[JS] public void M(int a = 1, string? b = null) { }", "NumberCodec<int>.SlotKind | " + Kind + ".AcceptsUndefined, NullableReferenceCodec<string, StringCodec>.SlotKind | " + Kind + ".AcceptsUndefined")]
  [InlineData("[JS] public void M(Point a, Point? b, Point? c = null) { }", Kind + ".Value, " + Kind + ".Value, " + Kind + ".Value | " + Kind + ".AcceptsUndefined")]
  [InlineData("[JS] public void M(ArrayBuffer a, IReadOnlyList<int> b, System.Span<byte> c) { }", Kind + ".Value, " + Kind + ".Value, " + Kind + ".Value")]
  [InlineData("[JS] public Task M(int a, Point b) => Task.CompletedTask;", "NumberCodec<int>.SlotKind, " + Kind + ".Value")]
  public void HostFunctionSignatureNamesTheKindOfEachParameter(string member, string kinds)
  {
    var result = GeneratorTestHost.Run(ModuleSource(SlotDeclarations, member));
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var list = kinds.Length == 0 ? "{  }" : $"{{ {kinds} }}";
    Assert.Contains($"new {Kind}[] {list},", GeneratedText(result), StringComparison.Ordinal);
  }

  // The kind of a field comes from its codec. A nullable form reads and writes null without a
  // JavaScript value, also for a type without a plain form.
  // @ref docs/specs/modules-core-records-and-enums.md "Record Fields Cross In One Call"
  [Theory]
  [InlineData("bool Field", "BoolCodec.FieldKind")]
  [InlineData("Mode Field = Mode.Fast", "ModeEnumCodec_0067006C006F00620061006C003A003A004500780070006F002E0054006500730074004D006F00640075006C00650073002E004D006F00640065.FieldKind | " + Kind + ".AcceptsUndefined")]
  [InlineData("Point Field", Kind + ".Value")]
  [InlineData("Point Field = null!", Kind + ".Value | " + Kind + ".AcceptsUndefined")]
  [InlineData("System.Collections.Generic.IReadOnlyList<int> Field", Kind + ".Value")]
  [InlineData("Expo.JSI.JavaScriptValue Field", Kind + ".Value")]
  public void RecordSchemaNamesTheKindOfEachField(string field, string kind)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        SlotDeclarations + $" public sealed record Holder({field});",
        "[JS] public Holder M(Holder holder) => holder;"));
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    Assert.Contains($"JavaScriptRecordField(\"field\", {kind}));", GeneratedText(result), StringComparison.Ordinal);
  }

  [Fact]
  public void NullableRecordFieldWithoutAPlainFormUsesTheSlotMembersOfItsCodec()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        SlotDeclarations + " public sealed record Holder(Point? Field);",
        "[JS] public Holder M(Holder holder) => holder;"));
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result).ReplaceLineEndings("\n");
    var codec = $"NullableReferenceCodec<global::Expo.TestModules.Point, {RecordCodecName("Point", "global::Expo.TestModules.Point")}>";
    Assert.Contains($"JavaScriptRecordField(\"field\", {codec}.FieldKind));", source, StringComparison.Ordinal);
    Assert.Contains($"var field = {codec}.DecodeArgument(__expoFields, 0, runtime, context);", source, StringComparison.Ordinal);
    // The nested encode can run a setter, so the properties before it are set first.
    Assert.Contains($"__expoWriter.Flush();\n        __expoWriter.Add({codec}.EncodeResult(value.Field, runtime, context));", source, StringComparison.Ordinal);
  }

  // Only a record that can have plain text needs memory for it.
  [Theory]
  [InlineData("double A, int? B, bool C, Point D", false)]
  [InlineData("double A, string B", true)]
  [InlineData("System.Guid? A", true)]
  [InlineData("Mode A", true)]
  public void RecordCodecHasTextMemoryOnlyForPlainText(string fields, bool hasText)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        SlotDeclarations + $" public sealed record Holder({fields});",
        "[JS] public int M(Holder holder) => 0;"));
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    Assert.Equal(hasText, GeneratedText(result).Contains("stackalloc byte[", StringComparison.Ordinal));
  }

  // The switch of the test projects: each argument and each result crosses as a JavaScript value, so
  // the same tests also run the code that a value of the wrong type takes.
  // @ref docs/specs/hermes-testhost.md "All-Value Slots Test Switch"
  [Theory]
  [InlineData("true", true)]
  [InlineData("True", true)]
  [InlineData("false", false)]
  [InlineData("", false)]
  public void AllValueSlotsSwitchLeavesNoPlainSlot(string value, bool enabled)
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            SlotDeclarations,
            "[JS] public string M(int a, string? b, Mode c = Mode.Fast) => \"\"; " +
            "[JS] public void N() { } " +
            "[JS] public double P { get; set; } " +
            "[JS] public Point Q(Point point) => point;"),
        buildProperties: new Dictionary<string, string> { ["ExpoModulesTestAllValueSlots"] = value });

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    // The enum codec always has its slot members, so only the glue is searched.
    var glue = GeneratedText(result);
    Assert.Contains($"JavaScriptRecordField(\"x\", {(enabled ? $"{Kind}.Value" : "NumberCodec<int>.FieldKind")}));", glue, StringComparison.Ordinal);
    Assert.Equal(enabled, glue.Contains("NumberCodec<int>.Decode(__expoFields.GetValue(0), runtime, context)", StringComparison.Ordinal));
    Assert.Equal(enabled, glue.Contains("FromValue(NumberCodec<int>.Encode(value.X, runtime, context))", StringComparison.Ordinal));
    glue = glue[glue.IndexOf("  private static global::Expo.JSI.JavaScriptObject Register", StringComparison.Ordinal)..];
    foreach (var plain in new[] { "SlotKind[] { NumberCodec", "StringCodec>.SlotKind", ".AcceptsUndefined", ".DecodeArgument(", ".EncodeResult(", "JavaScriptResult.Undefined" })
    {
      Assert.Equal(!enabled, glue.Contains(plain, StringComparison.Ordinal));
    }
    Assert.Equal(enabled, glue.Contains($"new {Kind}[] {{ {Kind}.Value, {Kind}.Value, {Kind}.Value }},", StringComparison.Ordinal));
  }
}
