using Expo.ModulesCore;
using Expo.ModulesCore.Views;
using Expo.ModulesCore.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExampleModule;

public sealed record ExampleSliderProps
{
  public string? Header { get; init; }

  public double Value { get; init; }

  public double Maximum { get; init; } = 100;

  public bool Enabled { get; init; } = true;
}

/// <summary>Shows a WinUI slider. The control gives the view its height.</summary>
[ExpoView]
public sealed partial class ExampleSliderView : ExpoXamlView<ExampleSliderProps>, ISelfSizingView
{
  private readonly Slider slider = new() { MinWidth = 240 };
  private bool updatingProps;

  [Event]
  public partial Func<double, Task> OnValueChange { get; }

  [JS]
  public double GetValue() => slider.Value;

  [JS]
  public void Reset() => slider.Value = 0;

  protected override FrameworkElement CreateElement()
  {
    slider.ValueChanged += (_, args) =>
    {
      if (!updatingProps)
      {
        _ = OnValueChange(args.NewValue);
      }
    };
    return slider;
  }

  protected override void DidUpdateProps(ViewPropsDiff<ExampleSliderProps> diff)
  {
    updatingProps = true;
    if (diff.Changed(props => props.Header))
    {
      slider.Header = diff.NewProps.Header;
    }
    if (diff.Changed(props => props.Maximum))
    {
      slider.Maximum = diff.NewProps.Maximum;
    }
    if (diff.Changed(props => props.Value))
    {
      slider.Value = diff.NewProps.Value;
    }
    slider.IsEnabled = diff.NewProps.Enabled;
    updatingProps = false;
  }
}
