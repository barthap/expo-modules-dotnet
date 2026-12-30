using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// What JavaScript sees when a record crosses the boundary: the values, the error texts, and which
// getters and setters run, how often, and in which order. How the bridge passes the fields must not
// change any of it.
// @ref docs/specs/modules-core-records-and-enums.md "Record Fields Cross In One Call"
public sealed class RecordBoundaryTests
{
  private const string NotANumber = "Native JSI error 9: Value is not a number.";
  private const string NotABoolean = "Native JSI error 9: Value is not a boolean.";
  private const string NotAString = "Native JSI error 46: Value is not a string.";
  private const string Overflow = "Arithmetic operation resulted in an overflow.";

  private static string Required(string field) => $"Value for property '{field}' is required, got undefined";

  // `o` makes an object with a getter for each entry, which adds its name to `log`. A function is
  // called for its value. `t` gives the result of a call, or the message of its error, and the log.
  // `all` holds a valid value for each field of RecordBoundaryFields.
  private const string Helpers =
      """
      const m = globalThis._expoDotnet.modules.RecordBoundary;
      let log = [];
      const o = (values) => {
        const object = {};
        // A loop variable is one variable for all closures in this engine.
        Object.entries(values).forEach(([key, value]) => {
          Object.defineProperty(object, key, {
            enumerable: true,
            get() { log.push(key); return typeof value === 'function' ? value() : value; },
          });
        });
        return object;
      };
      const t = (call) => {
        log = [];
        let result;
        try { result = String(call()); } catch (e) { result = 'ERR:' + e.message; }
        return `${result} [${log.join(',')}]`;
      };
      const all = {
        whole: 1, text: 'zażółć 😀', flag: true, number: 2.5, maybeWhole: 3, maybeText: 'm', level: 'High', single: 0.5,
        get inner() { return o({ x: 4, y: 'y' }); }, last: 5,
      };
      const fields = (changes) => ({ ...all, ...changes });

      """;

  private const string EachField = "whole,text,flag,number,maybeWhole,maybeText,level,single,inner,x,y,last";

  // Both decode paths: a record argument, and a record that a JavaScript callback returns.
  [Theory]
  [InlineData("m.fields(o(all))")]
  [InlineData("m.fieldsFrom(() => o(all))")]
  public void EachGetterRunsOnceInTheOrderOfTheFields(string call)
  {
    Assert.Equal(
        $"1|zażółć 😀|True|2.5|3|m|High|0.5|(4,y)|5 [{EachField}]",
        Run($"t(() => {call})"));
  }

  public static TheoryData<string, string, string> WrongFields => new()
  {
    // The changed field, the error, and the last getter that runs.
    { "whole: undefined", Required("whole"), "whole" },
    { "whole: null", NotANumber, "whole" },
    { "whole: '1'", NotANumber, "whole" },
    { "whole: NaN", Overflow, "whole" },
    { "whole: 1e20", Overflow, "whole" },
    { "whole: 2 ** 31", Overflow, "whole" },
    { "text: undefined", Required("text"), "text" },
    { "text: null", NotAString, "text" },
    { "text: 1", NotAString, "text" },
    { "flag: undefined", Required("flag"), "flag" },
    { "flag: 1", NotABoolean, "flag" },
    { "number: undefined", Required("number"), "number" },
    { "number: true", NotANumber, "number" },
    { "maybeWhole: NaN", Overflow, "maybeWhole" },
    { "maybeWhole: '1'", NotANumber, "maybeWhole" },
    { "maybeText: 1", NotAString, "maybeText" },
    {
      "level: 'x'",
      "'x' is not a valid Expo.ModulesCore.Tests.Modules.CallBoundaryLevel value. It must be one of: 'Low', 'High'",
      "level"
    },
    { "level: undefined", Required("level"), "level" },
    { "level: 1", NotAString, "level" },
    { "single: '1'", NotANumber, "single" },
    { "single: undefined", Required("single"), "single" },
    { "inner: undefined", Required("inner"), "inner" },
    { "inner: null", "Native JSI error 40: Value is not an object.", "inner" },
    { "last: undefined", Required("last"), "last" },
  };

