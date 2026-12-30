using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Expo.JSI.Interop;
using Expo.JSI.Internal;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Interop;

// The native side of the slots, with raw callbacks, so nothing of the managed trampoline takes part.
// @ref docs/specs/runtime-and-abi.md "Host Function Calls Pass Slots"
public sealed unsafe class HostFunctionSlotAbiTests
{
  private delegate ExpoJsiHostFunctionStatus RawBody(RawCall call);

  private readonly struct RawCall(
      ExpoJsiSlot* slots, uint slotCount, uint argumentCount, ExpoJsiHostFunctionResult* result)
  {
    public ExpoJsiSlot* Slots { get; } = slots;
    public uint SlotCount { get; } = slotCount;
    public uint ArgumentCount { get; } = argumentCount;
    public ExpoJsiHostFunctionResult* Result { get; } = result;
  }

  private static int stringReleases;

  // Only a declared kind and a declared flag give a plain slot. Each other argument is a VALUE.
  [Theory]
  [InlineData(JavaScriptSlotKind.Bool, "Value,Value,Bool,Value,Value,Value")]
  [InlineData(JavaScriptSlotKind.Number, "Value,Value,Value,Number,Value,Value")]
  [InlineData(JavaScriptSlotKind.String, "Value,Value,Value,Value,String,Value")]
  [InlineData(JavaScriptSlotKind.Value, "Value,Value,Value,Value,Value,Value")]
  [InlineData(JavaScriptSlotKind.Number | JavaScriptSlotKind.AcceptsUndefined, "Undefined,Value,Value,Number,Value,Value")]
  [InlineData(JavaScriptSlotKind.Value | JavaScriptSlotKind.AcceptsNull, "Value,Null,Value,Value,Value,Value")]
  public void TheDeclaredKindDecidesTheSlot(JavaScriptSlotKind kind, string expected)
  {
    var tags = new List<ExpoJsiSlotTag>();
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "raw", [kind], call =>
      {
        tags.Add(call.Slots[0].Tag);
        return ExpoJsiHostFunctionStatus.Return;
      });
      fixture.Evaluate("[undefined, null, false, 1, 'a', {}].forEach(v => raw(v))", "raw-tags.js").Dispose();
      return true;
    });
    Assert.Equal(expected, string.Join(',', tags));
  }

  // A call lowers only the arguments that it got and that the signature declares. Without a
  // signature it passes all of them.
  [Theory]
  [InlineData(true, 0, 0)]
  [InlineData(true, 1, 1)]
  [InlineData(true, 20, 2)]
  [InlineData(false, 0, 0)]
  [InlineData(false, 8, 8)]
  [InlineData(false, 200, 200)]
  public void SlotCountFollowsTheSignature(bool signature, int passed, int slots)
  {
    var seen = (Slots: uint.MaxValue, Arguments: uint.MaxValue);
    var values = 0;
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(
          runtime,
          "raw",
          signature ? [JavaScriptSlotKind.Number, JavaScriptSlotKind.String] : null,
          call =>
          {
            seen = (call.SlotCount, call.ArgumentCount);
            for (uint index = 0; index < call.SlotCount; index++)
            {
              values += call.Slots[index].Tag == ExpoJsiSlotTag.Value ? 1 : 0;
            }
            return ExpoJsiHostFunctionStatus.Return;
          });
      fixture.Evaluate($"raw(...Array({passed}).fill(1))", "raw-count.js").Dispose();
      return true;
    });
    Assert.Equal(((uint)slots, (uint)passed), seen);
    // With the signature, only the number for the string parameter is not plain.
    Assert.Equal(signature ? Math.Max(0, slots - 1) : slots, values);
  }

  // Native releases the text once: after the copy, when the runtime ended before the copy, and when
  // the result has no meaning.
  [Theory]
  [InlineData(ExpoJsiHostFunctionStatus.Return, false, "text")]
  [InlineData(ExpoJsiHostFunctionStatus.Return, true, "Native JSI error 2")]
  [InlineData(ExpoJsiHostFunctionStatus.ThrowError, false, "Managed host function failed.")]
  [InlineData(ExpoJsiHostFunctionStatus.ThrowValue, false, "Managed host function failed.")]
  [InlineData((ExpoJsiHostFunctionStatus)99, false, "Managed host function failed.")]
  internal void AStringResultIsReleasedOnce(ExpoJsiHostFunctionStatus status, bool endRuntime, string expected)
  {
    stringReleases = 0;
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "raw", [], call =>
      {
        ExpoJsiApi.WriteStringResult("text", call.Result);
        call.Result->Capacity = 77;
        call.Result->Release = &CountStringRelease;
        if (endRuntime)
        {
          fixture.PrepareRuntimeForInvalidation();
        }
        return status;
      });
      // The script always throws, because no value can be read after the runtime ended.
      var error = Record.Exception(() => fixture.Evaluate(
          "let text; try { text = raw(); } catch (e) { text = e.message; } throw new Error('got ' + text);",
          "raw-string.js"));
      Assert.Contains($"got {(endRuntime ? "System.InvalidOperationException: " : string.Empty)}{expected}", error?.Message);
      return true;
    });
    Assert.Equal(1, stringReleases);
  }

  // A result that no managed code of this version writes must be an error and not a wrong value.
  [Theory]
  [InlineData(6u, 0u)]
  [InlineData((uint)ExpoJsiSlotTag.Value, 0u)]
  [InlineData((uint)ExpoJsiSlotTag.String, 4u)]
  public void AResultWithoutMeaningThrows(uint tag, uint length)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      Install(runtime, "raw", [], call =>
      {
        call.Result->Slot.Tag = (ExpoJsiSlotTag)tag;
        call.Result->Slot.Length = length;
        return ExpoJsiHostFunctionStatus.Return;
      });
      using var result = fixture.Evaluate(
          "try { 'no error: ' + raw(); } catch (e) { e.message; }", "raw-invalid.js");
      Assert.Equal("Managed host function failed.", result.AsString());
      return true;
    });
  }

  [Fact]
  public void ASignatureWithoutItsKindsFailsTheCreation()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      var signature = new ExpoJsiSignature { Parameters = null, ParameterCount = 1 };
      var result = jsi.Api->CreateHostFunctionValue(
          jsi.RuntimeHandle, "raw"u8, 0, &signature, &Invoke, 0, null);
      Assert.False(result.IsOk);
      var error = Assert.Throws<InvalidOperationException>(
          () => JsiContext.ThrowNativeError(result.Error, "no message"));
      Assert.Equal("Native JSI error 189: Host function signature has no parameter kinds.", error.Message);
      return true;
    });
  }

  private static void Install(
      JavaScriptRuntime runtime, string name, JavaScriptSlotKind[]? kinds, RawBody body)
  {
    var jsi = runtime.Context;
    var context = GCHandle.ToIntPtr(GCHandle.Alloc(body));
    ExpoJsiValueResult result;
    fixed (JavaScriptSlotKind* parameters = kinds)
    {
      var signature = new ExpoJsiSignature
      {
        Parameters = parameters,
        ParameterCount = (uint)(kinds?.Length ?? 0),
      };
      result = jsi.Api->CreateHostFunctionValue(
          jsi.RuntimeHandle,
          Encoding.UTF8.GetBytes(name),
          0,
          kinds is null ? null : &signature,
          &Invoke,
          context,
          &Release);
    }
    if (!result.IsOk)
    {
      GCHandle.FromIntPtr(context).Free();
      JsiContext.ThrowNativeError(result.Error, "Failed to create the raw host function.");
    }
    using var function = new JavaScriptFunction(jsi, result.Value);
    using var functionValue = function.AsValue();
    using var global = runtime.Global();
    global.SetProperty(name, functionValue);
  }

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiHostFunctionStatus Invoke(
      nint context,
      nint runtime,
      nint thisValue,
      ExpoJsiSlot* slots,
      uint slotCount,
      uint argumentCount,
      ExpoJsiHostFunctionResult* result) =>
      ((RawBody)GCHandle.FromIntPtr(context).Target!)(new RawCall(slots, slotCount, argumentCount, result));

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static void Release(nint context) => GCHandle.FromIntPtr(context).Free();

  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static void CountStringRelease(byte* data, nuint length, nuint capacity)
  {
    if (length == 4 && capacity == 77)
    {
      stringReleases++;
    }
    NativeMemory.Free(data);
  }
}
