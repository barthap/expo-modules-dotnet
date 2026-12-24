using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The Array.isArray function that the list and tuple tests of generated unions call. The testhost
// counts the owned value handles that managed code holds (OwnedValuesTracked, a live count that
// ResetCounters does not clear) and every release (ReleasedValues), so these tests see what the
// probe holds and what it lets go.
public sealed class ArrayProbeTests
{
  // The one Array.isArray function.
  private const uint HeldHandles = 1;

  private static void Run(HermesRuntimeFixture fixture, string source)
  {
    fixture.Runtime.Execute(_ =>
    {
      fixture.Evaluate(source, "array-probe-setup.js").Dispose();
      return 0;
    });
    fixture.WaitUntilIdle();
  }

  private static void Probe(HermesRuntimeFixture fixture, ArrayProbe probe, string source, bool expected)
  {
    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "array-probe.js");
      Assert.Equal(expected, probe.IsArray(value.Ref, runtime));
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
  public void TheFirstTestHoldsOneFunctionAndLaterTestsHoldNoMore()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, probe, "[1]", expected: true);
    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);

    Probe(fixture, probe, "({})", expected: false);
    Probe(fixture, probe, "({ length: 1 })", expected: false);
    Probe(fixture, probe, "[]", expected: true);
    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);

    DisposeOnRuntime(fixture, probe);
  }

  // A closed probe does not read the globals again, so it cannot hold a handle that nothing
  // releases.
  [Fact]
  public void DisposeReleasesTheFunctionOnceAndClosesTheProbe()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    var before = fixture.Counters.OwnedValuesTracked;
    Probe(fixture, probe, "[1]", expected: true);

    fixture.ResetCounters();
    fixture.Runtime.Execute(_ =>
    {
      probe.Dispose();
      probe.Dispose();
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(HeldHandles, fixture.Counters.ReleasedValues);
    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("[1]", "array-probe-closed.js");
      Assert.Throws<ObjectDisposedException>(() => probe.IsArray(value.Ref, runtime));
      return 0;
    });
    fixture.WaitUntilIdle();
    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
  }

  // The function is read once, so a test that trusts a global that an app replaced later would give
  // a verdict that the standard function would not.
  [Fact]
  public void AFunctionReplacedAfterTheFirstTestIsNotSeen()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    Probe(fixture, probe, "[1]", expected: true);

    Run(fixture, "Array.isArray = () => false; true");

    Probe(fixture, probe, "[1]", expected: true);
    DisposeOnRuntime(fixture, probe);
  }

  // Without a function the test passes, so the codec decides. A function that appears later is not
  // read, because the first read ended.
  [Fact]
  public void AMissingFunctionPassesEveryValueForTheLifeOfTheProbe()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    Run(fixture, "globalThis.savedIsArray = Array.isArray; Array.isArray = undefined; true");
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, probe, "({})", expected: true);
    Run(fixture, "Array.isArray = savedIsArray; true");
    Probe(fixture, probe, "({})", expected: true);

    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
    DisposeOnRuntime(fixture, probe);
  }

  // A function that gives a verdict that is not a boolean does not refuse the value.
  [Fact]
  public void AVerdictThatIsNotABooleanDoesNotRefuseTheValue()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    Run(fixture, "Array.isArray = () => 'no'; true");

    Probe(fixture, probe, "({})", expected: true);

    DisposeOnRuntime(fixture, probe);
  }

  // The verdict of a function that is not Array.isArray can be an object, and the test releases it.
  // A boolean verdict holds no handle, so only an object shows a verdict that is not released.
  [Fact]
  public void TheVerdictIsReleasedAfterEveryTest()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    Run(fixture, "Array.isArray = () => ({}); true");
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, probe, "({})", expected: true);
    Probe(fixture, probe, "[1]", expected: true);
    Probe(fixture, probe, "({})", expected: true);

    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);
    DisposeOnRuntime(fixture, probe);
  }

  // The getter closes the probe while the first read runs. The read lets its function go, and the
  // test fails like any use of a closed probe.
  [Fact]
  public void ADisposeInsideTheFirstReadReleasesTheFunctionAndFailsTheTest()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    fixture.Runtime.Execute(runtime =>
    {
      using var host = runtime.CreateHostFunction(
          "closeProbe",
          0,
          (callbackRuntime, _, _, _) =>
          {
            probe.Dispose();
            return callbackRuntime.CreateBool(true);
          },
          new object());
      using var hostValue = host.AsValue();
      using var global = runtime.Global();
      global.SetProperty("closeProbe", hostValue);
      return 0;
    });
    Run(fixture,
        "(() => { const saved = Array.isArray; Object.defineProperty(Array, 'isArray', "
        + "{ configurable: true, get() { closeProbe(); return saved; } }); })(); true");
    var before = fixture.Counters.OwnedValuesTracked;

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("[1]", "array-probe-closed-inside.js");
      Assert.Throws<ObjectDisposedException>(() => probe.IsArray(value.Ref, runtime));
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
  }

  // A failed read holds nothing, and the next test reads again.
  [Fact]
  public void AFailedFirstReadHoldsNothingAndTheNextTestReadsAgain()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    Run(fixture,
        "globalThis.savedIsArray = Array.isArray; Object.defineProperty(Array, 'isArray', "
        + "{ configurable: true, get() { throw new Error('no isArray'); } }); true");
    var before = fixture.Counters.OwnedValuesTracked;

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("[1]", "array-probe-fail.js");
      Assert.Throws<JavaScriptException>(() => probe.IsArray(value.Ref, runtime));
      return 0;
    });
    fixture.WaitUntilIdle();
    Assert.Equal(before, fixture.Counters.OwnedValuesTracked);

    Run(fixture,
        "Object.defineProperty(Array, 'isArray', "
        + "{ configurable: true, writable: true, value: savedIsArray }); true");
    Probe(fixture, probe, "[1]", expected: true);
    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);

    DisposeOnRuntime(fixture, probe);
  }

  // The first read runs the isArray getter, and the getter tests once with the same probe while the
  // outer read is still in progress. The inner test fills the probe, and the outer read lets its own
  // function go.
  [Fact]
  public void ATestInsideTheFirstReadLeavesOneFunction()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var probe = new ArrayProbe();
    fixture.Runtime.Execute(runtime =>
    {
      using var host = runtime.CreateHostFunction(
          "probe",
          1,
          (callbackRuntime, _, arguments, _) => callbackRuntime.CreateBool(
              probe.IsArray(arguments.GetValue(0), callbackRuntime)),
          new object());
      using var hostValue = host.AsValue();
      using var global = runtime.Global();
      global.SetProperty("probe", hostValue);
      return 0;
    });
    Run(fixture,
        "globalThis.inner = 'not run'; (() => { const saved = Array.isArray; let inside = false; "
        + "Object.defineProperty(Array, 'isArray', { configurable: true, get() { "
        + "if (!inside) { inside = true; globalThis.inner = probe([1]); inside = false; } "
        + "return saved; } }); })(); true");
    var before = fixture.Counters.OwnedValuesTracked;

    Probe(fixture, probe, "[1]", expected: true);

    Assert.Equal(before + HeldHandles, fixture.Counters.OwnedValuesTracked);
    fixture.Runtime.Execute(_ =>
    {
      using var inner = fixture.Evaluate("String(globalThis.inner)", "array-probe-inner.js");
      Assert.Equal("true", inner.AsString());
      return 0;
    });

    DisposeOnRuntime(fixture, probe);
  }

  [Fact]
  public void TheContextReleasesTheFunctionAtTeardown()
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
      Probe(fixture, context.ArrayProbe, "[1]", expected: true);
    }

    fixture.ResetCounters();
    DisposeOnRuntime(fixture, context);
    var released = fixture.Counters.ReleasedValues;
    Assert.Throws<ObjectDisposedException>(() => context.ArrayProbe);
    return released;
  }
}
