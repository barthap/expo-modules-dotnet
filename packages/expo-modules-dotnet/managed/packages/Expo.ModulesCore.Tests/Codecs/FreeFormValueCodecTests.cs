using System.Globalization;
using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// Free-form decode produces only bool, double, string, List<object?>, Dictionary<string, object?>
// and null, rejects every value with no free-form form, and names the path to it. Encode takes a
// closed set of type patterns. Neither holds a JSI handle afterwards.
public sealed class FreeFormValueCodecTests
{
  private const string FunctionOrSymbol =
      "Cannot convert a JavaScript function or symbol to a free-form value. Remove it, or declare the type as JavaScriptValue.";
  private const string BigIntValue =
      "Cannot convert a JavaScript bigint to a free-form value. Pass a number or a string, or declare the type as JavaScriptValue.";
  private const string BinaryValue =
      "Cannot convert a typed array, ArrayBuffer or DataView to a free-form value. Convert it to an array first, or declare the type as ArrayBuffer, Uint8Array or JavaScriptValue.";
  private const string ReadFailed =
      "Cannot read a JavaScript value as a free-form value, because JavaScript threw an error.";
  private const string TooDeep =
      "Cannot convert a value nested more than 64 levels deep, most likely because it contains itself. Remove the cycle, or declare the type as JavaScriptValue.";
  private const string NullAtRoot =
      "Cannot convert null or undefined to a free-form value that is not nullable. Declare the type as object? to accept it.";

  private static string NotPlain(string tag) =>
      $"Cannot convert a JavaScript {tag} to a free-form value, because it is not a plain object. Convert it first (a Date with toISOString(), a Map with Object.fromEntries, a Set with Array.from), or declare the type as JavaScriptValue.";

  [Theory]
  [InlineData("true", "b:true")]
  [InlineData("1.5", "d:1.5")]
  [InlineData("7", "d:7")]
  [InlineData("'x'", "s:x")]
  [InlineData("null", "null")]
  [InlineData("undefined", "null")]
  [InlineData("[1, 'a', null, [true]]", "[d:1,s:a,null,[b:true]]")]
  [InlineData("({ a: 1, b: { c: [null] } })", "{a=d:1,b={c=[null]}}")]
  [InlineData("[1, , 3]", "[d:1,null,d:3]")]
  public void EveryAcceptedShapeDecodesToPlainManagedValues(string source, string expected)
  {
    Assert.Equal(expected, Show(DecodeNullable(source)));
  }

  [Fact]
  public void ADictionaryUsesOrdinalKeysAndAListIsAList()
  {
    var dictionary = Assert.IsType<Dictionary<string, object?>>(DecodeNullable("({ a: [1] })"));
    Assert.Same(StringComparer.Ordinal, dictionary.Comparer);
    Assert.IsType<List<object?>>(dictionary["a"]);
  }

  [Theory]
  [InlineData("({ a: undefined, b: null, c: [undefined] })", "{b=null,c=[null]}")]
  [InlineData("(() => { const o = Object.create({ inherited: 1 }); o.own = 2; o[Symbol('s')] = 3; Object.defineProperty(o, 'hidden', { value: 4, enumerable: false }); return o; })()", "{own=d:2}")]
  [InlineData("Object.assign(Object.create(null), { a: 1 })", "{a=d:1}")]
  [InlineData("(() => { function Point() { this.x = 1; this.y = 2; } return new Point(); })()", "{x=d:1,y=d:2}")]
  [InlineData("new Proxy([1, 'a'], {})", "[d:1,s:a]")]
  [InlineData("new Proxy(new Date(0), {})", "{}")]
  public void KeysAreTheEnumerableOwnStringKeysAndUndefinedIsDropped(string source, string expected)
  {
    Assert.Equal(expected, Show(DecodeNullable(source)));
  }

