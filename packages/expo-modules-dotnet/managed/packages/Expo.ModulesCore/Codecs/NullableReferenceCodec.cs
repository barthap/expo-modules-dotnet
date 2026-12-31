using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Adds nullish handling to the codec of a supported reference type.</summary>
/// <remarks>
/// JavaScript <c>null</c> and <c>undefined</c> decode to C# <c>null</c> without calling
/// <typeparamref name="TCodec"/>, and C# <c>null</c> encodes as JavaScript <c>null</c>. Every other
/// value delegates to <typeparamref name="TCodec"/>, so the codec of the non-nullable type keeps its
/// own strictness. <see cref="NullableCodec{T, TCodec}"/> covers nullable value types.
/// </remarks>
public readonly struct NullableReferenceCodec<T, TCodec> : IJavaScriptCodec<T?>
    where T : class
    where TCodec : IJavaScriptCodec<T>
{
  /// <summary>Decodes a scoped JavaScript value, mapping nullish input to <c>null</c>.</summary>
  public static T? Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value.IsNullish ? null : TCodec.Decode(value, runtime, context);

  /// <summary>Decodes an owned JavaScript value, mapping nullish input to <c>null</c>.</summary>
  public static T? Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value.IsNullish ? null : TCodec.Decode(value, runtime, context);

  /// <summary>Encodes <c>null</c> as JavaScript <c>null</c> and delegates every other value.</summary>
  public static JavaScriptValue Encode(T? value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value is null ? runtime.CreateNull() : TCodec.Encode(value, runtime, context);

  public static JavaScriptSlotKind SlotKind =>
      TCodec.SlotKind | JavaScriptSlotKind.AcceptsUndefined | JavaScriptSlotKind.AcceptsNull;

  public static JavaScriptFieldKind FieldKind =>
      TCodec.FieldKind | JavaScriptSlotKind.AcceptsUndefined | JavaScriptSlotKind.AcceptsNull;

  public static T? DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      arguments.IsNullish(index) ? null : CodecSlots.Decode<T, TCodec>(arguments, index, runtime, context);

  public static JavaScriptResult EncodeResult(T? value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value is null ? JavaScriptResult.Null : CodecSlots.Encode<T, TCodec>(value, runtime, context);

  /// <summary>Releases a non-null value through <typeparamref name="TCodec"/>.</summary>
  public static void Release(T? value)
  {
    if (value is not null)
    {
      TCodec.Release(value);
    }
  }
}
