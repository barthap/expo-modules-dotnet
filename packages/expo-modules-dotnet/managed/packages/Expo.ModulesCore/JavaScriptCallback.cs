using Expo.JSI;

namespace Expo.ModulesCore;

internal interface IRuntimeContextRetainedCallback
{
  void DisposeFromRuntimeContext();
}

public sealed class JavaScriptCallback<TResult> : IDisposable
{
  private readonly JavaScriptCallback<ValueTuple, TResult> inner;

  private JavaScriptCallback(JavaScriptCallback<ValueTuple, TResult> inner)
  {
    this.inner = inner;
  }

  public static JavaScriptCallback<TResult> FromFunction(
      DotnetRuntimeContext context,
      JavaScriptFunction function,
      Func<JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TResult> decodeResult)
  {
    return new(JavaScriptCallback<ValueTuple, TResult>.FromFunction(
        context,
        function,
        static (_, _, _) => [],
        decodeResult
    ));
  }

  internal static JavaScriptCallback<TResult> FromOwnedFunction(
      DotnetRuntimeContext context,
      JavaScriptFunction function,
      Func<JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TResult> decodeResult)
  {
    return new(JavaScriptCallback<ValueTuple, TResult>.FromOwnedFunction(
        context,
        function,
        static (_, _, _) => [],
        decodeResult
    ));
  }

  public TResult Invoke() => inner.Invoke(default);

  /// <summary>
  /// Calls the function and returns a task for its result. See
  /// <see cref="JavaScriptCallback{TArgs, TResult}.InvokeAndAwaitAsync"/>.
  /// </summary>
  public Task<TResult> InvokeAndAwaitAsync() => inner.InvokeAndAwaitAsync(default);

  public Task<TResult> InvokeAsync(CancellationToken cancellationToken = default) =>
      inner.InvokeAsync(default, cancellationToken);

  public void Dispose() => inner.Dispose();
}

