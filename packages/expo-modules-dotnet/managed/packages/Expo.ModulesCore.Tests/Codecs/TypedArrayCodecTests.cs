using System.Globalization;
using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The codecs of the eleven kinds, TypedArray, and DataView, against the Hermes testhost.
public sealed class TypedArrayCodecTests
{
  private static readonly string[] KindNames =
  [
    "Int8Array", "Uint8Array", "Uint8ClampedArray", "Int16Array", "Uint16Array", "Int32Array",
    "Uint32Array", "Float32Array", "Float64Array", "BigInt64Array", "BigUint64Array",
  ];

  // Kind name, JavaScript literal of the largest and of the smallest element, and JavaScript zero.
  public static TheoryData<string, string, string, string> Kinds => new()
  {
    { "Int8Array", "127", "-128", "0" },
    { "Uint8Array", "255", "0", "0" },
    { "Uint8ClampedArray", "255", "0", "0" },
    { "Int16Array", "32767", "-32768", "0" },
    { "Uint16Array", "65535", "0", "0" },
    { "Int32Array", "2147483647", "-2147483648", "0" },
    { "Uint32Array", "4294967295", "0", "0" },
    { "Float32Array", "3.4028234663852886e38", "-3.4028234663852886e38", "0" },
    { "Float64Array", "Number.MAX_VALUE", "-Number.MAX_VALUE", "0" },
    { "BigInt64Array", "2n ** 63n - 1n", "-(2n ** 63n)", "0n" },
    { "BigUint64Array", "2n ** 64n - 1n", "0n", "0n" },
  };

  public static TheoryData<string> KindNameRows
  {
    get
    {
      var rows = new TheoryData<string>();
      foreach (var name in KindNames)
      {
        rows.Add(name);
      }
      return rows;
    }
  }

  public static TheoryData<string> CodecRows
  {
    get
    {
      var rows = KindNameRows;
      rows.Add("TypedArray");
      rows.Add("DataView");
      return rows;
    }
  }

  private static string Article(string name) => name.StartsWith("Int", StringComparison.Ordinal) ? "an" : "a";

  // Decodes through the codec that `codec` names. Returns the view as IDisposable so DataView fits.
  private static IDisposable DecodeAny(
      string codec, JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) => codec switch
      {
        "Int8Array" => Int8ArrayCodec.Decode(value, runtime, context),
        "Uint8Array" => Uint8ArrayCodec.Decode(value, runtime, context),
        "Uint8ClampedArray" => Uint8ClampedArrayCodec.Decode(value, runtime, context),
        "Int16Array" => Int16ArrayCodec.Decode(value, runtime, context),
        "Uint16Array" => Uint16ArrayCodec.Decode(value, runtime, context),
        "Int32Array" => Int32ArrayCodec.Decode(value, runtime, context),
        "Uint32Array" => Uint32ArrayCodec.Decode(value, runtime, context),
        "Float32Array" => Float32ArrayCodec.Decode(value, runtime, context),
        "Float64Array" => Float64ArrayCodec.Decode(value, runtime, context),
        "BigInt64Array" => BigInt64ArrayCodec.Decode(value, runtime, context),
        "BigUint64Array" => BigUint64ArrayCodec.Decode(value, runtime, context),
        "TypedArray" => TypedArrayCodec.Decode(value, runtime, context),
        "DataView" => DataViewCodec.Decode(value, runtime, context),
        _ => throw new ArgumentOutOfRangeException(nameof(codec)),
      };

