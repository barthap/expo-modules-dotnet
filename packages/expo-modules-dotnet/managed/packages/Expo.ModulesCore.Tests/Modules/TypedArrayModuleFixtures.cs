using System.Globalization;

namespace Expo.ModulesCore.Tests.Modules;

// Generated bindings for every typed array kind, TypedArray, and DataView. Every authored read of a
// view counts in Calls, so a test proves that a failed decode never reached authored code.
[ExpoModule("TypedArrayKinds", Classes = new[] { typeof(TypedArrayKindsEntry) })]
public sealed partial class TypedArrayKindsModule : Module, IDisposable
{
  public TypedArrayKindsModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  public static int Calls;

  // "{ByteOffset}:{Length}:{ByteLength}:{BytesPerElement}" for a typed array.
  public static string Describe(TypedArray view)
  {
    Calls++;
    return string.Create(
        CultureInfo.InvariantCulture,
        $"{view.ByteOffset}:{view.Length}:{view.ByteLength}:{view.BytesPerElement}");
  }

  private static void WriteExtremes<T>(TypedArray<T> array, T max, T min)
      where T : unmanaged
  {
    Calls++;
    array.WithElements(elements =>
    {
      elements[0] = max;
      elements[1] = min;
    });
  }

  // In-place writes, one per kind: the largest value of the element type to element 0, the smallest
  // to element 1.
  [JS] public void WriteExtremesInt8Array(Int8Array array) => WriteExtremes(array, sbyte.MaxValue, sbyte.MinValue);
  [JS] public void WriteExtremesUint8Array(Uint8Array array) => WriteExtremes(array, byte.MaxValue, byte.MinValue);
  [JS] public void WriteExtremesUint8ClampedArray(Uint8ClampedArray array) => WriteExtremes(array, byte.MaxValue, byte.MinValue);
  [JS] public void WriteExtremesInt16Array(Int16Array array) => WriteExtremes(array, short.MaxValue, short.MinValue);
  [JS] public void WriteExtremesUint16Array(Uint16Array array) => WriteExtremes(array, ushort.MaxValue, ushort.MinValue);
  [JS] public void WriteExtremesInt32Array(Int32Array array) => WriteExtremes(array, int.MaxValue, int.MinValue);
  [JS] public void WriteExtremesUint32Array(Uint32Array array) => WriteExtremes(array, uint.MaxValue, uint.MinValue);
  [JS] public void WriteExtremesFloat32Array(Float32Array array) => WriteExtremes(array, float.MaxValue, float.MinValue);
  [JS] public void WriteExtremesFloat64Array(Float64Array array) => WriteExtremes(array, double.MaxValue, double.MinValue);
  [JS] public void WriteExtremesBigInt64Array(BigInt64Array array) => WriteExtremes(array, long.MaxValue, long.MinValue);
  [JS] public void WriteExtremesBigUint64Array(BigUint64Array array) => WriteExtremes(array, ulong.MaxValue, ulong.MinValue);

  // Parameter, return, async result, and property for each view type.
  [JS]
  public Int8Array EchoInt8Array(Int8Array value) => value.Retain();

  [JS]
  public async Task<Int8Array> EchoInt8ArrayAsync(Int8Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Int8Array? storedInt8Array;

  [JS]
  public Int8Array? StoredInt8Array
  {
    get => storedInt8Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedInt8Array?.Dispose();
      storedInt8Array = copy;
    }
  }

  [JS]
  public Uint8Array EchoUint8Array(Uint8Array value) => value.Retain();

  [JS]
  public async Task<Uint8Array> EchoUint8ArrayAsync(Uint8Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Uint8Array? storedUint8Array;

  [JS]
  public Uint8Array? StoredUint8Array
  {
    get => storedUint8Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedUint8Array?.Dispose();
      storedUint8Array = copy;
    }
  }

  [JS]
  public Uint8ClampedArray EchoUint8ClampedArray(Uint8ClampedArray value) => value.Retain();

