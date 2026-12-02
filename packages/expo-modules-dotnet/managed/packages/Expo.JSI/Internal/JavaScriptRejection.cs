namespace Expo.JSI.Internal;

// @ref docs/specs/promises.md "JavaScript Thenables Complete Managed Tasks"
// The message rule of JSError::setValue in jsi.cpp, so a synchronous throw and a rejection of the
// same value give the same Message. A property read that throws counts as an absent property.
internal static class JavaScriptRejection
{
  internal const string UnconvertibleReason =
      "The JavaScript promise was rejected with a value that cannot be converted to a string.";

  public static JavaScriptException ToException(JavaScriptValueRef reason)
  {
    string? message = null;
    string? code = null;
    string? stack = null;
    if (reason.Kind is JavaScriptValueKind.Object or JavaScriptValueKind.Function or JavaScriptValueKind.ArrayBuffer)
    {
      var target = reason.AsObject();
      message = ReadMessage(target);
      code = ReadString(target, "code");
      stack = ReadString(target, "stack");
    }

    message ??= StringForm(reason) ?? UnconvertibleReason;
    return new JavaScriptException(message, code, stack);
  }

  private static string? ReadMessage(JavaScriptObjectRef target)
  {
    JavaScriptValueRef value;
    try
    {
      value = target.GetProperty("message");
    }
    catch (JavaScriptException)
    {
      return null;
    }
    if (value.Kind == JavaScriptValueKind.Undefined)
    {
      return null;
    }

    // An empty message counts as absent, as in JSError::setValue: the string form of the reason
    // is used instead.
    var text = StringForm(value) ?? UnconvertibleReason;
    return text.Length == 0 ? null : text;
  }

  private static string? ReadString(JavaScriptObjectRef target, string name)
  {
    try
    {
      var value = target.GetProperty(name);
      return value.IsString ? value.AsString() : null;
    }
    catch (JavaScriptException)
    {
      return null;
    }
  }

  private static string? StringForm(JavaScriptValueRef value)
  {
    try
    {
      return value.IsString ? value.AsString() : value.CoerceToString();
    }
    catch (JavaScriptException)
    {
      return null;
    }
  }
}
