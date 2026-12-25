using Microsoft.CodeAnalysis;

namespace Expo.ModulesCore.Generator;

internal sealed record ExpoModuleModel(
    string FullyQualifiedTypeName,
    string Namespace,
    string SimpleTypeName,
    string Accessibility,
    string ModuleName,
    Location? Location,
    ExpoModuleConstructorStrategy ConstructorStrategy,
    ExpoLifecycleHookModel? OnCreateHook,
    ExpoLifecycleHookModel? OnDestroyHook,
    EquatableArray<string> EventNames,
    EquatableArray<ExpoEventModel> Events,
    EquatableArray<ExpoObservingHookModel> StartObservingHooks,
    EquatableArray<ExpoObservingHookModel> StopObservingHooks,
    EquatableArray<ExpoFunctionModel> Functions,
    EquatableArray<ExpoPropertyModel> Properties,
    EquatableArray<ExpoSharedObjectClassModel> SharedObjectClasses,
    EquatableArray<string> Views,
    EquatableArray<ExpoGeneratedRecordCodecModel> RecordCodecs,
    EquatableArray<ExpoGeneratedUnionCodecModel> UnionCodecs,
    EquatableArray<ExpoGeneratedTupleCodecModel> TupleCodecs,
    EquatableArray<ExpoGeneratedDelegateCodecModel> DelegateCodecs,
    EquatableArray<ExpoGeneratedEnumCodecModel> EnumCodecs,
    EquatableArray<ExpoDiagnosticModel> Diagnostics);

internal sealed record ExpoSharedObjectClassModel(
    string TypeName,
    Location? Location);

internal enum ExpoEventPayloadKind
{
  None,
  Codec,
  JavaScriptValue,
  ArrayBuffer,
}

internal sealed record ExpoEventModel(
    string PropertyName,
    string JavaScriptName,
    string Accessibility,
    string DeclarationModifiers,
    string GetterAccessor,
    string SetterAccessor,
    bool IsStatic,
    bool HasSetter,
    string DelegateTypeName,
    string PayloadTypeName,
    ExpoEventPayloadKind PayloadKind,
    ExpoCodecDescriptor? Codec,
    Location? Location,
    bool IsShapeValid,
    bool IsDispatchable);

internal sealed record ExpoOrphanEventModel(
    string Namespace,
    string FullyQualifiedContainerName,
    string ContainerName,
    string ContainerAccessibility,
    string PropertyName,
    string PropertyType,
    string PropertyModifiers,
    string GetterAccessor,
    Location? Location,
    bool CanReproduce);

internal enum ExpoModuleConstructorStrategy
{
  Unsupported,
  Parameterless,
  RuntimeContext,
}

// ReturnCodec and AsyncResultCodec are null when the function has no codec (void, async void, the
// other position, or a span return). Every codec call receives the DotnetRuntimeContext. For an
// async result, the generated host callback reads GeneratedFunction.CurrentRuntimeContext while the
// host-function frame is still valid and carries it into Promise settlement in the factory state;
// settlement code must never consult the thread-static accessor after the frame exits.
internal sealed record ExpoFunctionModel(
    string MethodName,
    string JavaScriptName,
    Location? Location,
    string ReturnType,
    ExpoCodecDescriptor? ReturnCodec,
    bool ReturnsVoid,
    bool IsAsync,
    bool AsyncReturnsVoid,
    string AsyncResultType,
    ExpoCodecDescriptor? AsyncResultCodec,
    EquatableArray<ExpoParameterModel> Parameters,
    ExpoReturnPassingKind ReturnPassingKind = ExpoReturnPassingKind.Codec,
    ExpoReturnPassingKind AsyncResultPassingKind = ExpoReturnPassingKind.Codec);

// The generated getter encode and the generated setter decode each read the current
// DotnetRuntimeContext once and pass it to the codec.
internal sealed record ExpoPropertyModel(
    string PropertyName,
    string JavaScriptName,
    Location? Location,
    string TypeName,
    ExpoCodecDescriptor Codec,
    bool HasSetter,
    bool IsConstant = false);

internal enum ExpoParameterPassingKind
{
  Codec,
  MutableByteSpan,
  ReadOnlyByteSpan,
}

internal enum ExpoReturnPassingKind
{
  Codec,
  MutableByteSpan,
  ReadOnlyByteSpan,
}

internal sealed record ExpoObservingHookModel(
    string MethodName,
    string? EventName,
    bool PassesEventName,
    Location? Location);

internal sealed record ExpoLifecycleHookModel(
    string MethodName,
    Location? Location);

internal sealed record ExpoParameterModel(
    string Name,
    string TypeName,
    ExpoCodecDescriptor? Codec,
    bool HasDefaultValue,
    string DefaultValueExpression,
    ExpoParameterPassingKind PassingKind = ExpoParameterPassingKind.Codec,
    bool IsNullable = false);

internal sealed record ExpoDiagnosticModel(
    string DescriptorId,
    Location? Location,
    EquatableArray<string> Arguments);

internal sealed record ExpoGeneratedRecordCodecModel(
    string CodecTypeName,
    string RecordTypeName,
    EquatableArray<ExpoGeneratedRecordFieldModel> Fields,
    ExpoResourceOwnership ResourceOwnership,
    bool IsValueType,
    Location? Location);

