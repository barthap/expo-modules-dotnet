using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct BoolCodec : IJavaScriptCodec<bool>
{
  public static bool Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value.AsBool();

  public static bool Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      value.AsBool();

  public static JavaScriptValue Encode(bool value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateBool(value);

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.Bool;

  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Bool;

  public static bool DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      arguments.GetBool(index);

  public static JavaScriptResult EncodeResult(bool value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromBool(value);
}
