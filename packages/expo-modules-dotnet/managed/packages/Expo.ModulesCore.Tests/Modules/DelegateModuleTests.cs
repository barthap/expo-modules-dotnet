using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Expo.ModulesCore.Tests.Errors;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// A delegate parameter is a JavaScript function that the generated codec wraps in a typed lambda over
// a JavaScriptCallback. The fixtures live in DelegateModuleFixtures.cs.
public sealed class DelegateModuleTests
{
  [Fact]
  public async Task ADelegateReturnsTheJavaScriptResult()
  {
    using var host = CreateHost();

    Assert.Equal("42", await ReadAsync(host, "m.transform(20, (x) => x * 2 + 2)"));
  }

  [Fact]
  public async Task ADelegateEncodesARecordArgument()
  {
    using var host = CreateHost();

    Assert.Equal("\"a2\"", await ReadAsync(host, "m.describe({ label: 'a', count: 2 }, (o) => o.label + o.count)"));
  }

  [Theory]
  [InlineData("m.ignore(() => 5)")]
  [InlineData("m.ignore(() => ({ get x() { throw 1; } }))")]
  [InlineData("m.ignore(() => Promise.reject(new Error('x')))")]
  public async Task AnActionIgnoresTheJavaScriptResult(string expression)
  {
    using var host = CreateHost();

    Assert.Equal("\"ok\"", await ReadAsync(host, expression));
  }

  [Fact]
  public async Task AStoredDelegateIsCalledLater()
  {
    using var host = CreateHost();

    Assert.Equal(
        "\"x\"",
        await ReadAsync(host, "(() => { let seen; m.store(v => { seen = v; }); m.fire('x'); return seen; })()"));
  }

  [Fact]
  public async Task EightParametersArriveInOrder()
  {
    using var host = CreateHost();

    Assert.Equal("36", await ReadAsync(host, "m.eight((...a) => a.join('') === '12345678' ? 36 : -1)"));
  }

  [Fact]
  public async Task ZeroParameterDelegatesReceiveNoArguments()
  {
    using var host = CreateHost();

    Assert.Equal(
        "\"0\"",
        await ReadAsync(host, "m.zeroArity((...a) => { if (a.length) throw 0; }, (...a) => a.length)"));
    Assert.Equal(
        "7",
        await ReadAsync(
            host,
            "m.zeroArityAsync(async function (...a) { if (a.length) throw 0; }, async function (...a) { return a.length + 7; })"));
  }

  [Fact]
  public async Task ATaskDelegateAwaitsAnAsyncFunction()
  {
    using var host = CreateHost();

    Assert.Equal("41", await ReadAsync(host, "m.awaitCallback(async (x) => x * 2)"));
  }

  [Fact]
  public async Task ATaskDelegateCompletesWithASyncFunction()
  {
    using var host = CreateHost();

    Assert.Equal("41", await ReadAsync(host, "m.awaitCallback((x) => x * 2)"));
  }

  [Theory]
  [InlineData("m.awaitCallback(async () => { const e = new Error('nope'); e.code = 'E_NOPE'; throw e; })")]
  [InlineData("m.awaitIgnored(async () => { const e = new Error('nope'); e.code = 'E_NOPE'; throw e; })")]
  public async Task ARejectionReachesTheJavaScriptCallerWithItsCode(string expression)
  {
    using var host = CreateHost();

    var outcome = await CatchAsync(host, expression);

    Assert.Equal("async", outcome.Mode);
    Assert.True(outcome.IsError);
    Assert.True(outcome.HasCode);
    Assert.Equal("E_NOPE", outcome.Code);
    Assert.Equal("nope", outcome.Message);
  }

  [Fact]
  public async Task ASynchronousThrowReachesTheJavaScriptCallerWithoutCode()
  {
    using var host = CreateHost();

    var outcome = await CatchAsync(host, "m.transform(1, () => { throw new Error('nope'); })");

    Assert.Equal("sync", outcome.Mode);
    Assert.Equal("nope", outcome.Message);
    Assert.False(outcome.HasCode);
  }

