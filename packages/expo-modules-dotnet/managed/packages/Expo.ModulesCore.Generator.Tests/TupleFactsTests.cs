using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// The tuple codec key is the codec type-argument text of the tuple, and union payload duplicates
// use SymbolEqualityComparer.Default. Both keep two tuple shapes apart only while Roslyn keeps
// element names in display text and in symbol equality at every depth. These tests pin that for
// the Roslyn version the generator builds against.
public sealed class TupleFactsTests
{
  private static readonly SymbolDisplayFormat KeyFormat =
      SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
          SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

  private const string Source =
      """
      #nullable enable
      namespace Ns { public sealed record Point(int X); }
      public sealed record Box<T>(T Value);
      public class C
      {
        public (int A, int B) Ab;
        public (int C, int D) Cd;
        public (int, int) Plain;
        public System.ValueTuple<int, int> LongPlain;
        public System.ValueTuple<int> One;
        public System.ValueTuple Zero;
        public (int a, int) Partly;
        public (int Item1, int Item2) ItemNames;
        public (global::Ns.Point A, string? B) Annotated;
        public (string, int) Text;
        public (string?, int) MaybeText;
        public (int, int, int, int, int, int, int, int, int) Nine;
        public System.ValueTuple<int, int, int, int, int, int, int, System.ValueTuple<int, int>> LongNine;
        public (int A1, int A2, int A3, int A4, int A5, int A6, int A7, int A8, int A9) NineNamed;
        public (int A1, int A2, int A3, int A4, int A5, int A6, int A7, int A8, int Z9) NineRenamed;
        public System.Collections.Generic.IReadOnlyList<(int X, int Y)> ListXy = null!;
        public System.Collections.Generic.IReadOnlyList<(int A, int B)> ListAb = null!;
        public Box<(int A, int B)> BoxAb = null!;
        public Box<(int C, int D)> BoxCd = null!;
        public (int @class, int @event) Keywords;
      }
      """;

  [Theory]
  [InlineData("Ab", "(int A, int B)")]
  [InlineData("Plain", "(int, int)")]
  [InlineData("LongPlain", "(int, int)")]
  [InlineData("ItemNames", "(int Item1, int Item2)")]
  [InlineData("Annotated", "(global::Ns.Point A, string? B)")]
  [InlineData("MaybeText", "(string?, int)")]
  [InlineData("One", "global::System.ValueTuple<int>")]
  [InlineData("NineRenamed", "(int A1, int A2, int A3, int A4, int A5, int A6, int A7, int A8, int Z9)")]
  [InlineData("LongNine", "(int, int, int, int, int, int, int, int, int)")]
  [InlineData("ListXy", "global::System.Collections.Generic.IReadOnlyList<(int X, int Y)>")]
  [InlineData("BoxAb", "global::Box<(int A, int B)>")]
  [InlineData("Keywords", "(int @class, int @event)")]
  public void TupleKeyTextKeepsNamesAndAnnotations(string field, string expected) =>
      Assert.Equal(expected, FieldType(field).ToDisplayString(KeyFormat));