  // These values decode with no error, because their tag is [object Object]. The engine facts are
  // pinned in FreeFormRuntimeFactsTests.
  [Fact]
  public void APromiseDecodesFromItsEnumerableOwnProperties()
  {
    var promise = Assert.IsType<Dictionary<string, object?>>(DecodeNullable("Promise.resolve(1)"));
    Assert.Equal(new[] { "_x", "_y", "_z", "_A" }, promise.Keys);
  }

  public static TheoryData<string, string> Rejected => new()
  {
    { "(function () {})", FunctionOrSymbol },
    { "Symbol('s')", FunctionOrSymbol },
    { "10n", BigIntValue },
    { "new ArrayBuffer(1)", BinaryValue },
    { "new Uint8Array(1)", BinaryValue },
    { "new DataView(new ArrayBuffer(1))", BinaryValue },
    { "new Date(0)", NotPlain("Date") },
    { "new Map()", NotPlain("Map") },
    { "new Set()", NotPlain("Set") },
    { "new Error('x')", NotPlain("Error") },
  };

  [Theory]
  [MemberData(nameof(Rejected))]
  public void ValuesWithNoFreeFormFormAreRejectedWithThePath(string value, string message)
  {
    Assert.Equal(message + " (path: user.tags[1])", DecodeError($"({{ user: {{ tags: ['a', {value}] }} }})").Message);
    Assert.Equal(message, DecodeError(value).Message);
  }

  [Theory]
  [InlineData("Object.assign(new Error('x'), { code: 1 })", "Error")]
  [InlineData("Object.assign(new Date(0), { a: 1 })", "Date")]
  [InlineData("Object.assign(new Map(), { a: 1 })", "Map")]
  [InlineData("new String('ab')", "String")]
  [InlineData("new Number(1)", "Number")]
  [InlineData("new WeakMap()", "WeakMap")]
  [InlineData("new WeakSet()", "WeakSet")]
  [InlineData("/x/", "RegExp")]
  [InlineData("(() => { function Custom() { this.a = 1; } Custom.prototype[Symbol.toStringTag] = 'Custom'; return new Custom(); })()", "Custom")]
  public void BuiltInObjectsAreRejectedWithOrWithoutKeys(string source, string tag)
  {
    Assert.Equal(NotPlain(tag), DecodeError(source).Message);
  }

  [Theory]
  [InlineData("{ get a() { throw new Error('boom'); } }", "user.tags[1].a")]
  [InlineData("new Proxy({}, { ownKeys() { throw new Error('boom'); } })", "user.tags[1]")]
  [InlineData("{ get [Symbol.toStringTag]() { throw new Error('boom'); } }", "user.tags[1]")]
  [InlineData("new Proxy([], { get(target, key) { if (key === 'length') { throw new Error('boom'); } return target[key]; } })", "user.tags[1]")]
  public void AJavaScriptErrorDuringTheReadNamesThePathAndKeepsTheCause(string value, string path)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var source = fixture.Evaluate($"({{ user: {{ tags: ['a', {value}] }} }})", "free-form-read-error.js");
      fixture.WaitUntilIdle();
      var before = fixture.Counters.OwnedValuesTracked;

      var error = Assert.Throws<InvalidOperationException>(
          () => FreeFormValueCodec.Decode(source.Ref, runtime, CodecTestContext.Unused));

