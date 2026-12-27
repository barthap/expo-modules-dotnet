using Expo.JSI;
using Expo.ModulesCore;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

public sealed class GeneratedMathAndTextModuleTests
{
  [Fact]
  public void DefaultGeneratedRegistrationCreatesModulesLazily()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var context = new DotnetRuntimeContext(runtime);
      MathModule.CreateCount = 0;
      TextModule.CreateCount = 0;

      GeneratedMathAndTextModuleProvider.Register(context);

      using var beforeAccess = fixture.Evaluate(
          "Object.keys(globalThis._expoDotnet.modules).join(',') + ':' + " +
          "String(globalThis._expoDotnet.modules.Unknown)",
          "generated-lazy-before-access.js"
      );
      Assert.Equal("Math,Text:undefined", beforeAccess.AsString());
      Assert.Equal(0, MathModule.CreateCount);
      Assert.Equal(0, TextModule.CreateCount);

      using var result = fixture.Evaluate(
          "globalThis._expoDotnet.modules.Math.add(41.5, true)",
          "generated-lazy-call.js"
      );

      Assert.Equal(42.5, result.AsDouble());
      Assert.Equal(1, MathModule.CreateCount);
      Assert.Equal(0, TextModule.CreateCount);
      return true;
    });
  }

  [Fact]
  public void GeneratedLookingCodeAugmentsExistingNativeModuleObject()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var _ = fixture.Evaluate(
          "globalThis.expo = { modules: { Math: { nativeValue: 7 } } }; true",
          "modules-core-existing-module-setup.js"
      );

      using var context = new DotnetRuntimeContext(runtime);
      using var modules = context.ModuleRegistry.GetOrCreateExpoModulesObject();
      GeneratedMathAndTextModuleProvider.Register(context, modules);

      using var result = fixture.Evaluate(
          "globalThis.expo.modules.Math.nativeValue + globalThis.expo.modules.Math.add(41.5, true)",
          "modules-core-existing-module-add.js"
      );

      Assert.Equal(JavaScriptValueKind.Number, result.Kind);
      Assert.Equal(49.5, result.AsDouble());
      return true;
    });
  }

  private sealed class MathModule
  {
    public static int CreateCount { get; set; }

    public MathModule()
    {
      CreateCount++;
    }

    public double Add(double value, bool shouldAddOne) =>
        shouldAddOne ? value + 1.0 : value;
  }

  private sealed class TextModule
  {
    public static int CreateCount { get; set; }

    public TextModule()
    {
      CreateCount++;
    }
  }

  private static class GeneratedMathAndTextModuleProvider
  {
    public static void Register(DotnetRuntimeContext context)
    {
      ArgumentNullException.ThrowIfNull(context);
      context.ModuleRegistry.RegisterLazyModule(
          new LazyModuleDefinition(
              "Math",
              static (context, modules) => RegisterMath(context, modules)
          )
      );
      context.ModuleRegistry.RegisterLazyModule(
          new LazyModuleDefinition(
              "Text",
              static (context, modules) => RegisterText(context, modules)
          )
      );
    }

    public static void Register(DotnetRuntimeContext context, JavaScriptObject modules)
    {
      ArgumentNullException.ThrowIfNull(context);
      ArgumentNullException.ThrowIfNull(modules);
      using var math = RegisterMath(context, modules);
      using var text = RegisterText(context, modules);
    }

    private static JavaScriptObject RegisterMath(DotnetRuntimeContext context, JavaScriptObject modules)
    {
      var math = context.ModuleRegistry.DefineModule(modules, "Math");
      try
      {
        var mathModule = context.ModuleRegistry.GetOrCreateModule("Math", static () => new MathModule());
        GeneratedFunction.DefineSync(
            context,
            math,
            "add",
            2,
            MathAddHostFunction,
            mathModule
        );
        return math;
      }
      catch
      {
        math.Dispose();
        throw;
      }
    }

    private static JavaScriptObject RegisterText(DotnetRuntimeContext context, JavaScriptObject modules)
    {
      var text = context.ModuleRegistry.DefineModule(modules, "Text");
      try
      {
        context.ModuleRegistry.GetOrCreateModule("Text", static () => new TextModule());
        return text;
      }
      catch
      {
        text.Dispose();
        throw;
      }
    }

    private static JavaScriptValue MathAddHostFunction(
        JavaScriptRuntime runtime,
        JavaScriptValueRef thisValue,
        JavaScriptArguments arguments,
        object context)
    {
      GeneratedFunction.RequireArgumentCount("Math.add", arguments, 2);

      var __expoRuntimeContext = GeneratedFunction.CurrentRuntimeContext;
      var module = (MathModule)context;
      var value = DoubleCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);
      var shouldAddOne = BoolCodec.Decode(arguments.GetValue(1), runtime, __expoRuntimeContext);
      return DoubleCodec.Encode(module.Add(value, shouldAddOne), runtime, __expoRuntimeContext);
    }
  }
}