  // A getter after the wrong field would run code that today never runs.
  // @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
  [Theory]
  [MemberData(nameof(WrongFields))]
  public void AWrongFieldEndsTheReadBeforeTheNextGetter(string change, string error, string lastGetter)
  {
    var getters = EachField[..(EachField.IndexOf(lastGetter, StringComparison.Ordinal) + lastGetter.Length)];
    var expected = $"ERR:{error} [{getters}]";

    Assert.Equal(expected, Run($"t(() => m.fields(o(fields({{ {change} }}))))"));
    Assert.Equal(expected, Run($"t(() => m.fieldsFrom(() => o(fields({{ {change} }}))))"));
  }

  [Theory]
  [InlineData("whole")]
  [InlineData("text")]
  [InlineData("number")]
  [InlineData("inner")]
  [InlineData("last")]
  public void AGetterThatThrowsEndsTheRead(string field)
  {
    var getters = EachField[..(EachField.IndexOf(field, StringComparison.Ordinal) + field.Length)];
    var expected = $"ERR:the getter failed [{getters}]";
    var change = $"{field}: () => {{ throw new Error('the getter failed'); }}";

    Assert.Equal(expected, Run($"t(() => m.fields(o(fields({{ {change} }}))))"));
    Assert.Equal(expected, Run($"t(() => m.fieldsFrom(() => o(fields({{ {change} }}))))"));
  }

