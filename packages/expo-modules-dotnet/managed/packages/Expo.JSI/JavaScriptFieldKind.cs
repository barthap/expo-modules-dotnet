namespace Expo.JSI;

/// <summary>
/// Declares how one field of a <see cref="JavaScriptRecordSchema" />, or each element of an array that a
/// <see cref="JavaScriptNumberReader" /> reads, reaches managed code.
/// </summary>
/// <remarks>
/// A value of a plain kind arrives with the read of the record or of the array, and the read continues
/// with the next one. The next one can have a getter, which runs code. So the kind is a promise: managed
/// code accepts each value that the kind permits. Each other value ends the read, so managed code checks
/// it before the next getter runs.
/// </remarks>
public readonly struct JavaScriptFieldKind
{
  private JavaScriptFieldKind(JavaScriptSlotKind slot, bool hasRange, double min, double end)
  {
    Slot = slot;
    HasRange = hasRange;
    Min = min;
    End = end;
  }

  internal JavaScriptSlotKind Slot { get; }
  internal bool HasRange { get; }
  internal double Min { get; }
  internal double End { get; }

  /// <summary>Gets whether the kind permits only numbers, so not <c>undefined</c> or <c>null</c>.</summary>
  public bool IsNumber => Slot == JavaScriptSlotKind.Number;

  /// <summary>
  /// A number whose integer part is at least <paramref name="min" /> and less than
  /// <paramref name="end" />. So <c>NaN</c> is not permitted.
  /// </summary>
  public static JavaScriptFieldKind NumberInRange(double min, double end) =>
      new(JavaScriptSlotKind.Number, true, min, end);

  /// <summary>Each value of the slot kind.</summary>
  public static implicit operator JavaScriptFieldKind(JavaScriptSlotKind slot) => new(slot, false, 0, 0);

  /// <summary>
  /// Adds <see cref="JavaScriptSlotKind.AcceptsUndefined" /> or
  /// <see cref="JavaScriptSlotKind.AcceptsNull" />.
  /// </summary>
  public static JavaScriptFieldKind operator |(JavaScriptFieldKind kind, JavaScriptSlotKind flags) =>
      new(kind.Slot | flags, kind.HasRange, kind.Min, kind.End);
}
