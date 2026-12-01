using System.Globalization;
using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  private static bool IsDelegateType(ITypeSymbol typeSymbol) => typeSymbol.TypeKind == TypeKind.Delegate;

  // @ref docs/specs/modules-core-callbacks.md "Delegate Shapes And Positions Are Build Diagnostics"
  // The containers whose element resolves as a composite child: IReadOnlyList<T> and string-key
  // dictionaries, in either nullable form. List<T> keeps its unsupported-type diagnostic, a record,
  // a union or a tuple reports at its field, case or element, and Nullable<T> cannot hold a delegate.
  private static ITypeSymbol? FindDelegate(ITypeSymbol typeSymbol)
  {
    if (IsDelegateType(typeSymbol))
    {
      return typeSymbol;
    }
    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return null;
    }

    var definition = namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (definition == "global::System.Collections.Generic.IReadOnlyList<T>")
    {
      return FindDelegate(namedType.TypeArguments[0]);
    }
    if ((definition is "global::System.Collections.Generic.Dictionary<TKey, TValue>"
            or "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>") &&
        namedType.TypeArguments[0].SpecialType == SpecialType.System_String)
    {
      return FindDelegate(namedType.TypeArguments[1]);
    }
    return null;
  }

  private static ExpoDiagnosticModel CreateDelegatePosition(
      string memberName, ITypeSymbol delegateType, string position, Location? location) =>
      new(
          ExpoModulesDiagnostics.CallbackDelegateInUnsupportedPosition.Id,
          location,
          new EquatableArray<string>(new[] { memberName, GetDiagnosticTypeName(delegateType), position })
      );

  private const string DelegateParameterOnly = "which is supported only as a method or constructor parameter";

  // names is null for an unlabeled tuple; its elements are named Item1, Item2, and so on, as C#
  // names them.
  private static string? GetTupleDelegateRejection(IReadOnlyList<ITypeSymbol> elementTypes, IReadOnlyList<string>? names)
  {
    for (var index = 0; index < elementTypes.Count; index++)
    {
      if (FindDelegate(elementTypes[index]) is { } elementDelegate)
      {
        var elementName = names?[index] ?? $"Item{(index + 1).ToString(CultureInfo.InvariantCulture)}";
        return $"element '{elementName}' uses delegate type '{GetDiagnosticTypeName(elementDelegate)}', {DelegateParameterOnly}";
      }
    }
    return null;
  }

  // ValueTupleCodec stops at 8 elements, and Android has the same limit.
  private const int MaxDelegateParameters = 8;

  private static bool IsActionOrFunc(INamedTypeSymbol type) =>
      type.ContainingType is null &&
      type.ContainingNamespace?.ToDisplayString() == "System" &&
      type.Name is "Action" or "Func";

  private sealed class DelegateShape
  {
    public DelegateShape(ExpoDelegateFamily family, IReadOnlyList<ITypeSymbol> parameters, ITypeSymbol? result)
    {
      Family = family;
      Parameters = parameters;
      Result = result;
    }

    public ExpoDelegateFamily Family { get; }
    public IReadOnlyList<ITypeSymbol> Parameters { get; }
    // The type that the codec decodes: R for Func<..., R> and Func<..., Task<R>>, null otherwise.
    public ITypeSymbol? Result { get; }
  }

  // @ref docs/specs/modules-core-callbacks.md "Delegate Shapes And Positions Are Build Diagnostics"
  // Checked from the symbol before any codec resolves. The order is the order of the reasons in
  // the diagnostic table: delegate kind, arity, nested callbacks, ValueTask, nullable Task.
  private static string? GetDelegateShapeRejection(INamedTypeSymbol type, out DelegateShape? shape)
  {
    shape = null;
    if (!IsActionOrFunc(type))
    {
      return "it is not System.Action or System.Func";
    }

    var arguments = type.TypeArguments;
    var isAction = type.Name == "Action";
    var parameters = isAction ? arguments : arguments.RemoveAt(arguments.Length - 1);
    if (parameters.Length > MaxDelegateParameters)
    {
      return $"it has {parameters.Length.ToString(CultureInfo.InvariantCulture)} parameters and at most 8 are supported";
    }

    var declaredResult = isAction ? null : arguments[arguments.Length - 1];
    if (parameters.Any(IsCallbackType) || (declaredResult is not null && IsCallbackType(declaredResult)))
    {
      return "a callback cannot take or return another callback";
    }

    if (declaredResult is null)
    {
      shape = new DelegateShape(ExpoDelegateFamily.Void, parameters, null);
      return null;
    }

    var resultDefinition = declaredResult.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (resultDefinition is "global::System.Threading.Tasks.ValueTask" or "global::System.Threading.Tasks.ValueTask<TResult>")
    {
      return "use Task or Task<R> instead of ValueTask";
    }

    if (TryGetTaskResultType(declaredResult, out var taskResult))
    {
      if (declaredResult.NullableAnnotation == NullableAnnotation.Annotated)
      {
        return "the Task result cannot be nullable";
      }

      shape = taskResult is null
          ? new DelegateShape(ExpoDelegateFamily.Task, parameters, null)
          : new DelegateShape(ExpoDelegateFamily.TaskOfResult, parameters, taskResult);
      return null;
    }

    shape = new DelegateShape(ExpoDelegateFamily.Value, parameters, declaredResult);
    return null;
  }

  private static bool IsCallbackType(ITypeSymbol typeSymbol) =>
      IsDelegateType(typeSymbol) || IsJavaScriptCallbackType(typeSymbol);

  // The codec of a delegate parameter type, or null when the shape is rejected or a type has no
  // codec. declaredType keeps its nullable annotation: an annotated type gets the nullable codec.
  // Element codecs resolve in a fork, so a rejected delegate adds no model.
  private static ExpoCodecDescriptor? TryGetDelegateCodec(
      ITypeSymbol declaredType,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    var key = GetCodecTypeArgumentName(declaredType);
    var existing = codecs.Delegates.FirstOrDefault(model => model.DelegateTypeName == key);
    if (existing is not null)
    {
      return CallbackCodec(existing.CodecTypeName);
    }

    var delegateType = (INamedTypeSymbol)declaredType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
    if (GetDelegateShapeRejection(delegateType, out var shape) is not null)
    {
      return null;
    }

    var fork = codecs.Fork();
    var parameterCodecs = new List<ExpoCodecDescriptor>(shape!.Parameters.Count);
    foreach (var parameter in shape.Parameters)
    {
      if (AsCompositeChildCodec(GetCodec(parameter, diagnostics, fork)) is not { } parameterCodec)
      {
        return null;
      }
      parameterCodecs.Add(parameterCodec);
    }

    ExpoCodecDescriptor? resultCodec = null;
    if (shape.Result is not null)
    {
      resultCodec = AsCompositeChildCodec(GetCodec(shape.Result, diagnostics, fork));
      if (resultCodec is null)
      {
        return null;
      }
    }

    var model = new ExpoGeneratedDelegateCodecModel(
        GetDigestCodecTypeName("DelegateCodec_", key),
        key,
        shape.Family,
        declaredType.NullableAnnotation == NullableAnnotation.Annotated,
        new EquatableArray<string>(shape.Parameters.Select(GetCodecTypeArgumentName)),
        new EquatableArray<ExpoCodecDescriptor>(parameterCodecs),
        shape.Result is null ? string.Empty : GetCodecTypeArgumentName(shape.Result),
        resultCodec
    );
    codecs.Adopt(fork);
    codecs.Delegates.Add(model);
    return CallbackCodec(model.CodecTypeName);
  }

  // Why a delegate parameter has no codec. Resolves again in a throwaway fork with throwaway
  // diagnostics, so it adds no model and reports nothing twice.
  private static string GetDelegateRejection(ITypeSymbol declaredType, ExpoCodecCollector codecs)
  {
    var delegateType = (INamedTypeSymbol)declaredType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
    if (GetDelegateShapeRejection(delegateType, out var shape) is { } rejection)
    {
      return rejection;
    }

    var fork = codecs.Fork();
    var scratch = new List<ExpoDiagnosticModel>();
    var types = shape!.Result is null ? shape.Parameters : shape.Parameters.Concat(new[] { shape.Result });
    foreach (var type in types)
    {
      if (AsCompositeChildCodec(GetCodec(type, scratch, fork)) is null)
      {
        return $"type '{GetDiagnosticTypeName(type)}' has no codec";
      }
    }
    return "it has no codec";
  }

  private static ExpoDiagnosticModel CreateUnsupportedCallbackDelegate(
      IParameterSymbol parameter, string memberName, ExpoCodecCollector codecs) =>
      new(
          ExpoModulesDiagnostics.UnsupportedCallbackDelegate.Id,
          parameter.Locations.FirstOrDefault(),
          new EquatableArray<string>(new[]
          {
              parameter.Name,
              memberName,
              GetDiagnosticTypeName(parameter.Type),
              GetDelegateRejection(parameter.Type, codecs),
          })
      );
}
