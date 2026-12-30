using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using Expo.JSI.Interop;

namespace Expo.JSI.Tests.Fixtures;

internal static unsafe class NativeTestHost
{
  private const string LibraryEnvVar = "EXPO_JSI_TESTHOST_LIBRARY";
  private static readonly Lazy<nint> LibraryHandle = new(LoadLibrary);

  private static delegate* unmanaged[Cdecl]<CreateResult> createRuntime;
  private static delegate* unmanaged[Cdecl]<CreateResult> createReactNativeRuntime;
  private static delegate* unmanaged[Cdecl]<nint, ReactNativeReport> getReactNativeReport;
  private static delegate* unmanaged[Cdecl]<nint, void> stopReactNativeQueue;
  private static delegate* unmanaged[Cdecl]<nint, nint, delegate* unmanaged[Cdecl]<nint, void>, void>
      endReactNativeRuntime;
  private static delegate* unmanaged[Cdecl]<nint, byte, ExpoJsiError> executeThrowingWork;
  private static delegate* unmanaged[Cdecl]<nint, byte*, int, byte*, int, ExpoJsiValueResult>
    evaluateScript;
  private static delegate* unmanaged[Cdecl]<nint, Counters> getCounters;
  private static delegate* unmanaged[Cdecl]<nint, void> resetCounters;
  private static delegate* unmanaged[Cdecl]<nint, void> drainTasks;
  private static delegate* unmanaged[Cdecl]<nint, ExpoJsiError> waitUntilIdle;
  private static delegate* unmanaged[Cdecl]<nint, ExpoJsiError> collectGarbage;
  private static delegate* unmanaged[Cdecl]<nint, ulong*, ExpoJsiError> getExternalMemoryBytes;
  private static delegate* unmanaged[Cdecl]<nint, void> pauseRuntimeExecutor;
  private static delegate* unmanaged[Cdecl]<nint, void> resumeRuntimeExecutor;
  private static delegate* unmanaged[Cdecl]<nint, int, void> dropNextRuntimeTask;
  private static delegate* unmanaged[Cdecl]<nint, int, ExpoJsiError> waitUntilRuntimeTaskQueued;
  private static delegate* unmanaged[Cdecl]<nint, int, int, ExpoJsiError>
      waitUntilRuntimeTasksQueued;
  private static delegate* unmanaged[Cdecl]<nint, int, ExpoJsiError> dropQueuedRuntimeTask;
  private static delegate* unmanaged[Cdecl]<nint, void> releaseBridgeRuntimeHandle;
  private static delegate* unmanaged[Cdecl]<nint, void> poisonMutableBufferDispatch;
  private static delegate* unmanaged[Cdecl]<nint, void> copyMutableBuffers;
  private static delegate* unmanaged[Cdecl]<nint, byte, void> setSyncExecutionSupported;
  private static delegate* unmanaged[Cdecl]<nint, void> prepareRuntimeForInvalidation;
  private static delegate* unmanaged[Cdecl]<nint, void> failNextPromiseHandleAllocation;
  private static delegate* unmanaged[Cdecl]<nint, byte, void> setBatchEntries;
  private static delegate* unmanaged[Cdecl]<byte, byte> propertyNamesOutliveState;
  private static delegate* unmanaged[Cdecl]<nint, void> pauseNextLongLivedRegistration;
  private static delegate* unmanaged[Cdecl]<nint, ExpoJsiError> waitUntilLongLivedRegistrationPaused;
  private static delegate* unmanaged[Cdecl]<nint, void> resumeLongLivedRegistration;
  private static delegate* unmanaged[Cdecl]<nint, void>
      invalidateBridgeRuntimeStateWithoutDeletingHandle;
  private static delegate* unmanaged[Cdecl]<nint, int, void> pauseNextBridgeCall;
  private static delegate* unmanaged[Cdecl]<nint, ExpoJsiError> waitUntilBridgeCallBlocked;
  private static delegate* unmanaged[Cdecl]<nint, void> resumeBridgeCall;