  // The delegate faults its task; it does not throw into the method.
  [Fact]
  public async Task ASynchronousThrowFaultsATaskDelegate()
  {
    using var host = CreateHost();

    var outcome = await CatchAsync(host, "m.awaitCallback(() => { throw new Error('nope'); })");

    Assert.Equal("async", outcome.Mode);
    Assert.Equal("nope", outcome.Message);
  }

  [Fact]
  public async Task AThrowingThenGetterFaultsATaskDelegate()
  {
    using var host = CreateHost();

    var outcome = await CatchAsync(host, "m.awaitCallback(() => ({ get then() { throw new Error('bad then'); } }))");

    Assert.Equal("async", outcome.Mode);
    Assert.Equal("bad then", outcome.Message);
  }

  [Fact]
  public void ATaskDelegateRunsInlineUnderRuntimeAccess()
  {
    using var scenario = Scenario.Create();
    DelegateScenariosModule.LastTask = null;

    var result = scenario.ReadString(
        "globalThis.seen = 0; const r = m.callTaskInline((x) => { globalThis.seen = x; return x; }); `${r}:${globalThis.seen}`");

    Assert.Equal("true:5", result);
    Assert.True(DelegateScenariosModule.LastTask!.IsCompletedSuccessfully);
  }

  [Fact]
  public void ASyncDelegateRunsInlineWithoutSyncExecution()
  {
    using var scenario = Scenario.Create();
    scenario.Fixture.DisableSyncExecutionForTesting();

    Assert.Equal("42", scenario.ReadString("String(m.transform(20, (x) => x * 2 + 2))"));
  }

  [Fact]
  public async Task ASyncDelegateBlocksOffTheJavaScriptThread()
  {
    using var host = CreateHost();

    Assert.Equal("\"done\"", await ReadAsync(host, "m.callFromPool(v => { globalThis.pool = v; })"));
    Assert.Equal("\"pool\"", await ReadAsync(host, "globalThis.pool"));
  }