  // Each integer type takes the number without its fraction, as a parameter does. An error must come
  // before the getter of the next field.
  [Theory]
  [InlineData("int8", "-128", "128")]
  [InlineData("uint8", "0", "256")]
  [InlineData("int16", "-32768", "32768")]
  [InlineData("uint16", "0", "65536")]
  [InlineData("int32", "-(2 ** 31)", "2 ** 31")]
  [InlineData("maybeInt32", "-(2 ** 31)", "2 ** 31")]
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
              ? `${BigInt(n)} [value,next]`
              : 'ERR:Arithmetic operation resulted in an overflow. [value]';
            const actual = t(() => m.{{function}}(o({ value: v, next: 1 })));
            if (actual !== expected) wrong.push(`${v} -> ${actual}`);
            if (!inRange) errors++;
          }
          return errors > 5 ? wrong.join('|') : 'the list has no values out of the range';
        })()
        """);

    Assert.Equal("", result);
  }

  [Fact]
  public void AFloatingPointFieldTakesEachNumber()
  {
    Assert.Equal(
        "NaN,Infinity,-Infinity,-0,-0.5,1E+300,0.1;NaN,Infinity,-Infinity,-0,-0.5,Infinity,0.1",
        Run(
            "[m.float64, m.float32].map((f) => [NaN, Infinity, -Infinity, -0, -0.5, 1e300, 0.1]" +
            ".map((v) => f({ value: v, next: 1 })).join(',')).join(';')"));
  }

  // The decode of a floating-point field never fails, so the getter of the next field runs once.
  [Theory]
  [InlineData("float32")]
  [InlineData("float64")]
  public void AFloatingPointFieldNeverStopsTheNextGetter(string function)
  {
    Assert.Equal(
        "1,1,1,1,1",
        Run(
            $$"""
            [NaN, Infinity, -Infinity, 1e300, 0.1].map((value) => {
              let count = 0;
              m.{{function}}({ value, get next() { count++; return 1; } });
              return count;
            }).join()
            """));
  }

  [Theory]
  [InlineData("m.defaults")]
  [InlineData("(v => m.defaultsFrom(() => v))")]
  public void OnlyUndefinedSelectsADefault(string function)
  {
    const string defaults = "7|d|5|m|High|null|True";
    const string getters = "[whole,text,maybeWhole,maybeText,level,inner,flag]";
    Assert.Equal(
        string.Join(
            '\n',
            $"{defaults} []",
            $"{defaults} {getters}",
            $"1|a|2|b|Low|(1,y)|False {getters}",
            $"7|d|null|null|High|null|True {getters}",
            $"ERR:{NotANumber} [whole]",
            $"ERR:{NotAString} [whole,text]",
            $"ERR:{NotAString} [whole,text,maybeWhole,maybeText,level]",
            $"ERR:{NotABoolean} {getters}"),
        Run(
            $$"""
            (() => {
              const none = {
                whole: undefined, text: undefined, maybeWhole: undefined, maybeText: undefined, level: undefined,
                inner: undefined, flag: undefined,
              };
              return [
                {},
                o(none),
                o({ whole: 1, text: 'a', maybeWhole: 2, maybeText: 'b', level: 'Low', inner: { x: 1, y: 'y' }, flag: false }),
                o({ ...none, maybeWhole: null, maybeText: null, inner: null }),
                o({ ...none, whole: null }),
                o({ ...none, text: null }),
                o({ ...none, level: null }),
                o({ ...none, flag: null }),
              ].map((v) => t(() => {{function}}(v))).join('\n');
            })()
            """));
  }

  // The bridge copies the texts of one record into a buffer of a fixed size, so a text can fit alone
  // but not after the others.
  [Fact]
  public void ATextFieldKeepsEachCharacterAtEachLength()
  {
    var result = Run(
        """
        (() => {
          const wrong = [];
          const lengths = [0, 1, 100, 255, 256, 257, 511, 512, 513, 2000, 100000];
          for (const unit of ['a', '\u0000', 'ż', '😀']) {
            for (const a of lengths) {
              for (const b of [undefined, null, 0, 1, 256, 511, 512, 513]) {
                const texts = {
                  a: unit.repeat(a), b: typeof b === 'number' ? 'b'.repeat(b) : b, c: 'c' + unit.repeat(a),
                };
                const back = m.texts(o(texts));
                if (back.a !== texts.a || back.b !== (texts.b ?? null) || back.c !== texts.c) {
                  wrong.push(`${unit} ${a} ${b}`);
                }
              }
            }
          }
          log = [];
          m.texts(o({ a: 'a'.repeat(600), b: 'b', c: 'c' }));
          return `${wrong.join('|')} [${log.join(',')}]`;
        })()
        """);

    Assert.Equal(" [a,b,c]", result);
  }

  // A lone surrogate has no UTF-8 form. The engine replaces it, and the result is the same for a
  // text that is a parameter.
  [Fact]
  public void ALoneSurrogateInATextFieldIsReplaced()
  {
    Assert.Equal("a\uFFFDb", Run("m.texts({ a: 'a\\uD800b', b: '', c: '' }).a"));
  }

  [Theory]
  [InlineData("undefined", "Value is not an object.")]
  [InlineData("null", "Value is not an object.")]
  [InlineData("1", "Value is not an object.")]
  [InlineData("'text'", "Value is not an object.")]
  public void AValueThatIsNotAnObjectIsAnError(string value, string error)
  {
    Assert.Equal($"ERR:Native JSI error 40: {error} []", Run($"t(() => m.fields({value}))"));
    Assert.Equal($"ERR:Native JSI error 40: {error} []", Run($"t(() => m.fieldsFrom(() => {value}))"));
  }

  // The kinds function and ArrayBuffer are not the kind object, but both have properties.
  [Theory]
  [InlineData("() => 1")]
  [InlineData("[]")]
  [InlineData("new ArrayBuffer(4)")]
  [InlineData("new Proxy({}, {})")]
  public void EachKindOfObjectCanBeARecord(string value)
  {
    Assert.Equal("1|a", Run($"m.labeled(Object.assign({value}, {{ whole: 1, text: 'a' }}))"));
  }

  [Fact]
  public void ALabeledTupleReadsItsGettersInOrder()
  {
    Assert.Equal(
        $"1|a [whole,text]\nERR:{Overflow} [whole]\nERR:{Required("text")} [whole,text]",
        Run(
            "[{ whole: 1, text: 'a' }, { whole: NaN, text: 'a' }, { whole: 1, text: undefined }]" +
            ".map((v) => t(() => m.labeled(o(v)))).join('\\n')"));
  }

  [Fact]
  public void AJavaScriptValueFieldTakesEachValue()
  {
    Assert.Equal(
        "Undefined|1|Null [first,middle,last]\nObject|2|String [first,middle,last]\n" +
        $"ERR:{NotANumber} [first,middle]",
        Run(
            "[{ first: undefined, middle: 1, last: null }, { first: () => ({}), middle: 2, last: 'a' }, " +
            "{ first: 1, middle: 'a', last: 1 }].map((v) => t(() => m.values(o(v)))).join('\\n')"));
  }

  [Theory]
  [InlineData("count: 'a', text: 'a'", NotANumber)]
  [InlineData("count: 1, text: undefined", "Value for property 'text' is required, got undefined")]
  [InlineData("count: 1, text: () => { throw new Error('the getter failed'); }", "the getter failed")]
  public void ALeafOfAnEarlierFieldIsReleasedWhenALaterFieldFails(string others, string error)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      using var context = new DotnetRuntimeContext(runtime);
      Register(context);
      using (var ready = fixture.Evaluate(Helpers + "globalThis.run = () => t(() => m.leaves(o({ " +
          $"buffer: new ArrayBuffer(4), {others} }}))); true", "record-boundary-leaves.js"))
      {
      }
      fixture.ResetCounters();
      using var result = fixture.Evaluate("run()", "record-boundary-leaves-run.js");
      Assert.StartsWith($"ERR:{error}", result.AsString());
      return true;
    });
    fixture.DrainTasks();
    Assert.Equal(1u, fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Fact]
  public void AListOfRecordsReadsEachRecordInOrder()
  {
    Assert.Equal(
        $"6 [x,y,x,y,x,y]\nERR:{NotANumber} [x,y,x]",
        Run(
            "[[1, 2, 3], [1, 'a', 3]].map((list) => " +
            "t(() => m.total(list.map((x) => o({ x, y: 'y' }))))).join('\\n')"));
  }

  // A getter can call a function that reads a record of the same type.
  [Fact]
  public void AGetterCanReadAnotherRecord()
  {
    Assert.Equal(
        "outer|m|c",
        Run(
            """
            (() => {
              const back = m.texts({
                a: 'outer',
                get b() { return m.texts({ a: 'x'.repeat(300), b: 'm', c: 'y' }).b; },
                c: 'c',
              });
              return [back.a, back.b, back.c].join('|');
            })()
            """));
  }

  // The object of a result, and the order of its properties.
  [Fact]
  public void AResultHasEachFieldAsAnOwnPropertyInOrder()
  {
    Assert.Equal(
        """{"whole":1,"text":"zażółć 😀","flag":true,"number":2.5,"maybeWhole":null,"maybeText":"m","level":"Low","single":0.5,"inner":{"x":3,"y":"y"},"last":0} true""",
        Run("(() => { const r = m.make(); return `${JSON.stringify(r)} ${Object.is(r.last, -0)}`; })()"));
    Assert.Equal(
        """{"whole":7,"text":"d","maybeWhole":5,"maybeText":"m","level":"High","inner":null,"flag":true}""",
        Run("JSON.stringify(m.makeDefaults())"));
    Assert.Equal("""{"whole":1,"text":"a"}""", Run("JSON.stringify(m.makeLabeled())"));
  }

  // A property of Object.prototype sees each write of a result.
  [Fact]
  public void TheSettersOfAResultRunInTheOrderOfTheFields()
  {
    const string setters =
        """
        const define = (names, set) => names.forEach((name) => {
          Object.defineProperty(Object.prototype, name, { configurable: true, set(value) { set(name, value); } });
        });
        const names = ['whole', 'text', 'flag', 'number', 'maybeWhole', 'maybeText', 'level', 'single', 'inner', 'x', 'y', 'last'];

        """;
    Assert.Equal(
        "whole=1,text=zażółć 😀,flag=true,number=2.5,maybeWhole=null,maybeText=m,level=Low,single=0.5,x=3,y=y," +
        "inner=[object Object],last=0",
        Run(setters + "define(names, (name, value) => log.push(`${name}=${value}`)); m.make(); log.join(',')"));
    Assert.Equal(
        "ERR:the setter failed [whole,text,flag]",
        Run(setters + "define(names, (name) => { log.push(name); if (name === 'flag') throw new Error('the setter failed'); }); " +
            "t(() => m.make())"));
    Assert.Equal(
        "ERR:the setter failed [whole,text,flag,number,maybeWhole,maybeText,level,single,x]",
        Run(setters + "define(names, (name) => { log.push(name); if (name === 'x') throw new Error('the setter failed'); }); " +
            "t(() => m.make())"));
  }

  [Fact]
  public void AnInvalidTextInAResultIsAnError()
  {
    Assert.StartsWith(
        @"ERR:Unable to translate Unicode character \\uD800 at index 0 to specified code page.",
        Run("t(() => m.makeInvalidText())"));
  }

  [Theory]
  [InlineData("m.fields(o(fields({ whole: end })))", "whole", 2)]
  [InlineData("m.fields(o(fields({ number: end })))", "whole,text,flag,number", 2)]
  [InlineData("m.fields(o(fields({ last: end })))", EachField, 2)]
  [InlineData("m.fields(o(fields({ inner: () => { end(); return {}; } })))", "whole,text,flag,number,maybeWhole,maybeText,level,single,inner", 52)]
  [InlineData("m.texts(o({ a: 'a', b: () => { end(); return 'b'; }, c: 'c' }))", "a,b", 52)]
  [InlineData("m.texts(o({ a: 'a', b: () => { end(); return undefined; }, c: 'c' }))", "a,b", 2)]
  [InlineData("m.values(o({ first: () => { end(); return {}; }, middle: 1, last: 1 }))", "first", 52)]
  public void AGetterThatEndsTheRuntimeEndsTheRead(string call, string getters, int code)
  {
    Assert.Contains($"Native JSI error {code}: Runtime connector is invalid.", MessageAfterEnd(call, out var log));
    Assert.Equal(getters, log);
  }

  [Fact]
  public void ASetterThatEndsTheRuntimeEndsTheWrite()
  {
    const string setters =
        "['whole', 'text', 'flag'].forEach((name) => Object.defineProperty(Object.prototype, name, " +
        "{ set() { log.push(name); if (name === 'text') end(); } })); ";
    Assert.Contains("Native JSI error 2: Runtime connector is invalid.", MessageAfterEnd("m.make()", out var log, setters));
    Assert.Equal("whole,text", log);
  }

  // No handle can carry a text out of a runtime that ended, so the script throws the text.
  private static string MessageAfterEnd(string call, out string log, string setup = "")
  {
    using var fixture = HermesRuntimeFixture.Create();
    RecordBoundaryModule.During = fixture.PrepareRuntimeForInvalidation;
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
            "record-boundary-end.js"));
        return error?.Message ?? "the script did not throw";
      });
      var start = message.IndexOf("log: ", StringComparison.Ordinal) + "log: ".Length;
      log = message[start..message.IndexOf(';', start)];
      return message;
    }
    finally
    {
      RecordBoundaryModule.During = null;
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
      using var result = fixture.Evaluate(Helpers + expression, "record-boundary.js");
      return result.AsString();
    });
  }
}
