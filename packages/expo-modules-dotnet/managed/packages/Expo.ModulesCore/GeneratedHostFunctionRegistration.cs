using Expo.JSI;

namespace Expo.ModulesCore;

public sealed class GeneratedHostFunctionRegistration : IDisposable
{
  // One reference, so a call that runs while another thread disposes the registration sees the
  // callback with its state, or nothing.
  private volatile Target? target;

  internal GeneratedHostFunctionRegistration(
      DotnetRuntimeContext runtimeContext,
      JavaScriptTypedHostFunction callback,
      object callbackState)
  {
    ArgumentNullException.ThrowIfNull(runtimeContext);
    ArgumentNullException.ThrowIfNull(callback);
    ArgumentNullException.ThrowIfNull(callbackState);

    RuntimeContext = runtimeContext;
    target = new Target(callback, callbackState);
  }

  public DotnetRuntimeContext RuntimeContext { get; }

  public object CallbackState => ActiveTarget.CallbackState;

  private Target ActiveTarget =>
      target ?? throw new ObjectDisposedException(typeof(DotnetRuntimeContext).FullName);

  internal JavaScriptResult Invoke(
      JavaScriptRuntime runtime,
      JavaScriptValueRef thisValue,
      JavaScriptArguments arguments
  )
  {
    var active = ActiveTarget;
    var previousContext = GeneratedFunction.SetCurrentRuntimeContext(RuntimeContext);
    try
    {
      return active.Callback(runtime, thisValue, arguments, active.CallbackState);
    }
    finally
    {
      GeneratedFunction.SetCurrentRuntimeContext(previousContext);
    }
  }

  public void Dispose() => target = null;

  private sealed class Target(JavaScriptTypedHostFunction callback, object callbackState)
  {
    public JavaScriptTypedHostFunction Callback { get; } = callback;
    public object CallbackState { get; } = callbackState;
  }
}
