using System.Numerics;
using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The kind of a record field is a promise: the decode accepts each value that the kind permits. A
// wrong promise lets the next getter run before the error.
// @ref docs/specs/modules-core-records-and-enums.md "Record Fields Cross In One Call"
public sealed class FieldKindTests
{
  [Fact]
  public void TheRangeOfEachIntegerTypeIsWhatItsDecodeAccepts()
  {
    AssertRange<sbyte>();
    AssertRange<byte>();
    AssertRange<short>();
    AssertRange<ushort>();
    AssertRange<int>();
    AssertRange<uint>();
    AssertRange<long>();
    AssertRange<ulong>();
  }

  // A list of numbers uses these two instead of Decode and Encode, for the numbers that the kind permits.
  [Fact]
  public void ACodecOfNumbersConvertsSeveralAsOne()
  {
    AssertNumbers<sbyte>(-128, -0.5, 127.9);
    AssertNumbers<byte>(0, -0.5, 255.9);
    AssertNumbers<short>(short.MinValue, 1.5, short.MaxValue);
    AssertNumbers<ushort>(0, 1.5, ushort.MaxValue);
    AssertNumbers<int>(int.MinValue, 1.5, int.MaxValue);
    AssertNumbers<uint>(0, 1.5, uint.MaxValue);
    AssertNumbers<long>(long.MinValue, 1.5, Math.BitDecrement(9223372036854775808.0));
    AssertNumbers<ulong>(0, 1.5, Math.BitDecrement(18446744073709551616.0));
    AssertNumbers<double>(double.NaN, -0.0, double.PositiveInfinity, 1e300, 0.1);
    AssertNumbers<float>(double.NaN, -0.0, double.PositiveInfinity, 1e300, 0.1);
  }

  // The kind of float has no range, so its decode must not throw for any number.
  [Fact]
  public void ADoubleBecomesAFloatWithTheCast()
  {
    var random = new Random(1);
    double[] numbers =
    [
      double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0, -0.0, 0.1, 1e300, -1e300, double.MaxValue,
      double.MinValue, double.Epsilon, float.MaxValue, float.Epsilon, Math.BitIncrement((double)float.MaxValue),
      .. Enumerable.Range(0, 100_000).Select(_ => BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue))),
    ];
    foreach (var number in numbers)
    {
      Assert.Equal(
          BitConverter.SingleToInt32Bits((float)number), BitConverter.SingleToInt32Bits(float.CreateChecked(number)));
    }
  }

  private static void AssertNumbers<T>(params double[] numbers)
      where T : struct, INumber<T>
  {
    var values = new T[numbers.Length];
    NumberCodec<T>.DecodeNumbers(numbers, values);
    Assert.Equal(numbers.Select(T.CreateChecked), values);
    var back = new double[numbers.Length];
    NumberCodec<T>.EncodeNumbers(values, back);
    Assert.Equal(
        values.Select(static value => BitConverter.DoubleToInt64Bits(double.CreateChecked(value))),
        back.Select(BitConverter.DoubleToInt64Bits));
  }

  private static void AssertRange<T>()
      where T : struct, INumber<T>, IMinMaxValue<T>
  {
    var kind = NumberCodec<T>.FieldKind;
    Assert.Equal(JavaScriptSlotKind.Number, kind.Slot);
    Assert.True(kind.HasRange);

    var limits = new[] { double.CreateChecked(T.MinValue), double.CreateChecked(T.MaxValue), 0, 9007199254740992 };
    var numbers = limits
        .SelectMany(limit => new[]
        {
          limit - 1, limit - 0.5, Math.BitDecrement(limit), limit, Math.BitIncrement(limit), limit + 0.5,
          Math.BitDecrement(limit + 1), limit + 1,
        })
        .Concat([-0.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue]);
    foreach (var number in numbers)
    {
      // The comparison of the bridge.
      var permitted = Math.Truncate(number) >= kind.Min && Math.Truncate(number) < kind.End;
      var accepted = Record.Exception(() => T.CreateChecked(number)) is null;
      Assert.True(permitted == accepted, $"{typeof(T)} {number:R}: permitted {permitted}, accepted {accepted}");
    }
  }

  [Fact]
  public void OnlyACodecThatAcceptsAllValuesHasAPlainKind()
  {
    AssertKind<BoolCodec, bool>(JavaScriptSlotKind.Bool);
    AssertKind<StringCodec, string>(JavaScriptSlotKind.String);
    AssertKind<NumberCodec<double>, double>(JavaScriptSlotKind.Number);
    AssertKind<NumberCodec<float>, float>(JavaScriptSlotKind.Number);
    AssertKind<NumberCodec<Half>, Half>(JavaScriptSlotKind.Value);
    AssertKind<NumberCodec<Int128>, Int128>(JavaScriptSlotKind.Value);
    AssertKind<NumberCodec<BigInteger>, BigInteger>(JavaScriptSlotKind.Value);
    AssertKind<NumberCodec<decimal>, decimal>(JavaScriptSlotKind.Value);
    AssertKind<GuidCodec, Guid>(JavaScriptSlotKind.Value);
    AssertKind<UriCodec, Uri>(JavaScriptSlotKind.Value);
    AssertKind<DateTimeOffsetCodec, DateTimeOffset>(JavaScriptSlotKind.Value);
    AssertKind<TimeSpanCodec, TimeSpan>(JavaScriptSlotKind.Value);
    AssertKind<NumberEnumCodec<DayOfWeek>, DayOfWeek>(JavaScriptSlotKind.Value);
    AssertKind<JavaScriptValueCodec, JavaScriptValue>(JavaScriptSlotKind.Value);
    AssertKind<JavaScriptArrayCodec<int, NumberCodec<int>>, IReadOnlyList<int>>(JavaScriptSlotKind.Value);
  }

  // The nullable form accepts undefined and null, and keeps the kind and the range of its codec.
  [Fact]
  public void ANullableFormKeepsTheKindOfItsCodec()
  {
    const JavaScriptSlotKind nullish = JavaScriptSlotKind.AcceptsUndefined | JavaScriptSlotKind.AcceptsNull;
    AssertKind<NullableReferenceCodec<string, StringCodec>, string?>(JavaScriptSlotKind.String | nullish);
    AssertKind<NullableCodec<Guid, GuidCodec>, Guid?>(JavaScriptSlotKind.Value | nullish);
    var kind = NullableCodec<byte, NumberCodec<byte>>.FieldKind;
    Assert.Equal(JavaScriptSlotKind.Number | nullish, kind.Slot);
    Assert.Equal((true, 0d, 256d), (kind.HasRange, kind.Min, kind.End));
  }

  private static void AssertKind<TCodec, T>(JavaScriptSlotKind expected)
      where TCodec : IJavaScriptCodec<T>
  {
    Assert.Equal(expected, TCodec.FieldKind.Slot);
    Assert.False(TCodec.FieldKind.HasRange);
  }
}
