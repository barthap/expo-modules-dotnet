using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

// The typed array and DataView codecs probe against the prototype cache of the runtime context they
// receive. The owned-handle counters of the testhost show when a decode reads the globals.
public sealed class TypedArrayCodecContextTests
{
  private static IDisposable Decode(
      string codec, JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) => codec switch
      {
        "Int8Array" => Int8ArrayCodec.Decode(value, runtime, context),
        "Float32Array" => Float32ArrayCodec.Decode(value, runtime, context),
        "TypedArray" => TypedArrayCodec.Decode(value, runtime, context),
        "DataView" => DataViewCodec.Decode(value, runtime, context),
        _ => throw new ArgumentOutOfRangeException(nameof(codec)),
      };

  // The owned handles that one decode creates. The source is evaluated before the counters are reset.
  private static (uint Linked, uint Unlinked) CountDecode(
      HermesRuntimeFixture fixture, DotnetRuntimeContext context, string codec, string source) =>
      fixture.Runtime.Execute(runtime =>
      {
        using var value = fixture.Evaluate(source, "context-count.js");
        fixture.ResetCounters();
        using (Decode(codec, value.Ref, runtime, context))
        {
        }
        return (fixture.Counters.OwnedValuesCreatedLinked, fixture.Counters.OwnedValuesCreatedUnlinked);
      });

  private static DotnetRuntimeContext CreateContext(HermesRuntimeFixture fixture) =>
      fixture.Runtime.Execute(runtime => CodecTestContext.Create(runtime));

  private static void DisposeContext(HermesRuntimeFixture fixture, DotnetRuntimeContext context)
  {
    fixture.Runtime.Execute(_ =>
    {
      context.Dispose();
      return 0;
    });
    fixture.WaitUntilIdle();
  }