      Assert.Equal($"{ReadFailed} (path: {path})", error.Message);
      var cause = Assert.IsType<JavaScriptException>(error.InnerException);
      Assert.Equal("boom", cause.Message);
      Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
      return true;
    });
  }

  [Fact]
  public void ThePathOfAnErrorHoldsOnlyItsOwnSegments()
  {
    Assert.Equal(
        $"{FunctionOrSymbol} (path: b.y)",
        DecodeError("({ a: { x: 1 }, b: { y: Symbol('s') } })").Message);
  }

  // The traversal copies an array with one call of Array.prototype.slice. A traversal that called
  // AsArray on the value would not call it, and it would pass every other test-host test, because
  // the test-host Hermes accepts a Proxy over an array there. The Hermes of React Native 0.81 does
  // not. The test host Hermes slice does not read "constructor" of the value, so the test counts
  // the calls of a replaced slice instead.
  [Fact]
  public void AnArrayIsCopiedWithOneSliceCallNotReadThroughAsArrayOnTheValue()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var result = fixture.Runtime.Execute(runtime =>
    {
      using var proxy = fixture.Evaluate(
          "globalThis.sliceCalls = 0; globalThis.sliceThis = ''; const original = Array.prototype.slice; " +
          "Array.prototype.slice = function (...args) { globalThis.sliceCalls++; " +
          "globalThis.sliceThis = String(Array.isArray(this)); return original.apply(this, args); }; " +
          "new Proxy([1, 'a'], {})",
          "free-form-slice-spy.js");
      var decoded = FreeFormValueCodec.Decode(proxy.Ref, runtime, CodecTestContext.Unused);
      using var calls = fixture.Evaluate("sliceCalls + ':' + sliceThis", "free-form-slice-spy-read.js");
      return Show(decoded) + "|" + calls.AsString();
    });

    Assert.Equal("[d:1,s:a]|1:true", result);
  }

  [Fact]
  public void SixtyFourNestedContainersDecodeAndTheSixtyFifthIsRejected()
  {
    Assert.Equal(64, Depth(DecodeNullable(new string('[', 64) + new string(']', 64))));

    var error = DecodeError(new string('[', 65) + new string(']', 65));
    Assert.Equal($"{TooDeep} (path: {string.Concat(Enumerable.Repeat("[0]", 64))})", error.Message);

    var cycle = DecodeError("(() => { const o = {}; o.self = o; return o; })()");
    Assert.Equal($"{TooDeep} (path: {string.Join(".", Enumerable.Repeat("self", 64))})", cycle.Message);
  }

  [Fact]
  public void NonNullableRootRejectsNullishOnly()
  {
    Assert.Equal(NullAtRoot, DecodeError("null").Message);
    Assert.Equal(NullAtRoot, DecodeError("undefined").Message);
    Assert.Equal("{a=null}", Show(DecodeNullable("({ a: null })")));
  }

  [Fact]
  public void ListRootMustBeAnArray()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using (var array = fixture.Evaluate("[1, undefined]", "free-form-list.js"))
      {
        var list = FreeFormListCodec.Decode(array.Ref, runtime, CodecTestContext.Unused);
        Assert.IsType<List<object?>>(list);
        Assert.Equal("[d:1,null]", Show(list));
      }

      foreach (var (source, kind) in new[] { ("({})", "object"), ("'x'", "string"), ("null", "null"), ("new Uint8Array(1)", "object") })
      {
        using var value = fixture.Evaluate(source, "free-form-list-reject.js");
        var error = Assert.Throws<InvalidOperationException>(
            () => FreeFormListCodec.Decode(value.Ref, runtime, CodecTestContext.Unused));
        Assert.Equal($"Cannot convert a JavaScript {kind} to a free-form list, because it is not an array.", error.Message);
      }
      return true;
    });
  }

  [Fact]
  public void DictionaryRootMustBeAPlainObject()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using (var value = fixture.Evaluate("({ a: undefined, b: null, items: [1, 2, 3] })", "free-form-dictionary.js"))
      {
        var dictionary = FreeFormDictionaryCodec.Decode(value.Ref, runtime, CodecTestContext.Unused);
        Assert.Equal("{b=null,items=[d:1,d:2,d:3]}", Show(dictionary));
        var viaInterface = DecodeVia<IReadOnlyDictionary<string, object?>, FreeFormDictionaryCodec>(value.Ref, runtime);
        Assert.IsType<Dictionary<string, object?>>(viaInterface);
      }

      using (var value = fixture.Evaluate("({ items: [1, 2, () => 0] })", "free-form-dictionary-path.js"))
      {
        var error = Assert.Throws<InvalidOperationException>(
            () => FreeFormDictionaryCodec.Decode(value.Ref, runtime, CodecTestContext.Unused));
        Assert.Equal($"{FunctionOrSymbol} (path: items[2])", error.Message);
      }

      foreach (var (source, message) in new[]
      {
        ("[1]", "Cannot convert a JavaScript array to a free-form dictionary, because it is not a plain object."),
        ("(function () {})", "Cannot convert a JavaScript function to a free-form dictionary, because it is not a plain object."),
        ("5", "Cannot convert a JavaScript number to a free-form dictionary, because it is not a plain object."),
        ("null", "Cannot convert a JavaScript null to a free-form dictionary, because it is not a plain object."),
        ("new Uint8Array(1)", BinaryValue),
        ("new Date(0)", NotPlain("Date")),
      })
      {
        using var value = fixture.Evaluate(source, "free-form-dictionary-reject.js");
        var error = Assert.Throws<InvalidOperationException>(
            () => FreeFormDictionaryCodec.Decode(value.Ref, runtime, CodecTestContext.Unused));
        Assert.Equal(message, error.Message);
      }
      return true;
    });
  }

  [Fact]
  public void DecodeHoldsNoHandleAfterSuccessOrFailure()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var good = fixture.Evaluate("({ a: [1, { b: 'x' }], c: { d: [[]] } })", "free-form-leak.js");
      using var bad = fixture.Evaluate("({ a: [1, { b: new Map() }] })", "free-form-leak-bad.js");
      fixture.WaitUntilIdle();
      var before = fixture.Counters.OwnedValuesTracked;

      _ = FreeFormValueCodec.Decode(good.Ref, runtime, CodecTestContext.Unused);
      Assert.Throws<InvalidOperationException>(() => FreeFormValueCodec.Decode(bad.Ref, runtime, CodecTestContext.Unused));

      Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
      return true;
    });
  }

  // A compact text that names the runtime type at every level: b:, d:, s:, null, [..] for a
  // List<object?>, {k=..} for a Dictionary<string, object?>. Any other type shows as ?<Name>.
  internal static string Show(object? value) => value switch
  {
    null => "null",
    bool boolean => "b:" + (boolean ? "true" : "false"),
    double number => "d:" + number.ToString(CultureInfo.InvariantCulture),
    string text => "s:" + text,
    List<object?> list => "[" + string.Join(",", list.Select(Show)) + "]",
    Dictionary<string, object?> dictionary =>
        "{" + string.Join(",", dictionary.Select(pair => pair.Key + "=" + Show(pair.Value))) + "}",
    _ => "?" + value.GetType().Name,
  };

  private static int Depth(object? value) =>
      value is List<object?> list ? 1 + (list.Count == 0 ? 0 : Depth(list[0])) : 0;

  private static object? DecodeNullable(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();
    return fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "free-form-decode.js");
      return NullableReferenceCodec<object, FreeFormValueCodec>.Decode(value.Ref, runtime, CodecTestContext.Unused);
    });
  }

  private static InvalidOperationException DecodeError(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();
    return fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "free-form-reject.js");
      return Assert.Throws<InvalidOperationException>(
          () => FreeFormValueCodec.Decode(value.Ref, runtime, CodecTestContext.Unused));
    });
  }

  private static T DecodeVia<T, TCodec>(JavaScriptValueRef value, JavaScriptRuntime runtime)
      where TCodec : IJavaScriptCodec<T> => TCodec.Decode(value, runtime, CodecTestContext.Unused);

  [Fact]
  public void EveryAcceptedTypeEncodes()
  {
    var value = new Dictionary<string, object?>
    {
      ["n"] = null,
      ["b"] = true,
      ["s"] = "x",
      ["i8"] = (sbyte)1,
      ["u8"] = (byte)2,
      ["i16"] = (short)3,
      ["u16"] = (ushort)4,
      ["i32"] = 5,
      ["u32"] = 6u,
      ["i64"] = 7L,
      ["u64"] = 8UL,
      ["f32"] = 9.5f,
      ["f64"] = 10.5,
      ["list"] = new List<object?> { 1, "a" },
      ["strings"] = new List<string> { "s" },
      ["array"] = new[] { "t" },
      ["objects"] = new[] { (object?)"u", 1 },
      ["nested"] = new Dictionary<string, object?> { ["k"] = "v" },
    };

    Assert.Equal(
        "{\"n\":null,\"b\":true,\"s\":\"x\",\"i8\":1,\"u8\":2,\"i16\":3,\"u16\":4,\"i32\":5,\"u32\":6,\"i64\":7,\"u64\":8,\"f32\":9.5,\"f64\":10.5," +
        "\"list\":[1,\"a\"],\"strings\":[\"s\"],\"array\":[\"t\"],\"objects\":[\"u\",1],\"nested\":{\"k\":\"v\"}}|true|true",
        EncodeAndStringify(value, "[JSON.stringify(v), Array.isArray(v.strings), Array.isArray(v.objects)].join('|')"));
    Assert.Equal("null", EncodeAndStringify(null, "String(v)"));
  }

  [Fact]
  public void AnUnsupportedTypeNamesItselfAndThePath()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var handle = runtime.CreateObject();
      using var handleValue = handle.AsValue();
      var values = new object[]
      {
        1m, DateTimeOffset.UnixEpoch, new List<int> { 1 }, new Dictionary<string, string> { ["a"] = "b" },
        new byte[] { 1 }, 'c', DayOfWeek.Monday, Guid.Empty, handle, handleValue,
      };
      fixture.WaitUntilIdle();
      var before = fixture.Counters.OwnedValuesTracked;

      foreach (var bad in values)
      {
        var root = new Dictionary<string, object?> { ["items"] = new List<object?> { 1, 2, bad } };
        var error = Assert.Throws<InvalidOperationException>(
            () => FreeFormValueCodec.Encode(root, runtime, CodecTestContext.Unused));
        Assert.Equal(
            $"Cannot convert a value of type '{bad.GetType().FullName}' to a JavaScript free-form value. Free-form values hold null, bool, string, numbers, lists of a reference type (IReadOnlyList<T>) and IReadOnlyDictionary<string, object?>. (path: items[2])",
            error.Message);
      }

      Assert.Equal(before, fixture.Counters.OwnedValuesTracked);
      return true;
    });
  }

  [Fact]
  public void AManagedCycleEndsAtTheNestingLimit()
  {
    var cycle = new Dictionary<string, object?>();
    cycle["self"] = cycle;
    var deep = new List<object?>();
    var current = deep;
    for (var level = 1; level < 64; level++)
    {
      var next = new List<object?>();
      current.Add(next);
      current = next;
    }

    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var error = Assert.Throws<InvalidOperationException>(
          () => FreeFormValueCodec.Encode(cycle, runtime, CodecTestContext.Unused));
      Assert.Equal($"{TooDeep} (path: {string.Join(".", Enumerable.Repeat("self", 64))})", error.Message);

      using var encoded = FreeFormValueCodec.Encode(deep, runtime, CodecTestContext.Unused);
      current.Add(new List<object?>());
      Assert.Throws<InvalidOperationException>(() => FreeFormValueCodec.Encode(deep, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  private static string EncodeAndStringify(object? value, string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();
    string Run() => fixture.Runtime.Execute(runtime =>
    {
      using var encoded = NullableReferenceCodec<object, FreeFormValueCodec>.Encode(value, runtime, CodecTestContext.Unused);
      using var global = runtime.Global();
      global.SetProperty("v", encoded);
      using var text = fixture.Evaluate(expression, "free-form-encode.js");
      return text.AsString();
    });

    // The first call fills caches. A handle that an encode leaks stays tracked after its Execute ends.
    Run();
    var tracked = fixture.Counters.OwnedValuesTracked;
    var result = Run();
    Assert.Equal(tracked, fixture.Counters.OwnedValuesTracked);
    return result;
  }
}
