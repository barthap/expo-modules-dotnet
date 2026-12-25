using Expo.JSI;
using Expo.ModulesCore.Codecs;

namespace Expo.ModulesCore.Views;

/// <summary>View glue for generated bindings.</summary>
public static class GeneratedViews
{
  // The JavaScript entry of expo-modules-dotnet reads this property.
  private const string ViewsPropertyName = "__expoDotnetViews";

  /// <summary>
  /// Describes the views of a module to JavaScript. The entry creates the React components from it.
  /// </summary>
  public static void Install(
      DotnetRuntimeContext context,
      JavaScriptObject module,
      IReadOnlyList<ViewDefinition> definitions)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(module);
    ArgumentNullException.ThrowIfNull(definitions);

    var runtime = context.Runtime;
    using var views = runtime.CreateArray((uint)definitions.Count);
    for (var index = 0; index < definitions.Count; index++)
    {
      using var view = Describe(context, runtime, definitions[index]);
      using var viewValue = view.AsValue();
      views.SetValue((uint)index, viewValue);
    }
    using var viewsValue = views.AsValue();
    module.SetProperty(ViewsPropertyName, viewsValue);
  }

  /// <summary>Finds the view of a [JS] method call from the <c>this</c> value.</summary>
  public static T ResolveReceiver<T>(
      JavaScriptValueRef thisValue, JavaScriptRuntime runtime, DotnetRuntimeContext context)
      where T : ExpoView
  {
    ArgumentNullException.ThrowIfNull(runtime);
    ArgumentNullException.ThrowIfNull(context);
    if (thisValue.IsObject)
    {
      using var receiver = thisValue.Retain();
      using var receiverObject = receiver.AsObject();
      using var tag = receiverObject.GetProperty("__nativeTag");
      if (tag.IsDouble && ViewInstances.For(context).Find((int)tag.AsDouble()) is T view)
      {
        return view;
      }
    }

    throw new InvalidOperationException(
        $"No mounted '{typeof(T).Name}' view was found for this ref. The UI thread mounts a view after "
        + "the first render, so call its methods from an event or later, not from the first effect.");
  }

  public static Task EmitAsync(ExpoView view, string eventName)
  {
    view.DispatchEvent(TopLevelEventName(eventName), null);
    return Task.CompletedTask;
  }

  /// <summary>Emits a view event. The payload is encoded later on the JavaScript thread.</summary>
  public static Task EmitAsync<TCodec, T>(
      DotnetRuntimeContext context, ExpoView view, string eventName, T payload)
      where TCodec : struct, IJavaScriptCodec<T>
  {
    view.DispatchEvent(TopLevelEventName(eventName), runtime => TCodec.Encode(payload, runtime, context));
    return Task.CompletedTask;
  }

  internal static string TopLevelEventName(string eventName) => "top" + BareEventName(eventName);

  internal static string RegistrationEventName(string eventName) => "on" + BareEventName(eventName);

  // "tap" and "onTap" both give "Tap".
  private static string BareEventName(string eventName)
  {
    var name = eventName.Length > 2 && eventName.StartsWith("on", StringComparison.Ordinal)
        && char.IsUpper(eventName[2])
            ? eventName[2..]
            : eventName;
    return char.ToUpperInvariant(name[0]) + name[1..];
  }

  private static JavaScriptObject Describe(
      DotnetRuntimeContext context, JavaScriptRuntime runtime, ViewDefinition definition)
  {
    var view = runtime.CreateObject();
    try
    {
      using var componentName = runtime.CreateString(definition.ComponentName);
      view.SetProperty("componentName", componentName);
      using var viewName = runtime.CreateString(definition.ViewName);
      view.SetProperty("viewName", viewName);

      using var attributes = runtime.CreateObject();
      using var enabled = runtime.CreateBool(true);
      foreach (var name in definition.PropNames)
      {
        attributes.SetProperty(name, enabled);
      }
      using var attributesValue = attributes.AsValue();
      view.SetProperty("validAttributes", attributesValue);

      using var events = runtime.CreateObject();
      foreach (var name in definition.EventNames)
      {
        using var eventType = runtime.CreateObject();
        using var registrationName = runtime.CreateString(RegistrationEventName(name));
        eventType.SetProperty("registrationName", registrationName);
        using var eventTypeValue = eventType.AsValue();
        events.SetProperty(TopLevelEventName(name), eventTypeValue);
      }
      using var eventsValue = events.AsValue();
      view.SetProperty("directEventTypes", eventsValue);

      using var members = runtime.CreateObject();
      foreach (var function in definition.Functions)
      {
        GeneratedFunction.DefineAsync(
            context, members, function.Name, function.RequiredArgumentCount, function.Callback, definition);
      }
      using var membersValue = members.AsValue();
      view.SetProperty("members", membersValue);
      return view;
    }
    catch
    {
      view.Dispose();
      throw;
    }
  }
}
