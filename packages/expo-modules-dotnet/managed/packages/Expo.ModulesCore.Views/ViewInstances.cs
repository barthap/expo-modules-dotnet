using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Expo.ModulesCore.Views;

// The attached views of one runtime context by React tag. Tags are unique in one React instance
// only, so there is no process-wide map.
internal sealed class ViewInstances
{
  private static readonly ConditionalWeakTable<DotnetRuntimeContext, ViewInstances> PerContext = new();

  private readonly ConcurrentDictionary<int, ExpoView> views = new();

  public static ViewInstances For(DotnetRuntimeContext context) =>
      PerContext.GetValue(context, static _ => new ViewInstances());

  public void Add(ExpoView view) => views[view.NativeTag] = view;

  public void Remove(ExpoView view) =>
      views.TryRemove(new KeyValuePair<int, ExpoView>(view.NativeTag, view));

  public ExpoView? Find(int tag) => views.GetValueOrDefault(tag);
}
