using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Expo.JSI.Interop;
using Expo.JSI.Internal;

namespace Expo.JSI;

/// <summary>
/// Priority used when scheduling managed work on the JavaScript runtime.
/// </summary>
public enum JavaScriptTaskPriority
{
  /// <summary>
  /// Run as soon as the runtime can accept work.
  /// </summary>
  Immediate = 1,

  /// <summary>
  /// Run work that blocks user-visible progress.
  /// </summary>
  UserBlocking = 2,

  /// <summary>
  /// Run normal priority work.
  /// </summary>
  Normal = 3,

  /// <summary>
  /// Run low priority work.
  /// </summary>
  Low = 4,

  /// <summary>
  /// Run idle work.
  /// </summary>
  Idle = 5,
}

/// <summary>
/// Managed access point for a JavaScript runtime exposed through the Expo JSI C ABI.
/// </summary>
/// <remarks>
/// Values and objects created by this runtime are owned wrappers unless a method explicitly returns
/// a scoped ref. Owned wrappers must be disposed by the caller. Scoped refs are valid only while
/// code is running inside <see cref="Execute{T}" />, scheduled runtime work, or a host-function
/// callback. A callback gets the instance that created its host function or host object.
/// </remarks>
public sealed unsafe class JavaScriptRuntime
{
  private readonly JsiContext context;

  internal JavaScriptRuntime(ExpoJsiApi* api, ExpoJsiRuntimeHandle runtimeHandle)
      : this(new JsiContext(api, runtimeHandle))
  {
  }

  internal JavaScriptRuntime(JsiContext context)
  {
    this.context = context;
  }

  internal JsiContext Context => context;

  internal JavaScriptValue FromOwnedValueHandle(ExpoJsiValueHandle valueHandle)
  {
    if (valueHandle == 0)
    {
      throw new ArgumentNullException(nameof(valueHandle));
    }

    return JavaScriptValue.FromOwnedHandle(context, valueHandle);
  }

  /// <summary>
  /// Creates a managed runtime wrapper from native Expo JSI handles.
  /// </summary>
  /// <remarks>
  /// This method does not take ownership of <paramref name="api" /> or
  /// <paramref name="runtimeHandle" />. The native host remains responsible for keeping them valid
  /// for the lifetime of the managed wrapper.
  /// </remarks>
  public static JavaScriptRuntime FromNative(
      ExpoJsiApiHandle api,
      ExpoJsiRuntimeHandle runtimeHandle
  )
  {
    if (api == 0)
    {
      throw new ArgumentNullException(nameof(api));
    }
    if (runtimeHandle == 0)
    {
      throw new ArgumentNullException(nameof(runtimeHandle));
    }

    var nativeApi = (ExpoJsiApi*)api;
    nativeApi->Validate();

    return new JavaScriptRuntime(nativeApi, runtimeHandle);
  }

  /// <summary>
  /// Gets whether this runtime supports synchronous execution through <see cref="Execute{T}" />.
  /// </summary>
  /// <remarks>
  /// <para>
  /// This is a host capability for entering the JavaScript runtime from outside an active access
  /// frame. It is not the reentrancy predicate used by code that is already running inside a
  /// host-function callback or scheduled runtime task.
  /// </para>
  /// </remarks>
  public bool CanExecuteSync => context.Api->CanExecuteSync(context.RuntimeHandle);

  /// <summary>
  /// Gets whether managed code is already inside an exclusive access frame for this runtime.
  /// </summary>
  /// <remarks>
  /// <para>
  /// In the headless Hermes testhost the access frame maps cleanly to the executor thread. In React
  /// Native, the important property is not a named thread, but that the current JS-to-managed call
  /// stack already owns the runtime access. While this is true, callers may touch JSI directly and
  /// should avoid generic synchronous scheduling. Calling a React Native
  /// <c>CallInvoker::invokeSync</c> from this state can deadlock if the scheduler waits for the
  /// queue or runtime that is already servicing the current callback.
  /// </para>
  /// </remarks>
  public bool HasExclusiveRuntimeAccess => JavaScriptHandleScope.IsCurrentFor(context);