  private static TypedArray DecodeKind(
      string codec, JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      (TypedArray)DecodeAny(codec, value, runtime, context);

  // Encodes through the codec of the view's sealed type.
  private static JavaScriptValue EncodeKind(TypedArray view, JavaScriptRuntime runtime) => view switch
  {
    Int8Array v => Int8ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Uint8Array v => Uint8ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Uint8ClampedArray v => Uint8ClampedArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Int16Array v => Int16ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Uint16Array v => Uint16ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Int32Array v => Int32ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Uint32Array v => Uint32ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Float32Array v => Float32ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    Float64Array v => Float64ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    BigInt64Array v => BigInt64ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    BigUint64Array v => BigUint64ArrayCodec.Encode(v, runtime, CodecTestContext.Unused),
    _ => throw new ArgumentOutOfRangeException(nameof(view)),
  };

  private static TypedArray AllocateKind(string kind, int length) => kind switch
  {
    "Int8Array" => Int8Array.Allocate(length),
    "Uint8Array" => Uint8Array.Allocate(length),
    "Uint8ClampedArray" => Uint8ClampedArray.Allocate(length),
    "Int16Array" => Int16Array.Allocate(length),
    "Uint16Array" => Uint16Array.Allocate(length),
    "Int32Array" => Int32Array.Allocate(length),
    "Uint32Array" => Uint32Array.Allocate(length),
    "Float32Array" => Float32Array.Allocate(length),
    "Float64Array" => Float64Array.Allocate(length),
    "BigInt64Array" => BigInt64Array.Allocate(length),
    "BigUint64Array" => BigUint64Array.Allocate(length),
    _ => throw new ArgumentOutOfRangeException(nameof(kind)),
  };

  // Writes the largest value of the element type to element 0 and the smallest to element 1.
  private static void WriteExtremes(TypedArray view)
  {
    switch (view)
    {
      case Int8Array a: a.WithElements(e => { e[0] = sbyte.MaxValue; e[1] = sbyte.MinValue; }); break;
      case Uint8Array a: a.WithElements(e => { e[0] = byte.MaxValue; e[1] = byte.MinValue; }); break;
      case Uint8ClampedArray a: a.WithElements(e => { e[0] = byte.MaxValue; e[1] = byte.MinValue; }); break;
      case Int16Array a: a.WithElements(e => { e[0] = short.MaxValue; e[1] = short.MinValue; }); break;
      case Uint16Array a: a.WithElements(e => { e[0] = ushort.MaxValue; e[1] = ushort.MinValue; }); break;
      case Int32Array a: a.WithElements(e => { e[0] = int.MaxValue; e[1] = int.MinValue; }); break;
      case Uint32Array a: a.WithElements(e => { e[0] = uint.MaxValue; e[1] = uint.MinValue; }); break;
      case Float32Array a: a.WithElements(e => { e[0] = float.MaxValue; e[1] = float.MinValue; }); break;
      case Float64Array a: a.WithElements(e => { e[0] = double.MaxValue; e[1] = double.MinValue; }); break;
      case BigInt64Array a: a.WithElements(e => { e[0] = long.MaxValue; e[1] = long.MinValue; }); break;
      case BigUint64Array a: a.WithElements(e => { e[0] = ulong.MaxValue; e[1] = ulong.MinValue; }); break;
      default: throw new ArgumentOutOfRangeException(nameof(view));
    }
  }

  private static string EvaluateString(HermesRuntimeFixture fixture, string source)
  {
    using var value = fixture.Evaluate(source, "typed-result.js");
    return value.AsString();
  }

  // In-place writes through JavaScript-created storage and through bridge-allocated storage, for
  // every element size. Both also prove that their storage passes the alignment check.
  [Theory]
  [MemberData(nameof(Kinds))]
  public void ElementsWriteInPlaceForEveryKind(string kind, string max, string min, string zero)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate($"globalThis.v = new {kind}(4); v", "typed-write.js");
      using (var view = DecodeKind(kind, source.Ref, runtime, context))
      {
        Assert.Equal(4, view.Length);
        WriteExtremes(view);
      }
      using (var viaAbstract = DecodeKind("TypedArray", source.Ref, runtime, context))
      {
        Assert.Equal(kind, viaAbstract.GetType().Name);
        Assert.Equal(kind, TypedArrayKinds.NameOf(viaAbstract.Kind));
      }
      Assert.Equal(
          "true,true,true,true",
          EvaluateString(fixture, $"[v[0] === {max}, v[1] === {min}, v[2] === {zero}, v[3] === {zero}].join()"));

      using var native = AllocateKind(kind, 4);
      WriteExtremes(native);
      using var encoded = EncodeKind(native, runtime);
      using var global = runtime.Global();
      global.SetProperty("n", encoded);
      Assert.Equal(
          "true,true,true,true,true",
          EvaluateString(fixture, $"[n instanceof {kind}, n[0] === {max}, n[1] === {min}, n[2] === {zero}, n[3] === {zero}].join()"));
      return 0;
    });
    fixture.WaitUntilIdle();

    // One lease for each of the two decodes of the JavaScript-created array.
    Assert.Equal(2u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public void SubViewKeepsOffsetAndLength()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          "globalThis.f = new Float32Array(new Float32Array([0, 1, 2, 3, 4, 5, 6, 7]).buffer, 8, 3); f",
          "typed-sub.js");
      using var view = Float32ArrayCodec.Decode(source.Ref, runtime, context);

      Assert.Equal(8, view.ByteOffset);
      Assert.Equal(3, view.Length);
      Assert.Equal(12, view.ByteLength);
      Assert.Equal(4, view.BytesPerElement);
      Assert.Equal(new float[] { 2, 3, 4 }, view.ToArray());
      return 0;
    });
  }

  [Theory]
  [MemberData(nameof(KindNameRows))]
  public void EmptyViewDecodesAndEncodes(string kind)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate($"new {kind}(0)", "typed-empty.js");
      using var view = DecodeKind(kind, source.Ref, runtime, context);
      Assert.Equal(0, view.Length);
      Assert.Equal(0, view.WithReadOnlyBytes(bytes => bytes.Length));
      using var encoded = EncodeKind(view, runtime);
      using var global = runtime.Global();
      global.SetProperty("r", encoded);
      Assert.Equal("true:0", EvaluateString(fixture, $"[r instanceof {kind}, r.length].join(':')"));
      return 0;
    });
  }

  // The encode passes the element count. A byte count would make every kind wider than one byte fail
  // this row.
  [Theory]
  [MemberData(nameof(KindNameRows))]
  public void EncodeBuildsTheKindOverTheSameBuffer(string kind)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          $"globalThis.buf = new ArrayBuffer(32); globalThis.s = new {kind}(buf, 8, 2); s", "typed-encode.js");
      using var view = DecodeKind(kind, source.Ref, runtime, context);
      using var global = runtime.Global();
      using (var encoded = EncodeKind(view, runtime))
      {
        global.SetProperty("r", encoded);
      }
      const string Check = "[r instanceof {0}, r.constructor === {0}, r.buffer === buf, r.byteOffset, r.length, r === s].join(':')";
      Assert.Equal("true:true:true:8:2:false", EvaluateString(fixture, string.Format(CultureInfo.InvariantCulture, Check, kind)));

      using (var viaAbstract = TypedArrayCodec.Encode(view, runtime, CodecTestContext.Unused))
      {
        global.SetProperty("r", viaAbstract);
      }
      Assert.Equal("true:true:true:8:2:false", EvaluateString(fixture, string.Format(CultureInfo.InvariantCulture, Check, kind)));
      Assert.Equal(2, view.Length);

      // The first encode fills caches. An encode must not hold a handle besides the one it returns.
      EncodeKind(view, runtime).Dispose();
      var tracked = fixture.Counters.OwnedValuesTracked;
      EncodeKind(view, runtime).Dispose();
      Assert.Equal(tracked, fixture.Counters.OwnedValuesTracked);
      return 0;
    });
  }

  // The testhost has no class syntax, so the subclass is built with Reflect.construct.
  [Theory]
  [MemberData(nameof(KindNameRows))]
  public void SubclassInstanceDecodesAsItsKind(string kind)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          $"(() => {{ function Sub() {{}} Sub.prototype = Object.create({kind}.prototype); "
          + $"globalThis.Sub = Sub; return Reflect.construct({kind}, [4], Sub); }})()",
          "typed-subclass.js");
      using var view = DecodeKind(kind, source.Ref, runtime, context);
      using var viaAbstract = DecodeKind("TypedArray", source.Ref, runtime, context);
      Assert.Equal(4, view.Length);
      Assert.Equal(kind, viaAbstract.GetType().Name);
      return 0;
    });
  }

  [Fact]
  public async Task JavaScriptBackedElementsAreReachableAsync()
  {
    var ct = TestContext.Current.CancellationToken;
    using var fixture = HermesRuntimeFixture.Create();
    var view = fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate("globalThis.f = new Float32Array([1, 2]); f", "typed-async.js");
      return Float32ArrayCodec.Decode(source.Ref, runtime, context);
    });
    try
    {
      await view.WithElementsAsync(elements => elements[0] = 3, ct);
      Assert.Equal(new float[] { 3, 2 }, await view.ToArrayAsync(ct));
      Assert.Equal(2, await view.WithReadOnlyElementsAsync(elements => elements.Length, ct));
    }
    finally
    {
      view.Dispose();
    }
    Assert.Equal("3", fixture.Runtime.Execute(_ => EvaluateString(fixture, "String(f[0])")));
  }

  // A plain object with Float32Array.prototype and its own view fields passes the probe. The range
  // checks of the view constructor keep it inside its buffer.
  [Theory]
  [InlineData(0, 8, null)]
  [InlineData(0, 16, "byteLength")]
  [InlineData(2, 4, "byteOffset")]
  [InlineData(0, 6, "byteLength")]
  public void ShadowedViewFieldsCannotReachOutsideTheBuffer(int byteOffset, int byteLength, string? failingParameter)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          "Object.defineProperties(Object.create(Float32Array.prototype), { "
          + "buffer: { value: new ArrayBuffer(8) }, "
          + $"byteOffset: {{ value: {byteOffset} }}, byteLength: {{ value: {byteLength} }} }})",
          "typed-spoof.js");
      if (failingParameter is null)
      {
        using var view = Float32ArrayCodec.Decode(source.Ref, runtime, context);
        Assert.Equal(2, view.Length);
      }
      else
      {
        var error = Assert.Throws<ArgumentOutOfRangeException>(
            () => Float32ArrayCodec.Decode(source.Ref, runtime, context));
        Assert.Equal(failingParameter, error.ParamName);
      }
      return 0;
    });
    fixture.WaitUntilIdle();

    // The decode retained the buffer once and released it once, in Dispose or after the failed
    // constructor.
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Theory]
  [InlineData("Int8Array")]
  [InlineData("Int16Array")]
  [InlineData("Float32Array")]
  [InlineData("BigInt64Array")]
  [InlineData("DataView")]
  public void UnusableViewFieldsAfterAPassedProbeHoldNoLease(string type)
  {
    var rows = new (string Field, string Value, string Problem)[]
    {
      ("buffer", "5", "buffer is not an ArrayBuffer"),
      ("byteOffset", "1.5", "byteOffset is not a whole number from 0 to 2147483647"),
      ("byteLength", "-1", "byteLength is not a whole number from 0 to 2147483647"),
      ("byteLength", "2 ** 31", "byteLength is not a whole number from 0 to 2147483647"),
    };
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      foreach (var (field, value, problem) in rows)
      {
        using var source = fixture.Evaluate(
            $"Object.defineProperty(new {type}(new ArrayBuffer(16)), '{field}', {{ value: {value} }})",
            "typed-fields.js");
        var error = Assert.Throws<NotTypedArrayException>(() => DecodeAny(type, source.Ref, runtime, context));
        Assert.Equal($"Expected {Article(type)} {type}, but got {Article(type)} {type} whose {problem}", error.Message);
        Assert.Equal("ERR_NOT_TYPED_ARRAY", error.Code);
      }
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    // A lease that a failed decode retained and never released stays in the long-lived collection.
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  // The probe proves the kind by prototype alone, so an object that only inherits the prototype of
  // a view, or a Proxy over a real view, passes it, and the inherited buffer getter throws a
  // JavaScript TypeError. The caller gets the coded typed-array error, with the engine error as its
  // cause, and not an uncoded engine message. Authored code does not run and no lease is held.
  [Theory]
  [InlineData("Float32Array", "Object.create(Float32Array.prototype)")]
  [InlineData("Uint8Array", "Object.create(Uint8Array.prototype)")]
  [InlineData("DataView", "Object.create(DataView.prototype)")]
  [InlineData("Uint8Array", "new Proxy(new Uint8Array(4), {})")]
  [InlineData("DataView", "new Proxy(new DataView(new ArrayBuffer(4)), {})")]
  public void AnObjectThatOnlyLooksLikeAViewFailsBeforeRetainingABuffer(string type, string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(expression, "typed-fake-view.js");
      var error = Assert.Throws<NotTypedArrayException>(() => DecodeAny(type, source.Ref, runtime, context));
      Assert.Equal(
          $"Expected {Article(type)} {type}, but got {Article(type)} {type} whose buffer cannot be read",
          error.Message);
      Assert.Equal("ERR_NOT_TYPED_ARRAY", error.Code);
      Assert.IsType<JavaScriptException>(error.InnerException);
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    // A lease that a failed decode retained and never released stays in the long-lived collection.
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  // Each field is read on its own, so a getter that throws names the field that failed. The buffer
  // is valid in these rows, so the failure after it must not leave a lease behind either.
  [Theory]
  [InlineData("Float32Array", "buffer")]
  [InlineData("Float32Array", "byteOffset")]
  [InlineData("Float32Array", "byteLength")]
  [InlineData("DataView", "byteOffset")]
  [InlineData("DataView", "byteLength")]
  public void AViewWhoseFieldGetterThrowsNamesTheField(string type, string field)
  {
    var construction = type == "DataView" ? "new DataView(new ArrayBuffer(16))" : $"new {type}(new ArrayBuffer(16))";
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          $"Object.defineProperty({construction}, '{field}', {{ get() {{ throw new Error('unreadable'); }} }})",
          "typed-throwing-field.js");
      var error = Assert.Throws<NotTypedArrayException>(() => DecodeAny(type, source.Ref, runtime, context));
      Assert.Equal(
          $"Expected {Article(type)} {type}, but got {Article(type)} {type} whose {field} cannot be read",
          error.Message);
      Assert.Equal("ERR_NOT_TYPED_ARRAY", error.Code);
      Assert.IsType<JavaScriptException>(error.InnerException);
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Fact]
  public void AnAbsentGlobalConstructorIsNoMatch()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      fixture.Evaluate("globalThis.BigUint64Array = undefined; true", "typed-absent.js").Dispose();

      using var plain = fixture.Evaluate("({})", "typed-absent-plain.js");
      var rejected = Assert.Throws<NotTypedArrayException>(
          () => BigUint64ArrayCodec.Decode(plain.Ref, runtime, context));
      Assert.Equal("Expected a BigUint64Array, but got another object", rejected.Message);

      using var floats = fixture.Evaluate("new Float32Array(2)", "typed-absent-floats.js");
      using var decoded = TypedArrayCodec.Decode(floats.Ref, runtime, context);
      Assert.IsType<Float32Array>(decoded);

      using var native = BigUint64Array.Allocate(1);
      var encodeError = Assert.Throws<InvalidOperationException>(
          () => BigUint64ArrayCodec.Encode(native, runtime, CodecTestContext.Unused));
      Assert.Equal("The JavaScript runtime has no global BigUint64Array constructor.", encodeError.Message);
      return 0;
    });
  }

  // A value that is not a typed array fails the %TypedArray% pre-check, so it does not pay for the
  // eleven kind probes. A %TypedArray% object passes the pre-check and runs all eleven.
  [Fact]
  public void APlainObjectCostsOnlyThePreCheck()
  {
    using var fixture = HermesRuntimeFixture.Create();

    var plain = CountOwnedHandles(fixture, "({})");
    var fake = CountOwnedHandles(fixture, "Object.create(Object.getPrototypeOf(Uint8Array.prototype))");

    Assert.True(plain < fake, $"{plain} owned handles for a plain object, {fake} for a %TypedArray% object.");
  }

  private static ulong CountOwnedHandles(HermesRuntimeFixture fixture, string source) =>
      fixture.Runtime.Execute(runtime =>
      {
        using var context = CodecTestContext.Create(runtime);
        // A first decode fills what the context caches, so the count below is the cost of a call
        // that a running app makes.
        using (var warm = fixture.Evaluate("new Float32Array(1)", "typed-cost-warm.js"))
        using (TypedArrayCodec.Decode(warm.Ref, runtime, context))
        {
        }

        using var value = fixture.Evaluate(source, "typed-cost.js");
        fixture.ResetCounters();
        var error = Assert.Throws<NotTypedArrayException>(
            () => TypedArrayCodec.Decode(value.Ref, runtime, context));
        Assert.Equal("Expected a typed array, such as a Uint8Array, but got another object", error.Message);
        return (ulong)fixture.Counters.OwnedValuesCreatedLinked + fixture.Counters.OwnedValuesCreatedUnlinked;
      });

  [Theory]
  [MemberData(nameof(CodecRows))]
  public void RejectedValuesNameWhatWasExpectedAndWhatCame(string codec)
  {
    var expected = codec switch
    {
      "TypedArray" => "a typed array, such as a Uint8Array",
      "DataView" => "a DataView",
      _ => $"{Article(codec)} {codec}",
    };
    var example = codec == "TypedArray" ? "Uint8Array" : codec;
    var rows = new List<(string Source, string Received, bool Mismatch)>();
    if (codec != "TypedArray")
    {
      foreach (var other in KindNames.Where(other => other != codec))
      {
        rows.Add(($"new {other}(8)", $"{Article(other)} {other}", true));
      }
    }
    if (codec != "DataView")
    {
      rows.Add(("new DataView(new ArrayBuffer(8))", "a DataView", true));
    }
    rows.Add(("new ArrayBuffer(8)", $"an ArrayBuffer. Pass a view of the buffer, for example `new {example}(buffer)`", false));
    rows.Add(("({})", "another object", false));
    rows.Add(("[]", "another object", false));
    rows.Add(("Object.create(Object.getPrototypeOf(Uint8Array.prototype))", "another object", false));
    rows.Add(("5", "a number", false));
    rows.Add(("'x'", "a string", false));
    rows.Add(("true", "a boolean", false));
    rows.Add(("null", "null", false));
    rows.Add(("undefined", "undefined", false));
    rows.Add(("(function () {})", "a function", false));
    rows.Add(("Symbol('x')", "a symbol", false));
    rows.Add(("5n", "a bigint", false));

    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();
    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      foreach (var (source, received, mismatch) in rows)
      {
        using var value = fixture.Evaluate(source, "typed-reject.js");
        var error = Assert.ThrowsAny<CodedException>(() => DecodeAny(codec, value.Ref, runtime, context));
        Assert.Equal($"Expected {expected}, but got {received}", error.Message);
        Assert.IsType(mismatch ? typeof(TypedArrayKindMismatchException) : typeof(NotTypedArrayException), error);
        Assert.Equal(mismatch ? "ERR_TYPED_ARRAY_KIND_MISMATCH" : "ERR_NOT_TYPED_ARRAY", error.Code);
      }
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    // A lease that a failed decode retained and never released stays in the long-lived collection.
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }

  [Theory]
  [InlineData("Float32Array")]
  [InlineData("TypedArray")]
  [InlineData("DataView")]
  public void DisposedViewThrowsAndReleaseRunsOnce(string codec)
  {
    using var fixture = HermesRuntimeFixture.Create();
    var source = codec == "DataView" ? "new DataView(new ArrayBuffer(8))" : "new Float32Array(2)";

    var view = fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var value = fixture.Evaluate(source, "typed-release.js");
      return DecodeAny(codec, value.Ref, runtime, context);
    });

    fixture.ResetCounters();
    switch (view)
    {
      case DataView dataView:
        DataViewCodec.Release(dataView);
        DataViewCodec.Release(dataView);
        DataViewCodec.Release(null!);
        Assert.Throws<ObjectDisposedException>(() => dataView.ByteLength);
        break;
      case TypedArray typed:
        TypedArrayCodec.Release(typed);
        TypedArrayCodec.Release(typed);
        TypedArrayCodec.Release(null!);
        Float32ArrayCodec.Release(null!);
        Assert.Throws<ObjectDisposedException>(() => typed.Length);
        Assert.Throws<ObjectDisposedException>(() => ((Float32Array)typed).WithElements(_ => { }));
        break;
    }
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public void DataViewDecodesASubViewAndEncodesItsByteLength()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          "globalThis.buf = new Uint8Array(16).map((_, i) => i).buffer; globalThis.s = new DataView(buf, 3, 5); s",
          "dataview-sub.js");
      using var view = DataViewCodec.Decode(source.Ref, runtime, context);
      Assert.Equal(3, view.ByteOffset);
      Assert.Equal(5, view.ByteLength);
      Assert.Equal(new byte[] { 3, 4, 5, 6, 7 }, view.ToArray());
      view.WithBytes(bytes => bytes[0] = 99);
      Assert.Equal("99", EvaluateString(fixture, "String(new Uint8Array(buf)[3])"));

      using var encoded = DataViewCodec.Encode(view, runtime, CodecTestContext.Unused);
      using var global = runtime.Global();
      global.SetProperty("r", encoded);
      Assert.Equal(
          "true:true:3:5:false",
          EvaluateString(fixture, "[r instanceof DataView, r.buffer === buf, r.byteOffset, r.byteLength, r === s].join(':')"));
      return 0;
    });
  }

  [Fact]
  public void DataViewSubclassInstanceDecodes()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          "(() => { function View() {} View.prototype = Object.create(DataView.prototype); "
          + "return Reflect.construct(DataView, [new ArrayBuffer(4)], View); })()",
          "dataview-subclass.js");
      using var view = DataViewCodec.Decode(source.Ref, runtime, context);
      Assert.Equal(4, view.ByteLength);
      return 0;
    });
  }

  [Theory]
  [InlineData("byteOffset", 6)]
  [InlineData("byteLength", 9)]
  public void DataViewShadowedRangePastTheBufferEndReleasesItsLease(string field, int value)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          $"Object.defineProperty(new DataView(new ArrayBuffer(8)), '{field}', {{ value: {value} }})",
          "dataview-shadow.js");
      Assert.Throws<ArgumentOutOfRangeException>(() => DataViewCodec.Decode(source.Ref, runtime, context));
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  // byte[], ArrayBuffer, Memory<byte>, and ReadOnlyMemory<byte> keep rejecting views: each fails
  // for a Float32Array or a DataView exactly as it fails for a Uint8Array.
  [Theory]
  [InlineData("new Float32Array(2)")]
  [InlineData("new DataView(new ArrayBuffer(8))")]
  public void BinaryCopyCodecsRejectViewsAsTheyRejectAUint8Array(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var view = fixture.Evaluate(source, "binary-reject-view.js");
      using var bytes = fixture.Evaluate("new Uint8Array(2)", "binary-reject-u8.js");
      AssertSameFailure(
          Record.Exception(() => ArrayBufferCodec.Decode(bytes.Ref, runtime, CodecTestContext.Unused)),
          Record.Exception(() => ArrayBufferCodec.Decode(view.Ref, runtime, CodecTestContext.Unused)));
      AssertSameFailure(
          Record.Exception(() => ByteArrayCodec.Decode(bytes.Ref, runtime, CodecTestContext.Unused)),
          Record.Exception(() => ByteArrayCodec.Decode(view.Ref, runtime, CodecTestContext.Unused)));
      AssertSameFailure(
          Record.Exception(() => MemoryByteCodec.Decode(bytes.Ref, runtime, CodecTestContext.Unused)),
          Record.Exception(() => MemoryByteCodec.Decode(view.Ref, runtime, CodecTestContext.Unused)));
      AssertSameFailure(
          Record.Exception(() => ReadOnlyMemoryByteCodec.Decode(bytes.Ref, runtime, CodecTestContext.Unused)),
          Record.Exception(() => ReadOnlyMemoryByteCodec.Decode(view.Ref, runtime, CodecTestContext.Unused)));
      return 0;
    });
  }

  private static void AssertSameFailure(Exception? forUint8Array, Exception? forView)
  {
    Assert.NotNull(forUint8Array);
    Assert.NotNull(forView);
    Assert.Equal(forUint8Array.GetType(), forView.GetType());
    Assert.Equal(forUint8Array.Message, forView.Message);
  }

  // The element callbacks borrow through the same ArrayBuffer callback, so the guard covers them.
  // Native-backed storage is held by the view itself, so JavaScript may run.
  [Fact]
  public void JavaScriptCannotRunDuringAnElementBorrowOfJavaScriptStorage()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var source = fixture.Evaluate(
          "globalThis.calls = 0; globalThis.f = function () { return ++calls; }; new Float32Array(2)",
          "typed-guard.js");
      using var global = runtime.Global();
      using var functionValue = global.GetProperty("f");
      using var function = functionValue.AsFunction();

      using (var view = Float32ArrayCodec.Decode(source.Ref, runtime, context))
      {
        var inside = view.WithElements(_ =>
        {
          try
          {
            function.Call().Dispose();
            return "ran";
          }
          catch (InvalidOperationException exception)
          {
            return exception.Message;
          }
        });
        Assert.Equal("JavaScript cannot run while ArrayBuffer bytes are borrowed.", inside);
      }
      function.Call().Dispose();

      using (var native = Float32Array.Allocate(2))
      {
        Assert.Equal("ran", native.WithElements(_ =>
        {
          function.Call().Dispose();
          return "ran";
        }));
      }

      Assert.Equal("2", EvaluateString(fixture, "String(calls)"));
      return 0;
    });
  }
}
