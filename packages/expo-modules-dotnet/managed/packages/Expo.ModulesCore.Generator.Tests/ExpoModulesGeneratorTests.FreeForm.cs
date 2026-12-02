using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  private const string ListOfObject = "global::System.Collections.Generic.IReadOnlyList<object?>";
  private const string DictionaryOfObject = "global::System.Collections.Generic.Dictionary<string, object?>";
  private const string ReadOnlyDictionaryOfObject = "global::System.Collections.Generic.IReadOnlyDictionary<string, object?>";

  // A free-form argument is an ordinary typed argument of a direct call: a static codec call per
  // argument, a direct call of the authored method, no argument container, and no release code.
  [Fact]
  public void FreeFormParameterKeepsTheDirectCallPath()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public object? Foo(object? value, IReadOnlyDictionary<string, object?> bag) => value;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains("NullableReferenceCodec<object, FreeFormValueCodec>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)", text, StringComparison.Ordinal);
    Assert.Contains("FreeFormDictionaryCodec.Decode(arguments.GetValue(1), runtime, __expoRuntimeContext)", text, StringComparison.Ordinal);
    Assert.Contains("module.Foo(__expoArg0, __expoArg1)", text, StringComparison.Ordinal);
    Assert.Contains("NullableReferenceCodec<object, FreeFormValueCodec>.Encode(", text, StringComparison.Ordinal);
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
    Assert.DoesNotContain("object?[]", text, StringComparison.Ordinal);
    Assert.DoesNotContain("System.Reflection", text, StringComparison.Ordinal);
    Assert.DoesNotContain("MethodInfo", text, StringComparison.Ordinal);
    Assert.DoesNotContain("DynamicInvoke", text, StringComparison.Ordinal);
    Assert.DoesNotContain("Activator", text, StringComparison.Ordinal);
    Assert.DoesNotContain("MakeGenericType", text, StringComparison.Ordinal);
    Assert.DoesNotContain("Type.GetType", text, StringComparison.Ordinal);
    Assert.DoesNotContain("Json", text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("[JS] public int M(object value) => 0;", "FreeFormValueCodec.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(IReadOnlyList<object?> value) => 0;", "FreeFormListCodec.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(IReadOnlyDictionary<string, object?> value) => 0;", "FreeFormDictionaryCodec.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(Dictionary<string, object?> value) => 0;", "FreeFormDictionaryCodec.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(IReadOnlyList<object?>? value) => 0;", "NullableReferenceCodec<" + ListOfObject + ", FreeFormListCodec>.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(Dictionary<string, object?>? value) => 0;", "NullableReferenceCodec<" + DictionaryOfObject + ", FreeFormDictionaryCodec>.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(IReadOnlyDictionary<string, object?>? value) => 0;", "NullableReferenceCodec<" + ReadOnlyDictionaryOfObject + ", FreeFormDictionaryCodec>.Decode(arguments.GetValue(0)")]
  [InlineData("[JS] public int M(IReadOnlyList<IReadOnlyDictionary<string, object?>> value) => 0;", "JavaScriptArrayCodec<" + ReadOnlyDictionaryOfObject + ", FreeFormDictionaryCodec>.DecodeToArray(arguments.GetValue(0)")]
  [InlineData("[JS] public IReadOnlyList<object?> M() => null!;", "FreeFormListCodec.Encode(")]
  [InlineData("[JS] public Task<object?> M() => null!;", "NullableReferenceCodec<object, FreeFormValueCodec>.Encode(")]
  [InlineData("[JS] public object? Value { get; set; }", "NullableReferenceCodec<object, FreeFormValueCodec>.Decode(arguments.GetValue(0)")]
  public void FreeFormTypesUseTheFreeFormCodecs(string member, string expected)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(expected, text, StringComparison.Ordinal);
    Assert.DoesNotContain("NullableReadOnlyListCodec", text, StringComparison.Ordinal);
    Assert.DoesNotContain("NullableDictionaryCodec", text, StringComparison.Ordinal);
    Assert.DoesNotContain("NullableReadOnlyDictionaryCodec", text, StringComparison.Ordinal);
    Assert.DoesNotContain("JavaScriptArrayCodec<object", text, StringComparison.Ordinal);
    Assert.DoesNotContain("JavaScriptDictionaryCodec<object", text, StringComparison.Ordinal);
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
  }

  // Record fields, callback arguments and results, and event payloads reach the free-form codecs
  // through the existing composite paths.
  [Fact]
  public void FreeFormTypesComposeInRecordsCallbacksAndEvents()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Settings(string Name, object? Extra, IReadOnlyList<object?> Tags);",
        "[JS] public Settings Echo(Settings settings) => settings; " +
        "[JS] public int Call(JavaScriptCallback<ValueTuple<object?>, object?> callback) => 0; " +
        "[Event] public partial Func<IReadOnlyDictionary<string, object?>, Task> OnBag { get; } " +
        "[JS] [Constant] public object? Defaults => null;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains("NullableReferenceCodec<object, FreeFormValueCodec>", text, StringComparison.Ordinal);
    Assert.Contains("FreeFormListCodec", text, StringComparison.Ordinal);
    Assert.Contains("emitter.EmitAsync<FreeFormDictionaryCodec, " + ReadOnlyDictionaryOfObject + ">(", text, StringComparison.Ordinal);
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
  }

  // A free-form container can hold null at any depth, so a list or dictionary of non-nullable
  // object in a nullable-enabled context has no codec. dynamic, object[] and List<object?> keep
  // their unsupported-type diagnostics.
  [Theory]
  [InlineData("[JS] public int M(IReadOnlyList<object> value) => 0;", "EXPOJSI001")]
  [InlineData("[JS] public int M(Dictionary<string, object> value) => 0;", "EXPOJSI001")]
  [InlineData("[JS] public int M(dynamic value) => 0;", "EXPOJSI001")]
  [InlineData("[JS] public int M(object[] value) => 0;", "EXPOJSI001")]
  [InlineData("[JS] public List<object?> M() => null!;", "EXPOJSI002")]
  [InlineData("[JS] public int M(IReadOnlyList<dynamic> value) => 0;", "EXPOJSI001")]
  public void UntypedShapesStayUnsupported(string member, string id)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { id }, GeneratorDiagnosticIds(result));
    Assert.DoesNotContain("FreeForm", GeneratedText(result), StringComparison.Ordinal);
  }

  // In a nullable-oblivious context an unannotated object element is free-form.
  [Fact]
  public void ObliviousObjectElementIsFreeForm()
  {
    var result = GeneratorTestHost.Run(
        """
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Oblivious")]
        public sealed partial class ObliviousModule : Module
        {
          public ObliviousModule(DotnetRuntimeContext context) : base(context) {}

          [JS] public int Count(IReadOnlyList<object> items) => items.Count;
          [JS] public int Keys(Dictionary<string, object> bag) => bag.Count;
        }
        """);

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains("FreeFormListCodec.Decode(arguments.GetValue(0)", text, StringComparison.Ordinal);
    Assert.Contains("FreeFormDictionaryCodec.Decode(arguments.GetValue(0)", text, StringComparison.Ordinal);
  }
}
