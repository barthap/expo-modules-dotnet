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
}
