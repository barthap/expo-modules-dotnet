using Expo.JSI;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Tests.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// What JavaScript sees when an array of numbers crosses the boundary: the values, the error texts,
// and which getters and setters run, how often, and in which order. How the bridge passes the
// elements must not change any of it.
// @ref docs/specs/modules-core-nullable-and-collection-codecs.md "Number Lists Cross In One Call"
public sealed class NumberArrayBoundaryTests
{
  private const string NotANumber = "Native JSI error 9: Value is not a number.";
  private const string NotAnArray = "Native JSI error 40: Value is not an array.";
  private const string Overflow = "Arithmetic operation resulted in an overflow.";

  // `logged` makes an array with a getter for each element, which adds its index to `log`. `late` gives
  // [0, 1, 2, 3] with a getter that changes the array and returns 9. `watch` logs each set of a new
  // element through setters of Array.prototype, and `drop` does the same but leaves the element out.
  // `t` gives the result of a call, or the message of its error, and the log.
  private const string Helpers =
      """
      const m = globalThis._expoDotnet.modules.NumberArrayBoundary;
      let log = [];
      // `log.push` runs an index setter.
      const note = (value) => Object.defineProperty(log, log.length, { value, writable: true, enumerable: true, configurable: true });
      const show = (value) => value === undefined ? 'undefined' : JSON.stringify(value, (_, x) =>
        typeof x === 'number' && (!Number.isFinite(x) || Object.is(x, -0)) ? (Object.is(x, -0) ? '-0' : String(x)) : x);
      const t = (call) => {
        log = [];
        let result;
        try { result = show(call()); } catch (e) { result = 'ERR:' + e.message; }
        return `${result} [${log.join(',')}]`;
      };
      const logged = (values) => {
        const array = [];
        values.forEach((value, index) => Object.defineProperty(array, index, {
          get() { log.push(index); return typeof value === 'function' ? value() : value; },
        }));
        return array;
      };
      const late = (index, change) => {
        const array = [0, 1, 2, 3];
        Object.defineProperty(array, index, { configurable: true, get() { change(array); return 9; } });
        return array;
      };
      const count = (length) => Array.from({ length }, (_, index) => index);
      const watch = (indexes, action = () => {}) => indexes.forEach((index) =>
        Object.defineProperty(Array.prototype, index, {
          configurable: true,
          get() { return undefined; },
          set(value) {
            action(index);
            note(`${index}=${value}`);
            Object.defineProperty(this, index, { value, writable: true, enumerable: true, configurable: true });
          },
        }));
      const drop = (indexes) => indexes.forEach((index) =>
        Object.defineProperty(Array.prototype, index, { configurable: true, set(value) { note(`${index}=${value}`); } }));
      const shape = (array) => [array.length, array.findIndex((value, index) => value !== index), Object.keys(array).length];

      """;

  // Both decode paths: a list argument, and a list that a JavaScript callback returns.
  [Theory]
  [InlineData("[]", "[] []")]
  [InlineData("[1.5, -0, NaN, Infinity, -Infinity]", "[1.5,\"-0\",\"NaN\",\"Infinity\",\"-Infinity\"] []")]
  [InlineData("logged([1, 2, 3])", "[1,2,3] [0,1,2]")]
  [InlineData("Object.freeze([1, 2])", "[1,2] []")]
  [InlineData("Object.setPrototypeOf([1, 2], { get length() { return 7; } })", "[1,2] []")]
  [InlineData("[1, , 3]", $"ERR:{NotANumber} []")]
  [InlineData("[1, null]", $"ERR:{NotANumber} []")]
  [InlineData("[1, '2']", $"ERR:{NotANumber} []")]
  [InlineData("[1n]", $"ERR:{NotANumber} []")]
  [InlineData("[{ valueOf() { return 1; } }]", $"ERR:{NotANumber} []")]
  [InlineData("logged([1, 'x', 3, 'y'])", $"ERR:{NotANumber} [0,1]")]
  [InlineData("logged([1, undefined, 3])", $"ERR:{NotANumber} [0,1]")]
  [InlineData("logged([1, () => { throw new Error('the getter failed'); }, 3])", "ERR:the getter failed [0,1]")]
  [InlineData("{ length: 1, 0: 1 }", $"ERR:{NotAnArray} []")]
  [InlineData("5", $"ERR:{NotAnArray} []")]
  [InlineData("null", $"ERR:{NotAnArray} []")]
  [InlineData("undefined", $"ERR:{NotAnArray} []")]
  [InlineData("'ab'", $"ERR:{NotAnArray} []")]
  [InlineData("() => 1", $"ERR:{NotAnArray} []")]
  [InlineData("new Float64Array(2)", $"ERR:{NotAnArray} []")]
  [InlineData("new ArrayBuffer(8)", $"ERR:{NotAnArray} []")]
  // An array that a getter changes. Each element is read once, after the check of the one before it.
  [InlineData("late(1, (a) => { a.push(5, 6); })", "[0,9,2,3] []")]
  [InlineData("late(1, (a) => { delete a[2]; })", $"ERR:{NotANumber} []")]
  [InlineData("late(1, (a) => { a[2] = 'x'; })", $"ERR:{NotANumber} []")]
  [InlineData("late(1, (a) => { a[2] = 7; a[0] = 7; })", "[0,9,7,3] []")]
  [InlineData("late(3, (a) => { a.length = 0; })", "[0,1,2,9] []")]
  [InlineData("late(1, () => { log.push(show(m.float64([7, 8]))); })", "[0,9,2,3] [[7,8]]")]
  public void AListIsReadOneElementAfterTheOther(string array, string expected)
  {
    Assert.Equal(expected, Run($"t(() => m.float64({array}))"));
    Assert.Equal(expected, Run($"t(() => m.float64From(() => ({array})))"));
  }

