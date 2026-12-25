using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  private const string ExpoViewAttributeMetadataName = "Expo.ModulesCore.Views.ExpoViewAttribute";
  private const string ExpoViewsAttributeMetadataName = "Expo.ModulesCore.Views.ExpoViewsAttribute";
  private const string ExpoViewBaseMetadataName = "Expo.ModulesCore.Views.ExpoView<TProps>";
  private const string ViewsNamespace = "global::Expo.ModulesCore.Views";

  private static readonly string[] ReservedViewPropNames = { "key", "ref", "children", "style" };

  private static ExpoDiagnosticModel CreateInvalidView(string typeName, string reason, Location? location) =>
      new(ExpoModulesDiagnostics.InvalidView.Id, location, new EquatableArray<string>(new[] { typeName, reason }));

  private static ExpoViewModel? CreateViewModel(
      GeneratorAttributeSyntaxContext context,
      CancellationToken cancellationToken)
  {
    cancellationToken.ThrowIfCancellationRequested();
    if (context.TargetSymbol is not INamedTypeSymbol type) return null;

    var location = type.Locations.FirstOrDefault();
    var diagnostics = new List<ExpoDiagnosticModel>();
    void Reject(string reason, Location? at = null) => diagnostics.Add(CreateInvalidView(type.Name, reason, at ?? location));

    var viewName = type.Name;
    if (context.Attributes[0].ConstructorArguments.Length == 1)
    {
      if (context.Attributes[0].ConstructorArguments[0].Value is string name && !string.IsNullOrWhiteSpace(name)) viewName = name;
      else Reject("its explicit JavaScript view name must be a non-empty string");
    }
    if (type.ContainingType is not null) Reject("it must be a top-level class");
    if (type.IsGenericType) Reject("it must be non-generic");
    if (!type.IsSealed) Reject("it must be sealed");
    if (context.TargetNode is not TypeDeclarationSyntax declaration || !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)) Reject("it must be partial");

    var propsType = GetViewPropsType(type);
    if (propsType is null) Reject("it must derive from a platform view base class such as ExpoCompositionView<TProps>");

    var constructorStrategy = GetConstructorStrategy(type);
    if (constructorStrategy == ExpoModuleConstructorStrategy.Unsupported) Reject("it needs a parameterless constructor or a constructor that takes a DotnetRuntimeContext");

    var isValid = diagnostics.Count == 0;
    var codecs = new ExpoCodecCollector(context.SemanticModel.Compilation.Assembly);
    var props = new List<ExpoPropertyModel>();
    var functions = new List<ExpoFunctionModel>();
    var events = GetTypedEvents(type, type.Name, diagnostics, codecs, containerReasonOverride: isValid ? null : "declared on an invalid Expo view class");
    if (isValid)
    {
      for (var index = 0; index < events.Count; index++)
      {
        if (events[index].IsDispatchable && events[index].PayloadKind is ExpoEventPayloadKind.JavaScriptValue or ExpoEventPayloadKind.ArrayBuffer)
        {
          Reject($"event '{events[index].PropertyName}' has a JavaScript-backed payload, which view events do not support", events[index].Location);
          events[index] = events[index] with { IsDispatchable = false };
        }
      }

      props = GetViewProps(type.Name, propsType!, diagnostics, codecs);
      functions = GetViewFunctions(type, diagnostics, codecs);
      foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
      {
        if (property.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == JSAttributeMetadataName))
        {
          Reject($"[JS] property '{property.Name}' is not supported. A view supports only [JS] methods", property.Locations.FirstOrDefault());
        }
      }
      ReportViewEventCollisions(type.Name, events, props, diagnostics);
    }

    var shape = new ExpoSharedObjectModel(
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString(),
        type.Name,
        type.DeclaredAccessibility == Accessibility.Public ? "public" : "internal",
        GetTypeDeclarationKind(context.TargetNode),
        viewName,
        location,
        isValid,
        null,
        new EquatableArray<ExpoEventModel>(events),
        new EquatableArray<ExpoFunctionModel>(functions),
        new EquatableArray<ExpoPropertyModel>(Array.Empty<ExpoPropertyModel>()),
        new EquatableArray<ExpoGeneratedRecordCodecModel>(codecs.Records),
        new EquatableArray<ExpoGeneratedUnionCodecModel>(codecs.Unions),
        new EquatableArray<ExpoGeneratedTupleCodecModel>(codecs.Tuples),
        new EquatableArray<ExpoGeneratedDelegateCodecModel>(codecs.Delegates),
        new EquatableArray<ExpoGeneratedEnumCodecModel>(codecs.Enums),
        new EquatableArray<ExpoDiagnosticModel>(diagnostics)
    );
    return new ExpoViewModel(
        shape,
        propsType?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? string.Empty,
        constructorStrategy == ExpoModuleConstructorStrategy.RuntimeContext,
        new EquatableArray<ExpoPropertyModel>(props)
    );
  }

  private static INamedTypeSymbol? GetViewPropsType(INamedTypeSymbol type)
  {
    for (var current = type.BaseType; current is not null; current = current.BaseType)
    {
      if (current.OriginalDefinition.ToDisplayString() == ExpoViewBaseMetadataName)
      {
        return current.TypeArguments[0] as INamedTypeSymbol;
      }
    }
    return null;
  }

  // Every public property of the props record is a prop. Its initializer is the default value.
  private static List<ExpoPropertyModel> GetViewProps(
      string viewName,
      INamedTypeSymbol propsType,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    var props = new List<ExpoPropertyModel>();
    void Reject(string reason, ISymbol symbol) =>
        diagnostics.Add(CreateInvalidView(viewName, reason, symbol.Locations.FirstOrDefault()));

    if (!propsType.IsRecord || propsType.IsValueType || !propsType.IsSealed ||
        propsType.BaseType?.SpecialType != SpecialType.System_Object)
    {
      Reject($"its props type '{propsType.Name}' must be a sealed record class with no base record", propsType);
      return props;
    }

    var names = new HashSet<string>(StringComparer.Ordinal);
    foreach (var property in propsType.GetMembers().OfType<IPropertySymbol>())
    {
      if (property.IsImplicitlyDeclared || property.IsStatic || property.DeclaredAccessibility != Accessibility.Public)
      {
        continue;
      }
      if (property.IsIndexer || property.SetMethod is not { DeclaredAccessibility: Accessibility.Public })
      {
        Reject($"prop '{property.Name}' needs a public init or set accessor", property);
        continue;
      }

      var attribute = property.GetAttributes().FirstOrDefault(item =>
          item.AttributeClass?.ToDisplayString() == JSAttributeMetadataName);
      var name = attribute is null ? LowerCamel(property.Name) : GetJavaScriptName(property.Name, attribute);
      if (ReservedViewPropNames.Contains(name))
      {
        Reject($"prop name '{name}' is reserved by React", property);
        continue;
      }
      if (!names.Add(name))
      {
        Reject($"prop name '{name}' is used more than once", property);
        continue;
      }
      if (FindDelegate(property.Type) is not null)
      {
        Reject($"prop '{property.Name}' is a delegate. Declare an [Event] property on the view instead", property);
        continue;
      }
      // React Native Windows gives custom views only JSON-like prop values, so an object with native
      // state loses its identity before it reaches the view.
      if (IsSharedObjectRelatedType(property.Type) ||
          TryFindNestedSharedObjectType(property.Type, codecs.Assembly, includeValidClasses: true, out _))
      {
        Reject($"prop '{property.Name}' is or contains a shared object, which view props do not support", property);
        continue;
      }

      var codec = GetCodecAt(property.Locations.FirstOrDefault(), property.Type, diagnostics, codecs, property.GetAttributes());
      if (codec is null || HoldsLeaves(codec))
      {
        Reject($"prop '{property.Name}' has the unsupported type '{GetDiagnosticTypeName(property.Type)}'", property);
        continue;
      }

      props.Add(new ExpoPropertyModel(
          property.Name,
          name,
          property.Locations.FirstOrDefault(),
          property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
          codec,
          HasSetter: true
      ));
    }
    return props;
  }

  // A synchronous method becomes an asynchronous function: its result settles a Promise after the
  // method ran on the UI thread. ViewHostTarget keeps which methods return a Task.
  private static List<ExpoFunctionModel> GetViewFunctions(
      INamedTypeSymbol type,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    var functions = new List<ExpoFunctionModel>();
    foreach (var function in GetFunctions(type, diagnostics, codecs, new HashSet<string>(StringComparer.Ordinal)).Functions)
    {
      if (function.Parameters.Values.Any(parameter => parameter.PassingKind != ExpoParameterPassingKind.Codec) ||
          function.ReturnPassingKind != ExpoReturnPassingKind.Codec)
      {
        diagnostics.Add(CreateInvalidView(type.Name, $"[JS] method '{function.MethodName}' uses a span, but its call crosses to the UI thread", function.Location));
        continue;
      }
      functions.Add(function);
    }
    return functions;
  }

  private static ExpoFunctionModel ToUIThreadFunction(ExpoFunctionModel function) => function.IsAsync
      ? function
      : function with
      {
        IsAsync = true,
        AsyncReturnsVoid = function.ReturnsVoid,
        AsyncResultType = function.ReturnsVoid ? string.Empty : function.ReturnCodec!.ValueTypeName,
        AsyncResultCodec = function.ReturnCodec,
      };

  private static void ReportViewEventCollisions(
      string viewName,
      List<ExpoEventModel> events,
      List<ExpoPropertyModel> props,
      List<ExpoDiagnosticModel> diagnostics)
  {
    var names = new HashSet<string>(props.Select(prop => prop.JavaScriptName), StringComparer.Ordinal);
    for (var index = 0; index < events.Count; index++)
    {
      var handlerName = "on" + UpperFirst(DefaultEventName(UpperFirst(events[index].JavaScriptName)));
      if (events[index].IsDispatchable && !names.Add(handlerName))
      {
        diagnostics.Add(CreateInvalidView(viewName, $"event prop '{handlerName}' is used more than once", events[index].Location));
        events[index] = events[index] with { IsDispatchable = false };
      }
    }
  }

  private static string UpperFirst(string value) =>
      value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value.Substring(1);

  // The type names of the [ExpoViews] list of a module, in order.
  private static EquatableArray<string> GetModuleViews(INamedTypeSymbol type)
  {
    var attribute = type.GetAttributes().FirstOrDefault(item =>
        item.AttributeClass?.ToDisplayString() == ExpoViewsAttributeMetadataName);
    return new EquatableArray<string>(attribute is null || attribute.ConstructorArguments.Length != 1
        ? Array.Empty<string>()
        : attribute.ConstructorArguments[0].Values
            .Select(value => value.Value)
            .OfType<ITypeSymbol>()
            .Select(view => view.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
  }

  // Resolves the views of each module, and reports a view that no module or two modules list.
  private static Dictionary<string, IReadOnlyList<ExpoViewModel>> ResolveModuleViews(
      IReadOnlyList<ExpoModuleModel> modules,
      IReadOnlyList<ExpoViewModel> views,
      Action<ExpoDiagnosticModel> report)
  {
    var result = new Dictionary<string, IReadOnlyList<ExpoViewModel>>(StringComparer.Ordinal);
    var viewsByType = views.ToDictionary(view => view.Shape.FullyQualifiedTypeName, StringComparer.Ordinal);
    var listed = new HashSet<string>(StringComparer.Ordinal);
    foreach (var module in modules)
    {
      var owned = new List<ExpoViewModel>();
      var names = new HashSet<string>(StringComparer.Ordinal);
      foreach (var typeName in module.Views.Values)
      {
        if (!viewsByType.TryGetValue(typeName, out var view))
        {
          report(CreateInvalidView(GetShortTypeName(typeName), $"module '{module.ModuleName}' lists it in [ExpoViews], but it is not an [ExpoView] class of this assembly", module.Location));
        }
        else if (!listed.Add(typeName))
        {
          report(CreateInvalidView(view.Shape.SimpleTypeName, "[ExpoViews] lists it more than once", module.Location));
        }
        else if (!names.Add(view.Shape.JavaScriptClassName))
        {
          report(CreateInvalidView(view.Shape.SimpleTypeName, $"module '{module.ModuleName}' has another view with the name '{view.Shape.JavaScriptClassName}'", view.Shape.Location));
        }
        else if (view.Shape.IsValid)
        {
          owned.Add(view);
        }
      }
      if (owned.Count > 0)
      {
        result[module.FullyQualifiedTypeName] = owned;
      }
    }
    foreach (var view in views.Where(view => !listed.Contains(view.Shape.FullyQualifiedTypeName)))
    {
      report(CreateInvalidView(view.Shape.SimpleTypeName, "no module lists it in [ExpoViews]", view.Shape.Location));
    }
    return result;
  }

  private static string GetViewIdentifier(ExpoModuleModel module, ExpoViewModel view) =>
      $"{SanitizeIdentifier(module.ModuleName)}_{SanitizeIdentifier(view.Shape.JavaScriptClassName)}";

  private static string GetViewFunctionName(ExpoModuleModel module, ExpoViewModel view, ExpoFunctionModel function) =>
      $"View_{GetViewIdentifier(module, view)}_{SanitizeIdentifier(function.JavaScriptName)}";

  private static void EmitViewRegistration(
      StringBuilder builder,
      IEnumerable<(ExpoModuleModel Module, ExpoViewModel View)> views)
  {
    builder.AppendLine();
    builder.AppendLine("  /// <summary>Registers the native views of this assembly. The generated host calls it before the runtime starts.</summary>");
    builder.AppendLine($"  public static void RegisterViews({ViewsNamespace}.ViewComponentRegistry registry)");
    builder.AppendLine("  {");
    builder.AppendLine("    global::System.ArgumentNullException.ThrowIfNull(registry);");
    foreach (var (module, view) in views)
    {
      builder.AppendLine($"    registry.Add(ViewDefinition_{GetViewIdentifier(module, view)});");
    }
    builder.AppendLine("  }");
  }

  private static void EmitView(StringBuilder builder, ExpoModuleModel module, ExpoViewModel view)
  {
    var shape = view.Shape;
    var identifier = GetViewIdentifier(module, view);
    var events = shape.Events.Values.Where(@event => @event.IsDispatchable).ToArray();
    var propType = $"{ViewsNamespace}.ViewPropDefinition<{view.PropsTypeName}>";
    var functionType = $"{ViewsNamespace}.ViewFunctionDefinition";

    builder.AppendLine();
    builder.AppendLine($"  private static readonly {ViewsNamespace}.ViewDefinition ViewDefinition_{identifier} =");
    builder.AppendLine($"      new {ViewsNamespace}.ViewDefinition<{shape.FullyQualifiedTypeName}, {view.PropsTypeName}>(");
    builder.AppendLine($"          \"ExpoDotnet_{identifier}\",");
    builder.AppendLine($"          \"{EscapeString(shape.JavaScriptClassName)}\",");
    builder.AppendLine($"          static context => CreateView_{identifier}(context),");
    builder.AppendLine($"          new {propType}[]");
    builder.AppendLine("          {");
    foreach (var prop in view.Props.Values)
    {
      var property = EscapeIdentifier(prop.PropertyName);
      builder.AppendLine($"            new {propType}(");
      builder.AppendLine($"                \"{EscapeString(prop.JavaScriptName)}\",");
      builder.AppendLine($"                static (props, value, runtime, context) => props with {{ {property} = {prop.Codec.Expression}.Decode(value, runtime, context) }},");
      builder.AppendLine($"                static (props, defaults) => props with {{ {property} = defaults.{property} }}),");
    }
    builder.AppendLine("          },");
    builder.AppendLine($"          new string[] {{ {string.Join(", ", events.Select(@event => $"\"{EscapeString(@event.JavaScriptName)}\""))} }},");
    builder.AppendLine($"          new {functionType}[]");
    builder.AppendLine("          {");
    foreach (var function in shape.Functions.Values)
    {
      builder.AppendLine($"            new {functionType}(\"{EscapeString(function.JavaScriptName)}\", {GetRequiredParameterCount(function)}, {GetViewFunctionName(module, view, function)}),");
    }
    builder.AppendLine("          });");

    builder.AppendLine();
    builder.AppendLine($"  private static {shape.FullyQualifiedTypeName} CreateView_{identifier}(global::Expo.ModulesCore.DotnetRuntimeContext context)");
    builder.AppendLine("  {");
    builder.AppendLine($"    {shape.FullyQualifiedTypeName}.PrepareUIThread();");
    builder.AppendLine($"    var view = new {shape.FullyQualifiedTypeName}({(view.TakesRuntimeContext ? "context" : string.Empty)});");
    if (events.Length > 0)
    {
      builder.AppendLine("    view.__ExpoModulesCoreInitializeSharedObjectEvents(");
      builder.AppendLine("        context,");
      for (var index = 0; index < events.Length; index++)
      {
        var @event = events[index];
        var value = GetEventValueParameterName(@event);
        var name = EscapeString(@event.JavaScriptName);
        var expression = @event.PayloadKind == ExpoEventPayloadKind.None
            ? $"() => {ViewsNamespace}.GeneratedViews.EmitAsync(view, \"{name}\")"
            : $"{value} => {ViewsNamespace}.GeneratedViews.EmitAsync<{@event.Codec!.Expression}, {@event.PayloadTypeName}>(context, view, \"{name}\", {value})";
        builder.AppendLine($"        {expression}{(index == events.Length - 1 ? ");" : ",")}");
      }
    }
    builder.AppendLine("    return view;");
    builder.AppendLine("  }");

    foreach (var function in shape.Functions.Values)
    {
      EmitHostFunction(
          builder,
          module,
          ToUIThreadFunction(function),
          new SharedObjectHostTarget(
              GetViewFunctionName(module, view, function),
              shape.JavaScriptClassName,
              shape.FullyQualifiedTypeName,
              function.IsAsync ? "InvokeOnUITaskAsync" : "InvokeOnUIAsync"
          )
      );
    }
  }
}