  internal enum BridgeCallOperation
  {
    AsValue = 1,
    Resolve = 2,
    Reject = 3,
    ScheduleTask = 4,
    CanExecuteSync = 5,
    ExecuteSync = 6,
    HostInvokeAsync = 7,
  }
  private static delegate* unmanaged[Cdecl]<nint, byte, int, int, ExpoJsiError>
      validateArrayBufferSnapshot;
  private static delegate* unmanaged[Cdecl]<nint, ulong, ExpoJsiError>
      validateArrayBufferLength;
  private static delegate* unmanaged[Cdecl]<nint, void> invalidateRuntime;
  private static delegate* unmanaged[Cdecl]<nint, void> destroyConnector;
  private static delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void>, void>
      setValueReadHook;
  private static delegate* unmanaged[Cdecl]<nint, void> releaseRuntime;

  private static bool initialized;

  [StructLayout(LayoutKind.Sequential)]
  internal readonly struct CreateResult
  {
    public readonly int Ok;
    public readonly nint Api;
    public readonly nint Runtime;
    public readonly nint TestHostRuntime;
    public readonly ExpoJsiError Error;
  }

  [StructLayout(LayoutKind.Sequential)]
  internal readonly struct Counters
  {
    public readonly uint ReleasedValues;
    public readonly uint ReleasedPromises;
    public readonly uint ReleasedStrings;
    public readonly uint ReleasedErrors;
    public readonly uint ReleasedTaskContexts;
    public readonly uint SyncExecuteCalls;
    public readonly uint PrimitiveValueCreates;
    public readonly uint DeprecatedNumberCreates;
    public readonly uint DeprecatedBoolCreates;
    public readonly uint ReleasedNativeStates;
    public readonly uint ReleasedPromisesOffRuntimeThread;
    public readonly uint LongLivedArrayBuffersReleased;
    public readonly uint LongLivedArrayBuffersAbandoned;
    public readonly uint LongLivedWeakObjectsReleased;
    public readonly uint LongLivedWeakObjectsAbandoned;
    public readonly uint LongLivedPromisesReleased;
    public readonly uint LongLivedPromisesAbandoned;
    public readonly uint LongLivedObjectsRemaining;
    public readonly uint OwnedValuesSwept;
    public readonly uint OwnedValuesAbandoned;
    public readonly uint OwnedValuesTracked;
    public readonly uint OwnedValuesCreatedLinked;
    public readonly uint OwnedValuesCreatedUnlinked;
    public readonly uint BorrowedValuesCreated;
    public readonly uint ExternalMemoryPressureCalls;
    public readonly ulong ExternalMemoryPressureLastAmount;
    public readonly uint AbiCalls;
    public readonly uint LockedRuntimeAccesses;
    public readonly uint ReleaseDrainVisits;
    public readonly uint PropertyNamesCreated;
    public readonly uint PropertyNamesDestroyed;
    public readonly uint PropertyNameTablesReleased;
    public readonly uint PropertyNameTablesAbandoned;
  }

  [StructLayout(LayoutKind.Sequential)]
  internal readonly struct ReactNativeReport
  {
    public readonly uint FatalErrors;
    public readonly uint CallInvokersDestroyedUnderLock;
    public readonly uint SyncCalls;
  }

  internal static CreateResult CreateRuntime()
  {
    EnsureLoaded();
    return createRuntime();
  }

  internal static CreateResult CreateReactNativeRuntime()
  {
    EnsureLoaded();
    return createReactNativeRuntime();
  }

  internal static ReactNativeReport GetReactNativeReport(nint testHostRuntime)
  {
    EnsureLoaded();
    return getReactNativeReport(testHostRuntime);
  }

  internal static void StopReactNativeQueue(nint testHostRuntime)
  {
    EnsureLoaded();
    stopReactNativeQueue(testHostRuntime);
  }

