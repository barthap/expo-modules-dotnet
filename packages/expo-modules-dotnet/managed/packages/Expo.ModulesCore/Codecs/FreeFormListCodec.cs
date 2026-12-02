using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts a free-form list, <c>IReadOnlyList&lt;object?&gt;</c>.</summary>
/// <remarks>
/// The root must be a JavaScript array, and it decodes to a new <see cref="List{T}"/> of
/// <c>object?</c> by the rules of <see cref="FreeFormValueCodec"/>. The generator selects this codec
/// instead of composing <see cref="JavaScriptArrayCodec{T, TCodec}"/>, so one traversal holds the
/// rules for the whole value.
/// </remarks>
public readonly struct FreeFormListCodec : IJavaScriptCodec<IReadOnlyList<object?>>
{
  public static IReadOnlyList<object?> Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      (List<object?>)FreeFormValues.Decode(value, runtime, FreeFormValues.Root.List);

  public static IReadOnlyList<object?> Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    return Decode(value.Ref, runtime, context);
  }

  public static JavaScriptValue Encode(IReadOnlyList<object?> value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    return FreeFormValues.Encode(value, runtime);
  }
}
