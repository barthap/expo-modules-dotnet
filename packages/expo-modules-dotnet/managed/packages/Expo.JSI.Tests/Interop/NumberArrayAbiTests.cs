using Expo.JSI.Interop;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Interop;

// The native side of the entries for several numbers of an array, with raw calls.
// @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
public sealed unsafe class NumberArrayAbiTests
{
  // `logged` makes an array whose getters write their index to `log`.
  private const string Logging =
      "globalThis.log = []; globalThis.logged = (values) => { const array = []; " +
      "values.forEach((value, index) => Object.defineProperty(array, index, " +
      "{ get() { log.push(index); return value; } })); return array; }; undefined";

  private static HermesRuntimeFixture Create()
  {
    var fixture = HermesRuntimeFixture.Create();
    fixture.SetBatchEntries(true);
    Run(fixture, () =>
    {
      fixture.Evaluate(Logging).Dispose();
      return true;
    });
    return fixture;
  }

  private static T Run<T>(HermesRuntimeFixture fixture, Func<T> body) => fixture.Runtime.Execute(_ => body());

  // The numbers that one entry read, and the kind of the element that ended the read.
  private static string Read(
      HermesRuntimeFixture fixture, string source, uint first, int count, (double Min, double End)? range = null)
  {
    using var array = fixture.Evaluate(source);
    var values = new double[count];
    var limits = new ExpoJsiNumberRange { Min = range?.Min ?? 0, End = range?.End ?? 0 };
    var status = fixture.ReadArrayNumbersRaw(
        array.Handle, first, range is null ? null : &limits, values, out var read, out var stopped, out var error);
    if (status != ExpoJsiFieldsStatus.Ok)
    {
      Assert.Equal(0, stopped);
      return $"{status}:{error.Code}:{error.GetMessageAndRelease()}";
    }
    var numbers = string.Join(',', values.Take((int)read));
    if (stopped == 0)
    {
      Assert.Equal((uint)count, read);
      return numbers;
    }
    using var element = JavaScriptValue.FromOwnedHandle(fixture.Runtime.Context, stopped);
    return $"{numbers};{element.Kind}";
  }

  private static string Log(HermesRuntimeFixture fixture)
  {
    using var log = fixture.Evaluate("log.splice(0).join(',')");
    return log.AsString();
  }

