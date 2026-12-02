using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Ignores the JavaScript result of a callback delegate that returns nothing.</summary>
/// <remarks>
/// Generated delegate codecs select it for <c>Action</c> and <c>Func&lt;..., Task&gt;</c>. The
/// generator never selects it for an authored <see cref="ValueTuple"/>, which is a tuple value.
/// Both <c>Decode</c> overloads return <see langword="default"/> without reading the value, so no
/// getter on the result runs. <c>Encode</c> returns a new owned JavaScript <c>undefined</c>. A
/// <see cref="ValueTuple"/> holds no leaf, so <c>Release</c> keeps the empty default.
/// </remarks>
public readonly struct IgnoredResultCodec : IJavaScriptCodec<ValueTuple>
{
  public static ValueTuple Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) => default;

  public static ValueTuple Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) => default;

  public static JavaScriptValue Encode(ValueTuple value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(runtime);
    return runtime.CreateUndefined();
  }
}
