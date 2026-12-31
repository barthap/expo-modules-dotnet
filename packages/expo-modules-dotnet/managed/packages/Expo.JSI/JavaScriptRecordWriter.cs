using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Expo.JSI.Internal;
using Expo.JSI.Interop;

namespace Expo.JSI;

/// <summary>Creates a JavaScript object from the fields of a record, in the order of the schema.</summary>
/// <remarks>
/// <para>
/// One native call sets several properties. The object is the same as after
/// <see cref="JavaScriptObject.SetProperty" /> for one field after the other. The writer uses that way
/// itself when the bridge cannot set several properties.
/// </para>
/// <para>
/// The slots and the text must be memory of the stack, as <c>stackalloc</c> gives it, because the
/// writer keeps pointers to them. Dispose the writer.
/// </para>
/// </remarks>
// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
public unsafe ref struct JavaScriptRecordWriter
{
  private readonly JavaScriptRecordSchema schema;
  private readonly JavaScriptRuntime runtime;
  private readonly Span<ExpoJsiSlot> slots;
  private readonly Span<byte> text;
  // The object, or 0 before the first set.
  private ExpoJsiValueHandle target;
  // The fields from `first` to `next` wait for a set.
  private uint first;
  private uint next;
  private int usedText;
  // The value of the one waiting slot that has a handle.
  private JavaScriptValue? pendingValue;

  /// <summary>Creates a writer.</summary>
  /// <param name="slots">One slot for each field of the schema.</param>
  /// <param name="text">
  /// Memory for the strings, <see cref="JavaScriptRecordSchema.TextCapacity" /> bytes. It can be empty
  /// for a record without strings.
  /// </param>
  public JavaScriptRecordWriter(
      JavaScriptRecordSchema schema,
      JavaScriptRuntime runtime,
      Span<JavaScriptRecordSlot> slots,
      Span<byte> text)
  {
    ArgumentNullException.ThrowIfNull(schema);
    ArgumentNullException.ThrowIfNull(runtime);
    ArgumentOutOfRangeException.ThrowIfNotEqual(slots.Length, schema.Count);
    this.schema = schema;
    this.runtime = runtime;
    this.slots = MemoryMarshal.Cast<JavaScriptRecordSlot, ExpoJsiSlot>(slots);
    this.text = text;
  }

  /// <summary>Gives the value of the next field. The writer owns a JavaScript value in it.</summary>
  /// <remarks>
  /// The property can be set later, so call <see cref="Flush" /> before code that can run JavaScript.
  /// </remarks>
  public void Add(JavaScriptResult value)
  {
    if (value.Tag == ExpoJsiSlotTag.Value)
    {
      AddValue(value.Value);
      return;
    }
    if (value.Tag == ExpoJsiSlotTag.String)
    {
      AddText(value.Text);
      return;
    }
    var slot = new ExpoJsiSlot { Tag = value.Tag };
    if (value.Tag == ExpoJsiSlotTag.Bool)
    {
      slot.Boolean = value.Number != 0 ? 1u : 0u;
    }
    else if (value.Tag == ExpoJsiSlotTag.Number)
    {
      slot.Number = value.Number;
    }
    AddSlot(slot);
  }

  /// <summary>Sets the properties of all fields that were added.</summary>
  public void Flush()
  {
    if (first == next)
    {
      return;
    }
    if (!TrySetFields() || first != next)
    {
      SetEachProperty();
    }
    usedText = 0;
    ReleasePendingValue();
  }

  /// <summary>Sets the remaining properties and gives the object, which the caller owns.</summary>
  public JavaScriptValue Finish()
  {
    ArgumentOutOfRangeException.ThrowIfNotEqual(next, (uint)slots.Length);
    Flush();
    CreateTarget();
    var handle = target;
    target = 0;
    return JavaScriptValue.FromOwnedHandle(runtime.Context, handle);
  }

  /// <summary>Releases what the writer still owns.</summary>
  public void Dispose()
  {
    ReleasePendingValue();
    if (target != 0)
    {
      var context = runtime.Context;
      var handle = target;
      target = 0;
      context.Api->ReleaseValueHandle(context.RuntimeHandle, handle);
    }
  }

  private void AddSlot(ExpoJsiSlot slot)
  {
    slots[(int)next] = slot;
    next++;
  }

  private void AddValue(JavaScriptValue value)
  {
    if (pendingValue is not null)
    {
      try
      {
        Flush();
      }
      catch
      {
        value.Dispose();
        throw;
      }
    }
    pendingValue = value;
    AddSlot(new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Value, Value = value.Handle });
  }

  private void AddText(string value)
  {
    if (!ExpoJsiApi.TryEncodeUtf8(value, text[usedText..], out var length))
    {
      Flush();
      if (!ExpoJsiApi.TryEncodeUtf8(value, text, out length))
      {
        AddValue(runtime.CreateString(value));
        return;
      }
    }
    var start = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(text)) + usedText;
    usedText += length;
    AddSlot(new ExpoJsiSlot { Tag = ExpoJsiSlotTag.String, Length = (uint)length, Utf8 = start });
  }

  // Sets no field, or stops after some of them, when the runtime ended or runs no callback.
  private bool TrySetFields()
  {
    var context = runtime.Context;
    JavaScriptBorrowGuard.ThrowIfBorrowed(context);
    var schemaId = schema.GetId(context);
    if (schemaId == 0)
    {
      return false;
    }
    var status = context.Api->WriteObjectFields(
        context.RuntimeHandle, ref target, schemaId, first, slots[(int)first..(int)next], out var set, out var error);
    if (status == ExpoJsiFieldsStatus.Failed)
    {
      JsiContext.ThrowNativeError(error, "Failed to set JavaScript object property.");
    }
    if (status != ExpoJsiFieldsStatus.Ok)
    {
      return false;
    }
    first = set;
    return true;
  }

  private void SetEachProperty()
  {
    CreateTarget();
    var properties = new JavaScriptObjectInner(runtime.Context, target);
    while (first != next)
    {
      var slot = (ExpoJsiSlot*)Unsafe.AsPointer(ref slots[(int)first]);
      if (slot->Tag == ExpoJsiSlotTag.Value)
      {
        properties.SetProperty(schema.GetName(first), slot->Value);
      }
      else
      {
        using var value = JavaScriptArguments.CreateValue(runtime, slot);
        properties.SetProperty(schema.GetName(first), value.Handle);
      }
      first++;
    }
  }

  private void CreateTarget()
  {
    if (target != 0)
    {
      return;
    }
    var context = runtime.Context;
    var result = context.Api->CreateObjectValue(context.RuntimeHandle);
    if (!result.IsOk)
    {
      JsiContext.ThrowNativeError(result.Error, "Failed to create JavaScript object.");
    }
    target = result.Value;
  }

  private void ReleasePendingValue()
  {
    pendingValue?.Dispose();
    pendingValue = null;
  }
}
