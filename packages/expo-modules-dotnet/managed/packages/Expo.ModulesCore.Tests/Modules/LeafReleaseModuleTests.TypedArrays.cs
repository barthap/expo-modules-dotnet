using System.Globalization;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// Typed arrays and DataView through generated bindings, with the fixtures in
// TypedArrayModuleFixtures.cs. Lease counts use JavaScript-created buffers, as in the Uint8Array
// tests above.
public sealed partial class LeafReleaseModuleTests
{
  private const string KindsSetup =
      "globalThis.k = globalThis._expoDotnet.modules.TypedArrayKinds; " +
      "globalThis.err = f => { try { f(); return 'no error'; } catch (e) { return `${e.code}|${e.message}`; } }; true";

  private const string GuardMessage = "JavaScript cannot run while ArrayBuffer bytes are borrowed.";

  public static TheoryData<string, string, string, string> KindExtremes => new()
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

  // C# type, JS constructor of the value that crosses, a 16-byte view at offset 8 over `buf`, and an
  // empty view.
  public static TheoryData<string, string, string, string> ViewPositions => new()
  {
    { "Int8Array", "Int8Array", "new Int8Array(buf, 8, 16)", "new Int8Array(0)" },
    { "Uint8Array", "Uint8Array", "new Uint8Array(buf, 8, 16)", "new Uint8Array(0)" },
    { "Uint8ClampedArray", "Uint8ClampedArray", "new Uint8ClampedArray(buf, 8, 16)", "new Uint8ClampedArray(0)" },
    { "Int16Array", "Int16Array", "new Int16Array(buf, 8, 8)", "new Int16Array(0)" },
    { "Uint16Array", "Uint16Array", "new Uint16Array(buf, 8, 8)", "new Uint16Array(0)" },
    { "Int32Array", "Int32Array", "new Int32Array(buf, 8, 4)", "new Int32Array(0)" },
    { "Uint32Array", "Uint32Array", "new Uint32Array(buf, 8, 4)", "new Uint32Array(0)" },
    { "Float32Array", "Float32Array", "new Float32Array(buf, 8, 4)", "new Float32Array(0)" },
    { "Float64Array", "Float64Array", "new Float64Array(buf, 8, 2)", "new Float64Array(0)" },
    { "BigInt64Array", "BigInt64Array", "new BigInt64Array(buf, 8, 2)", "new BigInt64Array(0)" },
    { "BigUint64Array", "BigUint64Array", "new BigUint64Array(buf, 8, 2)", "new BigUint64Array(0)" },
    { "TypedArray", "Uint16Array", "new Uint16Array(buf, 8, 8)", "new Uint16Array(0)" },
    { "DataView", "DataView", "new DataView(buf, 8, 16)", "new DataView(new ArrayBuffer(0))" },
  };

  [Theory]
  [MemberData(nameof(KindExtremes))]
  public void EveryKindWritesInPlaceThroughABindingAndReleasesOnce(string kind, string max, string min, string zero)
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(KindsSetup);

