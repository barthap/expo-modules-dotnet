using Expo.JSI.Interop;

namespace Expo.JSI;

/// <summary>
/// The result of a <see cref="JavaScriptTypedHostFunction" />. The default is JavaScript
/// <c>undefined</c>.
/// </summary>
/// <remarks>
/// A plain result (undefined, null, a boolean, a number, or a string) needs no
/// <see cref="JavaScriptValue" /> and no native handle.
/// </remarks>
public readonly struct JavaScriptResult
{
  private readonly object? reference;

  private JavaScriptResult(ExpoJsiSlotTag tag, double number = 0, object? reference = null)
  {
    Tag = tag;
    Number = number;
    this.reference = reference;
  }

  internal ExpoJsiSlotTag Tag { get; }
  internal double Number { get; }
  internal string Text => (string)reference!;
  internal JavaScriptValue Value => (JavaScriptValue)reference!;

  /// <summary>Returns JavaScript <c>undefined</c>.</summary>
  public static JavaScriptResult Undefined => default;

  /// <summary>Returns JavaScript <c>null</c>.</summary>
  public static JavaScriptResult Null => new(ExpoJsiSlotTag.Null);

  /// <summary>Returns a JavaScript boolean.</summary>
  public static JavaScriptResult FromBool(bool value) => new(ExpoJsiSlotTag.Bool, value ? 1 : 0);

  /// <summary>Returns a JavaScript number.</summary>
  public static JavaScriptResult FromNumber(double value) => new(ExpoJsiSlotTag.Number, value);

  /// <summary>
  /// Returns a JavaScript string. The call throws to JavaScript when the text is not valid UTF-16.
  /// </summary>
  public static JavaScriptResult FromString(string value)
  {
    ArgumentNullException.ThrowIfNull(value);
    return new(ExpoJsiSlotTag.String, reference: value);
  }

  /// <summary>
  /// Returns an owned JavaScript value. The bridge takes ownership of its handle after the callback
  /// returns.
  /// </summary>
  public static JavaScriptResult FromValue(JavaScriptValue value) =>
      new(ExpoJsiSlotTag.Value, reference: value);
}
