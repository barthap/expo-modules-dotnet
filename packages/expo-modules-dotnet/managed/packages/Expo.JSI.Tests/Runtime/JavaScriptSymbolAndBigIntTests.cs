using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

// The bridge reads the kind of a symbol and of a bigint as Undefined, because the value kinds have
// no entry for them. A retained copy and a call argument still carry the real value, so managed
// code can name it through Object.prototype.toString. The typed array codecs rely on this for the
// text of a rejected symbol or bigint.
public sealed class JavaScriptSymbolAndBigIntTests
{
  [Theory]
  [InlineData("Symbol('x')", "[object Symbol]")]
  [InlineData("5n", "[object BigInt]")]
  [InlineData("undefined", "[object Undefined]")]
  public void RetainedValueKeepsItsTagThroughACallArgument(string source, string tag)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate(source, "symbol-bigint-retain.js");
      Assert.Equal(JavaScriptValueKind.Undefined, value.Kind);

      using var retained = value.Retain();
      Assert.Equal(tag, ToStringTag(runtime, retained));
      return true;
    });
  }

  [Theory]
  [InlineData("Symbol('x')", "[object Symbol]", false)]
  [InlineData("5n", "[object BigInt]", false)]
  [InlineData("undefined", "[object Undefined]", true)]
  public void HostFunctionArgumentKeepsItsTag(string source, string tag, bool isUndefined)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var global = runtime.Global();
      using var function = runtime.CreateHostFunction(
          "tagOf",
          1,
          (callbackRuntime, thisValue, arguments, context) =>
          {
            var argument = arguments.GetValue(0);
            Assert.Equal(JavaScriptValueKind.Undefined, argument.Kind);
            using var retained = argument.Retain();
            using var undefinedValue = callbackRuntime.CreateUndefined();
            Assert.Equal(isUndefined, callbackRuntime.StrictEquals(retained, undefinedValue));
            return callbackRuntime.CreateString(ToStringTag(callbackRuntime, retained));
          },
          new object()
      );
      using var functionValue = function.AsValue();
      global.SetProperty("tagOf", functionValue);

      using var result = fixture.Evaluate($"globalThis.tagOf({source})", "symbol-bigint-argument.js");
      Assert.Equal(tag, result.AsString());
      return true;
    });
  }

  // Object.prototype.toString.call(value), through Function.prototype.call, because the receiver of
  // CallWithThis is an object and the value here is not one.
  private static string ToStringTag(JavaScriptRuntime runtime, JavaScriptValue value)
  {
    using var global = runtime.Global();
    using var objectValue = global.GetProperty("Object");
    using var objectConstructor = objectValue.AsObject();
    using var prototypeValue = objectConstructor.GetProperty("prototype");
    using var objectPrototype = prototypeValue.AsObject();
    using var toStringValue = objectPrototype.GetProperty("toString");
    using var toString = toStringValue.AsObject();
    using var callValue = toString.GetProperty("call");
    using var call = callValue.AsFunction();
    using var tag = call.CallWithThis(toString, value);
    return tag.AsString();
  }
}
