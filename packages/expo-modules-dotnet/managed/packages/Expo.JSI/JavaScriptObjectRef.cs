using System.Diagnostics.CodeAnalysis;
using Expo.JSI.Internal;

namespace Expo.JSI;

/// <summary>
/// Scoped, non-disposable reference to a JavaScript object.
/// </summary>
/// <remarks>
/// Object refs are valid only during the active JavaScript runtime access frame. Property reads
/// return scoped value refs. Use <see cref="Retain" /> or <see cref="RetainAsValue" /> to create
/// owned wrappers that can escape the frame.
/// </remarks>
public readonly ref struct JavaScriptObjectRef
{
  private readonly JavaScriptHandleScope scope;
  private readonly JavaScriptObjectInner inner;

  private JavaScriptObjectRef(JavaScriptHandleScope scope, JavaScriptObjectInner inner)
  {
    this.scope = scope;
    this.inner = inner;
  }

  internal static JavaScriptObjectRef FromScopedHandle(
      JavaScriptHandleScope scope,
      JsiContext context,
      ExpoJsiValueHandle handle
  ) => new(scope, new JavaScriptObjectInner(context, scope.TrackValue(handle)));

  /// <summary>
  /// Gets a property as a scoped JavaScript value ref.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValueRef" /> is valid only during the same active runtime
  /// access frame.
  /// </remarks>
  public JavaScriptValueRef GetProperty(string name)
  {
    var handle = Inner.GetProperty(name);
    return JavaScriptValueRef.FromScopedHandle(Scope, Inner.Context, handle);
  }

  /// <summary>
  /// Gets this object's own property names as managed strings.
  /// </summary>
  public IReadOnlyList<string> GetOwnPropertyNames() => Inner.GetOwnPropertyNames();

  public void SetNativeState<TState>(TState state)
      where TState : class, IJavaScriptNativeState<TState>
  {
    var inner = Inner;
    var registration = inner.Context.NativeStates.Register(state);
    try
    {
      inner.SetNativeState(registration);
    }
    catch
    {
      inner.Context.NativeStates.Release(registration.Token);
      NativeStateRegistry.ReleaseContext(registration.ReleaseContext);
      throw;
    }
  }

  public TState GetNativeState<TState>()
      where TState : class, IJavaScriptNativeState<TState>
  {
    var inner = Inner;
    var result = inner.GetNativeState(TState.TypeId.Value);
    if (!result.HasValue)
    {
      throw new InvalidOperationException(
          $"NativeState entry for {typeof(TState).Name} is missing."
      );
    }
    return inner.Context.NativeStates.Resolve<TState>(result.Token);
  }

  public bool TryGetNativeState<TState>([NotNullWhen(true)] out TState? state)
      where TState : class, IJavaScriptNativeState<TState>
  {
    var inner = Inner;
    var result = inner.GetNativeState(TState.TypeId.Value);
    if (!result.HasValue)
    {
      state = null;
      return false;
    }
    return inner.Context.NativeStates.TryResolve(result.Token, out state);
  }

  public void ClearNativeState<TState>()
      where TState : class, IJavaScriptNativeState<TState>
  {
    Inner.ClearNativeState(TState.TypeId.Value);
  }

  /// <summary>
  /// Retains this object ref as an owned JavaScript object wrapper.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptObject" /> must be disposed by the caller and may outlive the
  /// current scoped ref frame.
  /// </remarks>
  public JavaScriptObject Retain()
  {
    using var value = RetainAsValue();
    return value.AsObject();
  }

  /// <summary>
  /// Retains this object ref as an owned JavaScript value wrapper.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValue" /> must be disposed by the caller and may outlive the
  /// current scoped ref frame.
  /// </remarks>
  public JavaScriptValue RetainAsValue() =>
    JavaScriptValue.FromOwnedHandle(Inner.Context, Inner.AsValue());

  internal JavaScriptObjectInner Inner
  {
    get
    {
      scope.ThrowIfEnded();
      if (inner.Handle == 0)
      {
        throw new ObjectDisposedException(nameof(JavaScriptHandleScope));
      }
      return inner;
    }
  }

  private JavaScriptHandleScope Scope
  {
    get
    {
      scope.ThrowIfEnded();
      return scope;
    }
  }
}
