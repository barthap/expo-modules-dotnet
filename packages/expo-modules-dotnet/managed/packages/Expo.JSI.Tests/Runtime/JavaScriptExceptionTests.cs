using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

public sealed class JavaScriptExceptionTests
{
  [Theory]
  [InlineData("(function () { throw new Error('nope'); })", "nope")]
  [InlineData("(function () { throw 'plain'; })", "plain")]
  public void CallsThrowJavaScriptExceptionWithTheBareMessage(string source, string message)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "exception-call.js");
      using var function = value.AsFunction();
      using var receiver = runtime.CreateObject();

      foreach (var call in new Action[]
      {
        () => function.Call().Dispose(),
        () => function.CallWithThis(receiver).Dispose(),
        () => function.CallAsConstructor().Dispose(),
      })
      {
        var error = Assert.Throws<JavaScriptException>(call);
        Assert.Equal(message, error.Message);
        Assert.Null(error.Code);
        Assert.Null(error.JavaScriptStack);
      }
      return true;
    });
  }

  [Fact]
  public void PropertyAccessAndStringCoercionThrowJavaScriptException()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(
          "({ get x() { throw new Error('get'); }, set y(v) { throw new Error('set'); }, toString() { throw new Error('str'); } })",
          "exception-object.js");
      using var target = value.AsObject();
      using var one = runtime.CreateNumber(1);

      Assert.Equal("get", Assert.Throws<JavaScriptException>(() => target.GetProperty("x").Dispose()).Message);
      Assert.Equal("set", Assert.Throws<JavaScriptException>(() => target.SetProperty("y", one)).Message);
      Assert.Equal("str", Assert.Throws<JavaScriptException>(() => value.Ref.CoerceToString()).Message);
      return true;
    });
  }

  // IsPromise and IsError go through the second error mapper, in ExpoJsiApi.
  [Fact]
  public void APromiseCheckThatRunsAThrowingGetterThrowsJavaScriptException()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var setup = fixture.Evaluate(
          "Object.defineProperty(globalThis, 'Promise', { configurable: true, get() { throw new Error('no Promise'); } }); true",
          "exception-promise-getter.js");
      using var target = runtime.CreateObject();
      using var value = target.AsValue();

      Assert.Equal("no Promise", Assert.Throws<JavaScriptException>(() => _ = value.IsPromise).Message);
      return true;
    });
  }

  [Fact]
  public void ANativeFailureKeepsInvalidOperationException()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var number = runtime.CreateNumber(1);
      var error = Assert.Throws<InvalidOperationException>(() => number.AsObject().Dispose());
      Assert.IsNotType<JavaScriptException>(error);
      Assert.StartsWith("Native JSI error ", error.Message, StringComparison.Ordinal);
      return true;
    });
  }
}
