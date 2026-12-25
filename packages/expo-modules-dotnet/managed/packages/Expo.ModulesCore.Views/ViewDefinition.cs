using Expo.JSI;

namespace Expo.ModulesCore.Views;

/// <summary>One prop of a view: its JavaScript name, its decoder, and its reset to the default.</summary>
public sealed record ViewPropDefinition<TProps>(
    string Name,
    Func<TProps, JavaScriptValue, JavaScriptRuntime, DotnetRuntimeContext, TProps> Decode,
    Func<TProps, TProps, TProps> Reset);

/// <summary>One [JS] method of a view.</summary>
public sealed record ViewFunctionDefinition(
    string Name,
    uint RequiredArgumentCount,
    JavaScriptHostFunction Callback);

/// <summary>Everything the host needs to register and create one view. Generated code creates it.</summary>
public abstract class ViewDefinition(
    string componentName,
    string viewName,
    IReadOnlyList<string> propNames,
    IReadOnlyList<string> eventNames,
    IReadOnlyList<ViewFunctionDefinition> functions,
    Type viewType)
{
  /// <summary>The name that React Native registers the component under. It is unique in the app.</summary>
  public string ComponentName { get; } = componentName;

  public string ViewName { get; } = viewName;

  public IReadOnlyList<string> PropNames { get; } = propNames;

  public IReadOnlyList<string> EventNames { get; } = eventNames;

  public IReadOnlyList<ViewFunctionDefinition> Functions { get; } = functions;

  public bool IsContentIsland { get; } = typeof(IContentIslandView).IsAssignableFrom(viewType);

  public bool SizesToContent { get; } = typeof(ISelfSizingView).IsAssignableFrom(viewType);

  internal abstract ExpoView CreateView(DotnetRuntimeContext context);

  internal abstract object CreateProps();

  internal abstract object SetProp(
      object props, int index, JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context);
}

public sealed class ViewDefinition<TView, TProps>(
    string componentName,
    string viewName,
    Func<DotnetRuntimeContext, TView> createView,
    IReadOnlyList<ViewPropDefinition<TProps>> props,
    IReadOnlyList<string> eventNames,
    IReadOnlyList<ViewFunctionDefinition> functions)
    : ViewDefinition(
        componentName, viewName, [.. props.Select(prop => prop.Name)], eventNames, functions, typeof(TView))
    where TView : ExpoView<TProps>
    where TProps : class, new()
{
  private static readonly TProps Defaults = new();

  internal override ExpoView CreateView(DotnetRuntimeContext context) => createView(context);

  internal override object CreateProps() => Defaults;

  internal override object SetProp(
      object current, int index, JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    var prop = props[index];
    // React sends null for a removed prop.
    return value.IsNullish
        ? prop.Reset((TProps)current, Defaults)
        : prop.Decode((TProps)current, value, runtime, context);
  }
}

/// <summary>
/// The views of the app. The generated host fills it once, before the native host reads it.
/// </summary>
public sealed class ViewComponentRegistry
{
  private readonly List<ViewDefinition> definitions = [];

  internal IReadOnlyList<ViewDefinition> Definitions => definitions;

  public void Add(ViewDefinition definition)
  {
    ArgumentNullException.ThrowIfNull(definition);
    if (definitions.Any(existing => existing.ComponentName == definition.ComponentName))
    {
      throw new InvalidOperationException(
          $"The view component '{definition.ComponentName}' is registered more than once.");
    }
    definitions.Add(definition);
  }
}
