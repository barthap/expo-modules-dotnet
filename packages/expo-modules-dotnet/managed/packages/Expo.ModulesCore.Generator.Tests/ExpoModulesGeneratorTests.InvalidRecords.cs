using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  // A record that contains itself has no finite codec, and resolving one used to overflow the stack
  // of the generator. That ends the compiler process, so the author never learns which record is
  // wrong. Each case must report at the field instead, as a parameter and as a return value.
  [Theory]
  [InlineData("public sealed record Node(string Name, IReadOnlyList<Node> Children);", "Node", "Node", "Children")]
  [InlineData("public sealed record Node(string Name, Node? Next);", "Node", "Node", "Next")]
  [InlineData("public sealed record A(B? X); public sealed record B(A? Y);", "A", "A", "X")]
  [InlineData("public sealed record A((A? P, int Q)? X);", "A", "A", "X")]
  [InlineData("public sealed record Grow<T>(T V, Grow<IReadOnlyList<T>>? Next);", "Grow<int>", "Grow", "Next")]
  public void GeneratorRejectsARecordThatContainsItself(string declarations, string usedType, string recordName, string fieldName)
  {
    foreach (var member in new[]
             {
               $"[JS] public int M({usedType} value) => 0;",
               $"[JS] public {usedType} M() => null!;",
             })
    {
      var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

      AssertNoCompilerErrors(result);
      var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI007");
      var message = diagnostic.GetMessage();
      Assert.StartsWith($"Record '{recordName}' field '{fieldName}' of type '", message, StringComparison.Ordinal);
      Assert.EndsWith("' makes the record contain itself, which generated codecs do not support", message, StringComparison.Ordinal);
      Assert.DoesNotContain("Codec_", GeneratedText(result), StringComparison.Ordinal);
    }
  }

  // A growing generic record builds a new constructed type at every step, so the walks that keep
  // a set of visited types never meet the same type twice. Every walk must still end, at every
  // position that runs one before the codecs resolve.
  [Theory]
  [InlineData("[JS] public int M(Grow<int> value) => 0;", "EXPOJSI007,EXPOJSI001")]
  [InlineData("[JS] public Grow<int> M() => null!;", "EXPOJSI007,EXPOJSI002")]
  [InlineData("[JS] public Grow<int> Value { get; set; } = null!;", "EXPOJSI007,EXPOJSI015")]
  [InlineData("[Event] public partial Func<Grow<int>, Task> OnGrow { get; }", "EXPOJSI019")]
  public void GeneratorEndsEveryWalkOverAGrowingGenericRecord(string member, string expectedIds)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Grow<T>(T V, Grow<IReadOnlyList<T>>? Next);",
        member));

    AssertNoCompilerErrors(result);
    Assert.Equal(expectedIds.Split(','), GeneratorDiagnosticIds(result));
  }

  [Fact]
  public void GeneratorEndsTheUnionWalkOverAGrowingGenericRecord()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Grow<T>(T V, Grow<IReadOnlyList<T>>? Next); " + ChoiceHead + "public sealed record Tree(Grow<int> Value) : Choice; }",
        "[JS] public int M(Choice value) => 0;"));

    AssertNoCompilerErrors(result);
    Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI030");
  }

  // A generic record that holds a constructed copy of itself is finite, so a check that compared
  // only the generic definition would reject it.
  [Fact]
  public void GeneratorAcceptsARecordThatHoldsAnotherInstanceOfAGenericRecord()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        "public sealed record Box<T>(T Value);",
        "[JS] public int M(Box<Box<int>> value) => 0;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains("BoxCodec_", GeneratedText(result), StringComparison.Ordinal);
  }
}
