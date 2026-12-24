using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The tests that generated union codecs call. Each one answers for the value as its payload codec
// would, so these cases pin what a test accepts and what it refuses.
public sealed class UnionCaseProbeTests
{
  private delegate bool Check(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context);

  private static bool Test(string source, Check test)
  {
    using var fixture = HermesRuntimeFixture.Create();
    return fixture.Runtime.Execute(runtime =>
    {
      var context = CodecTestContext.Create(runtime);
      try
      {
        using var value = fixture.Evaluate(source, "union-case-probe.js");
        return test(value.Ref, runtime, context);
      }
      finally
      {
        context.Dispose();
      }
    });
  }

  [Theory]
  [InlineData("({ x: 1, y: 2 })", true)]
  [InlineData("({ x: 1 })", false)]
  [InlineData("({ y: 2, x: 1 })", true)]
  [InlineData("({ x: null, y: null })", true)]
  [InlineData("({ x: undefined, y: 2 })", false)]
  [InlineData("Object.create({ x: 1, y: 2 })", true)]
  [InlineData("new Proxy({}, { get: () => 1, has: () => false })", true)]
  public void HasPropertiesAcceptsEveryPropertyThatReadsAsDefined(string source, bool expected)
  {
    Assert.Equal(expected, Test(source, (value, _, _) => UnionCaseProbe.HasProperties(value, ["x", "y"])));
  }

  // The properties are read in order and the read stops at the first undefined one, so a getter
  // after it does not run.
  [Fact]
  public void HasPropertiesStopsAtTheFirstUndefinedProperty()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var ran = fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          "globalThis.ran = false; ({ get y() { globalThis.ran = true; return 1; } })", "union-case-probe-order.js");
      Assert.False(UnionCaseProbe.HasProperties(value.Ref, ["x", "y"]));
      using var result = fixture.Evaluate("globalThis.ran", "union-case-probe-ran.js");
      return result.AsBool();
    });

    Assert.False(ran);
  }

  [Fact]
  public void HasPropertiesWithNoNamePasses()
  {
    Assert.True(Test("({})", (value, _, _) => UnionCaseProbe.HasProperties(value, [])));
  }

  [Theory]
  [InlineData("[1]", true)]
  [InlineData("({})", false)]
  [InlineData("({ length: 1 })", false)]
  [InlineData("new Proxy([1], {})", true)]
  public void IsArrayFollowsArrayIsArray(string source, bool expected)
  {
    Assert.Equal(expected, Test(source, UnionCaseProbe.IsArray));
  }

  [Theory]
  [InlineData("new Uint8Array(1)", true)]
  [InlineData("new Float64Array(1)", true)]
  [InlineData("new DataView(new ArrayBuffer(1))", false)]
  [InlineData("({})", false)]
  [InlineData("[1]", false)]
  public void IsTypedArrayWithNoKindAcceptsEveryKind(string source, bool expected)
  {
    Assert.Equal(expected, Test(source, UnionCaseProbe.IsTypedArray));
  }

  [Theory]
  [InlineData("new Float32Array(1)", true)]
  [InlineData("new Float64Array(1)", false)]
  [InlineData("({})", false)]
  public void IsTypedArrayWithAKindAcceptsOnlyThatKind(string source, bool expected)
  {
    Assert.Equal(
        expected,
        Test(source, (value, runtime, context) => UnionCaseProbe.IsTypedArray(value, runtime, context, TypedArrayKind.Float32Array)));
  }

  [Theory]
  [InlineData("new DataView(new ArrayBuffer(1))", true)]
  [InlineData("new Uint8Array(1)", false)]
  [InlineData("({})", false)]
  public void IsDataViewAcceptsOnlyADataView(string source, bool expected)
  {
    Assert.Equal(expected, Test(source, UnionCaseProbe.IsDataView));
  }
}
