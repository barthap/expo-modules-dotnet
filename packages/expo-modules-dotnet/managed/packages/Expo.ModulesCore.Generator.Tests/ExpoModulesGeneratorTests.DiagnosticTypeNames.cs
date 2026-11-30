using System;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// A type and its nullable form can differ in support. A diagnostic that drops the `?` names a
// type that the generator accepts, so the author cannot see what to change.
public sealed partial class ExpoModulesGeneratorTests
{
  [Theory]
  [InlineData("JavaScriptValue? value", "global::Expo.JSI.JavaScriptValue?")]
  [InlineData("List<string?> value", "global::System.Collections.Generic.List<string?>")]
  [InlineData("List<string> value", "global::System.Collections.Generic.List<string>")]
  public void UnsupportedParameterTypeNameKeepsNullableAnnotations(string parameter, string expectedTypeName)
  {
    var result = GeneratorTestHost.Run(ModuleSource("", $"[JS] public int Take({parameter}) => 0;"));

    var diagnostic = Assert.Single(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
    Assert.Equal("EXPOJSI001", diagnostic.Id);
    Assert.Equal(
        $"Parameter 'value' on 'Take' uses unsupported type '{expectedTypeName}'",
        diagnostic.GetMessage()
    );
  }

  // The supported form of the same type reports nothing, which is why the `?` must be visible.
  [Fact]
  public void NonNullableJavaScriptValueParameterIsSupported()
  {
    var result = GeneratorTestHost.Run(ModuleSource("", "[JS] public int Take(JavaScriptValue value) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
  }
}
