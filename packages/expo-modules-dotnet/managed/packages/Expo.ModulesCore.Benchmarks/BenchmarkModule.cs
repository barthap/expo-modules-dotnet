using Expo.ModulesCore;

namespace Expo.ModulesCore.Benchmarks;

public sealed record BenchRecord4(double A, double B, double C, double D);

public sealed record BenchRecord12(
    double N1,
    double N2,
    double N3,
    double N4,
    double N5,
    double N6,
    string S1,
    string S2,
    string S3,
    string S4,
    string S5,
    string S6);

public sealed record BenchNested48(BenchRecord12 R1, BenchRecord12 R2, BenchRecord12 R3, BenchRecord12 R4);

[Union]
public abstract record BenchMixed
{
  public sealed record Number(double Value) : BenchMixed;
  public sealed record Text(string Value) : BenchMixed;
  public sealed record Flag(bool Value) : BenchMixed;
}

// The typed array case comes first, so a record argument is refused by the typed array test before
// it decodes as the record case. The case shows what that refused case costs.
[Union]
public abstract record BenchSamplesOrRecord
{
  public sealed record Samples(TypedArray Value) : BenchSamplesOrRecord;
  public sealed record Record(BenchRecord4 Value) : BenchSamplesOrRecord;
}

// The list case comes first, so a record argument fails the list case before it decodes as the
// record case. The case shows what that refused case costs.
[Union]
public abstract record BenchNumbersOrRecord
{
  public sealed record Numbers(IReadOnlyList<double> Value) : BenchNumbersOrRecord;
  public sealed record Record(BenchRecord4 Value) : BenchNumbersOrRecord;
}

public sealed record BenchRect(double Width, double Height);

public sealed record BenchCircle(double Radius);

public sealed record BenchEntry(string Name);

[Union]
public abstract record BenchAmount
{
  public sealed record Whole(int Value) : BenchAmount;
  public sealed record Fraction(double Value) : BenchAmount;
}

[Union]
public abstract record BenchShape
{
  public sealed record Round(BenchCircle Value) : BenchShape;
  public sealed record Rectangle(BenchRect Value) : BenchShape;
}

[Union]
public abstract record BenchLink
{
  public sealed record Address(Uri Value) : BenchLink;
  public sealed record Text(string Value) : BenchLink;
}

[Union]
public abstract record BenchItems
{
  public sealed record Numbers(IReadOnlyList<double> Value) : BenchItems;
  public sealed record Named(BenchEntry Value) : BenchItems;
}

// Each make method builds the value that the matching native control builds. Each take method reads
// its argument through the generated decoder and keeps a count and a checksum of the ends, so the
// result stays observable without a traversal that the native control does not do.
[ExpoModule("Benchmark")]
public sealed partial class BenchmarkModule
{
  private const string String16 = "abcdefghijklmnop";

  private double receivedCount = -1;
  private double receivedChecksum = -1;

  [JS]
  public void ResetReceived()
  {
    receivedCount = -1;
    receivedChecksum = -1;
  }

  [JS]
  public double ReceivedCount() => receivedCount;

  [JS]
  public double ReceivedChecksum() => receivedChecksum;

  [JS]
  public void Noop()
  {
  }

  [JS]
  public Task NoopAsync() => Task.CompletedTask;

  [JS]
  public double AddDoubles(double a, double b) => a + b;

  [JS]
  public bool EchoBoolean(bool value) => value;

  [JS]
  public int EchoInt(int value) => value;

  [JS]
  public double EchoDouble(double value) => value;

  [JS]
  public void TakeString(string value)
  {
    receivedCount = value.Length;
    receivedChecksum = value[0] + value[^1];
  }

  [JS]
  public string MakeString() => String16;

  [JS]
  public void TakeRecord4(BenchRecord4 value)
  {
    receivedCount = 4;
    receivedChecksum = value.A + value.D;
  }

