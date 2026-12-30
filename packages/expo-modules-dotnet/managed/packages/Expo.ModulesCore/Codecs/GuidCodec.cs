using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct GuidCodec : IJavaScriptCodec<Guid>
{
  public static Guid Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Guid.Parse(value.AsString());

  public static Guid Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Guid.Parse(value.AsString());

  public static JavaScriptValue Encode(Guid value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateString(value.ToString("D"));

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.String;

  // The decode rejects an ID that is not valid, so it runs before the next field is read.
  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Value;

  public static Guid DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      Guid.Parse(arguments.GetString(index));

  public static JavaScriptResult EncodeResult(Guid value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromString(value.ToString("D"));
}
