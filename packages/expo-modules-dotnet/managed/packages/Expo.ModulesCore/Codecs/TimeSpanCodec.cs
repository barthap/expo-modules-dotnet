using System.Globalization;
using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct TimeSpanCodec : IJavaScriptCodec<TimeSpan>
{
  public static TimeSpan Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TimeSpan.Parse(value.AsString(), CultureInfo.InvariantCulture);

  public static TimeSpan Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TimeSpan.Parse(value.AsString(), CultureInfo.InvariantCulture);

  public static JavaScriptValue Encode(TimeSpan value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateString(value.ToString("c", CultureInfo.InvariantCulture));

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.String;

  // The decode rejects text that is not a duration, so it runs before the next field is read.
  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Value;

  public static TimeSpan DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      TimeSpan.Parse(arguments.GetString(index), CultureInfo.InvariantCulture);

  public static JavaScriptResult EncodeResult(TimeSpan value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromString(value.ToString("c", CultureInfo.InvariantCulture));
}
