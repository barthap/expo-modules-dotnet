using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Size = Windows.Foundation.Size;

namespace Expo.ModulesCore.Windows;

// Reports the size that its one child wants. A SizeChanged event is not enough for that: the island
// limits the child, so its actual size stays the same when it needs more space.
internal sealed partial class ContentSizePanel : Panel
{
  private readonly Action<Size> onContentSize;

  public ContentSizePanel(UIElement child, Action<Size> onContentSize)
  {
    this.onContentSize = onContentSize;
    Children.Add(child);
  }

  protected override Size MeasureOverride(Size availableSize)
  {
    var child = Children[0];
    child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
    var content = child.DesiredSize;
    // The height can depend on the width, for example in text that wraps. The island has no width
    // before the first layout.
    if (availableSize.Width > 0 && availableSize.Width < content.Width)
    {
      child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
      content = new Size(content.Width, child.DesiredSize.Height);
    }
    onContentSize(content);
    // The last pass must not limit the height. XAML tells the panel about a change only when the
    // desired size of the child changes, and a limited size stays at the limit.
    return child.DesiredSize;
  }

  protected override Size ArrangeOverride(Size finalSize)
  {
    Children[0].Arrange(new global::Windows.Foundation.Rect(0, 0, finalSize.Width, finalSize.Height));
    return finalSize;
  }
}