  // The engine reports the index, so an array that a getter makes shorter is an error.
  [Fact]
  public void AnArrayThatAGetterMakesShorterIsAnError()
  {
    Assert.Equal(
        "true,true",
        Run("[m.float64, (v) => m.float64From(() => v)].map((f) => t(() => f(late(1, (a) => { a.length = 2; }))).startsWith('ERR:')).join()"));
  }

  // The first read of the bridge has at most 1,024 elements.
  [Theory]
  [InlineData(1023)]
  [InlineData(1024)]
  [InlineData(1025)]
  [InlineData(2048)]
  [InlineData(2049)]
  [InlineData(5000)]
  public void AListOfEachLengthKeepsItsElements(int length)
  {
    Assert.Equal(
        "true,true,true,true",
        Run(
            $$"""
            [m.float64, m.int32, m.uint8, (v) => m.float64From(() => v)].map((f) => {
              const array = count({{length}}).map((x) => x % 251);
              const back = f(array);
              return back.length === {{length}} && back.every((value, index) => value === array[index]);
            }).join()
            """));
  }

  // An error at an element ends the read there, in the first read of the bridge and in a later one.
  [Theory]
  [InlineData(600)]
  [InlineData(1023)]
  [InlineData(1024)]
  [InlineData(1500)]
  public void AWrongElementEndsTheReadAtItsIndex(int index)
  {
    foreach (var (function, value, error) in new[]
    {
      ("m.float64", "'x'", NotANumber), ("m.int32", "'x'", NotANumber), ("m.int32", "1e20", Overflow),
    })
    {
      Assert.Equal(
          $"ERR:{error} {index + 1} {index}",
          Run(
              $$"""
              (() => {
                const message = t(() => {{function}}(logged(count(2000).map((x) => x === {{index}} ? {{value}} : x))));
                return `${message.slice(0, message.indexOf(' ['))} ${log.length} ${log[log.length - 1]}`;
              })()
              """));
    }
  }

  // Each integer type takes the number without its fraction, as a parameter does. An error must come
  // before the getter of the next element.
  // @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
  [Theory]
  [InlineData("int8", "-128", "128")]
  [InlineData("uint8", "0", "256")]
  [InlineData("int16", "-32768", "32768")]
  [InlineData("uint16", "0", "65536")]
  [InlineData("int32", "-(2 ** 31)", "2 ** 31")]
  [InlineData("uint32", "0", "2 ** 32")]
  [InlineData("int64", "-(2 ** 63)", "2 ** 63")]
  [InlineData("uint64", "0", "2 ** 64")]
  public void AnIntegerOutsideOfItsRangeEndsTheReadBeforeTheNextGetter(string function, string min, string end)
  {
    var result = Run(
        $$"""
        (() => {
          const min = {{min}}, end = {{end}};
          const values = [
            NaN, Infinity, -Infinity, 0, -0, 0.1, -0.5, -0.99, 1.5, -1, -1.5, 2 ** 63, 2 ** 64, 1e300,
            min, min - 0.5, min - 1, min * 2 - 1, end, end - 0.5, end - 1, end * (1 - 2 ** -53),
          ];
          const wrong = [];
          let errors = 0;
          for (const v of values) {
            const n = Math.trunc(v);
            const inRange = n >= min && n < end;
            const expected = inRange
              ? `${show([1, n + 0, 1])} [0,1,2]`
              : 'ERR:Arithmetic operation resulted in an overflow. [0,1]';
            const actual = t(() => m.{{function}}(logged([1, v, 1])));
            if (actual !== expected) wrong.push(`${v} -> ${actual}`);
            if (!inRange) errors++;
          }
          return errors > 5 ? wrong.join('|') : 'the list has no values out of the range';
        })()
        """);

    Assert.Equal("", result);
  }

