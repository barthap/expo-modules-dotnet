using System;
using System.Collections.Generic;
using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Codecs;

public sealed class NullableReferenceCodecTests
{
  [Theory]
  [InlineData("null")]
  [InlineData("undefined")]
  public void DecodeReturnsNullForNullishInputWithoutCallingInnerCodec(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var nullish = fixture.Evaluate(expression, "nullable-reference-decode-nullish.js");

      // ThrowingStringCodec fails on every call, so a decode that reached the inner codec would
      // throw instead of returning null. That is what keeps the non-nullable codec strict.
      Assert.Null(NullableReferenceCodec<string, ThrowingStringCodec>.Decode(nullish.Ref, runtime, CodecTestContext.Unused));
      Assert.Null(NullableReferenceCodec<string, ThrowingStringCodec>.Decode(nullish, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  [Fact]
  public void DecodeDelegatesNonNullValueToInnerCodec()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("'kept'", "nullable-reference-decode-value.js");

      Assert.Equal("kept", NullableReferenceCodec<string, StringCodec>.Decode(value.Ref, runtime, CodecTestContext.Unused));
      Assert.Equal("kept", NullableReferenceCodec<string, StringCodec>.Decode(value, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  [Fact]
  public void EncodeProducesJavaScriptNullForManagedNull()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var encoded = NullableReferenceCodec<string, ThrowingStringCodec>.Encode(null, runtime, CodecTestContext.Unused);

      Assert.Equal(JavaScriptValueKind.Null, encoded.Kind);
      return true;
    });
  }

  [Fact]
  public void EncodeDelegatesNonNullValueToInnerCodec()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var encoded = NullableReferenceCodec<string, StringCodec>.Encode("kept", runtime, CodecTestContext.Unused);

      Assert.Equal(JavaScriptValueKind.String, encoded.Kind);
      Assert.Equal("kept", encoded.AsString());
      return true;
    });
  }

  [Fact]
  public void ByteArrayCodecComposesThroughTheNullableReferenceWrapper()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var nullish = fixture.Evaluate("null", "nullable-byte-array-null.js");
      using var buffer = fixture.Evaluate(
          "new Uint8Array([1, 2, 3]).buffer",
          "nullable-byte-array-value.js"
      );

      Assert.Null(NullableReferenceCodec<byte[], ByteArrayCodec>.Decode(nullish.Ref, runtime, CodecTestContext.Unused));
      Assert.Equal(
          new byte[] { 1, 2, 3 },
          NullableReferenceCodec<byte[], ByteArrayCodec>.Decode(buffer.Ref, runtime, CodecTestContext.Unused)
      );

      using var encodedNull = NullableReferenceCodec<byte[], ByteArrayCodec>.Encode(null, runtime, CodecTestContext.Unused);
      Assert.Equal(JavaScriptValueKind.Null, encodedNull.Kind);

      using var encodedValue = NullableReferenceCodec<byte[], ByteArrayCodec>.Encode(
          new byte[] { 4, 5 },
          runtime,
          CodecTestContext.Unused
      );
      Assert.Equal(new byte[] { 4, 5 }, ByteArrayCodec.Decode(encodedValue, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  [Theory]
  [InlineData("null")]
  [InlineData("undefined")]
  public void NullableReadOnlyListCodecDecodesNullishContainerAsNull(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var nullish = fixture.Evaluate(expression, "nullable-list-container-nullish.js");

      Assert.Null(NullableReadOnlyListCodec<string, StringCodec>.Decode(nullish.Ref, runtime, CodecTestContext.Unused));
      Assert.Null(NullableReadOnlyListCodec<string, StringCodec>.Decode(nullish, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  [Fact]
  public void NullableReadOnlyListCodecRoundTripsContainersAndNullableElements()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var values = fixture.Evaluate(
          "['one', null, 'two']",
          "nullable-list-elements.js"
      );

      var decoded = NullableReadOnlyListCodec<string?, NullableReferenceCodec<string, StringCodec>>
          .Decode(values.Ref, runtime, CodecTestContext.Unused);
      Assert.Equal(new[] { "one", null, "two" }, decoded);

      using var encodedNull =
          NullableReadOnlyListCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Encode(null, runtime, CodecTestContext.Unused);
      Assert.Equal(JavaScriptValueKind.Null, encodedNull.Kind);

      using var encoded =
          NullableReadOnlyListCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Encode(new[] { "one", null }, runtime, CodecTestContext.Unused);
      using var global = runtime.Global();
      global.SetProperty("nullableListRoundTrip", encoded);
      using var shape = fixture.Evaluate(
          "nullableListRoundTrip.map((item) => item === null ? 'null' : item).join(',')",
          "nullable-list-encoded.js"
      );
      Assert.Equal("one,null", shape.AsString());
      return true;
    });
  }

  [Theory]
  [InlineData("null")]
  [InlineData("undefined")]
  public void NullableDictionaryCodecsDecodeNullishContainerAsNull(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var nullish = fixture.Evaluate(expression, "nullable-dictionary-container-nullish.js");

      Assert.Null(NullableDictionaryCodec<string, StringCodec>.Decode(nullish.Ref, runtime, CodecTestContext.Unused));
      Assert.Null(NullableDictionaryCodec<string, StringCodec>.Decode(nullish, runtime, CodecTestContext.Unused));
      Assert.Null(NullableReadOnlyDictionaryCodec<string, StringCodec>.Decode(nullish.Ref, runtime, CodecTestContext.Unused));
      Assert.Null(NullableReadOnlyDictionaryCodec<string, StringCodec>.Decode(nullish, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  [Fact]
  public void NullableDictionaryCodecRoundTripsContainersAndNullableValues()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var values = fixture.Evaluate(
          "({ kept: 'one', missing: null })",
          "nullable-dictionary-values.js"
      );

      var decoded = NullableDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>
          .Decode(values.Ref, runtime, CodecTestContext.Unused);
      Assert.NotNull(decoded);
      Assert.Equal("one", decoded["kept"]);
      Assert.Null(decoded["missing"]);

      using var encodedNull =
          NullableDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Encode(null, runtime, CodecTestContext.Unused);
      Assert.Equal(JavaScriptValueKind.Null, encodedNull.Kind);

      using var encoded =
          NullableDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Encode(
                  new Dictionary<string, string?>(StringComparer.Ordinal)
                  {
                    ["kept"] = "one",
                    ["missing"] = null,
                  },
                  runtime,
                  CodecTestContext.Unused
              );
      using var global = runtime.Global();
      global.SetProperty("nullableDictionaryRoundTrip", encoded);
      using var shape = fixture.Evaluate(
          "[nullableDictionaryRoundTrip.kept, nullableDictionaryRoundTrip.missing === null].join(':')",
          "nullable-dictionary-encoded.js"
      );
      Assert.Equal("one:true", shape.AsString());
      return true;
    });
  }

  [Fact]
  public void NullableReadOnlyDictionaryCodecRoundTripsContainersAndNullableValues()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var values = fixture.Evaluate(
          "({ kept: 'one', missing: undefined })",
          "nullable-read-only-dictionary-values.js"
      );

      var decoded =
          NullableReadOnlyDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Decode(values.Ref, runtime, CodecTestContext.Unused);
      Assert.NotNull(decoded);
      Assert.Equal("one", decoded["kept"]);
      Assert.Null(decoded["missing"]);

      using var encodedNull =
          NullableReadOnlyDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Encode(null, runtime, CodecTestContext.Unused);
      Assert.Equal(JavaScriptValueKind.Null, encodedNull.Kind);

      using var encoded =
          NullableReadOnlyDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>
              .Encode(
                  new Dictionary<string, string?>(StringComparer.Ordinal) { ["missing"] = null },
                  runtime,
                  CodecTestContext.Unused
              );
      using var global = runtime.Global();
      global.SetProperty("nullableReadOnlyDictionaryRoundTrip", encoded);
      using var shape = fixture.Evaluate(
          "nullableReadOnlyDictionaryRoundTrip.missing === null",
          "nullable-read-only-dictionary-encoded.js"
      );
      Assert.True(shape.AsBool());
      return true;
    });
  }

  [Fact]
  public void NestedNullableContainersComposeWithoutLosingNulls()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var values = fixture.Evaluate(
          "[['one'], null]",
          "nullable-nested-container.js"
      );

      var decoded = NullableReadOnlyListCodec<
          IReadOnlyList<string>?,
          NullableReadOnlyListCodec<string, StringCodec>>.Decode(values.Ref, runtime, CodecTestContext.Unused);
      Assert.NotNull(decoded);
      Assert.Equal(2, decoded.Count);
      Assert.Equal(new[] { "one" }, decoded[0]);
      Assert.Null(decoded[1]);
      return true;
    });
  }

  // Every nullable typed array and DataView codec decodes null and undefined to null.
  [Theory]
  [InlineData("null")]
  [InlineData("undefined")]
  public void TypedArrayAndDataViewNullablesDecodeNullishToNull(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(expression, "nullable-typed-array.js");
      var c = CodecTestContext.Unused;
      Assert.Null(NullableReferenceCodec<Int8Array, Int8ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Uint8Array, Uint8ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Uint8ClampedArray, Uint8ClampedArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Int16Array, Int16ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Uint16Array, Uint16ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Int32Array, Int32ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Uint32Array, Uint32ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Float32Array, Float32ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<Float64Array, Float64ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<BigInt64Array, BigInt64ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<BigUint64Array, BigUint64ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<TypedArray, TypedArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Null(NullableReferenceCodec<DataView, DataViewCodec>.Decode(value.Ref, runtime, c));
      return true;
    });
  }

  // A symbol and a bigint are not nullish, so a nullable typed array or DataView passes them to the
  // inner codec, which rejects them and names them.
  [Theory]
  [InlineData("Symbol('x')", "a symbol")]
  [InlineData("5n", "a bigint")]
  public void TypedArrayAndDataViewNullablesRejectSymbolAndBigInt(string expression, string received)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = CodecTestContext.Create(runtime);
      using var value = fixture.Evaluate(expression, "nullable-typed-array-symbol.js");
      var c = context;

      var view = Assert.Throws<NotTypedArrayException>(
          () => NullableReferenceCodec<Float32Array, Float32ArrayCodec>.Decode(value.Ref, runtime, c));
      Assert.Equal($"Expected a Float32Array, but got {received}", view.Message);
      var dataView = Assert.Throws<NotTypedArrayException>(
          () => NullableReferenceCodec<DataView, DataViewCodec>.Decode(value.Ref, runtime, c));
      Assert.Equal($"Expected a DataView, but got {received}", dataView.Message);
      return true;
    });
  }

  /// <summary>Fails on every conversion so a delegating call is impossible to miss.</summary>
  private readonly struct ThrowingStringCodec : IJavaScriptCodec<string>
  {
    public static string Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
        throw new InvalidOperationException("The inner codec must not run for nullish input.");

    public static string Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
        throw new InvalidOperationException("The inner codec must not run for nullish input.");

    public static JavaScriptValue Encode(string value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
        throw new InvalidOperationException("The inner codec must not run for a null value.");
  }
}