  internal static void EndReactNativeRuntime(nint testHostRuntime, Action? managedTeardown)
  {
    EnsureLoaded();
    if (managedTeardown is null)
    {
      endReactNativeRuntime(testHostRuntime, 0, null);
      return;
    }

    var teardown = new ManagedTeardown(managedTeardown);
    var context = GCHandle.Alloc(teardown);
    try
    {
      endReactNativeRuntime(testHostRuntime, GCHandle.ToIntPtr(context), &RunManagedTeardown);
    }
    finally
    {
      context.Free();
    }
    teardown.Failure?.Throw();
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void RunManagedTeardown(nint context)
  {
    var teardown = (ManagedTeardown)GCHandle.FromIntPtr(context).Target!;
    try
    {
      teardown.Body();
    }
    catch (Exception error)
    {
      // An exception must not cross the native frame. The caller of the end gets it.
      teardown.Failure = ExceptionDispatchInfo.Capture(error);
    }
  }

  private sealed class ManagedTeardown(Action body)
  {
    public Action Body { get; } = body;

    public ExceptionDispatchInfo? Failure { get; set; }
  }

  internal static void ExecuteThrowingWork(nint testHostRuntime, bool javaScriptError)
  {
    EnsureLoaded();
    var error = executeThrowingWork(testHostRuntime, javaScriptError ? (byte)1 : (byte)0);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "The throwing work failed.");
    }
  }

  internal static JavaScriptValue Evaluate(
      JavaScriptRuntime runtime,
      nint testHostRuntime,
      string source,
      string sourceUrl
  )
  {
    ArgumentNullException.ThrowIfNull(runtime);
    ArgumentNullException.ThrowIfNull(source);
    ArgumentNullException.ThrowIfNull(sourceUrl);
    EnsureLoaded();

    var sourceBytes = Encoding.UTF8.GetBytes(source);
    var sourceUrlBytes = Encoding.UTF8.GetBytes(sourceUrl);

    fixed (byte* sourcePtr = sourceBytes)
    fixed (byte* sourceUrlPtr = sourceUrlBytes)
    {
      var result = evaluateScript(
          testHostRuntime,
          sourcePtr,
          sourceBytes.Length,
          sourceUrlPtr,
          sourceUrlBytes.Length
      );
      if (!result.IsOk)
      {
        ThrowNativeError(result.Error, "Failed to evaluate JavaScript.");
      }
      return runtime.FromOwnedValueHandle(result.Value);
    }
  }

  internal static Counters GetCounters(nint testHostRuntime)
  {
    EnsureLoaded();
    return getCounters(testHostRuntime);
  }

  internal static void ResetCounters(nint testHostRuntime)
  {
    EnsureLoaded();
    resetCounters(testHostRuntime);
  }

  internal static void DrainTasks(nint testHostRuntime)
  {
    EnsureLoaded();
    drainTasks(testHostRuntime);
  }

  internal static void WaitUntilIdle(nint testHostRuntime)
  {
    EnsureLoaded();
    var error = waitUntilIdle(testHostRuntime);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "Failed to wait for Hermes runtime idle.");
    }
  }

  internal static void CollectGarbageForTesting(nint testHostRuntime)
  {
    EnsureLoaded();
    var error = collectGarbage(testHostRuntime);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "Failed to collect Hermes garbage.");
    }
  }

  internal static ulong GetExternalMemoryBytes(nint testHostRuntime)
  {
    EnsureLoaded();
    ulong bytes;
    var error = getExternalMemoryBytes(testHostRuntime, &bytes);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "Failed to read the Hermes external byte count.");
    }
    return bytes;
  }

  internal static void SetSyncExecutionSupported(nint testHostRuntime, bool supported)
  {
    EnsureLoaded();
    setSyncExecutionSupported(testHostRuntime, supported ? (byte)1 : (byte)0);
  }

  internal static void PauseRuntimeExecutor(nint testHostRuntime)
  {
    EnsureLoaded();
    pauseRuntimeExecutor(testHostRuntime);
  }

  internal static void ResumeRuntimeExecutor(nint testHostRuntime)
  {
    EnsureLoaded();
    resumeRuntimeExecutor(testHostRuntime);
  }

  internal static void DropNextRuntimeTask(nint testHostRuntime, JavaScriptTaskPriority priority)
  {
    EnsureLoaded();
    dropNextRuntimeTask(testHostRuntime, (int)priority);
  }

  internal static void WaitUntilRuntimeTaskQueued(
      nint testHostRuntime,
      JavaScriptTaskPriority priority
  )
  {
    EnsureLoaded();
    var error = waitUntilRuntimeTaskQueued(testHostRuntime, (int)priority);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "Failed to observe queued runtime task.");
    }
  }

  internal static void WaitUntilRuntimeTasksQueued(
      nint testHostRuntime,
      JavaScriptTaskPriority priority,
      int count
  )
  {
    EnsureLoaded();
    var error = waitUntilRuntimeTasksQueued(testHostRuntime, (int)priority, count);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "Failed to observe queued runtime tasks.");
    }
  }

  internal static void DropQueuedRuntimeTask(
      nint testHostRuntime,
      JavaScriptTaskPriority priority
  )
  {
    EnsureLoaded();
    var error = dropQueuedRuntimeTask(testHostRuntime, (int)priority);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "Failed to drop queued runtime task.");
    }
  }

  internal static void ReleaseBridgeRuntimeHandle(nint testHostRuntime)
  {
    EnsureLoaded();
    releaseBridgeRuntimeHandle(testHostRuntime);
  }

  internal static void PoisonMutableBufferDispatch(nint testHostRuntime)
  {
    EnsureLoaded();
    poisonMutableBufferDispatch(testHostRuntime);
  }

  internal static void CopyMutableBuffers(nint testHostRuntime)
  {
    EnsureLoaded();
    copyMutableBuffers(testHostRuntime);
  }

  internal static void PrepareRuntimeForInvalidation(nint testHostRuntime)
  {
    EnsureLoaded();
    prepareRuntimeForInvalidation(testHostRuntime);
  }

  internal static void SetBatchEntries(nint testHostRuntime, bool available)
  {
    EnsureLoaded();
    setBatchEntries(testHostRuntime, available ? (byte)1 : (byte)0);
  }

  internal static bool PropertyNamesOutliveState(bool reactNative)
  {
    EnsureLoaded();
    return propertyNamesOutliveState(reactNative ? (byte)1 : (byte)0) != 0;
  }

  internal static void FailNextPromiseHandleAllocation(nint testHostRuntime)
  {
    EnsureLoaded();
    failNextPromiseHandleAllocation(testHostRuntime);
  }

  internal static void PauseNextLongLivedRegistration(nint testHostRuntime)
  {
    EnsureLoaded();
    pauseNextLongLivedRegistration(testHostRuntime);
  }

  internal static bool WaitUntilLongLivedRegistrationPaused(nint testHostRuntime)
  {
    EnsureLoaded();
    var error = waitUntilLongLivedRegistrationPaused(testHostRuntime);
    if (error.Code != 0)
    {
      error.GetMessageAndRelease();
      return false;
    }
    return true;
  }

  internal static void ResumeLongLivedRegistration(nint testHostRuntime)
  {
    EnsureLoaded();
    resumeLongLivedRegistration(testHostRuntime);
  }

  internal static void InvalidateBridgeRuntimeStateWithoutDeletingHandle(nint testHostRuntime)
  {
    EnsureLoaded();
    invalidateBridgeRuntimeStateWithoutDeletingHandle(testHostRuntime);
  }

  internal static void PauseNextBridgeCall(nint testHostRuntime, BridgeCallOperation operation)
  {
    EnsureLoaded();
    pauseNextBridgeCall(testHostRuntime, (int)operation);
  }

  internal static bool WaitUntilBridgeCallBlocked(nint testHostRuntime)
  {
    EnsureLoaded();
    var error = waitUntilBridgeCallBlocked(testHostRuntime);
    if (error.Code != 0)
    {
      error.GetMessageAndRelease();
      return false;
    }
    return true;
  }

  internal static void ResumeBridgeCall(nint testHostRuntime)
  {
    EnsureLoaded();
    resumeBridgeCall(testHostRuntime);
  }

  internal static void ValidateArrayBufferSnapshot(
      nint testHostRuntime,
      bool detached,
      int currentLength,
      int capturedLength
  )
  {
    EnsureLoaded();
    var error = validateArrayBufferSnapshot(
        testHostRuntime,
        detached ? (byte)1 : (byte)0,
        currentLength,
        capturedLength
    );
    if (error.Code != 0)
    {
      ThrowNativeError(error, "ArrayBuffer snapshot validation failed.");
    }
  }

  internal static void ValidateArrayBufferLength(nint testHostRuntime, ulong length)
  {
    EnsureLoaded();
    var error = validateArrayBufferLength(testHostRuntime, length);
    if (error.Code != 0)
    {
      ThrowNativeError(error, "ArrayBuffer length validation failed.");
    }
  }

  internal static void InvalidateRuntime(nint testHostRuntime)
  {
    EnsureLoaded();
    invalidateRuntime(testHostRuntime);
  }

  internal static void DestroyConnector(nint testHostRuntime)
  {
    EnsureLoaded();
    destroyConnector(testHostRuntime);
  }

  internal static void SetValueReadHook(delegate* unmanaged[Cdecl]<void> hook)
  {
    EnsureLoaded();
    setValueReadHook(hook);
  }

  internal static void ReleaseRuntime(nint testHostRuntime)
  {
    EnsureLoaded();
    releaseRuntime(testHostRuntime);
  }

  private static void EnsureLoaded()
  {
    if (initialized)
    {
      return;
    }

    var library = LibraryHandle.Value;
    createRuntime =
      (delegate* unmanaged[Cdecl]<CreateResult>)LoadExport(
          library,
          "expo_jsi_testhost_create_runtime"
      );
    createReactNativeRuntime =
      (delegate* unmanaged[Cdecl]<CreateResult>)LoadExport(
          library,
          "expo_jsi_testhost_create_react_native_runtime"
      );
    getReactNativeReport =
      (delegate* unmanaged[Cdecl]<nint, ReactNativeReport>)LoadExport(
          library,
          "expo_jsi_testhost_get_react_native_report"
      );
    stopReactNativeQueue =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_stop_react_native_queue"
      );
    endReactNativeRuntime =
      (delegate* unmanaged[Cdecl]<nint, nint, delegate* unmanaged[Cdecl]<nint, void>, void>)LoadExport(
          library,
          "expo_jsi_testhost_end_react_native_runtime"
      );
    executeThrowingWork =
      (delegate* unmanaged[Cdecl]<nint, byte, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_execute_throwing_work"
      );
    evaluateScript =
      (delegate* unmanaged[Cdecl]<
          nint,
          byte*,
          int,
          byte*,
          int,
          ExpoJsiValueResult>)LoadExport(library, "expo_jsi_testhost_evaluate_script");
    getCounters =
      (delegate* unmanaged[Cdecl]<nint, Counters>)LoadExport(
          library,
          "expo_jsi_testhost_get_counters"
      );
    resetCounters =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_reset_counters"
      );
    drainTasks =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_drain_tasks"
      );
    waitUntilIdle =
      (delegate* unmanaged[Cdecl]<nint, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_wait_until_idle"
      );
    collectGarbage =
      (delegate* unmanaged[Cdecl]<nint, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_collect_garbage"
      );
    getExternalMemoryBytes =
      (delegate* unmanaged[Cdecl]<nint, ulong*, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_get_external_memory_bytes"
      );
    pauseRuntimeExecutor =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_pause_runtime_executor"
      );
    resumeRuntimeExecutor =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_resume_runtime_executor"
      );
    dropNextRuntimeTask =
      (delegate* unmanaged[Cdecl]<nint, int, void>)LoadExport(
          library,
          "expo_jsi_testhost_drop_next_runtime_task"
      );
    waitUntilRuntimeTaskQueued =
      (delegate* unmanaged[Cdecl]<nint, int, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_wait_until_runtime_task_queued"
      );
    waitUntilRuntimeTasksQueued =
      (delegate* unmanaged[Cdecl]<nint, int, int, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_wait_until_runtime_tasks_queued"
      );
    dropQueuedRuntimeTask =
      (delegate* unmanaged[Cdecl]<nint, int, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_drop_queued_runtime_task"
      );
    releaseBridgeRuntimeHandle =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_release_bridge_runtime_handle"
      );
    poisonMutableBufferDispatch =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_poison_mutable_buffer_dispatch"
      );
    copyMutableBuffers =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_copy_mutable_buffers"
      );
    setSyncExecutionSupported =
      (delegate* unmanaged[Cdecl]<nint, byte, void>)LoadExport(
          library,
          "expo_jsi_testhost_set_sync_execution_supported"
      );
    prepareRuntimeForInvalidation =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_prepare_runtime_for_invalidation"
      );
    setBatchEntries =
      (delegate* unmanaged[Cdecl]<nint, byte, void>)LoadExport(
          library,
          "expo_jsi_testhost_set_batch_entries"
      );
    propertyNamesOutliveState =
      (delegate* unmanaged[Cdecl]<byte, byte>)LoadExport(
          library,
          "expo_jsi_testhost_property_names_outlive_state"
      );
    failNextPromiseHandleAllocation =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_fail_next_promise_handle_allocation"
      );
    pauseNextLongLivedRegistration =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_pause_next_long_lived_registration"
      );
    waitUntilLongLivedRegistrationPaused =
      (delegate* unmanaged[Cdecl]<nint, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_wait_until_long_lived_registration_paused"
      );
    resumeLongLivedRegistration =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_resume_long_lived_registration"
      );
    invalidateBridgeRuntimeStateWithoutDeletingHandle =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_invalidate_bridge_runtime_state_without_deleting_handle"
      );
    pauseNextBridgeCall =
      (delegate* unmanaged[Cdecl]<nint, int, void>)LoadExport(
          library,
          "expo_jsi_testhost_pause_next_bridge_call"
      );
    waitUntilBridgeCallBlocked =
      (delegate* unmanaged[Cdecl]<nint, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_wait_until_bridge_call_blocked"
      );
    resumeBridgeCall =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_resume_bridge_call"
      );
    validateArrayBufferSnapshot =
      (delegate* unmanaged[Cdecl]<nint, byte, int, int, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_validate_array_buffer_snapshot"
      );
    validateArrayBufferLength =
      (delegate* unmanaged[Cdecl]<nint, ulong, ExpoJsiError>)LoadExport(
          library,
          "expo_jsi_testhost_validate_array_buffer_length"
      );
    invalidateRuntime =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_invalidate_runtime"
      );
    destroyConnector =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_destroy_connector"
      );
    setValueReadHook =
      (delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<void>, void>)LoadExport(
          library,
          "expo_jsi_testhost_set_value_read_hook"
      );
    releaseRuntime =
      (delegate* unmanaged[Cdecl]<nint, void>)LoadExport(
          library,
          "expo_jsi_testhost_release_runtime"
      );
    initialized = true;
  }

  private static nint LoadLibrary()
  {
    var path = Environment.GetEnvironmentVariable(LibraryEnvVar);
    if (string.IsNullOrWhiteSpace(path))
    {
      throw new InvalidOperationException($"{LibraryEnvVar} is not set. Run scripts/test-managed.sh.");
    }
    if (!File.Exists(path))
    {
      throw new FileNotFoundException($"{LibraryEnvVar} points to a missing library.", path);
    }
    return NativeLibrary.Load(path);
  }

  private static nint LoadExport(nint library, string name)
  {
    if (!NativeLibrary.TryGetExport(library, name, out var symbol))
    {
      throw new MissingMethodException($"Native testhost export not found: {name}");
    }
    return symbol;
  }

  private static void ThrowNativeError(ExpoJsiError error, string fallback)
  {
    var message = error.GetMessageAndRelease();
    throw new InvalidOperationException(string.IsNullOrEmpty(message) ? fallback : message);
  }
}
