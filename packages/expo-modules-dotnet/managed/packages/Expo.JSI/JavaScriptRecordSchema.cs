using System.Text;
using Expo.JSI.Internal;
using Expo.JSI.Interop;

namespace Expo.JSI;

/// <summary>One field of a <see cref="JavaScriptRecordSchema" />.</summary>
public readonly record struct JavaScriptRecordField(string Name, JavaScriptFieldKind Kind);

/// <summary>The property names and the kinds of the fields of one record type.</summary>
/// <remarks>
/// Make one instance for each record type and keep it. The bridge gets the fields at the first read or
/// write, and keeps them until the process ends. An instance works in each runtime and on each thread.
/// </remarks>
// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
public sealed unsafe class JavaScriptRecordSchema
{
  /// <summary>
  /// The size in bytes of the text buffer for a <see cref="JavaScriptRecordReader" /> or a
  /// <see cref="JavaScriptRecordWriter" /> of a record with strings.
  /// </summary>
  public const int TextCapacity = 512;

  private readonly JavaScriptRecordField[] fields;
  private uint id;

  /// <summary>Creates a schema of the fields, in the order in which a read and a write visits them.</summary>
  public JavaScriptRecordSchema(params JavaScriptRecordField[] fields)
  {
    ArgumentNullException.ThrowIfNull(fields);
    this.fields = fields;
  }

  internal int Count => fields.Length;

  internal string GetName(uint index) => fields[index].Name;

  // 0 when the bridge rejects the fields. That is not kept, so the next use tries again.
  internal uint GetId(JsiContext context)
  {
    var known = Volatile.Read(ref id);
    return known != 0 ? known : Register(context);
  }

  private uint Register(JsiContext context)
  {
    var descriptions = new ExpoJsiFieldDescription[fields.Length];
    var ranges = new ExpoJsiNumberRange[fields.Length];
    var names = new byte[fields.Sum(static field => Encoding.UTF8.GetByteCount(field.Name))];
    uint registered;
    fixed (ExpoJsiNumberRange* rangesPtr = ranges)
    fixed (byte* namesPtr = names)
    {
      var offset = 0;
      for (var index = 0; index < fields.Length; index++)
      {
        var kind = fields[index].Kind;
        var length = Encoding.UTF8.GetBytes(fields[index].Name, names.AsSpan(offset));
        ranges[index] = new ExpoJsiNumberRange { Min = kind.Min, End = kind.End };
        descriptions[index] = new ExpoJsiFieldDescription
        {
          Name = namesPtr + offset,
          NameLength = (uint)length,
          Kind = (uint)kind.Slot,
          Range = kind.HasRange ? rangesPtr + index : null,
        };
        offset += length;
      }
      registered = context.Api->RegisterSchema(descriptions);
    }
    // Two threads can register the schema at the same time. All of them use the first id.
    var first = Interlocked.CompareExchange(ref id, registered, 0);
    return first != 0 ? first : registered;
  }
}

/// <summary>
/// The memory of one field during a read or a write. Its content has no meaning for the caller.
/// </summary>
public readonly struct JavaScriptRecordSlot
{
  internal readonly ExpoJsiSlot Slot;
}
