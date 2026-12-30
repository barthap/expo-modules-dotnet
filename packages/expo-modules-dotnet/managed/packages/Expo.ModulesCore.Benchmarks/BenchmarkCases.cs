using Expo.JSI;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;

namespace Expo.ModulesCore.Benchmarks;

internal static class BenchmarkCases
{
  public const string ModuleGlobal = "m";

  private const string Native = "__expoBenchNative";

  public static IReadOnlyList<BenchmarkCase> All { get; } = Build();

  /// <summary>Creates a host with the benchmark module bound to <c>globalThis.m</c> and the native controls installed.</summary>
  public static ExpoModuleTestHost CreateHost()
  {
    var host = ExpoModuleTestHost.Create((context, modules) =>
        ExpoModulesProvider_Expo_ModulesCore_Benchmarks.Register(context, modules));
    try
    {
      host.TestRuntime.InstallBenchmarkControls();
      host.Runtime.Execute(runtime =>
      {
        InstallVariadicFunctions(runtime);
        using var result = host.Evaluate(
            $"globalThis.{ModuleGlobal} = globalThis._expoDotnet.modules.Benchmark; undefined",
            "benchmark-setup.js");
        return true;
      });
      return host;
    }
    catch
    {
      host.Dispose();
      throw;
    }
  }

  // Host functions of the public JavaScriptRuntime API, which declares no parameter types.
  private static void InstallVariadicFunctions(JavaScriptRuntime runtime)
  {
    using var global = runtime.Global();
    using var sum = runtime.CreateHostFunction(
        "variadicSum",
        0,
        static (js, _, arguments, _) =>
        {
          var total = 0.0;
          var count = arguments.Count;
          for (uint index = 0; index < count; index++)
          {
            total += arguments.GetValue(index).AsDouble();
          }
          return js.CreateNumber(total);
        },
        new object());
    using var sumValue = sum.AsValue();
    global.SetProperty("variadicSum", sumValue);
    using var ignore = runtime.CreateHostFunction(
        "variadicIgnore", 0, static (js, _, _, _) => js.CreateUndefined(), new object());
    using var ignoreValue = ignore.AsValue();
    global.SetProperty("variadicIgnore", ignoreValue);
  }

  internal static List<BenchmarkCase> Build()
  {
    var cases = new List<BenchmarkCase>
    {
      new("JS: empty driver loop", BenchmarkDirection.None, "", "", null, "true"),
      new("function: no arguments", BenchmarkDirection.None, "", "m.noop()", $"{Native}.noop()", "m.noop() === undefined"),
      RoundTrip("function: two doubles, double result", "addDoubles(1.5, 2)", "3.5"),
      new(
          "function: async, no arguments",
          BenchmarkDirection.None,
          "",
          "m.noopAsync()",
          null,
          "m.noopAsync() instanceof Promise",
          IsAsync: true),
      RoundTrip("primitive: boolean", "echoBoolean(true)", "true"),
      RoundTrip("primitive: int", "echoInt(7)", "7"),
      RoundTrip("primitive: double", "echoDouble(0.5)", "0.5"),
    };

    AddVariadicRows(cases);
    AddPair(cases, "string: 16 characters", "String", "", 16, 209);
    AddPair(cases, "record: 4 fields", "Record4", "", 4, 5);
    AddPair(cases, "record: 12 fields", "Record12", "", 12, 11);
    AddPair(cases, "record: nested, 48 values", "Nested48", "", 48, 9);
    AddPair(cases, "dictionary: 4 numbers", "Dictionary", "4", 4, 3);
    AddPair(cases, "dictionary: 12 numbers", "Dictionary", "12", 12, 3);
    AddPair(cases, "array: 100 numbers", "Numbers", "100", 100, 99);
    AddPair(cases, "array: 1,000 numbers", "Numbers", "1000", 1000, 999);
    AddPair(cases, "array: 100 strings", "Strings", "100", 100, 5);
    AddPair(cases, "array: 100 records, 4 fields", "Records4", "100", 100, 5);
    AddPair(cases, "array: 100 mixed values", "Mixed", "100", 100, 99);
    AddPair(cases, "binary: ArrayBuffer, 1,024 bytes", "ArrayBuffer", "1024", 1024, 0);
    AddPair(cases, "binary: Uint8Array, 1,024 bytes", "Uint8Array", "1024", 1024, 0);
    AddViewArgument(cases, "binary: Float32Array, 1,024 bytes", "Float32Array", "Float32Array");
    AddViewArgument(cases, "binary: TypedArray receives a Uint8Array, 1,024 bytes", "TypedArray", "Uint8Array");
    AddViewArgument(cases, "binary: TypedArray receives a BigUint64Array, 1,024 bytes", "TypedArray", "BigUint64Array");
    // A free-form argument against the typed control of the same input. The dictionary row measures
    // the calls of each object node (Array.isArray, ArrayBuffer.isView, Object.prototype.toString,
    // Object.keys) and one property read for each key. The list row measures Array.isArray, one
    // Array.prototype.slice call that copies the array, and indexed reads of the copy.
    cases.Add(new BenchmarkCase(
        "free-form: dictionary, 20 numbers",
        BenchmarkDirection.Argument,
        $"m.resetReceived(); var a = {Native}.makeDictionary(20);",
        "m.takeFreeFormDictionary(a)",
        $"{Native}.takeDictionary(a)",
        "m.receivedCount() === 20 && m.receivedChecksum() === 3"));
    cases.Add(new BenchmarkCase(
        "free-form: list, 100 numbers",
        BenchmarkDirection.Argument,
        $"m.resetReceived(); var a = {Native}.makeNumbers(100);",
        "m.takeFreeFormList(a)",
        $"{Native}.takeNumbers(a)",
        "m.receivedCount() === 100 && m.receivedChecksum() === 99"));
    AddUnionRows(cases);

    return cases;
  }

