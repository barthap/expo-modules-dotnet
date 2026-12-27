using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// Tuples that hold leaves release them through the tuple codec, exactly once. The fixtures live in
// TupleModuleFixtures.cs; counters work as in LeafReleaseModuleTests.cs.
public sealed partial class LeafReleaseModuleTests
{
  private const string TupleSetup =
      "globalThis.ts = globalThis._expoDotnet.modules.TupleScenarios; globalThis.b = new ArrayBuffer(4); true";

  [Theory]
  [InlineData("const r = ts.echoBuffer([b, 1]); String(r[0] === b && r[1] === 1)")]
  [InlineData("const r = ts.echoLabeledBuffer({ data: b, count: 1 }); String(r.data === b && r.count === 1)")]
  public void TupleWithABufferReleasesOnce(string script)
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(TupleSetup);

    leaf.Fixture.ResetCounters();
    var result = leaf.ReadString(script);
    leaf.Fixture.WaitUntilIdle();

    Assert.Equal("true", result);
    // The decoded lease and the returned lease are one object: Release disposes it once.
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public void LaterTupleElementFailureReleasesTheEarlierBufferOnce()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(TupleSetup);

    leaf.Fixture.ResetCounters();
    var result = leaf.ReadString(
        "let failed; try { ts.echoBuffer([b, 'x']); failed = 'no error'; } " +
        "catch (error) { failed = error instanceof Error; } String(failed)");
    leaf.Fixture.WaitUntilIdle();

    Assert.Equal("true", result);
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public void TupleEncodeFailureReleasesTheReturnedBufferOnce()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(TupleSetup);

    leaf.Fixture.ResetCounters();
    var result = leaf.ReadString(
        "let failed; try { ts.brokenBufferTuple(b); failed = 'no error'; } " +
        "catch (error) { failed = error instanceof Error; } String(failed)");
    leaf.Fixture.WaitUntilIdle();

    Assert.Equal("true", result);
    // The decoded lease and the returned Retain() copy share one entry.
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public async Task AsyncTupleResultWithABufferReleasesOnce()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(TupleSetup);

    leaf.Fixture.WaitUntilIdle();
    leaf.Fixture.ResetCounters();
    leaf.StartOutcome("ts.echoBufferAsync([b, 1])");
    await leaf.WaitForOutcomeAsync();
    leaf.Fixture.WaitUntilIdle();

    Assert.Equal(
        "fulfilled:true:1",
        leaf.ReadString("`${__outcome.status}:${__outcome.value[0] === b}:${__outcome.value[1]}`"));
    leaf.WaitForArrayBufferReleases(1u);
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);
  }

  // The pattern of SyncMethodReturningItsInputValueResolvesIt: ReleasedValues also counts traversal
  // temporaries, so the leaf call is compared with a leaf-free twin of the same shape.
  [Fact]
  public void ReturnedTupleValueLeafReleasesOnceAndKeepsIdentity()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(TupleSetup + "; globalThis.o = {}; true");

    leaf.Fixture.ResetCounters();
    Assert.Equal("true", leaf.ReadString("String(ts.echoIntPair([1, 1])[0] === 1)"));
    var twinReleases = leaf.Fixture.Counters.ReleasedValues;

    leaf.Fixture.ResetCounters();
    Assert.Equal("true", leaf.ReadString("String(ts.echoValue([o, 1])[0] === o)"));
    var leafReleases = leaf.Fixture.Counters.ReleasedValues;

    // The decoded element is one wrapper that the tuple codec's Release disposes once.
    Assert.Equal(twinReleases + 1, leafReleases);
  }

  [Fact]
  public void TupleWithASharedObjectKeepsIdentity()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(TupleSetup);

    Assert.Equal("true", leaf.ReadString("const e = new ts.TupleEntry(); String(ts.echoEntry([e, 1])[0] === e)"));
  }
}