  [Fact]
  public void OnlyTheFirstDecodeWithAContextReadsTheGlobals()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    try
    {
      var first = CountDecode(fixture, context, "Float32Array", "new Float32Array(2)");
      var second = CountDecode(fixture, context, "Float32Array", "new Float32Array(2)");
      var third = CountDecode(fixture, context, "Float32Array", "new Float32Array(2)");

      Assert.True(first.Linked > second.Linked, $"first {first}, second {second}");
      Assert.Equal(second, third);
    }
    finally
    {
      DisposeContext(fixture, context);
    }
  }

  // After the first decode, one more kind probe is one isPrototypeOf call. CallWithThis clones the
  // receiver and the argument (2 linked handles) and returns a bool (1 unlinked handle). A
  // TypedArray decode of an Int8Array runs the %TypedArray% pre-check and one kind probe, and an
  // Int8ArrayCodec decode runs one kind probe; both retain the candidate once and read the same view
  // fields, so they differ by one probe. BigUint64Array is the eleventh kind, ten probes after
  // Int8Array. A probe that read a global or a property would add more.
  [Fact]
  public void ACachedProbeIsOneIsPrototypeOfCall()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    try
    {
      CountDecode(fixture, context, "Float32Array", "new Float32Array(2)");
      var int8 = CountDecode(fixture, context, "Int8Array", "new Int8Array(2)");
      var anyInt8 = CountDecode(fixture, context, "TypedArray", "new Int8Array(2)");
      var anyLast = CountDecode(fixture, context, "TypedArray", "new BigUint64Array(2)");

      Assert.Equal((2u, 1u), (anyInt8.Linked - int8.Linked, anyInt8.Unlinked - int8.Unlinked));
      Assert.Equal((20u, 10u), (anyLast.Linked - anyInt8.Linked, anyLast.Unlinked - anyInt8.Unlinked));
    }
    finally
    {
      DisposeContext(fixture, context);
    }
  }

  [Fact]
  public void EachContextReadsTheGlobalsOnce()
  {
    using var first = HermesRuntimeFixture.Create();
    using var second = HermesRuntimeFixture.Create();
    var a = CreateContext(first);
    var b = CreateContext(first);
    var c = CreateContext(second);
    try
    {
      var firstA = CountDecode(first, a, "Float32Array", "new Float32Array(2)");
      var steadyA = CountDecode(first, a, "Float32Array", "new Float32Array(2)");
      var firstB = CountDecode(first, b, "Float32Array", "new Float32Array(2)");
      var firstC = CountDecode(second, c, "Float32Array", "new Float32Array(2)");

      Assert.True(firstA.Linked > steadyA.Linked, $"first {firstA}, steady {steadyA}");
      Assert.Equal(firstA, firstB);
      Assert.Equal(firstA, firstC);

      DisposeContext(first, b);
      DisposeContext(second, c);
      Assert.Equal(steadyA, CountDecode(first, a, "Float32Array", "new Float32Array(2)"));
    }
    finally
    {
      DisposeContext(first, a);
      DisposeContext(first, b);
      DisposeContext(second, c);
    }
  }

  // The cache reads the globals at the first decode. Encode reads the global constructor on
  // each call.
  [Fact]
  public void AGlobalChangedAfterTheFirstDecodeIsNotSeen()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    try
    {
      fixture.Runtime.Execute(runtime =>
      {
        using var floats = fixture.Evaluate(
            "globalThis.big = new BigUint64Array(1); globalThis.savedBig = BigUint64Array; "
            + "globalThis.BigUint64Array = undefined; globalThis.f = new Float32Array(2); f",
            "context-snapshot.js");
        using (Float32ArrayCodec.Decode(floats.Ref, runtime, context))
        {
        }

        fixture.Evaluate(
            "globalThis.BigUint64Array = savedBig; globalThis.Float32Array = undefined; true",
            "context-change.js").Dispose();

        using (var view = Float32ArrayCodec.Decode(floats.Ref, runtime, context))
        {
          Assert.Equal(2, view.Length);
          var encodeError = Assert.Throws<InvalidOperationException>(
              () => Float32ArrayCodec.Encode(view, runtime, context));
          Assert.Equal("The JavaScript runtime has no global Float32Array constructor.", encodeError.Message);
        }
        using (var any = TypedArrayCodec.Decode(floats.Ref, runtime, context))
        {
          Assert.IsType<Float32Array>(any);
        }
        using var big = fixture.Evaluate("big", "context-big.js");
        var rejected = Assert.Throws<NotTypedArrayException>(
            () => BigUint64ArrayCodec.Decode(big.Ref, runtime, context));
        Assert.Equal("Expected a BigUint64Array, but got another object", rejected.Message);
        return 0;
      });
    }
    finally
    {
      DisposeContext(fixture, context);
    }
  }

  // A typed-array decode needs a live context, as a shared-object decode does. It fails before it
  // runs JavaScript, so it takes no lease.
  [Fact]
  public void ANullOrDisposedContextIsRejectedBeforeALease()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var context = CreateContext(fixture);
    DisposeContext(fixture, context);
    fixture.ResetCounters();

    fixture.Runtime.Execute(runtime =>
    {
      using var floats = fixture.Evaluate("new Float32Array(2)", "context-null.js");
      using var view = fixture.Evaluate("new DataView(new ArrayBuffer(2))", "context-null-view.js");
      Assert.Throws<ArgumentNullException>(() => Float32ArrayCodec.Decode(floats.Ref, runtime, null!));
      Assert.Throws<ArgumentNullException>(() => TypedArrayCodec.Decode(floats.Ref, runtime, null!));
      Assert.Throws<ArgumentNullException>(() => DataViewCodec.Decode(view.Ref, runtime, null!));
      Assert.Throws<ObjectDisposedException>(() => Float32ArrayCodec.Decode(floats.Ref, runtime, context));
      Assert.Throws<ObjectDisposedException>(() => TypedArrayCodec.Decode(floats.Ref, runtime, context));
      Assert.Throws<ObjectDisposedException>(() => DataViewCodec.Decode(view.Ref, runtime, context));
      return 0;
    });
    fixture.WaitUntilIdle();

    Assert.Equal(0u, fixture.Counters.LongLivedArrayBuffersReleased);
    // A lease that a failed decode retained and never released stays in the long-lived collection.
    Assert.Equal(0u, fixture.Counters.LongLivedObjectsRemaining);
  }
}
