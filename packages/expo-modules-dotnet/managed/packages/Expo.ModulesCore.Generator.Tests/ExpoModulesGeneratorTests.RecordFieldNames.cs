using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// An authored name is C# text in the generated code, so a keyword or a name that a codec declares
// for itself must not break the build. Each test compiles all names together. A keyword in a local
// breaks the parse and every later error, so on a failure each name is compiled alone and the
// failing names are listed with their first error.
public sealed partial class ExpoModulesGeneratorTests
{
  private static readonly string[] ReservedKeywords = GetKeywordNames(SyntaxFacts.GetReservedKeywordKinds());

  private static readonly string[] ContextualKeywords = GetKeywordNames(SyntaxFacts.GetContextualKeywordKinds());

  [Fact]
  public void RecordAndTupleFieldNamesCompile()
  {
    var names = ReservedKeywords.Select(name => char.ToUpperInvariant(name[0]) + name[1..])
        .Concat(ReservedKeywords.Concat(ContextualKeywords).Select(name => "@" + name))
        // The names that the generated codecs declare as locals or parameters, in both cases.
        .Concat(new[]
        {
          "value", "runtime", "context", "obj", "array", "length", "decoded", "result",
          "Value", "Runtime", "Context", "Obj", "Array", "Length", "Decoded", "Result",
          "__expoValue", "__expoContext", "__expoKind", "__expoPayload0", "__expoDecoded0", "__expoReleaseFailures",
          "__expoField0", "__expoField0Value",
        })
        .ToArray();
    Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());

    AssertEveryNameCompiles(names, RecordFieldNamesSource);
  }

  // The members that generated code reaches through `module.<name>` or `value.<name>`.
  [Fact]
  public void KeywordMemberNamesCompile() =>
      AssertEveryNameCompiles(ReservedKeywords.Select(name => "@" + name).ToArray(), MemberNamesSource);

  private static void AssertEveryNameCompiles(IReadOnlyList<string> names, Func<IReadOnlyList<string>, string> source)
  {
    if (CompileErrors(source(names)).Length == 0)
    {
      return;
    }

    var failures = names
        .Select(name => (Name: name, Errors: CompileErrors(source(new[] { name }))))
        .Where(item => item.Errors.Length > 0)
        .Select(item => $"{item.Name}: {item.Errors[0]}")
        .ToArray();
    Assert.Fail(failures.Length == 0
        ? "The names compile alone but not together."
        : $"{failures.Length} of {names.Count} names do not compile:\n{string.Join("\n", failures)}");
  }

  private static string[] CompileErrors(string source) =>
      GeneratorTestHost.Run(source).Diagnostics
          .Where(item => item.Severity == DiagnosticSeverity.Error)
          .Select(item => $"{item.GetMessage()} in `{item.Location.SourceTree?.GetText().Lines[item.Location.GetLineSpan().StartLinePosition.Line].ToString().Trim()}`")
          .ToArray();

  // A record with a plain field, a record with a leaf field, and two labeled tuples for each name.
  private static string RecordFieldNamesSource(IReadOnlyList<string> names)
  {
    var declarations = new StringBuilder();
    var members = new StringBuilder();
    for (var index = 0; index < names.Count; index++)
    {
      var name = names[index];
      declarations.AppendLine($"public sealed record Plain{index}(string {name}, int Tail);");
      declarations.AppendLine($"public sealed record Leaf{index}(ArrayBuffer {name}, int Tail);");
      members.AppendLine($"[JS] public Plain{index} EchoPlain{index}(Plain{index} record) => record;");
      members.AppendLine($"[JS] public Leaf{index} EchoLeaf{index}(Leaf{index} record) => record;");
      members.AppendLine($"[JS] public (string {name}, int Count) EchoTuple{index}((string {name}, int Count) tuple) => tuple;");
      members.AppendLine($"[JS] public (ArrayBuffer {name}, int Count) EchoLeafTuple{index}((ArrayBuffer {name}, int Count) tuple) => tuple;");
    }

    return ModuleSource(declarations.ToString(), members.ToString());
  }

  // Every kind of member that the generator calls by name: sync, async, and span methods, a
  // property, a constant, lifecycle and observing hooks, the members of a shared object, and the
  // payload property of a union case.
  private static string MemberNamesSource(IReadOnlyList<string> names)
  {
    var declarations = new StringBuilder();
    for (var index = 0; index < names.Count; index++)
    {
      var name = names[index];
      declarations.AppendLine($$"""
          [ExpoModule("SyncMethod{{index}}")] public sealed partial class SyncMethod{{index}} { [JS] public int {{name}}(int x) => x; }
          [ExpoModule("AsyncMethod{{index}}")] public sealed partial class AsyncMethod{{index}} { [JS] public Task<int> {{name}}(int x) => Task.FromResult(x); }
          [ExpoModule("SpanMethod{{index}}")] public sealed partial class SpanMethod{{index}} { [JS] public int {{name}}(ReadOnlySpan<byte> x) => x.Length; }
          [ExpoModule("Property{{index}}")] public sealed partial class Property{{index}} { [JS] public int {{name}} { get; set; } }
          [ExpoModule("Constant{{index}}")] public sealed partial class Constant{{index}} { [JS] [Constant] public int {{name}} => 1; }
          [ExpoModule("Create{{index}}")] public sealed partial class Create{{index}} { [OnCreate] public void {{name}}() { } }
          [ExpoModule("Destroy{{index}}")] public sealed partial class Destroy{{index}} { [OnDestroy] public void {{name}}() { } }
          [ExpoModule("Start{{index}}")] [Events("change")] public sealed partial class Start{{index}} { [OnStartObserving("change")] public void {{name}}() { } }
          [ExpoModule("Stop{{index}}")] [Events("change")] public sealed partial class Stop{{index}} { [OnStopObserving("change")] public void {{name}}() { } }
          [ExpoSharedObject("SharedMethod{{index}}")] public sealed partial class SharedMethod{{index}} : SharedObject { [JS] public SharedMethod{{index}}() { } [JS] public int {{name}}(int x) => x; }
          [ExpoSharedObject("SharedProperty{{index}}")] public sealed partial class SharedProperty{{index}} : SharedObject { [JS] public SharedProperty{{index}}() { } [JS] public int {{name}} { get; set; } }
          [Union] public abstract record Union{{index}} { public sealed record Plain(string {{name}}) : Union{{index}}; public sealed record Leaf(ArrayBuffer {{name}}) : Union{{index}}; }
          [ExpoModule("Registry{{index}}", Classes = new[] { typeof(SharedMethod{{index}}), typeof(SharedProperty{{index}}) })]
          public sealed partial class Registry{{index}} { [JS] public Union{{index}} Echo(Union{{index}} value) => value; }
          """);
    }

    return ModuleSource(declarations.ToString(), string.Empty);
  }

  private static string[] GetKeywordNames(IEnumerable<SyntaxKind> kinds) =>
      kinds.Select(SyntaxFacts.GetText).Where(text => char.IsLetter(text[0])).Distinct().ToArray();
}