  [Fact]
  public async Task ASyncDelegateFailsOffThreadWithoutSyncExecution()
  {
    using var scenario = Scenario.Create();
    scenario.Fixture.DisableSyncExecutionForTesting();

    scenario.StartOutcome("m.callFromPool(v => { globalThis.pool = v; })");
    await scenario.WaitForOutcomeAsync();

    Assert.Equal(
        "rejected:Synchronous JavaScript callback invocation is not supported by this host.",
        scenario.ReadString("`${__outcome.status}:${__outcome.message}`"));
    Assert.Equal("undefined", scenario.ReadString("String(globalThis.pool)"));
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task ATaskDelegateSchedulesOffTheJavaScriptThread(bool syncExecution)
  {
    using var scenario = Scenario.Create();
    if (!syncExecution)
    {
      scenario.Fixture.DisableSyncExecutionForTesting();
    }

    scenario.StartOutcome("m.awaitFromPool(async (x) => x * 3)");
    await scenario.WaitForOutcomeAsync();

    Assert.Equal("fulfilled:12", scenario.ReadString("`${__outcome.status}:${__outcome.value}`"));
  }

  [Theory]
  [InlineData("null")]
  [InlineData("undefined")]
  [InlineData("5")]
  public void ARequiredDelegateRejectsANonFunction(string argument)
  {
    using var scenario = Scenario.Create();
    var before = scenario.Context.RetainedCallbackCount;

    var result = scenario.ReadString(
        $"try {{ m.transform(1, {argument}); 'no error'; }} catch (e) {{ e instanceof Error ? e.message : 'other'; }}");

    Assert.Contains("Value is not a function.", result);
    Assert.Equal(before, scenario.Context.RetainedCallbackCount);
  }

  [Fact]
  public void EachDecodedDelegateIsOneRetainedCallback()
  {
    var baseline = TrackedAfterEmptyTeardown();

    using var scenario = Scenario.Create();
    var before = scenario.Context.RetainedCallbackCount;

    scenario.Run("m.transform(1, x => x); m.transform(1, x => x); m.transform(1, x => x); true");

    Assert.Equal(before + 3, scenario.Context.RetainedCallbackCount);
    scenario.DisposeContext();
    Assert.Equal(0, scenario.Context.RetainedCallbackCount);
    scenario.Fixture.WaitUntilIdle();
    // Each delegate holds one function handle until teardown; none leaks past it.
    Assert.Equal(baseline, scenario.Fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public async Task ADelegateCalledAfterTeardownFails()
  {
    using var scenario = Scenario.Create();
    scenario.Run("m.keep(v => {}, async (x) => x); true");
    var keptAction = DelegateScenariosModule.KeptAction!;
    var keptTask = DelegateScenariosModule.KeptTask!;
    scenario.DisposeContext();
    scenario.Fixture.WaitUntilIdle();
    var released = scenario.Fixture.Counters.ReleasedValues;

    Assert.ThrowsAny<InvalidOperationException>(() => keptAction("x"));
    var task = keptTask(1);

    Assert.True(task.IsFaulted);
    Assert.IsAssignableFrom<InvalidOperationException>(task.Exception!.InnerException);
    await Assert.ThrowsAnyAsync<InvalidOperationException>(() => task);
    Assert.Equal(released, scenario.Fixture.Counters.ReleasedValues);
  }

  [Fact]
  public async Task SharedObjectMembersTakeDelegates()
  {
    using var host = CreateHost();

    Assert.Equal(
        "[10,10]",
        await ReadAsync(
            host,
            "(() => { const c = new m.DelegateCounter(x => x + 9); let got; const r = c.report(v => { got = v; }); return [r, got]; })()"));
  }

  [Fact]
  public async Task ADelegateCarriesSharedObjects()
  {
    using var host = CreateHost();

    Assert.Equal(
        "\"picked\"",
        await ReadAsync(host, "(() => { const c = new m.DelegateCounter(x => x); return m.carry([c], (list) => list[0]); })()"));
    Assert.Equal(
        "\"none\"",
        await ReadAsync(host, "(() => { const c = new m.DelegateCounter(x => x); return m.carry([c], () => null); })()"));
  }

  [Fact]
  public async Task DelegateLeavesFollowTheCallbackRules()
  {
    using var scenario = Scenario.Create();
    scenario.Run("globalThis.b1 = new ArrayBuffer(4); globalThis.b2 = new ArrayBuffer(4); true");
    scenario.Fixture.WaitUntilIdle();

    // The baseline is a read that calls no delegate. A read adds no handle that stays: the handles
    // that stay are the ones of the module registration and, from the first delegate call on, one
    // retained function per decoded delegate.
    scenario.Fixture.ResetCounters();
    scenario.ReadString("String(1)");
    scenario.Fixture.WaitUntilIdle();
    var tracked = scenario.Fixture.Counters.OwnedValuesTracked;

    scenario.Fixture.ResetCounters();
    Assert.Equal("4", scenario.ReadString("String(m.buffers(b1, (b) => b))"));
    scenario.Fixture.WaitUntilIdle();
    var syncReleased = scenario.Fixture.Counters.LongLivedArrayBuffersReleased;
    var syncTracked = scenario.Fixture.Counters.OwnedValuesTracked;

    scenario.Fixture.ResetCounters();
    scenario.StartOutcome("m.buffersAsync(b2, async (b) => b)");
    await scenario.WaitForOutcomeAsync();
    scenario.Fixture.WaitUntilIdle();
    var asyncReleased = scenario.Fixture.Counters.LongLivedArrayBuffersReleased;
    var asyncTracked = scenario.Fixture.Counters.OwnedValuesTracked;

    // Each call releases two leases: the input parameter, which the binding releases after the call,
    // and the buffer that the delegate decodes from the JavaScript result, which the method
    // disposes. The copy that encodes the argument for JavaScript shares the lease of the input, so
    // it adds none, and the fulfilment clone of the async call is an owned value handle, not a
    // lease, so it shows in OwnedValuesTracked and not here.
    Assert.Equal(2u, syncReleased);
    Assert.Equal(2u, asyncReleased);
    // A decoded delegate is context-retained, so each call keeps exactly one function handle until
    // teardown, and nothing else (no buffer, clone or result handle) stays behind.
    Assert.Equal(tracked + 1, syncTracked);
    Assert.Equal(tracked + 2, asyncTracked);
    scenario.DisposeContext();
    scenario.Fixture.WaitUntilIdle();
    Assert.Equal(TrackedAfterEmptyTeardown(), scenario.Fixture.Counters.OwnedValuesTracked);
  }

  // The value after teardown of a context that took no delegate: the registration handles alone.
  private static uint TrackedAfterEmptyTeardown()
  {
    using var control = Scenario.Create();
    control.DisposeContext();
    control.Fixture.WaitUntilIdle();
    return control.Fixture.Counters.OwnedValuesTracked;
  }

  [Theory]
  [InlineData("m.optional(null)")]
  [InlineData("m.optional(undefined)")]
  [InlineData("m.optional()")]
  public void ANullishDelegateReachesAuthoredCodeAsNull(string expression)
  {
    using var scenario = Scenario.Create();
    var before = scenario.Context.RetainedCallbackCount;

    Assert.Equal("false", scenario.ReadString($"String({expression})"));

    Assert.Equal(before, scenario.Context.RetainedCallbackCount);
  }

  [Fact]
  public void AFunctionForANullableDelegateIsRetained()
  {
    using var scenario = Scenario.Create();
    var before = scenario.Context.RetainedCallbackCount;

    var result = scenario.ReadString(
        "JSON.stringify((() => { let got; const r = m.optional(v => { got = v; }); return [r, got]; })())");

    Assert.Equal("[true,\"called\"]", result);
    Assert.Equal(before + 1, scenario.Context.RetainedCallbackCount);
  }

  [Fact]
  public void ANonFunctionForANullableDelegateIsRejected()
  {
    using var scenario = Scenario.Create();
    var before = scenario.Context.RetainedCallbackCount;

    var result = scenario.ReadString(
        "try { m.requiredNullable(5); 'no error'; } catch (e) { e instanceof Error ? e.message : 'other'; }");

    Assert.Contains("Value is not a function.", result);
    Assert.Equal(before, scenario.Context.RetainedCallbackCount);
  }

  [Fact]
  public async Task ANullableTaskDelegate()
  {
    using var host = CreateHost();

    Assert.Equal("-1", await ReadAsync(host, "m.optionalTask(null)"));
    Assert.Equal("42", await ReadAsync(host, "m.optionalTask(async (x) => x * 2)"));
  }

  [Fact]
  public async Task ADelegateCallInsideAByteCallbackIsRefused()
  {
    using var host = CreateHost();

    Assert.Equal(
        "\"JavaScript cannot run while ArrayBuffer bytes are borrowed.\"",
        await ReadAsync(host, "m.callInsideBytes(new ArrayBuffer(4), x => x)"));
  }

  private static ExpoModuleTestHost CreateHost() =>
      ExpoModuleTestHost.Create(ExpoModulesProvider_Expo_ModulesCore_Tests.Register);

  // Runs the expression with `m` bound to the DelegateScenarios module, waits for it when it is a
  // promise, and returns JSON.stringify of the result.
  private static async Task<string> ReadAsync(ExpoModuleTestHost host, string expression)
  {
    var value = await host.EvaluatePromiseAsync(
        $$"""
        (() => {
          const m = globalThis._expoDotnet.modules.DelegateScenarios;
          return Promise.resolve({{expression}}).then(result => JSON.stringify(result));
        })()
        """,
        TestContext.Current.CancellationToken
    );
    return CodedErrorModuleTests.ReadString(host, value);
  }

  // Runs the expression and describes the error it throws ("sync") or rejects with ("async").
  private static async Task<ErrorOutcome> CatchAsync(ExpoModuleTestHost host, string expression)
  {
    var value = await host.EvaluatePromiseAsync(
        $$"""
        (() => {
          const m = globalThis._expoDotnet.modules.DelegateScenarios;
          const describe = (e, mode) => [
            mode,
            e instanceof Error,
            e && e.name,
            e !== null && typeof e === 'object' && 'code' in e,
            String(e && e.code),
            e && e.message
          ].join('\u001f');
          let result;
          try { result = {{expression}}; } catch (e) { return Promise.resolve(describe(e, 'sync')); }
          return Promise.resolve(result).then(() => 'no error', e => describe(e, 'async'));
        })()
        """,
        TestContext.Current.CancellationToken
    );
    return ErrorOutcome.Parse(CodedErrorModuleTests.ReadString(host, value));
  }

  // A real context on a plain fixture, for the tests that need the context, the sync-execution
  // switch or the counters.
  private sealed class Scenario : IDisposable
  {
    private bool contextDisposed;

    private Scenario(HermesRuntimeFixture fixture, DotnetRuntimeContext context)
    {
      Fixture = fixture;
      Context = context;
    }

    public HermesRuntimeFixture Fixture { get; }

    public DotnetRuntimeContext Context { get; }

    public static Scenario Create()
    {
      var fixture = HermesRuntimeFixture.Create();
      try
      {
        var context = fixture.Runtime.Execute(runtime =>
        {
          var created = new DotnetRuntimeContext(runtime);
          using var modules = created.ModuleRegistry.GetOrCreateDotnetModulesObject();
          ExpoModulesProvider_Expo_ModulesCore_Tests.Register(created, modules);
          using var setup = fixture.Evaluate(
              "globalThis.m = globalThis._expoDotnet.modules.DelegateScenarios; true",
              "delegate-scenario-setup.js");
          return created;
        });
        return new Scenario(fixture, context);
      }
      catch
      {
        fixture.Dispose();
        throw;
      }
    }

    // These run through ExecuteAsync, which works whether or not the host supports synchronous
    // execution, so a test can keep that switch off while it reads results.
    public void Run(string source) =>
        Fixture.Runtime.ExecuteAsync(_ =>
        {
          using var result = Fixture.Evaluate(source, "delegate-scenario-run.js");
          return true;
        }).GetAwaiter().GetResult();

    public string ReadString(string expression) =>
        Fixture.Runtime.ExecuteAsync(_ =>
        {
          using var result = Fixture.Evaluate(expression, "delegate-scenario-read.js");
          return result.AsString();
        }).GetAwaiter().GetResult();

    // Records the settlement of the Promise that the expression returns in globalThis.__outcome.
    public void StartOutcome(string expression) =>
        Run(
            $$"""
            globalThis.__outcome = { status: 'pending', value: undefined, message: null };
            {{expression}}.then(
              value => {
                globalThis.__outcome.status = 'fulfilled';
                globalThis.__outcome.value = value;
              },
              error => {
                globalThis.__outcome.status = 'rejected';
                globalThis.__outcome.message = error && error.message ? error.message : String(error);
              }
            );
            true;
            """);

    public async Task WaitForOutcomeAsync()
    {
      var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
      while (DateTime.UtcNow < deadline)
      {
        Fixture.DrainTasks();
        if (ReadString("__outcome.status") != "pending")
        {
          return;
        }

        await Task.Delay(10, TestContext.Current.CancellationToken);
      }

      Assert.Fail("Timed out waiting for the Promise outcome.");
    }

    public void DisposeContext()
    {
      Fixture.Runtime.ExecuteAsync(_ =>
      {
        Context.Dispose();
        return true;
      }).GetAwaiter().GetResult();
      contextDisposed = true;
    }

    public void Dispose()
    {
      Fixture.SetSyncExecutionSupportedForTesting(true);
      Fixture.ResumeRuntimeExecutor();
      if (!contextDisposed)
      {
        DisposeContext();
      }

      Fixture.Dispose();
    }
  }
}