  [Theory]
  [InlineData("float32", "Infinity")]
  [InlineData("float64", "1e+300")]
  public void AFloatingPointListTakesEachNumber(string function, string large)
  {
    Assert.Equal(
        $"NaN,Infinity,-Infinity,{large},0.1,-0,7 [0,1,2,3,4,5,6]",
        Run(
            $$"""
            (() => {
              log = [];
              const back = m.{{function}}(logged([NaN, Infinity, -Infinity, 1e300, 0.1, -0, 7]));
              const text = back.map((x) => Object.is(x, -0) ? '-0' : x === Math.fround(0.1) ? '0.1' : String(x));
              return `${text} [${log}]`;
            })()
            """));
  }

  [Fact]
  public void ListsInOtherTypesKeepTheirBehavior()
  {
    Assert.Equal(
        string.Join(
            '\n',
            "[1,null,null,null,2] []",
            $"ERR:{NotANumber} [0,1]",
            "null []",
            "null []",
            "[1,2] []",
            "[[1],[],[2,3]] []",
            $"ERR:{NotANumber} [0]",
            """{"a":[1,2],"b":3,"c":[4]} []""",
            """{"a":[1,2],"b":3,"c":null} []""",
            $"ERR:{NotANumber} [0,1]",
            $"ERR:{Overflow} [0]"),
        Run(
            """
            [
              () => m.maybe([1, null, undefined, , 2]),
              () => m.maybe(logged([1, 'x', 2])),
              () => m.maybeList(null),
              () => m.maybeList(undefined),
              () => m.maybeList([1.5, 2]),
              () => m.nested([[1], [], [2, 3]]),
              () => m.nested([[1], logged(['x', 2])]),
              () => m.lists({ a: [1, 2], b: 3, c: [4] }),
              () => m.lists({ a: [1, 2], b: 3 }),
              () => m.lists({ a: logged([1, 'x', 2]), get b() { log.push('b'); return 1; } }),
              () => m.lists({ a: [1], b: 1, c: logged([1e10, 1]) }),
            ].map(t).join('\n')
            """));
  }

  // The result is a plain array with plain elements, for each kind of list.
  [Theory]
  [InlineData("make")]
  [InlineData("makeInts")]
  [InlineData("makeList")]
  [InlineData("makeOther")]
  public void AResultIsAPlainArray(string function)
  {
    Assert.Equal(
        "[[0,-1,0],[1,-1,1],[63,-1,63],[64,-1,64],[65,-1,65],[1000,-1,1000]] []",
        Run($"t(() => [0, 1, 63, 64, 65, 1000].map((length) => shape(m.{function}(length))))"));
    Assert.Equal(
        """[true,true,{"value":0,"writable":true,"enumerable":true,"configurable":true}] []""",
        Run(
            $"t(() => {{ const r = m.{function}(1); return [Array.isArray(r), Object.getPrototypeOf(r) === Array.prototype, " +
            "Object.getOwnPropertyDescriptor(r, 0)]; })"));
  }

