using System.Globalization;
using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  // Renders a parameter default as a C# expression of the parameter's own type, so a conditional
  // `undefined ? <default> : <decode>` has that type. The text depends only on the constant, not
  // on the culture or the runtime that hosts the compiler. Codec resolution rejects every type
  // whose constant this does not cover (char, decimal, nint) before a default is rendered.
  private static string GetDefaultValueExpression(ITypeSymbol typeSymbol, object? value)
  {
    var isNullableValueType = typeSymbol is INamedTypeSymbol
    {
      ConstructedFrom.SpecialType: SpecialType.System_Nullable_T,
    };
    if (value is null)
    {
      if (typeSymbol.IsValueType && !isNullableValueType)
      {
        return $"default({typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})";
      }

      // `string Name = null` is accepted (the author gets CS8625). The null-forgiving operator keeps
      // CS8604 out of the generated glue, where the default reaches a non-nullable parameter.
      return typeSymbol.IsReferenceType && typeSymbol.NullableAnnotation != NullableAnnotation.Annotated
          ? "null!"
          : "null";
    }

    if (isNullableValueType)
    {
      typeSymbol = ((INamedTypeSymbol)typeSymbol).TypeArguments.Single();
    }

    if (typeSymbol is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlyingType })
    {
      return $"({typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})({GetEnumUnderlyingLiteral(underlyingType.SpecialType, value)})";
    }

    return typeSymbol.SpecialType switch
    {
      SpecialType.System_Boolean => (bool)value ? "true" : "false",
      SpecialType.System_String => $"\"{EscapeString((string)value)}\"",
      SpecialType.System_SByte => $"(sbyte)({((sbyte)value).ToString(CultureInfo.InvariantCulture)})",
      SpecialType.System_Byte => $"(byte)({((byte)value).ToString(CultureInfo.InvariantCulture)})",
      SpecialType.System_Int16 => $"(short)({((short)value).ToString(CultureInfo.InvariantCulture)})",
      SpecialType.System_UInt16 => $"(ushort)({((ushort)value).ToString(CultureInfo.InvariantCulture)})",
      SpecialType.System_Int32 => ((int)value).ToString(CultureInfo.InvariantCulture),
      SpecialType.System_UInt32 => ((uint)value).ToString(CultureInfo.InvariantCulture) + "U",
      SpecialType.System_Int64 => ((long)value).ToString(CultureInfo.InvariantCulture) + "L",
      SpecialType.System_UInt64 => ((ulong)value).ToString(CultureInfo.InvariantCulture) + "UL",
      SpecialType.System_Single => GetSingleLiteral((float)value),
      SpecialType.System_Double => GetDoubleLiteral((double)value),
      // Unreachable: a type outside this table has no codec, and the caller reports that first.
      _ => throw new InvalidOperationException(
          $"Unsupported default value type: {typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}"
      ),
    };
  }

  // An enum value of any underlying type fits the literal of that type, and an explicit enum cast
  // from it always compiles, also for a [Flags] combination or a value that names no member.
  private static string GetEnumUnderlyingLiteral(SpecialType underlyingType, object value) => underlyingType switch
  {
    SpecialType.System_UInt32 => ((uint)value).ToString(CultureInfo.InvariantCulture) + "U",
    SpecialType.System_Int64 => ((long)value).ToString(CultureInfo.InvariantCulture) + "L",
    SpecialType.System_UInt64 => ((ulong)value).ToString(CultureInfo.InvariantCulture) + "UL",
    _ => Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
  };

  private static string GetDoubleLiteral(double value)
  {
    if (double.IsNaN(value)) return "global::System.Double.NaN";
    if (double.IsPositiveInfinity(value)) return "global::System.Double.PositiveInfinity";
    if (double.IsNegativeInfinity(value)) return "global::System.Double.NegativeInfinity";
    if (value == 0 && double.IsNegativeInfinity(1 / value)) return "-0.0";
    return value.ToString("G17", CultureInfo.InvariantCulture);
  }

  private static string GetSingleLiteral(float value)
  {
    if (float.IsNaN(value)) return "global::System.Single.NaN";
    if (float.IsPositiveInfinity(value)) return "global::System.Single.PositiveInfinity";
    if (float.IsNegativeInfinity(value)) return "global::System.Single.NegativeInfinity";
    if (value == 0 && float.IsNegativeInfinity(1 / value)) return "-0.0F";
    return value.ToString("G9", CultureInfo.InvariantCulture) + "F";
  }

  // Codec type arguments keep their nullable reference annotations. A nullable inner codec
  // implements IJavaScriptCodec<T?>, so an annotation-erased type argument would leave the
  // generated code warning with CS8631 about an unsatisfied constraint.
  private static readonly SymbolDisplayFormat CodecTypeArgumentFormat =
      SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
          SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
      );

  private static string GetCodecTypeArgumentName(ITypeSymbol typeSymbol) =>
      typeSymbol.ToDisplayString(CodecTypeArgumentFormat);

  // The ordinary row of the descriptor table: a JavaScriptCodec with Decode and Encode and no
  // wrapper leaf. Branches that differ set their fields explicitly.
  private static ExpoCodecDescriptor OrdinaryCodec(string expression) => new(
      expression,
      ExpoCodecShape.JavaScriptCodec,
      ExpoCodecCapabilities.DecodeAndEncode,
      ExpoDecodeOperation.Decode,
      ExpoResourceOwnership.Borrowed
  );

  // The codecs of types that cross the boundary as a boolean, a number, or a string.
  private static ExpoCodecDescriptor PlainCodec(string expression, bool hasText = false) =>
      OrdinaryCodec(expression) with { HasPlainSlot = true, HasText = hasText };

  private static bool HoldsLeaves(ExpoCodecDescriptor? codec) =>
      codec?.ResourceOwnership == ExpoResourceOwnership.HoldsLeaves;

  // A list, dictionary, or nullable codec holds leaves when a child does, and releases them
  // through the child codec.
  private static ExpoCodecDescriptor CompositeCodec(ExpoCodecDescriptor codec, ExpoCodecDescriptor child) =>
      HoldsLeaves(child) ? codec with { ResourceOwnership = ExpoResourceOwnership.HoldsLeaves } : codec;

  // Composition rule: a list element, dictionary value, Nullable<T> inner, nullable-reference
  // inner type, callback result, callback argument tuple element, and typed event payload are
  // generic type arguments that need IJavaScriptCodec<T>. A StaticHelper codec is a static class
  // and cannot be one.
  private static ExpoCodecDescriptor? AsCompositeChildCodec(ExpoCodecDescriptor? codec) =>
      codec is { Shape: ExpoCodecShape.JavaScriptCodec } ? codec : null;

  // A record codec holds leaves when any field does. The cache-hit path rebuilds the descriptor
  // from the stored ownership, not from the type name alone.
  private static ExpoCodecDescriptor RecordCodecDescriptor(ExpoGeneratedRecordCodecModel codec) =>
      OrdinaryCodec(codec.CodecTypeName) with { ResourceOwnership = codec.ResourceOwnership };

  private static string GetNumberCodecExpression(ITypeSymbol typeSymbol) =>
      $"NumberCodec<{typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>";

  private static ExpoCodecDescriptor? TryGetConvertibleCodec(ITypeSymbol typeSymbol)
  {
    return typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) switch
    {
      "global::System.Guid" => PlainCodec("GuidCodec", hasText: true),
      "global::System.Uri" => PlainCodec("UriCodec", hasText: true),
      "global::System.DateTimeOffset" => PlainCodec("DateTimeOffsetCodec", hasText: true),
      "global::System.TimeSpan" => PlainCodec("TimeSpanCodec", hasText: true),
      _ => null,
    };
  }

  // The value of Expo.ModulesCore.EnumRepresentation.Number.
  private const int NumberEnumRepresentation = 1;

  // The effective representation of an enum at one codec position: the usage-level [JSEnum] on the
  // parameter or return value when present, else the enum type's [JSEnum], else String.
  private static bool UsesNumberEnumRepresentation(
      ITypeSymbol enumType,
      IEnumerable<AttributeData>? usageAttributes) =>
      (GetEnumRepresentation(usageAttributes) ?? GetEnumRepresentation(enumType.GetAttributes())) ==
      NumberEnumRepresentation;

  private static int? GetEnumRepresentation(IEnumerable<AttributeData>? attributes)
  {
    if (attributes is null)
    {
      return null;
    }

    foreach (var attribute in attributes)
    {
      if (attribute.AttributeClass?.ToDisplayString() != JSEnumAttributeMetadataName ||
          attribute.ConstructorArguments.Length != 1 ||
          attribute.ConstructorArguments[0].Value is not int representation)
      {
        continue;
      }

      return representation;
    }

    return null;
  }

  // The type's declaration, else the member. A type that is a source symbol of another compilation,
  // as an IDE project reference yields, has a location Roslyn rejects in a diagnostic.
  private static Location? GetTypeLocationOrMember(ITypeSymbol type, ISymbol member) =>
      type.Locations.FirstOrDefault() is { } location &&
      (!location.IsInSource || SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, member.ContainingAssembly))
          ? location
          : member.Locations.FirstOrDefault();

  // @ref docs/specs/modules-core-functions.md "Diagnostic Type Names Keep Nullable Annotations"
  private static string GetDiagnosticTypeName(ITypeSymbol typeSymbol)
  {
    return typeSymbol.SpecialType switch
    {
      SpecialType.System_Boolean => "System.Boolean",
      SpecialType.System_Double => "System.Double",
      SpecialType.System_String => typeSymbol.NullableAnnotation == NullableAnnotation.Annotated ? "System.String?" : "System.String",
      SpecialType.System_Decimal => "System.Decimal",
      _ => typeSymbol.ToDisplayString(CodecTypeArgumentFormat),
    };
  }

  // A usage-level [JSEnum] on a Nullable<TEnum> parameter or return value applies to the enum inside.
  private static ExpoCodecDescriptor? TryGetNullableCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs,
      IEnumerable<AttributeData>? usageAttributes)
  {
    if (typeSymbol is not INamedTypeSymbol namedType ||
        namedType.ConstructedFrom.SpecialType != SpecialType.System_Nullable_T)
    {
      return null;
    }

    var valueType = namedType.TypeArguments.Single();
    var valueCodec = AsCompositeChildCodec(GetCodec(valueType, diagnostics, codecs, usageAttributes));
    if (valueCodec is null)
    {
      return null;
    }

    return CompositeCodec(
        OrdinaryCodec($"NullableCodec<{GetCodecTypeArgumentName(valueType)}, {valueCodec.Expression}>") with
        {
          HasPlainSlot = valueCodec.HasPlainSlot,
          HasText = valueCodec.HasText,
          IsNullableForm = true,
        },
        valueCodec
    );
  }

  // JavaScriptValue already represents JavaScript null and undefined, so an annotated use is
  // rejected instead of silently converted.
  private static bool IsExcludedFromNullableReference(ITypeSymbol typeSymbol)
  {
    return typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptValueMetadataName;
  }

  /// <summary>
  /// Resolves the codec of an annotated nullable reference type.
  /// </summary>
  /// <returns>
  /// <see langword="false"/> when the type is not an annotated reference, so ordinary dispatch
  /// continues. <see langword="true"/> when the annotated reference was handled, either with a
  /// codec descriptor or with a <see langword="null"/> descriptor that tells the calling analysis
  /// to report its own context-specific unsupported-type diagnostic. A handled type never falls
  /// through to the codec of its non-nullable form.
  /// </returns>
  private static bool TryGetNullableReferenceCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs,
      out ExpoCodecDescriptor? codec)
  {
    codec = null;

    // Only an explicit annotation activates nullable reference handling. A non-nullable reference
    // and an oblivious reference from a disabled nullable context keep their strict codec, and
    // Nullable<T> stays with TryGetNullableCodec because it is not a reference type.
    if (typeSymbol.NullableAnnotation != NullableAnnotation.Annotated || !typeSymbol.IsReferenceType)
    {
      return false;
    }

    // Only the top-level annotation is removed; nested annotations on type arguments and record
    // fields stay so they resolve their own nullable codecs. Resolving the inner codec from the
    // non-annotated symbol is also what stops this helper from matching its own input.
    var valueType = typeSymbol.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
    if (IsExcludedFromNullableReference(valueType))
    {
      return true;
    }

    // The callback descriptor keeps every position except a parameter rejected, so an annotated
    // callback is always handled here.
    if (IsJavaScriptCallbackType(valueType))
    {
      codec = TryGetJavaScriptCallbackCodec(valueType, diagnostics, codecs, "NullableJavaScriptCallbackCodec");
      return true;
    }

    // The nullable form of a supported delegate gets its own generated codec, which returns null for
    // JavaScript null and undefined without a registration.
    if (IsDelegateType(valueType))
    {
      codec = TryGetDelegateCodec(typeSymbol, diagnostics, codecs);
      return true;
    }

    if (valueType is INamedTypeSymbol namedType)
    {
      var constructedType = namedType.ConstructedFrom.ToDisplayString(
          SymbolDisplayFormat.FullyQualifiedFormat
      );
      if (constructedType == "global::System.Collections.Generic.IReadOnlyList<T>")
      {
        var elementType = namedType.TypeArguments.Single();
        if (IsObjectType(elementType))
        {
          if (IsFreeFormElement(elementType))
          {
            codec = OrdinaryCodec($"NullableReferenceCodec<{GetCodecTypeArgumentName(valueType)}, FreeFormListCodec>");
          }

          return true;
        }

        if (AsCompositeChildCodec(GetCodec(elementType, diagnostics, codecs)) is { } elementCodec)
        {
          codec = CompositeCodec(
              OrdinaryCodec($"NullableReadOnlyListCodec<{GetCodecTypeArgumentName(elementType)}, {elementCodec.Expression}>"),
              elementCodec
          );
        }

        return true;
      }

      if (constructedType is "global::System.Collections.Generic.Dictionary<TKey, TValue>" or
          "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
      {
        if (namedType.TypeArguments[0].SpecialType != SpecialType.System_String)
        {
          return true;
        }

        var dictionaryValueType = namedType.TypeArguments[1];
        if (IsObjectType(dictionaryValueType))
        {
          if (IsFreeFormElement(dictionaryValueType))
          {
            codec = OrdinaryCodec($"NullableReferenceCodec<{GetCodecTypeArgumentName(valueType)}, FreeFormDictionaryCodec>");
          }

          return true;
        }

        if (AsCompositeChildCodec(GetCodec(dictionaryValueType, diagnostics, codecs)) is { } dictionaryValueCodec)
        {
          var codecName =
              constructedType == "global::System.Collections.Generic.Dictionary<TKey, TValue>"
                  ? "NullableDictionaryCodec"
                  : "NullableReadOnlyDictionaryCodec";
          codec = CompositeCodec(
              OrdinaryCodec($"{codecName}<{GetCodecTypeArgumentName(dictionaryValueType)}, {dictionaryValueCodec.Expression}>"),
              dictionaryValueCodec
          );
        }

        return true;
      }
    }

    if (AsCompositeChildCodec(GetCodec(valueType, diagnostics, codecs)) is { } valueCodec)
    {
      codec = CompositeCodec(
          OrdinaryCodec($"NullableReferenceCodec<{GetCodecTypeArgumentName(valueType)}, {valueCodec.Expression}>") with
          {
            HasPlainSlot = valueCodec.HasPlainSlot,
            HasText = valueCodec.HasText,
            IsNullableForm = true,
          },
          valueCodec
      );
    }

    return true;
  }

  private const string TypedArrayMetadataName = "global::Expo.ModulesCore.TypedArray";
  private const string DataViewMetadataName = "global::Expo.ModulesCore.DataView";

  // @ref docs/specs/modules-core-codecs.md "Typed Arrays Compose In Every Codec Position"
  // The view types and their codecs. ResolveCodec and the union payload kinds both read this table,
  // so the rule that a view payload has the kind Object is in one place.
  private static readonly Dictionary<string, string> ViewCodecs = new(StringComparer.Ordinal)
  {
    ["global::Expo.ModulesCore.Int8Array"] = "Int8ArrayCodec",
    ["global::Expo.ModulesCore.Uint8Array"] = "Uint8ArrayCodec",
    ["global::Expo.ModulesCore.Uint8ClampedArray"] = "Uint8ClampedArrayCodec",
    ["global::Expo.ModulesCore.Int16Array"] = "Int16ArrayCodec",
    ["global::Expo.ModulesCore.Uint16Array"] = "Uint16ArrayCodec",
    ["global::Expo.ModulesCore.Int32Array"] = "Int32ArrayCodec",
    ["global::Expo.ModulesCore.Uint32Array"] = "Uint32ArrayCodec",
    ["global::Expo.ModulesCore.Float32Array"] = "Float32ArrayCodec",
    ["global::Expo.ModulesCore.Float64Array"] = "Float64ArrayCodec",
    ["global::Expo.ModulesCore.BigInt64Array"] = "BigInt64ArrayCodec",
    ["global::Expo.ModulesCore.BigUint64Array"] = "BigUint64ArrayCodec",
    [TypedArrayMetadataName] = "TypedArrayCodec",
    [DataViewMetadataName] = "DataViewCodec",
  };

  // One of the eleven kinds, not TypedArray or DataView.
  private static bool IsTypedArrayKindName(string name) =>
      name != TypedArrayMetadataName && name != DataViewMetadataName && ViewCodecs.ContainsKey(name);

  // @ref docs/specs/modules-core-codecs.md "Free-Form Values Decode To Plain Managed Values"
  // A list element or dictionary value of type object makes the container free-form: one traversal
  // decodes the whole value, so the container never composes JavaScriptArrayCodec or
  // JavaScriptDictionaryCodec over FreeFormValueCodec. A free-form container can hold null at any
  // depth, so an unannotated object element in a nullable-enabled context has no codec; in a
  // nullable-oblivious context it is free-form.
  // `dynamic` is excluded by its type kind, so it keeps its unsupported-type diagnostic whatever
  // special type Roslyn gives it.
  private static bool IsObjectType(ITypeSymbol typeSymbol) =>
      typeSymbol.SpecialType == SpecialType.System_Object && typeSymbol.TypeKind != TypeKind.Dynamic;

  private static bool IsFreeFormElement(ITypeSymbol elementType) =>
      IsObjectType(elementType) && elementType.NullableAnnotation != NullableAnnotation.NotAnnotated;

  // The ten numeric special types that NumberCodec<T> decodes.
  private static bool IsNumberSpecialType(SpecialType specialType) =>
      specialType is
          SpecialType.System_SByte or
          SpecialType.System_Byte or
          SpecialType.System_Int16 or
          SpecialType.System_UInt16 or
          SpecialType.System_Int32 or
          SpecialType.System_UInt32 or
          SpecialType.System_Int64 or
          SpecialType.System_UInt64 or
          SpecialType.System_Single or
          SpecialType.System_Double;

  private static ExpoCodecDescriptor? TryGetReadOnlyListCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    if (typeSymbol is not INamedTypeSymbol namedType ||
        namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) !=
        "global::System.Collections.Generic.IReadOnlyList<T>")
    {
      return null;
    }

    var elementType = namedType.TypeArguments.Single();
    if (IsObjectType(elementType))
    {
      return IsFreeFormElement(elementType) ? OrdinaryCodec("FreeFormListCodec") : null;
    }

    var elementCodec = AsCompositeChildCodec(GetCodec(elementType, diagnostics, codecs));
    if (elementCodec is null)
    {
      return null;
    }

    return CompositeCodec(
        OrdinaryCodec($"JavaScriptArrayCodec<{GetCodecTypeArgumentName(elementType)}, {elementCodec.Expression}>") with
        {
          DecodeOperation = ExpoDecodeOperation.DecodeToArray,
        },
        elementCodec
    );
  }

  private static ExpoCodecDescriptor? TryGetDictionaryCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return null;
    }

    var constructedType = namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (constructedType is not "global::System.Collections.Generic.Dictionary<TKey, TValue>" and
        not "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
    {
      return null;
    }

    if (namedType.TypeArguments[0].SpecialType != SpecialType.System_String)
    {
      return null;
    }

    var valueType = namedType.TypeArguments[1];
    if (IsObjectType(valueType))
    {
      return IsFreeFormElement(valueType) ? OrdinaryCodec("FreeFormDictionaryCodec") : null;
    }

    var valueCodec = AsCompositeChildCodec(GetCodec(valueType, diagnostics, codecs));
    if (valueCodec is null)
    {
      return null;
    }

    return CompositeCodec(
        OrdinaryCodec($"JavaScriptDictionaryCodec<{GetCodecTypeArgumentName(valueType)}, {valueCodec.Expression}>") with
        {
          DecodeOperation = ExpoDecodeOperation.DecodeToDictionary,
        },
        valueCodec
    );
  }

  private static ExpoCodecDescriptor? TryGetRecordCodec(
      INamedTypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    var recordTypeName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    var existing = codecs.Records.FirstOrDefault(codec => codec.RecordTypeName == recordTypeName);
    if (existing is not null)
    {
      return RecordCodecDescriptor(existing);
    }

    var constructor = GetRecordCodecConstructor(typeSymbol, codecs.Assembly);
    if (constructor is null)
    {
      return null;
    }

    // A record from a referenced assembly has no location in this compilation, and Roslyn rejects a
    // diagnostic located in another compilation's file, so its diagnostics land at the use site.
    var declaredHere = SymbolEqualityComparer.Default.Equals(typeSymbol.ContainingAssembly, codecs.Assembly);
    var fields = new List<ExpoGeneratedRecordFieldModel>();
    foreach (var parameter in constructor.Parameters)
    {
      var parameterLocation = declaredHere ? parameter.Locations.FirstOrDefault() : codecs.UseSite;
      // @ref docs/specs/modules-core-records-and-enums.md "Invalid Records Are Build Diagnostics"
      // A record codec holds the codecs of its fields, so a record that contains itself has no
      // finite codec. Checked first, from the symbols, because every later check and the field
      // codec walk the field type, and the codec lookup has no recursion guard.
      var visitedTypes = new VisitedTypes();
      if (ContainsRecord(parameter.Type, typeSymbol, codecs.Assembly, visitedTypes))
      {
        diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.UnsupportedRecordField.Id,
            parameterLocation,
            new EquatableArray<string>(new[]
            {
                typeSymbol.Name,
                parameter.Name,
                $"of type '{GetDiagnosticTypeName(parameter.Type)}' {(visitedTypes.TooLarge ? $"leads to a type with more than {MaxTypeSize} parts" : "makes the record contain itself")}, which generated codecs do not support",
            })
        ));
        return null;
      }

      // Checked from the symbol before the field codec resolves, so a rejected record adds no
      // codec for the struct it holds.
      if (GetRecordFieldDefaultRejection(parameter, codecs.Assembly) is { } rejection)
      {
        diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.UnsupportedRecordField.Id,
            parameterLocation,
            new EquatableArray<string>(new[] { typeSymbol.Name, parameter.Name, rejection })
        ));
        return null;
      }

      if (FindDelegate(parameter.Type) is { } fieldDelegate)
      {
        diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.UnsupportedRecordField.Id,
            parameterLocation,
            new EquatableArray<string>(new[]
            {
                typeSymbol.Name,
                parameter.Name,
                $"uses delegate type '{GetDiagnosticTypeName(fieldDelegate)}', {DelegateParameterOnly}",
            })
        ));
        return null;
      }

      var property = typeSymbol.GetMembers().OfType<IPropertySymbol>()
          .FirstOrDefault(item => item.Name == parameter.Name);
      // Generated code reads the property to encode the record, so it needs a getter that code in
      // this assembly can call. A referenced assembly imports no inaccessible property, so a
      // missing property is the same case, unless a base record declares it.
      if (property?.GetMethod is not { } getter || !IsAccessibleFrom(getter, codecs.Assembly))
      {
        diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.UnsupportedRecordField.Id,
            parameterLocation,
            new EquatableArray<string>(new[]
            {
                typeSymbol.Name,
                parameter.Name,
                property is null && IsInheritedProperty(typeSymbol, parameter.Name)
                    ? "reads an inherited property, which generated codecs do not support"
                    : "has no property getter that generated code can read",
            })
        ));
        return null;
      }

      var fieldCodec = GetCodecAt(parameterLocation, parameter.Type, diagnostics, codecs);
      // Composition rule: generated record codecs call field codecs directly with Decode and
      // Encode, passing the runtime and the context. A field needs an encode-capable
      // JavaScriptCodec, so a decode-only codec and a static helper stay out of records.
      if (fieldCodec is not
        {
          Shape: ExpoCodecShape.JavaScriptCodec,
          Capabilities: ExpoCodecCapabilities.DecodeAndEncode,
        })
      {
        diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.UnsupportedRecordField.Id,
            parameterLocation,
            new EquatableArray<string>(new[]
            {
                typeSymbol.Name,
                parameter.Name,
                $"uses unsupported type '{GetDiagnosticTypeName(parameter.Type)}'",
            })
        ));
        return null;
      }

      // The default is rendered only after the codec check above, so a field type without a
      // codec keeps its unsupported-type diagnostic.
      fields.Add(new ExpoGeneratedRecordFieldModel(
          LowerCamel(parameter.Name), property.Name, LowerCamel(property.Name),
          parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), fieldCodec,
          GetRecordFieldKind(parameter),
          parameter.HasExplicitDefaultValue
              ? GetDefaultValueExpression(parameter.Type, parameter.ExplicitDefaultValue)
              : string.Empty,
          parameter.Locations.FirstOrDefault()
      ));
    }

    var codec = new ExpoGeneratedRecordCodecModel(
        $"{SanitizeIdentifier(typeSymbol.Name)}Codec_{EncodeTypeIdentity(recordTypeName)}",
        recordTypeName,
        new EquatableArray<ExpoGeneratedRecordFieldModel>(fields),
        fields.Any(field => HoldsLeaves(field.Codec))
            ? ExpoResourceOwnership.HoldsLeaves
            : ExpoResourceOwnership.Borrowed,
        typeSymbol.IsValueType,
        typeSymbol.Locations.FirstOrDefault()
    );
    codecs.Records.Add(codec);
    return RecordCodecDescriptor(codec);
  }

  // The upstream @Record rule: a default makes a field optional, an optional type makes it
  // nullable and optional, and every other field is required. JavaScriptValue already represents
  // null and undefined, and JavaScriptValue? is rejected, so it is optional by type. An oblivious
  // reference (nullable context disabled) is not annotated and stays required.
  private static ExpoRecordFieldKind GetRecordFieldKind(IParameterSymbol parameter)
  {
    if (parameter.HasExplicitDefaultValue)
    {
      return ExpoRecordFieldKind.Defaulted;
    }

    return IsOptionalByType(parameter.Type) ? ExpoRecordFieldKind.OptionalByType : ExpoRecordFieldKind.Required;
  }

  // Nullable<T>, an annotated reference, and JavaScriptValue already represent a missing value, so
  // a record field or a labeled tuple element of these types is optional.
  private static bool IsOptionalByType(ITypeSymbol type) =>
      type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } ||
      (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated) ||
      type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptValueMetadataName;

  // A default on a JavaScriptValue field, or on a record struct field that holds one, can only be
  // C# null or a struct holding null. That is not a JavaScript undefined value, and
  // JavaScriptValueCodec.Encode rejects it. A method parameter default is not a record field and
  // keeps its behavior.
  private static string? GetRecordFieldDefaultRejection(IParameterSymbol parameter, IAssemblySymbol assembly)
  {
    if (!parameter.HasExplicitDefaultValue)
    {
      return null;
    }

    var typeName = GetDiagnosticTypeName(parameter.Type);
    if (parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptValueMetadataName)
    {
      return $"of type '{typeName}' cannot have a default value";
    }

    return HoldsJavaScriptValueByValue(parameter.Type, assembly, new VisitedTypes())
        ? $"of type '{typeName}' cannot have a default value because the type holds a JavaScriptValue"
        : null;
  }

  // A record struct or a tuple holds a JavaScriptValue when a field or element is one, or holds one
  // by value. A struct that contains itself by value is a C# error (CS0523), but the generator
  // still runs on that code, so the walk keeps the types it has entered.
  // Nullable<T> is not followed: its default is null, which encodes as JavaScript null.
  private static bool HoldsJavaScriptValueByValue(
      ITypeSymbol typeSymbol, IAssemblySymbol assembly, VisitedTypes visited)
  {
    if (GetValueTupleElements(typeSymbol) is { } tupleElements)
    {
      return tupleElements.Any(element => IsOrHoldsJavaScriptValueByValue(element, assembly, visited));
    }

    return typeSymbol is INamedTypeSymbol { IsRecord: true, IsValueType: true } recordType &&
        visited.TryEnter(recordType) &&
        GetRecordCodecConstructor(recordType, assembly) is { } constructor &&
        constructor.Parameters.Any(parameter => IsOrHoldsJavaScriptValueByValue(parameter.Type, assembly, visited));
  }

  private static bool IsOrHoldsJavaScriptValueByValue(
      ITypeSymbol typeSymbol, IAssemblySymbol assembly, VisitedTypes visited) =>
      typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptValueMetadataName ||
      HoldsJavaScriptValueByValue(typeSymbol, assembly, visited);

  private static string GetParameterExpression(
      ExpoParameterModel parameter,
      int index,
      string runtimeParameterName,
      ExpoSlotMode slotMode)
  {
    var decodeExpression = GetDecodeExpression(
        parameter.Codec!,
        index,
        runtimeParameterName,
        slotMode
    );
    // The arguments of a shared-object constructor are a JavaScript array.
    var isArray = slotMode == ExpoSlotMode.JavaScriptArray;
    var argumentCountMember = isArray ? "Length" : "Count";
    if (parameter.HasDefaultValue)
    {
      var isUndefined = isArray
          ? $"arguments.GetValue({index}).Kind == global::Expo.JSI.JavaScriptValueKind.Undefined"
          : $"arguments.IsUndefined({index})";
      return $"arguments.{argumentCountMember} <= {index} || {isUndefined} ? {parameter.DefaultValueExpression} : {decodeExpression}";
    }

    // @ref docs/specs/modules-core-functions.md "Trailing Nullable Parameters Are Optional"
    // An omitted nullable parameter is null without reading the missing argument, because an
    // out-of-range GetValue throws. An explicit undefined or null still goes through the codec.
    return parameter.IsNullable
        ? $"arguments.{argumentCountMember} <= {index} ? default : {decodeExpression}"
        : decodeExpression;
  }

  private static bool IsNullableParameterType(ITypeSymbol type) =>
      type is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } ||
      (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);

  private static string GetDecodeExpression(
      ExpoCodecDescriptor codec,
      int index,
      string runtimeParameterName,
      ExpoSlotMode slotMode)
  {
    if (UsesPlainSlot(codec, slotMode))
    {
      return $"{codec.Expression}.DecodeArgument(arguments, {index}, {runtimeParameterName}, __expoRuntimeContext)";
    }

    var methodName = codec.DecodeOperation switch
    {
      ExpoDecodeOperation.DecodeToArray => "DecodeToArray",
      ExpoDecodeOperation.DecodeToDictionary => "DecodeToDictionary",
      _ => "Decode",
    };

    return $"{codec.Expression}.{methodName}(arguments.GetValue({index}), {runtimeParameterName}, __expoRuntimeContext)";
  }

  private static bool TryGetTaskResultType(
      ITypeSymbol typeSymbol,
      out ITypeSymbol? resultType)
  {
    resultType = null;
    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return false;
    }

    var originalDefinition = namedType.OriginalDefinition.ToDisplayString(
        SymbolDisplayFormat.FullyQualifiedFormat
    );
    if (originalDefinition == "global::System.Threading.Tasks.Task")
    {
      return true;
    }

    if (originalDefinition == "global::System.Threading.Tasks.Task<TResult>")
    {
      resultType = namedType.TypeArguments.Single();
      return true;
    }

    return false;
  }

  // Every resolved codec carries its value type with the nullable annotation, so generated glue
  // can declare leaf-bearing locals and release them without re-deriving the type.
  private static ExpoCodecDescriptor? GetCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs,
      IEnumerable<AttributeData>? usageAttributes = null) =>
      ResolveCodec(typeSymbol, diagnostics, codecs, usageAttributes) is { } codec
          ? codec with { ValueTypeName = GetCodecTypeArgumentName(typeSymbol) }
          : null;

  // Resolves the codec of a boundary position and records where it is used, so a union declared in
  // a referenced assembly is reported at that position.
  private static ExpoCodecDescriptor? GetCodecAt(
      Location? useSite,
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs,
      IEnumerable<AttributeData>? usageAttributes = null)
  {
    var previous = codecs.UseSite;
    codecs.UseSite = useSite;
    try
    {
      return GetCodec(typeSymbol, diagnostics, codecs, usageAttributes);
    }
    finally
    {
      codecs.UseSite = previous;
    }
  }

  private static ExpoCodecDescriptor? ResolveCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs,
      IEnumerable<AttributeData>? usageAttributes)
  {
    // An annotated reference must be classified before any concrete type match, because `string?`
    // and `string` are the same symbol and differ only by their nullable annotation.
    if (TryGetNullableReferenceCodec(
            typeSymbol, diagnostics, codecs, out var nullableReferenceCodec))
    {
      return nullableReferenceCodec;
    }

    if (TryGetJavaScriptCallbackCodec(typeSymbol, diagnostics, codecs, "JavaScriptCallbackCodec") is { } callbackCodec)
    {
      return callbackCodec;
    }

    // A delegate is a decode-only, context-retained static helper like a callback, so
    // AsCompositeChildCodec keeps it out of every generic position.
    if (IsDelegateType(typeSymbol))
    {
      return TryGetDelegateCodec(typeSymbol, diagnostics, codecs);
    }

    // A shared-object type without a valid concrete class has no codec here; the analysis that owns
    // the position reports it.
    if (IsSharedObjectRelatedType(typeSymbol))
    {
      return TryGetSharedObjectCodec(typeSymbol);
    }

    if (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == ArrayBufferMetadataName)
    {
      return OrdinaryCodec("ArrayBufferCodec") with { ResourceOwnership = ExpoResourceOwnership.HoldsLeaves };
    }

    if (ViewCodecs.TryGetValue(
            typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), out var viewCodec))
    {
      return OrdinaryCodec(viewCodec) with { ResourceOwnership = ExpoResourceOwnership.HoldsLeaves };
    }

    if (typeSymbol is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte })
    {
      return OrdinaryCodec("ByteArrayCodec");
    }

    if (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
        "global::System.Memory<byte>")
    {
      return OrdinaryCodec("MemoryByteCodec");
    }

    if (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
        "global::System.ReadOnlyMemory<byte>")
    {
      return OrdinaryCodec("ReadOnlyMemoryByteCodec");
    }

    if (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptValueMetadataName)
    {
      return OrdinaryCodec("JavaScriptValueCodec") with
      {
        ResourceOwnership = ExpoResourceOwnership.HoldsLeaves,
      };
    }

    if (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptObjectMetadataName)
    {
      return OrdinaryCodec("JavaScriptObjectCodec") with
      {
        ResourceOwnership = ExpoResourceOwnership.HoldsLeaves,
      };
    }

    // A union is classified before the record branch: it is an abstract record, and its cases are
    // positional records that must never become record codecs.
    if (typeSymbol is INamedTypeSymbol unionType && IsUnionType(unionType))
    {
      return TryGetUnionCodec(unionType, diagnostics, codecs);
    }

    if (IsUnionCaseType(typeSymbol))
    {
      return null;
    }

    // A ValueTuple of any spelling is a value here. A callback's TArgs never reaches this branch:
    // TryGetValueTupleArgsCodec reads its element types directly.
    if (typeSymbol is INamedTypeSymbol tupleType && GetValueTupleElements(tupleType) is { } tupleElements)
    {
      return TryGetTupleCodec(tupleType, tupleElements, diagnostics, codecs);
    }

    if (TryGetNullableCodec(typeSymbol, diagnostics, codecs, usageAttributes) is { } nullableCodec)
    {
      return nullableCodec;
    }

    if (TryGetConvertibleCodec(typeSymbol) is { } convertibleCodec)
    {
      return convertibleCodec;
    }
    if (typeSymbol is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType)
    {
      return TryGetEnumCodec(enumType, diagnostics, codecs, usageAttributes);
    }
    if (typeSymbol is INamedTypeSymbol { IsRecord: true } recordType)
    {
      return TryGetRecordCodec(recordType, diagnostics, codecs);
    }

    return typeSymbol.SpecialType switch
    {
      SpecialType.System_Boolean => PlainCodec("BoolCodec"),
      SpecialType.System_String => PlainCodec("StringCodec", hasText: true),
      var specialType when IsNumberSpecialType(specialType) =>
          PlainCodec(GetNumberCodecExpression(typeSymbol)),
      SpecialType.System_Object when IsObjectType(typeSymbol) => OrdinaryCodec("FreeFormValueCodec"),
      _ => TryGetReadOnlyListCodec(typeSymbol, diagnostics, codecs) ??
          TryGetDictionaryCodec(typeSymbol, diagnostics, codecs),
    };
  }

  private static ExpoParameterPassingKind GetParameterPassingKind(ITypeSymbol typeSymbol)
  {
    var displayName = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (displayName == "global::System.Span<byte>")
    {
      return ExpoParameterPassingKind.MutableByteSpan;
    }
    if (displayName == "global::System.ReadOnlySpan<byte>")
    {
      return ExpoParameterPassingKind.ReadOnlyByteSpan;
    }
    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return ExpoParameterPassingKind.Codec;
    }

    if (namedType.ContainingNamespace.ToDisplayString() != "System")
    {
      return ExpoParameterPassingKind.Codec;
    }
    if (namedType.TypeArguments.Length != 1 ||
        namedType.TypeArguments[0].SpecialType != SpecialType.System_Byte)
    {
      return ExpoParameterPassingKind.Codec;
    }
    return namedType.Name switch
    {
      "Span" => ExpoParameterPassingKind.MutableByteSpan,
      "ReadOnlySpan" => ExpoParameterPassingKind.ReadOnlyByteSpan,
      _ => ExpoParameterPassingKind.Codec,
    };
  }

  private static ExpoReturnPassingKind GetReturnPassingKind(ITypeSymbol? typeSymbol)
  {
    return typeSymbol is null ? ExpoReturnPassingKind.Codec : GetParameterPassingKind(typeSymbol) switch
    {
      ExpoParameterPassingKind.MutableByteSpan => ExpoReturnPassingKind.MutableByteSpan,
      ExpoParameterPassingKind.ReadOnlyByteSpan => ExpoReturnPassingKind.ReadOnlyByteSpan,
      _ => ExpoReturnPassingKind.Codec,
    };
  }

  private static bool IsJavaScriptCallbackType(ITypeSymbol typeSymbol)
  {
    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return false;
    }

    return namedType.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
        is "global::Expo.ModulesCore.JavaScriptCallback<TResult>"
        or "global::Expo.ModulesCore.JavaScriptCallback<TArgs, TResult>";
  }

  private static bool ContainsJavaScriptCallback(ITypeSymbol typeSymbol, IAssemblySymbol assembly) =>
      ContainsJavaScriptCallback(typeSymbol, assembly, new VisitedTypes());

  private static bool ContainsJavaScriptCallback(
      ITypeSymbol typeSymbol,
      IAssemblySymbol assembly,
      VisitedTypes visitedTypes)
  {
    if (!visitedTypes.TryEnter(typeSymbol))
    {
      return false;
    }

    if (IsJavaScriptCallbackType(typeSymbol))
    {
      return true;
    }

    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return false;
    }

    if (namedType.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T)
    {
      return ContainsJavaScriptCallback(namedType.TypeArguments.Single(), assembly, visitedTypes);
    }

    if (namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
        "global::System.Collections.Generic.IReadOnlyList<T>")
    {
      return ContainsJavaScriptCallback(namedType.TypeArguments.Single(), assembly, visitedTypes);
    }

    var constructedType = namedType.ConstructedFrom.ToDisplayString(
        SymbolDisplayFormat.FullyQualifiedFormat
    );
    if (constructedType is "global::System.Collections.Generic.Dictionary<TKey, TValue>" or
        "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
    {
      return namedType.TypeArguments[0].SpecialType == SpecialType.System_String &&
          ContainsJavaScriptCallback(namedType.TypeArguments[1], assembly, visitedTypes);
    }

    if (GetValueTupleElements(namedType) is { } tupleElements)
    {
      return tupleElements.Any(element => ContainsJavaScriptCallback(element, assembly, visitedTypes));
    }

    if (IsUnionType(namedType))
    {
      // A union is an abstract record with no record constructor; walk its case payloads.
      return GetUnionCaseCandidates(namedType)
          .Select(candidate => GetRecordCodecConstructor(candidate, assembly))
          .Where(caseConstructor => caseConstructor is not null)
          .SelectMany(caseConstructor => caseConstructor!.Parameters)
          .Any(parameter => ContainsJavaScriptCallback(parameter.Type, assembly, visitedTypes));
    }

    if (!namedType.IsRecord)
    {
      return false;
    }

    var constructor = GetRecordCodecConstructor(namedType, assembly);
    return constructor is not null && constructor.Parameters.Any(parameter =>
        ContainsJavaScriptCallback(parameter.Type, assembly, visitedTypes));
  }

  private static ExpoCodecDescriptor? TryGetJavaScriptCallbackCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs,
      string codecClassName)
  {
    if (typeSymbol is not INamedTypeSymbol namedType || !IsJavaScriptCallbackType(namedType))
    {
      return null;
    }

    if (namedType.TypeArguments.Length == 1)
    {
      var zeroArgResultType = namedType.TypeArguments[0];
      var zeroArgResultCodec = AsCompositeChildCodec(GetCodec(zeroArgResultType, diagnostics, codecs));
      if (zeroArgResultCodec is null)
      {
        return null;
      }

      return CallbackCodec(
          $"{codecClassName}<{GetCodecTypeArgumentName(zeroArgResultType)}, {zeroArgResultCodec.Expression}>"
      );
    }

    var argsType = namedType.TypeArguments[0];
    var resultType = namedType.TypeArguments[1];
    var argsCodec = TryGetValueTupleArgsCodec(argsType, diagnostics, codecs);
    var resultCodec = AsCompositeChildCodec(GetCodec(resultType, diagnostics, codecs));
    if (argsCodec is null || resultCodec is null)
    {
      return null;
    }

    return CallbackCodec(
        $"{codecClassName}<{GetCodecTypeArgumentName(argsType)}, {argsCodec}, {GetCodecTypeArgumentName(resultType)}, {resultCodec.Expression}>"
    );
  }

  private static ExpoCodecDescriptor CallbackCodec(string expression) => new(
      expression,
      ExpoCodecShape.StaticHelper,
      ExpoCodecCapabilities.DecodeOnly,
      ExpoDecodeOperation.Decode,
      ExpoResourceOwnership.ContextRetained
  );

  private static string? TryGetValueTupleArgsCodec(
      ITypeSymbol typeSymbol,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    var elements = GetValueTupleElements(typeSymbol);
    if (elements is null || elements.Count > 8)
    {
      return null;
    }

    if (elements.Count == 0)
    {
      return "ValueTupleCodec";
    }

    var codecParts = new List<string>();
    foreach (var element in elements)
    {
      var codec = AsCompositeChildCodec(GetCodec(element, diagnostics, codecs));
      if (codec is null)
      {
        return null;
      }

      codecParts.Add(GetCodecTypeArgumentName(element));
      codecParts.Add(codec.Expression);
    }

    return $"ValueTupleCodec<{string.Join(", ", codecParts)}>";
  }

  private static IReadOnlyList<ITypeSymbol>? GetValueTupleElements(ITypeSymbol typeSymbol)
  {
    if (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::System.ValueTuple")
    {
      return Array.Empty<ITypeSymbol>();
    }

    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return null;
    }

    if (namedType.IsTupleType)
    {
      return namedType.TupleElements.Select(element => element.Type).ToArray();
    }

    var definition = namedType.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (definition is "global::System.ValueTuple<T1>"
        or "global::System.ValueTuple<T1, T2>"
        or "global::System.ValueTuple<T1, T2, T3>"
        or "global::System.ValueTuple<T1, T2, T3, T4>"
        or "global::System.ValueTuple<T1, T2, T3, T4, T5>"
        or "global::System.ValueTuple<T1, T2, T3, T4, T5, T6>"
        or "global::System.ValueTuple<T1, T2, T3, T4, T5, T6, T7>")
    {
      return namedType.TypeArguments.ToArray();
    }

    if (definition == "global::System.ValueTuple<T1, T2, T3, T4, T5, T6, T7, TRest>")
    {
      var restElements = GetValueTupleElements(namedType.TypeArguments[7]);
      if (restElements is not { Count: 1 })
      {
        return null;
      }

      return namedType.TypeArguments.Take(7).Concat(restElements).ToArray();
    }

    return null;
  }

  // @ref docs/specs/modules-core-records-and-enums.md "Invalid Records Are Build Diagnostics"
  // The widest constructor that generated code in `assembly` can call, so a build and an IDE pick
  // the same one.
  private static IMethodSymbol? GetRecordCodecConstructor(INamedTypeSymbol typeSymbol, IAssemblySymbol assembly) =>
      typeSymbol.InstanceConstructors
          .Where(item => item.Parameters.Length > 0 && IsAccessibleFrom(item, assembly))
          .OrderByDescending(item => item.Parameters.Length)
          .FirstOrDefault();

  private static bool IsInheritedProperty(INamedTypeSymbol typeSymbol, string name)
  {
    for (var baseType = typeSymbol.BaseType; baseType is not null; baseType = baseType.BaseType)
    {
      if (baseType.GetMembers(name).OfType<IPropertySymbol>().Any())
      {
        return true;
      }
    }

    return false;
  }

  // Public, or internal in `assembly` itself or in an assembly that gives `assembly` access.
  private static bool IsAccessibleFrom(ISymbol member, IAssemblySymbol assembly) =>
      member.DeclaredAccessibility switch
      {
        Accessibility.Public => true,
        Accessibility.Internal or Accessibility.ProtectedOrInternal =>
            SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, assembly) ||
            member.ContainingAssembly.GivesAccessTo(assembly),
        _ => false,
      };

}
