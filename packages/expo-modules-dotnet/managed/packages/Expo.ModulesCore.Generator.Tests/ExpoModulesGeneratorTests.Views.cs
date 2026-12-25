using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  private const string ValidViewProps = "public string? Title { get; init; }";

  // The test view derives from ExpoView directly, so the tests need no platform package.
  private static GeneratorRunResult RunWithView(
      string props = ValidViewProps,
      string members = "",
      string declaration = "public sealed partial class CardView",
      string views = "typeof(CardView)") =>
      GeneratorTestHost.Run(
          $$"""
          #nullable enable
          using System;
          using System.Collections.Generic;
          using System.Threading;
          using System.Threading.Tasks;
          using Expo.JSI;
          using Expo.ModulesCore;
          using Expo.ModulesCore.Views;

          namespace Expo.TestModules;

          public sealed record Payload(double X, string? Label);

          [ExpoSharedObject("Handle")]
          public sealed partial class Handle : SharedObject;

          public sealed record CardProps
          {
            {{props}}
          }

          [ExpoView]
          {{declaration}} : ExpoView<CardProps>
          {
            {{members}}
            protected override nint CreateNativeContent(nint compositor) => 0;
            protected override SynchronizationContext UISynchronizationContext => SynchronizationContext.Current!;
            protected override void DidUpdateProps(ViewPropsDiff<CardProps> diff) { }
          }

          [ExpoModule("Cards", Classes = new[] { typeof(Handle) })]
          public sealed partial class CardsModule
          {
            [JS] public int M() => 0;
          }

          [ExpoViews({{views}})]
          public sealed partial class CardsModule;
          """
      );

  private static void AssertInvalidView(GeneratorRunResult result, string reason)
  {
    var messages = result.GeneratorDiagnostics!.Where(item => item.Id == "EXPOJSI042").Select(item => item.GetMessage()).ToArray();
    Assert.Contains(messages, message => message.Contains(reason, StringComparison.Ordinal));
  }

  [Fact]
  public void AViewCompilesWithPropsEventsAndMethods()
  {
    var result = RunWithView(
        props: """
            public string? Title { get; init; } = "none";
            [JS("cornerRadius")] public double Radius { get; init; }
            public IReadOnlyList<Payload>? Items { get; init; }
            """,
        members: """
            [Event] public partial Func<Payload, Task> OnSelect { get; }
            [Event] public partial Func<Task> OnClear { get; }
            [JS] public double Measure(string name, double? scale = null) => 1;
            [JS] public void Clear() { }
            [JS] public Task WaitAsync() => Task.CompletedTask;
            [JS] public async Task<Payload> LoadAsync(Payload payload) { await Task.Yield(); return payload; }
            """
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
    var provider = string.Join("\n", result.GeneratedSources.Select(source => source.Text));
    Assert.Contains("\"ExpoDotnet_Cards_CardView\"", provider, StringComparison.Ordinal);
    Assert.Contains("\"cornerRadius\"", provider, StringComparison.Ordinal);
    Assert.Contains("RegisterViews(", provider, StringComparison.Ordinal);
    Assert.Contains("module.InvokeOnUIAsync(() => module.Measure(", provider, StringComparison.Ordinal);
    Assert.Contains("module.InvokeOnUITaskAsync(() => module.LoadAsync(", provider, StringComparison.Ordinal);
  }

  [Fact]
  public void AnAssemblyWithoutViewsDoesNotUseTheViewsPackage()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        namespace Expo.TestModules;
        [ExpoModule("Plain")]
        public sealed partial class PlainModule { [JS] public int M() => 0; }
        """
    );

    Assert.DoesNotContain(result.GeneratedSources, source => source.Text.Contains("Expo.ModulesCore.Views", StringComparison.Ordinal));
  }

  [Theory]
  [InlineData("public partial class CardView", "it must be sealed")]
  [InlineData("public sealed class CardView", "it must be partial")]
  public void AnInvalidViewClassReportsEXPOJSI042(string declaration, string reason) =>
      AssertInvalidView(RunWithView(declaration: declaration), reason);

  [Theory]
  [InlineData("public string? Style { get; init; }", "prop name 'style' is reserved by React")]
  [InlineData("public string? Title { get; }", "prop 'Title' needs a public init or set accessor")]
  [InlineData("public Action? OnTap { get; init; }", "prop 'OnTap' is a delegate")]
  [InlineData("public Handle? Source { get; init; }", "prop 'Source' is or contains a shared object")]
  [InlineData("public JavaScriptObject? Raw { get; init; }", "prop 'Raw' has the unsupported type")]
  [InlineData("public string? A { get; init; } [JS(\"a\")] public string? B { get; init; }", "prop name 'a' is used more than once")]
  public void AnInvalidPropReportsEXPOJSI042(string props, string reason) =>
      AssertInvalidView(RunWithView(props: props), reason);

  [Theory]
  [InlineData("[JS] public int Count => 1;", "[JS] property 'Count' is not supported")]
  [InlineData("[JS] public void Fill(Span<byte> target) { }", "[JS] method 'Fill' uses a span")]
  [InlineData("[Event] public partial Func<JavaScriptValue, Task> OnRaw { get; }", "event 'OnRaw' has a JavaScript-backed payload")]
  public void AnInvalidViewMemberReportsEXPOJSI042(string member, string reason) =>
      AssertInvalidView(RunWithView(members: member), reason);

  [Fact]
  public void AnEventAndAPropWithOneNameReportEXPOJSI042() =>
      AssertInvalidView(
          RunWithView("public string? OnTap { get; init; }", "[Event] public partial Func<Task> OnTap { get; }"),
          "event prop 'onTap' is used more than once");

  [Theory]
  [InlineData("", "no module lists it in [ExpoViews]")]
  [InlineData("typeof(CardView), typeof(CardView)", "[ExpoViews] lists it more than once")]
  [InlineData("typeof(CardView), typeof(string)", "is not an [ExpoView] class of this assembly")]
  public void AnInvalidViewListReportsEXPOJSI042(string views, string reason) =>
      AssertInvalidView(RunWithView(views: views), reason);
}