  // An index setter of a prototype sees each set once, in the order of the elements. The result has its
  // full length also when a setter leaves its element out. The cases are at the ends of the parts of 64
  // elements that the bridge adds together.
  [Theory]
  [InlineData("watch(count(130))", 130, "[130,-1,130] [0-129]")]
  [InlineData("watch([0, 2])", 4, "[4,-1,4] [0=0,2=2]")]
  [InlineData("watch([63, 64])", 66, "[66,-1,66] [63=63,64=64]")]
  [InlineData("drop([1])", 3, "[3,1,2] [1=1]")]
  [InlineData("drop([2])", 3, "[3,2,2] [2=2]")]
  [InlineData("drop([63])", 130, "[130,63,129] [63=63]")]
  [InlineData("drop([64])", 130, "[130,64,129] [64=64]")]
  [InlineData("drop([127, 129])", 130, "[130,127,128] [127=127,129=129]")]
  [InlineData("drop([0])", 1, "[1,0,0] [0=0]")]
  [InlineData("drop(count(64))", 64, "[64,0,0] [0-63]")]
  [InlineData("Object.defineProperty(Object.prototype, 1, { configurable: true, set(v) { note(`object ${v}`); } })", 3, "[3,1,2] [object 1]")]
  // The exception of a setter is the error of the call, and no later setter runs.
  [InlineData("watch([3, 5, 70], (index) => { if (index === 5) throw new Error('at 5'); })", 100, "ERR:at 5 [3=3]")]
  [InlineData("watch([3, 70, 71], (index) => { if (index === 70) throw new Error('at 70'); })", 100, "ERR:at 70 [3=3]")]
  public void AnIndexSetterRunsOnceForItsElement(string setup, int length, string expected)
  {
    if (expected.EndsWith("-129]", StringComparison.Ordinal) || expected.EndsWith("-63]", StringComparison.Ordinal))
    {
      var sets = string.Join(',', Enumerable.Range(0, length).Select(static index => $"{index}={index}"));
      expected = $"{expected[..expected.LastIndexOf('[')]}[{sets}]";
    }
    foreach (var function in new[] { "make", "makeInts", "makeList", "makeOther" })
    {
      // The shape is taken after the setters are gone.
      Assert.Equal(expected, Run(
          $$"""
          (() => {
            {{setup}};
            let result, error;
            log = [];
            try { result = m.{{function}}({{length}}); } catch (e) { error = e; }
            for (let index = 0; index < 130; index++) { delete Array.prototype[index]; delete Object.prototype[index]; }
            return `${error ? 'ERR:' + error.message : show(shape(result))} [${log.join(',')}]`;
          })()
          """));
    }
  }

  // A getter that ends the runtime ends the read. The error is that of the check of its element.
  [Theory]
  [InlineData(0, "1", 2)]
  [InlineData(1, "1", 2)]
  [InlineData(2, "1", 2)]
  [InlineData(1, "null", 2)]
  [InlineData(1, "'text'", 80)]
  public void AGetterThatEndsTheRuntimeEndsTheRead(int index, string value, int code)
  {
    var values = string.Join(',', Enumerable.Range(0, 3).Select(x => x == index ? $"() => {{ end(); return {value}; }}" : "5"));
    Assert.Contains(
        $"Native JSI error {code}: Runtime connector is invalid.",
        MessageAfterEnd($"m.count(logged([{values}]))", out var log));
    Assert.Equal(string.Join(',', Enumerable.Range(0, index + 1)), log);
  }

  // What a setter that ends the runtime does to the call is not specified. But no later part of the
  // elements is set, and the call returns.
  [Theory]
  [InlineData(0, 3)]
  [InlineData(2, 3)]
  [InlineData(0, 100)]
  [InlineData(63, 100)]
  [InlineData(64, 100)]
  [InlineData(99, 100)]
  public void ASetterThatEndsTheRuntimeIsSafe(int index, int length)
  {
    var message = MessageAfterEnd(
        $"m.make({length})", out var log, $"watch([{index}, 128], (index) => {{ if (index === {index}) end(); }});");
    Assert.True(
        message.EndsWith("message: no error", StringComparison.Ordinal) ||
        message.Contains("Runtime connector is invalid.", StringComparison.Ordinal),
        message);
    Assert.Equal($"{index}={index}", log);
  }

