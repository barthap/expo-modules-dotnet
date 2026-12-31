namespace Expo.JSI;

/// <summary>
/// Declares how one argument of a host function with a signature reaches the callback.
/// </summary>
/// <remarks>
/// A plain kind (<see cref="Bool" />, <see cref="Number" />, <see cref="String" />) gives the value
/// with the call, so <see cref="JavaScriptArguments" /> reads it without a native call. An argument
/// that is not of the declared kind is not an error: it arrives as a JavaScript value, and the
/// readers fail for it as they do for each value of the wrong type. The two flags can be added to
/// each kind.
/// </remarks>
[Flags]
public enum JavaScriptSlotKind : byte
{
  /// <summary>A boolean.</summary>
  Bool = 2,

  /// <summary>A number.</summary>
  Number = 3,

  /// <summary>A string.</summary>
  String = 4,

  /// <summary>Each JavaScript value.</summary>
  Value = 5,

  /// <summary>Lets <c>undefined</c> arrive without a JavaScript value.</summary>
  AcceptsUndefined = 0x40,

  /// <summary>Lets <c>null</c> arrive without a JavaScript value.</summary>
  AcceptsNull = 0x80,
}
