using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  [Theory]
  [InlineData("[JS] public Func<int> M() => () => 1;", "M", "global::System.Func<int>", "a return type")]
  [InlineData("[JS] public Task<Action> M() => Task.FromResult<Action>(() => { });", "M", "global::System.Action", "an async result type")]
  [InlineData("[JS] public Action P { get; } = () => { };", "P", "global::System.Action", "a property type")]
  [InlineData("[JS] [Constant] public Func<int> P { get; } = () => 1;", "P", "global::System.Func<int>", "a property type")]
  [InlineData("[JS] public int M(IReadOnlyList<Func<int>> f) => 0;", "M", "global::System.Func<int>", "a type argument of parameter 'f'")]
  [InlineData("[JS] public int M(Dictionary<string, Action> f) => 0;", "M", "global::System.Action", "a type argument of parameter 'f'")]
  [InlineData("[JS] public int M(IReadOnlyDictionary<string, Action> f) => 0;", "M", "global::System.Action", "a type argument of parameter 'f'")]
  [InlineData("[JS] public int M(IReadOnlyList<Action>? f) => 0;", "M", "global::System.Action", "a type argument of parameter 'f'")]
  [InlineData("[JS] public int M(Dictionary<string, Action>? f) => 0;", "M", "global::System.Action", "a type argument of parameter 'f'")]
  [InlineData("[JS] public int M(IReadOnlyDictionary<string, Action>? f) => 0;", "M", "global::System.Action", "a type argument of parameter 'f'")]
  public void ADelegateInAnUnsupportedPositionReportsEXPOJSI041(string member, string name, string type, string position)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI041" }, GeneratorDiagnosticIds(result));
    Assert.Equal(
        $"'{name}' uses delegate type '{type}' as {position}. A JavaScript callback delegate is supported only as the type of a method or constructor parameter, optionally nullable.",
        result.GeneratorDiagnostics![0].GetMessage());
  }

  [Fact]
  public void AListOfDelegatesKeepsTheListDiagnostic()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public int M(List<Action> f) => 0;"));
    Assert.Equal(new[] { "EXPOJSI001" }, GeneratorDiagnosticIds(result));
  }

  // A delegate in a tuple element follows the record-field rule: the tuple reports EXPOJSI039 with
  // a reason that names the element, and the position reports its own unsupported-type diagnostic,
  // as for every invalid tuple. The walk is FindDelegate, so a list of delegates counts too.
  [Theory]
  [InlineData("[JS] public int M((int, Action) f) => 0;", "(int, System.Action)", "element 'Item2' uses delegate type 'global::System.Action'", "EXPOJSI001")]
  [InlineData("[JS] public int M((int Count, Func<int> Make) f) => 0;", "(int Count, System.Func<int> Make)", "element 'Make' uses delegate type 'global::System.Func<int>'", "EXPOJSI001")]
  [InlineData("[JS] public (int, IReadOnlyList<Action>) M() => default;", "(int, System.Collections.Generic.IReadOnlyList<System.Action>)", "element 'Item2' uses delegate type 'global::System.Action'", "EXPOJSI002")]
  public void ADelegateInATupleElementReportsEXPOJSI039(string member, string tuple, string reason, string positionId)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI039", positionId }, GeneratorDiagnosticIds(result));
    Assert.Equal(
        $"Tuple '{tuple}' cannot cross to JavaScript: {reason}, which is supported only as a method or constructor parameter",
        result.GeneratorDiagnostics![0].GetMessage());
  }

  // The shape comes first: a tuple with one element reports the arity reason, not the delegate.
  [Fact]
  public void ATupleShapeErrorWinsOverADelegateElement()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public int M(ValueTuple<Action> f) => 0;"));

    Assert.Equal(new[] { "EXPOJSI039", "EXPOJSI001" }, GeneratorDiagnosticIds(result));
    Assert.EndsWith("it has one element; a tuple value needs two or more", result.GeneratorDiagnostics![0].GetMessage(), StringComparison.Ordinal);
  }

  [Fact]
  public void ASharedObjectMethodReportsEXPOJSI041AndNotEXPOJSI023()
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource("[JS] public Action Make() => () => { };"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI041" }, GeneratorDiagnosticIds(result));
  }

  [Fact]
  public void ARecordFieldNamesTheDelegateAndTheUsingParameterReportsItsOwnDiagnostic()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Options(Action OnDone);", "[JS] public int R(Options options) => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI007", "EXPOJSI001" }, GeneratorDiagnosticIds(result));
    Assert.Equal(
        "Record 'Options' field 'OnDone' uses delegate type 'global::System.Action', which is supported only as a method or constructor parameter",
        result.GeneratorDiagnostics![0].GetMessage());
  }

  [Fact]
  public void AUnionCaseNamesTheDelegate()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "[Union] public abstract record Choice { public sealed record Count(int Value) : Choice; public sealed record Maker(Func<int> Value) : Choice; }",
        "[JS] public int U(Choice choice) => 0;"));

    AssertNoCompilerErrors(result);
    var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI030");
    Assert.EndsWith(
        "its payload type 'System.Func<int>' contains a delegate, which is supported only as a method or constructor parameter",
        diagnostic.GetMessage(), StringComparison.Ordinal);
    Assert.DoesNotContain(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI041");
  }

  [Theory]
  [InlineData("Action", false, "EXPOJSI019")]
  [InlineData("IReadOnlyList<Func<int>>", false, "EXPOJSI019")]
  [InlineData("Action", true, "EXPOJSI027")]
  public void AnEventPayloadNamesTheDelegate(string payload, bool onSharedObject, string id)
  {
    var result = GeneratorTestHost.Run(CompositeEventSource(string.Empty, payload, onSharedObject));

    var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == id);
    Assert.Contains("it contains a delegate, which is decode-only", diagnostic.GetMessage(), StringComparison.Ordinal);
    Assert.DoesNotContain(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI041");
  }

  // As for a JavaScriptCallback type argument: an invalid shared-object class inside a delegate is a
  // shared-object usage error, reported before the delegate resolves.
  [Fact]
  public void AnAbstractBaseInsideADelegateReportsEXPOJSI023()
  {
    var result = GeneratorTestHost.Run(SharedObjectBaseSource("[JS] public int M(Func<PathBase, int> f) => 0;"));

    var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI023");
    Assert.Contains("inside a composed codec", diagnostic.GetMessage(), StringComparison.Ordinal);
  }

  // The codec type name of a delegate type: the first 16 bytes of the SHA-256 of the key's UTF-8
  // bytes, as uppercase hex. The key is the codec type-argument text of the delegate type.
  private static string DelegateCodecName(string key) =>
      "DelegateCodec_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 16);

  [Theory]
  [InlineData("[JS] public int M(Func<int, int> f) => f(1);", "global::System.Func<int, int>", "return (arg1) => callback.Invoke(global::System.ValueTuple.Create(arg1));")]
  [InlineData("[JS] public void M(Action a) => a();", "global::System.Action", "return () => { callback.Invoke(global::System.ValueTuple.Create()); };")]
  [InlineData("[JS] public void M(Action<string> a) => a(\"x\");", "global::System.Action<string>", "IgnoredResultCodec")]
  [InlineData("[JS] public Task M(Func<Task> f) => f();", "global::System.Func<global::System.Threading.Tasks.Task>", "return () => callback.InvokeAndAwaitAsync(global::System.ValueTuple.Create());")]
  [InlineData("[JS] public Task<int> M(Func<int, Task<int>> f) => f(1);", "global::System.Func<int, global::System.Threading.Tasks.Task<int>>", "callback.InvokeAndAwaitAsync(global::System.ValueTuple.Create(arg1))")]
  [InlineData("[JS] public int M(Func<int, int, int, int, int, int, int, int, int> f) => f(1, 2, 3, 4, 5, 6, 7, 8);", "global::System.Func<int, int, int, int, int, int, int, int, int>", "(int, int, int, int, int, int, int, int)")]
  public void EachDelegateFamilyEmitsOneCodec(string member, string key, string expectedText)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains($"private static class {DelegateCodecName(key)}", text, StringComparison.Ordinal);
    Assert.Contains(expectedText, text, StringComparison.Ordinal);
    Assert.DoesNotContain("DynamicInvoke", text, StringComparison.Ordinal);
    Assert.DoesNotContain("object?[]", text, StringComparison.Ordinal);
  }

  // Records, enums, nullable values and leaves resolve through the generated codecs, at every arity.
  [Fact]
  public void DelegateArgumentsAndResultsUseGeneratedCodecs()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Opts(string Label, int Count); public enum Mode { A, B }",
        """
        [JS] public string A(Func<Opts, string> f) => f(new Opts("a", 1));
        [JS] public Mode B(Func<Mode, Mode> f) => f(Mode.A);
        [JS] public int? C(Func<int?, int?> f) => f(null);
        [JS] public void D(Action<ArrayBuffer> f, Func<JavaScriptValue> g) { }
        [JS] public Task<Opts> E(Func<Task<Opts>> f) => f();
        """));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
  }

  // A delegate is context-retained: the binding never releases it at invocation end.
  [Fact]
  public void DelegateParametersAreNotReleased()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty, "[JS] public void M(Action<ArrayBuffer> a, Func<int, Task> b) { }"));

    AssertNoCompilerDiagnostics(result);
    Assert.DoesNotContain("CodecRelease", GeneratedText(result), StringComparison.Ordinal);
  }

  // One codec per distinct delegate type, also across modules and shared objects.
  [Fact]
  public void OneDelegateTypeEmitsOneCodec()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty, "[JS] public int M(Func<int, int> f) => 0; [JS] public int N(Func<int, int> g) => 0;"));

    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    var declaration = $"private static class {DelegateCodecName("global::System.Func<int, int>")}";
    Assert.Equal(text.IndexOf(declaration, StringComparison.Ordinal), text.LastIndexOf(declaration, StringComparison.Ordinal));
  }

  // The [Event] shapes Func<Task> and Func<T, Task> keep their event output.
  [Fact]
  public void EventPropertiesAreNotDelegateParameters()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[Event] public partial Func<string, Task> OnStatus { get; } [JS] public Task M(Func<string, Task> f) => f(\"x\");"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(DelegateCodecName("global::System.Func<string, global::System.Threading.Tasks.Task>"), text, StringComparison.Ordinal);
  }

  [Fact]
  public void SharedObjectMembersTakeDelegates()
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource(
        "[JS] public Entry(Func<int, int> seed) { } [JS] public void Report(Action<string> sink) => sink(\"x\");"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
  }

  [Theory]
  [InlineData("[JS] public bool M(Action<string>? a = null) => a is not null;", "global::System.Action<string>?")]
  [InlineData("[JS] public bool M(int x, Func<int, int>? f) => f is not null;", "global::System.Func<int, int>?")]
  [InlineData("[JS] public Task<bool> M(Func<int, Task<int>>? f) => Task.FromResult(f is not null);", "global::System.Func<int, global::System.Threading.Tasks.Task<int>>?")]
  public void ANullableDelegateEmitsANullableCodec(string member, string key)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains($"private static class {DelegateCodecName(key)}", text, StringComparison.Ordinal);
    Assert.Contains("if (value.IsNullish)", text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("public delegate int Transform(int value);", "[JS] public int M(Transform f) => 0;", "it is not System.Action or System.Func")]
  [InlineData("", "[JS] public int M(Func<int, int, int, int, int, int, int, int, int, int> f) => 0;", "it has 9 parameters and at most 8 are supported")]
  [InlineData("", "[JS] public void M(Action<int, int, int, int, int, int, int, int, int> f) { }", "it has 9 parameters and at most 8 are supported")]
  [InlineData("", "[JS] public void M(Action<Action> f) { }", "a callback cannot take or return another callback")]
  [InlineData("", "[JS] public int M(Func<Func<int>> f) => 0;", "a callback cannot take or return another callback")]
  [InlineData("", "[JS] public int M(Func<JavaScriptCallback<int>, int> f) => 0;", "a callback cannot take or return another callback")]
  [InlineData("", "[JS] public void M(Func<int, ValueTask> f) { }", "use Task or Task<R> instead of ValueTask")]
  [InlineData("", "[JS] public void M(Func<int, ValueTask<int>> f) { }", "use Task or Task<R> instead of ValueTask")]
  [InlineData("", "[JS] public void M(Func<int, Task<int>?> f) { }", "the Task result cannot be nullable")]
  [InlineData("", "[JS] public int M(Func<System.IO.Stream, int> f) => 0;", "type 'global::System.IO.Stream' has no codec")]
  [InlineData("", "[JS] public void M(Func<System.IO.Stream> f) { }", "type 'global::System.IO.Stream' has no codec")]
  public void AnUnsupportedDelegateShapeReportsEXPOJSI040(string declarations, string member, string reason)
  {
    var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI040" }, GeneratorDiagnosticIds(result));
    var diagnostic = result.GeneratorDiagnostics![0];
    Assert.EndsWith($": {reason}", diagnostic.GetMessage(), StringComparison.Ordinal);
    Assert.StartsWith("Callback parameter 'f' on 'M' uses unsupported delegate type '", diagnostic.GetMessage(), StringComparison.Ordinal);
  }

  [Fact]
  public void TheCallbackCodecMessageNamesThePlainForm()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public int M(JavaScriptCallback<System.IO.Stream> f) => 0;"));

    var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI008");
    Assert.EndsWith("For a plain callback, use an Action or Func parameter.", diagnostic.GetMessage(), StringComparison.Ordinal);
  }

  // A shared-object constructor parameter reports the same shape diagnostic, not EXPOJSI023.
  [Fact]
  public void ASharedObjectConstructorReportsTheShapeDiagnostic()
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource("[JS] public Entry(Func<int, ValueTask<int>> f) { }"));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI040" }, GeneratorDiagnosticIds(result));
    Assert.EndsWith(": use Task or Task<R> instead of ValueTask", result.GeneratorDiagnostics![0].GetMessage(), StringComparison.Ordinal);
  }
}
