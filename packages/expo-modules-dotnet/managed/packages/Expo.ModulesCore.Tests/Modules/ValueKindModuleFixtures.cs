using Expo.JSI;

namespace Expo.ModulesCore.Tests.Modules;

public sealed record ValueKindProfile(string Name, string? Nickname);

[Union]
public abstract record ValueKindTextOrCount
{
  public sealed record Text(string Value) : ValueKindTextOrCount;
  public sealed record Count(int Value) : ValueKindTextOrCount;
}

[Union]
public abstract record ValueKindTextOrRaw
{
  public sealed record Text(string Value) : ValueKindTextOrRaw;
  public sealed record Raw(JavaScriptValue Value) : ValueKindTextOrRaw;
}

// Positions that read the value kind before a codec runs: a nullable parameter, a defaulted
// parameter, an optional and a required record field, and union case selection.
[ExpoModule("ValueKinds")]
public sealed partial class ValueKindsModule : Module
{
  public ValueKindsModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  [JS]
  public string Text(string? value) => value ?? "null";

  [JS]
  public int Count(int count = 3) => count;

  [JS]
  public string Nickname(ValueKindProfile profile) => profile.Nickname ?? "null";

  [JS]
  public string Choose(ValueKindTextOrCount value) => value switch
  {
    ValueKindTextOrCount.Text text => "text:" + text.Value,
    ValueKindTextOrCount.Count count => "count:" + count.Value,
    _ => "none",
  };

  [JS]
  public string KindOf(ValueKindTextOrRaw value) => value switch
  {
    ValueKindTextOrRaw.Raw raw => raw.Value.Kind.ToString(),
    _ => "text",
  };
}
