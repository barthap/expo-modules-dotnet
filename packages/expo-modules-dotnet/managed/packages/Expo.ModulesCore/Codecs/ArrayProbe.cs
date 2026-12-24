using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

// @ref docs/specs/modules-core-codecs.md "Union Cases Are Tested Before They Are Attempted"
// The Array.isArray function that the list and tuple tests of a generated union call. The runtime
// context owns one. The first test reads the function from the globals and keeps it, so every later
// test is one call. A function that is replaced after that read is not seen, as the typed array
// probes do not see a replaced global. Without an Array.isArray function the test passes for the
// life of the context, and the codec decides.
//
// Every member runs with runtime access, on the thread that runs JavaScript, so the probe takes no
// lock.
internal sealed class ArrayProbe : IDisposable
{
  private JavaScriptFunction? isArray;
  private bool read;
  private bool disposed;

  // False only when Array.isArray says that the value is not an array. The list and tuple codecs
  // accept only a value for which the JSI isArray is true, and Array.isArray is true for each such
  // value, so a refusal here never refuses a value that the codec takes.
  internal bool IsArray(JavaScriptValueRef value, JavaScriptRuntime runtime)
  {
    ObjectDisposedException.ThrowIf(disposed, this);
    if (!read)
    {
      Fill(runtime);
    }

    if (isArray is not { } function)
    {
      return true;
    }

    using var candidate = value.Retain();
    using var verdict = function.Call(candidate);
    return !verdict.IsBool || verdict.AsBool();
  }

  public void Dispose()
  {
    if (disposed)
    {
      return;
    }

    disposed = true;
    var current = isArray;
    isArray = null;
    current?.Dispose();
  }

  // The read runs JavaScript (property getters), which can start another test with this probe. The
  // read that ends first is kept, and the other one lets its function go, so the probe holds one
  // function. A failed read holds nothing and leaves the probe unread.
  private void Fill(JavaScriptRuntime runtime)
  {
    var found = Read(runtime);
    if (disposed || read)
    {
      found?.Dispose();
      ObjectDisposedException.ThrowIf(disposed, this);
      return;
    }

    isArray = found;
    read = true;
  }

  private static JavaScriptFunction? Read(JavaScriptRuntime runtime)
  {
    using var global = runtime.Global();
    using var arrayValue = global.GetProperty("Array");
    if (!arrayValue.IsFunction)
    {
      return null;
    }

    using var array = arrayValue.AsObject();
    return TypedArrayCodecCore.TryGetFunction(array, "isArray");
  }
}
