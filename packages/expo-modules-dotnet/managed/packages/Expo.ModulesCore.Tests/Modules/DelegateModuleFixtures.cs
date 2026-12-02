using Expo.JSI;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record DelegateOptions(string Label, int Count);

[ExpoSharedObject]
public sealed partial class DelegateCounter : SharedObject
{
  private readonly int start;

  [JS]
  public DelegateCounter(Func<int, int> seed) => start = seed(1);

  [JS]
  public int Report(Action<int> sink)
  {
    sink(start);
    return start;
  }
}

[ExpoModule("DelegateScenarios", Classes = new[] { typeof(DelegateCounter) })]
public sealed partial class DelegateScenariosModule : Module
{
  private Action<string>? stored;

  public DelegateScenariosModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  public static Task? LastTask { get; set; }
  public static Action<string>? KeptAction { get; set; }
  public static Func<int, Task<int>>? KeptTask { get; set; }

  public static int OptionalCalls { get; set; }

  [JS] public bool Optional(Action<string>? callback = null) { callback?.Invoke("called"); return callback is not null; }
  [JS] public int RequiredNullable(Func<int, int>? transform) => transform?.Invoke(1) ?? -1;
  [JS] public async Task<int> OptionalTask(Func<int, Task<int>>? fetch) => fetch is null ? -1 : await fetch(21);

  [JS] public void Keep(Action<string> action, Func<int, Task<int>> task) { KeptAction = action; KeptTask = task; }

  [JS] public int Transform(int value, Func<int, int> transform) => transform(value);
  [JS] public string Describe(DelegateOptions options, Func<DelegateOptions, string> format) => format(options);
  [JS] public void Store(Action<string> onEvent) => stored = onEvent;
  [JS] public void Fire(string value) => stored?.Invoke(value);
  [JS] public string Ignore(Action<string> callback) { callback("x"); return "ok"; }
  [JS] public int Eight(Func<int, int, int, int, int, int, int, int, int> sum) => sum(1, 2, 3, 4, 5, 6, 7, 8);
  [JS] public string ZeroArity(Action a, Func<int> b) { a(); return b().ToString(System.Globalization.CultureInfo.InvariantCulture); }
  [JS] public async Task<int> ZeroArityAsync(Func<Task> c, Func<Task<int>> d) { await c(); return await d(); }
  [JS] public async Task<int> AwaitCallback(Func<int, Task<int>> fetch) => await fetch(20) + 1;
  [JS] public async Task AwaitIgnored(Func<string, Task> work) => await work("x");
  [JS] public bool CallTaskInline(Func<int, Task<int>> fetch) { LastTask = fetch(5); return LastTask.IsCompleted; }
  [JS] public async Task<string> CallFromPool(Action<string> callback) => await Task.Run(() => { callback("pool"); return "done"; });
  [JS] public async Task<int> AwaitFromPool(Func<int, Task<int>> fetch) => await Task.Run(() => fetch(4));
  [JS] public string Carry(IReadOnlyList<DelegateCounter> entries, Func<IReadOnlyList<DelegateCounter>, DelegateCounter?> pick) => pick(entries) is not null ? "picked" : "none";
  [JS] public int Buffers(ArrayBuffer input, Func<ArrayBuffer, ArrayBuffer> echo) { using var back = echo(input); return back.ByteLength; }
  [JS] public async Task<int> BuffersAsync(ArrayBuffer input, Func<ArrayBuffer, Task<ArrayBuffer>> echo) { using var back = await echo(input); return back.ByteLength; }
  [JS]
  public string CallInsideBytes(ArrayBuffer input, Func<int, int> transform) =>
      input.WithBytes(_ => { try { return transform(1).ToString(System.Globalization.CultureInfo.InvariantCulture); } catch (InvalidOperationException error) { return error.Message; } });
}
