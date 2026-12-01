using System.Globalization;
using Expo.ModulesCore.Tests.Codecs;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record FreeFormSettings(string Name, object? Extra, IReadOnlyList<object?> Tags);

[ExpoSharedObject]
public sealed partial class FreeFormToken : SharedObject
{
  [JS]
  public FreeFormToken()
  {
  }
}

// Every free-form position. Each member returns FreeFormValueCodecTests.Show of what it received,
// so one string pins the runtime type at every level.
[ExpoModule("FreeFormScenarios", Classes = new[] { typeof(FreeFormToken) })]
public sealed partial class FreeFormScenariosModule : Module
{
  private static readonly object[] BadValues =
  {
    1m, DateTimeOffset.UnixEpoch, new List<int> { 1 }, new Dictionary<string, string> { ["a"] = "b" }, new byte[] { 1 },
  };

  public FreeFormScenariosModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  public static int Calls { get; set; }

  [JS]
  public string Echo(object? value)
  {
    Calls++;
    return Show(value);
  }

  [JS]
  public string Take(object value)
  {
    Calls++;
    return Show(value);
  }

  [JS]
  public object? Same(object? value) => value;

  [JS]
  public string Items(IReadOnlyList<object?> items)
  {
    Calls++;
    return items.GetType().Name + ":" + Show(items);
  }

  [JS]
  public string Bag(IReadOnlyDictionary<string, object?> bag)
  {
    Calls++;
    return bag.GetType().Name + ":" + Show(bag);
  }

  [JS]
  public string ConcreteBag(Dictionary<string, object?> bag) => Show(bag);

  [JS]
  public string MaybeBag(Dictionary<string, object?>? bag) => bag is null ? "none" : Show(bag);

  [JS]
  public string MaybeItems(IReadOnlyList<object?>? items) => items is null ? "none" : Show(items);

  [JS]
  public string Rows(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows) => string.Join("|", rows.Select(Show));

  [JS]
  public string Optional(int count, object? extra) => count.ToString(CultureInfo.InvariantCulture) + ":" + Show(extra);

  [JS]
  public string Settings(FreeFormSettings settings) => settings.Name + ":" + Show(settings.Extra) + ":" + Show(settings.Tags);

  [JS]
  public FreeFormSettings MakeSettings() =>
      new("n", new Dictionary<string, object?> { ["a"] = 1 }, new List<object?> { "t", null });

  [JS]
  public async Task<object?> LoadAsync(string key)
  {
    await Task.Yield();
    return new Dictionary<string, object?> { ["key"] = key, ["tags"] = new List<object?> { "a", 1 } };
  }

  // The value is read on a thread-pool thread after the await: it holds no handle.
  [JS]
  public async Task<string> ReadAfterAwaitAsync(object? value) => await Task.Run(() => Show(value));

  [JS]
  public object? Stored { get; set; }

  [JS]
  public string Transform(object? value, JavaScriptCallback<ValueTuple<object?>, object?> callback) =>
      Show(callback.Invoke(ValueTuple.Create(value)));

  [Event]
  public partial Func<IReadOnlyDictionary<string, object?>, Task> OnBag { get; }

  [JS]
  public Task EmitBagFromBackgroundAsync() =>
      Task.Run(() => OnBag(new Dictionary<string, object?> { ["from"] = "background", ["list"] = new List<object?> { 1 } }));

  [JS]
  public object? MakeBad(int which) =>
      new Dictionary<string, object?> { ["items"] = new List<object?> { 1, 2, BadValues[which] } };

  [JS]
  public object? MakeCycle()
  {
    var cycle = new Dictionary<string, object?>();
    cycle["self"] = cycle;
    return cycle;
  }

  private static string Show(object? value) => FreeFormValueCodecTests.Show(value);
}