  // The callback reads each argument through a value handle. The last row shows what arguments cost
  // that the callback does not read.
  private static void AddVariadicRows(List<BenchmarkCase> cases)
  {
    const string eight = "1, 2, 3, 4, 5, 6, 7, 8";
    cases.Add(new BenchmarkCase(
        "variadic: no arguments", BenchmarkDirection.None, "", "variadicIgnore()", $"{Native}.noop()", "variadicIgnore() === undefined"));
    cases.Add(new BenchmarkCase(
        "variadic: two doubles, double result", BenchmarkDirection.RoundTrip, "", "variadicSum(1.5, 2)", $"{Native}.sum(1.5, 2)", "variadicSum(1.5, 2) === 3.5"));
    cases.Add(new BenchmarkCase(
        "variadic: eight doubles, double result", BenchmarkDirection.RoundTrip, "", $"variadicSum({eight})", $"{Native}.sum({eight})", $"variadicSum({eight}) === 36"));
    cases.Add(new BenchmarkCase(
        "variadic: eight doubles, none read", BenchmarkDirection.Argument, "", $"variadicIgnore({eight})", $"{Native}.noop()", $"variadicIgnore({eight}) === undefined"));
  }

  // Each union row follows the plain-parameter row that takes the value of the case it picks. Both
  // rows share a native control, which reads the same leaves without picking a case. A plain row
  // verifies a count and a checksum of its value. A union row verifies the number of the case it
  // decoded, counted from 1, and a checksum of its payload. The TypedArray row and the list row that
  // refuses a record are the exceptions: they verify the count and checksum of the record, like
  // their plain row.
  private static void AddUnionRows(List<BenchmarkCase> cases)
  {
    AddArgument(cases, "parameter: int", "7", "takeInt", "takeNumber", 1, 7);
    AddArgument(cases, "union: first case, int before double", "7", "takeAmount", "takeNumber", 1, 7);
    AddArgument(cases, "parameter: double", "7.5", "takeDouble", "takeNumber", 1, 7.5);
    AddArgument(cases, "union: later case, double after int", "7.5", "takeAmount", "takeNumber", 2, 7.5);
    AddArgument(cases, "parameter: record, 2 fields", $"{Native}.makeRect()", "takeRect", "takeRect", 2, 5);
    AddArgument(cases, "union: record picked by fields, second of two", $"{Native}.makeRect()", "takeShape", "takeRect", 2, 5);
    AddArgument(cases, "parameter: string, 16 characters", $"{Native}.makeString()", "takeString", "takeString", 16, 209);
    AddArgument(cases, "union: string refused by Uri case, taken by string case", $"{Native}.makeString()", "takeLink", "takeString", 2, 16);
    AddArgument(cases, "parameter: list, 100 numbers", $"{Native}.makeNumbers(100)", "takeNumbers", "takeNumbers", 100, 99);
    AddArgument(cases, "union: list case next to record case, 100 numbers", $"{Native}.makeNumbers(100)", "takeItems", "takeNumbers", 1, 199);
    AddArgument(cases, "union: list of 100, same-kind cases", $"{Native}.makeAmounts(100)", "takeAmounts", "takeNumbers", 100, 50);
    AddArgument(cases, "parameter: record, 4 fields", $"{Native}.makeRecord4()", "takeRecord4", "takeRecord4", 4, 5);
    AddArgument(cases, "union: TypedArray case before a record case, record argument", $"{Native}.makeRecord4()", "takeSamplesOrRecord", "takeRecord4", 4, 5);
    AddArgument(cases, "union: list case before a record case, record argument", $"{Native}.makeRecord4()", "takeNumbersOrRecord", "takeRecord4", 4, 5);
  }

