using System.Globalization;
using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct DateTimeOffsetCodec : IJavaScriptCodec<DateTimeOffset>
{
  public static DateTimeOffset Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      DateTimeOffset.Parse(value.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

  public static DateTimeOffset Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      DateTimeOffset.Parse(value.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

  public static JavaScriptValue Encode(DateTimeOffset value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateString(value.ToString("O", CultureInfo.InvariantCulture));

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.String;

  // The decode rejects text that is not a date, so it runs before the next field is read.
  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Value;

  public static DateTimeOffset DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      DateTimeOffset.Parse(
          arguments.GetString(index), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

  public static JavaScriptResult EncodeResult(
      DateTimeOffset value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromString(value.ToString("O", CultureInfo.InvariantCulture));
}
