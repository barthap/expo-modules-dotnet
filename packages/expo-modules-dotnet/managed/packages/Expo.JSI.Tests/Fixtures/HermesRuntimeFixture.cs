using Expo.JSI.Interop;

namespace Expo.JSI.Tests.Fixtures;

public sealed unsafe class HermesRuntimeFixture : IDisposable
{
  private readonly ExpoJsiApi* api;
  private readonly nint runtimeHandle;
  private nint testHostRuntime;

  private HermesRuntimeFixture(
      JavaScriptRuntime runtime,
      ExpoJsiApi* api,
      nint runtimeHandle,
      nint testHostRuntime
  )
  {
    Runtime = runtime;
    this.api = api;
    this.runtimeHandle = runtimeHandle;
    this.testHostRuntime = testHostRuntime;
    TestRuntime = new JavaScriptTestRuntime(runtime, testHostRuntime);
  }

  public JavaScriptRuntime Runtime { get; }

  public JavaScriptTestRuntime TestRuntime { get; }

  internal NativeTestHost.Counters Counters => NativeTestHost.GetCounters(testHostRuntime);

  internal NativeTestHost.ReactNativeReport ReactNativeReport =>
      NativeTestHost.GetReactNativeReport(testHostRuntime);

  public static HermesRuntimeFixture Create() => Create(NativeTestHost.CreateRuntime());

  /// <summary>
  /// Creates a runtime behind the React Native connector and a fake call invoker. The queue
  /// controls act on the queue of the fake host. <see cref="InvalidateRuntime"/> and
  /// <see cref="DestroyConnector"/> act on the React Native connector.
  /// </summary>
  public static HermesRuntimeFixture CreateReactNative() =>
      Create(NativeTestHost.CreateReactNativeRuntime());

  private static HermesRuntimeFixture Create(NativeTestHost.CreateResult result)
  {
    if (result.Ok == 0 || result.Api == 0 || result.Runtime == 0 || result.TestHostRuntime == 0)
    {
      var message = result.Error.GetMessageAndRelease();
      throw new InvalidOperationException(
          string.IsNullOrEmpty(message) ? "Failed to create Hermes test runtime." : message
      );
    }

    var runtime = JavaScriptRuntime.FromNative(result.Api, result.Runtime);
    return new HermesRuntimeFixture(
        runtime,
        (ExpoJsiApi*)result.Api,
        result.Runtime,
        result.TestHostRuntime
    );
  }

  internal ExpoJsiError SetObjectPropertyRaw(
      JavaScriptObject target,
      ReadOnlySpan<byte> name,
      JavaScriptValue value
  )
  {
    using var targetValue = target.AsValue();
    return api->SetObjectProperty(runtimeHandle, targetValue.Handle, name, value.Handle);
  }

  internal ExpoJsiValueResult GetObjectPropertyRaw(
      JavaScriptObject target,
      ReadOnlySpan<byte> name
  )
  {
    using var targetValue = target.AsValue();
    return api->GetObjectProperty(runtimeHandle, targetValue.Handle, name);
  }

  internal ExpoJsiWeakObjectResult CreateWeakObjectRaw(nint value) =>
      api->CreateWeakObject(runtimeHandle, value);

  internal ExpoJsiWeakObjectLockResult LockWeakObjectRaw(nint weakObject) =>
      api->LockWeakObject(runtimeHandle, weakObject);

  public void ResetCounters()
  {
    NativeTestHost.ResetCounters(testHostRuntime);
  }

  public void DrainTasks()
  {
    WaitUntilIdle();
  }

  public void WaitUntilIdle()
  {
    NativeTestHost.WaitUntilIdle(testHostRuntime);
  }

  public void CollectGarbageForTesting() => NativeTestHost.CollectGarbageForTesting(testHostRuntime);

  public ulong ReadExternalMemoryBytes() => NativeTestHost.GetExternalMemoryBytes(testHostRuntime);

  public void DisableSyncExecutionForTesting()
  {
    SetSyncExecutionSupportedForTesting(false);
  }

  public void SetSyncExecutionSupportedForTesting(bool supported)
  {
    NativeTestHost.SetSyncExecutionSupported(testHostRuntime, supported);
  }

  public void PauseRuntimeExecutor() => NativeTestHost.PauseRuntimeExecutor(testHostRuntime);

  public void ResumeRuntimeExecutor() => NativeTestHost.ResumeRuntimeExecutor(testHostRuntime);

  public void DropNextRuntimeTask(JavaScriptTaskPriority priority) =>
      NativeTestHost.DropNextRuntimeTask(testHostRuntime, priority);

