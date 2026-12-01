using System.Globalization;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record TupleSegment(string Name, (int Start, int End) Range);

[ExpoModule("TupleScenarios")]
public sealed partial class TupleScenariosModule : Module
{
  public static int SwapCalls;

  public TupleScenariosModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  [JS]
  public (string, int) Swap((int, string) pair)
  {
    SwapCalls++;
    return (pair.Item2, pair.Item1);
  }

  [JS]
  public string DescribeLongForm(ValueTuple<int, string> pair) => $"{pair.Item1}:{pair.Item2}";

  [JS]
  public (double X, double Y) Scale((double X, double Y) point, double factor) => (point.X * factor, point.Y * factor);

  [JS]
  public string DescribeOptional((double X, double? Y) point) =>
      FormattableString.Invariant($"{point.X}:{(point.Y is { } y ? y.ToString(CultureInfo.InvariantCulture) : "null")}");

  [JS]
  public string DescribeMaybeText((int, string?) pair) => $"{pair.Item1}:{pair.Item2 ?? "null"}";

  [JS]
  public (int, int)? Maybe((int, int)? pair) => pair;

  [JS]
  public (int, int, int, int, int, int, int, int) Eight((int, int, int, int, int, int, int, int) value) => value;

  [JS]
  public (int, int, int, int, int, int, int, int, int) Nine((int, int, int, int, int, int, int, int, int) value) => value;

  [JS]
  public IReadOnlyList<(string Name, (int, int) Range)> EchoRanges(IReadOnlyList<(string Name, (int, int) Range)> ranges) => ranges;

  [JS]
  public IReadOnlyDictionary<string, (int, int)?> Spans() =>
      new Dictionary<string, (int, int)?> { ["a"] = (1, 2), ["b"] = null };

  [JS]
  public (IReadOnlyList<int> Values, TupleSegment Segment) Bundle((IReadOnlyList<int> Values, TupleSegment Segment) bundle) => bundle;
}
