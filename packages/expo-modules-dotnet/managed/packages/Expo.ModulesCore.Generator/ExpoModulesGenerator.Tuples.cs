using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  // A ValueTuple as a value. A shape that has no clear JavaScript form reports EXPOJSI039 at the
  // position and resolves to no codec, so the position also reports its unsupported-type error.
  private static ExpoCodecDescriptor? TryGetTupleCodec(
      INamedTypeSymbol tupleType,
      IReadOnlyList<ITypeSymbol> elementTypes,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    if (GetTupleShapeRejection(tupleType, elementTypes, out _) is { } rejection)
    {
      diagnostics.Add(new ExpoDiagnosticModel(
          ExpoModulesDiagnostics.InvalidTuple.Id,
          codecs.UseSite,
          new EquatableArray<string>(new[] { tupleType.ToDisplayString(), rejection })
      ));
    }

    return null;
  }

  // The shape is checked from the symbol before any element codec resolves: arity, then names, then
  // JavaScript name collisions. Roslyn marks a name the author wrote with
  // IsExplicitlyNamedTupleElement; an unnamed element still has the Name ItemN.
  private static string? GetTupleShapeRejection(
      INamedTypeSymbol tupleType,
      IReadOnlyList<ITypeSymbol> elementTypes,
      out IReadOnlyList<string>? names)
  {
    names = null;
    if (elementTypes.Count == 0)
    {
      return "it has no elements; a tuple value needs two or more";
    }

    if (elementTypes.Count == 1)
    {
      return "it has one element; a tuple value needs two or more";
    }

    var fields = tupleType.IsTupleType ? tupleType.TupleElements : default;
    var namedCount = fields.IsDefault ? 0 : fields.Count(field => field.IsExplicitlyNamedTupleElement);
    if (namedCount == 0)
    {
      return null;
    }

    if (namedCount != elementTypes.Count)
    {
      return "it names some elements but not all; name every element to cross as an object, or none to cross as an array";
    }

    var seen = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var field in fields)
    {
      var javaScriptName = LowerCamel(field.Name);
      if (seen.TryGetValue(javaScriptName, out var first))
      {
        return $"elements '{first}' and '{field.Name}' both cross to JavaScript as \"{javaScriptName}\"";
      }

      seen.Add(javaScriptName, field.Name);
    }

    names = fields.Select(field => field.Name).ToArray();
    return null;
  }
}
