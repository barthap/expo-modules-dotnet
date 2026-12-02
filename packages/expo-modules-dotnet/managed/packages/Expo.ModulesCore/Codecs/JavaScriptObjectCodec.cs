using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

// @ref docs/specs/modules-core-codecs.md "JavaScriptObject Is A Module Convertible"
/// <summary>Passes a JavaScript object as an owned <see cref="JavaScriptObject" /> handle.</summary>
/// <remarks>
/// Decode accepts every JavaScript object, including an array, a function, an
/// <c>ArrayBuffer</c>, a typed array, and a host object, and rejects every other value. It retains
/// one wrapper and reads no property. Encode returns a new value for the same object, so
/// JavaScript sees the identical object, and leaves the source usable. The wrapper is a leaf:
/// <see cref="Release" /> disposes it.
/// </remarks>
public readonly struct JavaScriptObjectCodec : IJavaScriptCodec<JavaScriptObject>
{
  public static JavaScriptObject Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(runtime);
    return value.RetainAsObject();
  }

  public static JavaScriptObject Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    ArgumentNullException.ThrowIfNull(runtime);
    return value.AsObject();
  }

  public static JavaScriptValue Encode(JavaScriptObject value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(value);
    ArgumentNullException.ThrowIfNull(runtime);
    return value.AsValue();
  }

  /// <summary>Disposes <paramref name="value"/>. A null value does nothing.</summary>
  public static void Release(JavaScriptObject value) => value?.Dispose();
}
