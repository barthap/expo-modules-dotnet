using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>
/// Converts a free-form dictionary, <c>Dictionary&lt;string, object?&gt;</c> or
/// <c>IReadOnlyDictionary&lt;string, object?&gt;</c>.
/// </summary>
/// <remarks>
/// The root must be a plain object, and it decodes to a new <see cref="Dictionary{TKey, TValue}"/>
/// with ordinal keys by the rules of <see cref="FreeFormValueCodec"/>: only enumerable own string
/// keys, and a property whose value is <c>undefined</c> is dropped. The generator selects this codec
/// instead of composing <see cref="JavaScriptDictionaryCodec{T, TCodec}"/>.
/// </remarks>
public readonly struct FreeFormDictionaryCodec
    : IJavaScriptCodec<Dictionary<string, object?>>,
      IJavaScriptCodec<IReadOnlyDictionary<string, object?>>
{
  public static Dictionary<string, object?> Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      (Dictionary<string, object?>)FreeFormValues.Decode(value, runtime, FreeFormValues.Root.Dictionary);

  public static Dictionary<string, object?> Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    return Decode(value.Ref, runtime, context);
  }

  public static JavaScriptValue Encode(IReadOnlyDictionary<string, object?> value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    return FreeFormValues.Encode(value, runtime);
  }

  static IReadOnlyDictionary<string, object?> IJavaScriptCodec<IReadOnlyDictionary<string, object?>>.Decode(
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context) =>
      Decode(value, runtime, context);

  static IReadOnlyDictionary<string, object?> IJavaScriptCodec<IReadOnlyDictionary<string, object?>>.Decode(
      JavaScriptValue value,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context) =>
      Decode(value, runtime, context);

  static JavaScriptValue IJavaScriptCodec<Dictionary<string, object?>>.Encode(
      Dictionary<string, object?> value,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context) =>
      Encode(value, runtime, context);
}