  [JS]
  public BenchRecord4 MakeRecord4() => new(1, 2, 3, 4);

  [JS]
  public void TakeRecord12(BenchRecord12 value)
  {
    receivedCount = 12;
    receivedChecksum = value.N1 + value.N6 + value.S1.Length + value.S6.Length;
  }

  [JS]
  public BenchRecord12 MakeRecord12() => NewRecord12();

  [JS]
  public void TakeNested48(BenchNested48 value)
  {
    receivedCount = 48;
    receivedChecksum = value.R1.N1 + value.R4.N6 + value.R4.S6.Length;
  }

  [JS]
  public BenchNested48 MakeNested48() => new(NewRecord12(), NewRecord12(), NewRecord12(), NewRecord12());

  [JS]
  public void TakeDictionary(IReadOnlyDictionary<string, double> value)
  {
    receivedCount = value.Count;
    receivedChecksum = value["k3"];
  }

  [JS]
  public IReadOnlyDictionary<string, double> MakeDictionary(int count)
  {
    var result = new Dictionary<string, double>(count);
    for (var i = 0; i < count; i++)
    {
      result["k" + i] = i;
    }
    return result;
  }

  [JS]
  public void TakeNumbers(IReadOnlyList<double> value)
  {
    receivedCount = value.Count;
    receivedChecksum = value[0] + value[^1];
  }

  [JS]
  public IReadOnlyList<double> MakeNumbers(int count)
  {
    var result = new double[count];
    for (var i = 0; i < count; i++)
    {
      result[i] = i;
    }
    return result;
  }

  [JS]
  public void TakeFreeFormDictionary(IReadOnlyDictionary<string, object?> value)
  {
    receivedCount = value.Count;
    receivedChecksum = value["k3"] is double number ? number : -1;
  }

  [JS]
  public void TakeFreeFormList(IReadOnlyList<object?> value)
  {
    receivedCount = value.Count;
    receivedChecksum = (value[0] is double first ? first : -1) + (value[^1] is double last ? last : -1);
  }

  [JS]
  public void TakeStrings(IReadOnlyList<string> value)
  {
    receivedCount = value.Count;
    receivedChecksum = value[0].Length + value[^1].Length;
  }

  [JS]
  public IReadOnlyList<string> MakeStrings(int count)
  {
    var result = new string[count];
    for (var i = 0; i < count; i++)
    {
      result[i] = "s" + i;
    }
    return result;
  }

  [JS]
  public void TakeRecords4(IReadOnlyList<BenchRecord4> value)
  {
    receivedCount = value.Count;
    receivedChecksum = value[0].A + value[^1].D;
  }

  [JS]
  public IReadOnlyList<BenchRecord4> MakeRecords4(int count)
  {
    var result = new BenchRecord4[count];
    for (var i = 0; i < count; i++)
    {
      result[i] = new BenchRecord4(1, 2, 3, 4);
    }
    return result;
  }

  [JS]
  public void TakeMixed(IReadOnlyList<BenchMixed> value)
  {
    receivedCount = value.Count;
    receivedChecksum = (value[0] as BenchMixed.Number)?.Value ?? -1;
    receivedChecksum += (value[^1] as BenchMixed.Number)?.Value ?? -1;
  }

  [JS]
  public IReadOnlyList<BenchMixed> MakeMixed(int count)
  {
    var result = new BenchMixed[count];
    for (var i = 0; i < count; i++)
    {
      result[i] = (i % 3) switch
      {
        0 => new BenchMixed.Number(i),
        1 => new BenchMixed.Text("s" + i),
        _ => new BenchMixed.Flag(true),
      };
    }
    return result;
  }

  [JS]
  public void TakeInt(int value)
  {
    receivedCount = 1;
    receivedChecksum = value;
  }

  [JS]
  public void TakeDouble(double value)
  {
    receivedCount = 1;
    receivedChecksum = value;
  }

