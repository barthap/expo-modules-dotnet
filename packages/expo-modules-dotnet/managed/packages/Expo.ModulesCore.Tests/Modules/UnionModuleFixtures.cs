using System.Globalization;
using Expo.JSI;
using Expo.ModulesCore.Tests.ExternalTypes;

namespace Expo.ModulesCore.Tests.Modules;

[Union]
public abstract record NonceInput
{
  public sealed record Base64(string Value) : NonceInput;
  public sealed record Bytes(byte[] Value) : NonceInput;
  public sealed record Length(int Value) : NonceInput;
}

// The integer case comes first, so it takes only whole numbers that int holds.
[Union]
public abstract record WholeOrFraction
{
  public sealed record Whole(int Value) : WholeOrFraction;
  public sealed record Fraction(double Value) : WholeOrFraction;
}

// The int case is the last number case, so it decodes like NumberCodec<int>.
[Union]
public abstract record TextOrCount
{
  public sealed record Text(string Value) : TextOrCount;
  public sealed record Count(int Value) : TextOrCount;
}

[Union]
public abstract record AddressOrText
{
  public sealed record Address(Uri Value) : AddressOrText;
  public sealed record Text(string Value) : AddressOrText;
}

public sealed record UnionCircle(double X, double Y, double Radius);

public sealed record UnionPoint(double X, double Y);

[Union]
public abstract record UnionShape
{
  public sealed record Round(UnionCircle Value) : UnionShape;
  public sealed record Dot(UnionPoint Value) : UnionShape;
}

public sealed record UnionEntry(string Name);

[Union]
public abstract record ItemsOrNamed
{
  public sealed record Items(IReadOnlyList<int> Value) : ItemsOrNamed;
  public sealed record Named(UnionEntry Value) : ItemsOrNamed;
}

[Union]
public abstract record InnerChoice
{
  public sealed record Text(string Value) : InnerChoice;
  public sealed record Count(int Value) : InnerChoice;
}

[Union]
public abstract record OuterChoice
{
  public sealed record Flag(bool Value) : OuterChoice;
  public sealed record Nested(InnerChoice Value) : OuterChoice;
}

// Two members share the value 1, so a test that lists the declared values lists it once.
[JSEnum(EnumRepresentation.Number)]
public enum UnionLevel
{
  Low = 1,
  Lowest = 1,
  High = 2,
}

public sealed record UnionNote(string Title, string? Detail, int Count = 3);

// The dictionary case comes first and takes every object, an array included.
[Union]
public abstract record MapOrItems
{
  public sealed record Map(Dictionary<string, int> Value) : MapOrItems;
  public sealed record Items(IReadOnlyList<int> Value) : MapOrItems;
}

[Union]
public abstract record LevelOrNumber
{
  public sealed record Level(UnionLevel Value) : LevelOrNumber;
  public sealed record Number(double Value) : LevelOrNumber;
}

// Four cases that decode a string, each by its own parse, then the plain string case.
[Union]
public abstract record MomentOrText
{
  public sealed record Id(Guid Value) : MomentOrText;
  public sealed record Length(TimeSpan Value) : MomentOrText;
  public sealed record Moment(DateTimeOffset Value) : MomentOrText;
  public sealed record Text(string Value) : MomentOrText;
}

[Union]
public abstract record PartOrNamed
{
  public sealed record Pair((double, double) Value) : PartOrNamed;
  public sealed record Bytes(Uint8Array Value) : PartOrNamed;
  public sealed record Frame(DataView Value) : PartOrNamed;
  public sealed record Note(UnionNote Value) : PartOrNamed;
  public sealed record Named(UnionEntry Value) : PartOrNamed;
}

[Union]
public abstract record InnerPlace
{
  public sealed record Address(Uri Value) : InnerPlace;
  public sealed record Dot(UnionPoint Value) : InnerPlace;
}

// The nested union is tested by its own cases, so a string passes only when the Uri case takes it.
[Union]
public abstract record PlaceOrText
{
  public sealed record Place(InnerPlace Value) : PlaceOrText;
  public sealed record Text(string Value) : PlaceOrText;
  public sealed record Named(UnionEntry Value) : PlaceOrText;
}

