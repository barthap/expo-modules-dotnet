using System.Text;
using Expo.JSI.Interop;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Interop;

// The native side of the entries for several record fields, with raw calls.
// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
public sealed unsafe class RecordFieldsAbiTests
{
  private const uint Bool = (uint)JavaScriptSlotKind.Bool;
  private const uint Number = (uint)JavaScriptSlotKind.Number;
  private const uint String = (uint)JavaScriptSlotKind.String;
  private const uint Value = (uint)JavaScriptSlotKind.Value;
  private const uint OrUndefined = (uint)JavaScriptSlotKind.AcceptsUndefined;
  private const uint OrNull = (uint)JavaScriptSlotKind.AcceptsNull;

  // An object whose getters write their names to `log`.
  private const string Logging =
      "globalThis.log = []; globalThis.o = (values) => { const object = {}; " +
      "Object.keys(values).forEach((key) => Object.defineProperty(object, key, " +
      "{ get() { log.push(key); return values[key]; } })); return object; }; undefined";

  private static HermesRuntimeFixture Create()
  {
    var fixture = HermesRuntimeFixture.Create();
    fixture.SetBatchEntries(true);
    fixture.Runtime.Execute(_ =>
    {
      fixture.Evaluate(Logging).Dispose();
      return true;
    });
    return fixture;
  }

  private static uint Register(HermesRuntimeFixture fixture, params (string Name, uint Kind)[] fields) =>
      Register(fixture, fields.Select(field => (field.Name, field.Kind, ((double, double)?)null)).ToArray());

  private static uint Register(HermesRuntimeFixture fixture, params (string Name, uint Kind, (double Min, double End)? Range)[] fields)
  {
    var descriptions = new ExpoJsiFieldDescription[fields.Length];
    var ranges = new ExpoJsiNumberRange[fields.Length];
    var names = Encoding.UTF8.GetBytes(string.Concat(fields.Select(field => field.Name)));
    fixed (ExpoJsiNumberRange* rangesPtr = ranges)
    fixed (byte* namesPtr = names)
    {
      var offset = 0;
      for (var index = 0; index < fields.Length; index++)
      {
        var length = Encoding.UTF8.GetByteCount(fields[index].Name);
        descriptions[index] = new ExpoJsiFieldDescription
        {
          Name = namesPtr + offset,
          NameLength = (uint)length,
          Kind = fields[index].Kind,
        };
        if (fields[index].Range is { } range)
        {
          ranges[index] = new ExpoJsiNumberRange { Min = range.Min, End = range.End };
          descriptions[index].Range = rangesPtr + index;
        }
        offset += length;
      }
      return fixture.RegisterSchemaRaw(descriptions);
    }
  }

  private static string Show(HermesRuntimeFixture fixture, ExpoJsiSlot slot)
  {
    switch (slot.Tag)
    {
      case ExpoJsiSlotTag.Bool:
        return $"Bool:{slot.Boolean}";
      case ExpoJsiSlotTag.Number:
        return $"Number:{slot.Number}";
      case ExpoJsiSlotTag.String:
        return $"String:{ExpoJsiApi.DecodeUtf8(slot.Utf8, slot.Length)}";
      case ExpoJsiSlotTag.Value:
        fixture.ReleaseValueRaw(slot.Value);
        return "Value";
      default:
        return slot.Tag.ToString();
    }
  }

  // The slots that one entry filled, and the next field.
  private static string Read(
      HermesRuntimeFixture fixture, string source, uint schema, uint first, int count, int textCapacity = 64)
  {
    using var target = fixture.Evaluate(source);
    return Read(fixture, target, schema, first, count, textCapacity);
  }

  private static string Read(
      HermesRuntimeFixture fixture, JavaScriptValue target, uint schema, uint first, int count, int textCapacity = 64)
  {
    var slots = stackalloc ExpoJsiSlot[count];
    var text = stackalloc byte[textCapacity + 1];
    var status = fixture.ReadObjectFieldsRaw(
        target.Handle, schema, first, new Span<ExpoJsiSlot>(slots, count), new Span<byte>(text, textCapacity),
        out var next, out var error);
    if (status != ExpoJsiFieldsStatus.Ok)
    {
      return $"{status}:{error.Code}:{error.GetMessageAndRelease()}";
    }
    var shown = Enumerable.Range(0, (int)(next - first)).Select(index => Show(fixture, slots[index])).ToArray();
    return $"{string.Join(',', shown)};{next}";
  }

