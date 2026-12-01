using System.Text;
using Expo.JSI.Interop;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Interop;

// A JavaScript throw during an ABI entry's JSI work returns one error code with the bare message,
// so managed code can tell it from a native failure.
public sealed unsafe class JavaScriptExceptionAbiTests
{
  private const int JavaScriptExceptionCode = 1000;

  [Theory]
  // A function expression, not an arrow: an arrow is not a constructor, so the construct call
  // would throw a TypeError before the body runs.
  [InlineData("(function () { throw new Error('nope'); })", "nope")]
  [InlineData("(function () { throw 'plain'; })", "plain")]
  [InlineData("(function () { throw 7; })", "7")]
  [InlineData("(function () { throw true; })", "true")]
  [InlineData("(function () { throw undefined; })", "undefined")]
  [InlineData("(function () { throw null; })", "null")]
  [InlineData("(function () { throw 1.5e21; })", "1.5e+21")]
  public void EachCallEntryReportsTheThrownMessage(string source, string message)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var function = fixture.Evaluate(source, "abi-call-throws.js");
      using var receiver = runtime.CreateObject();
      using var receiverValue = receiver.AsValue();

      AssertJavaScriptException(jsi.Api->CallFunction(jsi.RuntimeHandle, function.Handle, []), message);
      AssertJavaScriptException(
          jsi.Api->CallFunctionWithThis(jsi.RuntimeHandle, function.Handle, receiverValue.Handle, []), message);
      AssertJavaScriptException(jsi.Api->CallFunctionAsConstructor(jsi.RuntimeHandle, function.Handle, []), message);
      return true;
    });
  }

  // A thrown symbol has no useful string form; the clause must still report a message and not crash.
  [Fact]
  public void AThrownSymbolReportsAMessage()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var function = fixture.Evaluate("(function () { throw Symbol('s'); })", "abi-symbol-throws.js");
      var result = jsi.Api->CallFunction(jsi.RuntimeHandle, function.Handle, []);
      Assert.Equal(0, result.Ok);
      Assert.Equal(JavaScriptExceptionCode, result.Error.Code);
      Assert.False(string.IsNullOrEmpty(result.Error.GetMessageAndRelease()));
      return true;
    });
  }

  [Fact]
  public void EntriesThatRunGettersSettersAndTrapsReportTheThrownMessage()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var target = fixture.Evaluate(
          "({ get x() { throw new Error('get'); }, set y(v) { throw new Error('set'); }, toString() { throw new Error('str'); } })",
          "abi-object-throws.js");
      using var proxy = fixture.Evaluate(
          "new Proxy({}, { ownKeys() { throw new Error('keys'); } })", "abi-proxy-throws.js");
      using var array = fixture.Evaluate(
          "(() => { const a = [0]; Object.defineProperty(a, '0', { get() { throw new Error('index'); }, set(v) { throw new Error('index set'); } }); return a; })()",
          "abi-array-throws.js");
      using var one = runtime.CreateNumber(1);

      AssertJavaScriptException(jsi.Api->GetObjectProperty(jsi.RuntimeHandle, target.Handle, "x"u8), "get");
      AssertJavaScriptException(jsi.Api->SetObjectProperty(jsi.RuntimeHandle, target.Handle, "y"u8, one.Handle), "set");
      AssertJavaScriptException(jsi.Api->GetArrayValueAtIndex(jsi.RuntimeHandle, array.Handle, 0), "index");
      AssertJavaScriptException(jsi.Api->SetArrayValueAtIndex(jsi.RuntimeHandle, array.Handle, 0, one.Handle), "index set");
      var names = jsi.Api->GetObjectOwnPropertyNames(jsi.RuntimeHandle, proxy.Handle);
      Assert.Equal(JavaScriptExceptionCode, names.Error.Code);
      Assert.Equal("keys", names.Error.GetMessageAndRelease());
      return true;
    });
  }

  [Fact]
  public void AnEntryThatFailsForAnotherReasonKeepsItsCode()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var jsi = runtime.Context;
      using var number = runtime.CreateNumber(1);
      var result = jsi.Api->CallFunction(jsi.RuntimeHandle, number.Handle, []);
      Assert.False(result.IsOk);
      Assert.Equal(105, result.Error.Code);
      Assert.Equal("Value is not a function.", result.Error.GetMessageAndRelease());
      return true;
    });
  }

  private static void AssertJavaScriptException(ExpoJsiValueResult result, string message)
  {
    Assert.Equal(0, result.Ok);
    Assert.Equal(0, (nint)result.Value);
    Assert.Equal(JavaScriptExceptionCode, result.Error.Code);
    Assert.Equal(message, result.Error.GetMessageAndRelease());
  }

  private static void AssertJavaScriptException(ExpoJsiError error, string message)
  {
    Assert.Equal(JavaScriptExceptionCode, error.Code);
    Assert.Equal(message, error.GetMessageAndRelease());
  }
}
