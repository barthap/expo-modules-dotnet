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

  // The members that generated code reads and calls. Generated code is a different class, so it
  // reaches a member only when the member is public, or internal in an assembly that is the module
  // assembly or gives it access.
  private const string AccessLibrary = """
      public sealed record Ctor { public string Name { get; } internal Ctor(string Name) { this.Name = Name; } }
      public sealed record Getter(string Name) { public string Name { internal get; init; } = Name; }
      public sealed record Prop(string Name) { internal string Name { get; init; } = Name; }
      public sealed record Priv(string Name) { private string Name { get; init; } = Name; }
      public sealed record TwoCtor(string Name) { internal TwoCtor(string Name, int Age) : this(Name) { this.Age = Age; } public int Age { get; } }
      public sealed record Ok(string Name);
      """;

  private const string ModuleAssemblyAccess =
      "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Expo.TestModules\")] ";

  // placement: "metadata" (a PE reference, as in a build), "source" (a compilation reference, as in
  // an IDE) or "same" (declared in the module assembly).
  private static GeneratorRunResult RunWithAccessLibrary(
      string placement, bool internalsVisible, string recordName, string memberTemplate)
  {
    var library = (internalsVisible ? ModuleAssemblyAccess : "") + "namespace Lib; " + AccessLibrary;
    return placement switch
    {
      "same" => GeneratorTestHost.Run(ModuleSource(
          "public sealed class Lib { " + AccessLibrary + " }",
          string.Format(memberTemplate, "Lib." + recordName))),
      "metadata" => GeneratorTestHost.Run(
          ModuleSource("", string.Format(memberTemplate, "Lib." + recordName)),
          additionalReferences: new[] { GeneratorTestHost.CompileReference(library, "Lib") }),
      _ => GeneratorTestHost.Run(
          ModuleSource("", string.Format(memberTemplate, "Lib." + recordName)),
          additionalReferences: new[] { GeneratorTestHost.CompileSourceReference(library, "Lib") }),
    };
  }

  private const string ParameterMember = "[JS] public int M({0} value) => 0;";
  private const string ReturnMember = "[JS] public {0} M() => null!;";

  // A getter that generated code cannot call would give a C# error inside generated code, or a
  // diagnostic that names the wrong thing. The error must say that the getter is the problem.
  [Theory]
  [InlineData("metadata", "Getter")]
  [InlineData("metadata", "Prop")]
  [InlineData("metadata", "Priv")]
  [InlineData("source", "Getter")]
  [InlineData("source", "Prop")]
  [InlineData("source", "Priv")]
  [InlineData("same", "Priv")]
  public void GeneratorRejectsARecordFieldWhoseGetterGeneratedCodeCannotRead(string placement, string recordName)
  {
    foreach (var memberTemplate in new[] { ParameterMember, ReturnMember })
    {
      var result = RunWithAccessLibrary(placement, internalsVisible: false, recordName, memberTemplate);

      AssertNoCompilerErrors(result);
      var diagnostic = Assert.Single(result.GeneratorDiagnostics!, item => item.Id == "EXPOJSI007");
      Assert.Equal(
          $"Record '{recordName}' field 'Name' has no property getter that generated code can read",
          diagnostic.GetMessage());
      Assert.DoesNotContain("Codec_", GeneratedText(result), StringComparison.Ordinal);
    }
  }

  // A record whose only constructor is out of reach has no codec, as a record with a private
  // constructor has none, and the position reports its own unsupported-type error.
  [Theory]
  [InlineData("metadata")]
  [InlineData("source")]
  public void GeneratorRejectsARecordWhoseOnlyConstructorGeneratedCodeCannotCall(string placement)
  {
    var parameter = RunWithAccessLibrary(placement, internalsVisible: false, "Ctor", ParameterMember);
    var returned = RunWithAccessLibrary(placement, internalsVisible: false, "Ctor", ReturnMember);

    AssertNoCompilerErrors(parameter);
    AssertNoCompilerErrors(returned);
    Assert.Equal(new[] { "EXPOJSI001" }, GeneratorDiagnosticIds(parameter));
    Assert.Equal(new[] { "EXPOJSI002" }, GeneratorDiagnosticIds(returned));
  }

  // The same members are valid where generated code can reach them, so a project that grants access
  // with InternalsVisibleTo, or declares the record itself, keeps working.
  [Theory]
  [InlineData("same", false, "Ctor")]
  [InlineData("same", false, "Getter")]
  [InlineData("same", false, "Prop")]
  [InlineData("same", false, "TwoCtor")]
  [InlineData("same", false, "Ok")]
  [InlineData("metadata", true, "Ctor")]
  [InlineData("metadata", true, "Getter")]
  [InlineData("metadata", true, "Prop")]
  [InlineData("metadata", true, "TwoCtor")]
  [InlineData("source", true, "Ctor")]
  [InlineData("source", true, "Getter")]
  [InlineData("source", true, "Prop")]
  [InlineData("source", true, "TwoCtor")]
  [InlineData("metadata", false, "Ok")]
  [InlineData("source", false, "Ok")]
  public void GeneratorAcceptsARecordWhoseMembersGeneratedCodeCanReach(string placement, bool internalsVisible, string recordName)
  {
    foreach (var memberTemplate in new[] { ParameterMember, ReturnMember })
    {
      var result = RunWithAccessLibrary(placement, internalsVisible, recordName, memberTemplate);

      Assert.Empty(GeneratorDiagnosticIds(result));
      AssertNoCompilerErrors(result);
      Assert.Contains($"{recordName}Codec_", GeneratedText(result), StringComparison.Ordinal);
    }
  }

  // With two constructors, the codec uses the widest one that generated code can call. A build and
  // an IDE then pick the same one, where a build used to ignore accessibility and an IDE chose a
  // constructor that generated code could not call.
  [Theory]
  [InlineData("same", false, true)]
  [InlineData("metadata", true, true)]
  [InlineData("source", true, true)]
  [InlineData("metadata", false, false)]
  [InlineData("source", false, false)]
  public void GeneratorUsesTheWidestConstructorThatGeneratedCodeCanCall(string placement, bool internalsVisible, bool usesInternalConstructor)
  {
    var result = RunWithAccessLibrary(placement, internalsVisible, "TwoCtor", ParameterMember);

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Equal(usesInternalConstructor, GeneratedText(result).Contains("\"age\"", StringComparison.Ordinal));
  }
}
