using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts free-form data: <c>object</c> as plain .NET values.</summary>
/// <remarks>
/// Decode produces <see cref="bool"/>, <see cref="double"/>, <see cref="string"/>, a new
/// <see cref="List{T}"/> of <c>object?</c> for an array, a new <see cref="Dictionary{TKey, TValue}"/>
/// with ordinal keys for a plain object, and <c>null</c> for a nested <c>null</c> or
/// <c>undefined</c>, at every depth. The result holds no JSI handle. This codec rejects <c>null</c>
/// and <c>undefined</c> at the root; <c>object?</c> uses <see cref="NullableReferenceCodec{T, TCodec}"/>.
/// Encode takes <c>null</c>, <see cref="bool"/>, <see cref="string"/>, the ten numeric types of
/// <see cref="NumberCodec{T}"/>, <c>IReadOnlyDictionary&lt;string, object?&gt;</c> and every list
/// of a reference type, and throws for any other type.
/// </remarks>
public readonly struct FreeFormValueCodec : IJavaScriptCodec<object>
{
  public static object Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      FreeFormValues.Decode(value, runtime, FreeFormValues.Root.Value);

  public static object Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    return Decode(value.Ref, runtime, context);
  }

  public static JavaScriptValue Encode(object value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      FreeFormValues.Encode(value, runtime);
}