    Assert.Equal(
        "true,true,true,true",
        ReadCounted(
            leaf,
            $"globalThis.v = new {kind}(4); k.writeExtremes{kind}(v); "
            + $"[v[0] === {max}, v[1] === {min}, v[2] === {zero}, v[3] === {zero}].join()",
            1));
  }

  [Theory]
  [MemberData(nameof(ViewPositions))]
  public async Task EveryViewTypeCrossesAsParameterReturnAsyncResultAndProperty(
      string type, string constructor, string view, string empty)
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(KindsSetup);
    leaf.Run($"globalThis.buf = new ArrayBuffer(32); globalThis.s = {view}; true");
    var check = string.Format(
        CultureInfo.InvariantCulture,
        "[r instanceof {0}, r !== s, r.buffer === buf, r.byteOffset, r.byteLength].join(':')",
        constructor);

    // A returned JavaScript-backed view shares the buffer and is a new object.
    Assert.Equal("true:true:true:8:16", ReadCounted(leaf, $"globalThis.r = k.echo{type}(s); {check}", 1));

    leaf.Fixture.ResetCounters();
    leaf.StartOutcome($"k.echo{type}Async(s)");
    await leaf.WaitForOutcomeAsync();
    leaf.Fixture.WaitUntilIdle();
    Assert.Equal("fulfilled", leaf.ReadString("__outcome.status"));
    Assert.Equal("true:true:true:8:16", leaf.ReadString($"globalThis.r = __outcome.value; {check}"));
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);

    Assert.Equal("null", ReadCounted(leaf, $"String(k.stored{type})", 0));
    // The stored copy pins the entry, as in Uint8ArrayReturnsAndPropertiesEncodeViews.
    Assert.Equal("true:true:true:8:16", ReadCounted(leaf, $"k.stored{type} = s; globalThis.r = k.stored{type}; {check}", 0));
    Assert.Equal("null", ReadCounted(leaf, $"k.stored{type} = null; String(k.stored{type})", 1));

    Assert.Equal(
        "true:0",
        leaf.ReadString($"globalThis.r = k.echo{type}({empty}); [r instanceof {constructor}, r.byteLength].join(':')"));
  }

  [Fact]
  public async Task SubViewsKindsAndNativeReturnsCrossAsDeclared()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(KindsSetup);

    Assert.Equal(
        "8:3:12:4:2,3,4",
        ReadCounted(leaf, "k.describeFloat32Array(new Float32Array(new Float32Array([0, 1, 2, 3, 4, 5, 6, 7]).buffer, 8, 3))", 1));

    var names = new[]
    {
      "Int8Array", "Uint8Array", "Uint8ClampedArray", "Int16Array", "Uint16Array", "Int32Array",
      "Uint32Array", "Float32Array", "Float64Array", "BigInt64Array", "BigUint64Array",
    };
    Assert.Equal(
        string.Join(",", names.Select(name => $"{name}:{name}")),
        leaf.ReadString($"[{string.Join(", ", names.Select(name => $"'{name}'"))}].map(n => k.kindOf(new globalThis[n](1))).join(',')"));

    Assert.Equal("true:1,-2", leaf.ReadString("globalThis.r = k.makeInt32Array(); [r instanceof Int32Array, Array.from(r).join(',')].join(':')"));
    Assert.Equal("true:1,65535", leaf.ReadString("globalThis.r = k.makeUint16AsTypedArray(); [r instanceof Uint16Array, Array.from(r).join(',')].join(':')"));
    Assert.Equal(
        "true:3:1,2,3",
        leaf.ReadString("globalThis.r = k.makeDataView(); [r instanceof DataView, r.byteLength, Array.from(new Uint8Array(r.buffer, r.byteOffset, r.byteLength)).join(',')].join(':')"));

    leaf.StartOutcome("k.makeFloat64ArrayAsync()");
    await leaf.WaitForOutcomeAsync();
    Assert.Equal(
        "fulfilled:true:1.5,2.5",
        leaf.ReadString("`${__outcome.status}:${__outcome.value instanceof Float64Array}:${Array.from(__outcome.value).join(',')}`"));
  }

  [Fact]
  public void WrongKindsAndOtherValuesFailWithCodedErrorsBeforeAuthoredCode()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(KindsSetup);
    TypedArrayKindsModule.Calls = 0;
    const string Mismatch = "ERR_TYPED_ARRAY_KIND_MISMATCH|";
    const string NotView = "ERR_NOT_TYPED_ARRAY|";
    const string F32 = "Expected a Float32Array, but got ";
    const string Range = " is not a whole number from 0 to 2147483647";
    const string Any = "Expected a typed array, such as a Uint8Array, but got ";

    var rows = new (string Call, string Expected)[]
    {
      ("k.fillFloat32Array(new Uint8Array(4))", Mismatch + F32 + "a Uint8Array"),
      ("k.fillFloat32Array(new Int16Array(2))", Mismatch + F32 + "an Int16Array"),
      ("k.fillFloat32Array(new DataView(new ArrayBuffer(4)))", Mismatch + F32 + "a DataView"),
      ("k.fillFloat32Array(new ArrayBuffer(8))", NotView + F32 + "an ArrayBuffer. Pass a view of the buffer, for example `new Float32Array(buffer)`"),
      ("k.fillFloat32Array({})", NotView + F32 + "another object"),
      ("k.fillFloat32Array([1, 2])", NotView + F32 + "another object"),
      ("k.fillFloat32Array(5)", NotView + F32 + "a number"),
      ("k.fillFloat32Array('x')", NotView + F32 + "a string"),
      ("k.fillFloat32Array(null)", NotView + F32 + "null"),
      ("k.fillFloat32Array(undefined)", NotView + F32 + "undefined"),
      ("k.fillFloat32Array(Symbol('x'))", NotView + F32 + "a symbol"),
      ("k.fillFloat32Array(5n)", NotView + F32 + "a bigint"),
      ("k.fillFloat32Array(Object.defineProperty(new Float32Array(2), 'buffer', { value: 5 }))", NotView + F32 + "a Float32Array whose buffer is not an ArrayBuffer"),
      ("k.fillFloat32Array(Object.defineProperty(new Float32Array(2), 'byteOffset', { value: 1.5 }))", NotView + F32 + "a Float32Array whose byteOffset" + Range),
      ("k.fillFloat32Array(Object.defineProperty(new Float32Array(2), 'byteLength', { value: -1 }))", NotView + F32 + "a Float32Array whose byteLength" + Range),
      ("k.fillFloat32Array(Object.defineProperty(new Float32Array(2), 'byteLength', { value: 2 ** 31 }))", NotView + F32 + "a Float32Array whose byteLength" + Range),
      ("k.takeAnyTypedArray(new DataView(new ArrayBuffer(4)))", Mismatch + Any + "a DataView"),
      ("k.takeAnyTypedArray(new ArrayBuffer(4))", NotView + Any + "an ArrayBuffer. Pass a view of the buffer, for example `new Uint8Array(buffer)`"),
      ("k.takeAnyTypedArray({ x: 1, y: 2 })", NotView + Any + "another object"),
      ("k.takeDataView(new Uint8Array(4))", Mismatch + "Expected a DataView, but got a Uint8Array"),
      ("k.takeDataView(new ArrayBuffer(4))", NotView + "Expected a DataView, but got an ArrayBuffer. Pass a view of the buffer, for example `new DataView(buffer)`"),
      ("k.fillUint8Array(new Int32Array(1))", Mismatch + "Expected a Uint8Array, but got an Int32Array"),
      ("k.fillUint8Array({})", NotView + "Expected a Uint8Array, but got another object"),
    };

    foreach (var (call, expected) in rows)
    {
      Assert.Equal(expected, ReadCounted(leaf, $"err(() => {call})", 0));
    }
    Assert.Equal(0, TypedArrayKindsModule.Calls);
  }

  // The bridge reads a symbol and a bigint as kind Undefined, so a nullable view decodes them to null,
  // as every nullable codec does.
  [Fact]
  public void NullableViewParameterPassesNullishSymbolAndBigIntAsNullAndRejectsTheRest()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(KindsSetup);
    string Call(string argument) =>
        ReadCounted(leaf, $"(() => {{ try {{ return 'ok:' + k.fillOptionalFloat32Array({argument}); }} catch (e) {{ return `${{e.code}}|${{e.message}}`; }} }})()", 0);

    Assert.Equal("ok:null", Call("null"));
    Assert.Equal("ok:null", Call("undefined"));
    Assert.Equal("ok:null", Call("Symbol('x')"));
    Assert.Equal("ok:null", Call("5n"));
    Assert.Equal("ERR_NOT_TYPED_ARRAY|Expected a Float32Array, but got another object", Call("{}"));
    Assert.Equal("ERR_NOT_TYPED_ARRAY|Expected a Float32Array, but got a number", Call("5"));
    Assert.Equal("ok:filled", ReadCounted(leaf, "'ok:' + k.fillOptionalFloat32Array(new Float32Array(2))", 1));
  }

  [Fact]
  public void JavaScriptCannotRunDuringAnElementBorrowAndRunsAfterIt()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run(KindsSetup);
    leaf.Run("globalThis.calls = 0; true");

    Assert.Equal(
        GuardMessage + "|ran:1|1",
        ReadCounted(leaf, "k.callInsideBorrow(new Float32Array(2), () => ++calls) + '|' + calls", 1));
    Assert.Equal("ran:2", leaf.ReadString("k.callInsideNativeBorrow(() => ++calls)"));
  }
}
