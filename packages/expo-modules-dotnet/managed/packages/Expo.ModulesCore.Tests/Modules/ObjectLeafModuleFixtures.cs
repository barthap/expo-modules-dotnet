using Expo.JSI;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record ObjectHolder(JavaScriptObject Target, string Label);

// Every JavaScriptObject position. Authored code follows the four leaf rules: it never disposes an
// argument, it returns Retain() copies of what it keeps, and it disposes what a callback returns.
[ExpoModule("ObjectLeaf")]
public sealed partial class ObjectLeafModule : Module, IDisposable
{
  private JavaScriptObject? stored;

  public ObjectLeafModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  public static int Calls { get; set; }

  public static TaskCompletionSource Gate { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

  [JS]
  public string Describe(JavaScriptObject target)
  {
    Calls++;
    return Label(target);
  }

  [JS]
  public string DescribeOptional(JavaScriptObject? target) => target is null ? "null" : Label(target);

  [JS]
  public JavaScriptObject Same(JavaScriptObject target) => target;

  [JS]
  public async Task<JavaScriptObject> SameAsync(JavaScriptObject target)
  {
    await Gate.Task;
    return target;
  }

  // Reads before the first await, on the runtime thread, and only holds the argument after it.
  [JS]
  public async Task<string> HoldAsync(JavaScriptObject target)
  {
    var label = Label(target);
    await Gate.Task;
    return label;
  }

  // Leaf-free twin of HoldAsync: the pending Promise state without an object argument.
  [JS]
  public async Task<string> HoldTextAsync(string label)
  {
    await Gate.Task;
    return label;
  }

  [JS]
  public async Task<string> HoldAndFailAsync(JavaScriptObject target)
  {
    await Gate.Task;
    throw new InvalidOperationException("hold failed");
  }

  [JS]
  public JavaScriptObject? Stored
  {
    get => stored?.Retain();
    set
    {
      stored?.Dispose();
      stored = value?.Retain();
    }
  }

  [JS]
  public void Keep(JavaScriptObject target)
  {
    stored?.Dispose();
    stored = target.Retain();
  }

  [JS]
  public string ReadKept() => stored is null ? "none" : Label(stored);

  [JS]
  public void Forget()
  {
    stored?.Dispose();
    stored = null;
  }

  [JS]
  public string Hold(ObjectHolder holder) => holder.Label + ":" + Label(holder.Target);

  [JS]
  public IReadOnlyList<JavaScriptObject> EchoList(IReadOnlyList<JavaScriptObject> targets) =>
      targets.Select(target => target.Retain()).ToArray();

  [JS]
  public Dictionary<string, JavaScriptObject?> EchoMap(Dictionary<string, JavaScriptObject?> targets) =>
      targets.ToDictionary(pair => pair.Key, pair => pair.Value?.Retain());

  // Rule 3: the argument passed to the callback stays with the author. Rule 4: the result is the
  // author's and is disposed here.
  [JS]
  public string Forward(JavaScriptObject target, JavaScriptCallback<ValueTuple<JavaScriptObject>, JavaScriptObject> callback)
  {
    using var result = callback.Invoke(ValueTuple.Create(target));
    return Label(result) + ":" + Label(target);
  }

  // Leaf-free twin of Forward. The runtime context retains every decoded callback until teardown,
  // so the gauge grows by the same amount for both members.
  [JS]
  public string ForwardText(string label, JavaScriptCallback<ValueTuple<string>, string> callback) =>
      callback.Invoke(ValueTuple.Create(label)) + ":" + label;

  [Event]
  public partial Func<JavaScriptObject, Task> OnTarget { get; }

  [JS]
  public string EmitTarget(JavaScriptObject target)
  {
    OnTarget(target).GetAwaiter().GetResult();
    return Label(target);
  }

  public void Dispose()
  {
    stored?.Dispose();
    stored = null;
  }

  private static string Label(JavaScriptObject target)
  {
    using var label = target.GetProperty("label");
    return label.IsString ? label.AsString() : "none";
  }
}