public sealed class JavaScriptCallback<TArgs, TResult> : IDisposable, IRuntimeContextRetainedCallback
    where TArgs : struct
{
  private readonly DotnetRuntimeContext context;
  private readonly JavaScriptFunction function;
  private readonly Func<TArgs, JavaScriptRuntime, DotnetRuntimeContext, JavaScriptValue[]> encodeArgs;
  private readonly Func<JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TResult> decodeResult;
  private const string RuntimeContextDisposedMessage = "The JavaScript runtime context has been disposed.";

  private bool disposed;
  private volatile bool runtimeContextDisposed;
  private CancellationTokenSource? teardown;
  private int tornDown;

  private JavaScriptCallback(
      DotnetRuntimeContext context,
      JavaScriptFunction function,
      Func<TArgs, JavaScriptRuntime, DotnetRuntimeContext, JavaScriptValue[]> encodeArgs,
      Func<JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TResult> decodeResult)
  {
    this.context = context;
    this.function = function;
    this.encodeArgs = encodeArgs;
    this.decodeResult = decodeResult;
  }

  public static JavaScriptCallback<TArgs, TResult> FromFunction(
      DotnetRuntimeContext context,
      JavaScriptFunction function,
      Func<TArgs, JavaScriptRuntime, DotnetRuntimeContext, JavaScriptValue[]> encodeArgs,
      Func<JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TResult> decodeResult)
  {
    ArgumentNullException.ThrowIfNull(function);
    using var functionValue = function.AsValue();
    return FromOwnedFunction(context, functionValue.AsFunction(), encodeArgs, decodeResult);
  }

  internal static JavaScriptCallback<TArgs, TResult> FromOwnedFunction(
      DotnetRuntimeContext context,
      JavaScriptFunction function,
      Func<TArgs, JavaScriptRuntime, DotnetRuntimeContext, JavaScriptValue[]> encodeArgs,
      Func<JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TResult> decodeResult)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(function);
    ArgumentNullException.ThrowIfNull(encodeArgs);
    ArgumentNullException.ThrowIfNull(decodeResult);
    return context.RegisterRetainedCallback(new JavaScriptCallback<TArgs, TResult>(
        context,
        function,
        encodeArgs,
        decodeResult
    ));
  }

  public TResult Invoke(TArgs args)
  {
    ThrowIfDisposed();
    if (context.Runtime.HasExclusiveRuntimeAccess)
    {
      // Synchronous callback parameters are commonly invoked while a generated module host function
      // is still on the JS stack. In that case the retained JS function can be called directly:
      // scheduling a sync hop back onto the same runtime is unnecessary and can deadlock on React
      // Native's RuntimeScheduler-backed CallInvoker.
      return InvokeCore(args, context.Runtime);
    }

    if (!context.Runtime.CanExecuteSync)
    {
      throw new NotSupportedException(
          "Synchronous JavaScript callback invocation is not supported by this host."
      );
    }

    return context.Runtime.Execute(runtime => InvokeCore(args, runtime));
  }

  public Task<TResult> InvokeAsync(TArgs args, CancellationToken cancellationToken = default)
  {
    ThrowIfDisposed();
    return context.Runtime.ExecuteAsync(
        runtime => InvokeCore(args, runtime),
        cancellationToken: cancellationToken
    );
  }

  /// <summary>
  /// Calls the function and returns a task for its result. When the function returns a thenable, the
  /// task completes when it settles; a rejection faults it with <see cref="JavaScriptException"/>.
  /// </summary>
  /// <remarks>
  /// With runtime access the call runs inline; without it, the call is scheduled through the owning
  /// runtime and the method never blocks. It never throws: every failure faults the task. Context
  /// teardown faults a pending task with <see cref="InvalidOperationException"/>; an explicit
  /// <see cref="Dispose"/> does not. Continuations of a task that completes later run asynchronously,
  /// without runtime access.
  /// </remarks>
  public Task<TResult> InvokeAndAwaitAsync(TArgs args)
  {
    try
    {
      ThrowIfDisposed();
      var runtime = context.Runtime;
      if (runtime.HasExclusiveRuntimeAccess)
      {
        return CallAndAwait(args, runtime);
      }

      return runtime.ExecuteAsync(scheduled => CallAndAwait(args, scheduled)).Unwrap();
    }
    catch (Exception exception)
    {
      return Task.FromException<TResult>(exception);
    }
  }

  public void Dispose()
  {
    if (disposed)
    {
      return;
    }

    disposed = true;
    function.Dispose();
  }

  void IRuntimeContextRetainedCallback.DisposeFromRuntimeContext()
  {
    // @ref docs/specs/modules-core-callbacks.md "Task Delegates Await Returned Thenables"
    // Cancel first: a callback that was disposed explicitly can still have a pending await, and the
    // disposed check below returns early for it.
    Interlocked.Exchange(ref tornDown, 1);
    Volatile.Read(ref teardown)?.Cancel();
    if (disposed)
    {
      return;
    }

    runtimeContextDisposed = true;
    disposed = true;
    function.Dispose();
  }

  private TResult InvokeCore(TArgs args, JavaScriptRuntime runtime)
  {
    ThrowIfDisposed();
    var encodedArgs = encodeArgs(args, runtime, context);
    try
    {
      using var result = function.Call(encodedArgs);
      return decodeResult(result, runtime, context);
    }
    finally
    {
      foreach (var encodedArg in encodedArgs)
      {
        encodedArg.Dispose();
      }
    }
  }

  private Task<TResult> CallAndAwait(TArgs args, JavaScriptRuntime runtime)
  {
    ThrowIfDisposed();
    var encodedArgs = encodeArgs(args, runtime, context);
    JavaScriptValue result;
    try
    {
      result = function.Call(encodedArgs);
    }
    finally
    {
      foreach (var encodedArg in encodedArgs)
      {
        encodedArg.Dispose();
      }
    }

    // AwaitAsync does not take ownership of the result.
    using (result)
    {
      return FaultOnTeardown(runtime.AwaitAsync(result, DecodeFulfilment, TeardownToken()));
    }
  }

  // The decoder takes an owned value, as in InvokeCore, so the public FromFunction signature stays.
  private TResult DecodeFulfilment(JavaScriptRuntime runtime, JavaScriptValueRef value)
  {
    // tornDown is set first by every teardown, also for a callback that was disposed explicitly,
    // which leaves runtimeContextDisposed unset.
    if (Volatile.Read(ref tornDown) != 0)
    {
      throw new InvalidOperationException(RuntimeContextDisposedMessage);
    }

    using var owned = value.Retain();
    return decodeResult(owned, runtime, context);
  }

  // One token source per callback that awaits, created on first use. Teardown can run before the
  // source exists, so a new source checks the flag after it is published. Both sides use full
  // fences, so at least one of them sees the other.
  private CancellationToken TeardownToken()
  {
    var source = Volatile.Read(ref teardown);
    if (source is null)
    {
      var created = new CancellationTokenSource();
      source = Interlocked.CompareExchange(ref teardown, created, null) ?? created;
      if (!ReferenceEquals(source, created))
      {
        created.Dispose();
      }
    }

    if (Volatile.Read(ref tornDown) != 0)
    {
      source.Cancel();
    }
    return source.Token;
  }

  // A cancellation by the teardown token is the context teardown; the caller sees it as such.
  private static Task<TResult> FaultOnTeardown(Task<TResult> awaited)
  {
    if (awaited.IsCompleted && !awaited.IsCanceled)
    {
      return awaited;
    }

    var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
    awaited.ContinueWith(
        static (task, state) =>
        {
          var target = (TaskCompletionSource<TResult>)state!;
          if (task.IsCanceled)
          {
            target.TrySetException(new InvalidOperationException(RuntimeContextDisposedMessage));
          }
          else if (task.IsFaulted)
          {
            target.TrySetException(task.Exception!.InnerExceptions);
          }
          else
          {
            target.TrySetResult(task.Result);
          }
        },
        completion,
        CancellationToken.None,
        TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);
    return completion.Task;
  }

  private void ThrowIfDisposed()
  {
    if (runtimeContextDisposed)
    {
      throw new InvalidOperationException(RuntimeContextDisposedMessage);
    }

    ObjectDisposedException.ThrowIf(disposed, this);
  }
}