  [JS]
  public void TakeRect(BenchRect value)
  {
    receivedCount = 2;
    receivedChecksum = value.Width + value.Height;
  }

  // The union take methods report the number of the case that decoded, counted from 1, and a
  // checksum of its payload, so a row that picks the wrong case does not verify.
  [JS]
  public void TakeAmount(BenchAmount value)
  {
    (receivedCount, receivedChecksum) = value switch
    {
      BenchAmount.Whole whole => (1, whole.Value),
      BenchAmount.Fraction fraction => (2, fraction.Value),
      _ => (-1, -1),
    };
  }

  [JS]
  public void TakeShape(BenchShape value)
  {
    (receivedCount, receivedChecksum) = value switch
    {
      BenchShape.Round round => (1, round.Value.Radius),
      BenchShape.Rectangle rectangle => (2, rectangle.Value.Width + rectangle.Value.Height),
      _ => (-1, -1),
    };
  }

  [JS]
  public void TakeLink(BenchLink value)
  {
    (receivedCount, receivedChecksum) = value switch
    {
      BenchLink.Address address => (1, address.Value.OriginalString.Length),
      BenchLink.Text text => (2, text.Value.Length),
      _ => (-1, -1),
    };
  }

  [JS]
  public void TakeItems(BenchItems value)
  {
    (receivedCount, receivedChecksum) = value switch
    {
      BenchItems.Numbers numbers => (1, numbers.Value.Count + numbers.Value[0] + numbers.Value[^1]),
      BenchItems.Named named => (2, named.Value.Name.Length),
      _ => (-1, -1),
    };
  }

  [JS]
  public void TakeAmounts(IReadOnlyList<BenchAmount> value)
  {
    var wholes = 0;
    for (var i = 0; i < value.Count; i++)
    {
      if (value[i] is BenchAmount.Whole)
      {
        wholes++;
      }
    }
    receivedCount = value.Count;
    receivedChecksum = wholes;
  }

  [JS]
  public void TakeArrayBuffer(ArrayBuffer value)
  {
    receivedCount = value.ByteLength;
    receivedChecksum = 0;
  }

  [JS]
  public ArrayBuffer MakeArrayBuffer(int length) => ArrayBuffer.Allocate(length);

  [JS]
  public void TakeUint8Array(Uint8Array value)
  {
    receivedCount = value.Length;
    receivedChecksum = value.ByteOffset;
  }

  [JS]
  public Uint8Array MakeUint8Array(int length) => Uint8Array.Allocate(length);

  [JS]
  public void TakeFloat32Array(Float32Array value)
  {
    receivedCount = value.ByteLength;
    receivedChecksum = value.ByteOffset;
  }

  [JS]
  public void TakeTypedArray(TypedArray value)
  {
    receivedCount = value.ByteLength;
    receivedChecksum = value.ByteOffset;
  }

  [JS]
  public void TakeSamplesOrRecord(BenchSamplesOrRecord value)
  {
    switch (value)
    {
      case BenchSamplesOrRecord.Samples(var samples):
        receivedCount = samples.ByteLength;
        receivedChecksum = samples.ByteOffset;
        break;
      case BenchSamplesOrRecord.Record(var record):
        receivedCount = 4;
        receivedChecksum = record.A + record.D;
        break;
    }
  }

  [JS]
  public void TakeNumbersOrRecord(BenchNumbersOrRecord value)
  {
    switch (value)
    {
      case BenchNumbersOrRecord.Numbers(var numbers):
        receivedCount = numbers.Count;
        receivedChecksum = 0;
        break;
      case BenchNumbersOrRecord.Record(var record):
        receivedCount = 4;
        receivedChecksum = record.A + record.D;
        break;
    }
  }

  private static BenchRecord12 NewRecord12() => new(1, 2, 3, 4, 5, 6, "s1", "s2", "s3", "s4", "s5", "s6");
}
