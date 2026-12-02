using System.Globalization;
using Expo.JSI;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record TupleSegment(string Name, (int Start, int End) Range);

public enum TupleColor { Red, Green }

[Union]
public abstract record TuplePairOrLabel
{
  public sealed record Pair((double, double) Value) : TuplePairOrLabel;
  public sealed record Label(string Value) : TuplePairOrLabel;
}

[Union]
public abstract record TuplePointOrRange
{
  public sealed record Point((double X, double Y) Value) : TuplePointOrRange;
  public sealed record Range((double, double) Value) : TuplePointOrRange;
}

[Union]
public abstract record TupleNamedLists
{
  public sealed record Xy(IReadOnlyList<(int X, int Y)> Value) : TupleNamedLists;
  public sealed record Ab(IReadOnlyList<(int A, int B)> Value) : TupleNamedLists;
}

[ExpoSharedObject]
public sealed partial class TupleCanvas : SharedObject
{
  [JS]
  public TupleCanvas((int Width, int Height) size)
  {
    Size = size;
  }

  [JS]
  public (int Width, int Height) Size { get; set; }

  [JS]
  public (int Width, int Height) Scale((int X, int Y) factor) => (Size.Width * factor.X, Size.Height * factor.Y);

  [Event]
  public partial Func<(int Width, int Height), Task> OnResized { get; }

  [JS]
  public Task ResizeAsync(int width, int height)
  {
    Size = (width, height);
    return OnResized(Size);
  }
}

[ExpoSharedObject]
public sealed partial class TupleEntry : SharedObject
{
  [JS]
  public TupleEntry()
  {
  }
}

[ExpoModule("TupleScenarios", Classes = new[] { typeof(TupleCanvas), typeof(TupleEntry) })]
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
  public (int A, int B) ShapeAb() => (1, 2);

  [JS]
  public (int C, int D) ShapeCd() => (1, 2);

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

  [JS]
  public TupleSegment EchoSegment(TupleSegment segment) => segment;

  [JS]
  public (int Start, int End)? Selection { get; set; }

  [JS]
  [Constant]
  public (int Major, int Minor) Version => (1, 2);

  [JS]
  public Task<IReadOnlyList<(string Name, (int, int) Range)>> ListRangesAsync() =>
      Task.FromResult<IReadOnlyList<(string Name, (int, int) Range)>>(new[] { ("a", (1, 4)) });

  [Event]
  public partial Func<(int X, int Y), Task> OnMoved { get; }

  [JS]
  public Task EmitMovedAsync(int x, int y) => OnMoved((x, y));

  // TArgs is an argument list: JavaScript receives two arguments.
  [JS]
  public int AddWith(JavaScriptCallback<(int, int), int> add) => add.Invoke((1, 2));

  // One tuple argument: JavaScript receives one array.
  [JS]
  public string OneTupleArgument(JavaScriptCallback<ValueTuple<(int, int)>, string> body) =>
      body.Invoke(ValueTuple.Create((1, 2)));

  // Names on TArgs have no effect on the JavaScript arguments.
  [JS]
  public string NamedArguments(JavaScriptCallback<(string Path, int Size), string> body) => body.Invoke(("a", 2));

  [JS]
  public string TupleResult(JavaScriptCallback<ValueTuple<(int, int)>, (int X, int Y)> body)
  {
    var result = body.Invoke(ValueTuple.Create((1, 2)));
    return $"{result.X}:{result.Y}";
  }

  [JS]
  public string DescribeColorPair([JSEnum(EnumRepresentation.Number)] (TupleColor, int)? pair) =>
      pair is { } value ? $"{value.Item1}:{value.Item2}" : "none";

  [JS]
  public (ArrayBuffer, int) EchoBuffer((ArrayBuffer, int) pair) => pair;

  [JS]
  public (ArrayBuffer Data, int Count) EchoLabeledBuffer((ArrayBuffer Data, int Count) pair) => pair;

  [JS]
  public async Task<(ArrayBuffer, int)> EchoBufferAsync((ArrayBuffer, int) pair)
  {
    await Task.Yield();
    return pair;
  }

  // 42 names no member of TupleColor, so encoding the result throws after the buffer element.
  [JS]
  public (ArrayBuffer, TupleColor) BrokenBufferTuple(ArrayBuffer buffer) => (buffer.Retain(), (TupleColor)42);

  [JS]
  public (JavaScriptValue, int) EchoValue((JavaScriptValue, int) pair) => pair;

  // The leaf-free twin of EchoValue, with the same call shape.
  [JS]
  public (int, int) EchoIntPair((int, int) pair) => pair;

  [JS]
  public (TupleEntry, int) EchoEntry((TupleEntry, int) pair) => pair;

  [JS]
  public string DescribePairOrLabel(TuplePairOrLabel value) => value switch
  {
    TuplePairOrLabel.Pair(var pair) => FormattableString.Invariant($"pair:{pair.Item1},{pair.Item2}"),
    TuplePairOrLabel.Label(var text) => $"label:{text}",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public TuplePairOrLabel MakePair() => new TuplePairOrLabel.Pair((3, 0));

  [JS]
  public string DescribePointOrRange(TuplePointOrRange value) => value switch
  {
    TuplePointOrRange.Point(var point) => FormattableString.Invariant($"point:{point.X},{point.Y}"),
    TuplePointOrRange.Range(var range) => FormattableString.Invariant($"range:{range.Item1},{range.Item2}"),
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeNamedLists(TupleNamedLists value) => value switch
  {
    TupleNamedLists.Xy(var items) => $"xy:{items[0].X},{items[0].Y}",
    TupleNamedLists.Ab(var items) => $"ab:{items[0].A},{items[0].B}",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };
}
