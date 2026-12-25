using System.ComponentModel;
using Expo.ModulesCore.Views;
using Microsoft.UI.Xaml;
using WinRT;

namespace Expo.ModulesCore.Windows;

/// <summary>A native view that shows one WinUI element. It cannot have React children.</summary>
public abstract class ExpoXamlView<TProps> : ExpoView<TProps>, IContentIslandView
    where TProps : class, new()
{
  private readonly UIThreadContext uiContext = UIThreadContext.ForCurrentThread();
  private XamlIsland? island;

  /// <summary>Starts XAML, so that a view can create elements in field initializers.</summary>
  [EditorBrowsable(EditorBrowsableState.Never)]
  public static new void PrepareUIThread() => XamlRuntime.EnsureInitialized();

  protected sealed override SynchronizationContext UISynchronizationContext => uiContext;

  /// <summary>Creates the element of this view. It is called once, before the first props.</summary>
  protected abstract FrameworkElement CreateElement();

  protected sealed override nint CreateNativeContent(nint compositor)
  {
    var element = CreateElement();
    island = new XamlIsland
    {
      Content = this is ISelfSizingView
          ? new ContentSizePanel(element, size => SetContentSize((float)size.Width, (float)size.Height))
          : element,
    };
    return MarshalInspectable<Microsoft.UI.Content.ContentIsland>.FromManaged(island.ContentIsland);
  }

  /// <inheritdoc/>
  /// <remarks>An override must call the base method, which closes the XAML island.</remarks>
  protected override void OnDispose()
  {
    island?.Dispose();
    island = null;
  }
}
