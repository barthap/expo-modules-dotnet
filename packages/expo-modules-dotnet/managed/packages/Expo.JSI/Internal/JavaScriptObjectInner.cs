using System.Text;
using Expo.JSI.Interop;

namespace Expo.JSI.Internal;

internal readonly unsafe struct JavaScriptObjectInner
{
  public JavaScriptObjectInner(JsiContext context, ExpoJsiValueHandle handle)
  {
    Context = context;
    Handle = handle;
  }

  public JsiContext Context { get; }
  public ExpoJsiValueHandle Handle { get; }

  public void SetProperty(string name, ExpoJsiValueHandle value)
  {
    ArgumentNullException.ThrowIfNull(name);
    JavaScriptBorrowGuard.ThrowIfBorrowed(Context);
    var nameBytes = Encoding.UTF8.GetBytes(name);
    var error = Context.Api->SetObjectProperty(
        Context.RuntimeHandle,
        Handle,
        nameBytes,
        value
    );
    Context.ThrowIfError(error, "Failed to set JavaScript object property.");
  }

  public ExpoJsiValueHandle GetProperty(string name)
  {
    ArgumentNullException.ThrowIfNull(name);
    JavaScriptBorrowGuard.ThrowIfBorrowed(Context);
    var nameBytes = Encoding.UTF8.GetBytes(name);
    var result = Context.Api->GetObjectProperty(
        Context.RuntimeHandle,
        Handle,
        nameBytes
    );
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to get JavaScript object property.");
    }
    return result.Value;
  }

  public IReadOnlyList<string> GetOwnPropertyNames()
  {
    JavaScriptBorrowGuard.ThrowIfBorrowed(Context);
    var result = Context.Api->GetObjectOwnPropertyNames(Context.RuntimeHandle, Handle);
    try
    {
      if (!result.IsOk)
      {
        JsiContext.ThrowNativeError(
            result.Error,
            "Failed to get JavaScript object property names."
        );
      }

      var names = new string[result.Count];
      for (var index = 0; index < result.Count; index++)
      {
        names[index] = Encoding.UTF8.GetString(
            new ReadOnlySpan<byte>(result.Names[index].Data, result.Names[index].Length)
        );
      }

      return names;
    }
    finally
    {
      if (result.ReleaseContext != 0 && result.Release is not null)
      {
        result.Release(result.ReleaseContext);
      }
    }
  }

  public unsafe void SetNativeState(NativeStateRegistry.NativeStateRegistration registration)
  {
    var error = Context.Api->SetObjectNativeState(
        Context.RuntimeHandle,
        Handle,
        registration.Token,
        registration.ReleaseContext,
        &NativeStateRegistry.ReleaseNativeState
    );
    Context.ThrowIfError(error, "Failed to set JavaScript object native state.");
  }

  public ExpoJsiNativeStateResult GetNativeState(ulong typeId)
  {
    var result = Context.Api->GetObjectNativeState(Context.RuntimeHandle, Handle, typeId);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to get JavaScript object native state.");
    }
    return result;
  }

  public void ClearNativeState(ulong typeId)
  {
    var error = Context.Api->ClearObjectNativeState(Context.RuntimeHandle, Handle, typeId);
    Context.ThrowIfError(error, "Failed to clear JavaScript object native state.");
  }

  public void SetExternalMemoryPressure(ulong amount)
  {
    var error = Context.Api->SetObjectExternalMemoryPressure(Context.RuntimeHandle, Handle, amount);
    Context.ThrowIfError(error, "Failed to set JavaScript object external memory pressure.");
  }

  public ExpoJsiValueHandle AsValue()
  {
    var result = Context.Api->RetainValueAs(
        Context.RuntimeHandle,
        Handle,
        ExpoJsiValueExpectation.Object
    );
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to retain JavaScript object value.");
    }
    return result.Value;
  }

  public ExpoJsiWeakObjectHandle CreateWeak()
  {
    var result = Context.Api->CreateWeakObject(Context.RuntimeHandle, Handle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript weak object.");
    }
    return result.WeakObject;
  }
}
