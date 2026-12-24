using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

public sealed partial class ExpoModulesGenerator
{
  private static readonly string[] ReservedSharedObjectMemberNames =
  {
    "release", "constructor", "__proto__", "addListener", "removeListener",
    "removeAllListeners", "emit", "listenerCount", "removeSubscription",
  };

  private static void ValidateSharedObjectEventNames(
      string typeName,
      List<ExpoEventModel> events,
      List<ExpoDiagnosticModel> diagnostics)
  {
    var collidingIndexes = events
        .Select((@event, index) => (@event, index))
        .Where(item => item.@event.IsDispatchable)
        .GroupBy(item => item.@event.JavaScriptName, StringComparer.Ordinal)
        .Where(group => group.Count() > 1)
        .SelectMany(group => group.Select(item => item.index))
        .ToArray();
    foreach (var index in collidingIndexes)
    {
      var @event = events[index];
      diagnostics.Add(new ExpoDiagnosticModel(
          ExpoModulesDiagnostics.DuplicateSharedObjectEventName.Id,
          @event.Location,
          new EquatableArray<string>(new[] { typeName, @event.PropertyName, @event.JavaScriptName })
      ));
      events[index] = @event with { IsDispatchable = false };
    }
  }

  private static bool ReportReservedSharedObjectMemberName(
      string typeName,
      string javaScriptName,
      Location? location,
      List<ExpoDiagnosticModel> diagnostics)
  {
    if (!ReservedSharedObjectMemberNames.Contains(javaScriptName, StringComparer.Ordinal))
    {
      return false;
    }
    diagnostics.Add(new ExpoDiagnosticModel(
        ExpoModulesDiagnostics.InvalidSharedObjectMemberName.Id,
        location,
        new EquatableArray<string>(new[] { typeName, javaScriptName, "reserved for the shared object prototype" })
    ));
    return true;
  }