// The number enum is the last number case of Inner, so the enum codec rounds a fraction. A test from
// outside that refused a fraction would change the winning case.
[Union]
public abstract record InnerLevel
{
  public sealed record Text(string Value) : InnerLevel;
  public sealed record Level(UnionLevel Value) : InnerLevel;
}

[Union]
public abstract record NestedLevelOrNumber
{
  public sealed record In(InnerLevel Value) : NestedLevelOrNumber;
  public sealed record Num(double Value) : NestedLevelOrNumber;
}

[Union]
public abstract record ShapeOrNamed
{
  public sealed record In(UnionShape Value) : ShapeOrNamed;
  public sealed record Named(UnionEntry Value) : ShapeOrNamed;
}

// Two members of UnionHuge and UnionWide sit at the edges of their types, so the test of each
// converts the values without a narrowing to int.
[JSEnum(EnumRepresentation.Number)]
public enum UnionHuge : long
{
  Min = long.MinValue,
  One = 1,
}

[JSEnum(EnumRepresentation.Number)]
public enum UnionWide : ulong
{
  Zero = 0,
  Max = ulong.MaxValue,
}

[Union]
public abstract record HugeOrNumber
{
  public sealed record Huge(UnionHuge Value) : HugeOrNumber;
  public sealed record Number(double Value) : HugeOrNumber;
}

[Union]
public abstract record WideOrNumber
{
  public sealed record Wide(UnionWide Value) : WideOrNumber;
  public sealed record Number(double Value) : WideOrNumber;
}

// The Y element is nullable, so the codec accepts a value with no y.
[Union]
public abstract record PairOrNamed
{
  public sealed record Pair((int X, int? Y) Value) : PairOrNamed;
  public sealed record Named(UnionEntry Value) : PairOrNamed;
}

public sealed record UnionSourceOptions(string Path);

[Union]
public abstract record UnionSource
{
  public sealed record Text(string Value) : UnionSource;
  public sealed record Options(UnionSourceOptions Value) : UnionSource;
}

[Union]
public abstract record ItemsOrFlag
{
  public sealed record Items(IReadOnlyList<int> Value) : ItemsOrFlag;
  public sealed record Flag(bool Value) : ItemsOrFlag;
}

[Union]
public abstract record AnyObject
{
  public sealed record Bag(Dictionary<string, JavaScriptValue> Value) : AnyObject;
  public sealed record Text(string Value) : AnyObject;
}

[Union]
public abstract record ExternalChoice
{
  public sealed record Foo(ExternalRecord Bar) : ExternalChoice;
  public sealed record Text(string Value) : ExternalChoice;
}

public sealed record UnionPair(ArrayBuffer Data, int Count);

// The Packed attempt can decode a buffer and then fail on its count, so the Raw case that follows
// proves that a failed attempt releases what it decoded.
[Union]
public abstract record RawFallback
{
  public sealed record Packed(UnionPair Value) : RawFallback;
  public sealed record Raw(JavaScriptValue Value) : RawFallback;
}

public sealed record FallbackHolder(RawFallback Value, int Tag);

[Union]
public abstract record StrictBuffer
{
  // Construction throws after the payload decoded, so the codec must release the lease itself.
  public sealed record Buffer(ArrayBuffer Value) : StrictBuffer
  {
    public ArrayBuffer Value { get; } = Value.ByteLength != 3 ? Value : throw new ArgumentException("rejected length");
  }

  public sealed record Raw(JavaScriptValue Value) : StrictBuffer;
}

[ExpoModule("UnionScenarios")]
public sealed partial class UnionScenariosModule
{
  public static int Calls;

