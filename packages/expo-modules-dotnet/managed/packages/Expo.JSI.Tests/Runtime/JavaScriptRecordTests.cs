using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// Each test runs with one entry for several fields, and with a bridge that has no such entry. The
// result must be the same.
// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
public sealed class JavaScriptRecordTests
{
  private static readonly JavaScriptRecordSchema Texts = new(
      new JavaScriptRecordField("a", JavaScriptSlotKind.String),
      new JavaScriptRecordField("b", JavaScriptSlotKind.String),
      new JavaScriptRecordField("c", JavaScriptSlotKind.String));

  private static readonly JavaScriptRecordSchema Mixed = new(
      new JavaScriptRecordField("a", JavaScriptSlotKind.Number),
      new JavaScriptRecordField("b", JavaScriptSlotKind.Value),
      new JavaScriptRecordField("c", JavaScriptSlotKind.Bool | JavaScriptSlotKind.AcceptsNull));

  private static HermesRuntimeFixture Create(bool batch)
  {
    var fixture = HermesRuntimeFixture.Create();
    fixture.SetBatchEntries(batch);
    return fixture;
  }

  private static string[] ReadTexts(JavaScriptRuntime runtime, JavaScriptValue value)
  {
    Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[3];
    Span<byte> text = stackalloc byte[JavaScriptRecordSchema.TextCapacity];
    var reader = new JavaScriptRecordReader(Texts, value.Ref, runtime, slots, text);
    try
    {
      var texts = new string[3];
      for (uint index = 0; index < 3; index++)
      {
        texts[index] = reader.Read(index).GetString(index);
      }
      return texts;
    }
    finally
    {
      reader.Dispose();
    }
  }

  private static JavaScriptValue WriteTexts(JavaScriptRuntime runtime, params string[] texts)
  {
    Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[3];
    Span<byte> text = stackalloc byte[JavaScriptRecordSchema.TextCapacity];
    var writer = new JavaScriptRecordWriter(Texts, runtime, slots, text);
    try
    {
      foreach (var value in texts)
      {
        writer.Add(JavaScriptResult.FromString(value));
      }
      return writer.Finish();
    }
    finally
    {
      writer.Dispose();
    }
  }

  // The memory for text has 512 bytes. Text around this size, in one field or in all of them, must not
  // be cut or mixed with the text of another field.
  [Theory]
  [InlineData(true, 0, 0, 0)]
  [InlineData(true, 1, 511, 0)]
  [InlineData(true, 512, 1, 512)]
  [InlineData(true, 511, 1, 1)]
  [InlineData(true, 513, 1, 511)]
  [InlineData(true, 1, 5000, 1)]
  [InlineData(true, 300, 300, 300)]
  [InlineData(false, 1, 5000, 512)]
  public void TextOfEachSizeCrosses(bool batch, int first, int second, int third)
  {
    using var fixture = Create(batch);
    // Two bytes for each character except the first one, so the limit is inside of a character.
    static string Text(char start, int bytes) =>
        bytes == 0 ? string.Empty : start + new string('\u00e9', (bytes - 1) / 2) + (bytes % 2 == 0 ? "z" : string.Empty);
    var texts = new[] { Text('a', first), Text('b', second), Text('c', third) };
    fixture.Runtime.Execute(runtime =>
    {
      using var written = WriteTexts(runtime, texts);
      using var target = written.AsObject();
      using (var a = target.GetProperty("a"))
      using (var b = target.GetProperty("b"))
      using (var c = target.GetProperty("c"))
      {
        Assert.Equal(texts, new[] { a.AsString(), b.AsString(), c.AsString() });
      }
      Assert.Equal(texts, ReadTexts(runtime, written));
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The writer owns each value that it gets, and gives the object once.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void TheWriterReleasesItsValues(bool batch)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[3];
      var writer = new JavaScriptRecordWriter(Mixed, runtime, slots, default);
      try
      {
        writer.Add(JavaScriptResult.FromValue(fixture.Evaluate("({ n: 1 })")));
        writer.Add(JavaScriptResult.FromValue(fixture.Evaluate("({ n: 2 })")));
        writer.Add(JavaScriptResult.FromBool(true));
        using var written = writer.Finish();
        Assert.Equal(1u, fixture.Counters.OwnedValuesTracked);
        using var global = runtime.Global();
        global.SetProperty("written", written);
      }
      finally
      {
        writer.Dispose();
      }
      using var json = fixture.Evaluate("JSON.stringify(written)");
      Assert.Equal("{\"a\":{\"n\":1},\"b\":{\"n\":2},\"c\":true}", json.AsString());
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // An encode that throws leaves the writer without Finish.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void AnUnfinishedWriterReleasesItsObjectAndItsValue(bool batch)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[3];
      var writer = new JavaScriptRecordWriter(Mixed, runtime, slots, default);
      writer.Add(JavaScriptResult.FromNumber(1));
      writer.Flush();
      writer.Add(JavaScriptResult.FromValue(fixture.Evaluate("({})")));
      Assert.Equal(2u, fixture.Counters.OwnedValuesTracked);
      writer.Dispose();
      Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
      return true;
    });
  }

