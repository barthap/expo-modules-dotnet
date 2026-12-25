using Microsoft.UI.Dispatching;

namespace Expo.ModulesCore.Windows;

// Posts work to the UI thread and stays the current context in it, so every await in view code
// continues on the UI thread.
internal sealed class UIThreadContext : SynchronizationContext
{
  private readonly DispatcherQueue queue;

  private UIThreadContext(DispatcherQueue queue)
  {
    this.queue = queue;
  }

  public static UIThreadContext ForCurrentThread() =>
      new(DispatcherQueue.GetForCurrentThread()
          ?? throw new InvalidOperationException("A view must be created on a UI thread."));

  public override void Post(SendOrPostCallback callback, object? state)
  {
    var posted = queue.TryEnqueue(() =>
    {
      var previous = Current;
      SetSynchronizationContext(this);
      try
      {
        callback(state);
      }
      finally
      {
        SetSynchronizationContext(previous);
      }
    });
    if (!posted)
    {
      throw new InvalidOperationException("The UI thread of the view has ended.");
    }
  }

  public override SynchronizationContext CreateCopy() => this;
}