  private static void AddArgument(
      List<BenchmarkCase> cases,
      string name,
      string value,
      string take,
      string control,
      int expectedCount,
      double expectedChecksum) =>
      cases.Add(new BenchmarkCase(
          name,
          BenchmarkDirection.Argument,
          $"m.resetReceived(); var a = {value};",
          $"m.{take}(a)",
          $"{Native}.{control}(a)",
          ReceivedVerify(expectedCount, expectedChecksum)));

  private static BenchmarkCase RoundTrip(string name, string call, string expected) =>
      new(name, BenchmarkDirection.RoundTrip, "", $"m.{call}", $"{Native}.{call}", $"m.{call} === {expected}");

  // The argument case hands the managed side a value that the native control built, so both sides
  // decode identical input. The return case compares the managed result with the control's value.
  // `shape` names the take and make methods, and `makeArguments` is the argument of the make call.
  // A view argument over the 1,024-byte buffer that the native control allocates. The control is
  // takeUint8Array, which reads buffer, byteOffset, and byteLength of any view with no kind check,
  // so every view row does the same native work and the rows differ only in the managed kind check.
  private static void AddViewArgument(List<BenchmarkCase> cases, string name, string take, string constructor) =>
      cases.Add(new BenchmarkCase(
          name,
          BenchmarkDirection.Argument,
          $"m.resetReceived(); var a = new {constructor}({Native}.makeArrayBuffer(1024));",
          $"m.take{take}(a)",
          $"{Native}.takeUint8Array(a)",
          "m.receivedCount() === 1024 && m.receivedChecksum() === 0"));

  private static void AddPair(
      List<BenchmarkCase> cases,
      string name,
      string shape,
      string makeArguments,
      int expectedCount,
      double expectedChecksum)
  {
    var make = $"make{shape}({makeArguments})";
    cases.Add(new BenchmarkCase(
        name,
        BenchmarkDirection.Argument,
        $"m.resetReceived(); var a = {Native}.{make};",
        $"m.take{shape}(a)",
        $"{Native}.take{shape}(a)",
        ReceivedVerify(expectedCount, expectedChecksum)));
    cases.Add(new BenchmarkCase(
        name,
        BenchmarkDirection.Return,
        "",
        $"m.{make}",
        $"{Native}.{make}",
        ReturnVerify(shape, make)));
  }

  // JavaScript needs a decimal point. The current culture can write a comma instead.
  private static string ReceivedVerify(int count, double checksum) =>
      FormattableString.Invariant($"m.receivedCount() === {count} && m.receivedChecksum() === {checksum}");

  private static string ReturnVerify(string shape, string make) => shape switch
  {
    "ArrayBuffer" => $"m.{make} instanceof ArrayBuffer && m.{make}.byteLength === 1024",
    "Uint8Array" => $"m.{make} instanceof Uint8Array && m.{make}.byteLength === 1024",
    _ => $"JSON.stringify(m.{make}) === JSON.stringify({Native}.{make})",
  };
}