  [Fact]
  public void AWriterGivesNoObjectWithoutAllFields()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Assert.Throws<ArgumentOutOfRangeException>(() => WriteTexts(runtime, "a", "b"));
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // Each handle that a read gives is released before the next read, and at the end.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void TheReaderReleasesEachValue(bool batch)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      using var target = fixture.Evaluate("({ a: 'text', b: {}, c: [] })");
      runtime.Execute(nested =>
      {
        Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[3];
        var reader = new JavaScriptRecordReader(Mixed, target.Ref, nested, slots, default);
        for (uint index = 0; index < 3; index++)
        {
          Assert.NotEqual(JavaScriptValueKind.Undefined, reader.Read(index).GetValue(index).Kind);
          // The target, the value of the field, and without the entry the object of the single reads.
          Assert.Equal(batch ? 2u : 3u, fixture.Counters.OwnedValuesTracked);
        }
        reader.Dispose();
        return true;
      });
      Assert.Equal(1u, fixture.Counters.OwnedValuesTracked);
      return true;
    });
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void ReadsAreInTheOrderOfTheFields(bool batch)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      using var target = fixture.Evaluate("({ a: 1, b: 2, c: null })");
      Assert.Throws<ArgumentOutOfRangeException>(() =>
      {
        Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[3];
        var reader = new JavaScriptRecordReader(Mixed, target.Ref, runtime, slots, default);
        reader.Read(1);
      });
      Assert.Throws<ArgumentOutOfRangeException>(() =>
      {
        Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[2];
        _ = new JavaScriptRecordReader(Mixed, target.Ref, runtime, slots, default);
      });
      return true;
    });
  }

  // A getter or a setter could change the borrowed buffer, as each property access could.
  // @ref docs/specs/managed-jsi-wrappers.md "Low-Level ArrayBuffer Wrappers"
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void ARecordCannotCrossWhileBytesAreBorrowed(bool batch)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      using var target = fixture.Evaluate("({ a: '', b: '', c: '' })");
      using var bufferValue = fixture.Evaluate("new ArrayBuffer(4)");
      using var buffer = bufferValue.AsArrayBuffer();
      buffer.WithBytes(_ =>
      {
        var read = Assert.Throws<InvalidOperationException>(() => ReadTexts(runtime, target));
        Assert.Contains("borrowed", read.Message, StringComparison.Ordinal);
        var write = Assert.Throws<InvalidOperationException>(() => WriteTexts(runtime, "a", "b", "c"));
        Assert.Contains("borrowed", write.Message, StringComparison.Ordinal);
      });
      return true;
    });
  }

  // The bridge rejects a field without a kind. The record still crosses, one property after the other.
  [Fact]
  public void ASchemaThatTheBridgeRejectsStillWorks()
  {
    var schema = new JavaScriptRecordSchema(new JavaScriptRecordField("a", default));
    using var fixture = Create(batch: true);
    fixture.Runtime.Execute(runtime =>
    {
      for (var count = 0; count < 2; count++)
      {
        Span<JavaScriptRecordSlot> slots = stackalloc JavaScriptRecordSlot[1];
        var writer = new JavaScriptRecordWriter(schema, runtime, slots, default);
        writer.Add(JavaScriptResult.FromNumber(5));
        using var written = writer.Finish();
        writer.Dispose();
        var reader = new JavaScriptRecordReader(schema, written.Ref, runtime, slots, default);
        Assert.Equal(5, reader.Read(0).GetDouble(0));
        reader.Dispose();
      }
      return true;
    });
    Assert.Equal(0u, fixture.Counters.PropertyNamesCreated);
  }

  // All threads use one id, so a runtime keeps the names of a schema once.
  [Fact]
  public async Task ASchemaRegistersOnSeveralThreads()
  {
    var schema = new JavaScriptRecordSchema(new JavaScriptRecordField("a", JavaScriptSlotKind.Number));
    using var fixture = HermesRuntimeFixture.Create();
    var context = fixture.Runtime.Context;
    using var start = new Barrier(8);
    var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
        () =>
        {
          start.SignalAndWait(TestContext.Current.CancellationToken);
          return schema.GetId(context);
        },
        TestContext.Current.CancellationToken,
        TaskCreationOptions.LongRunning,
        TaskScheduler.Default)));
    Assert.NotEqual(0u, ids[0]);
    Assert.Single(ids.Distinct());
  }
}
