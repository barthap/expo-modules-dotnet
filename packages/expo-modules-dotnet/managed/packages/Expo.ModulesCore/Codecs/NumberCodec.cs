using System.Numerics;
using System.Runtime.InteropServices;
using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct NumberCodec<T> : IJavaScriptCodec<T>
    where T : struct, INumber<T>
{
  public static T Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      T.CreateChecked(value.AsDouble());

  public static T Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      T.CreateChecked(value.AsDouble());

  public static JavaScriptValue Encode(T value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateNumber(double.CreateChecked(value));

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.Number;

  // The numbers that CreateChecked accepts for T. For an integer type it drops the fraction and throws
  // outside of T. For float it is the cast, which rounds and gives Infinity, so it accepts each number.
  // @ref docs/specs/modules-core-records-and-enums.md "Record Fields Cross In One Call"
  public static JavaScriptFieldKind FieldKind
  {
    get
    {
      if (typeof(T) == typeof(double) || typeof(T) == typeof(float))
      {
        return JavaScriptSlotKind.Number;
      }
      if (typeof(T) == typeof(sbyte))
      {
        return JavaScriptFieldKind.NumberInRange(sbyte.MinValue, sbyte.MaxValue + 1.0);
      }
      if (typeof(T) == typeof(byte))
      {
        return JavaScriptFieldKind.NumberInRange(byte.MinValue, byte.MaxValue + 1.0);
      }
      if (typeof(T) == typeof(short))
      {
        return JavaScriptFieldKind.NumberInRange(short.MinValue, short.MaxValue + 1.0);
      }
      if (typeof(T) == typeof(ushort))
      {
        return JavaScriptFieldKind.NumberInRange(ushort.MinValue, ushort.MaxValue + 1.0);
      }
      if (typeof(T) == typeof(int))
      {
        return JavaScriptFieldKind.NumberInRange(int.MinValue, int.MaxValue + 1.0);
      }
      if (typeof(T) == typeof(uint))
      {
        return JavaScriptFieldKind.NumberInRange(uint.MinValue, uint.MaxValue + 1.0);
      }
      // A double has no exact long.MaxValue and ulong.MaxValue, so the ends are 2^63 and 2^64.
      if (typeof(T) == typeof(long))
      {
        return JavaScriptFieldKind.NumberInRange(long.MinValue, 9223372036854775808.0);
      }
      if (typeof(T) == typeof(ulong))
      {
        return JavaScriptFieldKind.NumberInRange(ulong.MinValue, 18446744073709551616.0);
      }
      // Each other number type checks its value itself, before the next field is read.
      return JavaScriptSlotKind.Value;
    }
  }

  public static T DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      T.CreateChecked(arguments.GetDouble(index));

  public static JavaScriptResult EncodeResult(T value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromNumber(double.CreateChecked(value));

  public static void DecodeNumbers(ReadOnlySpan<double> numbers, Span<T> values)
  {
    if (typeof(T) == typeof(double))
    {
      numbers.CopyTo(MemoryMarshal.Cast<T, double>(values));
      return;
    }
    for (var index = 0; index < numbers.Length; index++)
    {
      values[index] = T.CreateChecked(numbers[index]);
    }
  }

  public static void EncodeNumbers(ReadOnlySpan<T> values, Span<double> numbers)
  {
    if (typeof(T) == typeof(double))
    {
      MemoryMarshal.Cast<T, double>(values).CopyTo(numbers);
      return;
    }
    for (var index = 0; index < values.Length; index++)
    {
      numbers[index] = double.CreateChecked(values[index]);
    }
  }
}
