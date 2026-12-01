using Expo.JSI;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// JavaScriptObject follows the JavaScriptValue rules in every codec position: generated glue owns
// an argument for the call, or until the Task completes, and releases it once; a returned or encoded
// object keeps its identity.
public sealed partial class LeafReleaseModuleTests
{
  private const string ObjectSetup =
      "globalThis.ol = globalThis._expoDotnet.modules.ObjectLeaf; " +
      "globalThis.t = f => { try { return String(f()); } catch (e) { return 'ERR:' + e.message; } }; " +
      "globalThis.x = { label: 'x' }; true";

  private static uint Tracked(LeafReleaseFixture leaf)
  {
    leaf.Fixture.WaitUntilIdle();
    return leaf.Fixture.Counters.OwnedValuesTracked;
  }

  [Fact]
  public void ObjectParameterAcceptsEveryObjectAndReleasesItAtCallEnd()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(ObjectSetup);
    leaf.ReadString("ol.describe(x)");
    var before = Tracked(leaf);

    Assert.Equal(
        "x|array|fn",
        leaf.ReadString(
            "[ol.describe(x), ol.describe(Object.assign([1], { label: 'array' })), " +
            "ol.describe(Object.assign(function () {}, { label: 'fn' }))].join('|')"));

    Assert.Equal(before, Tracked(leaf));
  }

  [Fact]
  public void NonObjectsAreRejectedBeforeAuthoredCodeRuns()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(ObjectSetup);
    ObjectLeafModule.Calls = 0;

    var text = leaf.ReadString(
        "[t(() => ol.describe(5)), t(() => ol.describe('x')), t(() => ol.describe(true)), " +
        "t(() => ol.describe(Symbol('s'))), t(() => ol.describe(null)), t(() => ol.describe(undefined))].join('|')");

    Assert.All(text.Split('|'), part => Assert.Contains("Value is not an object.", part, StringComparison.Ordinal));
    Assert.Equal(0, ObjectLeafModule.Calls);
    Assert.Equal(
        "null|null|x",
        leaf.ReadString("[ol.describeOptional(null), ol.describeOptional(undefined), ol.describeOptional(x)].join('|')"));
    Assert.Contains("Value is not an object.", leaf.ReadString("t(() => ol.describeOptional(5))"), StringComparison.Ordinal);
  }

  [Fact]
  public void ReturnAndPropertyKeepIdentity()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(ObjectSetup);
    leaf.ReadString("String(ol.same(x) === x)");
    var before = Tracked(leaf);

    Assert.Equal("true", leaf.ReadString("String(ol.same(x) === x)"));
    Assert.Equal(before, Tracked(leaf));

    Assert.Equal("null", leaf.ReadString("String(ol.stored)"));
    leaf.Run("ol.stored = x; true");
    Assert.Equal(before + 1u, Tracked(leaf));
    Assert.Equal("true|true", leaf.ReadString("[ol.stored === x, ol.stored === x].join('|')"));
    Assert.Equal(before + 1u, Tracked(leaf));
    leaf.Run("ol.stored = null; true");
    Assert.Equal(before, Tracked(leaf));
  }

  // A pending async call may hold other tracked handles, so the object argument is measured against
  // the leaf-free twin HoldTextAsync: one more handle while pending, none after.
  [Fact]
  public async Task AsyncArgumentLivesUntilTheTaskCompletes()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(ObjectSetup);
    await SettleAsync(leaf, "ol.holdTextAsync('x')");
    await SettleAsync(leaf, "ol.holdAsync(x)");
    await SettleAsync(leaf, "ol.holdAndFailAsync(x)");
    await SettleAsync(leaf, "ol.sameAsync(x)");
    var before = Tracked(leaf);

    var twin = await PendingDeltaAsync(leaf, "ol.holdTextAsync('x')", before);
    Assert.Equal(twin + 1u, await PendingDeltaAsync(leaf, "ol.holdAsync(x)", before));
    Assert.Equal("fulfilled:x", leaf.ReadString("`${__outcome.status}:${__outcome.value}`"));
    Assert.Equal(twin + 1u, await PendingDeltaAsync(leaf, "ol.holdAndFailAsync(x)", before));
    Assert.Equal("rejected", leaf.ReadString("__outcome.status"));
    await SettleAsync(leaf, "ol.sameAsync(x)");
    Assert.Equal("fulfilled:true", leaf.ReadString("`${__outcome.status}:${__outcome.value === x}`"));
    Assert.Equal(before, Tracked(leaf));
  }

  // Starts the call with the gate closed, reads the gauge while the Task is pending, then opens the
  // gate and checks that the gauge is back to `before`.
  private static async Task<uint> PendingDeltaAsync(LeafReleaseFixture leaf, string expression, uint before)
  {
    ObjectLeafModule.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    leaf.StartOutcome(expression);
    var pending = Tracked(leaf) - before;
    ObjectLeafModule.Gate.SetResult();
    await leaf.WaitForOutcomeAsync();
    Assert.Equal(before, Tracked(leaf));
    return pending;
  }

  private static async Task SettleAsync(LeafReleaseFixture leaf, string expression)
  {
    ObjectLeafModule.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    ObjectLeafModule.Gate.SetResult();
    leaf.StartOutcome(expression);
    await leaf.WaitForOutcomeAsync();
  }

  [Fact]
  public void RetainedCopyOutlivesTheCall()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(ObjectSetup);
    leaf.Run("ol.keep(x); ol.forget(); true");
    var before = Tracked(leaf);

    leaf.Run("ol.keep(x); true");
    Assert.Equal(before + 1u, Tracked(leaf));
    Assert.Equal("x", leaf.ReadString("ol.readKept()"));
    leaf.Run("ol.forget(); true");
    Assert.Equal(before, Tracked(leaf));
  }

  [Fact]
  public void ObjectComposesInRecordsListsDictionariesCallbacksAndEvents()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(ObjectSetup + "; globalThis.seen = null; ol.addListener('target', v => { seen = v; }); true");
    const string Calls =
        "[ol.hold({ target: x, label: 'h' }), " +
        "(() => { const r = ol.echoList([x, x]); return r[0] === x && r[1] === x; })(), " +
        "(() => { const r = ol.echoMap({ a: x, b: null }); return r.a === x && r.b === null; })(), " +
        "ol.emitTarget(x), seen === x].join('|')";
    leaf.ReadString(Calls);
    var before = Tracked(leaf);

    Assert.Equal("h:x|true|true|x|true", leaf.ReadString(Calls));
    Assert.Equal(before, Tracked(leaf));

    // The context keeps each decoded callback, so the object call is measured against the text twin.
    leaf.ReadString("ol.forwardText('x', v => v)");
    leaf.ReadString("ol.forward(x, v => v)");
    var beforeTwin = Tracked(leaf);
    Assert.Equal("x:x", leaf.ReadString("ol.forwardText('x', v => v)"));
    var twin = Tracked(leaf) - beforeTwin;
    var beforeObject = Tracked(leaf);
    Assert.Equal("same:x", leaf.ReadString("ol.forward(x, v => ({ label: v === x ? 'same' : 'other' }))"));
    Assert.Equal(twin, Tracked(leaf) - beforeObject);
  }
}
