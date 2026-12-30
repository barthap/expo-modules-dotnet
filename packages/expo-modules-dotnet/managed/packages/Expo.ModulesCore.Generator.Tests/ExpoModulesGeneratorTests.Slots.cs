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
            "[JS] public double P { get; set; }"),
        buildProperties: new Dictionary<string, string> { ["ExpoModulesTestAllValueSlots"] = value });

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    // The enum codec always has its slot members, so only the glue is searched.
    var glue = GeneratedText(result);
    glue = glue[glue.IndexOf("  private static global::Expo.JSI.JavaScriptObject Register", StringComparison.Ordinal)..];
    foreach (var plain in new[] { "SlotKind[] { NumberCodec", "StringCodec>.SlotKind", ".AcceptsUndefined", ".DecodeArgument(", ".EncodeResult(", "JavaScriptResult.Undefined" })
    {
      Assert.Equal(!enabled, glue.Contains(plain, StringComparison.Ordinal));
    }
    Assert.Equal(enabled, glue.Contains($"new {Kind}[] {{ {Kind}.Value, {Kind}.Value, {Kind}.Value }},", StringComparison.Ordinal));
  }
}
