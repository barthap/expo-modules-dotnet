using System.Globalization;
using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  private static bool IsDelegateType(ITypeSymbol typeSymbol) => typeSymbol.TypeKind == TypeKind.Delegate;

  // TODO(ref)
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
}