  // The record key and RecordTypeName drop the nullable mark but keep tuple names.
  [Fact]
  public void FullyQualifiedTupleTextKeepsNamesAndDropsTheNullableMark()
  {
    Assert.Equal("(global::Ns.Point A, string B)", FieldType("Annotated").ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
    Assert.Equal("global::Box<(int A, int B)>", FieldType("BoxAb").ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
  }

  // MinimallyQualifiedFormat is the length-error text; ToDisplayString() is the EXPOJSI039 argument.
  [Fact]
  public void TupleMessageTextsKeepNames()
  {
    Assert.Equal("(Point A, string? B)", FieldType("Annotated").ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
    Assert.Equal("(int, int)", FieldType("Plain").ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
    Assert.Equal("(int a, int)", FieldType("Partly").ToDisplayString());
    Assert.Equal("System.ValueTuple<int>", FieldType("One").ToDisplayString());
    Assert.Equal("System.ValueTuple", FieldType("Zero").ToDisplayString());
  }

  // Every ValueTuple spelling is a tuple type, so element count and names come from TupleElements.
  [Theory]
  [InlineData("Plain", 2)]
  [InlineData("LongPlain", 2)]
  [InlineData("One", 1)]
  [InlineData("Zero", 0)]
  [InlineData("Nine", 9)]
  [InlineData("LongNine", 9)]
  public void EveryValueTupleSpellingIsATupleType(string field, int count)
  {
    var type = Assert.IsAssignableFrom<INamedTypeSymbol>(FieldType(field));
    Assert.True(type.IsTupleType);
    Assert.Equal(count, type.TupleElements.Length);
  }

  [Fact]
  public void ExplicitNamesAreMarkedAtEveryPosition()
  {
    Assert.Equal(new[] { true, false }, Explicit("Partly"));
    Assert.Equal(new[] { true, true }, Explicit("ItemNames"));
    Assert.Equal(new[] { false, false }, Explicit("LongPlain"));
    Assert.All(Explicit("NineNamed"), value => Assert.True(value));
    Assert.Equal("A9", ((INamedTypeSymbol)FieldType("NineNamed")).TupleElements[8].Name);
    // The element Name has no '@', so the JavaScript name of @class is "class".
    Assert.Equal("class", ((INamedTypeSymbol)FieldType("Keywords")).TupleElements[0].Name);
  }

  [Fact]
  public void SymbolEqualityKeepsTupleNamesAndIgnoresReferenceNullability()
  {
    var comparer = SymbolEqualityComparer.Default;
    Assert.False(comparer.Equals(FieldType("Ab"), FieldType("Cd")));
    Assert.False(comparer.Equals(FieldType("ListXy"), FieldType("ListAb")));
    Assert.False(comparer.Equals(FieldType("BoxAb"), FieldType("BoxCd")));
    Assert.False(comparer.Equals(FieldType("Plain"), FieldType("ItemNames")));
    Assert.True(comparer.Equals(FieldType("Plain"), FieldType("LongPlain")));
    Assert.True(comparer.Equals(FieldType("Nine"), FieldType("LongNine")));
    Assert.True(comparer.Equals(FieldType("Text"), FieldType("MaybeText")));
  }

  // The compiler writes [TupleElementNames] on the member, and Roslyn reads it back into the
  // tuple symbol, so a record from another assembly keeps its object shape.
  [Fact]
  public void ReferencedAssemblyKeepsTupleNames()
  {
    var reference = GeneratorTestHost.CompileReference(
        "namespace Ref; public sealed record Seg(string Name, (int Start, int End) Range);",
        "TupleFacts.Ref");
    var compilation = Compile("public class Probe { public Ref.Seg? Value; }", reference);
    var seg = compilation.GetTypeByMetadataName("Ref.Seg")!;
    var range = (INamedTypeSymbol)seg.InstanceConstructors
        .OrderByDescending(constructor => constructor.Parameters.Length)
        .First().Parameters[1].Type;

    Assert.Equal("(int Start, int End)", range.ToDisplayString(KeyFormat));
    Assert.Equal(new[] { true, true }, range.TupleElements.Select(element => element.IsExplicitlyNamedTupleElement));
  }

  // Generated record codecs accept a generic record. The tuple codecs rely on it for a record such
  // as Box<(int A, int B)>, and no other test covers a generic record.
  [Fact]
  public void GenericRecordHasARecordCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Box<T>(T Value);

        [ExpoModule("Boxes")]
        public sealed partial class BoxesModule { [JS] public Box<int> Echo(Box<int> box) => box; }
        """);

    Assert.Empty(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
    Assert.Contains(
        "IJavaScriptCodec<global::Expo.TestModules.Box<int>>",
        string.Join("\n", result.GeneratedSources.Select(source => source.Text)),
        StringComparison.Ordinal);
  }

  // One compilation for every field: symbols from two compilations are never equal, which would
  // make the equality assertions pass or fail for the wrong reason.
  private static readonly Lazy<CSharpCompilation> SourceCompilation = new(() => Compile(Source));

  private static ITypeSymbol FieldType(string name)
  {
    var compilation = SourceCompilation.Value;
    Assert.Empty(compilation.GetDiagnostics().Where(item => item.Severity == DiagnosticSeverity.Error));
    return compilation.GetTypeByMetadataName("C")!.GetMembers(name).OfType<IFieldSymbol>().Single().Type;
  }

  private static bool[] Explicit(string field) =>
      ((INamedTypeSymbol)FieldType(field)).TupleElements.Select(element => element.IsExplicitlyNamedTupleElement).ToArray();

  private static CSharpCompilation Compile(string source, params MetadataReference[] references) =>
      CSharpCompilation.Create(
          "TupleFacts",
          new[] { CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest)) },
          ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
              .Split(Path.PathSeparator)
              .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
              .Concat(references),
          new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
}
