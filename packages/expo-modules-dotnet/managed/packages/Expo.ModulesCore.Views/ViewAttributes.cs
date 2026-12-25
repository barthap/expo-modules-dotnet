namespace Expo.ModulesCore.Views;

/// <summary>Marks a sealed partial <see cref="ExpoView{TProps}"/> class as a native view.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ExpoViewAttribute : Attribute
{
  public ExpoViewAttribute()
  {
  }

  public ExpoViewAttribute(string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    Name = name;
  }

  /// <summary>The JavaScript view name. The default is the class name.</summary>
  public string? Name { get; }
}

/// <summary>
/// Lists the native views that an <see cref="ExpoModuleAttribute"/> class owns. The first view is
/// the default view of the module.
/// </summary>
/// <remarks>
/// Views are platform code. Put this attribute on a partial declaration of the module that only the
/// platform build compiles, so the module itself stays portable.
/// </remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ExpoViewsAttribute(params Type[] views) : Attribute
{
  public Type[] Views { get; } = views;
}
