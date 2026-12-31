using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

// Selects the members of a child codec. A static virtual member cannot call the other static members
// of its codec, so the interface cannot give defaults that fall back to Decode and Encode.
internal static class CodecSlots
{
  public static T Decode<T, TCodec>(
      JavaScriptArguments arguments, uint index, JavaScriptRuntime runtime, DotnetRuntimeContext context)
      where TCodec : IJavaScriptCodec<T> =>
      IsPlain<T, TCodec>()
          ? TCodec.DecodeArgument(arguments, index, runtime, context)
          : TCodec.Decode(arguments.GetValue(index), runtime, context);

  public static JavaScriptResult Encode<T, TCodec>(T value, JavaScriptRuntime runtime, DotnetRuntimeContext context)
      where TCodec : IJavaScriptCodec<T> =>
      IsPlain<T, TCodec>()
          ? TCodec.EncodeResult(value, runtime, context)
          : JavaScriptResult.FromValue(TCodec.Encode(value, runtime, context));

  private static bool IsPlain<T, TCodec>()
      where TCodec : IJavaScriptCodec<T> => TCodec.SlotKind != JavaScriptSlotKind.Value;
}
