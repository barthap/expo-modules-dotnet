using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// The eleven kinds, TypedArray, and DataView resolve through one table to ordinary codecs that hold
// a leaf, so they compose like Uint8Array. Codec names are unqualified.
public sealed partial class ExpoModulesGeneratorTests
{
  [Theory]
  [InlineData("Int8Array")]
  [InlineData("Uint8Array")]
  [InlineData("Uint8ClampedArray")]
  [InlineData("Int16Array")]
  [InlineData("Uint16Array")]
  [InlineData("Int32Array")]
  [InlineData("Uint32Array")]
  [InlineData("Float32Array")]
  [InlineData("Float64Array")]
  [InlineData("BigInt64Array")]
  [InlineData("BigUint64Array")]
  [InlineData("TypedArray")]
  [InlineData("DataView")]
  public void GeneratorUsesTheCodecOfEachViewType(string type)
  {
    var qualified = $"global::Expo.ModulesCore.{type}";
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        $"[JS] public int Take({type} value) => 0; "
        + $"[JS] public {type} Make() => default!; "
        + $"[JS] public Task<{type}> MakeLater() => Task.FromResult<{type}>(default!); "
        + $"[JS] public {type}? Stored {{ get; set; }}"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains($"__expoArg0 = {type}Codec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);", text, StringComparison.Ordinal);
    Assert.Contains($"CodecRelease.Release<{qualified}, {type}Codec>(__expoArg0, ref __expoReleaseFailures);", text, StringComparison.Ordinal);
    Assert.Contains($"return global::Expo.JSI.JavaScriptResult.FromValue({type}Codec.Encode(__expoResult, runtime, __expoRuntimeContext));", text, StringComparison.Ordinal);
    Assert.Contains($"StrongBox<({qualified}, global::Expo.ModulesCore.DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext))", text, StringComparison.Ordinal);
    Assert.Contains($"NullableReferenceCodec<{qualified}, {type}Codec>", text, StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorDecodesAViewAndANullableDataViewAndReleasesBoth()
  {
    const string Floats = "global::Expo.ModulesCore.Float32Array";
    const string NullableHeader = "NullableReferenceCodec<global::Expo.ModulesCore.DataView, DataViewCodec>";
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[JS] public void Play(Float32Array samples, DataView? header) { }"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains("__expoArg0 = Float32ArrayCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);", text, StringComparison.Ordinal);
    Assert.Contains($"{NullableHeader}.Decode(arguments.GetValue(1), runtime, __expoRuntimeContext);", text, StringComparison.Ordinal);
    Assert.Contains($"CodecRelease.Release<{Floats}, Float32ArrayCodec>(__expoArg0, ref __expoReleaseFailures);", text, StringComparison.Ordinal);
    Assert.Contains($"CodecRelease.Release<global::Expo.ModulesCore.DataView?, {NullableHeader}>(__expoArg1, ref __expoReleaseFailures);", text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(false, "Float32Array?", "emitter.EmitAsync<NullableReferenceCodec<global::Expo.ModulesCore.Float32Array, Float32ArrayCodec>, global::Expo.ModulesCore.Float32Array?>(module, \"samples\", onSamplesValue)")]
  [InlineData(true, "DataView", "GeneratedSharedObjectEvents.EmitAsync<DataViewCodec, global::Expo.ModulesCore.DataView>(context, sharedObject, \"samples\", onSamplesValue)")]
  public void GeneratorEncodesViewEventPayloadsThroughTheirCodec(bool onSharedObject, string payload, string expectedFragment)
  {
    var member = $"[Event] public partial Func<{payload}, Task> OnSamples {{ get; }}";
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains(expectedFragment, GeneratedText(result), StringComparison.Ordinal);
  }

  // A non-byte element type has no codec: the kinds are the only element-typed bindings, and
  // TypedArray<T> is not one because Uint8Array and Uint8ClampedArray share byte.
  [Theory]
  [InlineData("TypedArray<float>")]
  [InlineData("Span<float>")]
  [InlineData("float[]")]
  public void GeneratorReportsUnsupportedElementShapes(string type)
  {
    var parameter = GeneratorTestHost.Run(ModuleSource(string.Empty, $"[JS] public int M({type} value) => 0;"));
    AssertNoCompilerErrors(parameter);
    Assert.Equal(new[] { "EXPOJSI001" }, GeneratorDiagnosticIds(parameter));
    Assert.Contains(type, parameter.GeneratorDiagnostics!.Single().GetMessage(), StringComparison.Ordinal);
    Assert.DoesNotContain("module.M(", GeneratedText(parameter), StringComparison.Ordinal);

    var returned = GeneratorTestHost.Run(ModuleSource(string.Empty, $"[JS] public {type} M() => default!;"));
    AssertNoCompilerErrors(returned);
    Assert.Equal(new[] { "EXPOJSI002" }, GeneratorDiagnosticIds(returned));
  }

  [Fact]
  public void ViewPayloadsHaveTheObjectKind()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "[Union] public abstract record Samples { "
        + "public sealed record Floats(Float32Array Value) : Samples; "
        + "public sealed record Header(DataView Value) : Samples; "
        + "public sealed record Buffer(ArrayBuffer Value) : Samples; }",
        "[JS] public int M(Samples value) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var codec = UnionCodecText(GeneratedText(result), "Samples");
    // The view cases are gated on Object and the buffer case on ArrayBuffer, so an ArrayBuffer value
    // never attempts a view case.
    Assert.Contains("if (__expoKind == global::Expo.JSI.JavaScriptValueKind.Object)", codec, StringComparison.Ordinal);
    Assert.Contains("if (__expoKind == global::Expo.JSI.JavaScriptValueKind.ArrayBuffer)", codec, StringComparison.Ordinal);
    Assert.Contains(
        "throw new global::Expo.ModulesCore.UnionCaseMismatchException(\"Samples\", new[] { \"Float32Array\", \"DataView\", \"ArrayBuffer\" }, __expoKind, __expoFailure);",
        codec,
        StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("public sealed record Any(TypedArray Value) : Choice; public sealed record Floats(Float32Array Value) : Choice;", "Floats", "Any")]
  [InlineData("public sealed record Any(TypedArray Value) : Choice; public sealed record Bytes(Uint8Array Value) : Choice;", "Bytes", "Any")]
  [InlineData("public sealed record Bag(Dictionary<string, JavaScriptValue> Value) : Choice; public sealed record View(DataView Value) : Choice;", "View", "Bag")]
  public void GeneratorReportsUnreachableViewCases(string cases, string later, string earlier)
  {
    var result = GeneratorTestHost.Run(ModuleSource(ChoiceOf(cases), "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI032" }, GeneratorDiagnosticIds(result));
    Assert.Equal(
        $"Union 'Expo.TestModules.Choice' case '{later}' is unreachable: case '{earlier}' declared before it always takes its values first",
        result.GeneratorDiagnostics!.Single().GetMessage());
  }

  [Theory]
  [InlineData("public sealed record Floats(Float32Array Value) : Choice; public sealed record Any(TypedArray Value) : Choice;")]
  [InlineData("public sealed record Floats(Float32Array Value) : Choice; public sealed record Shorts(Int16Array Value) : Choice;")]
  [InlineData("public sealed record Any(TypedArray Value) : Choice; public sealed record View(DataView Value) : Choice;")]
  public void GeneratorAcceptsReachableViewCaseOrders(string cases)
  {
    var result = GeneratorTestHost.Run(ModuleSource(ChoiceOf(cases), "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Empty(GeneratorDiagnosticIds(result));
  }

  [Fact]
  public void GeneratorReportsTwoCasesWithTheSameViewPayload()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        ChoiceOf("public sealed record A(Float32Array Value) : Choice; public sealed record B(Float32Array Value) : Choice;"),
        "[JS] public int Ok() => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI031" }, GeneratorDiagnosticIds(result));
    Assert.Equal(
        "Union 'Expo.TestModules.Choice' cases 'A' and 'B' have the same payload type 'Expo.ModulesCore.Float32Array'",
        result.GeneratorDiagnostics!.Single().GetMessage());
  }

  // A codec return of a span method is encoded after the byte callback returns, because the borrow
  // guard refuses the property writes and constructor calls of an encode while bytes are borrowed.
  [Theory]
  [InlineData(
      "public sealed record SpanSummary(int Length);",
      "[JS] public SpanSummary Summarize(ReadOnlySpan<byte> bytes) => new(bytes.Length);",
      ".Encode(__expoSpanBuffer0.WithReadOnlyBytes(__expoArg0 => module.Summarize(__expoArg0)), runtime, __expoRuntimeContext));")]
  [InlineData(
      "",
      "[JS] public Uint8Array CopyView(ReadOnlySpan<byte> bytes) => Uint8Array.CopyFrom(bytes);",
      "__expoResult = __expoSpanBuffer0.WithReadOnlyBytes(__expoArg0 => module.CopyView(__expoArg0));")]
  [InlineData(
      "",
      "[JS] public string Label(Span<byte> bytes) => \"x\";",
      "return StringCodec.EncodeResult(__expoSpanBuffer0.WithBytes(__expoArg0 => module.Label(__expoArg0)), runtime, __expoRuntimeContext);")]
  public void SpanMethodEncodesItsCodecReturnAfterTheBorrow(string declarations, string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
    Assert.DoesNotContain("return __expoSpanBuffer0.", text, StringComparison.Ordinal);
  }

  // A span return cannot leave the callback, and a void method returns undefined; both keep the
  // callback body.
  [Theory]
  [InlineData("[JS] public ReadOnlySpan<byte> Echo(ReadOnlySpan<byte> bytes) => bytes;", "return global::Expo.JSI.JavaScriptResult.FromValue(ArrayBufferCodec.EncodeCopy(module.Echo(__expoArg0), runtime));")]
  [InlineData("[JS] public void Fill(Span<byte> bytes) => bytes.Fill(1);", "return global::Expo.JSI.JavaScriptResult.Undefined;")]
  public void SpanMethodWithASpanOrVoidReturnKeepsItsCallbackBody(string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains("return __expoSpanBuffer0.", text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }
}
