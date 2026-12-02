using System.Diagnostics.CodeAnalysis;
using Expo.JSI.Internal;

namespace Expo.JSI;

/// <summary>
/// Owns a JavaScript object value handle.
/// </summary>
/// <remarks>
/// Methods on this type return owned wrappers. Dispose every returned value/object wrapper when it
/// is no longer needed. Use scoped refs when temporary traversal should avoid disposable
/// intermediates.
/// </remarks>
public sealed class JavaScriptObject : IJavaScriptValueRepresentable, IDisposable
{
  private readonly JsiContext context;
  private ExpoJsiValueHandle handle;

  internal JavaScriptObject(JsiContext context, ExpoJsiValueHandle handle)
  {
    this.context = context;
    this.handle = handle;
  }

  private JavaScriptObjectInner Inner
  {
    get
    {
      ThrowIfDisposed();
      return new JavaScriptObjectInner(context, handle);
    }
  }

  /// <summary>
  /// Sets a property to an existing JavaScript value.
  /// </summary>
  /// <remarks>
  /// This method borrows <paramref name="value" /> for the duration of the call. Ownership of
  /// <paramref name="value" /> stays with the caller.
  /// </remarks>
  public void SetProperty(string name, JavaScriptValue value)
  {
    ArgumentNullException.ThrowIfNull(value);
    Inner.SetProperty(name, value.Handle);
  }

  /// <summary>
  /// Gets a property as an owned JavaScript value.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller.
  /// </remarks>
  public JavaScriptValue GetProperty(string name) =>
    JavaScriptValue.FromOwnedHandle(context, Inner.GetProperty(name));

  /// <summary>
  /// Gets this object's own property names as managed strings.
  /// </summary>
  public IReadOnlyList<string> GetOwnPropertyNames() => Inner.GetOwnPropertyNames();

  public void SetNativeState<TState>(TState state)
      where TState : class, IJavaScriptNativeState<TState>
  {
    var registration = context.NativeStates.Register(state);
    try
    {
      Inner.SetNativeState(registration);
    }
    catch
    {
      context.NativeStates.Release(registration.Token);
      NativeStateRegistry.ReleaseContext(registration.ReleaseContext);
      throw;
    }
  }

  public TState GetNativeState<TState>()
      where TState : class, IJavaScriptNativeState<TState>
  {
    var result = Inner.GetNativeState(TState.TypeId.Value);
    if (!result.HasValue)
    {
      throw new InvalidOperationException(
          $"NativeState entry for {typeof(TState).Name} is missing."
      );
    }
    return context.NativeStates.Resolve<TState>(result.Token);
  }

  public bool TryGetNativeState<TState>([NotNullWhen(true)] out TState? state)
      where TState : class, IJavaScriptNativeState<TState>
  {
    var result = Inner.GetNativeState(TState.TypeId.Value);
    if (!result.HasValue)
    {
      state = null;
      return false;
    }
    return context.NativeStates.TryResolve(result.Token, out state);
  }

  public void ClearNativeState<TState>()
      where TState : class, IJavaScriptNativeState<TState>
  {
    Inner.ClearNativeState(TState.TypeId.Value);
  }

  /// <summary>
  /// Clones this object as an owned JavaScript value handle.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed independently. Disposing it does
  /// not dispose this object wrapper.
  /// </remarks>
  public JavaScriptValue AsValue() =>
    JavaScriptValue.FromOwnedHandle(context, Inner.AsValue());

  // @ref docs/specs/managed-jsi-wrappers.md "Object Wrappers Retain In One Step"
  /// <summary>
  /// Creates a second owned wrapper for the same JavaScript object.
  /// </summary>
  /// <remarks>
  /// Each wrapper owns its own handle and must be disposed independently. Disposing one does not
  /// affect the other. Call this with runtime access, for example before the first <c>await</c> of
  /// an async method, to keep an object past the call that received it.
  /// </remarks>
  public JavaScriptObject Retain() => new(context, Inner.AsValue());

  /// <summary>Creates an opaque weak reference to this JavaScript object.</summary>
  /// <remarks>
  /// This operation requires an active access frame for this object's originating runtime. The
  /// returned wrapper is owned by the caller and must be disposed. It neither keeps the JavaScript
  /// object alive nor transfers ownership of this object wrapper.
  /// </remarks>
  /// <exception cref="ObjectDisposedException">
  /// Thrown when this object wrapper has already been disposed.
  /// </exception>
  public JavaScriptWeakObject CreateWeak()
  {
    ThrowIfDisposed();
    JavaScriptHandleScope.CurrentFor(context);
    return new JavaScriptWeakObject(context, Inner.CreateWeak());
  }

  /// <summary>
  /// Tells the JavaScript runtime that this object keeps <paramref name="byteCount" /> bytes of
  /// native memory alive. A later call replaces the amount.
  /// </summary>
  /// <remarks>
  /// This operation requires an active access frame for this object's originating runtime on the
  /// calling thread. The runtime may ignore the amount, for example an amount that is too large or
  /// a host runtime that does not track external memory; that is not an error. The call creates,
  /// retains, and releases no value handle.
  /// </remarks>
  /// <exception cref="ObjectDisposedException">
  /// Thrown when this object wrapper has already been disposed.
  /// </exception>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when <paramref name="byteCount" /> is negative.
  /// </exception>
  /// <exception cref="InvalidOperationException">
  /// Thrown when the calling thread has no active access frame for this object's runtime.
  /// </exception>
  public void SetExternalMemoryPressure(long byteCount)
  {
    ThrowIfDisposed();
    ArgumentOutOfRangeException.ThrowIfNegative(byteCount);
    // @ref docs/specs/managed-jsi-wrappers.md "Object Wrapper Reports External Memory Pressure"
    JavaScriptHandleScope.CurrentFor(context);
    Inner.SetExternalMemoryPressure((ulong)byteCount);
  }

  /// <summary>
  /// Releases the owned native object value handle.
  /// </summary>
  public void Dispose()
  {
    var value = Interlocked.Exchange(ref handle, IntPtr.Zero);
    if (value != 0)
    {
      unsafe
      {
        context.Api->ReleaseValueHandle(context.RuntimeHandle, value);
      }
    }
  }

  private void ThrowIfDisposed()
  {
    ObjectDisposedException.ThrowIf(handle == 0, this);
  }
}
