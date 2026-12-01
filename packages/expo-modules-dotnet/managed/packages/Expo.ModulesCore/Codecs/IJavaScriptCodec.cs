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
