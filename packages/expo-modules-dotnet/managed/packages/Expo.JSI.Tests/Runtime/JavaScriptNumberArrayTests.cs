using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// The managed side of the entries for several numbers of an array, with a bridge that has the entries
// and with one that has not.
// @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
public sealed class JavaScriptNumberArrayTests
{
  private static HermesRuntimeFixture Create(bool batch)
  {
    var fixture = HermesRuntimeFixture.Create();
    fixture.SetBatchEntries(batch);
    return fixture;
  }

  [Theory]
  [InlineData(true, 0)]
  [InlineData(true, 1)]
  [InlineData(true, 64)]
  [InlineData(true, 200)]
  [InlineData(false, 0)]
  [InlineData(false, 200)]
  public void ANumberArrayHasEachNumber(bool batch, int length)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      var numbers = Enumerable.Range(0, length).Select(static x => x / 2.0).ToArray();
      using var created = runtime.CreateNumberArray(numbers);
      using var array = created.AsArray();
      Assert.Equal((uint)length, array.Length);
      for (uint index = 0; index < length; index++)
      {
        using var element = array.GetValue(index);
        Assert.Equal(numbers[index], element.AsDouble());
      }
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public void AReaderGivesTheNumbersAndTheElementThatEndedTheRead()
  {
    using var fixture = Create(batch: true);
    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("[1, 2, 'x', 4, 5]");
      using var owned = value.AsArray();
      var numbers = new double[5];
      Assert.True(new JavaScriptNumberReader(owned, JavaScriptSlotKind.Number).TryRead(0, numbers, out var count, out var stopped));
      Assert.Equal(2, count);
      using (stopped)
      {
        Assert.Equal("x", stopped?.AsString());
      }
      var scoped = new JavaScriptNumberReader(value.Ref.AsArray(), JavaScriptFieldKind.NumberInRange(0, 5));
      Assert.True(scoped.TryRead(3, numbers.AsSpan(0, 2), out count, out stopped));
      Assert.Equal(1, count);
      using (stopped)
      {
        Assert.Equal(5, stopped?.AsDouble());
      }
      Assert.True(scoped.TryRead(0, numbers.AsSpan(0, 2), out count, out stopped));
      Assert.Equal((2, null), (count, stopped));
      Assert.Equal([1, 2], numbers[..2]);
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public void AReaderReadsNothingWithoutTheEntry()
  {
    using var fixture = Create(batch: false);
    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("Object.defineProperty([0], 0, { get() { throw new Error('read'); } })");
      using var array = value.AsArray();
      Assert.False(new JavaScriptNumberReader(array, JavaScriptSlotKind.Number)
          .TryRead(0, new double[1], out var count, out var stopped));
      Assert.Equal((0, null), (count, stopped));
      return true;
    });
  }

  // Null and undefined have no number, so a reader could not give them.
  [Fact]
  public void AReaderAcceptsOnlyAKindOfNumbers()
  {
    using var fixture = Create(batch: true);
    fixture.Runtime.Execute(runtime =>
    {
      using var array = runtime.CreateArray();
      foreach (var kind in new JavaScriptFieldKind[]
      {
        JavaScriptSlotKind.Value, JavaScriptSlotKind.Bool, JavaScriptSlotKind.Number | JavaScriptSlotKind.AcceptsNull,
      })
      {
        Assert.False(kind.IsNumber);
        Assert.Throws<ArgumentException>(() => _ = new JavaScriptNumberReader(array, kind));
      }
      return true;
    });
  }

  // A getter or a setter could change the borrowed buffer, as each element access could.
  // @ref docs/specs/managed-jsi-wrappers.md "Low-Level ArrayBuffer Wrappers"
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void AnArrayCannotCrossWhileBytesAreBorrowed(bool batch)
  {
    using var fixture = Create(batch);
    fixture.Runtime.Execute(runtime =>
    {
      using var array = runtime.CreateArray(1);
      using var bufferValue = fixture.Evaluate("new ArrayBuffer(4)");
      using var buffer = bufferValue.AsArrayBuffer();
      buffer.WithBytes(_ =>
      {
        var read = Assert.Throws<InvalidOperationException>(() =>
            new JavaScriptNumberReader(array, JavaScriptSlotKind.Number).TryRead(0, new double[1], out var _, out var _));
        Assert.Contains("borrowed", read.Message, StringComparison.Ordinal);
        var write = Assert.Throws<InvalidOperationException>(() => runtime.CreateNumberArray([1]));
        Assert.Contains("borrowed", write.Message, StringComparison.Ordinal);
      });
      return true;
    });
  }
}