// How generated decode treats a record field that reads as JavaScript undefined (an absent key or
// an explicit undefined): Required throws before the codec runs, OptionalByType passes undefined
// to its codec (null, or a JavaScript undefined value), and Defaulted yields DefaultValueExpression.
internal enum ExpoRecordFieldKind
{
  Required,
  OptionalByType,
  Defaulted,
}

// One generated union codec. A cache hit rebuilds the same descriptor from ResourceOwnership. The
// codec type name is deduplicated by UnionTypeName, like record codecs.
internal sealed record ExpoGeneratedUnionCodecModel(
    string CodecTypeName,
    string UnionTypeName,
    string UnionName,
    EquatableArray<ExpoGeneratedUnionCaseModel> Cases,
    ExpoResourceOwnership ResourceOwnership,
    Location? Location);

// IntegerGate is the C# condition over __expoNumber that an integer case that is not the last
// number case needs, or the empty string. PayloadTest is a C# bool expression that is false only for
// a value that the payload codec refuses, or the empty string when no cheap test exists. It does not
// depend on the position of the case: the emitter decides where a test runs.
internal sealed record ExpoGeneratedUnionCaseModel(
    string CaseName,
    string CaseTypeName,
    string PayloadPropertyName,
    string PayloadMessageName,
    ExpoCodecDescriptor PayloadCodec,
    ExpoJavaScriptKinds Kinds,
    string IntegerGate,
    string PayloadTest);

// One generated tuple codec. TupleTypeName is the codec type-argument text of the tuple: it keeps
// element names and nullable reference annotations at every depth, so it is the dedupe key and
// the emitted type. Elements reuse the record field model: ParameterName item<n>,
// CSharpPropertyName Item<n>, and a JavaScriptName only when the tuple is labeled.
internal sealed record ExpoGeneratedTupleCodecModel(
    string CodecTypeName,
    string TupleTypeName,
    string MessageTypeName,
    bool IsLabeled,
    EquatableArray<ExpoGeneratedRecordFieldModel> Elements,
    ExpoResourceOwnership ResourceOwnership);

// The four delegate families: Action, Func<..., R>, Func<..., Task> and Func<..., Task<R>>.
internal enum ExpoDelegateFamily
{
  Void,
  Value,
  Task,
  TaskOfResult,
}

// One generated delegate codec. DelegateTypeName is the codec type-argument text of the delegate
// type with its nullable annotations: it is the dedupe key and the Decode return type, so a
// delegate type and its nullable form get two codecs. ResultCodec is null for Void and Task, whose
// JavaScript result the codec ignores through IgnoredResultCodec. The arity is the count of
// ParameterTypeNames.
internal sealed record ExpoGeneratedDelegateCodecModel(
    string CodecTypeName,
    string DelegateTypeName,
    ExpoDelegateFamily Family,
    bool IsNullable,
    EquatableArray<string> ParameterTypeNames,
    EquatableArray<ExpoCodecDescriptor> ParameterCodecs,
    string ResultTypeName,
    ExpoCodecDescriptor? ResultCodec);

// One generated string-enum codec, deduplicated by EnumTypeName like record codecs. Members are in
// declaration order and keep both the C# name and the JavaScript string.
internal sealed record ExpoGeneratedEnumCodecModel(
    string CodecTypeName,
    string EnumTypeName,
    string DisplayName,
    string UnderlyingTypeName,
    EquatableArray<ExpoGeneratedEnumMemberModel> Members);

internal sealed record ExpoGeneratedEnumMemberModel(
    string CSharpName,
    string JavaScriptName);

// The JavaScript kinds a union payload decodes. Member names equal the JavaScriptValueKind names, so
// emission writes global::Expo.JSI.JavaScriptValueKind.<Name>.
[Flags]
internal enum ExpoJavaScriptKinds
{
  None = 0,
  Undefined = 1,
  Null = 2,
  Bool = 4,
  Number = 8,
  String = 16,
  Object = 32,
  Function = 64,
  ArrayBuffer = 128,
  All = 255,
}

internal sealed record ExpoGeneratedRecordFieldModel(
    string ParameterName,
    string CSharpPropertyName,
    string JavaScriptName,
    string TypeName,
    ExpoCodecDescriptor Codec,
    ExpoRecordFieldKind Kind,
    string DefaultValueExpression,
    Location? Location);

internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>
    where T : IEquatable<T>
{
  private readonly T[] _values;

  public EquatableArray(IEnumerable<T> values)
  {
    _values = values.ToArray();
  }

  public IReadOnlyList<T> Values => _values ?? Array.Empty<T>();

  public bool Equals(EquatableArray<T> other) =>
      (_values ?? Array.Empty<T>()).SequenceEqual(other._values ?? Array.Empty<T>());

  public override bool Equals(object? obj) =>
      obj is EquatableArray<T> other && Equals(other);

  public override int GetHashCode()
  {
    if (_values is null) return 0;
    unchecked
    {
      var hash = 17;
      foreach (var value in _values)
      {
        hash = (hash * 31) + value.GetHashCode();
      }
      return hash;
    }
  }
}