  public void WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority priority) =>
      NativeTestHost.WaitUntilRuntimeTaskQueued(testHostRuntime, priority);

  public void WaitUntilRuntimeTasksQueued(JavaScriptTaskPriority priority, int count) =>
      NativeTestHost.WaitUntilRuntimeTasksQueued(testHostRuntime, priority, count);

  public void DropQueuedRuntimeTask(JavaScriptTaskPriority priority) =>
      NativeTestHost.DropQueuedRuntimeTask(testHostRuntime, priority);

  public void ReleaseBridgeRuntimeHandle() =>
      NativeTestHost.ReleaseBridgeRuntimeHandle(testHostRuntime);

  public void PoisonMutableBufferDispatchForTesting() =>
      NativeTestHost.PoisonMutableBufferDispatch(testHostRuntime);

  /// <summary>Converts MutableBuffers as a host without MutableBuffer-backed ArrayBuffers does.</summary>
  public void CopyMutableBuffersForTesting() => NativeTestHost.CopyMutableBuffers(testHostRuntime);

  /// <summary>
  /// Makes the entries that read and write several record fields or numbers of an array available or
  /// not, whatever the no-batch entries test switch says.
  /// </summary>
  public void SetBatchEntries(bool available) => NativeTestHost.SetBatchEntries(testHostRuntime, available);

  internal uint RegisterSchemaRaw(ReadOnlySpan<ExpoJsiFieldDescription> fields) => api->RegisterSchema(fields);

  internal ExpoJsiFieldsStatus ReadObjectFieldsRaw(
      nint target,
      uint schemaId,
      uint firstField,
      Span<ExpoJsiSlot> slots,
      Span<byte> text,
      out uint nextField,
      out ExpoJsiError error) =>
      api->ReadObjectFields(runtimeHandle, target, schemaId, firstField, slots, text, out nextField, out error);

  internal ExpoJsiFieldsStatus WriteObjectFieldsRaw(
      ref nint target,
      uint schemaId,
      uint firstField,
      ReadOnlySpan<ExpoJsiSlot> slots,
      out uint nextField,
      out ExpoJsiError error) =>
      api->WriteObjectFields(runtimeHandle, ref target, schemaId, firstField, slots, out nextField, out error);

  internal ExpoJsiFieldsStatus ReadArrayNumbersRaw(
      nint array,
      uint firstIndex,
      ExpoJsiNumberRange* range,
      Span<double> values,
      out uint count,
      out nint stopped,
      out ExpoJsiError error) =>
      api->ReadArrayNumbers(runtimeHandle, array, firstIndex, range, values, out count, out stopped, out error);

  internal ExpoJsiFieldsStatus CreateArrayFromNumbersRaw(
      ReadOnlySpan<double> values, out nint array, out ExpoJsiError error) =>
      api->CreateArrayFromNumbers(runtimeHandle, values, out array, out error);

  internal void ReleaseValueRaw(nint value) => api->ReleaseValueHandle(runtimeHandle, value);

  public void PrepareRuntimeForInvalidation() =>
      NativeTestHost.PrepareRuntimeForInvalidation(testHostRuntime);

  public void FailNextPromiseHandleAllocation() =>
      NativeTestHost.FailNextPromiseHandleAllocation(testHostRuntime);

  public void PauseNextLongLivedRegistration() =>
      NativeTestHost.PauseNextLongLivedRegistration(testHostRuntime);

  public bool WaitUntilLongLivedRegistrationPaused() =>
      NativeTestHost.WaitUntilLongLivedRegistrationPaused(testHostRuntime);

  public void ResumeLongLivedRegistration() =>
      NativeTestHost.ResumeLongLivedRegistration(testHostRuntime);

  public void InvalidateBridgeRuntimeStateWithoutDeletingHandle() =>
      NativeTestHost.InvalidateBridgeRuntimeStateWithoutDeletingHandle(testHostRuntime);

  internal void PauseNextBridgeCall(NativeTestHost.BridgeCallOperation operation) =>
      NativeTestHost.PauseNextBridgeCall(testHostRuntime, operation);

  internal bool WaitUntilBridgeCallBlocked() =>
      NativeTestHost.WaitUntilBridgeCallBlocked(testHostRuntime);

  public void ResumeBridgeCall() => NativeTestHost.ResumeBridgeCall(testHostRuntime);

  public void ValidateArrayBufferSnapshot(bool detached, int currentLength, int capturedLength) =>
      NativeTestHost.ValidateArrayBufferSnapshot(
          testHostRuntime,
          detached,
          currentLength,
          capturedLength
      );

  public void ValidateArrayBufferLength(ulong length) =>
      NativeTestHost.ValidateArrayBufferLength(testHostRuntime, length);

  /// <summary>
  /// Runs native work that throws through the React Native connector, and throws the error that the
  /// native caller gets.
  /// </summary>
  public void ExecuteThrowingWork(bool javaScriptError) =>
      NativeTestHost.ExecuteThrowingWork(testHostRuntime, javaScriptError);

  /// <summary>
  /// Stops the queue of the fake React Native host. The host then drops new work, and a synchronous
  /// call blocks until the fixture is disposed.
  /// </summary>
  public void StopReactNativeQueue() => NativeTestHost.StopReactNativeQueue(testHostRuntime);

  /// <summary>
  /// Ends the record of a React Native runtime as the adapters do. <paramref name="managedTeardown"/>
  /// runs as the managed teardown entry point, and its exception is thrown after the end.
  /// </summary>
  public void EndReactNativeRuntime(Action? managedTeardown = null) =>
      NativeTestHost.EndReactNativeRuntime(testHostRuntime, managedTeardown);

  /// <summary>
  /// Invalidates the connector. After <see cref="EndReactNativeRuntime"/> it destroys the runtime,
  /// as React Native does next.
  /// </summary>
  public void InvalidateRuntime() => NativeTestHost.InvalidateRuntime(testHostRuntime);

  /// <summary>Destroys only the connector. The counters and the API table stay alive.</summary>
  public void DestroyConnector() => NativeTestHost.DestroyConnector(testHostRuntime);

  public JavaScriptValue Evaluate(string source, string sourceUrl = "expo-jsi-test.js")
  {
    return TestRuntime.Evaluate(source, sourceUrl);
  }

  public void Dispose()
  {
    if (testHostRuntime != 0)
    {
      NativeTestHost.ReleaseRuntime(testHostRuntime);
      testHostRuntime = 0;
    }
  }
}
