using System.Globalization;
using Expo.JSI;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record RecordBoundaryInner(double X, string Y);

public sealed record RecordBoundaryFields(
    int Whole,
    string Text,
    bool Flag,
    double Number,
    int? MaybeWhole,
    string? MaybeText,
    CallBoundaryLevel Level,
    float Single,
    RecordBoundaryInner Inner,
    double Last);

public sealed record RecordBoundaryDefaults(
    int Whole = 7,
    string Text = "d",
    int? MaybeWhole = 5,
    string? MaybeText = "m",
    CallBoundaryLevel Level = CallBoundaryLevel.High,
    RecordBoundaryInner? Inner = null,
    bool Flag = true);

public sealed record RecordBoundaryRange<T>(T Value, double Next);

public sealed record RecordBoundaryTexts(string A, string? B, string C);

public sealed record RecordBoundaryLeaves(ArrayBuffer Buffer, int Count, string Text);

public sealed record RecordBoundaryValues(JavaScriptValue First, double Middle, JavaScriptValue Last);

[ExpoModule("RecordBoundary")]
public sealed partial class RecordBoundaryModule
{
  // A test sets this to run code while a getter or a setter of a record runs. Tests of one class run
  // one after the other.
  internal static Action? During { get; set; }

  [JS] public void Run() => During?.Invoke();

  [JS] public string Fields(RecordBoundaryFields value) => Describe(value);

  [JS] public string FieldsFrom(JavaScriptCallback<RecordBoundaryFields> read) => Describe(read.Invoke());

  [JS] public string Defaults(RecordBoundaryDefaults value) => Describe(value);

  [JS] public string DefaultsFrom(JavaScriptCallback<RecordBoundaryDefaults> read) => Describe(read.Invoke());

  [JS] public string Int8(RecordBoundaryRange<sbyte> value) => Describe(value.Value);

  [JS] public string Uint8(RecordBoundaryRange<byte> value) => Describe(value.Value);

  [JS] public string Int16(RecordBoundaryRange<short> value) => Describe(value.Value);

  [JS] public string Uint16(RecordBoundaryRange<ushort> value) => Describe(value.Value);

  [JS] public string Int32(RecordBoundaryRange<int> value) => Describe(value.Value);

  [JS] public string Uint32(RecordBoundaryRange<uint> value) => Describe(value.Value);

  [JS] public string Int64(RecordBoundaryRange<long> value) => Describe(value.Value);

  [JS] public string Uint64(RecordBoundaryRange<ulong> value) => Describe(value.Value);

  [JS] public string MaybeInt32(RecordBoundaryRange<int?> value) => Describe(value.Value);

  [JS] public string Float32(RecordBoundaryRange<float> value) => Describe(value.Value);

  [JS] public string Float64(RecordBoundaryRange<double> value) => Describe(value.Value);

  [JS] public string Labeled((int Whole, string Text) value) => $"{value.Whole}|{value.Text}";

  [JS] public RecordBoundaryTexts Texts(RecordBoundaryTexts value) => value;

  [JS]
  public string Leaves(RecordBoundaryLeaves value) => $"{value.Count}|{value.Text}";

  [JS]
  public string Values(RecordBoundaryValues value) =>
      FormattableString.Invariant($"{value.First.Kind}|{value.Middle}|{value.Last.Kind}");

  [JS] public double Total(IReadOnlyList<RecordBoundaryInner> values) => values.Sum(static value => value.X);

  [JS]
  public RecordBoundaryFields Make() =>
      new(1, "zażółć 😀", true, 2.5, null, "m", CallBoundaryLevel.Low, 0.5f, new RecordBoundaryInner(3, "y"), -0.0);

  [JS] public RecordBoundaryDefaults MakeDefaults() => new();

  [JS] public (int Whole, string Text) MakeLabeled() => (1, "a");

  [JS] public RecordBoundaryTexts MakeInvalidText() => new("a", "\uD800", "c");

  internal static string Describe(RecordBoundaryFields value) =>
      string.Join('|', Describe(value.Whole), value.Text, value.Flag, Describe(value.Number), Describe(value.MaybeWhole),
          value.MaybeText ?? "null", value.Level, Describe(value.Single), Describe(value.Inner), Describe(value.Last));

  private static string Describe(RecordBoundaryDefaults value) =>
      string.Join('|', Describe(value.Whole), value.Text, Describe(value.MaybeWhole), value.MaybeText ?? "null", value.Level,
          Describe(value.Inner), value.Flag);

  private static string Describe(RecordBoundaryInner? value) =>
      value is null ? "null" : FormattableString.Invariant($"({value.X},{value.Y})");

  private static string Describe<T>(T value) =>
      value is null ? "null" : string.Create(CultureInfo.InvariantCulture, $"{value}");
}
