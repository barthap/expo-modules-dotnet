using System.Collections;
using Expo.JSI;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record NumberArrayBoundaryLists(IReadOnlyList<double> A, double B, IReadOnlyList<int>? C);

[ExpoModule("NumberArrayBoundary")]
public sealed partial class NumberArrayBoundaryModule
{
  // A test sets this to run code while a getter or a setter of an array runs. Tests of one class run
  // one after the other.
  internal static Action? During { get; set; }

  [JS] public void Run() => During?.Invoke();

  [JS] public IReadOnlyList<sbyte> Int8(IReadOnlyList<sbyte> value) => value;

  [JS] public IReadOnlyList<byte> Uint8(IReadOnlyList<byte> value) => value;

  [JS] public IReadOnlyList<short> Int16(IReadOnlyList<short> value) => value;

  [JS] public IReadOnlyList<ushort> Uint16(IReadOnlyList<ushort> value) => value;

  [JS] public IReadOnlyList<int> Int32(IReadOnlyList<int> value) => value;

  [JS] public IReadOnlyList<uint> Uint32(IReadOnlyList<uint> value) => value;

  [JS] public IReadOnlyList<long> Int64(IReadOnlyList<long> value) => value;

  [JS] public IReadOnlyList<ulong> Uint64(IReadOnlyList<ulong> value) => value;

  [JS] public IReadOnlyList<float> Float32(IReadOnlyList<float> value) => value;

  [JS] public IReadOnlyList<double> Float64(IReadOnlyList<double> value) => value;

  [JS] public IReadOnlyList<double> Float64From(JavaScriptCallback<IReadOnlyList<double>> read) => read.Invoke();

  [JS] public IReadOnlyList<int> Int32From(JavaScriptCallback<IReadOnlyList<int>> read) => read.Invoke();

  [JS]
  public async Task<IReadOnlyList<double>> Float64Async(IReadOnlyList<double> value)
  {
    await Task.Yield();
    return value;
  }

  [JS] public IReadOnlyList<double?> Maybe(IReadOnlyList<double?> value) => value;

  [JS] public IReadOnlyList<int>? MaybeList(IReadOnlyList<int>? value) => value;

  [JS] public IReadOnlyList<IReadOnlyList<double>> Nested(IReadOnlyList<IReadOnlyList<double>> value) => value;

  [JS] public NumberArrayBoundaryLists Lists(NumberArrayBoundaryLists value) => value;

  [JS] public int Count(IReadOnlyList<double> value) => value.Count;

  // 0, 1, 2 and so on, in each kind of list that a module can return.
  [JS] public IReadOnlyList<double> Make(int count) => Numbers(count).ToArray();

  [JS] public IReadOnlyList<int> MakeInts(int count) => Enumerable.Range(0, count).ToArray();

  [JS] public IReadOnlyList<double> MakeList(int count) => Numbers(count).ToList();

  [JS] public IReadOnlyList<double> MakeOther(int count) => new OtherList(Numbers(count).ToArray());

  private static IEnumerable<double> Numbers(int count) => Enumerable.Range(0, count).Select(static x => (double)x);

  private sealed class OtherList(double[] values) : IReadOnlyList<double>
  {
    public double this[int index] => values[index];

    public int Count => values.Length;

    public IEnumerator<double> GetEnumerator() => throw new NotSupportedException();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
  }
}