  private static string Log(HermesRuntimeFixture fixture)
  {
    using var log = fixture.Evaluate("log.splice(0).join(',')");
    return log.AsString();
  }

  private static T Run<T>(HermesRuntimeFixture fixture, Func<T> body) => fixture.Runtime.Execute(_ => body());

  // The stop rule. Each value that is not of the kind of its field ends the entry, so the next getter
  // has not run when managed code gets the value.
  [Theory]
  [InlineData("{ a: 1, b: 'x', c: true }", "Number:1,String:x,Bool:1;3", "a,b,c")]
  [InlineData("{ a: 'x', b: 'x', c: true }", "Value;1", "a")]
  [InlineData("{ a: null, b: 'x', c: true }", "Value;1", "a")]
  [InlineData("{ a: undefined, b: 'x', c: true }", "Value;1", "a")]
  [InlineData("{ a: 1, b: 2, c: true }", "Number:1,Value;2", "a,b")]
  [InlineData("{ a: 1, b: {}, c: true }", "Number:1,Value;2", "a,b")]
  [InlineData("{ a: 1, b: 'x', c: 0 }", "Number:1,String:x,Value;3", "a,b,c")]
  public void AReadStopsAfterAValueOfAnotherKind(string values, string expected, string getters)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number), ("b", String), ("c", Bool));
      Assert.Equal(expected, Read(fixture, $"o({values})", schema, 0, 3));
      Assert.Equal(getters, Log(fixture));
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The next call continues with the field that was not read.
  [Fact]
  public void AReadContinuesAtTheNextField()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number), ("b", Value), ("c", Bool));
      Assert.Equal("Number:1,Value;2", Read(fixture, "globalThis.r = o({ a: 1, b: {}, c: false })", schema, 0, 3));
      Assert.Equal("Bool:0;3", Read(fixture, "r", schema, 2, 1));
      Assert.Equal("a,b,c", Log(fixture));
      return true;
    });
  }

  // Undefined and null cross without a handle only for a field that accepts them, for each kind.
  [Theory]
  [InlineData(Number, "Value;1", "Value;1")]
  [InlineData(Number | OrUndefined, "Undefined,Number:1;2", "Value;1")]
  [InlineData(Number | OrNull, "Value;1", "Null,Number:1;2")]
  [InlineData(String | OrUndefined | OrNull, "Undefined,Number:1;2", "Null,Number:1;2")]
  [InlineData(Value | OrUndefined, "Undefined,Number:1;2", "Value;1")]
  [InlineData(Value | OrUndefined | OrNull, "Undefined,Number:1;2", "Null,Number:1;2")]
  public void TheFlagsDecideForUndefinedAndNull(uint kind, string undefined, string nullValue)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", kind), ("b", Number));
      Assert.Equal(undefined, Read(fixture, "({ a: undefined, b: 1 })", schema, 0, 2));
      Assert.Equal(undefined, Read(fixture, "({ b: 1 })", schema, 0, 2));
      Assert.Equal(nullValue, Read(fixture, "({ a: null, b: 1 })", schema, 0, 2));
      return true;
    });
  }

  // The bridge compares the integer part, so managed code never gets a plain number that it rejects.
  [Theory]
  [InlineData("0", true)]
  [InlineData("-0.9", true)]
  [InlineData("255.9", true)]
  [InlineData("-1", false)]
  [InlineData("256", false)]
  [InlineData("NaN", false)]
  [InlineData("Infinity", false)]
  [InlineData("-Infinity", false)]
  public void ANumberOutsideOfTheRangeEndsTheRead(string number, bool plain)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number, (0, 256)), ("b", Number, null));
      var result = Read(fixture, $"o({{ a: {number}, b: 1 }})", schema, 0, 2);
      Assert.Equal(plain, result.EndsWith(",Number:1;2", StringComparison.Ordinal));
      Assert.Equal(plain, result != "Value;1");
      Assert.Equal(plain ? "a,b" : "a", Log(fixture));
      return true;
    });
  }

  // All strings of an entry share the memory. A string that does not fit ends the read as a handle, so
  // no text is cut.
  [Theory]
  [InlineData("'aaaa'", "'bbbb'", "String:aaaa,String:bbbb;2")]
  [InlineData("'aaaa'", "'bbbbb'", "String:aaaa,Value;2")]
  [InlineData("'aaaaaaaaa'", "'b'", "Value;1")]
  [InlineData("'aaaaaaaa'", "''", "String:aaaaaaaa,String:;2")]
  [InlineData("'\\u00e9\\u00e9\\u00e9'", "'bb'", "String:\u00e9\u00e9\u00e9,String:bb;2")]
  [InlineData("'\\u00e9\\u00e9\\u00e9'", "'bbb'", "String:\u00e9\u00e9\u00e9,Value;2")]
  [InlineData("'\\u00e9\\u00e9\\u00e9\\u00e9\\u00e9'", "'b'", "Value;1")]
  [InlineData("'\\ud83d\\ude00\\ud83d\\ude00'", "''", "String:\ud83d\ude00\ud83d\ude00,String:;2")]
  public void StringsShareTheMemoryOfTheCaller(string first, string second, string expected)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", String), ("b", String));
      Assert.Equal(expected, Read(fixture, $"({{ a: {first}, b: {second} }})", schema, 0, 2, textCapacity: 8));
      return true;
    });
  }

  [Fact]
  public void WithoutMemoryOnlyTheEmptyStringIsPlain()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", String), ("b", String));
      Assert.Equal("String:,Value;2", Read(fixture, "({ a: '', b: 'b' })", schema, 0, 2, textCapacity: 0));
      return true;
    });
  }

  // A thrown value of a getter has the code of a JavaScript exception, and no slot keeps a handle.
  [Fact]
  public void AThrowingGetterFailsTheRead()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number), ("b", Number));
      Assert.Equal(
          $"Failed:{ExpoJsiErrorCodes.JavaScriptException}:boom",
          Read(fixture, "({ a: 1, get b() { throw new Error('boom'); } })", schema, 0, 2));
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The entry does nothing for these values, and the caller reads each property.
  [Theory]
  [InlineData("1")]
  [InlineData("null")]
  [InlineData("'text'")]
  [InlineData("(() => {})")]
  [InlineData("new ArrayBuffer(1)")]
  public void AReadIsUnavailableForAValueThatIsNotAPlainObject(string source)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number));
      Assert.Equal("Unavailable:0:", Read(fixture, source, schema, 0, 1));
      return true;
    });
  }

  // Without a callback of this runtime on the stack, an entry must not touch the engine.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void TheEntriesAreUnavailableOutsideOfACallback(bool inOtherRuntime)
  {
    using var fixture = Create();
    using var other = Create();
    var (schema, target) = Run(fixture, () =>
        (Register(fixture, ("a", Number)), fixture.Evaluate("({ a: 1 })")));

    void Use()
    {
      Span<ExpoJsiSlot> slots = stackalloc ExpoJsiSlot[1];
      Assert.Equal(
          ExpoJsiFieldsStatus.Unavailable,
          fixture.ReadObjectFieldsRaw(target.Handle, schema, 0, slots, default, out var next, out _));
      Assert.Equal(0u, next);
      nint created = 0;
      Assert.Equal(
          ExpoJsiFieldsStatus.Unavailable,
          fixture.WriteObjectFieldsRaw(ref created, schema, 0, slots, out next, out _));
      Assert.Equal((0, 0u), (created, next));
    }

    if (inOtherRuntime)
    {
      Run(other, () =>
      {
        Use();
        return true;
      });
    }
    else
    {
      Use();
    }
    Assert.Equal(0u, fixture.Counters.PropertyNamesCreated);
    Run(fixture, () =>
    {
      target.Dispose();
      return true;
    });
  }

  [Fact]
  public void TheEntriesAreUnavailableAfterTheEndOfTheRuntime()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number));
      using var target = fixture.Evaluate("({ a: 1 })");
      fixture.PrepareRuntimeForInvalidation();
      Span<ExpoJsiSlot> slots = stackalloc ExpoJsiSlot[1];
      nint created = 0;
      Assert.Equal(
          ExpoJsiFieldsStatus.Unavailable,
          fixture.ReadObjectFieldsRaw(target.Handle, schema, 0, slots, default, out _, out _));
      Assert.Equal(
          ExpoJsiFieldsStatus.Unavailable,
          fixture.WriteObjectFieldsRaw(ref created, schema, 0, slots, out _, out _));
      return true;
    });
  }

  [Fact]
  public void InvalidSchemasAreRejected()
  {
    using var fixture = Create();
    foreach (var kind in new[] { 0u, 1u, 6u, 0x100u | Number, uint.MaxValue })
    {
      Assert.Equal(0u, Register(fixture, ("a", kind)));
    }
    Assert.Equal(0u, Register(fixture, ("a", String, (0, 1))));
    Assert.Equal(0u, Register(fixture, ("a", Value, (0, 1))));

    ReadOnlySpan<byte> invalid = [0xff];
    fixed (byte* name = invalid)
    {
      Assert.Equal(0u, fixture.RegisterSchemaRaw([new ExpoJsiFieldDescription { Name = name, NameLength = 1, Kind = Number }]));
      Assert.Equal(0u, fixture.RegisterSchemaRaw([new ExpoJsiFieldDescription { Name = null, NameLength = 1, Kind = Number }]));
      Assert.Equal(0u, fixture.RegisterSchemaRaw([new ExpoJsiFieldDescription { Name = name, NameLength = uint.MaxValue, Kind = Number }]));
    }

    // Equal schemas have their own ids.
    var first = Register(fixture, ("a", Number));
    var second = Register(fixture, ("a", Number));
    Assert.NotEqual(0u, first);
    Assert.NotEqual(0u, second);
    Assert.NotEqual(first, second);
  }

  // A wrong id, range or slot is an error before a property is read or set.
  [Fact]
  public void InvalidCallsAreErrors()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("x", Number), ("y", Number));
      Assert.Equal("Failed:52:Record schema is unknown.", Read(fixture, "({})", 0, 0, 2));
      Assert.Equal("Failed:52:Record schema is unknown.", Read(fixture, "({})", uint.MaxValue, 0, 2));
      foreach (var (first, count) in new[] { (0u, 1), (0u, 3), (1u, 2), (2u, 1), (3u, 1), (uint.MaxValue, 3) })
      {
        Assert.Equal("Failed:199:Record field range is invalid.", Read(fixture, "o({ x: 1, y: 1 })", schema, first, count));
      }
      Assert.Equal(string.Empty, Log(fixture));

      Assert.Equal("Failed:25", Write(fixture, 0, 0, new ExpoJsiSlot[2]));
      foreach (var (first, count) in new[] { (0u, 3), (1u, 2), (2u, 1), (uint.MaxValue, 3) })
      {
        Assert.Equal("Failed:199", Write(fixture, schema, first, new ExpoJsiSlot[count]));
      }
      var one = (byte)'a';
      foreach (var bad in new[]
      {
        new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Value },
        new ExpoJsiSlot { Tag = (ExpoJsiSlotTag)6 },
        new ExpoJsiSlot { Tag = (ExpoJsiSlotTag)uint.MaxValue },
        new ExpoJsiSlot { Tag = ExpoJsiSlotTag.String, Length = 1 },
        new ExpoJsiSlot { Tag = ExpoJsiSlotTag.String, Length = int.MaxValue + 1u, Utf8 = &one },
      })
      {
        Assert.Equal("Failed:200", Write(fixture, schema, 0, [default, bad]));
      }
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  private static string Write(HermesRuntimeFixture fixture, uint schema, uint first, ExpoJsiSlot[] slots, nint target = 0)
  {
    var given = target;
    var status = fixture.WriteObjectFieldsRaw(ref target, schema, first, slots, out var next, out var error);
    if (status != ExpoJsiFieldsStatus.Ok)
    {
      // A failed entry gives no new object.
      Assert.Equal(given, target);
      var code = error.Code;
      error.GetMessageAndRelease();
      return $"{status}:{code}";
    }
    if (given == 0)
    {
      Assert.NotEqual(0, target);
      fixture.Runtime.Execute(runtime =>
      {
        using var created = JavaScriptValue.FromOwnedHandle(runtime.Context, target);
        using var createdObject = created.AsObject();
        using var global = runtime.Global();
        global.SetProperty("written", created);
        return true;
      });
    }
    return $"Ok:{next}";
  }

  // One entry creates the object and sets its properties in the order of the schema. A later entry
  // continues with the same object. The kind of the field does not matter.
  [Fact]
  public void AWriteSetsThePropertiesInTheirOrder()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("d", Number), ("b", Number), ("c", Number), ("a", Number));
      ReadOnlySpan<byte> text = "t\u00e9xt"u8;
      fixed (byte* utf8 = text)
      {
        Assert.Equal("Ok:3", Write(fixture, schema, 0,
        [
          new ExpoJsiSlot { Tag = ExpoJsiSlotTag.String, Length = (uint)text.Length, Utf8 = utf8 },
          new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Bool, Boolean = 1 },
          new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Null },
        ]));
      }
      using var written = fixture.Evaluate("written");
      using var value = fixture.Evaluate("[7]");
      Assert.Equal("Ok:4", Write(
          fixture, schema, 3, [new ExpoJsiSlot { Tag = ExpoJsiSlotTag.Value, Value = value.Handle }], written.Handle));
      using var json = fixture.Evaluate("JSON.stringify(written)");
      Assert.Equal("{\"d\":\"t\u00e9xt\",\"b\":true,\"c\":null,\"a\":[7]}", json.AsString());
      return true;
    });
  }

  // The id is one for the process. Each runtime makes its own names at the first use, and the end of
  // one runtime does not change the other one.
  // @ref docs/specs/ownership-and-scoped-refs.md "Property Names Belong To Their Runtime"
  [Fact]
  public void EachRuntimeHasItsOwnNames()
  {
    using var first = Create();
    using var second = Create();
    var schema = Register(first, ("a", Number), ("b", Number));
    void Use(HermesRuntimeFixture fixture)
    {
      Run(fixture, () =>
      {
        for (var count = 0; count < 3; count++)
        {
          Assert.Equal("Number:1,Number:2;2", Read(fixture, "({ a: 1, b: 2 })", schema, 0, 2));
        }
        return true;
      });
      Assert.Equal(2u, fixture.Counters.PropertyNamesCreated);
    }

    Use(first);
    Use(second);
    Assert.Equal(1u, first.Counters.LongLivedObjectsRemaining);

    first.PrepareRuntimeForInvalidation();
    Assert.Equal(1u, first.Counters.PropertyNameTablesReleased);
    Assert.Equal(0u, first.Counters.PropertyNameTablesAbandoned);
    Assert.Equal(2u, first.Counters.PropertyNamesDestroyed);
    Assert.Equal(0u, first.Counters.LongLivedObjectsRemaining);
    Use(second);

    using var reloaded = Create();
    Use(reloaded);
  }

  // React Native ends the connector first. Nothing may enter the engine after it, so the names are
  // abandoned.
  [Fact]
  public void AnEndedReactNativeRuntimeAbandonsItsNames()
  {
    using var fixture = HermesRuntimeFixture.CreateReactNative();
    fixture.SetBatchEntries(true);
    // Evaluate() needs the JavaScript thread, which Execute() holds in a React Native runtime.
    using (var target = fixture.Evaluate("({ a: 1 })"))
    {
      Run(fixture, () =>
      {
        Assert.Equal("Number:1;1", Read(fixture, target, Register(fixture, ("a", Number)), 0, 1));
        return true;
      });
    }
    fixture.EndReactNativeRuntime();
    var ended = fixture.Counters;
    Assert.Equal((1u, 0u), (ended.PropertyNamesCreated, ended.PropertyNamesDestroyed));
    Assert.Equal((0u, 1u), (ended.PropertyNameTablesReleased, ended.PropertyNameTablesAbandoned));
    Assert.Equal(0u, ended.LongLivedObjectsRemaining);
  }

  // The destructor of a name enters its runtime. So abandoned names stay in memory, also after the
  // runtime and the state of the bridge are destroyed. Released names are gone, which proves that the
  // check can see it.
  [Fact]
  public void AbandonedNamesOutliveTheRuntimeAndItsState()
  {
    Assert.True(NativeTestHost.PropertyNamesOutliveState(reactNative: true));
    Assert.False(NativeTestHost.PropertyNamesOutliveState(reactNative: false));
  }

  // The engine still uses the name of the property when its getter ends the runtime. The names live
  // until the end of the entry. After the end, a value is not plain, so its check in managed code fails.
  [Theory]
  [InlineData(false, false)]
  [InlineData(false, true)]
  [InlineData(true, false)]
  [InlineData(true, true)]
  public void AGetterCanEndTheRuntimeDuringARead(bool reactNative, bool usedBefore)
  {
    using var fixture = reactNative ? HermesRuntimeFixture.CreateReactNative() : HermesRuntimeFixture.Create();
    fixture.SetBatchEntries(true);
    uint destroyedInGetter = uint.MaxValue;
    using var before = fixture.Evaluate("({ a: 1, b: 2 })");
    using var ending = fixture.Evaluate(
        "({ get a() { try { end(); } catch {} return 1; }, get b() { throw new Error('read'); } })");
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number), ("b", Number));
      if (usedBefore)
      {
        Assert.Equal("Number:1,Number:2;2", Read(fixture, before, schema, 0, 2));
      }
      using var end = fixture.Runtime.CreateHostFunction("end", 0, (runtime, _, _, _) =>
      {
        if (reactNative)
        {
          fixture.InvalidateRuntime();
        }
        fixture.PrepareRuntimeForInvalidation();
        destroyedInGetter = fixture.Counters.PropertyNamesDestroyed;
        return runtime.CreateUndefined();
      }, new object());
      using var global = fixture.Runtime.Global();
      using (var endValue = end.AsValue())
      {
        global.SetProperty("end", endValue);
      }
      Assert.Equal("Value;1", Read(fixture, ending, schema, 0, 2));
      return true;
    });
    Assert.Equal(0u, destroyedInGetter);
    var ended = fixture.Counters;
    Assert.Equal(2u, ended.PropertyNamesCreated);
    Assert.Equal(reactNative ? 0u : 2u, ended.PropertyNamesDestroyed);
    Assert.Equal(reactNative ? 1u : 0u, ended.PropertyNameTablesAbandoned);
    Assert.Equal(0u, ended.LongLivedObjectsRemaining);
    Assert.Equal(0u, ended.OwnedValuesTracked);
  }

  // A getter can use many other schemas, so the table grows while an outer read uses its row.
  [Fact]
  public void TheTableCanGrowDuringARead()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      var schema = Register(fixture, ("a", Number), ("b", Number));
      using var grow = fixture.Runtime.CreateHostFunction("grow", 0, (runtime, _, _, _) =>
      {
        for (var count = 0; count < 200; count++)
        {
          Assert.Equal("Number:1,Number:2;2", Read(
              fixture, "({ a: 1, b: 2 })", Register(fixture, ("a", Number), ("b", Number)), 0, 2));
        }
        return runtime.CreateUndefined();
      }, new object());
      using var global = fixture.Runtime.Global();
      using (var growValue = grow.AsValue())
      {
        global.SetProperty("grow", growValue);
      }
      Assert.Equal("Number:3,Number:4;2", Read(
          fixture, "({ get a() { grow(); return 3; }, b: 4 })", schema, 0, 2));
      return true;
    });
    Assert.Equal(402u, fixture.Counters.PropertyNamesCreated);
  }
}
