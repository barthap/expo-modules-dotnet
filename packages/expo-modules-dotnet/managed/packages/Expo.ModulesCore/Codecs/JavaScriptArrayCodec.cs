using System.Buffers;
using System.Runtime.InteropServices;
using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

/// <summary>Decodes and encodes a non-null JavaScript array as a read-only list.</summary>
/// <remarks>
/// This codec does not handle nullish input. A nullable list container uses
/// <see cref="NullableReadOnlyListCodec{T, TCodec}"/>. Generated boundary glue calls
/// <c>DecodeToArray</c>, while composed positions such as a list of lists, a record field, or a
/// callback result use the <see cref="IJavaScriptCodec{T}"/> implementation.
/// </remarks>
/// <typeparam name="T">The element type.</typeparam>
/// <typeparam name="TCodec">The codec for each element.</typeparam>
public readonly struct JavaScriptArrayCodec<T, TCodec> : IJavaScriptCodec<IReadOnlyList<T>>
    where TCodec : IJavaScriptCodec<T>
{
  // A sparse array can have a huge length and few elements. So the memory for all of them is allocated
  // only after the first elements were read.
  private const int FirstReadLength = 1024;

  /// <summary>Decodes a scoped JavaScript array into a new array.</summary>
  public static T[] DecodeToArray(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    var array = value.AsArray();
    var length = checked((int)array.Length);
    var result = new T[Math.Min(length, FirstReadLength)];
    var index = 0;

    try
    {
      if (TCodec.FieldKind.IsNumber)
      {
        DecodeNumbers(new JavaScriptNumberReader(array, TCodec.FieldKind), length, ref result, ref index, runtime, context);
      }
      for (; index < length; index++)
      {
        if (index == result.Length)
        {
          Array.Resize(ref result, length);
        }
        var element = array.GetValue((uint)index);
        result[index] = TCodec.Decode(element, runtime, context);
      }
    }
    catch
    {
      Release(new ArraySegment<T>(result, 0, index));
      throw;
    }

    return result;
  }

  /// <summary>
  /// Decodes an owned JavaScript array into a new array. The method disposes the array wrapper and
  /// each element wrapper it creates, and leaves <paramref name="value"/> to the caller.
  /// </summary>
  public static T[] DecodeToArray(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    using var array = value.AsArray();
    var length = checked((int)array.Length);
    var result = new T[Math.Min(length, FirstReadLength)];
    var index = 0;

    try
    {
      if (TCodec.FieldKind.IsNumber)
      {
        DecodeNumbers(new JavaScriptNumberReader(array, TCodec.FieldKind), length, ref result, ref index, runtime, context);
      }
      for (; index < length; index++)
      {
        if (index == result.Length)
        {
          Array.Resize(ref result, length);
        }
        using var element = array.GetValue((uint)index);
        result[index] = TCodec.Decode(element, runtime, context);
      }
    }
    catch
    {
      Release(new ArraySegment<T>(result, 0, index));
      throw;
    }

    return result;
  }

  /// <summary>
  /// Releases every element of <paramref name="values"/> through <typeparamref name="TCodec"/> and
  /// attempts all of them before it throws one <see cref="AggregateException"/>. A null list
  /// releases nothing.
  /// </summary>
  public static void Release(IReadOnlyList<T> values)
  {
    if (values is null)
    {
      return;
    }

    List<Exception>? failures = null;
    for (var index = 0; index < values.Count; index++)
    {
      CodecRelease.Release<T, TCodec>(values[index], ref failures);
    }

    CodecRelease.ThrowIfFailed(failures);
  }

  /// <summary>Decodes a scoped JavaScript array into a read-only list backed by a new array.</summary>
  public static IReadOnlyList<T> Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      DecodeToArray(value, runtime, context);

  /// <summary>Decodes an owned JavaScript array into a read-only list backed by a new array.</summary>
  public static IReadOnlyList<T> Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      DecodeToArray(value, runtime, context);

  /// <summary>Encodes a read-only list as a new JavaScript array.</summary>
  public static JavaScriptValue Encode(IReadOnlyList<T> values, JavaScriptRuntime runtime, DotnetRuntimeContext context)
  {
    ArgumentNullException.ThrowIfNull(values);

    if (TCodec.FieldKind.IsNumber)
    {
      return EncodeNumbers(values, runtime);
    }

    using var array = runtime.CreateArray((uint)values.Count);
    for (var index = 0; index < values.Count; index++)
    {
      using var element = TCodec.Encode(values[index], runtime, context);
      array.SetValue((uint)index, element);
    }
    return array.AsValue();
  }

  // Decodes elements until the bridge cannot read several of them. Then `index` is the next element that
  // was not read.
  // @ref docs/specs/modules-core-nullable-and-collection-codecs.md "Number Lists Cross In One Call"
  private static void DecodeNumbers(
      JavaScriptNumberReader reader,
      int length,
      ref T[] result,
      ref int index,
      JavaScriptRuntime runtime,
      DotnetRuntimeContext context)
  {
    var numbers = ArrayPool<double>.Shared.Rent(Math.Min(length, FirstReadLength));
    try
    {
      while (index < length)
      {
        if (index == result.Length)
        {
          Array.Resize(ref result, length);
        }
        var rest = result.AsSpan(index);
        if (!reader.TryRead((uint)index, numbers.AsSpan(0, Math.Min(rest.Length, numbers.Length)), out var count, out var stopped))
        {
          return;
        }
        using (stopped)
        {
          TCodec.DecodeNumbers(numbers.AsSpan(0, count), rest[..count]);
          index += count;
          if (stopped is not null)
          {
            // Throws, except for a codec that accepts more than its kind permits.
            result[index] = TCodec.Decode(stopped, runtime, context);
            index++;
          }
        }
      }
    }
    finally
    {
      ArrayPool<double>.Shared.Return(numbers);
    }
  }

  // Reads the whole list before the first element is set.
  private static JavaScriptValue EncodeNumbers(IReadOnlyList<T> values, JavaScriptRuntime runtime)
  {
    var count = values.Count;
    var rented = ArrayPool<double>.Shared.Rent(count);
    try
    {
      var numbers = rented.AsSpan(0, count);
      if (values is T[] array)
      {
        TCodec.EncodeNumbers(array, numbers);
      }
      else if (values is List<T> list)
      {
        TCodec.EncodeNumbers(CollectionsMarshal.AsSpan(list), numbers);
      }
      else
      {
        for (var index = 0; index < count; index++)
        {
          var value = values[index];
          TCodec.EncodeNumbers(new ReadOnlySpan<T>(in value), numbers.Slice(index, 1));
        }
      }
      return runtime.CreateNumberArray(numbers);
    }
    finally
    {
      ArrayPool<double>.Shared.Return(rented);
    }
  }
}