  [Theory]
  [InlineData("[1, 2.5, 3]", "1,2.5,3", "0,1,2")]
  [InlineData("[1, 'x', 3]", "1;String", "0,1")]
  [InlineData("[null, 2, 3]", ";Null", "0")]
  [InlineData("[1, 2, undefined]", "1,2;Undefined", "0,1,2")]
  [InlineData("[NaN, Infinity, 3]", "NaN,Infinity,3", "0,1,2")]
  public void AReadStopsAfterAnElementThatIsNotANumber(string values, string expected, string getters)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      Assert.Equal(expected.Replace("Infinity", "\u221E", StringComparison.Ordinal), Read(fixture, $"logged({values})", 0, 3)
          .Replace("Infinity", "\u221E", StringComparison.Ordinal));
      Assert.Equal(getters, Log(fixture));
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  // The bridge compares the integer part, so managed code never gets a number that it rejects.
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
      var result = Read(fixture, $"logged([1, {number}, 2])", 0, 3, (0, 256));
      Assert.Equal(plain, result.EndsWith(",2", StringComparison.Ordinal));
      Assert.Equal(plain, result != "1;Number");
      Assert.Equal(plain ? "0,1,2" : "0,1", Log(fixture));
      return true;
    });
  }

  [Fact]
  public void AReadStartsAtItsFirstIndex()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      Assert.Equal("2,3", Read(fixture, "logged([1, 2, 3, 4])", 1, 2));
      Assert.Equal("1,2", Log(fixture));
      Assert.Equal("4", Read(fixture, "logged([1, 2, 3, 4])", 3, 1));
      return true;
    });
  }

  // A failed entry gives no handle and has the code of the entry for one element.
  [Theory]
  [InlineData("({ length: 1, 0: 1 })", "Failed:80:Value is not an array.")]
  [InlineData("new Float64Array(1)", "Failed:80:Value is not an array.")]
  [InlineData("1", "Unavailable:0:")]
  [InlineData("'text'", "Unavailable:0:")]
  [InlineData("[1, ,].map(String) && Object.defineProperty([0], 0, { get() { throw new Error('the getter failed'); } })", "Failed:1000:the getter failed")]
  public void AValueThatIsNotAnArrayOfNumbersIsAnError(string source, string expected)
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      Assert.Equal(expected, Read(fixture, source, 0, 1));
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }

  [Fact]
  public void AnInvalidOutputOrRangeIsAnError()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      // An empty span is a null pointer.
      Assert.Equal("Failed:201:Number array output is null.", Read(fixture, "[1]", 0, 0));
      Assert.Equal("Failed:202:Number array range is invalid.", Read(fixture, "[1]", uint.MaxValue, 1));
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
    using var array = Run(fixture, () => fixture.Evaluate("logged([1])"));
    bool Use()
    {
      var values = new double[1];
      Assert.Equal(
          ExpoJsiFieldsStatus.Unavailable,
          fixture.ReadArrayNumbersRaw(array.Handle, 0, null, values, out var count, out var stopped, out _));
      Assert.Equal((0u, 0), (count, stopped));
      Assert.Equal(ExpoJsiFieldsStatus.Unavailable, fixture.CreateArrayFromNumbersRaw(values, out var created, out _));
      Assert.Equal(0, created);
      return true;
    }

    _ = inOtherRuntime ? Run(other, Use) : Use();
    Assert.Equal(string.Empty, Run(fixture, () => Log(fixture)));
  }

  [Fact]
  public void TheEntriesAreUnavailableAfterTheEndOfTheRuntime()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      using var array = fixture.Evaluate("[1]");
      fixture.PrepareRuntimeForInvalidation();
      var values = new double[1];
      Assert.Equal(
          ExpoJsiFieldsStatus.Unavailable,
          fixture.ReadArrayNumbersRaw(array.Handle, 0, null, values, out _, out _, out _));
      Assert.Equal(ExpoJsiFieldsStatus.Unavailable, fixture.CreateArrayFromNumbersRaw(values, out _, out _));
      return true;
    });
  }

  // After the end, an element is not plain, so its check in managed code fails, and no later getter runs.
  // React Native ends the connector first, and then no handle can be made for the elements of a result.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void JavaScriptCanEndTheRuntimeDuringAnEntry(bool reactNative)
  {
    foreach (var write in new[] { false, true })
    {
      using var fixture = reactNative ? HermesRuntimeFixture.CreateReactNative() : HermesRuntimeFixture.Create();
      fixture.SetBatchEntries(true);
      using var array = fixture.Evaluate(
          "const a = [0, 0]; Object.defineProperty(a, 0, { get() { try { end(); } catch {} return 1; } }); " +
          "Object.defineProperty(a, 1, { get() { throw new Error('read'); } }); a");
      if (write)
      {
        // The setter of element 64 is in the next part of the elements.
        fixture.Evaluate(
            "Object.defineProperty(Array.prototype, 0, { set() { try { end(); } catch {} } }); " +
            "Object.defineProperty(Array.prototype, 64, { set() { throw new Error('write'); } }); undefined").Dispose();
      }
      Run(fixture, () =>
      {
        using var end = fixture.Runtime.CreateHostFunction("end", 0, (runtime, _, _, _) =>
        {
          if (reactNative)
          {
            fixture.InvalidateRuntime();
          }
          fixture.PrepareRuntimeForInvalidation();
          return runtime.CreateUndefined();
        }, new object());
        using var global = fixture.Runtime.Global();
        using (var endValue = end.AsValue())
        {
          global.SetProperty("end", endValue);
        }
        if (write)
        {
          Assert.Equal(ExpoJsiFieldsStatus.Ok, fixture.CreateArrayFromNumbersRaw(new double[100], out var created, out _));
          Assert.Equal(0, created);
        }
        else
        {
          var values = new double[2];
          Assert.Equal(
              ExpoJsiFieldsStatus.Ok,
              fixture.ReadArrayNumbersRaw(array.Handle, 0, null, values, out var count, out var stopped, out _));
          Assert.Equal(0u, count);
          Assert.NotEqual(0, stopped);
          fixture.ReleaseValueRaw(stopped);
        }
        return true;
      });
      Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
    }
  }

  // A setter that throws leaves no array.
  [Fact]
  public void AFailedCreationGivesNoArray()
  {
    using var fixture = Create();
    Run(fixture, () =>
    {
      fixture.Evaluate(
          "Object.defineProperty(Array.prototype, 1, { set() { throw new Error('the setter failed'); } }); undefined").Dispose();
      Assert.Equal(ExpoJsiFieldsStatus.Failed, fixture.CreateArrayFromNumbersRaw([1, 2, 3], out var created, out var error));
      Assert.Equal((0, 1000), (created, error.Code));
      Assert.Equal("the setter failed", error.GetMessageAndRelease());
      return true;
    });
    Assert.Equal(0u, fixture.Counters.OwnedValuesTracked);
  }
}
