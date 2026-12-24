using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  private const string UnionAttributeMetadataName = "Expo.ModulesCore.UnionAttribute";

  private static bool IsUnionType(ITypeSymbol typeSymbol) =>
      typeSymbol is INamedTypeSymbol namedType &&
      namedType.GetAttributes().Any(attribute =>
          attribute.AttributeClass?.ToDisplayString() == UnionAttributeMetadataName);

  // A type whose direct base is a union: a case, or a type that only looks like one. It is never a
  // record codec, so a case never crosses as { value }.
  private static bool IsUnionCaseType(ITypeSymbol typeSymbol) =>
      typeSymbol is INamedTypeSymbol { BaseType: { } baseType } && IsUnionType(baseType);

  // The nested types that derive from the union directly, in source order. The order is only used
  // after the analysis proved that every case sits in one partial declaration.
  private static IReadOnlyList<INamedTypeSymbol> GetUnionCaseCandidates(INamedTypeSymbol union) =>
      union.GetTypeMembers()
          .Where(member => SymbolEqualityComparer.Default.Equals(member.BaseType, union))
          .OrderBy(member => member.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0)
          .ToArray();

  // The positional parameters of a source record: the parameters of the constructor that the
  // record's parameter list declares. A record without a parameter list has none.
  private static IReadOnlyList<IParameterSymbol> GetPositionalParameters(INamedTypeSymbol record)
  {
    var declaration = record.DeclaringSyntaxReferences
        .Select(reference => reference.GetSyntax())
        .OfType<RecordDeclarationSyntax>()
        .FirstOrDefault(syntax => syntax.ParameterList is not null);
    if (declaration is null)
    {
      return Array.Empty<IParameterSymbol>();
    }

    var primary = record.InstanceConstructors.FirstOrDefault(constructor =>
        constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() == declaration));
    return primary is null ? Array.Empty<IParameterSymbol>() : primary.Parameters.ToArray();
  }

  private enum UnionPayloadWalk
  {
    None,
    ReachesUnion,
    Cycle,
  }

  // Walks the types a payload codec would decode, at symbol level and before any codec resolves,
  // so a recursive union or a self-referential record never reaches GetCodec, which has no
  // recursion guard. `path` holds the types on the current path only.
  private static UnionPayloadWalk WalkUnionPayload(
      ITypeSymbol typeSymbol,
      INamedTypeSymbol union,
      IAssemblySymbol assembly,
      VisitedTypes path)
  {
    if (SymbolEqualityComparer.Default.Equals(typeSymbol.OriginalDefinition, union))
    {
      return UnionPayloadWalk.ReachesUnion;
    }

    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return UnionPayloadWalk.None;
    }

    if (!path.TryEnter(namedType))
    {
      return UnionPayloadWalk.Cycle;
    }

    try
    {
      foreach (var child in GetPayloadChildTypes(namedType, assembly))
      {
        var result = WalkUnionPayload(child, union, assembly, path);
        if (result != UnionPayloadWalk.None)
        {
          return result;
        }
      }

      return UnionPayloadWalk.None;
    }
    finally
    {
      path.Leave(namedType);
    }
  }

  // @ref docs/specs/modules-core-records-and-enums.md "Invalid Records Are Build Diagnostics"
  // A record such as Grow<T>(Grow<IReadOnlyList<T>>? Next) builds a new constructed type at every
  // step, so a walk that keeps a set of visited types never meets one twice. A finite set of type
  // definitions gives only a finite number of types up to a given size, so a walk that never
  // repeats a type must reach a type larger than any valid one. No hand-written type has this many
  // type nodes.
  private const int MaxTypeSize = 128;

  // Counts the nodes of a type: the type, its type arguments, array elements, and the type and the
  // type arguments of its containing types. Returns true as soon as the count passes the limit, so
  // a type that doubles at each step costs at most the limit.
  private static bool IsTypeTooLarge(ITypeSymbol typeSymbol)
  {
    var count = 0;
    return CountTypeNodes(typeSymbol, ref count);
  }

  private static bool CountTypeNodes(ITypeSymbol typeSymbol, ref int count)
  {
    if (++count > MaxTypeSize)
    {
      return true;
    }

    switch (typeSymbol)
    {
      case IArrayTypeSymbol array:
        return CountTypeNodes(array.ElementType, ref count);
      case INamedTypeSymbol named:
        foreach (var argument in named.TypeArguments)
        {
          if (CountTypeNodes(argument, ref count))
          {
            return true;
          }
        }

        return named.ContainingType is { } containing && CountTypeNodes(containing, ref count);
      default:
        return false;
    }
  }

  // The types that a walk over record fields has entered. The first type that is too large ends the
  // whole walk, siblings included: TooLarge stays set and every later TryEnter fails, so each walk
  // returns its "already visited" result and the pending calls end at once.
  private sealed class VisitedTypes
  {
    private readonly HashSet<ITypeSymbol> types = new(SymbolEqualityComparer.Default);

    public bool TooLarge { get; private set; }

    public bool TryEnter(ITypeSymbol typeSymbol)
    {
      if (TooLarge || IsTypeTooLarge(typeSymbol))
      {
        TooLarge = true;
        return false;
      }

      return types.Add(typeSymbol);
    }

    // For a walk that keeps only the types on the current path.
    public void Leave(ITypeSymbol typeSymbol) => types.Remove(typeSymbol);
  }

  // True when `typeSymbol` is `record`, or any type that its codec decodes is. A type that is too
  // large counts, because a growing generic record has no finite codec either. TooLarge tells the two
  // apart: the growing record can be a field type, and then `record` does not contain itself.
  private static bool ContainsRecord(
      ITypeSymbol typeSymbol, INamedTypeSymbol record, IAssemblySymbol assembly, VisitedTypes visited)
  {
    if (SymbolEqualityComparer.Default.Equals(typeSymbol, record))
    {
      return true;
    }

    if (typeSymbol is not INamedTypeSymbol namedType)
    {
      return false;
    }

    return visited.TryEnter(namedType)
        ? GetPayloadChildTypes(namedType, assembly).Any(child => ContainsRecord(child, record, assembly, visited))
        : visited.TooLarge;
  }

  // The types that the codec of `namedType` decodes: a Nullable<T> inner type, a list element, a
  // dictionary value, record constructor parameters, the payloads of a nested union's cases, the
  // type arguments of a callback, and the elements of a ValueTuple. These are the type positions
  // that GetCodec and the TryGet*Codec helpers it calls resolve into.
  private static IEnumerable<ITypeSymbol> GetPayloadChildTypes(INamedTypeSymbol namedType, IAssemblySymbol assembly)
  {
    if (IsJavaScriptCallbackType(namedType))
    {
      return namedType.TypeArguments;
    }

    if (GetValueTupleElements(namedType) is { } tupleElements)
    {
      return tupleElements;
    }

    var definition = namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (namedType.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T ||
        definition == "global::System.Collections.Generic.IReadOnlyList<T>")
    {
      return namedType.TypeArguments;
    }

    if (definition is "global::System.Collections.Generic.Dictionary<TKey, TValue>" or
        "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
    {
      return new[] { namedType.TypeArguments[1] };
    }

    if (IsUnionType(namedType))
    {
      return GetUnionCaseCandidates(namedType)
          .SelectMany(candidate => GetRecordCodecConstructor(candidate, assembly)?.Parameters.Select(parameter => parameter.Type) ??
              Enumerable.Empty<ITypeSymbol>());
    }

    if (namedType.IsRecord && GetRecordCodecConstructor(namedType, assembly) is { } constructor)
    {
      return constructor.Parameters.Select(parameter => parameter.Type);
    }

    return Array.Empty<ITypeSymbol>();
  }

  // The result of analysing one union. Diagnostics are declaration diagnostics; the declaration
  // pipeline reports them, and codec resolution only reads whether there are any.
  private sealed class ExpoUnionAnalysis
  {
    public List<ExpoDiagnosticModel> Diagnostics { get; } = new();

    // Set when the union is valid. Codecs is the scratch collector that holds the payload codec
    // models the union resolved, so a caller adopts it with the union model.
    public ExpoGeneratedUnionCodecModel? Model { get; set; }

    public ExpoCodecCollector? Codecs { get; set; }

    // EXPOJSI033 to 035 of enums that the payloads use. They are reported where the union is used, by
    // the provider, never by the declaration pipeline, so a bad enum used in many places reports once.
    public List<ExpoDiagnosticModel> EnumDiagnostics { get; } = new();
  }

  // Analysing a union resolves its payload codecs, which can resolve the union again. The
  // in-progress set turns that re-entry into the recursive-union diagnostic instead of an
  // unbounded recursion, whatever type position the path goes through.
  private static ExpoUnionAnalysis AnalyzeUnion(INamedTypeSymbol union, ExpoCodecCollector codecs)
  {
    var state = codecs.UnionAnalysis;
    if (!state.InProgress.Add(union))
    {
      state.Reentered.Add(union);
      var reentry = new ExpoUnionAnalysis();
      reentry.Diagnostics.Add(CreateRecursiveUnionDiagnostic(union));
      return reentry;
    }

    try
    {
      var analysis = AnalyzeUnionCases(union, codecs);
      if (state.Reentered.Remove(union))
      {
        analysis.Diagnostics.Clear();
        analysis.Diagnostics.Add(CreateRecursiveUnionDiagnostic(union));
        analysis.Model = null;
        analysis.Codecs = null;
      }

      return analysis;
    }
    finally
    {
      state.InProgress.Remove(union);
    }
  }

  private static ExpoDiagnosticModel CreateRecursiveUnionDiagnostic(INamedTypeSymbol union) =>
      new(
          ExpoModulesDiagnostics.InvalidUnionDeclaration.Id,
          union.Locations.FirstOrDefault(),
          new EquatableArray<string>(new[] { union.ToDisplayString(), "it contains itself" })
      );

  private static ExpoUnionAnalysis AnalyzeUnionCases(INamedTypeSymbol union, ExpoCodecCollector codecs)
  {
    var analysis = new ExpoUnionAnalysis();
    var declarationRejection = GetUnionDeclarationRejection(union, codecs.Assembly, out var candidates);
    if (declarationRejection is not null)
    {
      analysis.Diagnostics.Add(new ExpoDiagnosticModel(
          ExpoModulesDiagnostics.InvalidUnionDeclaration.Id,
          union.Locations.FirstOrDefault(),
          new EquatableArray<string>(new[] { union.ToDisplayString(), declarationRejection })
      ));
      return analysis;
    }

    var scratch = codecs.Fork();
    var cases = new List<UnionCaseCandidate>();
    foreach (var caseType in candidates)
    {
      var rejection = GetUnionCaseRejection(union, caseType, scratch, analysis.EnumDiagnostics, out var candidate);
      if (rejection is not null)
      {
        analysis.Diagnostics.Add(CreateInvalidUnionCase(caseType, union, rejection));
        continue;
      }

      cases.Add(candidate!);
    }

    if (analysis.Diagnostics.Count > 0)
    {
      return analysis;
    }

    for (var later = 1; later < cases.Count; later++)
    {
      var earlier = cases.Take(later).FirstOrDefault(item =>
          SymbolEqualityComparer.Default.Equals(item.Payload.Type, cases[later].Payload.Type));
      if (earlier is not null)
      {
        analysis.Diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.DuplicateUnionPayload.Id,
            cases[later].CaseType.Locations.FirstOrDefault(),
            new EquatableArray<string>(new[]
            {
                union.ToDisplayString(),
                earlier.CaseType.Name,
                cases[later].CaseType.Name,
                cases[later].Payload.Type.ToDisplayString(),
            })
        ));
      }
    }

    if (analysis.Diagnostics.Count > 0)
    {
      return analysis;
    }

    var lastNumber = cases.FindLastIndex(item => (item.Kinds & ExpoJavaScriptKinds.Number) != 0);
    for (var later = 1; later < cases.Count; later++)
    {
      var laterIsGatedInteger = GetIntegerRange(cases[later].Payload.Type) is not null && later != lastNumber;
      var earlier = cases.Take(later).FirstOrDefault(item =>
          AlwaysTakesFirst(item, cases[later], laterIsGatedInteger, scratch));
      if (earlier is not null)
      {
        analysis.Diagnostics.Add(new ExpoDiagnosticModel(
            ExpoModulesDiagnostics.UnreachableUnionCase.Id,
            cases[later].CaseType.Locations.FirstOrDefault(),
            new EquatableArray<string>(new[]
            {
                union.ToDisplayString(),
                cases[later].CaseType.Name,
                earlier.CaseType.Name,
            })
        ));
      }
    }

    if (analysis.Diagnostics.Count > 0)
    {
      return analysis;
    }

    var unionTypeName = union.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    var lastNumberCase = cases.FindLastIndex(item => (item.Kinds & ExpoJavaScriptKinds.Number) != 0);
    var caseModels = cases.Select((item, index) =>
    {
      var range = GetIntegerRange(item.Payload.Type);
      var gate = range is not null && index != lastNumberCase
          ? $"global::System.Double.IsInteger(__expoNumber) && __expoNumber >= {range.Min} && __expoNumber {(range.ExclusiveMax ? "<" : "<=")} {range.Max}"
          : string.Empty;
      return new ExpoGeneratedUnionCaseModel(
          item.CaseType.Name,
          item.CaseType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
          item.Property.Name,
          item.Payload.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
          item.Codec,
          item.Kinds,
          gate,
          GetUnionPayloadTest(item, scratch));
    }).ToArray();
    analysis.Model = new ExpoGeneratedUnionCodecModel(
        $"{SanitizeIdentifier(union.Name)}UnionCodec_{EncodeTypeIdentity(unionTypeName)}",
        unionTypeName,
        union.Name,
        new EquatableArray<ExpoGeneratedUnionCaseModel>(caseModels),
        caseModels.Any(item => HoldsLeaves(item.PayloadCodec)) ? ExpoResourceOwnership.HoldsLeaves : ExpoResourceOwnership.Borrowed,
        union.Locations.FirstOrDefault());
    analysis.Codecs = scratch;
    return analysis;
  }

  private static ExpoCodecDescriptor UnionCodecDescriptor(ExpoGeneratedUnionCodecModel codec) =>
      OrdinaryCodec(codec.CodecTypeName) with { ResourceOwnership = codec.ResourceOwnership };

  // A valid union resolves to one ordinary codec. An invalid union resolves to no codec and adds
  // no diagnostic here: the declaration pipeline reports it once, and the using position reports
  // its own unsupported-type diagnostic.
  private static ExpoCodecDescriptor? TryGetUnionCodec(
      INamedTypeSymbol union,
      List<ExpoDiagnosticModel> diagnostics,
      ExpoCodecCollector codecs)
  {
    // Case order is not available from metadata, so a union from another assembly is rejected where
    // it is used. The comparison is on the assembly symbol, never on a syntax test: an IDE
    // compilation reference yields source symbols.
    if (!SymbolEqualityComparer.Default.Equals(union.ContainingAssembly, codecs.Assembly))
    {
      diagnostics.Add(new ExpoDiagnosticModel(
          ExpoModulesDiagnostics.InvalidUnionDeclaration.Id,
          codecs.UseSite,
          new EquatableArray<string>(new[]
          {
              union.ToDisplayString(),
              $"it is declared in referenced assembly '{union.ContainingAssembly.Name}'; declare the union in the project that uses it",
          })
      ));
      return null;
    }

    var unionTypeName = union.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    var existing = codecs.Unions.FirstOrDefault(model => model.UnionTypeName == unionTypeName);
    if (existing is not null)
    {
      return UnionCodecDescriptor(existing);
    }

    var analysis = AnalyzeUnion(union, codecs);

    // The provider dedupes these, so a bad enum used here and elsewhere reports once.
    diagnostics.AddRange(analysis.EnumDiagnostics);
    if (analysis.Model is null)
    {
      return null;
    }

    codecs.Adopt(analysis.Codecs!);
    codecs.Unions.Add(analysis.Model);
    return UnionCodecDescriptor(analysis.Model);
  }

  // A list element or dictionary value that is object or JavaScriptObject, directly or through
  // nested lists and dictionaries. A record or a tuple ends the walk: it is an ordinary payload.
  private static bool IsOrHoldsFreeFormOrObjectHandle(ITypeSymbol type) =>
      IsObjectType(type) ||
      type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == JavaScriptObjectMetadataName ||
      (GetListOrDictionaryElement(type) is { } element && IsOrHoldsFreeFormOrObjectHandle(element));

  private static ITypeSymbol? GetListOrDictionaryElement(ITypeSymbol type)
  {
    if (type is not INamedTypeSymbol named)
    {
      return null;
    }

    return named.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) switch
    {
      "global::System.Collections.Generic.IReadOnlyList<T>" => named.TypeArguments[0],
      "global::System.Collections.Generic.Dictionary<TKey, TValue>" or
      "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>" => named.TypeArguments[1],
      _ => null,
    };
  }

  // The JavaScript kinds a payload type decodes. None means the type is not a union payload.
  private static ExpoJavaScriptKinds GetUnionPayloadKinds(ITypeSymbol payloadType, ExpoCodecCollector codecs)
  {
    var name = payloadType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (name == JavaScriptValueMetadataName)
    {
      return ExpoJavaScriptKinds.All;
    }

    if (IsUnionType(payloadType))
    {
      // The nested union resolved first, so its model is in the collector.
      return codecs.Unions
          .FirstOrDefault(model => model.UnionTypeName == name)?.Cases.Values
          .Aggregate(ExpoJavaScriptKinds.None, (kinds, item) => kinds | item.Kinds) ?? ExpoJavaScriptKinds.None;
    }

    if (payloadType.TypeKind == TypeKind.Enum)
    {
      return UsesNumberEnumRepresentation(payloadType, null) ? ExpoJavaScriptKinds.Number : ExpoJavaScriptKinds.String;
    }

    if (payloadType.SpecialType == SpecialType.System_String || TryGetConvertibleCodec(payloadType) is not null)
    {
      return ExpoJavaScriptKinds.String;
    }

    if (payloadType.SpecialType == SpecialType.System_Boolean)
    {
      return ExpoJavaScriptKinds.Bool;
    }

    if (IsNumberSpecialType(payloadType.SpecialType))
    {
      return ExpoJavaScriptKinds.Number;
    }

    if (payloadType is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte } ||
        name is ArrayBufferMetadataName or "global::System.Memory<byte>" or "global::System.ReadOnlyMemory<byte>")
    {
      return ExpoJavaScriptKinds.ArrayBuffer;
    }

    if (ViewCodecs.ContainsKey(name) || payloadType is INamedTypeSymbol { IsRecord: true })
    {
      return ExpoJavaScriptKinds.Object;
    }

    // A tuple payload reaches here only when its codec resolved, so it has two or more elements.
    if (payloadType is INamedTypeSymbol { IsTupleType: true })
    {
      return ExpoJavaScriptKinds.Object;
    }

    if (payloadType is INamedTypeSymbol namedType &&
        namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) is
            "global::System.Collections.Generic.IReadOnlyList<T>" or
            "global::System.Collections.Generic.Dictionary<TKey, TValue>" or
            "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>")
    {
      return ExpoJavaScriptKinds.Object;
    }

    return ExpoJavaScriptKinds.None;
  }

  private const string UnionCaseProbeName = "global::Expo.ModulesCore.Codecs.UnionCaseProbe";

  // The text that the tests of string payloads share. The first test that needs the string reads it.
  private const string UnionTextExpression = "(__expoText ??= value.AsString())";

  // @ref docs/specs/modules-core-codecs.md "Union Cases Are Tested Before They Are Attempted"
  // A C# bool expression over the union Decode locals that is false only for a value that the
  // payload codec refuses, or the empty string when no such test is cheap. Each test reads what the
  // codec reads, as the codec does, so it never refuses a value that the codec accepts. A dictionary
  // has no test, because an array decodes as a dictionary and a test that refused it would change the
  // case that wins.
  private static string GetUnionPayloadTest(UnionCaseCandidate item, ExpoCodecCollector codecs)
  {
    var type = item.Payload.Type;
    var name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    if (IsUnionType(type))
    {
      return GetNestedUnionTest(name, codecs);
    }

    if (type.TypeKind == TypeKind.Enum)
    {
      return UsesNumberEnumRepresentation(type, null)
          ? GetNumberEnumTest((INamedTypeSymbol)type)
          : GetStringEnumTest(name, codecs);
    }

    switch (name)
    {
      case "global::System.Uri":
        return $"global::System.Uri.TryCreate({UnionTextExpression}, global::System.UriKind.Absolute, out _)";
      case "global::System.Guid":
        return $"global::System.Guid.TryParse({UnionTextExpression}, out _)";
      case "global::System.DateTimeOffset":
        return $"global::System.DateTimeOffset.TryParse({UnionTextExpression}, global::System.Globalization.CultureInfo.InvariantCulture, global::System.Globalization.DateTimeStyles.RoundtripKind, out _)";
      case "global::System.TimeSpan":
        return $"global::System.TimeSpan.TryParse({UnionTextExpression}, global::System.Globalization.CultureInfo.InvariantCulture, out _)";
      case TypedArrayMetadataName:
        return $"{UnionCaseProbeName}.IsTypedArray(value, runtime, context)";
      case DataViewMetadataName:
        return $"{UnionCaseProbeName}.IsDataView(value, runtime, context)";
    }

    if (IsTypedArrayKindName(name))
    {
      // The member of TypedArrayKind has the name of the view type.
      return $"{UnionCaseProbeName}.IsTypedArray(value, runtime, context, global::Expo.ModulesCore.TypedArrayKind.{type.Name})";
    }

    if (type is INamedTypeSymbol { IsTupleType: true })
    {
      var tuple = codecs.Tuples.FirstOrDefault(model => model.TupleTypeName == item.Codec.ValueTypeName);
      if (tuple is null)
      {
        return string.Empty;
      }

      return tuple.IsLabeled ? GetRequiredPropertiesTest(tuple.Elements.Values) : $"{UnionCaseProbeName}.IsArray(value, runtime, context)";
    }

    if (codecs.Records.FirstOrDefault(model => model.RecordTypeName == name) is { } record)
    {
      return GetRequiredPropertiesTest(record.Fields.Values);
    }

    return type is INamedTypeSymbol named &&
        named.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::System.Collections.Generic.IReadOnlyList<T>"
        ? $"{UnionCaseProbeName}.IsArray(value, runtime, context)"
        : string.Empty;
  }

  // The record codec throws on the first required property that reads as undefined, in field order.
  // A property that is optional, nullable, or defaulted accepts undefined, so it is not tested.
  private static string GetRequiredPropertiesTest(IReadOnlyList<ExpoGeneratedRecordFieldModel> fields)
  {
    var names = fields
        .Where(field => field.Kind == ExpoRecordFieldKind.Required)
        .Select(field => $"\"{EscapeString(field.JavaScriptName)}\"")
        .ToArray();
    return names.Length == 0 ? string.Empty : $"{UnionCaseProbeName}.HasProperties(value, {string.Join(", ", names)})";
  }

  // The string enum codec is a switch over the declared strings.
  private static string GetStringEnumTest(string enumTypeName, ExpoCodecCollector codecs)
  {
    var model = codecs.Enums.FirstOrDefault(item => item.EnumTypeName == enumTypeName);
    if (model is null || model.Members.Values.Count == 0)
    {
      return string.Empty;
    }

    var strings = model.Members.Values.Select(member => $"\"{EscapeString(member.JavaScriptName)}\"");
    return $"{UnionTextExpression} is {string.Join(" or ", strings)}";
  }

  // The number enum codec accepts a whole number in range only when Enum.IsDefined holds, so the
  // test lists each declared value once. The integer gate of the case runs before the test.
  private static string GetNumberEnumTest(INamedTypeSymbol enumType)
  {
    var values = GetEnumMembers(enumType)
        .Select(member => Convert.ToDouble(member.Field.ConstantValue, CultureInfo.InvariantCulture))
        .Distinct()
        .Select(number => number.ToString("R", CultureInfo.InvariantCulture) + "d")
        .ToArray();
    return values.Length == 0 ? string.Empty : $"__expoNumber is {string.Join(" or ", values)}";
  }

  // The nested codec accepts a value only through one of its cases, so the test passes when one case
  // passes its kind, its integer gate, and its own test. A case that takes every kind, or a union
  // where no case has a gate or a test, has no test that could refuse a value.
  private static string GetNestedUnionTest(string unionTypeName, ExpoCodecCollector codecs)
  {
    var union = codecs.Unions.FirstOrDefault(model => model.UnionTypeName == unionTypeName);
    if (union is null)
    {
      return string.Empty;
    }

    var parts = new List<string>();
    var refines = false;
    foreach (var unionCase in union.Cases.Values)
    {
      if (unionCase.Kinds == ExpoJavaScriptKinds.All)
      {
        return string.Empty;
      }

      var condition = GetUnionKindCondition(unionCase);
      refines |= unionCase.IntegerGate.Length > 0 || unionCase.PayloadTest.Length > 0;
      parts.Add(unionCase.PayloadTest.Length == 0 ? $"({condition})" : $"({condition}) && ({unionCase.PayloadTest})");
    }

    return refines ? string.Join(" || ", parts) : string.Empty;
  }

  private sealed record IntegerRange(string Min, string Max, bool ExclusiveMax, decimal Low, decimal High);

  // The range of an integer payload, or of a number enum through its underlying type. The literals
  // are emitted verbatim into the integer gate. long and ulong use an exclusive upper bound because
  // (double)long.MaxValue is 2^63, which long cannot hold.
  private static IntegerRange? GetIntegerRange(ITypeSymbol payloadType)
  {
    var type = payloadType;
    if (payloadType is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } underlying })
    {
      if (!UsesNumberEnumRepresentation(payloadType, null))
      {
        return null;
      }

      type = underlying;
    }

    return type.SpecialType switch
    {
      SpecialType.System_SByte => new IntegerRange("-128d", "127d", false, sbyte.MinValue, sbyte.MaxValue),
      SpecialType.System_Byte => new IntegerRange("0d", "255d", false, byte.MinValue, byte.MaxValue),
      SpecialType.System_Int16 => new IntegerRange("-32768d", "32767d", false, short.MinValue, short.MaxValue),
      SpecialType.System_UInt16 => new IntegerRange("0d", "65535d", false, ushort.MinValue, ushort.MaxValue),
      SpecialType.System_Int32 => new IntegerRange("-2147483648d", "2147483647d", false, int.MinValue, int.MaxValue),
      SpecialType.System_UInt32 => new IntegerRange("0d", "4294967295d", false, uint.MinValue, uint.MaxValue),
      SpecialType.System_Int64 => new IntegerRange("-9223372036854775808d", "9223372036854775808d", true, long.MinValue, long.MaxValue),
      SpecialType.System_UInt64 => new IntegerRange("0d", "18446744073709551616d", true, ulong.MinValue, ulong.MaxValue),
      _ => null,
    };
  }

  private const string JavaScriptValueDictionaryName =
      "global::System.Collections.Generic.Dictionary<string, global::Expo.JSI.JavaScriptValue>";
  private const string JavaScriptValueReadOnlyDictionaryName =
      "global::System.Collections.Generic.IReadOnlyDictionary<string, global::Expo.JSI.JavaScriptValue>";
  private const string JavaScriptValueListName =
      "global::System.Collections.Generic.IReadOnlyList<global::Expo.JSI.JavaScriptValue>";

  // True when `earlier` always takes every value that `later` could take, so `later` is never
  // chosen. Rules 1 to 10 of the unreachable-case list in
  // `### Requirement: Named Unions Decode Cases In Declaration Order`; rule 8 also reads the record
  // field kind and the tuple element kind, because a defaulted or optional earlier field does not
  // make the earlier record or tuple fail where a later one would decode.
  private static bool AlwaysTakesFirst(
      UnionCaseCandidate earlier,
      UnionCaseCandidate later,
      bool laterIsGatedInteger,
      ExpoCodecCollector codecs)
  {
    var earlierType = earlier.Payload.Type;
    var earlierName = earlierType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    var laterType = later.Payload.Type;

    // 1. JavaScriptValue takes every value.
    if (earlierName == JavaScriptValueMetadataName)
    {
      return true;
    }

    // 2. double and float take every number.
    if (later.Kinds == ExpoJavaScriptKinds.Number &&
        earlierType.SpecialType is SpecialType.System_Double or SpecialType.System_Single)
    {
      return true;
    }

    // 3. A gated integer case is taken by an earlier (so also gated) integer type whose range holds it.
    if (laterIsGatedInteger &&
        earlierType.TypeKind != TypeKind.Enum &&
        GetIntegerRange(earlierType) is { } outer &&
        GetIntegerRange(laterType) is { } inner &&
        outer.Low <= inner.Low &&
        inner.High <= outer.High)
    {
      return true;
    }

    // 4. string takes every string.
    if (later.Kinds == ExpoJavaScriptKinds.String && earlierType.SpecialType == SpecialType.System_String)
    {
      return true;
    }

    // 5. A binary payload takes every ArrayBuffer.
    if (later.Kinds == ExpoJavaScriptKinds.ArrayBuffer &&
        earlier.Kinds == ExpoJavaScriptKinds.ArrayBuffer &&
        earlierName is ArrayBufferMetadataName or "byte[]" or "global::System.Memory<byte>" or "global::System.ReadOnlyMemory<byte>")
    {
      return true;
    }

    // A tuple model is found by the candidate's ValueTypeName, the tuple key, which keeps element
    // names and nullable annotations. The FullyQualifiedFormat name drops nullable annotations.
    var earlierTuple = codecs.Tuples.FirstOrDefault(model => model.TupleTypeName == earlier.Codec.ValueTypeName);
    var laterTuple = codecs.Tuples.FirstOrDefault(model => model.TupleTypeName == later.Codec.ValueTypeName);

    // 6. A JavaScriptValue dictionary, or a record or labeled tuple of JavaScriptValue members only,
    //    takes every object.
    var earlierRecord = codecs.Records.FirstOrDefault(model => model.RecordTypeName == earlierName);
    if (later.Kinds == ExpoJavaScriptKinds.Object &&
        (earlierName is JavaScriptValueDictionaryName or JavaScriptValueReadOnlyDictionaryName ||
         earlierRecord is not null &&
         earlierRecord.Fields.Values.All(field => field.Codec.ValueTypeName == JavaScriptValueMetadataName) ||
         earlierTuple is { IsLabeled: true } &&
         earlierTuple.Elements.Values.All(element => element.Codec.ValueTypeName == JavaScriptValueMetadataName)))
    {
      return true;
    }

    // 7. A JavaScriptValue list takes every array, and a list of E takes an unlabeled tuple whose
    //    every element is E or the type E is the nullable form of.
    var laterIsList = laterType is INamedTypeSymbol laterNamed &&
        laterNamed.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
        "global::System.Collections.Generic.IReadOnlyList<T>";
    if (earlierName == JavaScriptValueListName && (laterIsList || laterTuple is { IsLabeled: false }))
    {
      return true;
    }

    if (laterTuple is { IsLabeled: false } &&
        earlierType is INamedTypeSymbol earlierNamed &&
        earlierNamed.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ==
        "global::System.Collections.Generic.IReadOnlyList<T>")
    {
      var listElementName = GetCodecTypeArgumentName(earlierNamed.TypeArguments.Single());
      if (laterTuple.Elements.Values.All(element =>
              element.Codec.ValueTypeName == listElementName ||
              listElementName == element.Codec.ValueTypeName + "?"))
      {
        return true;
      }
    }

    // 9. A TypedArray payload takes every typed array of the eleven kinds.
    if (earlierName == TypedArrayMetadataName &&
        IsTypedArrayKindName(laterType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
    {
      return true;
    }

    // 10. An unlabeled tuple takes a later unlabeled tuple of the same length when every earlier
    //     element that is not JavaScriptValue has, at the same index, the same type or a type it is
    //     the nullable form of.
    if (earlierTuple is { IsLabeled: false } &&
        laterTuple is { IsLabeled: false } &&
        earlierTuple.Elements.Values.Count == laterTuple.Elements.Values.Count &&
        earlierTuple.Elements.Values
            .Select((element, index) => (Earlier: element.Codec.ValueTypeName, Later: laterTuple.Elements.Values[index].Codec.ValueTypeName))
            .All(pair => pair.Earlier == JavaScriptValueMetadataName || pair.Earlier == pair.Later || pair.Earlier == pair.Later + "?"))
    {
      return true;
    }

    // 8. A record or labeled tuple takes a later record or labeled tuple when every
    //    non-JavaScriptValue field of the earlier one has a later field with the same JavaScript
    //    name, the same type or a type it is the nullable form of, and, when the earlier field is
    //    required, a required later field.
    var laterRecord = codecs.Records.FirstOrDefault(model =>
        model.RecordTypeName == laterType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
    var earlierFields = earlierRecord?.Fields.Values ?? (earlierTuple is { IsLabeled: true } ? earlierTuple.Elements.Values : null);
    var laterFields = laterRecord?.Fields.Values ?? (laterTuple is { IsLabeled: true } ? laterTuple.Elements.Values : null);
    return earlierFields is not null &&
        laterFields is not null &&
        earlierFields
            .Where(field => field.Codec.ValueTypeName != JavaScriptValueMetadataName)
            .All(field => laterFields.Any(other =>
                other.JavaScriptName == field.JavaScriptName &&
                (other.Codec.ValueTypeName == field.Codec.ValueTypeName ||
                 field.Codec.ValueTypeName == other.Codec.ValueTypeName + "?") &&
                (field.Kind != ExpoRecordFieldKind.Required || other.Kind == ExpoRecordFieldKind.Required)));
  }

  private sealed record UnionCaseCandidate(
      INamedTypeSymbol CaseType,
      IParameterSymbol Payload,
      IPropertySymbol Property,
      ExpoCodecDescriptor Codec,
      ExpoJavaScriptKinds Kinds);

  private static ExpoDiagnosticModel CreateInvalidUnionCase(INamedTypeSymbol type, INamedTypeSymbol union, string reason) =>
      new(
          ExpoModulesDiagnostics.InvalidUnionCase.Id,
          type.Locations.FirstOrDefault(),
          new EquatableArray<string>(new[] { type.ToDisplayString(), union.ToDisplayString(), reason })
      );

  private static string? GetUnionCaseRejection(
      INamedTypeSymbol union,
      INamedTypeSymbol caseType,
      ExpoCodecCollector scratch,
      List<ExpoDiagnosticModel> enumDiagnostics,
      out UnionCaseCandidate? candidate)
  {
    candidate = null;
    if (!caseType.IsRecord || !caseType.IsSealed)
    {
      return "it must be a sealed record";
    }

    if (caseType.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
    {
      return "it must be public or internal";
    }

    var parameters = GetPositionalParameters(caseType);
    if (parameters.Count == 0)
    {
      return "it has no payload; give it one positional parameter, and use a C# enum payload for a fixed set of values";
    }

    if (parameters.Count > 1)
    {
      return $"it has {parameters.Count} positional parameters; group the values in a record and use that record as the payload";
    }

    var payload = parameters[0];
    if (payload.HasExplicitDefaultValue)
    {
      return "its payload has a default value";
    }

    var payloadType = payload.Type;
    if (payloadType is INamedTypeSymbol { ConstructedFrom.SpecialType: SpecialType.System_Nullable_T } ||
        (payloadType.IsReferenceType && payloadType.NullableAnnotation == NullableAnnotation.Annotated))
    {
      return "its payload is nullable; make the union nullable where it is used instead";
    }

    // Inside the union body a case named like its payload type binds the name to the case.
    if (IsUnionCaseType(payloadType) &&
        SymbolEqualityComparer.Default.Equals(((INamedTypeSymbol)payloadType).BaseType, union))
    {
      return $"its payload type binds to the case '{payloadType.Name}' of this union; rename that case or qualify the payload type";
    }

    if (WalkUnionPayload(payloadType, union, scratch.Assembly, new VisitedTypes()) ==
        UnionPayloadWalk.Cycle)
    {
      return $"its payload type '{payloadType.ToDisplayString()}' contains itself, which generated codecs do not support";
    }

    if (FindDelegate(payloadType) is not null)
    {
      return $"its payload type '{payloadType.ToDisplayString()}' contains a delegate, {DelegateParameterOnly}";
    }

    // The record-field rule: the union codec calls the payload codec directly with Decode and
    // Encode, so the payload needs both. A shared-object payload stays out of unions, because a
    // union picks a case by value kind and first successful decode, and a record case can decode a
    // shared-object instance of the same kind. Usage-level [JSEnum] is not read.
    // @ref docs/specs/modules-core-codecs.md "Named Unions Decode Cases In Declaration Order"
    var payloadDiagnostics = new List<ExpoDiagnosticModel>();
    var codec = IsUnionCaseType(payloadType) || IsSharedObjectRelatedType(payloadType)
        ? null
        : GetCodec(payloadType, payloadDiagnostics, scratch);
    var enumErrors = payloadDiagnostics.Where(item => IsEnumDeclarationDiagnostic(item.DescriptorId)).ToArray();
    enumDiagnostics.AddRange(enumErrors);
    if (codec is null && payloadType.TypeKind == TypeKind.Enum && enumErrors.Length > 0)
    {
      var ids = enumErrors.Select(item => item.DescriptorId).Distinct().OrderBy(id => id, StringComparer.Ordinal);
      return $"its payload enum '{payloadType.ToDisplayString()}' has an invalid declaration ({string.Join(", ", ids)})";
    }
    // EXPOJSI039 is not reported from a payload: the case carries the tuple and its reason, once
    // per union declaration, also for an unused union.
    var tupleError = payloadDiagnostics.FirstOrDefault(item => item.DescriptorId == ExpoModulesDiagnostics.InvalidTuple.Id);
    if (codec is null && tupleError is not null)
    {
      return $"its payload holds tuple '{tupleError.Arguments.Values[0]}', which cannot cross to JavaScript: {tupleError.Arguments.Values[1]}";
    }

    if (codec is not
      {
        Shape: ExpoCodecShape.JavaScriptCodec,
        Capabilities: ExpoCodecCapabilities.DecodeAndEncode,
      })
    {
      return $"its payload type '{payloadType.ToDisplayString()}' has no union codec";
    }

    // @ref docs/specs/modules-core-codecs.md "Named Unions Decode Cases In Declaration Order"
    if (GetListOrDictionaryElement(payloadType) is { } element && IsOrHoldsFreeFormOrObjectHandle(element))
    {
      return $"its payload type '{payloadType.ToDisplayString()}' holds free-form values or JavaScriptObject in a list or dictionary, so it takes almost every array or object and would hide later cases; use a JavaScriptValue case, or a record with a free-form field";
    }

    var kinds = GetUnionPayloadKinds(payloadType, scratch);
    if (kinds == ExpoJavaScriptKinds.None)
    {
      return $"its payload type '{payloadType.ToDisplayString()}' has no union codec";
    }

    var property = caseType.GetMembers(payload.Name).OfType<IPropertySymbol>().FirstOrDefault();
    if (property?.GetMethod is not { DeclaredAccessibility: Accessibility.Public or Accessibility.Internal })
    {
      return "its payload property is not readable by generated code";
    }

    candidate = new UnionCaseCandidate(caseType, payload, property, codec, kinds);
    return null;
  }

  // A record outside a union that derives from it. The [Union] pipeline sees only the union and
  // its nested types, so these are found from the record declarations.
  private static ExpoDiagnosticModel? CreateForeignUnionCaseDiagnostic(
      GeneratorSyntaxContext context,
      CancellationToken cancellationToken)
  {
    if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol typeSymbol ||
        typeSymbol.BaseType is not { } baseType ||
        !IsUnionType(baseType) ||
        SymbolEqualityComparer.Default.Equals(typeSymbol.ContainingType, baseType) ||
        typeSymbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) != context.Node)
    {
      return null;
    }

    return CreateInvalidUnionCase(typeSymbol, baseType, "it is not nested directly in the union");
  }

  private static string? GetUnionDeclarationRejection(
      INamedTypeSymbol union,
      IAssemblySymbol assembly,
      out IReadOnlyList<INamedTypeSymbol> candidates)
  {
    candidates = Array.Empty<INamedTypeSymbol>();
    if (union.TypeKind != TypeKind.Class || !union.IsRecord || !union.IsAbstract)
    {
      return "it must be an abstract record class";
    }

    for (var type = union; type is not null; type = type.ContainingType)
    {
      if (type.TypeParameters.Length > 0)
      {
        return "it must not be generic or nested in a generic type";
      }
    }

    if (union.DeclaringSyntaxReferences
        .Select(reference => reference.GetSyntax())
        .OfType<RecordDeclarationSyntax>()
        .Any(declaration => declaration.ParameterList is not null))
    {
      return "it must not have a parameter list";
    }

    for (var type = union; type is not null; type = type.ContainingType)
    {
      if (type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
      {
        return "it and every containing type must be public or internal";
      }
    }

    var found = GetUnionCaseCandidates(union);
    if (found.Count == 0)
    {
      return "it declares no cases; a case is a nested sealed record that derives from it";
    }

    // Case order comes from source positions, which are comparable only inside one declaration.
    if (found.Select(candidate => candidate.DeclaringSyntaxReferences[0].GetSyntax().Parent).Distinct().Count() > 1)
    {
      return "its cases must all be declared in one partial declaration";
    }

    foreach (var candidate in found)
    {
      var parameters = GetPositionalParameters(candidate);
      if (parameters.Count == 1 &&
          WalkUnionPayload(parameters[0].Type, union, assembly, new VisitedTypes()) ==
          UnionPayloadWalk.ReachesUnion)
      {
        return $"it contains itself through case '{candidate.Name}'";
      }
    }

    candidates = found;
    return null;
  }

  private static EquatableArray<ExpoDiagnosticModel> CreateUnionDeclarationDiagnostics(
      GeneratorAttributeSyntaxContext context,
      CancellationToken cancellationToken)
  {
    cancellationToken.ThrowIfCancellationRequested();
    if (context.TargetSymbol is not INamedTypeSymbol union)
    {
      return default;
    }

    var analysis = AnalyzeUnion(union, new ExpoCodecCollector(context.SemanticModel.Compilation.Assembly));
    return new EquatableArray<ExpoDiagnosticModel>(analysis.Diagnostics);
  }
}