  private static List<ExpoFunctionModel> RemoveInaccessibleSharedObjectMethods(
      INamedTypeSymbol typeSymbol,
      List<ExpoFunctionModel> functions,
      List<ExpoDiagnosticModel> diagnostics)
  {
    var inaccessibleMethodSignatures = new HashSet<string>(StringComparer.Ordinal);
    foreach (var member in typeSymbol.GetMembers().OfType<IMethodSymbol>())
    {
      if (member.MethodKind != MethodKind.Ordinary ||
          member.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal ||
          !member.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == JSAttributeMetadataName))
      {
        continue;
      }
      inaccessibleMethodSignatures.Add(GetMethodSignature(member.Name, member.Parameters.Select(parameter => parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))));
      diagnostics.Add(CreateUnsupportedSharedObjectUsage(member.Name, "it is not public or internal", member.Locations.FirstOrDefault()));
    }
    return inaccessibleMethodSignatures.Count == 0
        ? functions
        : functions.Where(function => !inaccessibleMethodSignatures.Contains(GetMethodSignature(function.MethodName, function.Parameters.Values.Select(parameter => parameter.TypeName)))).ToList();
  }

  // @ref docs/specs/modules-core-shared-objects.md "Unexported Shared-Object Members Are Build Diagnostics"
  // A module or shared-object model reads only the members its own class declares, so a [JS]
  // member of any other class that derives from SharedObject reaches no model. This provider is
  // the only place that sees it.
  private static ExpoDiagnosticModel? CreateUnexportedSharedObjectMemberDiagnostic(
      GeneratorAttributeSyntaxContext context,
      CancellationToken cancellationToken)
  {
    cancellationToken.ThrowIfCancellationRequested();
    var member = context.TargetSymbol;
    if (member.ContainingType is not INamedTypeSymbol type ||
        !DerivesFromSharedObject(type) ||
        type.GetAttributes().Any(attribute =>
            attribute.AttributeClass?.ToDisplayString() is
                ExpoModuleAttributeMetadataName or ExpoSharedObjectAttributeMetadataName))
    {
      return null;
    }

    var memberName = member is IMethodSymbol { MethodKind: MethodKind.Constructor } ? type.Name : member.Name;
    var reason = type.IsAbstract
        ? $"it is declared on the abstract shared-object base '{type.Name}', and only a sealed [ExpoSharedObject] class exports [JS] members"
        : $"its class '{type.Name}' derives from SharedObject and is not marked [ExpoSharedObject]";
    return CreateUnsupportedSharedObjectUsage(memberName, reason, member.Locations.FirstOrDefault());
  }

  private static string GetMethodSignature(string methodName, IEnumerable<string> parameterTypeNames) => $"{methodName}({string.Join(", ", parameterTypeNames)})";

  private static ExpoDiagnosticModel TranslateSharedObjectMemberDiagnostic(ExpoDiagnosticModel diagnostic, string typeName)
  {
    var arguments = diagnostic.Arguments.Values;
    return diagnostic.DescriptorId switch
    {
      "EXPOJSI001" => CreateUnsupportedSharedObjectUsage(arguments[1], $"parameter '{arguments[0]}' uses unsupported type '{arguments[2]}'", diagnostic.Location),
      "EXPOJSI002" => CreateUnsupportedSharedObjectUsage(arguments[0], $"it uses unsupported return type '{arguments[1]}'", diagnostic.Location),
      "EXPOJSI004" => CreateUnsupportedSharedObjectUsage(arguments[0], $"it is {arguments[1]}", diagnostic.Location),
      "EXPOJSI005" => new ExpoDiagnosticModel(ExpoModulesDiagnostics.InvalidSharedObjectMemberName.Id, diagnostic.Location, new EquatableArray<string>(new[] { typeName, arguments[1], "a duplicate" })),
      "EXPOJSI008" => CreateUnsupportedSharedObjectUsage(arguments[1], $"callback parameter '{arguments[0]}' uses unsupported callback type '{arguments[2]}'", diagnostic.Location),
      "EXPOJSI012" => CreateUnsupportedSharedObjectUsage(arguments[0], $"parameter '{arguments[1]}' uses '{arguments[2]}', which is supported only by synchronous methods", diagnostic.Location),
      "EXPOJSI013" => CreateUnsupportedSharedObjectUsage(arguments[0], $"it declares multiple span parameters ({arguments[1]})", diagnostic.Location),
      "EXPOJSI014" => CreateUnsupportedSharedObjectUsage(arguments[0], $"it is {arguments[1]}", diagnostic.Location),
      "EXPOJSI015" => CreateUnsupportedSharedObjectUsage(arguments[0], $"it uses unsupported type '{arguments[1]}'", diagnostic.Location),
      "EXPOJSI016" => new ExpoDiagnosticModel(ExpoModulesDiagnostics.InvalidSharedObjectMemberName.Id, diagnostic.Location, new EquatableArray<string>(new[] { typeName, arguments[1], "a duplicate" })),
      _ => diagnostic,
    };
  }

  private static bool IsPolymorphicSharedObjectBase(ITypeSymbol typeSymbol) => typeSymbol.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString() is SharedObjectMetadataName;

  private static bool DerivesFromSharedObject(INamedTypeSymbol typeSymbol)
  {
    for (var baseType = typeSymbol.BaseType; baseType is not null; baseType = baseType.BaseType)
    {
      if (IsPolymorphicSharedObjectBase(baseType)) return true;
    }
    return false;
  }

  private static ExpoDiagnosticModel CreateUnsupportedSharedObjectUsage(string memberName, string reason, Location? location) => new(ExpoModulesDiagnostics.UnsupportedSharedObjectUsage.Id, location, new EquatableArray<string>(new[] { memberName, reason }));

  private static bool IsSharedObjectRelatedType(ITypeSymbol typeSymbol) => IsPolymorphicSharedObjectBase(typeSymbol) || (typeSymbol is INamedTypeSymbol namedType && DerivesFromSharedObject(namedType));

  private static string? GetDirectSharedObjectBoundaryIssue(ITypeSymbol typeSymbol, bool isParameter)
  {
    if (IsPolymorphicSharedObjectBase(typeSymbol)) return "which is the polymorphic SharedObject base";
    if (typeSymbol is INamedTypeSymbol namedType && namedType.OriginalDefinition.ToDisplayString() is SharedRefMetadataName) return "which is the SharedRef<T> managed carrier base";
    if (!HasExpoSharedObjectAttribute(typeSymbol))
    {
      if (!typeSymbol.IsAbstract) return "which is not marked [ExpoSharedObject]";
      // An authored abstract base: accepted only as a parameter, as a top-level, non-generic, non-nullable class.
      if (!isParameter) return "which is an abstract shared-object base and is supported only as a parameter";
      if (typeSymbol.NullableAnnotation == NullableAnnotation.Annotated) return "which is an abstract shared-object base and must be used without a nullable annotation";
      if (typeSymbol.ContainingType is not null || typeSymbol is INamedTypeSymbol { IsGenericType: true }) return "which is an abstract shared-object base and must be a top-level, non-generic class";
      return null;
    }
    if (typeSymbol.ContainingType is not null || typeSymbol is INamedTypeSymbol { IsGenericType: true } || !typeSymbol.IsSealed) return "which must be a top-level, non-generic, sealed [ExpoSharedObject] class";
    return null;
  }

  private static bool HasExpoSharedObjectAttribute(ITypeSymbol typeSymbol) => typeSymbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == ExpoSharedObjectAttributeMetadataName);

  private static bool TryAnalyzeSharedObjectBoundaryType(ITypeSymbol typeSymbol, string memberName, string positionDescription, bool isParameter, Location? location, List<ExpoDiagnosticModel> diagnostics, IAssemblySymbol assembly, out ExpoCodecDescriptor? codec)
  {
    codec = null;
    if (IsSharedObjectRelatedType(typeSymbol))
    {
      var issue = GetDirectSharedObjectBoundaryIssue(typeSymbol, isParameter);
      if (issue is null)
      {
        // An unattributed (authored abstract) base selects the decode-only base codec; otherwise the annotation
        // selects the nullable reference codec over the exact codec. The type argument is the exact class without `?`.
        var exact = typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        codec = !HasExpoSharedObjectAttribute(typeSymbol)
            ? SharedObjectBaseCodec($"SharedObjectBaseCodec<{exact}>")
            : SharedObjectCodec(typeSymbol.NullableAnnotation == NullableAnnotation.Annotated ? $"NullableReferenceCodec<{exact}, SharedObjectCodec<{exact}>>" : $"SharedObjectCodec<{exact}>");
        return true;
      }
      diagnostics.Add(CreateUnsupportedSharedObjectUsage(memberName, $"{positionDescription} uses shared-object type '{GetDiagnosticTypeName(typeSymbol)}', {issue}", location));
      return true;
    }
    // A valid concrete class inside a composed type resolves through GetCodec like any other child.
    // Only a type that cannot be a composite child is reported here.
    if (!TryFindNestedSharedObjectType(typeSymbol, assembly, out var nestedSharedObjectType)) return false;
    var nestedIssue = GetDirectSharedObjectBoundaryIssue(nestedSharedObjectType, isParameter: false) ?? "which is not a valid shared-object class";
    diagnostics.Add(CreateUnsupportedSharedObjectUsage(memberName, $"{positionDescription} uses shared-object type '{GetDiagnosticTypeName(nestedSharedObjectType)}' inside a composed codec, {nestedIssue}", location));
    return true;
  }

  // A valid concrete class is an ordinary codec, so it composes in every position. Module ownership
  // is a declaration-level check and does not depend on the position.
  private static ExpoCodecDescriptor? TryGetSharedObjectCodec(ITypeSymbol typeSymbol) =>
      HasExpoSharedObjectAttribute(typeSymbol) && GetDirectSharedObjectBoundaryIssue(typeSymbol, isParameter: false) is null
          ? SharedObjectCodec($"SharedObjectCodec<{typeSymbol.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>")
          : null;

  private static ExpoCodecDescriptor SharedObjectCodec(string expression) => OrdinaryCodec(expression);

  // An authored abstract base is decode-only, accepted only at parameters, and a static helper, so
  // it cannot be a composite child.
  private static ExpoCodecDescriptor SharedObjectBaseCodec(string expression) => new(expression, ExpoCodecShape.StaticHelper, ExpoCodecCapabilities.DecodeOnly, ExpoDecodeOperation.Decode, ExpoResourceOwnership.Borrowed);

  // Finds the first shared-object type inside a composed type that cannot be a composite child.
  // With includeValidClasses, a valid concrete class is found too, so a caller can ask whether a type
  // is or contains any shared object. A union case cannot hold one, so the walk skips unions.
  private static bool TryFindNestedSharedObjectType(ITypeSymbol typeSymbol, IAssemblySymbol assembly, out ITypeSymbol sharedObjectType) => TryFindNestedSharedObjectType(typeSymbol, assembly, includeValidClasses: false, out sharedObjectType);

  private static bool TryFindNestedSharedObjectType(ITypeSymbol typeSymbol, IAssemblySymbol assembly, bool includeValidClasses, out ITypeSymbol sharedObjectType) => TryFindNestedSharedObjectType(typeSymbol, assembly, includeValidClasses, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default), out sharedObjectType);

  private static bool TryFindNestedSharedObjectType(ITypeSymbol typeSymbol, IAssemblySymbol assembly, bool includeValidClasses, HashSet<ITypeSymbol> visitedTypes, out ITypeSymbol sharedObjectType)
  {
    sharedObjectType = typeSymbol;
    if (!TryVisit(visitedTypes, typeSymbol) || typeSymbol is not INamedTypeSymbol namedType) return false;
    if (namedType.IsTupleType) return TryFindFirstNestedSharedObjectType(namedType.TupleElements.Select(element => element.Type), assembly, includeValidClasses, visitedTypes, out sharedObjectType);
    if (IsJavaScriptCallbackType(namedType)) return TryFindFirstNestedSharedObjectType(namedType.TypeArguments, assembly, includeValidClasses, visitedTypes, out sharedObjectType);
    if (IsDelegateType(namedType)) return TryFindFirstNestedSharedObjectType(namedType.TypeArguments, assembly, includeValidClasses, visitedTypes, out sharedObjectType);
    if (namedType.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T || namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == "global::System.Collections.Generic.IReadOnlyList<T>") return TryFindFirstNestedSharedObjectType(namedType.TypeArguments, assembly, includeValidClasses, visitedTypes, out sharedObjectType);
    var constructedType = namedType.ConstructedFrom.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    if (constructedType is "global::System.Collections.Generic.Dictionary<TKey, TValue>" or "global::System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>") return TryFindFirstNestedSharedObjectType(new[] { namedType.TypeArguments[1] }, assembly, includeValidClasses, visitedTypes, out sharedObjectType);
    return namedType.IsRecord && GetRecordCodecConstructor(namedType, assembly) is { } constructor && TryFindFirstNestedSharedObjectType(constructor.Parameters.Select(parameter => parameter.Type), assembly, includeValidClasses, visitedTypes, out sharedObjectType);
  }

  private static bool TryFindFirstNestedSharedObjectType(IEnumerable<ITypeSymbol> typeSymbols, IAssemblySymbol assembly, bool includeValidClasses, HashSet<ITypeSymbol> visitedTypes, out ITypeSymbol sharedObjectType)
  {
    foreach (var typeSymbol in typeSymbols)
    {
      if (IsSharedObjectRelatedType(typeSymbol))
      {
        // A valid concrete class is a composite child; keep looking for a type that is not, unless the caller wants any shared object.
        if (includeValidClasses || TryGetSharedObjectCodec(typeSymbol) is null) { sharedObjectType = typeSymbol; return true; }
        continue;
      }
      if (TryFindNestedSharedObjectType(typeSymbol, assembly, includeValidClasses, visitedTypes, out sharedObjectType)) return true;
    }
    sharedObjectType = null!;
    return false;
  }
  private static List<ExpoDiagnosticModel> ValidateSharedObjectOwnership(
      IReadOnlyList<ExpoModuleModel> moduleModels,
      IReadOnlyList<ExpoSharedObjectModel> sharedObjectModels,
      out Dictionary<string, List<ExpoSharedObjectModel>> emittableClassesByModuleName)
  {
    var diagnostics = new List<ExpoDiagnosticModel>();
    var excludedTypeNames = new HashSet<string>(StringComparer.Ordinal);

    ExpoDiagnosticModel CreateOwnershipDiagnostic(string typeName, string reason, Location? location) =>
        new(
            ExpoModulesDiagnostics.InvalidSharedObjectOwnership.Id,
            location,
            new EquatableArray<string>(new[] { typeName, reason })
        );

    var sharedObjectsByTypeName = new Dictionary<string, ExpoSharedObjectModel>(StringComparer.Ordinal);
    foreach (var sharedObject in sharedObjectModels)
    {
      if (!sharedObjectsByTypeName.ContainsKey(sharedObject.FullyQualifiedTypeName))
      {
        sharedObjectsByTypeName.Add(sharedObject.FullyQualifiedTypeName, sharedObject);
      }
    }

    var ownersByTypeName = new Dictionary<string, List<ExpoModuleModel>>(StringComparer.Ordinal);
    var moduleOwnedClasses = new List<(ExpoModuleModel Module, List<ExpoSharedObjectModel> OwnedClasses)>();
    foreach (var module in moduleModels)
    {
      var ownedClasses = new List<ExpoSharedObjectModel>();
      var seenEntryTypeNames = new HashSet<string>(StringComparer.Ordinal);
      foreach (var entry in module.SharedObjectClasses.Values)
      {
        if (!sharedObjectsByTypeName.TryGetValue(entry.TypeName, out var sharedObject))
        {
          diagnostics.Add(CreateOwnershipDiagnostic(
              GetShortTypeName(entry.TypeName),
              $"module '{module.ModuleName}' lists it in Classes, but it is not an [ExpoSharedObject] class deriving from SharedObject",
              entry.Location ?? module.Location
          ));
          continue;
        }

        if (!seenEntryTypeNames.Add(entry.TypeName))
        {
          diagnostics.Add(CreateOwnershipDiagnostic(
              sharedObject.SimpleTypeName,
              $"module '{module.ModuleName}' lists it more than once in Classes",
              entry.Location ?? module.Location
          ));
          continue;
        }

        if (!ownersByTypeName.TryGetValue(entry.TypeName, out var owners))
        {
          owners = new List<ExpoModuleModel>();
          ownersByTypeName.Add(entry.TypeName, owners);
        }
        owners.Add(module);
        if (sharedObject.IsValid)
        {
          ownedClasses.Add(sharedObject);
        }
      }
      moduleOwnedClasses.Add((module, ownedClasses));
    }

    foreach (var sharedObject in sharedObjectModels)
    {
      ownersByTypeName.TryGetValue(sharedObject.FullyQualifiedTypeName, out var owners);
      if (owners is { Count: > 1 })
      {
        excludedTypeNames.Add(sharedObject.FullyQualifiedTypeName);
        diagnostics.Add(CreateOwnershipDiagnostic(
            sharedObject.SimpleTypeName,
            $"it is listed in Classes by multiple modules ({string.Join(", ", owners.Select(owner => $"'{owner.ModuleName}'"))})",
            sharedObject.Location
        ));
      }
      else if (owners is null or { Count: 0 } && sharedObject.IsValid)
      {
        diagnostics.Add(CreateOwnershipDiagnostic(
            sharedObject.SimpleTypeName,
            "no module lists it in [ExpoModule(Classes = ...)]",
            sharedObject.Location
        ));
      }
    }

    foreach (var (module, ownedClasses) in moduleOwnedClasses)
    {
      // Effective class names stay unique for every owned class, including
      // native-created-only classes, because the generated prototype and codec
      // identity table is keyed by those names.
      var classesByJavaScriptName = new Dictionary<string, ExpoSharedObjectModel>(StringComparer.Ordinal);
      foreach (var sharedObject in ownedClasses)
      {
        if (classesByJavaScriptName.TryGetValue(sharedObject.JavaScriptClassName, out var existingClass))
        {
          excludedTypeNames.Add(sharedObject.FullyQualifiedTypeName);
          diagnostics.Add(CreateOwnershipDiagnostic(
              sharedObject.SimpleTypeName,
              $"its JavaScript class name '{sharedObject.JavaScriptClassName}' is already used by class '{existingClass.SimpleTypeName}' in module '{module.ModuleName}'",
              sharedObject.Location
          ));
          continue;
        }
        classesByJavaScriptName.Add(sharedObject.JavaScriptClassName, sharedObject);
      }

      var namespaceSurfaces = GetModuleNamespaceSurfaces(module);
      foreach (var sharedObject in ownedClasses)
      {
        if (sharedObject.Constructor is null)
        {
          continue;
        }
        if (namespaceSurfaces.TryGetValue(sharedObject.JavaScriptClassName, out var surface))
        {
          excludedTypeNames.Add(sharedObject.FullyQualifiedTypeName);
          diagnostics.Add(CreateOwnershipDiagnostic(
              sharedObject.SimpleTypeName,
              $"its JavaScript class name '{sharedObject.JavaScriptClassName}' collides with {surface} on module '{module.ModuleName}'",
              sharedObject.Location
          ));
        }
      }
    }

    // Only classes that passed every ownership and namespace rule are emitted; a class with any
    // EXPOJSI024 finding produces its diagnostic and no binding glue.
    emittableClassesByModuleName = new Dictionary<string, List<ExpoSharedObjectModel>>(StringComparer.Ordinal);
    foreach (var (module, ownedClasses) in moduleOwnedClasses)
    {
      var emittable = ownedClasses
          .Where(sharedObject =>
              !excludedTypeNames.Contains(sharedObject.FullyQualifiedTypeName) &&
              ownersByTypeName.TryGetValue(sharedObject.FullyQualifiedTypeName, out var classOwners) &&
              classOwners.Count == 1)
          .ToList();
      if (emittable.Count > 0 && !emittableClassesByModuleName.ContainsKey(module.ModuleName))
      {
        emittableClassesByModuleName.Add(module.ModuleName, emittable);
      }
    }

    return diagnostics;
  }

  private static Dictionary<string, string> GetModuleNamespaceSurfaces(ExpoModuleModel module)
  {
    var surfaces = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var function in module.Functions.Values)
    {
      surfaces[function.JavaScriptName] = $"generated function '{function.JavaScriptName}'";
    }
    foreach (var property in module.Properties.Values)
    {
      surfaces[property.JavaScriptName] = $"generated property '{property.JavaScriptName}'";
    }

    var hasEvents = module.EventNames.Values.Count > 0;
    if (hasEvents ||
        module.StartObservingHooks.Values.Count > 0 ||
        module.StopObservingHooks.Values.Count > 0)
    {
      surfaces["startObserving"] = "the observing hook 'startObserving'";
      surfaces["stopObserving"] = "the observing hook 'stopObserving'";
    }
    if (hasEvents)
    {
      foreach (var name in new[] { "addListener", "removeListener", "removeAllListeners", "emit", "listenerCount" })
      {
        surfaces[name] = $"the reserved event-runtime member '{name}'";
      }
    }
    return surfaces;
  }

  private static string GetShortTypeName(string fullyQualifiedTypeName) =>
      fullyQualifiedTypeName.StartsWith("global::", StringComparison.Ordinal)
          ? fullyQualifiedTypeName.Substring("global::".Length)
          : fullyQualifiedTypeName;


}