  [JS]
  public async Task<Uint8ClampedArray> EchoUint8ClampedArrayAsync(Uint8ClampedArray value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Uint8ClampedArray? storedUint8ClampedArray;

  [JS]
  public Uint8ClampedArray? StoredUint8ClampedArray
  {
    get => storedUint8ClampedArray?.Retain();
    set
    {
      var copy = value?.Retain();
      storedUint8ClampedArray?.Dispose();
      storedUint8ClampedArray = copy;
    }
  }

  [JS]
  public Int16Array EchoInt16Array(Int16Array value) => value.Retain();

  [JS]
  public async Task<Int16Array> EchoInt16ArrayAsync(Int16Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Int16Array? storedInt16Array;

  [JS]
  public Int16Array? StoredInt16Array
  {
    get => storedInt16Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedInt16Array?.Dispose();
      storedInt16Array = copy;
    }
  }

  [JS]
  public Uint16Array EchoUint16Array(Uint16Array value) => value.Retain();

  [JS]
  public async Task<Uint16Array> EchoUint16ArrayAsync(Uint16Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Uint16Array? storedUint16Array;

  [JS]
  public Uint16Array? StoredUint16Array
  {
    get => storedUint16Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedUint16Array?.Dispose();
      storedUint16Array = copy;
    }
  }

  [JS]
  public Int32Array EchoInt32Array(Int32Array value) => value.Retain();

  [JS]
  public async Task<Int32Array> EchoInt32ArrayAsync(Int32Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Int32Array? storedInt32Array;

  [JS]
  public Int32Array? StoredInt32Array
  {
    get => storedInt32Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedInt32Array?.Dispose();
      storedInt32Array = copy;
    }
  }

  [JS]
  public Uint32Array EchoUint32Array(Uint32Array value) => value.Retain();

  [JS]
  public async Task<Uint32Array> EchoUint32ArrayAsync(Uint32Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Uint32Array? storedUint32Array;

  [JS]
  public Uint32Array? StoredUint32Array
  {
    get => storedUint32Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedUint32Array?.Dispose();
      storedUint32Array = copy;
    }
  }

  [JS]
  public Float32Array EchoFloat32Array(Float32Array value) => value.Retain();

  [JS]
  public async Task<Float32Array> EchoFloat32ArrayAsync(Float32Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  private Float32Array? storedFloat32Array;

  [JS]
  public Float32Array? StoredFloat32Array
  {
    get => storedFloat32Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedFloat32Array?.Dispose();
      storedFloat32Array = copy;
    }
  }

  [JS]
  public Float64Array EchoFloat64Array(Float64Array value) => value.Retain();

  [JS]
  public async Task<Float64Array> EchoFloat64ArrayAsync(Float64Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private Float64Array? storedFloat64Array;

  [JS]
  public Float64Array? StoredFloat64Array
  {
    get => storedFloat64Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedFloat64Array?.Dispose();
      storedFloat64Array = copy;
    }
  }

  [JS]
  public BigInt64Array EchoBigInt64Array(BigInt64Array value) => value.Retain();

  [JS]
  public async Task<BigInt64Array> EchoBigInt64ArrayAsync(BigInt64Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private BigInt64Array? storedBigInt64Array;

  [JS]
  public BigInt64Array? StoredBigInt64Array
  {
    get => storedBigInt64Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedBigInt64Array?.Dispose();
      storedBigInt64Array = copy;
    }
  }

  [JS]
  public BigUint64Array EchoBigUint64Array(BigUint64Array value) => value.Retain();

  [JS]
  public async Task<BigUint64Array> EchoBigUint64ArrayAsync(BigUint64Array value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private BigUint64Array? storedBigUint64Array;

  [JS]
  public BigUint64Array? StoredBigUint64Array
  {
    get => storedBigUint64Array?.Retain();
    set
    {
      var copy = value?.Retain();
      storedBigUint64Array?.Dispose();
      storedBigUint64Array = copy;
    }
  }

  [JS]
  public TypedArray EchoTypedArray(TypedArray value) => value.Retain();

  [JS]
  public async Task<TypedArray> EchoTypedArrayAsync(TypedArray value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private TypedArray? storedTypedArray;

  [JS]
  public TypedArray? StoredTypedArray
  {
    get => storedTypedArray?.Retain();
    set
    {
      var copy = value?.Retain();
      storedTypedArray?.Dispose();
      storedTypedArray = copy;
    }
  }

  [JS]
  public DataView EchoDataView(DataView value) => value.Retain();

  [JS]
  public async Task<DataView> EchoDataViewAsync(DataView value)
  {
    await Task.Yield();
    return value.Retain();
  }

  // Stores and returns only Retain() copies; the module owns the stored copy until Dispose.
  private DataView? storedDataView;

  [JS]
  public DataView? StoredDataView
  {
    get => storedDataView?.Retain();
    set
    {
      var copy = value?.Retain();
      storedDataView?.Dispose();
      storedDataView = copy;
    }
  }

  [JS]
  public string DescribeFloat32Array(Float32Array samples) =>
      Describe(samples) + ":" + string.Join(
          ",", samples.ToArray().Select(value => value.ToString(CultureInfo.InvariantCulture)));

  [JS]
  public string KindOf(TypedArray array)
  {
    Calls++;
    return $"{array.Kind}:{array.GetType().Name}";
  }

  [JS]
  public Int32Array MakeInt32Array() => Int32Array.CopyFrom(new[] { 1, -2 });

  [JS]
  public async Task<Float64Array> MakeFloat64ArrayAsync()
  {
    await Task.Yield();
    return Float64Array.CopyFrom(new[] { 1.5, 2.5 });
  }

  [JS]
  public TypedArray MakeUint16AsTypedArray() => Uint16Array.CopyFrom(new ushort[] { 1, 65535 });

  [JS]
  public DataView MakeDataView() => DataView.CopyFrom(new byte[] { 1, 2, 3 });

  [JS]
  public void FillFloat32Array(Float32Array samples)
  {
    Calls++;
    samples.WithElements(elements => elements.Fill(0.5f));
  }

  [JS]
  public string FillOptionalFloat32Array(Float32Array? samples)
  {
    if (samples is null)
    {
      return "null";
    }
    FillFloat32Array(samples);
    return "filled";
  }

  [JS]
  public void FillUint8Array(Uint8Array bytes)
  {
    Calls++;
    bytes.WithElements(elements => elements.Fill(0x42));
  }

  [JS]
  public void TakeAnyTypedArray(TypedArray array) => Calls++;

  [JS]
  public void TakeDataView(DataView view) => Calls++;

  // Calls a JavaScript callback while the element span borrows JavaScript storage, then after it.
  [JS]
  public string CallInsideBorrow(Float32Array samples, JavaScriptCallback<int> callback)
  {
    var inside = samples.WithElements(_ =>
    {
      try
      {
        return $"ran:{callback.Invoke()}";
      }
      catch (InvalidOperationException exception)
      {
        return exception.Message;
      }
    });
    return $"{inside}|ran:{callback.Invoke()}";
  }

  // Native-backed storage is held by the view, so JavaScript may run during its borrow.
  [JS]
  public string CallInsideNativeBorrow(JavaScriptCallback<int> callback)
  {
    using var samples = Float32Array.Allocate(2);
    return samples.WithElements(_ => $"ran:{callback.Invoke()}");
  }

  [JS]
  public IReadOnlyList<Float32Array> EchoFloat32List(IReadOnlyList<Float32Array> views) =>
      views.Select(view => view.Retain()).ToArray();

  [JS]
  public IReadOnlyList<BigInt64Array> EchoBigInt64List(IReadOnlyList<BigInt64Array> views) =>
      views.Select(view => view.Retain()).ToArray();

  [JS]
  public IReadOnlyList<DataView> EchoDataViewList(IReadOnlyList<DataView> views) =>
      views.Select(view => view.Retain()).ToArray();

  [JS]
  public Dictionary<string, Int16Array> EchoInt16Map(Dictionary<string, Int16Array> views) =>
      views.ToDictionary(entry => entry.Key, entry => entry.Value.Retain());

  [JS]
  public Dictionary<string, BigInt64Array> EchoBigInt64Map(Dictionary<string, BigInt64Array> views) =>
      views.ToDictionary(entry => entry.Key, entry => entry.Value.Retain());

  [JS]
  public Dictionary<string, DataView> EchoDataViewMap(Dictionary<string, DataView> views) =>
      views.ToDictionary(entry => entry.Key, entry => entry.Value.Retain());

  [JS]
  public SampleFrame EchoFrame(SampleFrame frame) =>
      new(frame.Samples.Retain(), frame.Header?.Retain(), frame.Stamps.Retain(), frame.Levels.Retain());

  [JS]
  public string DescribeSamples(Samples samples) => samples switch
  {
    Samples.Floats(var floats) => $"floats:{floats.Length}",
    Samples.Shorts(var shorts) => $"shorts:{shorts.Length}",
    Samples.Text(var text) => $"text:{text}",
    _ => throw new ArgumentOutOfRangeException(nameof(samples)),
  };

  [JS]
  public string DescribeSamplesOrPoint(SamplesOrPoint value) => value switch
  {
    SamplesOrPoint.View(var view) => $"view:{view.Kind}",
    SamplesOrPoint.Point(var point) => string.Create(CultureInfo.InvariantCulture, $"point:{point.X}:{point.Y}"),
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [Event]
  public partial Func<Float32Array?, Task> OnSamples { get; }

  [Event]
  public partial Func<BigInt64Array?, Task> OnStamps { get; }

  [Event]
  public partial Func<DataView?, Task> OnHeader { get; }

  private static string Size(TypedArray? view) =>
      view is null ? "null" : view.Length.ToString(CultureInfo.InvariantCulture);

  private static string Size(DataView? view) =>
      view is null ? "null" : view.ByteLength.ToString(CultureInfo.InvariantCulture);

  // The view, or null, goes to the event and to the callback and stays with the author, who still
  // reads it afterwards.
  [JS]
  public string ForwardSamples(Float32Array? samples, JavaScriptCallback<ValueTuple<Float32Array?>, bool> callback)
  {
    OnSamples(samples).GetAwaiter().GetResult();
    var seen = callback.Invoke(ValueTuple.Create(samples));
    return $"{(seen ? "true" : "false")}:{Size(samples)}";
  }

  [JS]
  public string ForwardStamps(BigInt64Array? stamps, JavaScriptCallback<ValueTuple<BigInt64Array?>, bool> callback)
  {
    OnStamps(stamps).GetAwaiter().GetResult();
    var seen = callback.Invoke(ValueTuple.Create(stamps));
    return $"{(seen ? "true" : "false")}:{Size(stamps)}";
  }

  [JS]
  public string ForwardHeader(DataView? header, JavaScriptCallback<ValueTuple<DataView?>, bool> callback)
  {
    OnHeader(header).GetAwaiter().GetResult();
    var seen = callback.Invoke(ValueTuple.Create(header));
    return $"{(seen ? "true" : "false")}:{Size(header)}";
  }

  // A view returned by the callback belongs to the author, who disposes it.
  [JS]
  public string TakeSamples(JavaScriptCallback<Float32Array?> callback)
  {
    using var samples = callback.Invoke();
    return Size(samples);
  }

  [JS]
  public string TakeStamps(JavaScriptCallback<BigInt64Array?> callback)
  {
    using var stamps = callback.Invoke();
    return Size(stamps);
  }

  [JS]
  public string TakeHeader(JavaScriptCallback<DataView?> callback)
  {
    using var header = callback.Invoke();
    return Size(header);
  }

  public void Dispose()
  {
    storedInt8Array?.Dispose();
    storedInt8Array = null;
    storedUint8Array?.Dispose();
    storedUint8Array = null;
    storedUint8ClampedArray?.Dispose();
    storedUint8ClampedArray = null;
    storedInt16Array?.Dispose();
    storedInt16Array = null;
    storedUint16Array?.Dispose();
    storedUint16Array = null;
    storedInt32Array?.Dispose();
    storedInt32Array = null;
    storedUint32Array?.Dispose();
    storedUint32Array = null;
    storedFloat32Array?.Dispose();
    storedFloat32Array = null;
    storedFloat64Array?.Dispose();
    storedFloat64Array = null;
    storedBigInt64Array?.Dispose();
    storedBigInt64Array = null;
    storedBigUint64Array?.Dispose();
    storedBigUint64Array = null;
    storedTypedArray?.Dispose();
    storedTypedArray = null;
    storedDataView?.Dispose();
    storedDataView = null;
  }
}

[ExpoSharedObject]
public sealed partial class TypedArrayKindsEntry : SharedObject
{
  private readonly string seed;

  [JS]
  public TypedArrayKindsEntry(Float32Array samples, BigInt64Array stamps, DataView header)
  {
    seed = string.Create(CultureInfo.InvariantCulture, $"{samples.Length}:{stamps.Length}:{header.ByteLength}");
  }

  [JS]
  public string ReadSeed() => seed;

  [JS]
  public int Sum(Int32Array values) => values.WithReadOnlyElements(elements =>
  {
    var total = 0;
    foreach (var value in elements)
    {
      total += value;
    }
    return total;
  });

  [Event]
  public partial Func<Float32Array?, Task> OnSamples { get; }

  [JS]
  public int EmitSamples(Float32Array samples)
  {
    OnSamples(samples).GetAwaiter().GetResult();
    return samples.Length;
  }
}

public sealed record SampleFrame(Float64Array Samples, DataView? Header, BigInt64Array Stamps, Float32Array Levels);

public sealed record TypedArrayPoint(double X, double Y);

[Union]
public abstract record Samples
{
  public sealed record Floats(Float32Array Value) : Samples;
  public sealed record Shorts(Int16Array Value) : Samples;
  public sealed record Text(string Value) : Samples;
}

// The TypedArray case comes first, so a record value fails the TypedArray attempt (one pre-check)
// before it decodes as the record case.
[Union]
public abstract record SamplesOrPoint
{
  public sealed record View(TypedArray Value) : SamplesOrPoint;
  public sealed record Point(TypedArrayPoint Value) : SamplesOrPoint;
}