  [Fact]
  public async Task AnAsyncFunctionTakesAndReturnsAList()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Register(new DotnetRuntimeContext(runtime));
      using var started = fixture.Evaluate(
          Helpers +
          "Promise.all([[1, 2.5], count(1500), [1, 'x']].map((array) => m.float64Async(array)" +
          ".then((back) => back.every((value, index) => value === array[index]) && back.length === array.length, (e) => e.message)))" +
          ".then((all) => { globalThis.__settled = all.join(); }); true;",
          "number-array-boundary-async.js");
      return true;
    });

    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
    string? settled = null;
    while (settled is null && DateTime.UtcNow < deadline)
    {
      await Task.Delay(10, TestContext.Current.CancellationToken);
      fixture.DrainTasks();
      settled = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate("globalThis.__settled", "number-array-boundary-read.js");
        return value.IsNullish ? null : value.AsString();
      });
    }
    Assert.Equal($"true,true,{NotANumber}", settled);
  }

  // Work on the runtime that no function call from JavaScript started.
  [Fact]
  public void AListCrossesInWorkOnTheRuntime()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var numbers = Enumerable.Range(0, 1500).ToArray();
      using var encoded = JavaScriptArrayCodec<int, NumberCodec<int>>.Encode(numbers, runtime, CodecTestContext.Unused);
      Assert.Equal(numbers, JavaScriptArrayCodec<int, NumberCodec<int>>.DecodeToArray(encoded, runtime, CodecTestContext.Unused));
      Assert.Equal(
          numbers.Select(static x => (double)x),
          JavaScriptArrayCodec<double, NumberCodec<double>>.DecodeToArray(encoded.Ref, runtime, CodecTestContext.Unused));
      return true;
    });
  }

  // Without access to the runtime, the entry for one element reports the error.
  [Fact]
  public void AListCannotCrossWithoutAccessToTheRuntime()
  {
    const string expected = "Native JSI error 2: Hermes runtime access is not on the executor thread.";
    using var fixture = HermesRuntimeFixture.Create();
    using var value = fixture.Runtime.Execute(_ => fixture.Evaluate("[1, 2]"));
    var write = Assert.Throws<InvalidOperationException>(() =>
        JavaScriptArrayCodec<int, NumberCodec<int>>.Encode([1, 2], fixture.Runtime, CodecTestContext.Unused).Dispose());
    Assert.Equal(expected, write.Message);
    var read = Assert.Throws<InvalidOperationException>(() =>
        JavaScriptArrayCodec<int, NumberCodec<int>>.DecodeToArray(value, fixture.Runtime, CodecTestContext.Unused));
    Assert.Equal(expected, read.Message);
  }

  // The length says nothing about how many elements a sparse array has, so the memory for all of them
  // is not allocated before the first ones were read.
  [Theory]
  [InlineData("new Array(2 ** 30)", NotANumber)]
  [InlineData("Object.assign(new Array(2 ** 30), [1, 2, 3])", NotANumber)]
  [InlineData("new Array(2 ** 32 - 1)", Overflow)]
  public void ASparseArrayNeedsLittleMemory(string array, string error)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(array);
      void Decode() => JavaScriptArrayCodec<double, NumberCodec<double>>.DecodeToArray(value, runtime, CodecTestContext.Unused);
      Assert.Equal(error, Record.Exception(Decode)?.Message);
      var before = GC.GetAllocatedBytesForCurrentThread();
      Assert.NotNull(Record.Exception(Decode));
      Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
      return true;
    });
  }

  // One entry reads or creates all elements of a list that is not larger than the first read.
  [Fact]
  public void NoElementHasAHandle()
  {
    using var fixture = HandleCountFixture.Create();
    uint Created(string script)
    {
      fixture.Fixture.ResetCounters();
      fixture.Run(script);
      fixture.Fixture.WaitUntilIdle();
      var counters = fixture.Fixture.Counters;
      return counters.OwnedValuesCreatedLinked + counters.OwnedValuesCreatedUnlinked;
    }

    fixture.Run("globalThis.lists = globalThis._expoDotnet.modules.NumberArrayBoundary; undefined");
    foreach (var type in new[] { "float64", "float32", "int32", "uint8", "int64" })
    {
      var none = Created($"lists.{type}([]); undefined");
      var hundred = Created($"lists.{type}(new Array(100).fill(1)); undefined");
      Assert.Equal(BoundaryMode.BatchEntries ? 0u : 200u, hundred - none);
    }
  }

  // No handle can carry a text out of a runtime that ended, so the script throws the text.
  private static string MessageAfterEnd(string call, out string log, string setup = "")
  {
    using var fixture = HermesRuntimeFixture.Create();
    NumberArrayBoundaryModule.During = fixture.PrepareRuntimeForInvalidation;
    try
    {
      var message = fixture.Runtime.Execute(runtime =>
      {
        Register(new DotnetRuntimeContext(runtime));
        var error = Record.Exception(() => fixture.Evaluate(
            $$"""
            {{Helpers}}
            (() => {
              const end = () => { try { m.run(); } catch {} return 1; };
              {{setup}}
              let message = 'no error';
              log = [];
              try { {{call}}; } catch (e) { message = e.message; }
              throw new Error('log: ' + log.join(',') + ';message: ' + message);
            })()
            """,
            "number-array-boundary-end.js"));
        return error?.Message ?? "the script did not throw";
      });
      var start = message.IndexOf("log: ", StringComparison.Ordinal) + "log: ".Length;
      log = message[start..message.IndexOf(';', start)];
      return message;
    }
    finally
    {
      NumberArrayBoundaryModule.During = null;
    }
  }

  private static void Register(DotnetRuntimeContext context)
  {
    using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
    ExpoModulesProvider_Expo_ModulesCore_Tests.Register(context, modules);
  }

  private static string Run(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();
    return fixture.Runtime.Execute(runtime =>
    {
      using var context = new DotnetRuntimeContext(runtime);
      Register(context);
      using var result = fixture.Evaluate(Helpers + expression, "number-array-boundary.js");
      return result.AsString();
    });
  }
}
