using System.Numerics;
using Expo.ModulesCore;
using Expo.ModulesCore.Views;
using Expo.ModulesCore.Windows;
using Microsoft.UI.Composition;
using Color = Windows.UI.Color;

namespace ExampleModule;

public enum ExampleCardShape
{
  Rounded,
  Square,
}

public sealed record ExampleGradientStop(string Color, double Position);

public sealed record ExampleCardProps
{
  public ExampleCardShape Shape { get; init; } = ExampleCardShape.Rounded;

  public double Radius { get; init; } = 16;

  public IReadOnlyList<ExampleGradientStop> Gradient { get; init; } =
      [new("#2563EB", 0), new("#9333EA", 1)];
}

public sealed record ExamplePropsEvent(IReadOnlyList<string> Changed, bool Initial);

/// <summary>Draws a gradient card with composition visuals. It shows its React children on top.</summary>
[ExpoView]
public sealed partial class ExampleCardView : ExpoCompositionView<ExampleCardProps>
{
  private Compositor? compositor;
  private SpriteVisual? visual;
  private CompositionLinearGradientBrush? brush;
  private CompositionRoundedRectangleGeometry? clip;

  /// <summary>Tells JavaScript which props the last update changed.</summary>
  [Event]
  public partial Func<ExamplePropsEvent, Task> OnPropsUpdate { get; }

  /// <summary>Spins the gradient once and returns the new angle in degrees.</summary>
  [JS]
  public async Task<double> SpinAsync(double degrees)
  {
    var target = brush!.RotationAngleInDegrees + (float)degrees;
    var animation = compositor!.CreateScalarKeyFrameAnimation();
    animation.InsertKeyFrame(1, target);
    animation.Duration = TimeSpan.FromMilliseconds(400);
    var finished = new TaskCompletionSource();
    var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
    batch.Completed += (_, _) => finished.TrySetResult();
    brush.StartAnimation(nameof(brush.RotationAngleInDegrees), animation);
    batch.End();
    await finished.Task;
    brush.RotationAngleInDegrees = target;
    return target;
  }

  protected override ContainerVisual CreateVisual(Compositor compositor)
  {
    this.compositor = compositor;
    brush = compositor.CreateLinearGradientBrush();
    brush.CenterPoint = new Vector2(0.5f, 0.5f);
    brush.MappingMode = CompositionMappingMode.Relative;
    clip = compositor.CreateRoundedRectangleGeometry();
    visual = compositor.CreateSpriteVisual();
    visual.Brush = brush;
    visual.Clip = compositor.CreateGeometricClip(clip);
    return visual;
  }

  protected override void DidUpdateProps(ViewPropsDiff<ExampleCardProps> diff)
  {
    var changed = new List<string>();
    if (diff.Changed(props => props.Gradient))
    {
      changed.Add("gradient");
      brush!.ColorStops.Clear();
      foreach (var stop in diff.NewProps.Gradient)
      {
        brush.ColorStops.Add(compositor!.CreateColorGradientStop((float)stop.Position, ParseColor(stop.Color)));
      }
    }
    if (diff.Changed(props => props.Shape) | diff.Changed(props => props.Radius))
    {
      changed.Add("corners");
      UpdateCorners(layout.PointScaleFactor);
    }
    _ = OnPropsUpdate(new ExamplePropsEvent(changed, diff.IsInitial));
  }

  private ViewLayout layout = new(0, 0, 1);

  protected override void OnLayout(ViewLayout layout)
  {
    this.layout = layout;
    var size = new Vector2(layout.Width, layout.Height) * layout.PointScaleFactor;
    visual!.Size = size;
    clip!.Size = size;
    UpdateCorners(layout.PointScaleFactor);
  }

  protected override void OnDispose()
  {
    brush?.Dispose();
    clip?.Dispose();
  }

  private void UpdateCorners(float scale)
  {
    var radius = Props.Shape == ExampleCardShape.Square ? 0 : (float)Props.Radius * scale;
    clip!.CornerRadius = new Vector2(radius);
  }

  private static Color ParseColor(string value)
  {
    var rgb = Convert.ToUInt32(value.TrimStart('#'), 16);
    return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
  }
}
