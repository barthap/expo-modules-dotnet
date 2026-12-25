using Expo.ModulesCore.Views;
using Microsoft.UI.Composition;
using WinRT;

namespace Expo.ModulesCore.Windows;

/// <summary>A native view that draws with composition visuals. It can have React children.</summary>
/// <remarks>React Native Windows mounts React children into the visual of this view.</remarks>
public abstract class ExpoCompositionView<TProps> : ExpoView<TProps>
    where TProps : class, new()
{
  private readonly UIThreadContext uiContext = UIThreadContext.ForCurrentThread();

  protected sealed override SynchronizationContext UISynchronizationContext => uiContext;

  /// <summary>Creates the visual of this view. It is called once, before the first props.</summary>
  /// <remarks>Sizes of a visual are in physical pixels: scale the layout by its scale factor.</remarks>
  protected abstract ContainerVisual CreateVisual(Compositor compositor);

  protected sealed override nint CreateNativeContent(nint compositor)
  {
    var visual = CreateVisual(MarshalInspectable<Compositor>.FromAbi(compositor));
    return MarshalInspectable<Visual>.FromManaged(visual);
  }
}
