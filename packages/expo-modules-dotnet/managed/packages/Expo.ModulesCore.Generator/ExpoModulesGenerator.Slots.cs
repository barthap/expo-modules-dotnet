using System.Text;

namespace Expo.ModulesCore.Generator;

/// <summary>How the arguments and the result of an emitted function cross the native boundary.</summary>
internal enum ExpoSlotMode
{
  /// <summary>Values of a plain codec cross without a JavaScript value.</summary>
  Plain,

  /// <summary>Each argument, each result, and each record field is a JavaScript value.</summary>
  AllValues,

  /// <summary>The arguments are the elements of a JavaScript array.</summary>
  JavaScriptArray,
}

public sealed partial class ExpoModulesGenerator
{
  // A test project sets this MSBuild property to run its modules through the code that handles
  // arguments of the wrong type and values without a plain form. A product build never sets it.
  // @ref docs/specs/hermes-testhost.md "All-Value Slots Test Switch"
  private const string AllValueSlotsOption = "build_property.ExpoModulesTestAllValueSlots";

  private const string SlotKindTypeName = "global::Expo.JSI.JavaScriptSlotKind";
  private const string FieldKindTypeName = "global::Expo.JSI.JavaScriptFieldKind";
  private const string HostFunctionResultTypeName = "global::Expo.JSI.JavaScriptResult";

  private static bool UsesPlainSlot(ExpoCodecDescriptor? codec, ExpoSlotMode slotMode) =>
      slotMode == ExpoSlotMode.Plain && codec is { HasPlainSlot: true };

  private static string GetSlotKind(ExpoCodecDescriptor? codec, ExpoSlotMode slotMode) =>
      UsesPlainSlot(codec, slotMode) ? $"{codec!.Expression}.SlotKind" : $"{SlotKindTypeName}.Value";

  // Only undefined selects a default. Null of a parameter that is not nullable still arrives as a
  // JavaScript value, so the codec makes its error.
  private static string GetSlotKind(ExpoParameterModel parameter, ExpoSlotMode slotMode) =>
      parameter.HasDefaultValue && slotMode == ExpoSlotMode.Plain
          ? $"{GetSlotKind(parameter.Codec, slotMode)} | {SlotKindTypeName}.AcceptsUndefined"
          : GetSlotKind(parameter.Codec, slotMode);

  // Whether a record field uses the FieldKind, DecodeArgument, and EncodeResult of its codec.
  private static bool UsesFieldSlot(ExpoCodecDescriptor codec, ExpoSlotMode slotMode) =>
      slotMode == ExpoSlotMode.Plain && (codec.HasPlainSlot || codec.IsNullableForm);

  // As for a parameter, only undefined selects a default.
  private static string GetFieldKind(ExpoGeneratedRecordFieldModel field, ExpoSlotMode slotMode)
  {
    var kind = UsesFieldSlot(field.Codec, slotMode) ? $"{field.Codec.Expression}.FieldKind" : $"{SlotKindTypeName}.Value";
    return field.Kind == ExpoRecordFieldKind.Defaulted && slotMode == ExpoSlotMode.Plain
        ? $"{kind} | {SlotKindTypeName}.AcceptsUndefined"
        : kind;
  }

  private static string GetSignature(IEnumerable<string> slotKinds) =>
      $"new {SlotKindTypeName}[] {{ {string.Join(", ", slotKinds)} }}";

  private static string GetSignature(ExpoFunctionModel function, ExpoSlotMode slotMode) =>
      GetSignature(function.Parameters.Values.Select(parameter => GetSlotKind(parameter, slotMode)));

  private static string GetSetterSlotKind(ExpoPropertyModel property, ExpoSlotMode slotMode) =>
      GetSlotKind(property.HasSetter ? property.Codec : null, slotMode);

  private static void EmitHostFunctionHeader(StringBuilder builder, string name, string runtimeParameterName = "runtime")
  {
    builder.AppendLine();
    builder.AppendLine($"  private static {HostFunctionResultTypeName} {name}(");
    builder.AppendLine($"      global::Expo.JSI.JavaScriptRuntime {runtimeParameterName},");
    builder.AppendLine("      global::Expo.JSI.JavaScriptValueRef thisValue,");
    builder.AppendLine("      global::Expo.JSI.JavaScriptArguments arguments,");
    builder.AppendLine("      object context)");
    builder.AppendLine("  {");
  }

  private static string GetValueResult(string expression) =>
      $"{HostFunctionResultTypeName}.FromValue({expression})";

  private static string GetUndefinedResult(ExpoSlotMode slotMode) =>
      slotMode == ExpoSlotMode.Plain
          ? $"{HostFunctionResultTypeName}.Undefined"
          : GetValueResult("runtime.CreateUndefined()");

  private static string GetEncodedResult(ExpoCodecDescriptor codec, string value, ExpoSlotMode slotMode) =>
      UsesPlainSlot(codec, slotMode)
          ? $"{codec.Expression}.EncodeResult({value}, runtime, __expoRuntimeContext)"
          : GetValueResult($"{codec.Expression}.Encode({value}, runtime, __expoRuntimeContext)");
}