  [JS]
  public string DescribeNonce(NonceInput value)
  {
    Calls++;
    return value switch
    {
      NonceInput.Base64(var text) => $"base64:{text}",
      NonceInput.Bytes(var bytes) => $"bytes:{string.Join(",", bytes)}",
      NonceInput.Length(var length) => $"length:{length}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public NonceInput MakeBase64() => new NonceInput.Base64("a");

  [JS]
  public NonceInput MakeBytes() => new NonceInput.Bytes(new byte[] { 1, 2 });

  [JS]
  public NonceInput MakeLength() => new NonceInput.Length(3);

  [JS]
  public NonceInput MakeNullNonce() => null!;

  [JS]
  public string DescribeNumber(WholeOrFraction value)
  {
    Calls++;
    return value switch
    {
      WholeOrFraction.Whole(var whole) => $"whole:{whole}",
      WholeOrFraction.Fraction(var fraction) => $"fraction:{fraction.ToString(CultureInfo.InvariantCulture)}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeLone(TextOrCount value)
  {
    Calls++;
    return value switch
    {
      TextOrCount.Text(var text) => $"text:{text}",
      TextOrCount.Count(var count) => $"count:{count}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeAddress(AddressOrText value)
  {
    Calls++;
    return value switch
    {
      AddressOrText.Address(var address) => $"address:{address.AbsoluteUri}",
      AddressOrText.Text(var text) => $"text:{text}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeShape(UnionShape value)
  {
    Calls++;
    return value switch
    {
      UnionShape.Round(var circle) => $"round:{circle.Radius.ToString(CultureInfo.InvariantCulture)}",
      UnionShape.Dot(var point) =>
          $"dot:{point.X.ToString(CultureInfo.InvariantCulture)},{point.Y.ToString(CultureInfo.InvariantCulture)}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeItems(ItemsOrNamed value)
  {
    Calls++;
    return value switch
    {
      ItemsOrNamed.Items(var items) => $"items:{string.Join(",", items)}",
      ItemsOrNamed.Named(var entry) => $"named:{entry.Name}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeMap(MapOrItems value) => value switch
  {
    MapOrItems.Map => "map",
    MapOrItems.Items => "items",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeLevel(LevelOrNumber value) => value switch
  {
    LevelOrNumber.Level => "level",
    LevelOrNumber.Number => "number",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeMoment(MomentOrText value) => value switch
  {
    MomentOrText.Id => "id",
    MomentOrText.Length => "length",
    MomentOrText.Moment => "moment",
    MomentOrText.Text => "text",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribePart(PartOrNamed value) => value switch
  {
    PartOrNamed.Pair => "pair",
    PartOrNamed.Bytes => "bytes",
    PartOrNamed.Frame => "frame",
    PartOrNamed.Note(var note) => $"note:{note.Title}:{note.Detail ?? "null"}:{note.Count}",
    PartOrNamed.Named => "named",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribePlace(PlaceOrText value) => value switch
  {
    PlaceOrText.Place => "place",
    PlaceOrText.Text => "text",
    PlaceOrText.Named => "named",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeNestedLevel(NestedLevelOrNumber value) => value switch
  {
    NestedLevelOrNumber.In(InnerLevel.Text(var text)) => $"in:text:{text}",
    NestedLevelOrNumber.In(InnerLevel.Level(var level)) => $"in:level:{level}",
    NestedLevelOrNumber.Num(var number) => $"num:{number.ToString(CultureInfo.InvariantCulture)}",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeNestedShape(ShapeOrNamed value) => value switch
  {
    ShapeOrNamed.In(UnionShape.Round) => "in:round",
    ShapeOrNamed.In(UnionShape.Dot(var point)) =>
        $"in:dot:{point.X.ToString(CultureInfo.InvariantCulture)},{point.Y.ToString(CultureInfo.InvariantCulture)}",
    ShapeOrNamed.Named(var entry) => $"named:{entry.Name}",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeHuge(HugeOrNumber value) => value switch
  {
    HugeOrNumber.Huge(var huge) => $"huge:{huge}",
    HugeOrNumber.Number => "number",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeWide(WideOrNumber value) => value switch
  {
    WideOrNumber.Wide(var wide) => $"wide:{wide}",
    WideOrNumber.Number => "number",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribePair(PairOrNamed value) => value switch
  {
    PairOrNamed.Pair(var pair) => $"pair:{pair.X},{(pair.Y is { } y ? y.ToString(CultureInfo.InvariantCulture) : "null")}",
    PairOrNamed.Named => "named",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };

  [JS]
  public string DescribeNested(OuterChoice value)
  {
    Calls++;
    return value switch
    {
      OuterChoice.Flag(var flag) => $"flag:{(flag ? "true" : "false")}",
      OuterChoice.Nested(InnerChoice.Text(var text)) => $"text:{text}",
      OuterChoice.Nested(InnerChoice.Count(var count)) => $"count:{count}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeSource(UnionSource value)
  {
    Calls++;
    return value switch
    {
      UnionSource.Text(var text) => $"text:{text}",
      UnionSource.Options(var options) => $"options:{options.Path}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeOptionalSource(UnionSource? value) => value is null ? "null" : DescribeSource(value);

  [JS]
  public UnionSource? MaybeSource() => null;

  [JS]
  public string DescribeFlags(ItemsOrFlag value)
  {
    Calls++;
    return value switch
    {
      ItemsOrFlag.Items(var items) => $"items:{string.Join(",", items)}",
      ItemsOrFlag.Flag(var flag) => $"flag:{(flag ? "true" : "false")}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeObject(AnyObject value)
  {
    Calls++;
    return value switch
    {
      AnyObject.Bag(var bag) => $"bag:{bag.Count}",
      AnyObject.Text(var text) => $"text:{text}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public string DescribeExternal(ExternalChoice value)
  {
    Calls++;
    return value switch
    {
      ExternalChoice.Foo(var foo) => $"foo:{foo.Name}:{foo.Count}",
      ExternalChoice.Text(var text) => $"text:{text}",
      _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
  }

  [JS]
  public ExternalChoice MakeExternal() => new ExternalChoice.Foo(new ExternalRecord("a", 2));

  // The Raw payload that the last call saw, not retained, so a test can check that glue disposed it.
  public static JavaScriptValue? LastRaw;

  private static string DescribeFallback(RawFallback value)
  {
    switch (value)
    {
      case RawFallback.Packed(var pair):
        return $"packed:{pair.Count}";
      case RawFallback.Raw(var raw):
        LastRaw = raw;
        return raw.IsObject ? "raw:object" : "raw:other";
      default:
        throw new ArgumentOutOfRangeException(nameof(value));
    }
  }

  [JS]
  public string Fallback(RawFallback value) => DescribeFallback(value);

  [JS]
  public async Task<string> FallbackLater(RawFallback value)
  {
    var description = DescribeFallback(value);
    await Task.Yield();
    return description;
  }

  [JS]
  public string FallbackField(FallbackHolder holder) => $"{DescribeFallback(holder.Value)}:{holder.Tag}";

  [JS]
  public string FallbackAll(IReadOnlyList<RawFallback> values) => string.Join("|", values.Select(DescribeFallback));

  [JS]
  public string FallbackOptional(RawFallback? value) => value is null ? "null" : DescribeFallback(value);

  // The decoded callback result belongs to the author, who disposes what the case holds.
  [JS]
  public string TakeFallback(JavaScriptCallback<RawFallback> callback)
  {
    var value = callback.Invoke();
    try
    {
      return DescribeFallback(value);
    }
    finally
    {
      switch (value)
      {
        case RawFallback.Raw(var raw):
          raw.Dispose();
          break;
        case RawFallback.Packed(var pair):
          pair.Data.Dispose();
          break;
      }
    }
  }

  [Event]
  public partial Func<RawFallback, Task> OnFallback { get; }

  // The event payload stays with the author, who still owns the parameter after the emit.
  [JS]
  public string EmitPacked(ArrayBuffer data)
  {
    OnFallback(new RawFallback.Packed(new UnionPair(data, 1))).GetAwaiter().GetResult();
    return data.ByteLength.ToString(CultureInfo.InvariantCulture);
  }

  [JS]
  public string DescribeStrict(StrictBuffer value) => value switch
  {
    StrictBuffer.Buffer(var buffer) => $"buffer:{buffer.ByteLength}",
    StrictBuffer.Raw => "raw",
    _ => throw new ArgumentOutOfRangeException(nameof(value)),
  };
}
