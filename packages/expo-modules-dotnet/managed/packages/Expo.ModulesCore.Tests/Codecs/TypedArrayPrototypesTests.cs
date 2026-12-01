using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The prototype cache of the typed array and DataView probes. The testhost counts the owned value
// handles that managed code holds (OwnedValuesTracked, a live count that ResetCounters does not
// clear) and every release (ReleasedValues), so these tests see what the cache holds and what it
// lets go. Prototypes and functions are objects, so each held handle is tracked.
public sealed class TypedArrayPrototypesTests
{
  // The prototype of each of the eleven kinds and of DataView, the isPrototypeOf function read from
  // each of those 12 prototypes, and %TypedArray%.prototype.
  private const uint HeldHandles = 25;

  private static void Run(HermesRuntimeFixture fixture, string source)
  {
    fixture.Runtime.Execute(_ =>
    {
      fixture.Evaluate(source, "prototypes-setup.js").Dispose();
      return 0;
    });
    fixture.WaitUntilIdle();
  }

  private static void Probe(
      HermesRuntimeFixture fixture, TypedArrayPrototypes prototypes, string source, TypedArrayKind kind, bool expected)
  {
    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "prototypes-probe.js");
      Assert.Equal(expected, prototypes.IsKind(value.Ref, runtime, kind));
      return 0;
    });
    fixture.WaitUntilIdle();
  }

  private static void DisposeOnRuntime(HermesRuntimeFixture fixture, IDisposable disposable)
  {
    fixture.Runtime.Execute(_ =>
    {
      disposable.Dispose();
      return 0;
    });
    fixture.WaitUntilIdle();
  }

  [Fact]
  public void TheFirstProbeReadsEveryPrototypeAndLaterProbesHoldNoMore()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var prototypes = new TypedArrayPrototypes();
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, prototypes, "new Float32Array(2)", TypedArrayKind.Float32Array, expected: true);
    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);

    fixture.Runtime.Execute(runtime =>
    {
      using var floats = fixture.Evaluate("new Float32Array(2)", "prototypes-again.js");
      using var view = fixture.Evaluate("new DataView(new ArrayBuffer(2))", "prototypes-view.js");
      Assert.True(prototypes.IsKind(floats.Ref, runtime, TypedArrayKind.Float32Array));
      Assert.False(prototypes.IsKind(floats.Ref, runtime, TypedArrayKind.Int8Array));
      Assert.Equal(TypedArrayKind.Float32Array, prototypes.ProbeAnyKind(floats.Ref, runtime));
      Assert.True(prototypes.IsDataView(view.Ref, runtime));
      Assert.False(prototypes.IsDataView(floats.Ref, runtime));
      Assert.Null(prototypes.ProbeAnyKind(view.Ref, runtime));
      return 0;
    });
    fixture.WaitUntilIdle();
    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);

    DisposeOnRuntime(fixture, prototypes);
  }

  // A closed cache does not read the globals again, so it cannot hold handles that nothing
  // releases.
  [Fact]
  public void DisposeReleasesEachHeldHandleOnceAndClosesTheCache()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var prototypes = new TypedArrayPrototypes();
    var before = fixture.Counters.OwnedValuesTracked;
    Probe(fixture, prototypes, "new Float32Array(2)", TypedArrayKind.Float32Array, expected: true);

    fixture.ResetCounters();
    fixture.Runtime.Execute(_ =>
    {
      prototypes.Dispose();
      prototypes.Dispose();
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(HeldHandles, fixture.Counters.ReleasedValues);
    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
    fixture.Runtime.Execute(runtime =>
    {
      using var floats = fixture.Evaluate("new Float32Array(2)", "prototypes-closed.js");
      Assert.Throws<ObjectDisposedException>(
          () => prototypes.IsKind(floats.Ref, runtime, TypedArrayKind.Float32Array));
      Assert.Throws<ObjectDisposedException>(() => prototypes.ProbeAnyKind(floats.Ref, runtime));
      Assert.Throws<ObjectDisposedException>(() => prototypes.IsDataView(floats.Ref, runtime));
      return 0;
    });
    fixture.WaitUntilIdle();
    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
  }

  // Production order: prepare the runtime (sweeps live owned handles on the runtime executor), then
  // invalidate it, then tear down the managed context, which disposes the cache off the runtime
  // thread. The dispose must not abandon a handle.
  [Fact]
  public void ProductionOrderTeardownSweepsTheHeldHandlesBeforeTheCacheIsDisposed()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var prototypes = new TypedArrayPrototypes();
    var before = fixture.Counters.OwnedValuesTracked;
    Probe(fixture, prototypes, "new Float32Array(2)", TypedArrayKind.Float32Array, expected: true);
    var tracked = fixture.Counters.OwnedValuesTracked;
    var swept = fixture.Counters.OwnedValuesSwept;
    var abandoned = fixture.Counters.OwnedValuesAbandoned;
    Assert.Equal(before + HeldHandles, tracked);

    fixture.PrepareRuntimeForInvalidation();
    fixture.InvalidateRuntimeForTesting();
    prototypes.Dispose();

    Assert.Equal(swept + tracked, fixture.Counters.OwnedValuesSwept);
    Assert.Equal(abandoned, fixture.Counters.OwnedValuesAbandoned);
  }

  // (Q1) The cache reads the globals once. A constructor absent at that read stays absent, and a
  // global changed later is not seen.
  [Fact]
  public void AGlobalAbsentAtTheFirstProbeStaysAbsentAndALaterChangeIsNotSeen()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var prototypes = new TypedArrayPrototypes();
    Run(fixture,
        "globalThis.big = new BigUint64Array(1); globalThis.floats = new Float32Array(1); "
        + "globalThis.savedBig = BigUint64Array; globalThis.BigUint64Array = undefined; true");
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, prototypes, "floats", TypedArrayKind.Float32Array, expected: true);
    // BigUint64Array.prototype and its isPrototypeOf are not held.
    Assert.Equal(before + HeldHandles - 2, fixture.Counters.OwnedValuesTracked);

    Run(fixture, "globalThis.BigUint64Array = savedBig; globalThis.Float32Array = undefined; true");
    Probe(fixture, prototypes, "big", TypedArrayKind.BigUint64Array, expected: false);
    Probe(fixture, prototypes, "floats", TypedArrayKind.Float32Array, expected: true);
    fixture.Runtime.Execute(runtime =>
    {
      using var big = fixture.Evaluate("big", "prototypes-big.js");
      using var floats = fixture.Evaluate("floats", "prototypes-floats.js");
      Assert.Null(prototypes.ProbeAnyKind(big.Ref, runtime));
      Assert.Equal(TypedArrayKind.Float32Array, prototypes.ProbeAnyKind(floats.Ref, runtime));
      return 0;
    });
    fixture.WaitUntilIdle();

    DisposeOnRuntime(fixture, prototypes);
  }

  // The kinds are read before DataView, so the failure comes after 22 handles were taken.
  [Fact]
  public void AFailedFirstReadHoldsNothingAndTheNextProbeReadsAgain()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var prototypes = new TypedArrayPrototypes();
    Run(fixture,
        "globalThis.savedDataView = DataView; Object.defineProperty(globalThis, 'DataView', "
        + "{ configurable: true, get() { throw new Error('no DataView'); } }); true");
    var before = fixture.Counters.OwnedValuesTracked;

    fixture.Runtime.Execute(runtime =>
    {
      using var floats = fixture.Evaluate("new Float32Array(2)", "prototypes-fail.js");
      Assert.Throws<InvalidOperationException>(
          () => prototypes.IsKind(floats.Ref, runtime, TypedArrayKind.Float32Array));
      return 0;
    });
    fixture.WaitUntilIdle();
    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);

    Run(fixture,
        "Object.defineProperty(globalThis, 'DataView', "
        + "{ configurable: true, writable: true, value: savedDataView }); true");
    Probe(fixture, prototypes, "new Float32Array(2)", TypedArrayKind.Float32Array, expected: true);
    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);

    DisposeOnRuntime(fixture, prototypes);
  }

  // The first read runs the Int8Array getter, and the getter probes once with the same cache while
  // the outer read is still in progress. The inner probe fills the cache, and the outer read lets
  // its own handles go.
  [Fact]
  public void AProbeInsideTheFirstReadLeavesOneSetOfHandles()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var prototypes = new TypedArrayPrototypes();
    fixture.Runtime.Execute(runtime =>
    {
      using var probe = runtime.CreateHostFunction(
          "probe",
          1,
          (callbackRuntime, _, arguments, _) => callbackRuntime.CreateBool(
              prototypes.IsKind(arguments.GetValue(0), callbackRuntime, TypedArrayKind.Float32Array)),
          new object());
      using var probeValue = probe.AsValue();
      using var global = runtime.Global();
      global.SetProperty("probe", probeValue);
      return 0;
    });
    Run(fixture,
        "globalThis.inner = 'not run'; (() => { const saved = Int8Array; let inside = false; "
        + "Object.defineProperty(globalThis, 'Int8Array', { configurable: true, get() { "
        + "if (!inside) { inside = true; globalThis.inner = probe(new Float32Array(1)); inside = false; } "
        + "return saved; } }); })(); true");
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, prototypes, "new Float32Array(2)", TypedArrayKind.Float32Array, expected: true);

    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);
    fixture.Runtime.Execute(_ =>
    {
      using var inner = fixture.Evaluate("String(globalThis.inner)", "prototypes-inner.js");
      Assert.Equal("true", inner.AsString());
      return 0;
    });

    DisposeOnRuntime(fixture, prototypes);
  }

  [Fact]
  public void TheContextReleasesItsCacheAtTeardown()
  {
    var unfilled = CountContextTeardown(fill: false);
    var filled = CountContextTeardown(fill: true);

    Assert.Equal(unfilled + HeldHandles, filled);
  }

  // Test host order: the context is disposed with runtime access, before the runtime.
  private static uint CountContextTeardown(bool fill)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = fixture.Runtime.Execute(runtime => CodecTestContext.Create(runtime));
    if (fill)
    {
      Probe(fixture, context.TypedArrayPrototypes, "new Float32Array(2)", TypedArrayKind.Float32Array, expected: true);
    }

    fixture.ResetCounters();
    DisposeOnRuntime(fixture, context);
    var released = fixture.Counters.ReleasedValues;
    Assert.Throws<ObjectDisposedException>(() => context.TypedArrayPrototypes);
    return released;
  }
}
