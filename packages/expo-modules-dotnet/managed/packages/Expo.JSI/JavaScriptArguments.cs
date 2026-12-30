using Expo.JSI.Interop;
using Expo.JSI.Internal;

namespace Expo.JSI;

/// <summary>
/// Provides access to JavaScript arguments during a managed host-function callback, or to the fields
/// that a <see cref="JavaScriptRecordReader" /> read.
/// </summary>
/// <remarks>
/// Argument values are scoped to the callback invocation. Use <see cref="GetValue" /> to inspect an
/// argument without creating an owned wrapper, and call <see cref="JavaScriptValueRef.Retain" /> if
/// a value must escape the callback. The other readers give the same result as
/// <see cref="GetValue" /> followed by the reader of the value, and need no native call for an
/// argument that arrived as a plain value.
/// </remarks>
public readonly unsafe struct JavaScriptArguments
{
  private readonly JavaScriptRuntime runtime;
  private readonly ExpoJsiSlot* slots;
  private readonly uint slotCount;
  private readonly uint count;

  internal JavaScriptArguments(JavaScriptRuntime runtime, ExpoJsiSlot* slots, uint slotCount, uint count)
  {
    this.runtime = runtime;
    this.slots = slots;
    this.slotCount = slotCount;
    this.count = count;
  }

  /// <summary>
  /// Gets the number of arguments that JavaScript passed.
  /// </summary>
  /// <remarks>
  /// It can be larger than the number of parameters in the signature of the host function. The
  /// arguments after the last declared parameter cannot be read.
  /// </remarks>
  public uint Count
  {
    get
    {
      ThrowIfNull();
      return count;
    }
  }

  /// <summary>
  /// Gets an argument as a scoped JavaScript value ref.
  /// </summary>
  /// <remarks>
  /// The returned <see cref="JavaScriptValueRef" /> is valid only during the active host-function
  /// callback. It does not own the argument handle.
  /// </remarks>
  public JavaScriptValueRef GetValue(uint index)
  {
    var slot = GetSlot(index);
    var context = runtime.Context;
    var scope = JavaScriptHandleScope.CurrentFor(context);
    if (slot->Tag == ExpoJsiSlotTag.Value)
    {
      return JavaScriptValueRef.FromBorrowedRoot(scope, new JavaScriptValueInner(context, slot->Value));
    }
    using var value = CreateValue(runtime, slot);
    return JavaScriptValueRef.FromScopedHandle(scope, context, value.Detach());
  }

  /// <summary>Reads an argument as a boolean.</summary>
  public bool GetBool(uint index)
  {
    var slot = GetSlot(index);
    return slot->Tag == ExpoJsiSlotTag.Bool ? slot->Boolean != 0 : GetValue(index).AsBool();
  }

  /// <summary>Reads an argument as a double.</summary>
  public double GetDouble(uint index)
  {
    var slot = GetSlot(index);
    return slot->Tag == ExpoJsiSlotTag.Number ? slot->Number : GetValue(index).AsDouble();
  }

  /// <summary>Reads an argument as a string.</summary>
  public string GetString(uint index)
  {
    var slot = GetSlot(index);
    return slot->Tag == ExpoJsiSlotTag.String
        ? ExpoJsiApi.DecodeUtf8(slot->Utf8, slot->Length)
        : GetValue(index).AsString();
  }

  /// <summary>Gets whether an argument is JavaScript <c>undefined</c>.</summary>
  public bool IsUndefined(uint index)
  {
    var slot = GetSlot(index);
    return slot->Tag == ExpoJsiSlotTag.Value
        ? GetValue(index).Kind == JavaScriptValueKind.Undefined
        : slot->Tag == ExpoJsiSlotTag.Undefined;
  }

  /// <summary>Gets whether an argument is JavaScript <c>null</c> or <c>undefined</c>.</summary>
  public bool IsNullish(uint index)
  {
    var slot = GetSlot(index);
    return slot->Tag == ExpoJsiSlotTag.Value
        ? GetValue(index).IsNullish
        : slot->Tag is ExpoJsiSlotTag.Undefined or ExpoJsiSlotTag.Null;
  }

  // For a slot that is not a VALUE.
  internal static JavaScriptValue CreateValue(JavaScriptRuntime runtime, ExpoJsiSlot* slot) =>
    slot->Tag switch
    {
      ExpoJsiSlotTag.Undefined => runtime.CreateUndefined(),
      ExpoJsiSlotTag.Null => runtime.CreateNull(),
      ExpoJsiSlotTag.Bool => runtime.CreateBool(slot->Boolean != 0),
      ExpoJsiSlotTag.Number => runtime.CreateNumber(slot->Number),
      ExpoJsiSlotTag.String => runtime.CreateString(ExpoJsiApi.DecodeUtf8(slot->Utf8, slot->Length)),
      _ => throw new InvalidOperationException($"Unknown argument slot tag: {(uint)slot->Tag}."),
    };

  private ExpoJsiSlot* GetSlot(uint index)
  {
    ThrowIfNull();
    if (index >= slotCount)
    {
      throw new InvalidOperationException("Native JSI error 36: Argument index is out of range.");
    }
    return slots + index;
  }

  private void ThrowIfNull()
  {
    if (slots is null)
    {
      throw new ObjectDisposedException(nameof(JavaScriptArguments));
    }
  }
}
