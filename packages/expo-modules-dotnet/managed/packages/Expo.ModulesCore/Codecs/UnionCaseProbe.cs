using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Tests that generated union codecs run before they attempt a case.</summary>
/// <remarks>
/// This helper is for generated bindings, not ordinary module author code. A test never refuses a
/// value that the payload codec accepts. It can pass a value that the codec then refuses.
/// </remarks>
public static class UnionCaseProbe
{
  // @ref docs/specs/modules-core-codecs.md "Union Cases Are Tested Before They Are Attempted"
  /// <summary>
  /// Tells whether none of the named properties of an object reads as <c>undefined</c>.
  /// </summary>
  /// <remarks>
  /// The names are read in the given order, and the check stops at the first <c>undefined</c>. A read
  /// is the same <c>GetProperty</c> call that a record codec makes, so inherited properties and
  /// Proxy properties count as present, and a getter runs. Generated code passes the names as a
  /// collection expression, which needs C# 12, and which allocates nothing for constants.
  /// </remarks>
  public static bool HasProperties(JavaScriptValueRef value, ReadOnlySpan<string> names)
  {
    var obj = value.AsObject();
    foreach (var name in names)
    {
      if (obj.GetProperty(name).Kind == JavaScriptValueKind.Undefined)
      {
        return false;
      }
    }

    return true;
  }

  /// <summary>Tells whether <c>Array.isArray</c> does not refuse the value.</summary>
  public static bool IsArray(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    return context.ArrayProbe.IsArray(value, runtime);
  }

  /// <summary>Tells whether the value has the prototype of one of the typed array kinds.</summary>
  public static bool IsTypedArray(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.PrototypesOf(context).ProbeAnyKind(value, runtime) is not null;

  /// <summary>Tells whether the value has the prototype of the given typed array kind.</summary>
  public static bool IsTypedArray(
      JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context, TypedArrayKind kind) =>
      TypedArrayCodecCore.PrototypesOf(context).IsKind(value, runtime, kind);

  /// <summary>Tells whether the value has the <c>DataView</c> prototype.</summary>
  public static bool IsDataView(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TypedArrayCodecCore.PrototypesOf(context).IsDataView(value, runtime);
}
