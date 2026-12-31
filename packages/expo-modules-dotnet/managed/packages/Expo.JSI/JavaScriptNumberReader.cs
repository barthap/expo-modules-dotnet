using Expo.JSI.Internal;
using Expo.JSI.Interop;

namespace Expo.JSI;

/// <summary>Reads several numbers from a JavaScript array in one native call.</summary>
/// <remarks>
/// A read stops after an element that the kind does not permit, so the caller can fail before the next
/// getter runs. The result, and each error, is the same as that of reading one element after the other.
/// </remarks>
// @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
public readonly ref struct JavaScriptNumberReader
{
  private readonly JavaScriptArrayInner array;
  private readonly JavaScriptFieldKind kind;

  /// <summary>Creates a reader of a scoped array.</summary>
  /// <param name="kind">The numbers that the caller accepts. It must permit only numbers.</param>
  public JavaScriptNumberReader(JavaScriptArrayRef array, JavaScriptFieldKind kind)
      : this(array.Inner, kind)
  {
  }

  /// <summary>
  /// Creates a reader of an owned array, which must not be disposed while the reader is in use.
  /// </summary>
  /// <param name="kind">The numbers that the caller accepts. It must permit only numbers.</param>
  public JavaScriptNumberReader(JavaScriptArray array, JavaScriptFieldKind kind)
      : this((array ?? throw new ArgumentNullException(nameof(array))).Inner, kind)
  {
  }

  private JavaScriptNumberReader(JavaScriptArrayInner array, JavaScriptFieldKind kind)
  {
    if (!kind.IsNumber)
    {
      throw new ArgumentException("The kind must permit only numbers.", nameof(kind));
    }
    this.array = array;
    this.kind = kind;
  }

  /// <summary>Reads elements from <paramref name="index" /> into <paramref name="numbers" />.</summary>
  /// <param name="count">
  /// How many numbers were read. It is the length of <paramref name="numbers" /> unless the read stopped.
  /// </param>
  /// <param name="stopped">
  /// The element after these numbers, when it ended the read. The caller checks and disposes it, and
  /// does not read the element again.
  /// </param>
  /// <returns>
  /// False when the bridge cannot read several elements now. Then nothing was read, and the caller reads
  /// the elements one after the other.
  /// </returns>
  public unsafe bool TryRead(uint index, Span<double> numbers, out int count, out JavaScriptValue? stopped)
  {
    var context = array.Context;
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);
    var range = new ExpoJsiNumberRange { Min = kind.Min, End = kind.End };
    var status = context.Api->ReadArrayNumbers(
        context.RuntimeHandle, array.Handle, index, kind.HasRange ? &range : null, numbers, out var read, out var handle,
        out var error);
    if (status == ExpoJsiFieldsStatus.Failed)
    {
      JsiContext.ThrowNativeError(error, "Failed to get JavaScript array value.");
    }
    count = (int)read;
    stopped = handle != 0 ? JavaScriptValue.FromOwnedHandle(context, handle) : null;
    return status == ExpoJsiFieldsStatus.Ok;
  }
}
