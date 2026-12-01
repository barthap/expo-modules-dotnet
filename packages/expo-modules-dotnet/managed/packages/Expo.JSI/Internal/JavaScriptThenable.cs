namespace Expo.JSI.Internal;

// @ref docs/specs/promises.md "JavaScript Thenables Complete Managed Tasks"
// The JavaScript await rule, built from existing ABI entries: then is read once, and a then that is
// a function receives two host functions over one shared state.
internal static class JavaScriptThenable
{
  public static Task<T> Await<T>(
      JavaScriptRuntime runtime,
      JavaScriptValue value,
      Func<JavaScriptRuntime, JavaScriptValueRef, T> onFulfilled,
      CancellationToken cancellationToken)
  {
    if (cancellationToken.IsCancellationRequested)
    {
      return Task.FromCanceled<T>(cancellationToken);
    }

    try
    {
      if (value.Kind is not (JavaScriptValueKind.Object or JavaScriptValueKind.Function or JavaScriptValueKind.ArrayBuffer))
      {
        return Task.FromResult(onFulfilled(runtime, value.Ref));
      }

      using var receiver = value.AsObject();
      // The only read of then. A getter can return a different value or throw the next time.
      using var thenValue = receiver.GetProperty("then");
      if (!thenValue.IsFunction)
      {
        return Task.FromResult(onFulfilled(runtime, value.Ref));
      }

      using var then = thenValue.AsFunction();
      return Subscribe(runtime, receiver, then, onFulfilled, cancellationToken);
    }
    catch (Exception exception)
    {
      return Task.FromException<T>(exception);
    }
  }

  private static Task<T> Subscribe<T>(
      JavaScriptRuntime runtime,
      JavaScriptObject receiver,
      JavaScriptFunction then,
      Func<JavaScriptRuntime, JavaScriptValueRef, T> onFulfilled,
      CancellationToken cancellationToken)
  {
    var state = new JavaScriptThenableState<T>(onFulfilled);
    JavaScriptFunction? fulfil = null;
    JavaScriptFunction? reject = null;
    try
    {
      fulfil = runtime.CreateHostFunction("onFulfilled", 1, Fulfil<T>, state, ReleaseState<T>);
      // A failed creation runs the disposer, which counts as the release of that function.
      reject = runtime.CreateHostFunction("onRejected", 1, Reject<T>, state, ReleaseState<T>);
    }
    catch (Exception exception)
    {
      fulfil?.Dispose();
      state.Fail(exception);
      return state.Task;
    }

    using (fulfil)
    using (reject)
    {
      state.Register(cancellationToken);
      try
      {
        using var ignored = then.CallWithThis(receiver, fulfil, reject);
      }
      catch (Exception exception)
      {
        // A then that called resolve before it threw has already settled; Fail reads nothing then.
        state.Fail(exception);
      }
    }

    return state.Task;
  }

  private static JavaScriptValue Fulfil<T>(
      JavaScriptRuntime runtime, JavaScriptValueRef thisValue, JavaScriptArguments arguments, object context)
  {
    var state = (JavaScriptThenableState<T>)context;
    if (arguments.Count == 0)
    {
      using var undefined = runtime.CreateUndefined();
      state.Fulfil(runtime, undefined.Ref);
    }
    else
    {
      state.Fulfil(runtime, arguments.GetValue(0));
    }
    // The host functions never throw to JavaScript, so the promise that then returns never rejects.
    return runtime.CreateUndefined();
  }

  private static JavaScriptValue Reject<T>(
      JavaScriptRuntime runtime, JavaScriptValueRef thisValue, JavaScriptArguments arguments, object context)
  {
    var state = (JavaScriptThenableState<T>)context;
    if (arguments.Count == 0)
    {
      using var undefined = runtime.CreateUndefined();
      state.Reject(undefined.Ref);
    }
    else
    {
      state.Reject(arguments.GetValue(0));
    }
    return runtime.CreateUndefined();
  }

  // Runs on the thread that releases the callback context and must not enter JSI.
  private static void ReleaseState<T>(object context) => ((JavaScriptThenableState<T>)context).Release();
}

// The state that both host functions share. It is the shared, idempotent ownership policy that the
// owned callback-state overload asks for when one state backs several host functions.
internal sealed class JavaScriptThenableState<T>
{
  internal const string ReleasedBeforeSettlement =
      "The JavaScript runtime released the thenable callbacks before the thenable settled.";

  private readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
  private readonly Func<JavaScriptRuntime, JavaScriptValueRef, T> onFulfilled;
  private CancellationTokenRegistration registration;
  private int settled;
  private int releases;

  public JavaScriptThenableState(Func<JavaScriptRuntime, JavaScriptValueRef, T> onFulfilled)
  {
    this.onFulfilled = onFulfilled;
  }

  public Task<T> Task => completion.Task;

  public void Register(CancellationToken cancellationToken)
  {
    if (cancellationToken.CanBeCanceled)
    {
      registration = cancellationToken.Register(
          static (state, token) => ((JavaScriptThenableState<T>)state!).Cancel(token), this);
    }
  }

  public void Fulfil(JavaScriptRuntime runtime, JavaScriptValueRef value)
  {
    if (!TryTake())
    {
      return;
    }
    try
    {
      completion.TrySetResult(onFulfilled(runtime, value));
    }
    catch (Exception exception)
    {
      completion.TrySetException(exception);
    }
  }

  public void Reject(JavaScriptValueRef reason)
  {
    if (!TryTake())
    {
      return;
    }
    try
    {
      completion.TrySetException(JavaScriptRejection.ToException(reason));
    }
    catch (Exception exception)
    {
      completion.TrySetException(exception);
    }
  }

  public void Fail(Exception exception)
  {
    if (TryTake())
    {
      completion.TrySetException(exception);
    }
  }

  // Runs on the canceling thread and does not enter JSI.
  public void Cancel(CancellationToken cancellationToken)
  {
    if (Interlocked.Exchange(ref settled, 1) == 0)
    {
      completion.TrySetCanceled(cancellationToken);
    }
  }

  // Each host function releases once. The first release only counts; the second faults an
  // unsettled await, which covers runtime teardown and a thenable that JavaScript collects.
  public void Release()
  {
    if (Interlocked.Increment(ref releases) == 2)
    {
      Fail(new InvalidOperationException(ReleasedBeforeSettlement));
    }
  }

  // One atomic exchange decides which caller settles. Only that caller reads a settlement value,
  // so a second resolve decodes nothing and leaks no leaf.
  private bool TryTake()
  {
    if (Interlocked.Exchange(ref settled, 1) != 0)
    {
      return false;
    }
    registration.Dispose();
    return true;
  }
}
