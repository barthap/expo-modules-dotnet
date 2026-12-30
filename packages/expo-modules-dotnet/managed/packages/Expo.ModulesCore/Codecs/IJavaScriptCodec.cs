using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Converts between a managed <typeparamref name="T"/> and a JavaScript value.</summary>
/// <remarks>
/// Every call receives the <see cref="DotnetRuntimeContext"/> that owns the binding that runs. A
/// composite codec passes <c>runtime</c> and <c>context</c> to each child unchanged. A codec that
/// does not use the context ignores it and does not null-check it. The shared-object codecs read the
/// registry of the context, and the typed array and <c>DataView</c> codecs read its prototype cache
/// when they decode, so those decodes throw <see cref="ArgumentNullException"/> for a null context.
/// </remarks>
public interface IJavaScriptCodec<T>
{
  static abstract T Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context);
  static abstract T Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context);
  static abstract JavaScriptValue Encode(T value, JavaScriptRuntime runtime, DotnetRuntimeContext context);

  // @ref docs/specs/modules-core-codecs.md "Codecs For Plain Values Use Slots"
  /// <summary>How an argument of this codec crosses the native boundary.</summary>
  /// <remarks>
  /// A codec with another kind than <see cref="JavaScriptSlotKind.Value"/> also implements
  /// <see cref="DecodeArgument"/> and <see cref="EncodeResult"/>. The kind must be constant, because
  /// a host function reads it once, when it is registered.
  /// </remarks>
  static virtual JavaScriptSlotKind SlotKind => JavaScriptSlotKind.Value;

  /// <summary>Decodes one argument of a host function, or one field of a record.</summary>
  /// <remarks>
  /// The result, and each error, is the same as that of <c>Decode</c> for the value of the argument.
  /// An argument that is not of <see cref="SlotKind"/> arrives as a JavaScript value.
  /// </remarks>
  static virtual T DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      throw new NotSupportedException($"A codec of {typeof(T)} with a plain slot kind must implement DecodeArgument.");

  /// <summary>Encodes the result of a host function, or one field of a record.</summary>
  /// <remarks>
  /// Only a codec whose encoding runs no JavaScript can return a plain result, because the bridge
  /// makes the JavaScript value after the call.
  /// </remarks>
  static virtual JavaScriptResult EncodeResult(T value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      throw new NotSupportedException($"A codec of {typeof(T)} with a plain slot kind must implement EncodeResult.");

  // @ref docs/specs/modules-core-codecs.md "Codecs For Plain Values Use Slots"
  /// <summary>How a record field or a list element of this codec crosses the native boundary.</summary>
  /// <remarks>
  /// The kind promises that <see cref="DecodeArgument"/> accepts each value that the kind permits,
  /// because the getter of the next field can run before the decode. A codec that rejects some values
  /// of its <see cref="SlotKind"/> keeps the default, or gives the range of the numbers that it accepts.
  /// A codec whose kind permits only numbers also implements <see cref="DecodeNumbers"/> and
  /// <see cref="EncodeNumbers"/>, because a list of its values crosses in one native call.
  /// </remarks>
  static virtual JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Value;

  /// <summary>Decodes numbers that <see cref="FieldKind"/> permits, as <c>Decode</c> does for each.</summary>
  /// <remarks><paramref name="values"/> has the length of <paramref name="numbers"/>.</remarks>
  static virtual void DecodeNumbers(ReadOnlySpan<double> numbers, Span<T> values) =>
      throw new NotSupportedException($"A codec of {typeof(T)} with the field kind Number must implement DecodeNumbers.");

  /// <summary>Gives the JavaScript number of each value, as <c>Encode</c> does.</summary>
  /// <remarks><paramref name="numbers"/> has the length of <paramref name="values"/>.</remarks>
  static virtual void EncodeNumbers(ReadOnlySpan<T> values, Span<double> numbers) =>
      throw new NotSupportedException($"A codec of {typeof(T)} with the field kind Number must implement EncodeNumbers.");

  /// <summary>Releases every JavaScript-backed leaf that <paramref name="value"/> owns.</summary>
  /// <remarks>
  /// Generated bindings call this for a decoded argument after the module call and for a returned
  /// value after it is encoded. A leaf is a <see cref="JavaScriptValue"/>, a
  /// <see cref="JavaScriptObject"/>, an <see cref="ArrayBuffer"/>, a <see cref="TypedArray"/> of any
  /// kind, or a <see cref="DataView"/>. The default releases nothing.
  /// Release is idempotent and accepts a null value.
  /// </remarks>
  static virtual void Release(T value) { }
}