  /// <summary>
  /// Creates an owned JavaScript number value.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptValue CreateNumber(double value)
  {
    var result = context.Api->CreateNumberValue(context.RuntimeHandle, value);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript number.");
    }
    return JavaScriptValue.FromOwnedHandle(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript boolean value.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptValue CreateBool(bool value)
  {
    var result = context.Api->CreateBoolValue(context.RuntimeHandle, value);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript boolean.");
    }
    return JavaScriptValue.FromOwnedHandle(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript undefined value.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptValue CreateUndefined()
  {
    var result = context.Api->CreateUndefinedValue(context.RuntimeHandle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript undefined.");
    }
    return JavaScriptValue.FromOwnedHandle(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript null value.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptValue CreateNull()
  {
    var result = context.Api->CreateNullValue(context.RuntimeHandle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript null.");
    }
    return JavaScriptValue.FromOwnedHandle(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript string value.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptValue CreateString(string value)
  {
    ArgumentNullException.ThrowIfNull(value);

    var result = context.Api->CreateStringValue(context.RuntimeHandle, value);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript string.");
    }
    return JavaScriptValue.FromOwnedHandle(context, result.Value);
  }

  /// <summary>
  /// Gets the JavaScript global object as an owned wrapper.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptObject" /> owns a handle and must be disposed by the caller.
  /// </remarks>
  public JavaScriptObject Global()
  {
    var result = context.Api->GetGlobal(context.RuntimeHandle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to get JavaScript global object.");
    }
    return new JavaScriptObject(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript object.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptObject" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptObject CreateObject()
  {
    var result = context.Api->CreateObjectValue(context.RuntimeHandle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript object.");
    }
    return new JavaScriptObject(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript object whose prototype is the supplied object.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptObject" /> must be disposed by the caller. The
  /// <paramref name="prototype" /> wrapper is borrowed for the duration of the call.
  /// </remarks>
  public JavaScriptObject CreateObjectWithPrototype(JavaScriptObject prototype)
  {
    ArgumentNullException.ThrowIfNull(prototype);
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);

    using var prototypeValue = prototype.AsValue();
    var result = context.Api->CreateObjectWithPrototypeValue(
        context.RuntimeHandle,
        prototypeValue.Handle
    );
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript object with prototype.");
    }
    return new JavaScriptObject(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript class constructor with a default prototype.
  /// </summary>
  public JavaScriptFunction CreateClass(string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);

    var result = context.Api->CreateClassValue(context.RuntimeHandle, name);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript class.");
    }
    return new JavaScriptFunction(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript class constructor whose prototype inherits from a superclass.
  /// </summary>
  public JavaScriptFunction CreateClass(string name, JavaScriptFunction superclass)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    ArgumentNullException.ThrowIfNull(superclass);
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);

    using var superclassValue = superclass.AsValue();
    var result = context.Api->CreateClassWithSuperclassValue(
        context.RuntimeHandle,
        name,
        superclassValue.Handle
    );
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript subclass.");
    }
    return new JavaScriptFunction(context, result.Value);
  }

  /// <summary>
  /// Compares two JavaScript values using JavaScript strict equality.
  /// </summary>
  public bool StrictEquals(JavaScriptValue left, JavaScriptValue right)
  {
    ArgumentNullException.ThrowIfNull(left);
    ArgumentNullException.ThrowIfNull(right);

    Expo.JSI.Interop.ExpoJsiError error = default;
    var result = context.Api->StrictEqualsValues(
        context.RuntimeHandle,
        left.Handle,
        right.Handle,
        &error
    );
    if (error.Code != 0)
    {
      JsiContext.ThrowNativeError(error, "Failed to compare JavaScript values.");
    }
    return result != 0;
  }

  /// <summary>
  /// Creates an owned JavaScript array.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptArray" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptArray CreateArray(uint length = 0)
  {
    var result = context.Api->CreateArrayValue(context.RuntimeHandle, length);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript array.");
    }
    return new JavaScriptArray(context, result.Value);
  }

  // @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
  /// <summary>
  /// Creates an owned JavaScript array of numbers.
  /// </summary>
  /// <remarks>
  /// One native call sets all elements. The array is the same as after
  /// <see cref="JavaScriptArray.SetValue" /> for one element after the other, which this method uses
  /// itself when the bridge cannot set several elements. An index setter of <c>Array.prototype</c> or
  /// <c>Object.prototype</c> runs once for its element, in the order of the elements, but the
  /// <c>length</c> that it sees is not specified. The returned <see cref="JavaScriptValue" /> must be
  /// disposed by the caller.
  /// </remarks>
  public JavaScriptValue CreateNumberArray(ReadOnlySpan<double> values)
  {
    unsafe
    {
      JavaScriptBorrowGuard.ThrowIfBorrowed(context);
      var status = context.Api->CreateArrayFromNumbers(context.RuntimeHandle, values, out var handle, out var error);
      if (status == ExpoJsiFieldsStatus.Failed)
      {
        JsiContext.ThrowNativeError(error, "Failed to create JavaScript array.");
      }
      if (handle != 0)
      {
        return JavaScriptValue.FromOwnedHandle(context, handle);
      }
    }
    // After a setter that ended the runtime, the first call here reports it.
    using var array = CreateArray((uint)values.Length);
    for (var index = 0; index < values.Length; index++)
    {
      using var element = CreateNumber(values[index]);
      array.SetValue((uint)index, element);
    }
    return array.AsValue();
  }

  /// <summary>
  /// Creates an owned JavaScript promise capability.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptPromise" /> must be resolved, rejected, or disposed by the
  /// caller.
  /// </remarks>
  public JavaScriptPromise CreatePromise()
  {
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);
    var result = context.Api->CreatePromiseValue(context.RuntimeHandle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript promise.");
    }
    return new JavaScriptPromise(context, result.Promise);
  }

  /// <summary>
  /// Creates a JavaScript promise value backed by an asynchronous managed operation.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptPromiseValue" /> owns the promise value and must be disposed
  /// by the caller. The internal promise capability is released after the operation settles. When
  /// <paramref name="createError" /> is set, a failed operation or result factory rejects with the
  /// factory's value; without it, or when it fails, the promise rejects with an <c>Error</c> whose
  /// message is the exception's <see cref="Exception.Message" />.
  /// </remarks>
  public JavaScriptPromiseValue CreatePromise(
      Func<CancellationToken, Task<JavaScriptPromiseResult>> operation,
      CancellationToken cancellationToken = default,
      JavaScriptErrorFactory? createError = null
  )
  {
    ArgumentNullException.ThrowIfNull(operation);

    var promise = CreatePromise();
    try
    {
      var promiseValue = promise.AsValue();
      _ = JavaScriptPromiseScheduler.SettleAsync(this, promise, operation, createError, cancellationToken);
      return new JavaScriptPromiseValue(promiseValue);
    }
    catch
    {
      promise.Dispose();
      throw;
    }
  }

  /// <summary>
  /// Creates an owned JavaScript Error object.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptErrorObject" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptErrorObject CreateErrorObject(string message)
  {
    ArgumentNullException.ThrowIfNull(message);
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);

    var result = context.Api->CreateErrorValue(context.RuntimeHandle, message);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript error.");
    }
    return new JavaScriptErrorObject(JavaScriptValue.FromOwnedHandle(context, result.Value));
  }

  /// <summary>
  /// Creates an owned JavaScript host function backed by a managed callback.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptFunction" /> must be disposed by the caller. During callback
  /// invocation, <see cref="JavaScriptHostFunction" /> receives scoped refs for <c>this</c> and
  /// arguments; retain those refs before storing them beyond the callback.
  /// </remarks>
  public JavaScriptFunction CreateHostFunction(
      string name,
      uint parameterCount,
      JavaScriptHostFunction callback,
      object callbackState
  ) => CreateHostFunction(name, parameterCount, callback, callbackState, null);

  /// <summary>
  /// Creates an owned JavaScript host function with managed callback-state disposal.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptFunction" /> must be disposed by the caller. During callback
  /// invocation, <see cref="JavaScriptHostFunction" /> receives scoped refs for <c>this</c> and
  /// arguments; retain those refs before storing them beyond the callback. When provided,
  /// <paramref name="disposeCallbackState" /> runs at most once on the thread that releases the
  /// callback context and must not call into JSI or require a runtime access frame.
  /// </remarks>
  public JavaScriptFunction CreateHostFunction(
      string name,
      uint parameterCount,
      JavaScriptHostFunction callback,
      object callbackState,
      Action<object>? disposeCallbackState
  ) => CreateHostFunction(name, parameterCount, callback, callbackState, disposeCallbackState, null);

  // @ref docs/specs/host-functions-and-errors.md "Owned Callback-State Overload"
  /// <summary>
  /// Creates an owned JavaScript host function with managed callback-state disposal and an error factory.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptFunction" /> must be disposed by the caller. During callback
  /// invocation, <see cref="JavaScriptHostFunction" /> receives scoped refs for <c>this</c> and
  /// arguments; retain those refs before storing them beyond the callback. When provided,
  /// <paramref name="disposeCallbackState" /> runs at most once on the thread that releases the
  /// callback context and must not call into JSI or require a runtime access frame. When
  /// <paramref name="createError" /> is set and the callback throws, the function throws the
  /// factory's value to JavaScript instead of an error built from <see cref="Exception.ToString" />.
  /// This is a separate overload instead of an optional parameter on the five-parameter overload,
  /// because adding a parameter would change that signature and break binary compatibility.
  /// </remarks>
  public JavaScriptFunction CreateHostFunction(
      string name,
      uint parameterCount,
      JavaScriptHostFunction callback,
      object callbackState,
      Action<object>? disposeCallbackState,
      JavaScriptErrorFactory? createError
  )
  {
    ArgumentNullException.ThrowIfNull(name);
    ArgumentNullException.ThrowIfNull(callback);
    return CreateHostFunction(
        name,
        parameterCount,
        signature: null,
        (runtime, thisValue, arguments, state) =>
            JavaScriptResult.FromValue(callback(runtime, thisValue, arguments, state)),
        callbackState,
        disposeCallbackState,
        createError
    );
  }

  // @ref docs/specs/host-functions-and-errors.md "One Host Function Entry With An Optional Signature"
  /// <summary>
  /// Creates an owned JavaScript host function whose signature declares plain arguments and whose
  /// callback can return a plain result.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptFunction" /> must be disposed by the caller.
  /// </remarks>
  /// <param name="name">The name of the function.</param>
  /// <param name="parameterCount">
  /// The JavaScript <c>length</c> of the function. It can be smaller than the signature, because
  /// optional parameters do not count.
  /// </param>
  /// <param name="signature">
  /// One kind for each parameter. The callback can read at most that many arguments. With
  /// <c>null</c>, the callback can read each argument that JavaScript passed, as a JavaScript value.
  /// </param>
  /// <param name="callback">The callback. It checks the argument count and the receiver.</param>
  /// <param name="callbackState">The state that the callback gets.</param>
  /// <param name="disposeCallbackState">
  /// When provided, runs at most once on the thread that releases the callback context. It must not
  /// call into JSI or require a runtime access frame.
  /// </param>
  /// <param name="createError">
  /// When provided, makes the JavaScript value that the function throws when the callback throws.
  /// </param>
  public JavaScriptFunction CreateHostFunction(
      string name,
      uint parameterCount,
      JavaScriptSlotKind[]? signature,
      JavaScriptTypedHostFunction callback,
      object callbackState,
      Action<object>? disposeCallbackState,
      JavaScriptErrorFactory? createError
  )
  {
    ArgumentNullException.ThrowIfNull(name);
    ArgumentNullException.ThrowIfNull(callback);
    ArgumentNullException.ThrowIfNull(callbackState);

    var nameBytes = Encoding.UTF8.GetBytes(name);
    var callbackContext = new HostFunctionContext(
        this,
        callback,
        callbackState,
        disposeCallbackState,
        createError
    ).ToIntPtr();

    ExpoJsiValueResult result;
    fixed (JavaScriptSlotKind* parameters = signature)
    {
      var nativeSignature = new ExpoJsiSignature
      {
        Parameters = parameters,
        ParameterCount = (uint)(signature?.Length ?? 0),
      };
      result = context.Api->CreateHostFunctionValue(
          context.RuntimeHandle,
          nameBytes,
          parameterCount,
          signature is null ? null : &nativeSignature,
          &InvokeHostFunction,
          callbackContext,
          &ReleaseHostFunctionContext
      );
    }

    if (!result.IsOk)
    {
      HostFunctionContext.Release(callbackContext);
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript host function.");
    }

    return new JavaScriptFunction(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript HostObject backed by managed property callbacks.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptObject" /> must be disposed by the caller. Setter callback
  /// values are scoped refs; retain them before storing beyond the callback.
  /// </remarks>
  public JavaScriptObject CreateHostObject(JavaScriptHostObjectDescriptor descriptor)
  {
    ArgumentNullException.ThrowIfNull(descriptor);
    ArgumentNullException.ThrowIfNull(descriptor.Get);

    var callbackContext = new HostObjectContext(this, descriptor).ToIntPtr();
    var result = context.Api->CreateHostObjectValue(
        context.RuntimeHandle,
        &GetHostObjectProperty,
        descriptor.Set is null ? null : &SetHostObjectProperty,
        &GetHostObjectPropertyNames,
        callbackContext,
        &ReleaseHostObjectContext
    );
    if (!result.IsOk)
    {
      // Native code may have released the context already. This call cannot tell, so it always runs.
      HostObjectContext.Release(callbackContext);
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript host object.");
    }

    return new JavaScriptObject(context, result.Value);
  }

  /// <summary>
  /// Creates an owned JavaScript HostObject wrapper with typed managed state.
  /// </summary>
  /// <remarks>
  /// The returned wrapper composes a normal <see cref="JavaScriptObject" /> and exposes
  /// <paramref name="state" /> to managed code. Setter callback values are scoped refs; retain them
  /// before storing beyond the callback.
  /// </remarks>
  public JavaScriptHostObject<TState> CreateHostObject<TState>(
      TState state,
      JavaScriptHostObjectDescriptor descriptor)
      where TState : class
  {
    ArgumentNullException.ThrowIfNull(state);
    ArgumentNullException.ThrowIfNull(descriptor);

    var obj = CreateHostObject(descriptor with { State = state });
    return new JavaScriptHostObject<TState>(state, obj);
  }

  /// <summary>
  /// Creates an owned JavaScript HostObject wrapper with typed managed state and typed callbacks.
  /// </summary>
  /// <remarks>
  /// The returned wrapper composes a normal <see cref="JavaScriptObject" /> and exposes
  /// <paramref name="state" /> to managed code. Setter callback values are scoped refs; retain them
  /// before storing beyond the callback.
  /// </remarks>
  public JavaScriptHostObject<TState> CreateHostObject<TState>(
      TState state,
      JavaScriptHostObjectDescriptor<TState> descriptor)
      where TState : class
  {
    ArgumentNullException.ThrowIfNull(state);
    ArgumentNullException.ThrowIfNull(descriptor);
    ArgumentNullException.ThrowIfNull(descriptor.Get);

    var untypedDescriptor = new JavaScriptHostObjectDescriptor(
        Get: (runtime, propertyName, callbackState) =>
            descriptor.Get(runtime, propertyName, (TState)callbackState!),
        Set: descriptor.Set is null
            ? null
            : (runtime, propertyName, value, callbackState) =>
                descriptor.Set(runtime, propertyName, value, (TState)callbackState!),
        GetPropertyNames: descriptor.GetPropertyNames is null
            ? null
            : callbackState => descriptor.GetPropertyNames((TState)callbackState!),
        State: state
    );
    var obj = CreateHostObject(untypedDescriptor);
    return new JavaScriptHostObject<TState>(state, obj);
  }

  /// <summary>
  /// Schedules managed work to run on the JavaScript runtime.
  /// </summary>
  /// <remarks>
  /// Scoped refs created while <paramref name="body" /> runs are valid only until the body returns.
  /// Owned wrappers returned or created inside the body keep their normal disposal requirements.
  /// </remarks>
  public Task ScheduleAsync(
      Action<JavaScriptRuntime> body,
      JavaScriptTaskPriority priority = JavaScriptTaskPriority.Normal,
      CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(body);
    return ScheduleCore(
        js =>
        {
          body(js);
          return null;
        },
        priority,
        cancellationToken
    );
  }

  /// <summary>
  /// Schedules managed work to run on the JavaScript runtime and returns its result.
  /// </summary>
  /// <remarks>
  /// Scoped refs created while <paramref name="body" /> runs are valid only until the body returns.
  /// Retain refs or return owned wrappers when values must escape the scheduled body.
  /// </remarks>
  public Task<T> ExecuteAsync<T>(
      Func<JavaScriptRuntime, T> body,
      JavaScriptTaskPriority priority = JavaScriptTaskPriority.Immediate,
      CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(body);
    var scheduledTask = ScheduleCore(js => body(js), priority, cancellationToken);
    var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
    scheduledTask.ContinueWith(
        task =>
        {
          if (task.IsCanceled)
          {
            completion.TrySetCanceled(cancellationToken);
            return;
          }
          if (task.IsFaulted)
          {
            completion.TrySetException(task.Exception!.InnerExceptions);
            return;
          }

          completion.TrySetResult((T)task.Result!);
        },
        CancellationToken.None,
        TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default
    );
    return completion.Task;
  }

  /// <summary>
  /// Returns a task that completes when a JavaScript value settles. The fulfilment value goes to
  /// <c>onFulfilled</c> as it is.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Requires runtime access and throws <see cref="InvalidOperationException"/> without it. Every
  /// other failure faults the returned task. It does not take ownership of <paramref name="value"/>
  /// and holds no owned JavaScript value after it returns.
  /// </para>
  /// <para>
  /// A value that is not an object, a function or an ArrayBuffer completes the task with
  /// <paramref name="onFulfilled"/> at once. For any other value <c>then</c> is read exactly once.
  /// When it is not a function, the task completes with <paramref name="onFulfilled"/> at once. When
  /// it is, it is called with two host functions, and the task completes when one of them is called
  /// first: a fulfilment runs <paramref name="onFulfilled"/> on the JavaScript thread with a scoped
  /// ref to the value, and a rejection faults the task with a <see cref="JavaScriptException"/> that
  /// holds the reason's message, and its string <c>code</c> and <c>stack</c>. Later calls read
  /// nothing. A canceled token cancels the task on the canceling thread without entering JSI.
  /// Runtime teardown, or JavaScript collecting an unsettled thenable, faults the task with
  /// <see cref="InvalidOperationException"/>. Continuations run asynchronously.
  /// </para>
  /// <para>
  /// A custom thenable that resolves with another thenable is not flattened. A spec-compliant
  /// promise flattens by itself.
  /// </para>
  /// </remarks>
  public Task<T> AwaitAsync<T>(
      JavaScriptValue value,
      Func<JavaScriptRuntime, JavaScriptValueRef, T> onFulfilled,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(value);
    ArgumentNullException.ThrowIfNull(onFulfilled);
    if (!HasExclusiveRuntimeAccess)
    {
      throw new InvalidOperationException("Awaiting a JavaScript value requires runtime access.");
    }

    return JavaScriptThenable.Await(this, value, onFulfilled, cancellationToken);
  }

  /// <summary>
  /// Executes managed work synchronously on the JavaScript runtime.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Scoped refs created while <paramref name="body" /> runs are valid only until the body returns.
  /// Retain refs or return owned wrappers when values must escape the execution frame.
  /// </para>
  /// <para>
  /// When managed code already has exclusive runtime access, this method runs the body inline under
  /// a nested handle scope. That preserves scoped-ref lifetime rules while avoiding a reentrant
  /// synchronous scheduler call. When no access frame is active, this method delegates to the host's
  /// synchronous executor and blocks until the runtime work completes.
  /// </para>
  /// </remarks>
  public T Execute<T>(Func<JavaScriptRuntime, T> body)
  {
    ArgumentNullException.ThrowIfNull(body);
    if (HasExclusiveRuntimeAccess)
    {
      // Reentrant JS->managed->JS paths are already on a valid runtime access stack. Entering a
      // nested managed handle scope is enough; asking the host scheduler to synchronously re-enter
      // the same runtime can deadlock on React Native RuntimeSchedulerCallInvoker.
      using var scope = JavaScriptHandleScope.Enter(context);
      return body(this);
    }

    if (!CanExecuteSync)
    {
      throw new NotSupportedException(
          "Synchronous JavaScript runtime execution is not supported by this host."
      );
    }

    var taskContext = RuntimeTaskContext.Allocate(this, js => body(js), CancellationToken.None);
    var task = RuntimeTaskContext.TaskFor(taskContext);
    var error = context.Api->ExecuteRuntimeTaskSync(
        context.RuntimeHandle,
        &InvokeScheduledRuntimeTask,
        taskContext,
        &ReleaseScheduledRuntimeTaskContext
    );
    if (error.Code != 0)
    {
      // The native runtime-task ABI owns taskContext after this call returns,
      // including failure paths where queued sync work is released during shutdown.
      JsiContext.ThrowNativeError(error, "Failed to execute JavaScript runtime task.");
    }

    var result = task.GetAwaiter().GetResult();
    return (T)result!;
  }

  private Task<object?> ScheduleCore(
      Func<JavaScriptRuntime, object?> body,
      JavaScriptTaskPriority priority,
      CancellationToken cancellationToken
  )
  {
    if (cancellationToken.IsCancellationRequested)
    {
      return Task.FromCanceled<object?>(cancellationToken);
    }

    var taskContext = RuntimeTaskContext.Allocate(this, body, cancellationToken);
    var task = RuntimeTaskContext.TaskFor(taskContext);
    var error = context.Api->ScheduleRuntimeTask(
        context.RuntimeHandle,
        ToNativePriority(priority),
        &InvokeScheduledRuntimeTask,
        taskContext,
        &ReleaseScheduledRuntimeTaskContext
    );
    if (error.Code != 0)
    {
      // The native runtime-task ABI owns taskContext after this call returns,
      // including early errors after native wraps the managed callback.
      JsiContext.ThrowNativeError(error, "Failed to schedule JavaScript runtime task.");
      return task;
    }

    return task;
  }

  private static ExpoJsiTaskPriority ToNativePriority(JavaScriptTaskPriority priority)
  {
    return priority switch
    {
      JavaScriptTaskPriority.Immediate => ExpoJsiTaskPriority.Immediate,
      JavaScriptTaskPriority.UserBlocking => ExpoJsiTaskPriority.UserBlocking,
      JavaScriptTaskPriority.Low => ExpoJsiTaskPriority.Low,
      JavaScriptTaskPriority.Idle => ExpoJsiTaskPriority.Idle,
      _ => ExpoJsiTaskPriority.Normal,
    };
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiHostFunctionStatus InvokeHostFunction(
      nint callbackContext,
      ExpoJsiRuntimeHandle runtimeHandle,
      ExpoJsiValueHandle thisValueHandle,
      ExpoJsiSlot* slots,
      uint slotCount,
      uint argumentCount,
      ExpoJsiHostFunctionResult* nativeResult
  )
  {
    HostFunctionContext? context = null;
    try
    {
      context = HostFunctionContext.FromIntPtr(callbackContext);
      var runtime = context.Runtime;
      var jsiContext = runtime.Context;
      using var scope = JavaScriptHandleScope.Enter(jsiContext);
      var thisValue = JavaScriptValueRef.FromBorrowedRoot(
          scope,
          new JavaScriptValueInner(jsiContext, thisValueHandle)
      );
      var arguments = new JavaScriptArguments(runtime, slots, slotCount, argumentCount);
      WriteResult(context.Callback(runtime, thisValue, arguments, context.Context), nativeResult);
      return ExpoJsiHostFunctionStatus.Return;
    }
    // The exception reaches JavaScript, so it is not reported here.
    catch (Exception ex)
    {
      if (context?.CreateError is { } createError)
      {
        try
        {
          nativeResult->Slot.Value = CreateThrownValue(context, createError, ex);
          nativeResult->Slot.Tag = ExpoJsiSlotTag.Value;
          return ExpoJsiHostFunctionStatus.ThrowValue;
        }
        catch (Exception factoryException)
        {
          HostFunctionContext.ReportException(factoryException);
        }
      }
      nativeResult->Error = context?.CaptureException(ex) ?? default;
      return ExpoJsiHostFunctionStatus.ThrowError;
    }
  }

  // Writes the tag last, so a result that throws leaves the slot undefined.
  private static void WriteResult(JavaScriptResult result, ExpoJsiHostFunctionResult* nativeResult)
  {
    switch (result.Tag)
    {
      case ExpoJsiSlotTag.Bool:
        nativeResult->Slot.Boolean = result.Number != 0 ? 1u : 0u;
        break;
      case ExpoJsiSlotTag.Number:
        nativeResult->Slot.Number = result.Number;
        break;
      case ExpoJsiSlotTag.String:
        ExpoJsiApi.WriteStringResult(result.Text, nativeResult);
        return;
      case ExpoJsiSlotTag.Value:
        nativeResult->Slot.Value = result.Value.Detach();
        break;
    }
    nativeResult->Slot.Tag = result.Tag;
  }

  // @ref docs/specs/host-functions-and-errors.md "Host-Function Error Factories Own No Pending Value"
  // The callback's handle scope was disposed when the try block unwound, so this scope sits
  // directly above the caller's frame and keeps scopes in stack order.
  private static ExpoJsiValueHandle CreateThrownValue(
      HostFunctionContext context,
      JavaScriptErrorFactory createError,
      Exception exception
  )
  {
    var runtime = context.Runtime;
    using var scope = JavaScriptHandleScope.Enter(runtime.Context);
    using var error = createError(runtime, exception)
        ?? throw new InvalidOperationException("The JavaScript error factory returned null.");
    return error.Detach();
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static void ReleaseHostFunctionContext(nint callbackContext)
  {
    try
    {
      HostFunctionContext.Release(callbackContext);
    }
    catch (Exception ex)
    {
      HostFunctionContext.ReportException(ex);
    }
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiValueResult GetHostObjectProperty(
      nint callbackContext,
      ExpoJsiRuntimeHandle runtimeHandle,
      byte* name,
      int nameLength
  )
  {
    try
    {
      var context = HostObjectContext.FromIntPtr(callbackContext);
      var runtime = context.Runtime;
      var propertyName = HostObjectContext.DecodePropertyName(name, nameLength);
      using var scope = JavaScriptHandleScope.Enter(runtime.Context);
      using var result = context.Descriptor.Get(
          runtime,
          propertyName,
          context.Descriptor.State
      );
      return new ExpoJsiValueResult(1, result.Detach(), default);
    }
    catch (Exception ex)
    {
      return new ExpoJsiValueResult(0, 0, HostObjectContext.CaptureException(ex));
    }
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiError SetHostObjectProperty(
      nint callbackContext,
      ExpoJsiRuntimeHandle runtimeHandle,
      byte* name,
      int nameLength,
      ExpoJsiValueHandle valueHandle
  )
  {
    try
    {
      var context = HostObjectContext.FromIntPtr(callbackContext);
      var setter = context.Descriptor.Set;
      if (setter is null)
      {
        return new ExpoJsiError(101, null, 0, 0, null);
      }

      var runtime = context.Runtime;
      var propertyName = HostObjectContext.DecodePropertyName(name, nameLength);
      using var scope = JavaScriptHandleScope.Enter(runtime.Context);
      var value = JavaScriptValueRef.FromBorrowedRoot(
          scope,
          new JavaScriptValueInner(runtime.Context, valueHandle)
      );
      setter(runtime, propertyName, value, context.Descriptor.State);
      return default;
    }
    catch (Exception ex)
    {
      return HostObjectContext.CaptureException(ex);
    }
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiPropertyNamesResult GetHostObjectPropertyNames(
      nint callbackContext,
      ExpoJsiRuntimeHandle runtimeHandle
  )
  {
    try
    {
      var context = HostObjectContext.FromIntPtr(callbackContext);
      var names = context.Descriptor.GetPropertyNames?.Invoke(context.Descriptor.State) ?? [];
      return HostObjectContext.CreatePropertyNamesResult(names);
    }
    catch (Exception ex)
    {
      return new ExpoJsiPropertyNamesResult(
          0,
          null,
          0,
          0,
          null,
          HostObjectContext.CaptureException(ex)
      );
    }
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static void ReleaseHostObjectContext(nint callbackContext)
  {
    try
    {
      HostObjectContext.Release(callbackContext);
    }
    catch (Exception ex)
    {
      Console.Error.WriteLine(ex);
    }
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static void InvokeScheduledRuntimeTask(nint taskContext)
  {
    RuntimeTaskContext.FromIntPtr(taskContext).Invoke();
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static void ReleaseScheduledRuntimeTaskContext(nint taskContext)
  {
    RuntimeTaskContext.Release(taskContext);
  }

  private sealed class RuntimeTaskContext
  {
    private readonly JavaScriptRuntime runtime;
    private readonly Func<JavaScriptRuntime, object?> body;
    private readonly CancellationToken cancellationToken;
    private readonly TaskCompletionSource<object?> completion =
      new(TaskCreationOptions.RunContinuationsAsynchronously);

    private RuntimeTaskContext(
        JavaScriptRuntime runtime,
        Func<JavaScriptRuntime, object?> body,
        CancellationToken cancellationToken
    )
    {
      this.runtime = runtime;
      this.body = body;
      this.cancellationToken = cancellationToken;
    }

    public Task<object?> Task => completion.Task;

    public static nint Allocate(
        JavaScriptRuntime runtime,
        Func<JavaScriptRuntime, object?> body,
        CancellationToken cancellationToken
    )
    {
      var handle = GCHandle.Alloc(new RuntimeTaskContext(runtime, body, cancellationToken));
      return GCHandle.ToIntPtr(handle);
    }

    public static RuntimeTaskContext FromIntPtr(nint pointer)
    {
      return (RuntimeTaskContext)GCHandle.FromIntPtr(pointer).Target!;
    }

    public static Task<object?> TaskFor(nint pointer)
    {
      return FromIntPtr(pointer).Task;
    }

    public static void Release(nint pointer)
    {
      if (pointer == 0)
      {
        return;
      }

      var handle = GCHandle.FromIntPtr(pointer);
      if (handle.Target is RuntimeTaskContext context)
      {
        context.FaultIfReleasedBeforeRunning();
      }
      handle.Free();
    }

    public void Invoke()
    {
      if (cancellationToken.IsCancellationRequested)
      {
        completion.TrySetCanceled(cancellationToken);
        return;
      }

      try
      {
        using var scope = JavaScriptHandleScope.Enter(runtime.Context);
        completion.TrySetResult(body(runtime));
      }
      catch (Exception ex)
      {
        completion.TrySetException(ex);
      }
    }

    private void FaultIfReleasedBeforeRunning()
    {
      if (completion.Task.IsCompleted)
      {
        return;
      }

      completion.TrySetException(new ObjectDisposedException(
          nameof(JavaScriptRuntime),
          "Scheduled JavaScript runtime work was released before it ran."
      ));
    }
  }
}
