using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  // An async JavaScriptObject argument travels to the settlement factory with the result and is
  // released there, as a JavaScriptValue argument is.
  [Fact]
  public void AsyncJavaScriptObjectArgumentIsReleasedInThePromiseFactory()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public async Task<JavaScriptObject> SameAsync(JavaScriptObject target) { await Task.Yield(); return target.Retain(); }"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("__expoArg0 = JavaScriptObjectCodec.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);", source, StringComparison.Ordinal);
    Assert.Contains(
        "StrongBox<(global::Expo.JSI.JavaScriptObject, global::Expo.ModulesCore.DotnetRuntimeContext, global::Expo.JSI.JavaScriptObject)>((__expoResult, __expoRuntimeContext, __expoArg0))",
        source,
        StringComparison.Ordinal);
    Assert.DoesNotContain("?.Dispose();", source, StringComparison.Ordinal);
  }

  // A constant is cached for the life of its JavaScript object, so a type that holds a leaf is
  // rejected.
  [Fact]
  public void JavaScriptObjectConstantReportsEXPOJSI038()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] [Constant] public JavaScriptObject Target => null!;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI038" }, GeneratorDiagnosticIds(result));
    Assert.Contains("holds a leaf", result.GeneratorDiagnostics![0].GetMessage(), StringComparison.Ordinal);
  }

  // Every codec position composes JavaScriptObject through the existing generic codecs, and each
  // decoded wrapper releases through JavaScriptObjectCodec.
  [Fact]
  public void JavaScriptObjectComposesInListsDictionariesRecordsCallbacksAndEvents()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Holder(JavaScriptObject Target, JavaScriptObject? Optional);",
        "[JS] public IReadOnlyList<JavaScriptObject> List(IReadOnlyList<JavaScriptObject> items) => items; " +
        "[JS] public Dictionary<string, JavaScriptObject?> Map(Dictionary<string, JavaScriptObject?> items) => items; " +
        "[JS] public int Hold(Holder holder) => 0; " +
        "[JS] public int Call(JavaScriptCallback<ValueTuple<JavaScriptObject>, JavaScriptObject> callback) => 0; " +
        "[Event] public partial Func<JavaScriptObject, Task> OnTarget { get; }"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("JavaScriptArrayCodec<global::Expo.JSI.JavaScriptObject, JavaScriptObjectCodec>", source, StringComparison.Ordinal);
    Assert.Contains("JavaScriptDictionaryCodec<global::Expo.JSI.JavaScriptObject?, NullableReferenceCodec<global::Expo.JSI.JavaScriptObject, JavaScriptObjectCodec>>", source, StringComparison.Ordinal);
    Assert.Contains("CodecRelease.Release<global::Expo.JSI.JavaScriptObject, JavaScriptObjectCodec>(", source, StringComparison.Ordinal);
    Assert.Contains("emitter.EmitAsync<JavaScriptObjectCodec, global::Expo.JSI.JavaScriptObject>(", source, StringComparison.Ordinal);
  }
}
