namespace Expo.ModulesCore;

/// <summary>
/// Thrown when a JavaScript value is not the typed array or <c>DataView</c> that a binding declares,
/// and is not a view of another kind.
/// </summary>
/// <remarks>
/// The message is <c>Expected &lt;expected&gt;, but got &lt;received&gt;</c>, as in upstream Android,
/// for example <c>Expected a Float32Array, but got a number</c>. The code derives from the class
/// name: <c>ERR_NOT_TYPED_ARRAY</c>, as in upstream iOS. A value that passes the kind check but has
/// an unusable <c>buffer</c>, <c>byteOffset</c>, or <c>byteLength</c> also throws this exception. When
/// reading one of those throws in the engine, as for an object that only inherits the prototype of a
/// view, the engine error is the cause.
/// </remarks>
public sealed class NotTypedArrayException : CodedException
{
  /// <summary>Creates the error for a value that <paramref name="received" /> describes.</summary>
  public NotTypedArrayException(string expected, string received)
      : this(expected, received, null)
  {
  }

  internal NotTypedArrayException(string expected, string received, Exception? cause)
      : base(TypedArrayErrorText.Format(expected, received), cause)
  {
    Expected = expected;
  }

  /// <summary>Gets what the binding expects, such as <c>a Float32Array</c>.</summary>
  public string Expected { get; }
}

internal static class TypedArrayErrorText
{
  internal static string Format(string expected, string received)
  {
    ArgumentNullException.ThrowIfNull(expected);
    ArgumentNullException.ThrowIfNull(received);
    return $"Expected {expected}, but got {received}";
  }
}
