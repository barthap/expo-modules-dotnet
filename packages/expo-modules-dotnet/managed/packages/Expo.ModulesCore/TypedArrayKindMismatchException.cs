namespace Expo.ModulesCore;

/// <summary>Thrown when a JavaScript view is of another kind than the binding declares.</summary>
/// <remarks>
/// A typed array of another kind, a <c>DataView</c> where a typed array is expected, or a typed
/// array where a <c>DataView</c> is expected. The message is
/// <c>Expected &lt;expected&gt;, but got &lt;received&gt;</c>, as in upstream Android, for example
/// <c>Expected a Float32Array, but got a Uint8Array</c>. The code derives from the class name:
/// <c>ERR_TYPED_ARRAY_KIND_MISMATCH</c>, as in upstream iOS.
/// </remarks>
public sealed class TypedArrayKindMismatchException : CodedException
{
  /// <summary>Creates the error for a view that <paramref name="received" /> names.</summary>
  public TypedArrayKindMismatchException(string expected, string received)
      : base(TypedArrayErrorText.Format(expected, received))
  {
    Expected = expected;
    Received = received;
  }

  /// <summary>Gets what the binding expects, such as <c>a Float32Array</c>.</summary>
  public string Expected { get; }

  /// <summary>Gets the view that JavaScript passed, such as <c>a Uint8Array</c>.</summary>
  public string Received { get; }
}
