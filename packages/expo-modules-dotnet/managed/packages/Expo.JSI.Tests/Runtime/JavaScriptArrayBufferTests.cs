using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

[Collection("JavaScriptArrayBuffer")]
public sealed class JavaScriptArrayBufferTests
{
  [Fact]
  public void NativeMutableBufferIsZeroFilledAndCanBeReadOutsideRuntime()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = JavaScriptMutableBuffer.Allocate(4);

    Assert.Equal(4, buffer.ByteLength);
    buffer.WithReadOnlyBytes(bytes => Assert.Equal(new byte[4], bytes.ToArray()));
    buffer.WithBytes(bytes => bytes[1] = 42);
    buffer.WithReadOnlyBytes(bytes => Assert.Equal(new byte[] { 0, 42, 0, 0 }, bytes.ToArray()));
  }

  [Fact]
  public void NativeMutableBufferOutlivesItsOriginatingRuntime()
  {
    JavaScriptMutableBuffer buffer;
    using (var fixture = HermesRuntimeFixture.Create())
    {
      buffer = JavaScriptMutableBuffer.Allocate(2);
      buffer.WithBytes(bytes => bytes[0] = 7);
      fixture.PoisonMutableBufferDispatchForTesting();
      using var allocatedWhilePoisoned = JavaScriptMutableBuffer.Allocate(1);
      using var copiedWhilePoisoned = JavaScriptMutableBuffer.CopyFrom([3]);
      allocatedWhilePoisoned.WithBytes(bytes => bytes[0] = 5);
      copiedWhilePoisoned.WithReadOnlyBytes(bytes => Assert.Equal(3, bytes[0]));
      using var retained = buffer.Retain();
      retained.WithBytes(bytes => bytes[1] = 9);
      buffer.WithReadOnlyBytes(bytes => Assert.Equal([7, 9], bytes.ToArray()));
    }

    try
    {
      using var allocatedAfterOrigin = JavaScriptMutableBuffer.Allocate(1);
      allocatedAfterOrigin.WithBytes(bytes => bytes[0] = 5);
      buffer.WithReadOnlyBytes(bytes => Assert.Equal([7, 9], bytes.ToArray()));
      allocatedAfterOrigin.WithReadOnlyBytes(bytes => Assert.Equal(5, bytes[0]));
    }
    finally
    {
      buffer.Dispose();
    }
  }

  [Fact]
  public void NativeMutableBufferCreatesDistinctAliasingArrayBuffers()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var storage = JavaScriptMutableBuffer.Allocate(4);
    storage.WithBytes(bytes => bytes[0] = 7);

    fixture.Runtime.Execute(runtime =>
    {
      using var left = storage.AsValue(runtime);
      using var right = storage.AsValue(runtime);
      Assert.False(runtime.StrictEquals(left, right));
      using var global = runtime.Global();
      global.SetProperty("leftBuffer", left);
      global.SetProperty("rightBuffer", right);
      storage.WithBytes(bytes => bytes[0] = 31);

      using var observedLeft = fixture.Evaluate("new Uint8Array(leftBuffer)[0]", "left.js");
      using var observedRight = fixture.Evaluate("new Uint8Array(rightBuffer)[0]", "right.js");
      Assert.Equal(31, observedLeft.AsDouble());
      Assert.Equal(31, observedRight.AsDouble());
      return true;
    });
  }

  [Fact]
  public void CopiedMutableBufferIsIndependentInBothDirections()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.CopyMutableBuffersForTesting();
    using var storage = JavaScriptMutableBuffer.CopyFrom([1, 2, 255]);

    fixture.Runtime.Execute(runtime =>
    {
      using var left = storage.AsValue(runtime);
      using var right = storage.AsValue(runtime);
      Assert.False(runtime.StrictEquals(left, right));
      using var global = runtime.Global();
      global.SetProperty("leftBuffer", left);
      global.SetProperty("rightBuffer", right);
      Assert.Equal("1,2,255", ReadBytes(fixture, "leftBuffer"));

      storage.WithBytes(bytes => bytes[0] = 31);
      using var write = fixture.Evaluate("new Uint8Array(leftBuffer)[1] = 77", "write-left.js");

      Assert.Equal("1,77,255", ReadBytes(fixture, "leftBuffer"));
      Assert.Equal("1,2,255", ReadBytes(fixture, "rightBuffer"));
      storage.WithReadOnlyBytes(bytes => Assert.Equal([31, 2, 255], bytes.ToArray()));
      return true;
    });
  }

  [Fact]
  public void CopiedMutableBufferOutlivesItsSource()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.CopyMutableBuffersForTesting();

    fixture.Runtime.Execute(runtime =>
    {
      using (var storage = JavaScriptMutableBuffer.CopyFrom([4, 5]))
      {
        using var value = storage.AsValue(runtime);
        using var global = runtime.Global();
        global.SetProperty("copiedBuffer", value);
      }

      Assert.Equal("4,5", ReadBytes(fixture, "copiedBuffer"));
      return true;
    });
  }

  [Fact]
  public void CopiedMutableBufferReturnsAsJavaScriptStorage()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.CopyMutableBuffersForTesting();
    using var storage = JavaScriptMutableBuffer.CopyFrom([4, 5]);

    fixture.Runtime.Execute(runtime =>
    {
      using var value = storage.AsValue(runtime);
      Assert.Null(value.Ref.AsArrayBuffer().TryGetMutableBuffer());
      using var retained = value.Ref.AsArrayBuffer().Retain();
      retained.WithReadOnlyBytes(bytes => Assert.Equal([4, 5], bytes.ToArray()));
      return true;
    });
  }

  [Fact]
  public void ZeroLengthMutableBufferIsCopied()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.CopyMutableBuffersForTesting();
    using var storage = JavaScriptMutableBuffer.Allocate(0);

    fixture.Runtime.Execute(runtime =>
    {
      using var value = storage.AsValue(runtime);
      Assert.True(value.Ref.IsArrayBuffer);
      using var copy = value.Ref.AsArrayBuffer().Retain();
      Assert.Equal(0, copy.ByteLength);
      return true;
    });
  }

  [Theory]
  [InlineData("function () { throw new RangeError('out of memory'); }", "out of memory", typeof(JavaScriptException))]
  [InlineData("function () { return {}; }", "did not return an ArrayBuffer", typeof(InvalidOperationException))]
  [InlineData("function () { return new Original(1); }", "a buffer of another length", typeof(InvalidOperationException))]
  public void FailedCopyIsAStructuredError(string constructor, string expectedMessage, Type expectedType)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.CopyMutableBuffersForTesting();
    using var storage = JavaScriptMutableBuffer.CopyFrom([1, 2]);

    fixture.Runtime.Execute(runtime =>
    {
      using var replaced = fixture.Evaluate(
          $"globalThis.Original = ArrayBuffer; globalThis.ArrayBuffer = {constructor}; true",
          "replace-constructor.js"
      );
      var error = Assert.Throws(expectedType, () => storage.AsValue(runtime));
      Assert.Contains(expectedMessage, error.Message);

      using var restored = fixture.Evaluate("globalThis.ArrayBuffer = Original; true", "restore.js");
      using var value = storage.AsValue(runtime);
      using var copy = value.Ref.AsArrayBuffer().Retain();
      Assert.Equal(2, copy.ByteLength);
      return true;
    });
  }

  [Fact]
  public void CopySurvivesDisposalOfTheWrapperInsideTheConstructor()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.CopyMutableBuffersForTesting();
    var storage = JavaScriptMutableBuffer.CopyFrom([6, 7, 8]);
    var trackedBefore = 0u;

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var dispose = runtime.CreateHostFunction(
          "disposeStorage",
          0,
          static (callbackRuntime, _, _, state) =>
          {
            ((JavaScriptMutableBuffer)state).Dispose();
            return callbackRuntime.CreateUndefined();
          },
          storage
      );
      using var disposeValue = dispose.AsValue();
      global.SetProperty("disposeStorage", disposeValue);
      using var replaced = fixture.Evaluate(
          "globalThis.Original = ArrayBuffer; " +
          "globalThis.ArrayBuffer = function (length) { disposeStorage(); return new Original(length); }; true",
          "dispose-in-constructor.js"
      );

      trackedBefore = fixture.Counters.OwnedValuesTracked;
      var linkedBefore = fixture.Counters.OwnedValuesCreatedLinked;
      using (var value = storage.AsValue(runtime))
      {
        Assert.Equal(linkedBefore + 1, fixture.Counters.OwnedValuesCreatedLinked);
        Assert.Equal(trackedBefore + 1, fixture.Counters.OwnedValuesTracked);
        global.SetProperty("copiedBuffer", value);
      }

      Assert.Equal(trackedBefore, fixture.Counters.OwnedValuesTracked);
      Assert.Throws<ObjectDisposedException>(() => _ = storage.ByteLength);
      Assert.Equal("6,7,8", ReadBytes(fixture, "copiedBuffer"));
      return true;
    });
  }

  private static string ReadBytes(HermesRuntimeFixture fixture, string name)
  {
    using var joined = fixture.Evaluate($"new Uint8Array({name}).join(',')", "read-bytes.js");
    return joined.AsString();
  }

  [Fact]
  public void ArrayBufferAsValueRequiresActiveRuntimeAccess()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var javaScriptBuffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "as-value-scope.js");
      return value.Ref.AsArrayBuffer().Retain();
    });
    using var mutableBuffer = JavaScriptMutableBuffer.Allocate(2);

    var javaScriptError = Assert.Throws<InvalidOperationException>(() =>
        EncodeOutsideRuntimeAccess(javaScriptBuffer, fixture.Runtime)
    );
    var mutableError = Assert.Throws<InvalidOperationException>(() =>
        EncodeOutsideRuntimeAccess(mutableBuffer, fixture.Runtime)
    );

    const string expected = "Scoped JavaScript refs require active runtime access.";
    Assert.Equal(expected, javaScriptError.Message);
    Assert.Equal(expected, mutableError.Message);
  }

  [Fact]
  public void ArrayBufferRefRejectsTypedArrayViews()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new Uint8Array(4)", "typed-array.js");
      Assert.False(value.Ref.IsArrayBuffer);
      Assert.Throws<InvalidOperationException>(() => value.Ref.AsArrayBuffer());
      return true;
    });
  }

  [Fact]
  public void SnapshotValidationRejectsDetachmentResizeAndManagedOverflow()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.ValidateArrayBufferSnapshot(detached: false, currentLength: 4, capturedLength: 4);
    Assert.Throws<InvalidOperationException>(() =>
        fixture.ValidateArrayBufferSnapshot(detached: true, currentLength: 4, capturedLength: 4)
    );
    Assert.Throws<InvalidOperationException>(() =>
        fixture.ValidateArrayBufferSnapshot(detached: false, currentLength: 3, capturedLength: 4)
    );
    fixture.ValidateArrayBufferLength((ulong)int.MaxValue);
    Assert.Throws<InvalidOperationException>(() =>
        fixture.ValidateArrayBufferLength((ulong)int.MaxValue + 1)
    );
  }

  [Fact]
  public void ZeroLengthMutableBufferHasAnEmptySpan()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = JavaScriptMutableBuffer.Allocate(0);
    buffer.WithReadOnlyBytes(bytes => Assert.Empty(bytes.ToArray()));
  }

  [Fact]
  public void DisposedMutableBufferFailsBeforeNativeAccess()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var buffer = JavaScriptMutableBuffer.Allocate(1);
    buffer.Dispose();

    Assert.Throws<ObjectDisposedException>(() => buffer.ByteLength);
    Assert.Throws<ObjectDisposedException>(() => buffer.WithBytes(_ => { }));
  }

  [Fact]
  public void ConcurrentDisposeReleasesEachJavaScriptArrayBufferOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    const int count = 64;

    for (var index = 0; index < count; index++)
    {
      var buffer = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate("new ArrayBuffer(1)", "concurrent-dispose.js");
        return value.Ref.AsArrayBuffer().Retain();
      });

      Parallel.Invoke(buffer.Dispose, buffer.Dispose);
    }

    fixture.WaitUntilIdle();

    Assert.Equal((uint)count, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public void ConcurrentDisposeOfMutableBuffersDoesNotCrash()
  {
    using var fixture = HermesRuntimeFixture.Create();
    const int count = 64;

    for (var index = 0; index < count; index++)
    {
      var buffer = JavaScriptMutableBuffer.Allocate(1);
      Parallel.Invoke(buffer.Dispose, buffer.Dispose);
      Assert.Throws<ObjectDisposedException>(() => _ = buffer.ByteLength);
    }
  }

  [Fact]
  public async Task AsyncCallbackFailureReleasesSchedulingLease()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "async-throw.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    var task = buffer.WithBytesAsync<int>(
        _ => throw new InvalidOperationException("callback failed"),
        TestContext.Current.CancellationToken
    );
    buffer.Dispose();

    await Assert.ThrowsAsync<InvalidOperationException>(async () => await task);
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task AsyncPreRunCancellationReleasesSchedulingLeaseWithoutCallback()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "async-cancel.js");
      return value.Ref.AsArrayBuffer().Retain();
    });
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    var callbackInvoked = false;

    fixture.PauseRuntimeExecutor();
    var task = buffer.WithBytesAsync(_ => callbackInvoked = true, cancellation.Token);
    buffer.Dispose();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await task);
    fixture.ResumeRuntimeExecutor();
    fixture.WaitUntilIdle();

    Assert.False(callbackInvoked);
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task DroppedAsyncAccessReleasesSchedulingLeaseWithoutCallback()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "async-drop.js");
      return value.Ref.AsArrayBuffer().Retain();
    });
    var callbackInvoked = false;

    fixture.PauseRuntimeExecutor();
    var task = buffer.WithBytesAsync(
        _ => callbackInvoked = true,
        TestContext.Current.CancellationToken
    );
    buffer.Dispose();
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    fixture.DropQueuedRuntimeTask(JavaScriptTaskPriority.Immediate);

    await Assert.ThrowsAnyAsync<ObjectDisposedException>(async () => await task);
    fixture.ResumeRuntimeExecutor();
    fixture.WaitUntilIdle();

    Assert.False(callbackInvoked);
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public async Task EarlyTeardownOfDroppedAsyncAccessReleasesSchedulingLease()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "async-early.js");
      return value.Ref.AsArrayBuffer().Retain();
    });
    var callbackInvoked = false;

    fixture.PauseRuntimeExecutor();
    var task = buffer.WithBytesAsync(
        _ => callbackInvoked = true,
        TestContext.Current.CancellationToken
    );
    buffer.Dispose();
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    var preparation = Task.Run(
        fixture.PrepareRuntimeForInvalidation,
        TestContext.Current.CancellationToken
    );
    fixture.WaitUntilRuntimeTasksQueued(JavaScriptTaskPriority.Immediate, 2);
    fixture.DropQueuedRuntimeTask(JavaScriptTaskPriority.Immediate);
    fixture.ResumeRuntimeExecutor();

    await Assert.ThrowsAnyAsync<ObjectDisposedException>(async () => await task);
    await preparation;
    fixture.WaitUntilIdle();

    Assert.False(callbackInvoked);
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task AsyncAccessReadsBytesAfterTheCallerDisposesItsHandle(bool readOnly)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new Uint8Array([4, 5]).buffer", "async-lease.js");
      return value.Ref.AsArrayBuffer().Retain();
    });
    var cancellationToken = TestContext.Current.CancellationToken;

    fixture.PauseRuntimeExecutor();
    var read = readOnly
        ? buffer.WithReadOnlyBytesAsync(bytes => bytes.ToArray(), cancellationToken)
        : buffer.WithBytesAsync(bytes => bytes.ToArray(), cancellationToken);
    buffer.Dispose();
    fixture.ResumeRuntimeExecutor();

    Assert.Equal(new byte[] { 4, 5 }, await read);
    fixture.WaitUntilIdle();
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public async Task LateTeardownOfPendingAsyncAccessAbandonsWithoutCallback()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var buffer = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "async-late.js");
      return value.Ref.AsArrayBuffer().Retain();
    });
    var callbackInvoked = false;

    fixture.PauseRuntimeExecutor();
    var task = buffer.WithBytesAsync(
        _ => callbackInvoked = true,
        TestContext.Current.CancellationToken
    );
    buffer.Dispose();
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    fixture.InvalidateRuntime();
    fixture.ResumeRuntimeExecutor();
    fixture.WaitUntilIdle();

    await Assert.ThrowsAsync<ObjectDisposedException>(async () => await task);
    Assert.False(callbackInvoked);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public void EarlyRuntimePreparationReleasesRetainedJavaScriptBufferOnRuntime()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var retained = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "early-teardown.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    fixture.PrepareRuntimeForInvalidation();
    fixture.InvalidateRuntime();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public void LateRuntimeInvalidationAbandonsRetainedJavaScriptBuffer()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var retained = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "late-teardown.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    fixture.InvalidateRuntime();
    retained.Dispose();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public void DroppedReleaseDrainsOnNextRuntimeAccess()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var retained = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "dropped-release.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    fixture.PauseRuntimeExecutor();
    fixture.DropNextRuntimeTask(JavaScriptTaskPriority.Normal);
    retained.Dispose();
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Normal);
    fixture.ResumeRuntimeExecutor();
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    fixture.Runtime.Execute(runtime =>
    {
      using var value = runtime.CreateUndefined();
      return true;
    });

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  [Fact]
  public void QueuedReleaseAfterBridgeHandleReleaseAbandonsWithoutJSI()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var retained = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "queued-late-release.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    fixture.PauseRuntimeExecutor();
    retained.Dispose();
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Normal);
    fixture.ReleaseBridgeRuntimeHandle();
    fixture.ResumeRuntimeExecutor();
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  // Teardown can close the collection after the handle check of a retain. An
  // entry added after that point would never be released or abandoned.
  [Fact]
  public async Task RetainFailsWhenTheCollectionClosesBeforeRegistration()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    using var value = fixture.Evaluate("new ArrayBuffer(4)", "retain-after-close.js");

    fixture.PauseNextLongLivedRegistration();
    var retain = Task.Run(
        () => fixture.Runtime.Execute(_ =>
            Record.Exception(() => value.Ref.AsArrayBuffer().Retain())),
        TestContext.Current.CancellationToken);
    try
    {
      Assert.True(fixture.WaitUntilLongLivedRegistrationPaused());
      fixture.InvalidateBridgeRuntimeStateWithoutDeletingHandle();
    }
    finally
    {
      fixture.ResumeLongLivedRegistration();
    }

    var error = Assert.IsType<InvalidOperationException>(await retain);
    Assert.Contains("Runtime connector is invalid", error.Message);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public async Task TeardownSweepWinsWhenLastLeaseIsDisposedDuringClosing()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var retained = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("new ArrayBuffer(2)", "closing-release.js");
      return value.Ref.AsArrayBuffer().Retain();
    });

    fixture.PauseRuntimeExecutor();
    var preparation = Task.Run(
        fixture.PrepareRuntimeForInvalidation,
        TestContext.Current.CancellationToken
    );
    fixture.WaitUntilRuntimeTaskQueued(JavaScriptTaskPriority.Immediate);
    retained.Dispose();
    fixture.ResumeRuntimeExecutor();
    await preparation;
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersAbandoned);
  }

  private static void EncodeOutsideRuntimeAccess(
      JavaScriptArrayBuffer buffer,
      JavaScriptRuntime runtime
  )
  {
    using var value = buffer.AsValue(runtime);
  }

  private static void EncodeOutsideRuntimeAccess(
      JavaScriptMutableBuffer buffer,
      JavaScriptRuntime runtime
  )
  {
    using var value = buffer.AsValue(runtime);
  }

  // One row per Expo.JSI operation that can run JavaScript. Inside a byte callback of a
  // JavaScript-backed buffer each one throws before it reaches native code, because JavaScript
  // could detach or resize the buffer under the span. After the callback the same operation runs.
  [Theory]
  [InlineData("call")]
  [InlineData("callWithThis")]
  [InlineData("construct")]
  [InlineData("getProperty")]
  [InlineData("setProperty")]
  [InlineData("ownPropertyNames")]
  [InlineData("arrayLength")]
  [InlineData("getElement")]
  [InlineData("setElement")]
  [InlineData("coerceToString")]
  [InlineData("resolvePromise")]
  [InlineData("createPromise")]
  [InlineData("createError")]
  [InlineData("createObjectWithPrototype")]
  [InlineData("createClass")]
  [InlineData("createSubclass")]
  [InlineData("isPromise")]
  [InlineData("isError")]
  public void JavaScriptCannotRunWhileJavaScriptBackedBytesAreBorrowed(string operation)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var setup = fixture.Evaluate(
          "globalThis.f = function () { return 1; }; globalThis.o = { a: 1 }; "
          + "globalThis.arr = [1, 2]; globalThis.buf = new ArrayBuffer(4); true",
          "borrow-guard-setup.js");
      using var global = runtime.Global();
      using var functionValue = global.GetProperty("f");
      using var function = functionValue.AsFunction();
      using var objectValue = global.GetProperty("o");
      using var obj = objectValue.AsObject();
      using var arrayValue = global.GetProperty("arr");
      using var array = arrayValue.AsArray();
      using var bufferValue = global.GetProperty("buf");
      using var buffer = bufferValue.AsArrayBuffer();
      using var one = runtime.CreateNumber(1);
      using var promise = runtime.CreatePromise();

      Action run = operation switch
      {
        "call" => () => function.Call().Dispose(),
        "callWithThis" => () => function.CallWithThis(obj).Dispose(),
        "construct" => () => function.CallAsConstructor().Dispose(),
        "getProperty" => () => obj.GetProperty("a").Dispose(),
        "setProperty" => () => obj.SetProperty("a", one),
        "ownPropertyNames" => () => obj.GetOwnPropertyNames(),
        "arrayLength" => () => _ = array.Length,
        "getElement" => () => array.GetValue(0).Dispose(),
        "setElement" => () => array.SetValue(0, one),
        "coerceToString" => () => one.Ref.CoerceToString(),
        "resolvePromise" => () => promise.Resolve(one),
        "createPromise" => () => runtime.CreatePromise().Dispose(),
        "createError" => () => runtime.CreateErrorObject("x").Dispose(),
        "createObjectWithPrototype" => () => runtime.CreateObjectWithPrototype(obj).Dispose(),
        "createClass" => () => runtime.CreateClass("Guarded").Dispose(),
        "createSubclass" => () => runtime.CreateClass("Guarded", function).Dispose(),
        "isPromise" => () => _ = one.IsPromise,
        "isError" => () => _ = one.IsError,
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
      };

      var error = Assert.Throws<InvalidOperationException>(() => buffer.WithBytes(_ => run()));
      Assert.Equal("JavaScript cannot run while ArrayBuffer bytes are borrowed.", error.Message);
      var readOnlyError = Assert.Throws<InvalidOperationException>(() => buffer.WithReadOnlyBytes(_ => run()));
      Assert.Equal("JavaScript cannot run while ArrayBuffer bytes are borrowed.", readOnlyError.Message);

      run();
      return true;
    });
  }

  [Fact]
  public void NestedBorrowsLendBytesAndKeepTheGuardUntilTheOuterCallbackEnds()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var setup = fixture.Evaluate(
          "globalThis.calls = 0; globalThis.f = function () { return ++calls; }; "
          + "globalThis.first = new ArrayBuffer(2); globalThis.second = new ArrayBuffer(4); true",
          "borrow-guard-nested.js");
      using var global = runtime.Global();
      using var functionValue = global.GetProperty("f");
      using var function = functionValue.AsFunction();
      using var firstValue = global.GetProperty("first");
      using var first = firstValue.AsArrayBuffer();
      using var secondValue = global.GetProperty("second");
      using var second = secondValue.AsArrayBuffer();

      var lengths = first.WithBytes(outer =>
      {
        var inner = second.WithBytes(bytes =>
        {
          Assert.Throws<InvalidOperationException>(() => function.Call().Dispose());
          return bytes.Length;
        });
        Assert.Throws<InvalidOperationException>(() => function.Call().Dispose());
        return outer.Length + inner;
      });
      Assert.Equal(6, lengths);

      function.Call().Dispose();
      Assert.Throws<InvalidOperationException>(
          () => first.WithBytes(_ => throw new InvalidOperationException("callback failed")));
      function.Call().Dispose();

      using var calls = fixture.Evaluate("calls", "borrow-guard-nested-calls.js");
      Assert.Equal(2, calls.AsDouble());
      return true;
    });
  }

  [Fact]
  public void JavaScriptRunsWhileMutableBufferBytesAreBorrowed()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var native = JavaScriptMutableBuffer.Allocate(4);

    fixture.Runtime.Execute(runtime =>
    {
      using var setup = fixture.Evaluate(
          "globalThis.calls = 0; globalThis.f = function () { return ++calls; }; true",
          "borrow-guard-mutable.js");
      using var global = runtime.Global();
      using var functionValue = global.GetProperty("f");
      using var function = functionValue.AsFunction();

      native.WithBytes(_ => function.Call().Dispose());

      using var calls = fixture.Evaluate("calls", "borrow-guard-mutable-calls.js");
      Assert.Equal(1, calls.AsDouble());
      return true;
    });
  }

  [Fact]
  public async Task AsyncByteCallbackKeepsTheGuard()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var (buffer, function) = fixture.Runtime.Execute(runtime =>
    {
      using var setup = fixture.Evaluate(
          "globalThis.f = function () { return 1; }; globalThis.buf = new ArrayBuffer(2); true",
          "borrow-guard-async.js");
      using var global = runtime.Global();
      using var bufferValue = global.GetProperty("buf");
      using var functionValue = global.GetProperty("f");
      return (bufferValue.AsArrayBuffer(), functionValue.AsFunction());
    });

    try
    {
      var outcome = await buffer.WithBytesAsync(_ =>
      {
        try
        {
          function.Call().Dispose();
          return "ran";
        }
        catch (InvalidOperationException exception)
        {
          return exception.Message;
        }
      }, TestContext.Current.CancellationToken);
      Assert.Equal("JavaScript cannot run while ArrayBuffer bytes are borrowed.", outcome);

      // The borrow ended with the async callback, so the same operation runs again.
      fixture.Runtime.Execute(_ =>
      {
        function.Call().Dispose();
        return true;
      });
    }
    finally
    {
      fixture.Runtime.Execute(_ =>
      {
        buffer.Dispose();
        function.Dispose();
        return true;
      });
    }
  }

  // The guard is matched by runtime: a borrow on runtime A does not stop JavaScript on runtime B.
  [Fact]
  public void AByteBorrowOnOneRuntimeDoesNotBlockAnotherRuntime()
  {
    using var first = HermesRuntimeFixture.Create();
    using var second = HermesRuntimeFixture.Create();

    var buffer = first.Runtime.Execute(runtime =>
    {
      using var setup = first.Evaluate("globalThis.buf = new ArrayBuffer(2); true", "borrow-guard-two-a.js");
      using var global = runtime.Global();
      using var bufferValue = global.GetProperty("buf");
      return bufferValue.AsArrayBuffer();
    });
    var function = second.Runtime.Execute(runtime =>
    {
      using var setup = second.Evaluate(
          "globalThis.calls = 0; globalThis.f = function () { return ++calls; }; true",
          "borrow-guard-two-b.js");
      using var global = runtime.Global();
      using var functionValue = global.GetProperty("f");
      return functionValue.AsFunction();
    });

    try
    {
      first.Runtime.Execute(_ =>
      {
        buffer.WithBytes(_ =>
        {
          // The borrow state is per thread, and this thread holds a borrow of the first runtime. A
          // call on an object of the second runtime has no runtime access here, so it fails, but not
          // with the borrow message.
          var error = Record.Exception(() => function.Call().Dispose());
          Assert.NotNull(error);
          Assert.DoesNotContain("bytes are borrowed", error.Message, StringComparison.Ordinal);
        });
        return true;
      });
    }
    finally
    {
      first.Runtime.Execute(_ =>
      {
        buffer.Dispose();
        return true;
      });
      second.Runtime.Execute(_ =>
      {
        function.Dispose();
        return true;
      });
    }
  }
}
