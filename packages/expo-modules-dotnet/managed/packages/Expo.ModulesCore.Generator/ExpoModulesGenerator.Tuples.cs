using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  // @ref docs/specs/modules-core-records-and-enums.md "Tuples Cross As JavaScript Arrays And Objects"
  // A ValueTuple as a value. A shape that has no clear JavaScript form reports EXPOJSI039 at the
  // position and resolves to no codec, so the position also reports its unsupported-type error.
  private static ExpoCodecDescriptor? TryGetTupleCodec(
      INamedTypeSymbol tupleType,
      IReadOnlyList<ITypeSymbol> elementTypes,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    // The key keeps element names and nullable annotations at every depth. Two shapes of one CLR
    // type, such as (int A, int B) and (int C, int D), get two codecs. FullyQualifiedFormat alone
    // would merge string and string? elements, whose element codecs differ.
    var key = GetCodecTypeArgumentName(tupleType);
    var existing = codecs.Tuples.FirstOrDefault(model => model.TupleTypeName == key);
    if (existing is not null)
    {
      return TupleCodecDescriptor(existing);
    }

    if (GetTupleShapeRejection(tupleType, elementTypes, out var names) is { } rejection)
    {
      diagnostics.Add(new ExpoDiagnosticModel(
          ExpoModulesDiagnostics.InvalidTuple.Id,
          codecs.UseSite,
          new EquatableArray<string>(new[] { tupleType.ToDisplayString(), rejection })
      ));
      return null;
    }

    // @ref docs/specs/modules-core-records-and-enums.md "Invalid Tuples Are Build Diagnostics"
    // A delegate element follows the record-field rule. It is read from the symbol like the shape,
    // after it and before any element codec resolves, so the tuple adds no codec model.
    if (GetTupleDelegateRejection(elementTypes, names) is { } delegateRejection)
    {
      diagnostics.Add(new ExpoDiagnosticModel(
          ExpoModulesDiagnostics.InvalidTuple.Id,
          codecs.UseSite,
          new EquatableArray<string>(new[] { tupleType.ToDisplayString(), delegateRejection })
      ));
      return null;
    }

    // Elements resolve in a fork, so a rejected tuple adds no codec model. No usage attribute is
    // passed: a usage-level [JSEnum] stops at a tuple as it stops at a record or a list.
    var fork = codecs.Fork();
    var elements = new List<ExpoGeneratedRecordFieldModel>(elementTypes.Count);
    for (var index = 0; index < elementTypes.Count; index++)
    {
      var elementType = elementTypes[index];
      var elementCodec = GetCodec(elementType, diagnostics, fork);
      // The record field rule: the tuple codec calls the element codec directly with Decode and
      // Encode, so a callback or a decode-only abstract shared-object base cannot be an element.
      if (elementCodec is not
        {
          Shape: ExpoCodecShape.JavaScriptCodec,
          Capabilities: ExpoCodecCapabilities.DecodeAndEncode,
        })
      {
        return null;
      }

      var number = (index + 1).ToString(CultureInfo.InvariantCulture);
      elements.Add(new ExpoGeneratedRecordFieldModel(
          $"item{number}",
          $"Item{number}",
          names is null ? string.Empty : LowerCamel(names[index]),
          GetCodecTypeArgumentName(elementType),
          elementCodec,
          IsOptionalByType(elementType) ? ExpoRecordFieldKind.OptionalByType : ExpoRecordFieldKind.Required,
          string.Empty,
          null
      ));
    }

    var model = new ExpoGeneratedTupleCodecModel(
        GetTupleCodecTypeName(key),
        key,
        tupleType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
        names is not null,
        new EquatableArray<ExpoGeneratedRecordFieldModel>(elements),
        elements.Any(element => HoldsLeaves(element.Codec))
            ? ExpoResourceOwnership.HoldsLeaves
            : ExpoResourceOwnership.Borrowed
    );
    codecs.Adopt(fork);
    codecs.Tuples.Add(model);
    return TupleCodecDescriptor(model);
  }

  // A cache hit rebuilds the same descriptor from the stored ownership, as records do.
  private static ExpoCodecDescriptor TupleCodecDescriptor(ExpoGeneratedTupleCodecModel codec) =>
      OrdinaryCodec(codec.CodecTypeName) with { ResourceOwnership = codec.ResourceOwnership };

  // @ref docs/specs/modules-core-records-and-enums.md "Tuples Cross As JavaScript Arrays And Objects"
  // The codec type name is fixed during per-module analysis, before the provider sees every module,
  // so it is a function of the key alone. A digest keeps it at 43 characters for any tuple; the
  // record scheme (four characters per key character) passes the 512-character identifier limit
  // (CS0645) for a key over 125 characters. The provider dedupes by the full key, so a digest
  // collision emits two types with one name (CS0102) and can never merge two shapes.
  // string.GetHashCode is not stable between runs, so it cannot name a type.
  private static string GetTupleCodecTypeName(string key) => GetDigestCodecTypeName("TupleCodec_", key);

  // The first 16 bytes of the SHA-256 of the key, as uppercase hex, after a prefix. See the comment
  // above GetTupleCodecTypeName for why a digest names a generated codec.
  private static string GetDigestCodecTypeName(string prefix, string key)
  {
    using var sha256 = System.Security.Cryptography.SHA256.Create();
    var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(key));
    var builder = new StringBuilder(prefix, prefix.Length + 32);
    for (var index = 0; index < 16; index++)
    {
      builder.Append(hash[index].ToString("X2", CultureInfo.InvariantCulture));
    }
    return builder.ToString();
  }

  // @ref docs/specs/modules-core-records-and-enums.md "Invalid Tuples Are Build Diagnostics"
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
