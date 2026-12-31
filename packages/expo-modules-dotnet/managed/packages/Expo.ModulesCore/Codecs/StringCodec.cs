using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct StringCodec : IJavaScriptCodec<string>
{
  public static string Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value.AsString();

  public static string Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value.AsString();

  public static JavaScriptValue Encode(string value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateString(value);

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.String;

  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.String;

  public static string DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      arguments.GetString(index);

  public static JavaScriptResult EncodeResult(string value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromString(value);
}
