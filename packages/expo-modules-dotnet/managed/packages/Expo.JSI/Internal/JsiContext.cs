using Expo.JSI.Interop;

namespace Expo.JSI.Internal;

internal readonly unsafe struct JsiContext
{
  public JsiContext(ExpoJsiApi* api, ExpoJsiRuntimeHandle runtimeHandle)
      : this(api, runtimeHandle, new NativeStateRegistry())
  {
    NativeMutableBufferDispatch.SetDefault(api);
  }

  private JsiContext(
      ExpoJsiApi* api,
      ExpoJsiRuntimeHandle runtimeHandle,
      NativeStateRegistry nativeStates)
  {
    Api = api;
    RuntimeHandle = runtimeHandle;
    NativeStates = nativeStates;
  }

  public ExpoJsiApi* Api { get; }
  public ExpoJsiRuntimeHandle RuntimeHandle { get; }
  public NativeStateRegistry NativeStates { get; }

  internal bool IsSameRuntime(JsiContext other) =>
      Api == other.Api && RuntimeHandle == other.RuntimeHandle;

  public void ThrowIfError(ExpoJsiError error, string fallback)
  {
    if (error.Code != 0)
    {
      ThrowNativeError(error, fallback);
    }
  }

  public static void ThrowNativeError(ExpoJsiError error, string fallback)
  {
    var code = error.Code;
    var message = error.GetMessageAndRelease();
    // @ref docs/specs/runtime-and-abi.md "ABI Entries Report JavaScript Exceptions Distinctly"
    // Only this code means that JavaScript threw. Its message is the thrown message as is, also when
    // it is empty, so the fallback never replaces it.
    if (code == ExpoJsiErrorCodes.JavaScriptException)
    {
      throw new JavaScriptException(message);
    }
    if (string.IsNullOrEmpty(message))
    {
      message = fallback;
    }
    throw new InvalidOperationException($"Native JSI error {code}: {message}");
  }
}
