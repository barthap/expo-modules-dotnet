using System.Collections.Concurrent;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// A field name is author text. A C# keyword, or a name that a codec declares for itself, must not
// stop the generated code from compiling. For every name, one record with a plain field, one with
// a leaf field, and one labeled tuple go through one compilation. A keyword in a local breaks the
// parse and so the errors of every later codec, so a clean compilation passes every case, and a
// failing one compiles each name alone to find the names that fail.
public sealed partial class ExpoModulesGeneratorTests
{
  private static readonly string[] KeywordNames = GetKeywordNames(SyntaxFacts.GetReservedKeywordKinds());

  private static readonly string[] ContextualKeywordNames = GetKeywordNames(SyntaxFacts.GetContextualKeywordKinds());

  private static readonly string[] CapitalizedKeywordNames =
      KeywordNames.Select(name => char.ToUpperInvariant(name[0]) + name[1..]).ToArray();

  private static readonly string[] EscapedKeywordNames =
      KeywordNames.Concat(ContextualKeywordNames).Select(name => "@" + name).ToArray();

  // The names that the generated codecs declare as locals or parameters, in both cases.
  private static readonly string[] CodecLocalNames =
  {
    "value", "runtime", "context", "obj", "array", "length", "decoded", "result",
    "Value", "Runtime", "Context", "Obj", "Array", "Length", "Decoded", "Result",
    "__expoValue", "__expoContext", "__expoKind", "__expoPayload0", "__expoDecoded0", "__expoReleaseFailures",
    "__expoField0", "__expoField0Value",
  };

  public static TheoryData<string> CapitalizedKeywordFields() => new(CapitalizedKeywordNames);

  public static TheoryData<string> EscapedKeywordFields() => new(EscapedKeywordNames);

  public static TheoryData<string> CodecLocalFields() => new(CodecLocalNames);

  private static readonly Lazy<string[]> AllRecordFieldNames = new(() =>
  {
    var names = CapitalizedKeywordNames.Concat(EscapedKeywordNames).Concat(CodecLocalNames).ToArray();
    Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());
    return names;
  });

  private static readonly Lazy<string[]> AllRecordFieldNamesErrors = new(() => CompileRecordFieldNames(AllRecordFieldNames.Value));

  private static readonly ConcurrentDictionary<string, Lazy<string[]>> SingleRecordFieldNameErrors = new();

  [Theory]
  [MemberData(nameof(CapitalizedKeywordFields))]
  public void RecordFieldNamedLikeACapitalizedKeywordCompiles(string name) => AssertRecordFieldNameCompiles(name);

  [Theory]
  [MemberData(nameof(EscapedKeywordFields))]
  public void RecordFieldNamedWithAnEscapedKeywordCompiles(string name) => AssertRecordFieldNameCompiles(name);

  [Theory]
  [MemberData(nameof(CodecLocalFields))]
  public void RecordFieldNamedLikeACodecLocalCompiles(string name) => AssertRecordFieldNameCompiles(name);

  private static void AssertRecordFieldNameCompiles(string name)
  {
    if (AllRecordFieldNamesErrors.Value.Length == 0)
    {
      return;
    }

    var errors = SingleRecordFieldNameErrors
        .GetOrAdd(name, key => new Lazy<string[]>(() => CompileRecordFieldNames(new[] { key })))
        .Value;
    Assert.True(errors.Length == 0, $"Field '{name}' has {errors.Length} errors:\n{string.Join("\n", errors.Take(3))}");
  }

  private static string[] CompileRecordFieldNames(IReadOnlyList<string> names)
  {
    var declarations = new StringBuilder();
    var members = new StringBuilder();
    for (var index = 0; index < names.Count; index++)
    {
      var name = names[index];
      declarations.AppendLine($"public sealed record Plain{index}(string {name}, int Tail);");
      declarations.AppendLine($"public sealed record Leaf{index}(byte[] {name}, int Tail);");
      members.AppendLine($"[JS] public Plain{index} EchoPlain{index}(Plain{index} record) => record;");
      members.AppendLine($"[JS] public Leaf{index} EchoLeaf{index}(Leaf{index} record) => record;");
      members.AppendLine($"[JS] public (string {name}, int Count) EchoTuple{index}((string {name}, int Count) tuple) => tuple;");
    }

    var result = GeneratorTestHost.Run(ModuleSource(declarations.ToString(), members.ToString()));
    return result.Diagnostics
        .Where(item => item.Severity == DiagnosticSeverity.Error)
        .Select(item => $"{item}\n    {item.Location.SourceTree?.GetText().Lines[item.Location.GetLineSpan().StartLinePosition.Line].ToString().Trim()}")
        .ToArray();
  }

  private static string[] GetKeywordNames(IEnumerable<SyntaxKind> kinds) =>
      kinds.Select(SyntaxFacts.GetText).Where(text => char.IsLetter(text[0])).Distinct().ToArray();
}
