using System;
using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.SharedObjects;

public sealed class SharedObjectMemoryPressureTests
{
  private const string Module = "globalThis._expoDotnet.modules.MemoryPressureThings";

  [Fact]
  public void ModuleReturnedInstanceReportsItsAmountOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"globalThis.__pressure = {Module}.make(5000000); String(globalThis.__pressure.amount)",
          "pressure-module-returned.js"
      );
      Assert.Equal("5000000", result.AsString());
      Assert.Equal(1, PressureEntry.LastConstructed!.HookCalls);
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(5_000_000UL, counters.ExternalMemoryPressureLastAmount);
    fixture.WaitUntilIdle();
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void ConstructedInstanceReportsItsAmountOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"globalThis.__pressure = new {Module}.PressureEntry(5000000, 0); " +
              "String(globalThis.__pressure.amount)",
          "pressure-constructed.js"
      );
      Assert.Equal("5000000", result.AsString());
      Assert.Equal(1, PressureEntry.LastConstructed!.HookCalls);
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(5_000_000UL, counters.ExternalMemoryPressureLastAmount);
    fixture.WaitUntilIdle();
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void PairedInstanceEncodedAgainDoesNotReportAgain()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      var kept = new PressureEntry(4096, 0);
      MemoryPressureThingsModule.Kept = kept;
      using var result = fixture.Evaluate(
          $"const first = {Module}.returnKept(); const second = {Module}.returnKept(); " +
              "String(first === second)",
          "pressure-encoded-again.js"
      );
      Assert.Equal("true", result.AsString());
      Assert.Equal(1, kept.HookCalls);
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(4096UL, counters.ExternalMemoryPressureLastAmount);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void ZeroOrNegativeAmountMakesNoReport(int amount)
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"String({Module}.make({amount}).amount)",
          "pressure-zero-or-negative.js"
      );
      Assert.Equal(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), result.AsString());
      Assert.Equal(1, PressureEntry.LastConstructed!.HookCalls);
      return true;
    });

    Assert.Equal(0u, fixture.Counters.ExternalMemoryPressureCalls);
  }

  [Fact]
  public void ClassWithoutOverrideMakesNoReport()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"String({Module}.makePlain().kind)",
          "pressure-plain.js"
      );
      Assert.Equal("1", result.AsString());
      return true;
    });

    Assert.Equal(0u, fixture.Counters.ExternalMemoryPressureCalls);
  }

  [Fact]
  public void RejectedAmountDoesNotFailPairing()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"globalThis.__pressure = {Module}.make(4294967296); String(globalThis.__pressure.amount)",
          "pressure-rejected.js"
      );
      Assert.Equal("4294967296", result.AsString());
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(1UL << 32, counters.ExternalMemoryPressureLastAmount);
  }

  [Fact]
  public void HookFailureDuringConstructionIsTerminalAndKeepsTheCode()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var caught = fixture.Evaluate(
          "(() => { try { new " + Module + ".PressureEntry(4096, 1); return 'no error'; } " +
              "catch (e) { return `${e.code}|${e.message}`; } })()",
          "pressure-constructor-hook-failure.js"
      );
      var outcome = caught.AsString();
      Assert.StartsWith("ERR_PRESSURE_HOOK|", outcome, StringComparison.Ordinal);
      Assert.Contains("pressure hook failed", outcome, StringComparison.Ordinal);

      var instance = PressureEntry.LastConstructed!;
      Assert.Equal(1, instance.HookCalls);
      Assert.Equal(1, instance.ReleaseCount);
      Assert.Equal(0, context.SharedObjects.Count);

      MemoryPressureThingsModule.Kept = instance;
      using var reencoded = fixture.Evaluate(
          "(() => { try { " + Module + ".returnKept(); return 'no error'; } " +
              "catch (e) { return e.message; } })()",
          "pressure-constructor-hook-failure-reencode.js"
      );
      Assert.Contains("already been released", reencoded.AsString(), StringComparison.Ordinal);
      Assert.Equal(1, instance.HookCalls);
      return true;
    });

    Assert.Equal(0u, fixture.Counters.ExternalMemoryPressureCalls);
    fixture.WaitUntilIdle();
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void HookFailureForModuleReturnedInstanceRollsBackAndRetries()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      var kept = new PressureEntry(8192, 1);
      MemoryPressureThingsModule.Kept = kept;
      using var result = fixture.Evaluate(
          "(() => { let first; " +
              "try { " + Module + ".returnKept(); first = 'no error'; } " +
              "catch (e) { first = String(e.code); } " +
              "globalThis.__kept = " + Module + ".returnKept(); " +
              "return `${first}|${globalThis.__kept.amount}`; })()",
          "pressure-module-hook-failure.js"
      );
      Assert.Equal("ERR_PRESSURE_HOOK|8192", result.AsString());
      Assert.Equal(2, kept.HookCalls);
      Assert.Equal(0, kept.ReleaseCount);
      Assert.Equal(1, context.SharedObjects.Count);
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(8192UL, counters.ExternalMemoryPressureLastAmount);
  }

  [Fact]
  public void HookFailureLeavesNoEventStateOnTheUnpairedInstance()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      var kept = new EventPressureEntry(1);
      MemoryPressureThingsModule.KeptWithEvent = kept;
      using var result = fixture.Evaluate(
          "(() => { try { " + Module + ".returnKeptWithEvent(); return 'no error'; } " +
              "catch (e) { return String(e.code); } })()",
          "pressure-hook-failure-no-event-state.js"
      );
      Assert.Equal("ERR_PRESSURE_HOOK", result.AsString());

      // The hook runs before the events are initialized, so it sees no event state, and the
      // failed attempt leaves none behind.
      Assert.Equal(new[] { false }, kept.EventUsableInHook);
      Assert.False(kept.EventUsable());
      Assert.Equal(0, context.SharedObjects.Count);

      using var retried = fixture.Evaluate(
          $"globalThis.__kept = {Module}.returnKeptWithEvent(); 'paired'",
          "pressure-hook-failure-no-event-state-retry.js"
      );
      Assert.Equal("paired", retried.AsString());
      Assert.Equal(new[] { false, false }, kept.EventUsableInHook);
      Assert.True(kept.EventUsable());
      return true;
    });
  }

  [Fact]
  public void ReleaseMakesNoReport()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"const p = new {Module}.PressureEntry(4096, 0); p.release(); " +
              "globalThis.__released = p; 'released'",
          "pressure-release.js"
      );
      Assert.Equal("released", result.AsString());
      Assert.Equal(1, PressureEntry.LastConstructed!.ReleaseCount);
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(4096UL, counters.ExternalMemoryPressureLastAmount);
  }

  [Fact]
  public void SharedRefSubclassReportsOnlyWithAnOverride()
  {
    using var fixture = HermesRuntimeFixture.Create();
    ResetFixtures();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CreateContext(runtime);
      using var result = fixture.Evaluate(
          $"String({Module}.wrapWithPressure(2048).amount) + '|' + String({Module}.wrapPlain().amount)",
          "pressure-shared-ref.js"
      );
      Assert.Equal("2048|0", result.AsString());
      return true;
    });

    var counters = fixture.Counters;
    Assert.Equal(1u, counters.ExternalMemoryPressureCalls);
    Assert.Equal(2048UL, counters.ExternalMemoryPressureLastAmount);
  }

  private static void ResetFixtures()
  {
    PressureEntry.LastConstructed = null;
    MemoryPressureThingsModule.Kept = null;
    MemoryPressureThingsModule.KeptWithEvent = null;
  }

  private static DotnetRuntimeContext CreateContext(JavaScriptRuntime runtime)
  {
    var context = new DotnetRuntimeContext(runtime);
    try
    {
      using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
      ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
      return context;
    }
    catch
    {
      context.Dispose();
      throw;
    }
  }
}
