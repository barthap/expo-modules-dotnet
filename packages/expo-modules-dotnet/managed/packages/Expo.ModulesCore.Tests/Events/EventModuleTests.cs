using System.Threading.Tasks;
using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Tests.Fixtures;
using Expo.ModulesCore.Tests.Modules;
using Xunit;

namespace Expo.ModulesCore.Tests.Events;

public sealed class GeneratedEventModuleTests
{
  [Fact]
  public async Task SameSimpleNameModuleAndSharedObjectEventRecordsUseTheirOwnCodecs()
  {
    using var fixture = HermesRuntimeFixture.Create();
    DotnetRuntimeContext? context = null;
    fixture.Runtime.Execute(runtime =>
    {
      context = new DotnetRuntimeContext(runtime);
      using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
      ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
      using var setup = fixture.Evaluate(
          "const m = globalThis._expoDotnet.modules.GeneratedRecordCollision; " +
          "globalThis.__recordCodecValues = []; " +
          "m.addListener('moduleProgress', value => __recordCodecValues.push('m:' + value.moduleValue)); " +
          "const entry = new m.RecordCollisionEntry(); " +
          "entry.addListener('sharedProgress', value => __recordCodecValues.push('s:' + value.sharedValue)); " +
          "Promise.all([m.emitModuleProgressAsync(17), entry.emitSharedProgressAsync('ok')])" +
          ".then(() => { globalThis.__recordCodecDone = true; }); 'started'",
          "generated-record-codec-collision.js"
      );
      return true;
    });

    for (var attempt = 0; attempt < 200; attempt++)
    {
      fixture.DrainTasks();
      var done = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate(
            "String(globalThis.__recordCodecDone === true)",
            "generated-record-codec-collision-wait.js"
        );
        return value.AsString() == "true";
      });
      if (done) break;
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    fixture.Runtime.Execute(_ =>
    {
      using var result = fixture.Evaluate(
          "globalThis.__recordCodecValues.join(',')",
          "generated-record-codec-collision-result.js"
      );
      Assert.Equal("m:17,s:ok", result.AsString());
      context!.Dispose();
      return true;
    });
  }

  [Fact]
  public void TypedEventDelegatesAreInitializedBeforeOnCreate()
  {
    using var typed = TypedEventsFixture.Create();

    Assert.Equal(
        "Event member 'GeneratedTypedEventsModule.OnReady' is unavailable before module registration.",
        typed.Module.ConstructorEventError
    );
    Assert.Same(typed.Module.OnReady, typed.Module.ReadySeenOnCreate);
  }

  [Fact]
  public async Task EmittedPayloadReachesJavaScriptListener()
  {
    var outcome = await EvaluateEventOutcomeAsync(
        "events.addListener('onChange', value => { seen = value; });",
        "events.emitChangeAsync('payload')",
        "seen"
    );

    Assert.Equal("payload", outcome);
  }

  [Fact]
  public async Task EmittedPayloadReachesJavaScriptListenerWhenSyncExecutionUnsupported()
  {
    var outcome = await EvaluateEventOutcomeAsync(
        "events.addListener('onChange', value => { seen = value; });",
        "events.emitChangeAsync('payload')",
        "seen",
        disableSyncExecutionBeforeEvaluate: true
    );

    Assert.Equal("payload", outcome);
  }

  [Fact]
  public async Task PayloadlessEventCallsJavaScriptListener()
  {
    var outcome = await EvaluateEventOutcomeAsync(
        "events.addListener('onReady', () => { seen = 'ready'; });",
        "events.emitReadyAsync()",
        "seen"
    );

    Assert.Equal("ready", outcome);
  }

  [Fact]
  public async Task UndeclaredEventRejectsPromise()
  {
    var outcome = await EvaluateEventOutcomeAsync(
        "",
        "events.emitUndeclaredAsync().then(() => 'fulfilled', error => error.message)",
        "seen"
    );

    Assert.Contains("missing", outcome);
  }

  [Fact]
  public async Task ObservingHooksReceiveListenerTransitions()
  {
    var outcome = await EvaluateEventOutcomeAsync(
        """
        const first = events.addListener('onChange', () => {});
        const second = events.addListener('onChange', () => {});
        seen = events.readStarted();
        first.remove();
        seen = seen + ':' + events.readStopped();
        second.remove();
        seen = seen + ':' + events.readStopped();
        events.addListener('onChange', () => {});
        events.removeAllListeners('onChange');
        seen = seen + ':' + events.readStarted() + ':' + events.readStopped();
        """,
        "Promise.resolve()",
        "seen"
    );

    // The hooks run for the first listener and after the last one only, so a second listener
    // starts nothing and removing the first stops nothing.
    Assert.Equal("onChange::onChange:onChangeonChange:onChangeonChange", outcome);
  }

  [Fact]
  public async Task TypedPayloadlessStringAndRecordEventsReachJavaScript()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('ready', () => { globalThis.__typedReady = 'ready'; });
        events.addListener('change', value => { globalThis.__typedChange = value; });
        events.addListener('progress', value => { globalThis.__typedProgress = value.percent; });
        true
        """,
        "typed-events-listeners.js"
    );

    await typed.Module.OnReady();
    await typed.Module.OnChange("changed");
    await typed.Module.OnProgress(new TypedProgress(73));

    Assert.Equal(
        "ready:changed:73",
        typed.ReadString("`${globalThis.__typedReady}:${globalThis.__typedChange}:${globalThis.__typedProgress}`")
    );
  }

  // The implicit name drops the On prefix, and addListener accepts any name, so a listener left on
  // the old prefixed name is accepted and never called. Both halves are asserted.
  [Fact]
  public async Task TypedEventDispatchesUnprefixedNameAndNotOldPrefixedName()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        globalThis.__typedNewName = [];
        globalThis.__typedOldName = 0;
        events.addListener('progress', value => { globalThis.__typedNewName.push(value.percent); });
        events.addListener('onProgress', () => { globalThis.__typedOldName++; });
        true
        """,
        "typed-events-prefix.js"
    );

    await typed.Module.OnProgress(new TypedProgress(50));

    Assert.Equal(
        "50:0",
        typed.ReadString("`${globalThis.__typedNewName.join(',')}:${globalThis.__typedOldName}`")
    );
  }

  // Event names are a declared-name list, not module properties, so a typed OnStatus event and a
  // [JS] Status property share the name status without colliding.
  [Fact]
  public async Task TypedEventAndJavaScriptPropertyShareOneName()
  {
    using var fixture = HermesRuntimeFixture.Create();
    DotnetRuntimeContext? context = null;
    fixture.Runtime.Execute(runtime =>
    {
      context = new DotnetRuntimeContext(runtime);
      using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
      ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
      using var setup = fixture.Evaluate(
          "const m = globalThis._expoDotnet.modules.GeneratedEventMemberNames; " +
          "globalThis.__memberNameLog = [m.status]; " +
          "m.addListener('status', value => __memberNameLog.push('status:' + value)); " +
          "m.addListener('onStatus', value => __memberNameLog.push('old:' + value)); " +
          "m.emitStatusAsync('50%').then(() => { globalThis.__memberNameDone = true; }); 'started'",
          "generated-event-member-names.js"
      );
      return true;
    });

    for (var attempt = 0; attempt < 200; attempt++)
    {
      fixture.DrainTasks();
      var done = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate(
            "String(globalThis.__memberNameDone === true)",
            "generated-event-member-names-wait.js"
        );
        return value.AsString() == "true";
      });
      if (done) break;
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    fixture.Runtime.Execute(_ =>
    {
      using var result = fixture.Evaluate(
          "globalThis.__memberNameLog.join(',')",
          "generated-event-member-names-result.js"
      );
      Assert.Equal("status property,status:50%", result.AsString());
      context!.Dispose();
      return true;
    });
  }

  [Fact]
  public async Task TypedRecordEventPayloadWritesEveryFieldIncludingDefaults()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('options', value => {
          globalThis.__typedOptions = Object.keys(value).join(',') + ':' + value.count + ':' + value.label;
        });
        true
        """,
        "typed-events-record-defaults.js"
    );

    await typed.Module.OnOptions(new RecordDefaultOptions("a"));

    Assert.Equal("name,count,label:5:x", typed.ReadString("globalThis.__typedOptions"));
  }

  [Fact]
  public async Task TypedNullableStringEventPayloadReachesJavaScriptAsNull()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('text', value => {
          globalThis.__typedText = value === null ? 'null' : String(value);
        });
        true
        """,
        "typed-events-nullable-listener.js"
    );

    await typed.Module.OnText(null);
    Assert.Equal("null", typed.ReadString("globalThis.__typedText"));

    await typed.Module.OnText("kept");
    Assert.Equal("kept", typed.ReadString("globalThis.__typedText"));
  }

  [Fact]
  public void TypedEventsTriggerFirstAndLastListenerHooks()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        globalThis.__typedOldNameSubscription = events.addListener('onChange', () => {});
        true
        """,
        "typed-events-observing-old-name.js"
    );
    // The hooks name the derived event, so a listener on the old prefixed name does not start observing.
    Assert.Equal(string.Empty, typed.Module.Started);

    typed.Evaluate(
        "globalThis.__typedSubscription = globalThis._expoDotnet.modules.GeneratedTypedEvents" +
        ".addListener('change', () => {}); true",
        "typed-events-observing.js"
    );
    Assert.Equal("change", typed.Module.Started);

    typed.Evaluate("globalThis.__typedSubscription.remove(); true", "typed-events-stop-observing.js");
    Assert.Equal("change", typed.Module.Stopped);
  }

  [Fact]
  public void JavaScriptEmitPassesEveryArgumentToTheListeners()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('change', (...args) => { globalThis.__typedEmitArguments = args.join(','); });
        events.emit('change', 1, 2, 3);
        true
        """,
        "typed-events-emit-arguments.js"
    );

    Assert.Equal("1,2,3", typed.ReadString("globalThis.__typedEmitArguments"));
  }

  [Fact]
  public async Task TypedAndLegacyEventsCoexistOnOneModule()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('onLegacy', value => { globalThis.__typedLegacy = value; });
        events.addListener('change', value => { globalThis.__typedTyped = value; });
        true
        """,
        "typed-events-legacy.js"
    );

    await typed.Module.EmitLegacyAsync("legacy");
    await typed.Module.OnChange("typed");

    Assert.Equal(
        "legacy:typed",
        typed.ReadString("`${globalThis.__typedLegacy}:${globalThis.__typedTyped}`")
    );
  }

  [Fact]
  public async Task ThrowingListenerDoesNotPreventLaterTypedListener()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('ready', () => { throw new Error('listener failed'); });
        events.addListener('ready', () => { globalThis.__typedListenerIsolation = 'reached'; });
        true
        """,
        "typed-events-listener-isolation.js"
    );

    await typed.Module.OnReady();

    Assert.Equal("reached", typed.ReadString("globalThis.__typedListenerIsolation"));
  }

  [Fact]
  public void RegisteringProviderTwicePreservesEveryTypedDelegateIdentity()
  {
    using var typed = TypedEventsFixture.Create();
    var module = typed.Module;
    var ready = module.OnReady;
    var change = module.OnChange;
    var progress = module.OnProgress;
    var value = module.OnValue;
    var buffer = module.OnBuffer;
    var optionalBuffer = module.OnOptionalBuffer;

    typed.RegisterProviderAgain();

    Assert.Same(ready, module.OnReady);
    Assert.Same(change, module.OnChange);
    Assert.Same(progress, module.OnProgress);
    Assert.Same(value, module.OnValue);
    Assert.Same(buffer, module.OnBuffer);
    Assert.Same(optionalBuffer, module.OnOptionalBuffer);
  }

  [Fact]
  public void GeneratedInitializerRejectsDifferentRuntimeContext()
  {
    using var typed = TypedEventsFixture.Create();
    var secondContext = typed.Fixture.Runtime.Execute(runtime => new DotnetRuntimeContext(runtime));
    try
    {
      var exception = Assert.Throws<InvalidOperationException>(() =>
          typed.Module.__ExpoModulesCoreInitializeEvents(
              secondContext,
              static () => Task.CompletedTask,
              static _ => Task.CompletedTask,
              static _ => Task.CompletedTask,
              static _ => Task.CompletedTask,
              static _ => Task.CompletedTask,
              static _ => Task.CompletedTask,
              static _ => Task.CompletedTask,
              static _ => Task.CompletedTask
          )
      );

      Assert.Contains("cannot be rebound", exception.Message);
    }
    finally
    {
      typed.Fixture.Runtime.Execute(_ =>
      {
        secondContext.Dispose();
        return true;
      });
    }
  }

  [Fact]
  public async Task CachedTypedDelegateFaultsAfterDisposalWithoutRuntimeScheduling()
  {
    using var typed = TypedEventsFixture.Create();
    var ready = typed.Module.OnReady;
    typed.DisposeContext();
    typed.Fixture.ResetCounters();
    var countersBefore = typed.Fixture.Counters;

    var emitted = ready();

    await Assert.ThrowsAsync<ObjectDisposedException>(async () => await emitted);
    Assert.Equal(countersBefore.SyncExecuteCalls, typed.Fixture.Counters.SyncExecuteCalls);
    Assert.Equal(countersBefore.ReleasedTaskContexts, typed.Fixture.Counters.ReleasedTaskContexts);
  }

  [Fact]
  public async Task TypedJavaScriptValueKeepsCallerAliveUntilScheduledDispatchCompletes()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('value', value => { globalThis.__typedValue = value; });
        true
        """,
        "typed-events-value-listener.js"
    );
    var payload = typed.Fixture.Runtime.Execute(runtime =>
    {
      var value = runtime.CreateString("typed value");
      using var global = runtime.Global();
      global.SetProperty("__typedCallerValue", value);
      return value;
    });

    try
    {
      typed.Fixture.ResetCounters();
      typed.Fixture.DisableSyncExecutionForTesting();
      typed.Fixture.PauseRuntimeExecutor();
      var emitted = typed.Module.OnValue(payload);
      typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      typed.Fixture.ResumeRuntimeExecutor();
      await emitted;
      typed.Fixture.WaitUntilIdle();
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);

      Assert.Equal("typed value", typed.Fixture.Runtime.Execute(_ => payload.AsString()));
      Assert.Equal(
          "true:typed value",
          typed.ReadString(
              "`${globalThis.__typedValue === globalThis.__typedCallerValue}:${String(globalThis.__typedValue)}`"
          )
      );
      var releasesAfterDispatch = typed.Fixture.Counters.ReleasedValues;
      payload.Dispose();
      Assert.Equal(releasesAfterDispatch + 1, typed.Fixture.Counters.ReleasedValues);
    }
    finally
    {
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);
      payload.Dispose();
    }
  }

  [Fact]
  public async Task TypedJavaScriptValueFromAnotherRuntimeFaultsBeforeCrossRuntimeAccess()
  {
    using var sourceFixture = HermesRuntimeFixture.Create();
    using var typed = TypedEventsFixture.Create();
    using var payload = sourceFixture.Runtime.Execute(runtime => runtime.CreateString("wrong runtime"));
    sourceFixture.ResetCounters();

    var emitted = typed.Module.OnValue(payload);

    await Assert.ThrowsAsync<InvalidOperationException>(async () => await emitted);
    Assert.Equal(0u, sourceFixture.Counters.ReleasedValues);
  }

  [Fact]
  public async Task DroppedTypedJavaScriptValueDispatchLeavesCallerOriginalAliveWithoutInvocationRetain()
  {
    using var typed = TypedEventsFixture.Create();
    var payload = typed.Fixture.Runtime.Execute(runtime => runtime.CreateString("dropped value"));
    try
    {
      typed.Fixture.ResetCounters();
      typed.Fixture.DisableSyncExecutionForTesting();
      typed.Fixture.PauseRuntimeExecutor();
      typed.Fixture.DropNextRuntimeTask(JavaScriptTaskPriority.Immediate);
      var emitted = typed.Module.OnValue(payload);
      typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      typed.Fixture.ResumeRuntimeExecutor();
      typed.Fixture.WaitUntilIdle();
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);

      await Assert.ThrowsAnyAsync<Exception>(async () => await emitted);
      Assert.Equal("dropped value", typed.Fixture.Runtime.Execute(_ => payload.AsString()));
      Assert.Equal(0u, typed.Fixture.Counters.ReleasedValues);

      payload.Dispose();
      Assert.Equal(1u, typed.Fixture.Counters.ReleasedValues);
    }
    finally
    {
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);
      payload.Dispose();
    }
  }

  [Fact]
  public async Task ContextTeardownTypedJavaScriptValueDispatchReleasesInvocationCopyAfterTargetFailure()
  {
    uint releasesWithoutInvocationCopy;
    using (var baseline = TypedEventsFixture.Create())
    {
      baseline.Fixture.ResetCounters();
      baseline.Fixture.DisableSyncExecutionForTesting();
      baseline.Fixture.PauseRuntimeExecutor();
      var emitted = baseline.Module.OnReady();
      baseline.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      baseline.Fixture.SetSyncExecutionSupportedForTesting(true);
      baseline.DisposeContextWithoutRuntimeAccess();
      baseline.Fixture.ResumeRuntimeExecutor();
      baseline.Fixture.WaitUntilIdle();

      await Assert.ThrowsAsync<ObjectDisposedException>(async () => await emitted);
      releasesWithoutInvocationCopy = baseline.Fixture.Counters.ReleasedValues;
    }

    using var typed = TypedEventsFixture.Create();
    var payload = typed.Fixture.Runtime.Execute(runtime => runtime.CreateString("teardown value"));
    try
    {
      typed.Fixture.ResetCounters();
      typed.Fixture.DisableSyncExecutionForTesting();
      typed.Fixture.PauseRuntimeExecutor();
      var emitted = typed.Module.OnValue(payload);
      typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);
      typed.DisposeContextWithoutRuntimeAccess();
      typed.Fixture.ResumeRuntimeExecutor();
      typed.Fixture.WaitUntilIdle();

      await Assert.ThrowsAsync<ObjectDisposedException>(async () => await emitted);
      Assert.Equal(releasesWithoutInvocationCopy + 1, typed.Fixture.Counters.ReleasedValues);
      Assert.Equal("teardown value", typed.Fixture.Runtime.Execute(_ => payload.AsString()));

      payload.Dispose();
      Assert.Equal(releasesWithoutInvocationCopy + 2, typed.Fixture.Counters.ReleasedValues);
    }
    finally
    {
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);
      payload.Dispose();
    }
  }

  [Fact]
  public async Task TypedJavaScriptValueTargetFailureReleasesInvocationCopyExactlyOnce()
  {
    uint releasesWithoutInvocationCopy;
    using (var baseline = TypedEventsFixture.Create())
    {
      baseline.Evaluate(
          """
          const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
          events.emit = 1;
          true
          """,
          "typed-events-no-payload-invalid-target.js"
      );
      baseline.Fixture.ResetCounters();
      baseline.Fixture.DisableSyncExecutionForTesting();
      baseline.Fixture.PauseRuntimeExecutor();
      var emitted = baseline.Module.OnReady();
      baseline.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      baseline.Fixture.ResumeRuntimeExecutor();
      baseline.Fixture.WaitUntilIdle();
      baseline.Fixture.SetSyncExecutionSupportedForTesting(true);

      await Assert.ThrowsAnyAsync<Exception>(async () => await emitted);
      releasesWithoutInvocationCopy = baseline.Fixture.Counters.ReleasedValues;
    }

    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.emit = 1;
        true
        """,
        "typed-events-value-invalid-target.js"
    );
    var payload = typed.Fixture.Runtime.Execute(runtime => runtime.CreateString("target failure value"));
    try
    {
      typed.Fixture.ResetCounters();
      typed.Fixture.DisableSyncExecutionForTesting();
      typed.Fixture.PauseRuntimeExecutor();
      var emitted = typed.Module.OnValue(payload);
      typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
      typed.Fixture.ResumeRuntimeExecutor();
      typed.Fixture.WaitUntilIdle();
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);

      await Assert.ThrowsAnyAsync<Exception>(async () => await emitted);
      Assert.Equal("target failure value", typed.Fixture.Runtime.Execute(_ => payload.AsString()));
      Assert.Equal(releasesWithoutInvocationCopy + 1, typed.Fixture.Counters.ReleasedValues);

      payload.Dispose();
      Assert.Equal(releasesWithoutInvocationCopy + 2, typed.Fixture.Counters.ReleasedValues);
    }
    finally
    {
      typed.Fixture.SetSyncExecutionSupportedForTesting(true);
      payload.Dispose();
    }
  }

  [Fact]
  public async Task TypedArrayBufferReleasesItsScheduledInvocationLeaseExactlyOnce()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('buffer', value => {
          globalThis.__typedBuffer = Array.from(new Uint8Array(value)).join(',');
        });
        true
        """,
        "typed-events-buffer-listener.js"
    );
    var payload = CreateJavaScriptBackedArrayBuffer(typed.Fixture, "7,8,9");

    typed.Fixture.ResetCounters();
    typed.Fixture.DisableSyncExecutionForTesting();
    typed.Fixture.PauseRuntimeExecutor();
    var emitted = typed.Module.OnBuffer(payload);
    payload.Dispose();
    typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    typed.Fixture.ResumeRuntimeExecutor();
    await emitted;
    typed.Fixture.WaitUntilIdle();
    typed.Fixture.SetSyncExecutionSupportedForTesting(true);

    Assert.Equal("7,8,9", typed.ReadString("globalThis.__typedBuffer"));
    Assert.Equal(1u, typed.Fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, typed.Fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task TypedNullableArrayBufferEventDeliversOneNullArgumentWithoutLease()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('optionalBuffer', (...args) => {
          globalThis.__typedOptionalBuffer = args.length + ':' +
            (args[0] === null ? 'null' : Array.from(new Uint8Array(args[0])).join(','));
        });
        true
        """,
        "typed-events-optional-buffer-listener.js"
    );

    typed.Fixture.ResetCounters();
    await typed.Module.OnOptionalBuffer(null);
    typed.Fixture.WaitUntilIdle();

    Assert.Equal("1:null", typed.ReadString("globalThis.__typedOptionalBuffer"));
    Assert.Equal(0u, typed.Fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, typed.Fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task TypedNullableArrayBufferEventReleasesItsScheduledInvocationLeaseExactlyOnce()
  {
    using var typed = TypedEventsFixture.Create();
    typed.Evaluate(
        """
        const events = globalThis._expoDotnet.modules.GeneratedTypedEvents;
        events.addListener('optionalBuffer', (...args) => {
          globalThis.__typedOptionalBuffer = args.length + ':' +
            (args[0] === null ? 'null' : Array.from(new Uint8Array(args[0])).join(','));
        });
        true
        """,
        "typed-events-optional-buffer-listener.js"
    );
    var payload = CreateJavaScriptBackedArrayBuffer(typed.Fixture, "7,8,9");

    typed.Fixture.ResetCounters();
    typed.Fixture.DisableSyncExecutionForTesting();
    typed.Fixture.PauseRuntimeExecutor();
    var emitted = typed.Module.OnOptionalBuffer(payload);
    payload.Dispose();
    typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    typed.Fixture.ResumeRuntimeExecutor();
    await emitted;
    typed.Fixture.WaitUntilIdle();
    typed.Fixture.SetSyncExecutionSupportedForTesting(true);

    Assert.Equal("1:7,8,9", typed.ReadString("globalThis.__typedOptionalBuffer"));
    Assert.Equal(1u, typed.Fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, typed.Fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task DroppedTypedArrayBufferDispatchReleasesItsInvocationLeaseExactlyOnce()
  {
    using var typed = TypedEventsFixture.Create();
    var payload = CreateJavaScriptBackedArrayBuffer(typed.Fixture, "1,2");

    typed.Fixture.ResetCounters();
    typed.Fixture.DisableSyncExecutionForTesting();
    typed.Fixture.PauseRuntimeExecutor();
    typed.Fixture.DropNextRuntimeTask(JavaScriptTaskPriority.Immediate);
    var emitted = typed.Module.OnBuffer(payload);
    payload.Dispose();
    typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    typed.Fixture.ResumeRuntimeExecutor();
    typed.Fixture.WaitUntilIdle();
    typed.Fixture.SetSyncExecutionSupportedForTesting(true);

    await Assert.ThrowsAnyAsync<Exception>(async () => await emitted);
    typed.Fixture.Runtime.Execute(runtime =>
    {
      using var value = runtime.CreateUndefined();
      return true;
    });
    Assert.Equal(1u, typed.Fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, typed.Fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task ContextTeardownTerminatesTypedArrayBufferDispatchAndReleasesItsLease()
  {
    using var typed = TypedEventsFixture.Create();
    var payload = CreateJavaScriptBackedArrayBuffer(typed.Fixture, "4,5");

    typed.Fixture.ResetCounters();
    typed.Fixture.DisableSyncExecutionForTesting();
    typed.Fixture.PauseRuntimeExecutor();
    var emitted = typed.Module.OnBuffer(payload);
    payload.Dispose();
    typed.Fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    typed.Fixture.SetSyncExecutionSupportedForTesting(true);
    typed.DisposeContextWithoutRuntimeAccess();
    typed.Fixture.ResumeRuntimeExecutor();

    await Assert.ThrowsAnyAsync<Exception>(async () => await emitted);
    typed.Fixture.WaitUntilIdle();
    Assert.Equal(1u, typed.Fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, typed.Fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  private static async Task<string> EvaluateEventOutcomeAsync(
      string listenerSetup,
      string expression,
      string resultExpression,
      bool disableSyncExecutionBeforeEvaluate = false)
  {
    using var fixture = HermesRuntimeFixture.Create();
    DotnetRuntimeContext? context = null;

    fixture.Runtime.Execute(runtime =>
    {
      context = new DotnetRuntimeContext(runtime);
      using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
      ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
      return true;
    });

    try
    {
      if (disableSyncExecutionBeforeEvaluate)
      {
        fixture.DisableSyncExecutionForTesting();
      }

      var setupResult = fixture.Evaluate(
          $$"""
          const events = globalThis._expoDotnet.modules.GeneratedEvents;
          let seen = '';
          {{listenerSetup}}
          Promise.resolve({{expression}}).then(
            value => { globalThis.__eventOutcome = {{resultExpression}} || value || ''; },
            error => { globalThis.__eventOutcome = error && error.message; }
          );
          true
          """,
          "generated-events-setup.js"
      );

      await Task.Yield();
      fixture.WaitUntilIdle();
      fixture.SetSyncExecutionSupportedForTesting(true);

      return fixture.Runtime.Execute(_ =>
      {
        setupResult.Dispose();
        using var result = fixture.Evaluate("globalThis.__eventOutcome", "generated-events-result.js");
        return result.AsString();
      });
    }
    finally
    {
      fixture.SetSyncExecutionSupportedForTesting(true);
      fixture.Runtime.Execute(_ =>
      {
        context?.Dispose();
        return true;
      });
    }
  }

  private static ArrayBuffer CreateJavaScriptBackedArrayBuffer(
      HermesRuntimeFixture fixture,
      string bytes)
  {
    return fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          $"Uint8Array.from([{bytes}]).buffer",
          "typed-events-array-buffer-payload.js"
      );
      return ArrayBufferCodec.Decode(value.Ref, runtime, CodecTestContext.Unused);
    });
  }

  private sealed class TypedEventsFixture : IDisposable
  {
    private bool contextDisposed;

    private TypedEventsFixture(
        HermesRuntimeFixture fixture,
        DotnetRuntimeContext context,
        GeneratedTypedEventsModule module)
    {
      Fixture = fixture;
      Context = context;
      Module = module;
    }

    public HermesRuntimeFixture Fixture { get; }

    public DotnetRuntimeContext Context { get; }

    public GeneratedTypedEventsModule Module { get; }

    public static TypedEventsFixture Create()
    {
      var fixture = HermesRuntimeFixture.Create();
      DotnetRuntimeContext? context = null;
      GeneratedTypedEventsModule? module = null;
      try
      {
        fixture.Runtime.Execute(runtime =>
        {
          context = new DotnetRuntimeContext(runtime);
          using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
          ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
          module = context.ModuleRegistry.GetOrCreateModule<GeneratedTypedEventsModule>(
              "GeneratedTypedEvents",
              static () => throw new InvalidOperationException("The generated module must already exist.")
          );
          return true;
        });
        return new TypedEventsFixture(fixture, context!, module!);
      }
      catch
      {
        fixture.Dispose();
        throw;
      }
    }

    public void Evaluate(string source, string sourceUrl)
    {
      Fixture.Runtime.Execute(_ =>
      {
        using var result = Fixture.Evaluate(source, sourceUrl);
        return true;
      });
    }

    public string ReadString(string expression)
    {
      return Fixture.Runtime.Execute(_ =>
      {
        using var result = Fixture.Evaluate(expression, "typed-events-result.js");
        return result.AsString();
      });
    }

    public void RegisterProviderAgain()
    {
      Fixture.Runtime.Execute(_ =>
      {
        using var modules = Context.ModuleRegistry.GetOrCreateDotnetModulesObject();
        ExpoModulesProvider_Expo_ModulesCore_Tests.Register(Context, modules);
        return true;
      });
    }

    public void DisposeContext()
    {
      if (contextDisposed)
      {
        return;
      }

      Fixture.Runtime.Execute(_ =>
      {
        Context.Dispose();
        return true;
      });
      contextDisposed = true;
    }

    public void DisposeContextWithoutRuntimeAccess()
    {
      if (contextDisposed)
      {
        return;
      }

      Context.Dispose();
      contextDisposed = true;
    }

    public void Dispose()
    {
      Fixture.SetSyncExecutionSupportedForTesting(true);
      Fixture.ResumeRuntimeExecutor();
      DisposeContext();
      Fixture.Dispose();
    }
  }
}
