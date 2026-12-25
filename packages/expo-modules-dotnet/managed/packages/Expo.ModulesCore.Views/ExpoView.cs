using System.ComponentModel;
using Expo.JSI;

namespace Expo.ModulesCore.Views;

/// <summary>The size of a view in density-independent pixels, and the scale of its surface.</summary>
public readonly record struct ViewLayout(float Width, float Height, float PointScaleFactor);

/// <summary>
/// A view that hosts a content island, such as a XAML control. A view without this interface
/// supplies a composition visual.
/// </summary>
public interface IContentIslandView;

/// <summary>
/// A view that supplies its own size to the layout engine through
/// <see cref="ExpoView.SetContentSize"/>. It is a leaf: it cannot have React children.
/// </summary>
public interface ISelfSizingView;

/// <summary>The calls that a view makes to its native host.</summary>
internal interface IViewHost
{
  void DispatchEvent(
      DotnetRuntimeContext context,
      string eventName,
      Func<JavaScriptRuntime, JavaScriptValue>? createPayload);

  void SetContentSize(float width, float height);

  void Release();
}

/// <summary>
/// The platform-neutral base of a native view. Author views on a platform base class instead.
/// </summary>
/// <remarks>
/// The host creates, updates, and disposes a view on the UI thread, and [JS] methods run there too.
/// Events can be emitted on any thread.
/// </remarks>
public abstract class ExpoView
{
  private readonly object gate = new();
  private DotnetRuntimeContext? runtimeContext;
  private IViewHost? host;
  private bool disposed;

  /// <summary>The React tag of this view, or 0 before it is attached.</summary>
  public int NativeTag { get; private set; }

  /// <summary>The runtime context that owns this view. It is not available in the constructor.</summary>
  protected DotnetRuntimeContext RuntimeContext =>
      runtimeContext ?? throw new InvalidOperationException("The view is not attached to a runtime.");

  internal DotnetRuntimeContext? AttachedContext => runtimeContext;

  /// <summary>The context that runs work on the UI thread of this view.</summary>
  protected internal abstract SynchronizationContext UISynchronizationContext { get; }

  /// <summary>Creates the native content and returns one owned COM reference to it.</summary>
  protected internal abstract nint CreateNativeContent(nint compositor);

  internal abstract void ApplyProps(object props);

  /// <summary>Prepares the UI thread before the first view of a class exists.</summary>
  /// <remarks>
  /// Generated code calls the method of the most derived class. A platform base class hides this one
  /// when its views need a UI framework, because field initializers run before its constructor.
  /// </remarks>
  [EditorBrowsable(EditorBrowsableState.Never)]
  public static void PrepareUIThread()
  {
  }

  /// <summary>Called on the UI thread after each layout change.</summary>
  protected virtual void OnLayout(ViewLayout layout)
  {
  }

  /// <summary>Called once on the UI thread when React removes the view.</summary>
  protected virtual void OnDispose()
  {
  }

  /// <summary>Sends the size of the content to the layout engine. See <see cref="ISelfSizingView"/>.</summary>
  protected void SetContentSize(float width, float height)
  {
    if (this is not ISelfSizingView)
    {
      throw new InvalidOperationException($"{GetType().Name} must implement {nameof(ISelfSizingView)}.");
    }
    lock (gate)
    {
      host?.SetContentSize(width, height);
    }
  }

  internal void Attach(DotnetRuntimeContext context, IViewHost viewHost, int tag)
  {
    runtimeContext = context;
    host = viewHost;
    NativeTag = tag;
    ViewInstances.For(context).Add(this);
  }

  internal void Layout(ViewLayout layout) => OnLayout(layout);

  internal void DisposeFromHost()
  {
    IViewHost? releasedHost;
    lock (gate)
    {
      if (disposed)
      {
        return;
      }
      disposed = true;
      releasedHost = host;
      host = null;
    }

    if (runtimeContext is not null)
    {
      ViewInstances.For(runtimeContext).Remove(this);
    }
    try
    {
      OnDispose();
    }
    finally
    {
      releasedHost?.Release();
    }
  }

  // Events of a disposed view are dropped, because a view can finish work after React removes it.
  internal void DispatchEvent(string eventName, Func<JavaScriptRuntime, JavaScriptValue>? createPayload)
  {
    lock (gate)
    {
      host?.DispatchEvent(RuntimeContext, eventName, createPayload);
    }
  }

  // The four entries that generated [JS] glue uses. Each runs the authored method on the UI thread.
  public Task InvokeOnUIAsync(Action body) =>
      InvokeOnUITaskAsync(() =>
      {
        body();
        return Task.FromResult(true);
      });

  public Task<T> InvokeOnUIAsync<T>(Func<T> body) =>
      InvokeOnUITaskAsync(() => Task.FromResult(body()));

  public Task InvokeOnUITaskAsync(Func<Task> body) =>
      InvokeOnUITaskAsync(async () =>
      {
        await body();
        return true;
      });

  public Task<T> InvokeOnUITaskAsync<T>(Func<Task<T>> body)
  {
    var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
    UISynchronizationContext.Post(
        async _ =>
        {
          try
          {
            if (disposed)
            {
              throw new InvalidOperationException($"The view '{GetType().Name}' is no longer mounted.");
            }
            completion.TrySetResult(await RunOnUI(body));
          }
          catch (OperationCanceledException exception)
          {
            completion.TrySetCanceled(exception.CancellationToken);
          }
          catch (Exception exception)
          {
            completion.TrySetException(exception);
          }
        },
        null);
    return completion.Task;
  }

  // Authored code sees the UI context, so an await in it continues on the UI thread.
  internal T RunOnUI<T>(Func<T> body)
  {
    var previous = SynchronizationContext.Current;
    SynchronizationContext.SetSynchronizationContext(UISynchronizationContext);
    try
    {
      return body();
    }
    finally
    {
      SynchronizationContext.SetSynchronizationContext(previous);
    }
  }
}

/// <summary>A native view with one immutable props record.</summary>
public abstract class ExpoView<TProps> : ExpoView
    where TProps : class, new()
{
  private bool hasProps;

  /// <summary>The current props. They hold the default values before the first update.</summary>
  public TProps Props { get; private set; } = new();

  /// <summary>
  /// Called on the UI thread after React changes props, and once for a new view before it is shown.
  /// </summary>
  protected abstract void DidUpdateProps(ViewPropsDiff<TProps> diff);

  internal sealed override void ApplyProps(object props)
  {
    var next = (TProps)props;
    var diff = new ViewPropsDiff<TProps>(Props, next, !hasProps);
    if (hasProps && ReferenceEquals(Props, next))
    {
      return;
    }
    hasProps = true;
    Props = next;
    DidUpdateProps(diff);
  }
}
