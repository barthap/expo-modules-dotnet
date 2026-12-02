using System;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

// The generator exports [JS] members only from an [ExpoModule] class and from a sealed
// [ExpoSharedObject] class. A [JS] member on another class that derives from SharedObject is
// never reachable from JavaScript, so the author must get a build error at that member instead
// of a member that is silently missing.
public sealed partial class ExpoModulesGeneratorTests
{
  private static GeneratorRunResult RunWithSharedObjectBase(string baseModifiers, string baseMember) =>
      GeneratorTestHost.Run(
          $$"""
          #nullable enable
          using System.Threading.Tasks;
          using Expo.ModulesCore;

          namespace Expo.TestModules;

          public {{baseModifiers}} class PathBase : SharedObject
          {
            {{baseMember}}
          }

          [ExpoSharedObject("FileEntry")]
          public sealed partial class FileEntry : PathBase
          {
            [JS] public FileEntry() {}

            [JS] public string Own() => "own";
          }

          [ExpoModule("Paths", Classes = new[] { typeof(FileEntry) })]
          public sealed partial class PathsModule
          {
            [JS] public int M(FileEntry entry) => 0;
          }
          """
      );

  [Theory]
  [InlineData("[JS] public string Name() => \"n\";", "Name")]
  [InlineData("[JS] public Task<string> NameAsync() => Task.FromResult(\"n\");", "NameAsync")]
  [InlineData("[JS] public string Label => \"l\";", "Label")]
  [InlineData("[JS] public string Label { get; set; } = \"l\";", "Label")]
  [InlineData("[JS] protected PathBase() {}", "PathBase")]
  [InlineData("[JS] public bool this[int i] => true;", "this[]")]
  public void JsMemberOnAbstractSharedObjectBaseIsRejected(string baseMember, string memberName)
  {
    var result = RunWithSharedObjectBase("abstract", baseMember);

    var diagnostic = Assert.Single(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
    Assert.Equal("EXPOJSI023", diagnostic.Id);
    Assert.Equal(
        $"'{memberName}' cannot be exported to JavaScript: it is declared on the abstract shared-object base 'PathBase', and only a sealed [ExpoSharedObject] class exports [JS] members",
        diagnostic.GetMessage()
    );
    // The diagnostic points at the member in the base, not at the sealed class that inherits it.
    var line = diagnostic.Location.SourceTree!.GetText().Lines[diagnostic.Location.GetLineSpan().StartLinePosition.Line].ToString();
    Assert.Contains(baseMember, line, StringComparison.Ordinal);
    AssertNoCompilerErrors(result);
    // The members of the sealed class stay exported.
    Assert.Contains("\"own\"", GeneratedText(result), StringComparison.Ordinal);
  }

  [Fact]
  public void JsMemberOnUnattributedConcreteSharedObjectClassIsRejected()
  {
    var result = RunWithSharedObjectBase("", "[JS] public string Name() => \"n\";");

    // The sealed class also reports its own rule for a concrete base; this test is about the member.
    var diagnostic = Assert.Single(
        result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>(),
        item => item.GetMessage().StartsWith("'Name'", StringComparison.Ordinal));
    Assert.Equal("EXPOJSI023", diagnostic.Id);
    Assert.Equal(
        "'Name' cannot be exported to JavaScript: its class 'PathBase' derives from SharedObject and is not marked [ExpoSharedObject]",
        diagnostic.GetMessage()
    );
  }

  // An abstract base without [JS] members reports nothing, and the sealed class stays exported.
  [Fact]
  public void AbstractSharedObjectBaseWithoutJsMembersReportsNothing()
  {
    var result = RunWithSharedObjectBase("abstract", "public string Helper() => \"h\";");

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains("\"own\"", GeneratedText(result), StringComparison.Ordinal);
  }

  // [JS] on a class that has nothing to do with shared objects is out of this rule.
  [Fact]
  public void JsMemberOnUnrelatedClassReportsNothing()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed class Plain
        {
          [JS] public string Name() => "n";
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
  }
}
