using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct UriCodec : IJavaScriptCodec<Uri>
{
  public static Uri Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      new(value.AsString(), UriKind.Absolute);

  public static Uri Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      new(value.AsString(), UriKind.Absolute);

  public static JavaScriptValue Encode(Uri value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateString(value.AbsoluteUri);

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.String;

  // The decode rejects text that is not a URI, so it runs before the next field is read.
  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Value;

  public static Uri DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      new(arguments.GetString(index), UriKind.Absolute);

  public static JavaScriptResult EncodeResult(Uri value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromString(value.AbsoluteUri);
}
