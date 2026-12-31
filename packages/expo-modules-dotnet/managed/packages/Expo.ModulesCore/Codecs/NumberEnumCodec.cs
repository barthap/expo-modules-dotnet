using System.Globalization;
using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

public readonly struct NumberEnumCodec<TEnum> : IJavaScriptCodec<TEnum>
    where TEnum : struct, Enum
{
  public static TEnum Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      FromNumber(value.AsDouble());

  public static TEnum Decode(JavaScriptValue value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      FromNumber(value.AsDouble());

  public static JavaScriptValue Encode(TEnum value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      runtime.CreateNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture));

  public static JavaScriptSlotKind SlotKind => JavaScriptSlotKind.Number;

  // The decode rejects a number that is not a member, so it runs before the next field is read.
  public static JavaScriptFieldKind FieldKind => JavaScriptSlotKind.Value;

  public static TEnum DecodeArgument(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      FromNumber(arguments.GetDouble(index));

  public static JavaScriptResult EncodeResult(TEnum value, JavaScriptRuntime runtime, DotnetRuntimeContext context) =>
      JavaScriptResult.FromNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture));

  private static TEnum FromNumber(double value)
  {
    var underlyingType = Enum.GetUnderlyingType(typeof(TEnum));
    var underlyingValue = Convert.ChangeType(value, underlyingType, CultureInfo.InvariantCulture);
    var converted = (TEnum)Enum.ToObject(typeof(TEnum), underlyingValue);
    if (Enum.IsDefined(typeof(TEnum), converted))
    {
      return converted;
    }

    throw new ArgumentException($"'{value}' is not a valid {typeof(TEnum).FullName} value.");
  }
}
