namespace Expo.ModulesCore.Views;

/// <summary>The change between two prop snapshots of one view.</summary>
public readonly struct ViewPropsDiff<TProps>
    where TProps : class
{
  internal ViewPropsDiff(TProps oldProps, TProps newProps, bool isInitial)
  {
    OldProps = oldProps;
    NewProps = newProps;
    IsInitial = isInitial;
  }

  /// <summary>The previous snapshot. The first diff holds the default props here.</summary>
  public TProps OldProps { get; }

  public TProps NewProps { get; }

  /// <summary>True for the first diff of a view. It reports every prop as changed.</summary>
  public bool IsInitial { get; }

  /// <summary>Whether the selected prop changed, for example <c>diff.Changed(p =&gt; p.Title)</c>.</summary>
  public bool Changed<T>(Func<TProps, T> selector)
  {
    ArgumentNullException.ThrowIfNull(selector);
    return IsInitial || !EqualityComparer<T>.Default.Equals(selector(OldProps), selector(NewProps));
  }
}
