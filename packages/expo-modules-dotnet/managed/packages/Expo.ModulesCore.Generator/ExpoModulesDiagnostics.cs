using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

internal static class ExpoModulesDiagnostics
{
  public static readonly DiagnosticDescriptor UnsupportedParameterType = new(
      id: "EXPOJSI001",
      title: "Unsupported Expo module parameter type",
      messageFormat: "Parameter '{0}' on '{1}' uses unsupported type '{2}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedReturnType = new(
      id: "EXPOJSI002",
      title: "Unsupported Expo module return type",
      messageFormat: "Method '{0}' uses unsupported return type '{1}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedModuleConstructor = new(
      id: "EXPOJSI003",
      title: "Unsupported Expo module constructor",
      messageFormat: "Module '{0}' must have a public or internal parameterless constructor or a constructor accepting DotnetRuntimeContext",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedJSMethodShape = new(
      id: "EXPOJSI004",
      title: "Unsupported Expo module method shape",
      messageFormat: "Method '{0}' cannot be exported to JavaScript because it is {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateJavaScriptFunctionName = new(
      id: "EXPOJSI005",
      title: "Duplicate Expo module JavaScript function name",
      messageFormat: "Module '{0}' exports duplicate JavaScript function name '{1}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateModuleName = new(
      id: "EXPOJSI006",
      title: "Duplicate Expo module name",
      messageFormat: "Multiple Expo modules export module name '{0}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedRecordField = new(
      id: "EXPOJSI007",
      title: "Unsupported Expo record field",
      messageFormat: "Record '{0}' field '{1}' {2}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedCallbackCodec = new(
      id: "EXPOJSI008",
      title: "Unsupported JavaScript callback codec",
      messageFormat: "Callback parameter '{0}' on '{1}' uses unsupported callback type '{2}'. Callback argument and result types need codecs, and JavaScriptCallback arguments must use ValueTuple shapes. For a plain callback, use an Action or Func parameter.",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidEventName = new(
      id: "EXPOJSI009",
      title: "Invalid Expo module event name",
      messageFormat: "Module '{0}' declares {1} event name '{2}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidObservingHook = new(
      id: "EXPOJSI010",
      title: "Invalid Expo module observing hook",
      messageFormat: "Module '{0}' has invalid {1} observing hook '{2}': {3}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidLifecycleHook = new(
      id: "EXPOJSI011",
      title: "Invalid Expo module lifecycle hook",
      messageFormat: "Module '{0}' has invalid {1} lifecycle hook '{2}': {3}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor AsyncSpanParameter = new(
      id: "EXPOJSI012",
      title: "Async Expo module methods cannot borrow spans",
      messageFormat: "Method '{0}' parameter '{1}' uses '{2}', which is supported only by synchronous Expo module methods",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor MultipleSpanParameters = new(
      id: "EXPOJSI013",
      title: "Expo module method has multiple span parameters",
      messageFormat: "Method '{0}' declares multiple span parameters ({1}); at most one Span<byte> or ReadOnlySpan<byte> parameter is supported",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedJSPropertyShape = new(
      id: "EXPOJSI014",
      title: "Unsupported Expo module property shape",
      messageFormat: "Property '{0}' cannot be exported to JavaScript because it is {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedJSPropertyType = new(
      id: "EXPOJSI015",
      title: "Unsupported Expo module property type",
      messageFormat: "Property '{0}' uses unsupported type '{1}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateJavaScriptMemberName = new(
      id: "EXPOJSI016",
      title: "Duplicate Expo module JavaScript member name",
      messageFormat: "Module '{0}' exports duplicate JavaScript member name '{1}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor ReservedObservingPropertyName = new(
      id: "EXPOJSI017",
      title: "Reserved Expo module property name",
      messageFormat: "Property '{0}' cannot be exported to JavaScript because '{1}' is a reserved observing hook name",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedEventProperty = new(
      id: "EXPOJSI018",
      title: "Unsupported Expo module event property",
      messageFormat: "Module '{0}' event property '{1}' is unsupported because it is {2}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedEventPayload = new(
      id: "EXPOJSI019",
      title: "Unsupported Expo module event payload",
      messageFormat: "Module '{0}' event property '{1}' uses unsupported payload type '{2}': {3}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateEventName = new(
      id: "EXPOJSI020",
      title: "Duplicate Expo module event name",
      messageFormat: "Module '{0}' event property '{1}' resolves to duplicate event name '{2}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidSharedObjectDeclaration = new(
      id: "EXPOJSI021",
      title: "Invalid Expo shared object declaration",
      messageFormat: "Shared object class '{0}' is invalid: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidSharedObjectConstructor = new(
      id: "EXPOJSI022",
      title: "Invalid Expo shared object constructor",
      messageFormat: "Shared object class '{0}' has an invalid [JS] constructor: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedSharedObjectUsage = new(
      id: "EXPOJSI023",
      title: "Unsupported Expo shared object usage",
      messageFormat: "'{0}' cannot be exported to JavaScript: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidSharedObjectOwnership = new(
      id: "EXPOJSI024",
      title: "Invalid Expo shared object class ownership",
      messageFormat: "Shared object class '{0}' has invalid ownership or naming: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidSharedObjectMemberName = new(
      id: "EXPOJSI025",
      title: "Invalid Expo shared object member name",
      messageFormat: "Shared object class '{0}' JavaScript member name '{1}' is {2}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedSharedObjectEventProperty = new(
      id: "EXPOJSI026",
      title: "Unsupported Expo shared object event property",
      messageFormat: "Shared object class '{0}' event property '{1}' is unsupported because it is {2}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedSharedObjectEventPayload = new(
      id: "EXPOJSI027",
      title: "Unsupported Expo shared object event payload",
      messageFormat: "Shared object class '{0}' event property '{1}' uses unsupported payload type '{2}': {3}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateSharedObjectEventName = new(
      id: "EXPOJSI028",
      title: "Duplicate Expo shared object event name",
      messageFormat: "Shared object class '{0}' event property '{1}' resolves to duplicate event name '{2}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidUnionDeclaration = new(
      id: "EXPOJSI029",
      title: "Invalid union declaration",
      messageFormat: "Union '{0}' is invalid: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidUnionCase = new(
      id: "EXPOJSI030",
      title: "Invalid union case",
      messageFormat: "Type '{0}' is not a valid case of union '{1}': {2}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateUnionPayload = new(
      id: "EXPOJSI031",
      title: "Duplicate union payload",
      messageFormat: "Union '{0}' cases '{1}' and '{2}' have the same payload type '{3}'",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnreachableUnionCase = new(
      id: "EXPOJSI032",
      title: "Unreachable union case",
      messageFormat: "Union '{0}' case '{1}' is unreachable: case '{2}' declared before it always takes its values first",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidEnumJavaScriptValue = new(
      id: "EXPOJSI033",
      title: "Invalid enum JavaScript value",
      messageFormat: "Enum '{0}' member '{1}' has an invalid JavaScript value: {2}{3}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor DuplicateEnumJavaScriptValue = new(
      id: "EXPOJSI034",
      title: "Duplicate enum JavaScript value",
      messageFormat: "Enum '{0}' members '{1}' and '{2}' both cross to JavaScript as \"{3}\"{4}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor ConstantNotExported = new(
      id: "EXPOJSI036",
      title: "Constant property is not exported",
      messageFormat: "Property '{0}' is marked [Constant] but is not exported as a [JS] property: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor ConstantWithSetter = new(
      id: "EXPOJSI037",
      title: "Constant property has a setter",
      messageFormat: "Property '{0}' is marked [Constant] but has a public or internal setter, so JavaScript could assign it",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedConstantType = new(
      id: "EXPOJSI038",
      title: "Unsupported constant property type",
      messageFormat: "Property '{0}' is marked [Constant] but its type '{1}' {2}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor AliasedStringEnumMember = new(
      id: "EXPOJSI035",
      title: "Aliased string enum member",
      messageFormat: "Enum '{0}' members '{1}' and '{2}' have the same value {3}, so a string enum cannot tell them apart{4}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor UnsupportedCallbackDelegate = new(
      id: "EXPOJSI040",
      title: "Unsupported JavaScript callback delegate",
      messageFormat: "Callback parameter '{0}' on '{1}' uses unsupported delegate type '{2}': {3}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor CallbackDelegateInUnsupportedPosition = new(
      id: "EXPOJSI041",
      title: "JavaScript callback delegate in an unsupported position",
      messageFormat: "'{0}' uses delegate type '{1}' as {2}. A JavaScript callback delegate is supported only as the type of a method or constructor parameter, optionally nullable.",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidTuple = new(
      id: "EXPOJSI039",
      title: "Tuple cannot cross to JavaScript",
      messageFormat: "Tuple '{0}' cannot cross to JavaScript: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );

  public static readonly DiagnosticDescriptor InvalidView = new(
      id: "EXPOJSI042",
      title: "Invalid Expo view",
      messageFormat: "Expo view '{0}' is invalid: {1}",
      category: "Expo.ModulesCore",
      defaultSeverity: DiagnosticSeverity.Error,
      isEnabledByDefault: true
  );
}
