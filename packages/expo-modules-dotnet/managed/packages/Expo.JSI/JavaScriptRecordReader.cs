using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Expo.JSI.Internal;
using Expo.JSI.Interop;

namespace Expo.JSI;

/// <summary>Reads the fields of a record from a JavaScript object, in the order of the schema.</summary>
/// <remarks>
/// <para>
/// One native call reads several fields. It stops after a value that is not of the kind of its field,
/// so the caller can fail before the next getter runs. The result, and each error, is the same as that
/// of <see cref="JavaScriptObjectRef.GetProperty" /> for one field after the other. The reader uses
/// that way itself when the bridge cannot read several fields.
/// </para>
/// <para>
/// The slots and the text must be memory of the stack, as <c>stackalloc</c> gives it, because the
/// reader keeps pointers to them. Dispose the reader after the last field.
/// </para>
/// </remarks>
// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
public unsafe ref struct JavaScriptRecordReader
{
  private readonly JavaScriptRecordSchema schema;
  private readonly JavaScriptRuntime runtime;
  private readonly JavaScriptValueRef value;
  private readonly Span<ExpoJsiSlot> slots;
  private readonly Span<byte> text;
  // Set after the bridge could not read several fields.
  private JavaScriptObjectRef single;
  private bool isSingle;
  // The first field that was not read. A read that stopped left a handle in the slot before it.
  private uint next;

  /// <summary>Creates a reader. It reads nothing before the first <see cref="Read" />.</summary>
  /// <param name="slots">One slot for each field of the schema.</param>
  /// <param name="text">
  /// Memory for the strings, <see cref="JavaScriptRecordSchema.TextCapacity" /> bytes. It can be empty
  /// for a record without strings.
  /// </param>
  public JavaScriptRecordReader(
      JavaScriptRecordSchema schema,
      JavaScriptValueRef value,
      JavaScriptRuntime runtime,
      Span<JavaScriptRecordSlot> slots,
      Span<byte> text)
  {
    ArgumentNullException.ThrowIfNull(schema);
    ArgumentNullException.ThrowIfNull(runtime);
    ArgumentOutOfRangeException.ThrowIfNotEqual(slots.Length, schema.Count);
    this.schema = schema;
    this.value = value;
    this.runtime = runtime;
    this.slots = MemoryMarshal.Cast<JavaScriptRecordSlot, ExpoJsiSlot>(slots);
    this.text = text;
  }

  /// <summary>
  /// Makes the field at <paramref name="index" /> readable. Read the fields in their order, and decode
  /// each one before the next <see cref="Read" />, which can reuse the memory of the field.
  /// </summary>
  /// <returns>The fields that were read. The index of a field is its index in the schema.</returns>
  public JavaScriptArguments Read(uint index)
  {
    if (index >= next)
    {
      ArgumentOutOfRangeException.ThrowIfNotEqual(index, next);
      ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, (uint)slots.Length);
      ReadFrom(index);
    }
    var pointer = (ExpoJsiSlot*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(slots));
    return new JavaScriptArguments(runtime, pointer, next, next);
  }

  /// <summary>Releases the last value that the reader holds.</summary>
  public void Dispose() => ReleaseLastValue();

  private void ReadFrom(uint index)
  {
    ReleaseLastValue();
    if (!isSingle && TryReadFields(index))
    {
      return;
    }
    if (!isSingle)
    {
      single = value.AsObject();
      isSingle = true;
    }
    var handle = single.Inner.GetProperty(schema.GetName(index));
    slots[(int)index] = new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Value, Value = handle };
    next = index + 1;
  }

  private bool TryReadFields(uint index)
  {
    var inner = value.Inner;
    var context = inner.Context;
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);
    var schemaId = schema.GetId(context);
    if (schemaId == 0)
    {
      return false;
    }
    var status = context.Api->ReadObjectFields(
        context.RuntimeHandle, inner.Handle, schemaId, index, slots[(int)index..], text, out var read, out var error);
    if (status == ExpoJsiFieldsStatus.Failed)
    {
      JsiContext.ThrowNativeError(error, "Failed to get JavaScript object property.");
    }
    if (status != ExpoJsiFieldsStatus.Ok)
    {
      return false;
    }
    next = read;
    return true;
  }

  private void ReleaseLastValue()
  {
    if (next == 0)
    {
      return;
    }
    ref var last = ref slots[(int)next - 1];
    if (last.Tag == ExpoJsiSlotTag.Value && last.Value != 0)
    {
      var context = runtime.Context;
      var handle = last.Value;
      last.Value = 0;
      context.Api->ReleaseValueHandle(context.RuntimeHandle, handle);
    }
  }
}
