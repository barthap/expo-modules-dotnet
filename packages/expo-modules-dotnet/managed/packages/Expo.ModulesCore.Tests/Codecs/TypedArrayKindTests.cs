using Expo.JSI;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The kind table in C# must match the engine: the codecs look up each kind by its global name, and
// an element span is cast with the element size of the table. A table that disagrees with the engine
// would read the wrong number of elements.
public sealed class TypedArrayKindTests
{
  [Fact]
  public void TableListsTheElevenKindsInEnumOrder()
  {
    Assert.Equal(Enum.GetValues<TypedArrayKind>(), TypedArrayKinds.All);
    Assert.Equal(11, TypedArrayKinds.All.Length);
  }

  [Fact]
  public void EveryKindIsAGlobalTypedArrayWithTheTableElementSize()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      foreach (var kind in TypedArrayKinds.All)
      {
        var name = TypedArrayKinds.NameOf(kind);
        var size = TypedArrayKinds.BytesPerElementOf(kind);
        using var result = fixture.Evaluate(
            $"typeof globalThis.{name} === 'function' && {name}.BYTES_PER_ELEMENT === {size} && "
            + $"Object.getPrototypeOf({name}.prototype) === Object.getPrototypeOf(Uint8Array.prototype)",
            "typed-array-kind-table.js");
        Assert.True(result.AsBool(), $"{name} does not match the table.");
      }
      return true;
    });
  }

  [Fact]
  public void BigIntKindsHoldTheFullSixtyFourBitRange()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var result = fixture.Evaluate(
          "(() => { const s = new BigInt64Array([-(2n ** 63n), 2n ** 63n - 1n]); "
          + "const u = new BigUint64Array([2n ** 64n - 1n]); "
          + "return s[0] === -(2n ** 63n) && s[1] === 2n ** 63n - 1n && u[0] === 2n ** 64n - 1n; })()",
          "typed-array-bigint-range.js");
      Assert.True(result.AsBool());
      return true;
    });
  }

  [Fact]
  public void ReflectConstructBuildsASubclassInstance()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var result = fixture.Evaluate(
          "(() => { function Audio() {} Audio.prototype = Object.create(Float32Array.prototype); "
          + "const v = Reflect.construct(Float32Array, [4], Audio); "
          + "return Object.getPrototypeOf(v) === Audio.prototype && v.length === 4; })()",
          "typed-array-reflect-construct.js");
      Assert.True(result.AsBool());
      return true;
    });
  }
}
