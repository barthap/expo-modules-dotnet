using System;
using System.Globalization;
using System.Threading.Tasks;
using Expo.ModulesCore.Codecs;

namespace Expo.ModulesCore.Tests.Modules;

public enum CallBoundaryLevel
{
  Low = 1,
  High = 2,
}

[JSEnum(EnumRepresentation.Number)]
public enum CallBoundaryCode
{
  One = 1,
  Two = 2,
}

public sealed record CallBoundaryRecord(double X, double Y);

[ExpoModule("CallBoundary")]
public sealed partial class CallBoundaryModule
{
  // A test sets this to run code while a call runs. Tests of one class run one after the other.
  internal static Action? During { get; set; }

  [JS] public sbyte Int8(sbyte value) => value;

  [JS] public byte Uint8(byte value) => value;

  [JS] public short Int16(short value) => value;

  [JS] public ushort Uint16(ushort value) => value;

  [JS] public int Int32(int value) => value;

  [JS] public uint Uint32(uint value) => value;

  [JS] public long Int64(long value) => value;

  [JS] public ulong Uint64(ulong value) => value;

  [JS] public float Float32(float value) => value;

  [JS] public double Float64(double value) => value;

  [JS] public bool Not(bool value) => !value;

  [JS] public string Text(string value) => value;

  [JS]
  public string Codes(string value) =>
      string.Join(',', Array.ConvertAll(value.ToCharArray(), static c => ((int)c).ToString("X4", CultureInfo.InvariantCulture)));

  [JS] public int? MaybeInt(int? value) => value;

  [JS] public bool? MaybeBool(bool? value) => value;

  [JS] public string? MaybeText(string? value) => value;

  [JS] public CallBoundaryLevel Level(CallBoundaryLevel value) => value;

  [JS] public CallBoundaryLevel? MaybeLevel(CallBoundaryLevel? value) => value;

  [JS] public CallBoundaryCode Code(CallBoundaryCode value) => value;

  [JS] public Guid Id(Guid value) => value;

  [JS] public Uri Link(Uri value) => value;

  [JS] public TimeSpan Span(TimeSpan value) => value;

  [JS]
  public string Defaults(int number = 7, string text = "d", bool flag = true, CallBoundaryLevel level = CallBoundaryLevel.High) =>
      $"{number}|{text}|{flag}|{level}";

  [JS]
  public string NullableDefaults(int? number = 7, string? text = "d") =>
      $"{number?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{text ?? "null"}";

  [JS]
  public string Ten(
      int a, string b, bool c, double d, string e, CallBoundaryRecord f, bool g, string h, int? i, string j = "last") =>
      FormattableString.Invariant($"{a}|{b}|{c}|{d}|{e}|{f.X},{f.Y}|{g}|{h}|{i?.ToString(CultureInfo.InvariantCulture) ?? "null"}|{j}");

  [JS]
  public async Task<string> TenAsync(
      int a, string b, bool c, double d, string e, CallBoundaryRecord f, bool g, string h, int? i, string j = "last")
  {
    await Task.Yield();
    return Ten(a, b, c, d, e, f, g, h, i, j);
  }

  [JS]
  public string Mixed(CallBoundaryRecord first, int second, CallBoundaryRecord third, string fourth) =>
      FormattableString.Invariant($"{first.X},{first.Y}|{second}|{third.X},{third.Y}|{fourth}");

  [JS]
  public void Nothing()
  {
  }

  [JS] public string LoneSurrogate() => "a\uD800b";

  [JS] public string NullText() => null!;

  [JS]
  public async Task<string> LoneSurrogateAsync()
  {
    await Task.Yield();
    return "a\uD800b";
  }

  [JS] public string Fail() => throw new InvalidOperationException("the module failed");

  [JS]
  public double RunThenNumber()
  {
    During?.Invoke();
    return 1;
  }

  [JS]
  public string RunThenText()
  {
    During?.Invoke();
    return "text";
  }

  [JS]
  public void RunThenNothing() => During?.Invoke();

  [JS]
  public CallBoundaryRecord RunThenRecord()
  {
    During?.Invoke();
    return new CallBoundaryRecord(1, 2);
  }

  [JS]
  public Task<int> RunThenAsync()
  {
    During?.Invoke();
    return Task.FromResult(1);
  }

  [JS] public int Number { get; set; } = 1;

  [JS] public string Label { get; set; } = "label";

  [JS] public bool? Flag { get; set; }

  [JS] public double Bad => throw new InvalidOperationException("the getter failed");
}
