using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Expo.ModulesCore.Generator.Tests;

public sealed partial class ExpoModulesGeneratorTests
{
  [Theory]
  [InlineData("[JS] public JavaScriptCallback<string> Direct { get; } = null!;", "Direct")]
  [InlineData("[JS] public System.Collections.Generic.IReadOnlyList<JavaScriptCallback<string>> Nested { get; } = null!;", "Nested")]
  public void GeneratorRejectsReadableCallbackPropertyTypes(string property, string propertyName)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class PropertiesModule
        {
          {{property}}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI015");
    Assert.Contains(propertyName, diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorAllowsRecordPropertyWithUnencodedCallbackMember()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Value(string Name)
        {
          public JavaScriptCallback<string>? Callback => null;
        }

        [ExpoModule]
        public sealed partial class PropertiesModule
        {
          [JS] public Value Current { get; } = new("value");
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorUsesPropertySymbolNamesForAccessorCallbacks()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        public sealed partial class PropertiesModule
        {
          [JS("a-b")] public bool First { get; }
          [JS("a_b")] public bool Second { get; }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("\"a-b\"", source);
    Assert.Contains("\"a_b\"", source);
    Assert.Contains("Properties_First_Getter", source);
    Assert.Contains("Properties_Second_Getter", source);
  }

  [Fact]
  public void GeneratorEmitsAccessorPropertiesWithLowerCamelAndExplicitNames()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        public sealed partial class PropertiesModule
        {
          [JS] public bool Ready { get; set; }
          [JS] public bool IsReadOnly => true;
          [JS("isReady")] public bool ReadyWithExplicitName => true;
          [JS] internal string InternalGetter { get; private set; } = "internal";
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("GeneratedProperty.Define(", source);
    Assert.Contains("\"ready\"", source);
    Assert.Contains("\"isReadOnly\"", source);
    Assert.Contains("\"isReady\"", source);
    Assert.Contains("Properties_Ready_Getter", source);
    Assert.Contains("Properties_Ready_Setter", source);
    Assert.Contains("GeneratedFunction.RequireArgumentCount(\"Properties.ready\", arguments, 0);", source);
    Assert.Contains("GeneratedFunction.RequireArgumentCount(\"Properties.ready\", arguments, 1);", source);
    Assert.DoesNotContain("Properties_IsReadOnly_Setter", source);
    Assert.DoesNotContain("Properties_InternalGetter_Setter", source);
  }

  [Theory]
  [InlineData("[JS] public static bool Ready { get; } = true;", "Ready", "static")]
  [InlineData("[JS] public bool this[int index] => true;", "this[]", "indexed")]
  [InlineData("[JS] public bool Ready { private get; set; }", "Ready", "getter")]
  [InlineData("[JS] public bool Ready { set { } }", "Ready", "setter-only")]
  [InlineData("[JS] public bool Ready { get; init; }", "Ready", "init")]
  [InlineData("[JS] public bool this[int i] => true;", "this[]", "indexed")]
  public void GeneratorReportsUnsupportedJSPropertyShape(string property, string name, string shape)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class PropertiesModule
        {
          {{property}}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI014");
    Assert.Contains(name, diagnostic.GetMessage());
    Assert.Contains(shape, diagnostic.GetMessage(), StringComparison.OrdinalIgnoreCase);
  }

  [Theory]
  [InlineData("decimal", "System.Decimal")]
  [InlineData("System.Span<byte>", "Span")]
  [InlineData("System.ReadOnlySpan<byte>", "ReadOnlySpan")]
  public void GeneratorReportsUnsupportedJSPropertyCodec(string type, string expectedType)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class PropertiesModule
        {
          [JS] public {{type}} Value { get; set; }
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI015");
    Assert.Contains("Value", diagnostic.GetMessage());
    Assert.Contains(expectedType, diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsDuplicateJavaScriptPropertyName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        public sealed partial class PropertiesModule
        {
          [JS] public bool IsReady => true;
          [JS("isReady")] public bool Ready => true;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI016");
    Assert.Contains("Properties", diagnostic.GetMessage());
    Assert.Contains("isReady", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsMethodAndPropertyJavaScriptNameCollision()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        public sealed partial class PropertiesModule
        {
          [JS] public bool GetReady() => true;
          [JS("getReady")] public bool Ready => true;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI016");
    Assert.Contains("Properties", diagnostic.GetMessage());
    Assert.Contains("getReady", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorRejectsPropertyThatCollidesWithDuplicateMethodName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        public sealed partial class PropertiesModule
        {
          [JS("same")] public bool First() => true;
          [JS("same")] public bool Second() => true;
          [JS("same")] public bool Value => true;
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI005");
    var collision = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI016");
    Assert.Contains("Properties", collision.GetMessage());
    Assert.Contains("same", collision.GetMessage());
    Assert.DoesNotContain("GeneratedProperty.Define(", Assert.Single(result.GeneratedSources).Text);
  }

  [Fact]
  public void GeneratorReportsReservedObservingPropertyName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        [Events("change")]
        public sealed partial class PropertiesModule
        {
          [JS] public bool StartObserving => true;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI017");
    Assert.Contains("StartObserving", diagnostic.GetMessage());
    Assert.Contains("startObserving", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorEmitsBinaryCodecOwnershipAndSingleSpanCallbacks()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        using System;
        using System.Diagnostics.CodeAnalysis;
        using System.Threading.Tasks;
        using System.Diagnostics.CodeAnalysis;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BinaryModule
        {
          [JS]
          public ArrayBuffer Echo(ArrayBuffer value) => value.Retain();

          [JS]
          public byte[] EchoBytes(byte[] value) => value;

          [JS]
          public int Sum(ReadOnlySpan<byte> value) => value.Length;

          [JS]
          public ArrayBuffer Transform(ReadOnlySpan<byte> value) => ArrayBuffer.CopyFrom(value);
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("__expoArg0 = ArrayBufferCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);", source);
    Assert.Contains("ByteArrayCodec.Decode", source);
    Assert.Contains("__expoSpanBuffer0.WithReadOnlyBytes(__expoArg0 =>", source);
    Assert.Contains("module.Sum(__expoArg0)", source);
    // Returned buffers are encoded and then released in finally.
    Assert.Contains("__expoResult = module.Echo(__expoArg0);", source);
    Assert.Contains("__expoResult = __expoSpanBuffer0.WithReadOnlyBytes(__expoArg0 => module.Transform(__expoArg0));", source);
    Assert.Contains("return global::Expo.JSI.JavaScriptResult.FromValue(ArrayBufferCodec.Encode(__expoResult, runtime, __expoRuntimeContext));", source);
    Assert.Contains(
        "CodecRelease.Release<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>(__expoResult, ref __expoReleaseFailures);",
        source
    );
    Assert.DoesNotContain("using var __expoArg", source);
    Assert.DoesNotContain("using var __expoResult", source);
    Assert.DoesNotContain("__expoResult.Dispose();", source);
    Assert.DoesNotContain("__expoSpanBuffer1", source);
  }

  [Fact]
  public void GeneratorReportsMultidimensionalByteArrayParameter()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BinaryModule
        {
          [JS]
          public int Sum(byte[,] value) => value.Length;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI001");
    Assert.Contains("value", diagnostic.GetMessage());
    Assert.Contains("byte[", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsMultidimensionalByteArrayReturn()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BinaryModule
        {
          [JS]
          public byte[,] Create() => new byte[1, 1];
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI002");
    Assert.Contains("Create", diagnostic.GetMessage());
    Assert.Contains("byte[", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsMultipleSpanParameters()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        using System;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BinaryModule
        {
          [JS]
          public int Combine(Span<byte> first, ReadOnlySpan<byte> second) => first.Length + second.Length;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI013");
    Assert.Contains("Combine", diagnostic.GetMessage());
    Assert.Contains("first", diagnostic.GetMessage());
    Assert.Contains("second", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsAsyncSpanParameter()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        using System;
        using System.Threading.Tasks;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BinaryModule
        {
          [JS]
          public Task<int> SumAsync(ReadOnlySpan<byte> value) => Task.FromResult(value.Length);
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI012");
    Assert.Contains("SumAsync", diagnostic.GetMessage());
    Assert.Contains("value", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorUsesClaimOrAbandonForAsyncArrayBufferResults()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        using System.Threading.Tasks;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BinaryModule
        {
          [JS]
          public Task<ArrayBuffer> EchoAsync(ArrayBuffer value) => Task.FromResult(value.Retain());
        }
        """
    );

    AssertNoCompilerDiagnostics(result);
    var source = Assert.Single(result.GeneratedSources).Text;
    // ResolveOwned claims or abandons the result, and both paths release the result and the input.
    Assert.Contains("global::Expo.JSI.JavaScriptPromiseResult.ResolveOwned(", source);
    Assert.Contains(
        "new global::System.Runtime.CompilerServices.StrongBox<(global::Expo.ModulesCore.ArrayBuffer, global::Expo.ModulesCore.DotnetRuntimeContext, global::Expo.ModulesCore.ArrayBuffer)>((__expoResult, __expoRuntimeContext, __expoArg0))",
        source
    );
    Assert.DoesNotContain("static value => value.Dispose()", source);
  }

  [Fact]
  public void GeneratorEmitsMemoryByteCodecsAsOrdinaryCodecs()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class MemoryModule
        {
          [JS]
          public Memory<byte> Combine(Memory<byte> mutable, ReadOnlyMemory<byte> readOnly) => mutable;

          [JS]
          public Task<ReadOnlyMemory<byte>> CombineAsync(
              Memory<byte> mutable,
              ReadOnlyMemory<byte> readOnly) => Task.FromResult(readOnly);

          [JS]
          public double Use(JavaScriptCallback<ReadOnlyMemory<byte>> callback) => 0.0;

          [JS]
          public double UseMutable(JavaScriptCallback<Memory<byte>> callback) => 0.0;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("MemoryByteCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)", source);
    Assert.Contains("ReadOnlyMemoryByteCodec.Decode(arguments.GetValue(1), runtime, __expoRuntimeContext)", source);
    Assert.Contains("MemoryByteCodec.Encode(module.Combine(__expoArg0, __expoArg1), runtime, __expoRuntimeContext)", source);
    Assert.Contains("ReadOnlyMemoryByteCodec.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)", source);
    Assert.Contains("JavaScriptCallbackCodec<global::System.ReadOnlyMemory<byte>, ReadOnlyMemoryByteCodec>", source);
    Assert.Contains("JavaScriptCallbackCodec<global::System.Memory<byte>, MemoryByteCodec>", source);
    Assert.DoesNotContain("WithReadOnlyBytes", source);
    Assert.DoesNotContain("WithBytes", source);
  }

  [Theory]
  [InlineData("Memory<int>")]
  [InlineData("ReadOnlyMemory<int>")]
  public void GeneratorReportsUnsupportedNonByteMemoryTypes(string type)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class MemoryModule
        {
          [JS]
          public void RejectParameter({{type}} value) { }

          [JS]
          public {{type}} RejectReturn() => default;
        }
        """
    );

    Assert.Single(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI001");
    Assert.Single(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI002");
  }

  [Fact]
  public void GeneratorEmitsDeterministicProviderForAssembly()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class MathModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var generatedSource = Assert.Single(result.GeneratedSources);
    Assert.EndsWith(".g.cs", generatedSource.HintName);
    var source = generatedSource.Text;
    Assert.Contains("// <auto-generated", source);
    Assert.Contains("public static class ExpoModulesProvider_Expo_TestModules", source);
    Assert.Contains(
        "public static void Register(global::Expo.ModulesCore.DotnetRuntimeContext context)",
        source
    );
    Assert.Contains(
        "public static void Register(global::Expo.ModulesCore.DotnetRuntimeContext context, global::Expo.JSI.JavaScriptObject modules)",
        source
    );
    Assert.DoesNotContain("public static void Register(global::Expo.JSI.JavaScriptRuntime runtime", source);
    Assert.Contains("global::System.ArgumentNullException.ThrowIfNull(context);", source);
    Assert.Contains("context.ModuleRegistry.RegisterLazyModule(", source);
    Assert.Contains("new global::Expo.ModulesCore.LazyModuleDefinition(", source);
    Assert.DoesNotContain("using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();", source);
    Assert.Contains("global::System.ArgumentNullException.ThrowIfNull(modules);", source);
    Assert.Contains("context.ModuleRegistry.DefineModule(modules, \"MathModule\")", source);
    Assert.Contains("context.ModuleRegistry.GetOrCreateModule(\"MathModule\", static () => new global::Expo.TestModules.MathModule())", source);
    Assert.Contains("RegisterMathModule(context, modules)", source);
  }

  [Theory]
  [InlineData("FooModule")]
  [InlineData("Foo")]
  public void GeneratorUsesTheClassNameVerbatimAsTheDefaultModuleName(string className)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class {{className}}
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains($"context.ModuleRegistry.DefineModule(modules, \"{className}\")", source);
    Assert.Contains($"context.ModuleRegistry.GetOrCreateModule(\"{className}\", ", source);
  }

  [Fact]
  public void GeneratorAllowsUnnamedModulesWithAndWithoutModuleSuffixToCoexist()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class Foo
        {
        }

        [ExpoModule]
        public sealed partial class FooModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI006");
    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("context.ModuleRegistry.DefineModule(modules, \"Foo\")", source);
    Assert.Contains("context.ModuleRegistry.DefineModule(modules, \"FooModule\")", source);
  }

  [Fact]
  public void GeneratorKeepsTheExplicitModuleNameOverTheClassName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Named")]
        public sealed partial class FooModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("context.ModuleRegistry.DefineModule(modules, \"Named\")", source);
    Assert.DoesNotContain("DefineModule(modules, \"FooModule\")", source);
    Assert.DoesNotContain("DefineModule(modules, \"Foo\")", source);
  }

  [Fact]
  public void GeneratorEmitsDefaultAndExplicitFunctionNames()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Math")]
        public sealed partial class InternalMathModule
        {
          [JS]
          public double Add(double a, double b) => a + b;

          [JS]
          public string GetMessageAsync() => "message";

          [JS("ExactName")]
          public double Increment(double value) => value + 1.0;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("context.ModuleRegistry.DefineModule(modules, \"Math\")", source);
    Assert.Contains("context.ModuleRegistry.GetOrCreateModule(\"Math\", static () => new global::Expo.TestModules.InternalMathModule())", source);
    Assert.Contains("GeneratedFunction.DefineSync(", source);
    Assert.Contains("module_Math", source);
    Assert.Contains("\"add\"", source);
    Assert.Contains("\"getMessageAsync\"", source);
    Assert.Contains("\"ExactName\"", source);
    Assert.DoesNotContain("\"Add\"", source);
    Assert.Contains("module.Add(__expoArg0, __expoArg1)", source);
    Assert.Contains("module.GetMessageAsync()", source);
    Assert.Contains("module.Increment(__expoArg0)", source);
  }

  [Fact]
  public void GeneratorEmitsGenericNumberCodecs()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Math")]
        public sealed partial class MathModule
        {
          [JS]
          public int RoundTripInt(int value) => value;

          [JS]
          public int? RoundTripNullableInt(int? value) => value;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("NumberCodec<int>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)", source);
    Assert.Contains("NumberCodec<int>.EncodeResult(module.RoundTripInt(__expoArg0), runtime, __expoRuntimeContext)", source);
    Assert.Contains(
        "NullableCodec<int, NumberCodec<int>>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableCodec<int, NumberCodec<int>>.EncodeResult(module.RoundTripNullableInt(__expoArg0), runtime, __expoRuntimeContext)",
        source
    );
  }

  [Fact]
  public void GeneratorEmitsAsyncFunctionSourceShape()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        using System.Threading.Tasks;

        namespace Expo.TestModules;

        [ExpoModule("Async")]
        public sealed partial class AsyncModule
        {
          [JS]
          public async Task CompleteAsync(int promiseValue)
          {
            await Task.Yield();
          }

          [JS]
          public async Task<int> GetValueAsync(int result)
          {
            await Task.Yield();
            return result;
          }
        }
        """
    );

    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("GeneratedFunction.DefineAsync(", source);
    Assert.Contains("Async_completeAsync_HostFunction", source);
    Assert.Contains("Async_getValueAsync_HostFunction", source);
    Assert.Contains("JavaScriptPromiseResult.Resolve", source);
    Assert.Contains("runtime.CreateUndefined()", source);
    Assert.Contains("NumberCodec<int>.Encode", source);
    Assert.Contains("var __expoArg0 = NumberCodec<int>.DecodeArgument(arguments, 0, jsRuntime, __expoRuntimeContext);", source);
    Assert.Contains("using var __expoPromiseValue = jsRuntime.CreatePromise(", source);
    Assert.Contains("            await module.CompleteAsync(__expoArg0).ConfigureAwait(false);", source);
    Assert.Contains("            var __expoResult = await module.GetValueAsync(__expoArg0).ConfigureAwait(false);", source);
    Assert.Contains("return global::Expo.JSI.JavaScriptResult.FromValue(GeneratedFunction.CreateRejectedPromise(jsRuntime, exception));", source);
    Assert.Contains("NumberCodec<int>.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)", source);
    Assert.DoesNotContain("var promiseValue =", source);
    Assert.DoesNotContain("using var promiseValue =", source);
    Assert.DoesNotContain("var result =", source);
  }

  [Fact]
  public void GeneratorReportsUnsupportedParameterType()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public double Bad(decimal value) => 0.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI001");
    Assert.Contains("value", diagnostic.GetMessage());
    Assert.Contains("System.Decimal", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsUnsupportedCallbackArgumentCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public double Bad(JavaScriptCallback<ValueTuple<decimal>, string> callback) => 0.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI008");
    Assert.Contains("callback", diagnostic.GetMessage());
    Assert.Contains("Callback argument", diagnostic.GetMessage());
    Assert.Contains("decimal", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsUnsupportedCallbackResultCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public double Bad(JavaScriptCallback<ValueTuple<string>, decimal> callback) => 0.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI008");
    Assert.Contains("callback", diagnostic.GetMessage());
    Assert.Contains("Callback argument", diagnostic.GetMessage());
    Assert.Contains("result type", diagnostic.GetMessage());
    Assert.Contains("decimal", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsUnsupportedZeroArgumentCallbackResultCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public double Bad(JavaScriptCallback<decimal> callback) => 0.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI008");
    Assert.Contains("callback", diagnostic.GetMessage());
    Assert.Contains("result type", diagnostic.GetMessage());
    Assert.Contains("decimal", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorEmitsExplicitNestedEightArgumentValueTupleCallbackCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class CallbackModule
        {
          [JS]
          public string Use(
              JavaScriptCallback<ValueTuple<string, string, string, string, string, string, string, ValueTuple<string>>, string> callback) => "";
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("JavaScriptCallbackCodec<", source);
    Assert.Contains("ValueTupleCodec<", source);
  }

  [Fact]
  public void GeneratorReportsUnsupportedReturnType()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public decimal Bad(double value) => 0m;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI002");
    Assert.Contains("Bad", diagnostic.GetMessage());
    Assert.Contains("System.Decimal", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsUnsupportedAsyncReturnType()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;
        using System.Threading.Tasks;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public Task<decimal> BadAsync() => Task.FromResult(1m);
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI002");
    Assert.Contains("BadAsync", diagnostic.GetMessage());
    Assert.Contains("System.Decimal", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsStaticJSMethod()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public static double Bad() => 1.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI004");
    Assert.Contains("Bad", diagnostic.GetMessage());
    Assert.Contains("static", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsGenericJSMethod()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          [JS]
          public T Bad<T>(T value) => value;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI004");
    Assert.Contains("Bad", diagnostic.GetMessage());
    Assert.Contains("generic", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsDuplicateJavaScriptFunctionName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Math")]
        public sealed partial class MathModule
        {
          [JS("same")]
          public double Add(double value) => value + 1.0;

          [JS("same")]
          public double Increment(double value) => value + 2.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI005");
    Assert.Contains("Math", diagnostic.GetMessage());
    Assert.Contains("same", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorReportsUnsupportedModuleConstructor()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class BadModule
        {
          public BadModule(double value) {}

          [JS]
          public double Value() => 1.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI003");
    Assert.Contains("Bad", diagnostic.GetMessage());
    Assert.DoesNotContain("new global::Expo.TestModules.BadModule()", string.Join("\n", result.GeneratedSources.Select(source => source.Text)));
  }

  [Fact]
  public void GeneratorUsesContextConstructorWhenParameterlessConstructorIsUnavailable()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class RuntimeAwareModule
        {
          public RuntimeAwareModule(DotnetRuntimeContext context)
          {
          }

          [JS]
          public double Value() => 1.0;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains(
        "context.ModuleRegistry.GetOrCreateModule(\"RuntimeAwareModule\", () => new global::Expo.TestModules.RuntimeAwareModule(context))",
        source
    );
  }

  [Fact]
  public void GeneratorPrefersContextConstructorWhenBothSupportedConstructorsExist()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DualConstructorModule
        {
          public DualConstructorModule()
          {
          }

          public DualConstructorModule(DotnetRuntimeContext context)
          {
          }

          [JS]
          public double Value() => 1.0;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains(
        "context.ModuleRegistry.GetOrCreateModule(\"DualConstructorModule\", () => new global::Expo.TestModules.DualConstructorModule(context))",
        source
    );
    Assert.DoesNotContain("new global::Expo.TestModules.DualConstructorModule())", source);
  }

  [Fact]
  public void GeneratorSupportsJavaScriptValueArgumentsAndReturns()
  {
    var result = GeneratorTestHost.Run(
        """
        using System.Threading.Tasks;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class ValuesModule
        {
          [JS]
          public JavaScriptValue Echo(JavaScriptValue value) => value.Retain();

          [JS]
          public async Task<JavaScriptValue> EchoAsync(JavaScriptValue value)
          {
            await Task.Yield();
            return value.Retain();
          }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("__expoArg0 = JavaScriptValueCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);", source);
    Assert.Contains("__expoResult = module.Echo(__expoArg0);", source);
    Assert.Contains("return global::Expo.JSI.JavaScriptResult.FromValue(JavaScriptValueCodec.Encode(__expoResult, runtime, __expoRuntimeContext));", source);
    Assert.DoesNotContain("using var __expoResult = module.Echo(__expoArg0);", source);
    Assert.DoesNotContain("using var __expoArg", source);
    Assert.Contains("__expoArg0 = JavaScriptValueCodec.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);", source);
    Assert.Contains("__expoResult = await module.EchoAsync(__expoArg0).ConfigureAwait(false);", source);
    Assert.Contains(
        "StrongBox<(global::Expo.JSI.JavaScriptValue, global::Expo.ModulesCore.DotnetRuntimeContext, global::Expo.JSI.JavaScriptValue)>((__expoResult, __expoRuntimeContext, __expoArg0))",
        source
    );
    Assert.DoesNotContain("__expoResult.Dispose();", source);
    Assert.DoesNotContain("?.Dispose();", source);
  }

  [Fact]
  public void GeneratorReportsDuplicateModuleName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Math")]
        public sealed partial class FirstModule
        {
          [JS]
          public double Add(double value) => value + 1.0;
        }

        [ExpoModule("Math")]
        public sealed partial class SecondModule
        {
          [JS]
          public double Increment(double value) => value + 2.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI006");
    Assert.Contains("Math", diagnostic.GetMessage());
    Assert.DoesNotContain("ModuleRegistry.DefineModule(context.Runtime, modules, \"Math\")", string.Join("\n", result.GeneratedSources.Select(source => source.Text)));
  }

  [Fact]
  public void GeneratorEmitsEnumAndDictionaryCodecs()
  {
    var result = GeneratorTestHost.Run(
        """
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public enum Mode
        {
          Slow,
          Fast,
        }

        [ExpoModule("Codec")]
        public sealed partial class CodecModule
        {
          [JS]
          public Mode RoundTripMode(Mode mode) => mode;

          [JS]
          public double Total(Dictionary<string, double> values) => 0.0;

          [JS]
          public IReadOnlyDictionary<string, string> Labels() => new Dictionary<string, string>();
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    var modeCodec = EnumCodecName("Mode", "global::Expo.TestModules.Mode");
    Assert.Contains($"{modeCodec}.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)", source);
    Assert.Contains($"{modeCodec}.EncodeResult(module.RoundTripMode(__expoArg0), runtime, __expoRuntimeContext)", source);
    Assert.Contains("JavaScriptDictionaryCodec<double, NumberCodec<double>>.DecodeToDictionary(arguments.GetValue(0), runtime, __expoRuntimeContext)", source);
    Assert.Contains("JavaScriptDictionaryCodec<string, StringCodec>.Encode(module.Labels(), runtime, __expoRuntimeContext)", source);
  }

  [Fact]
  public void GeneratorReportsUnsupportedDictionaryKeyType()
  {
    var result = GeneratorTestHost.Run(
        """
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Bad")]
        public sealed partial class BadModule
        {
          [JS]
          public double Bad(Dictionary<int, double> values) => 0.0;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI001");
    Assert.Contains("values", diagnostic.GetMessage());
    Assert.Contains("Dictionary", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorUsesExplicitNumberEnumRepresentation()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public enum ParameterMode
        {
          Slow,
          Fast,
        }

        [JSEnum(EnumRepresentation.Number)]
        public enum TypeMode
        {
          Disabled,
          Enabled,
        }

        [ExpoModule("Enums")]
        public sealed partial class EnumsModule
        {
          [JS]
          [return: JSEnum(EnumRepresentation.Number)]
          public ParameterMode RoundTrip(
              [JSEnum(EnumRepresentation.Number)] ParameterMode mode) => mode;

          [JS]
          public TypeMode RoundTripTypeMode(TypeMode mode) => mode;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("NumberEnumCodec<global::Expo.TestModules.ParameterMode>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)", source);
    Assert.Contains("NumberEnumCodec<global::Expo.TestModules.ParameterMode>.EncodeResult(module.RoundTrip(__expoArg0), runtime, __expoRuntimeContext)", source);
    Assert.Contains("NumberEnumCodec<global::Expo.TestModules.TypeMode>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)", source);
    Assert.Contains("NumberEnumCodec<global::Expo.TestModules.TypeMode>.EncodeResult(module.RoundTripTypeMode(__expoArg0), runtime, __expoRuntimeContext)", source);
  }

  [Fact]
  public void GeneratorEmitsSimpleRecordCodecs()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public record User(string Name, int Age);
        public record class UserClass(string Name, int Age);
        public readonly record struct UserStruct(string Name, int Age);
        public record NullableUser(string Name, int? LuckyNumber);

        [ExpoModule("Records")]
        public sealed partial class RecordsModule
        {
          [JS]
          public User RoundTripUser(User user) => user;

          [JS]
          public UserClass RoundTripUserClass(UserClass user) => user;

          [JS]
          public UserStruct RoundTripUserStruct(UserStruct user) => user;

          [JS]
          public NullableUser RoundTripNullableUser(NullableUser user) => user;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains($"private readonly struct {RecordCodecName("User", "global::Expo.TestModules.User")} : global::Expo.ModulesCore.Codecs.IJavaScriptCodec<global::Expo.TestModules.User>", source);
    Assert.Contains($"private readonly struct {RecordCodecName("UserClass", "global::Expo.TestModules.UserClass")} : global::Expo.ModulesCore.Codecs.IJavaScriptCodec<global::Expo.TestModules.UserClass>", source);
    Assert.Contains($"private readonly struct {RecordCodecName("UserStruct", "global::Expo.TestModules.UserStruct")} : global::Expo.ModulesCore.Codecs.IJavaScriptCodec<global::Expo.TestModules.UserStruct>", source);
    Assert.Contains("return new global::Expo.TestModules.User(name, age);", source);
    Assert.Contains("return new global::Expo.TestModules.UserClass(name, age);", source);
    Assert.Contains("return new global::Expo.TestModules.UserStruct(name, age);", source);
    Assert.Contains("JavaScriptRecordField(\"name\", StringCodec.FieldKind)", source);
    Assert.Contains("JavaScriptRecordField(\"luckyNumber\", NullableCodec<int, NumberCodec<int>>.FieldKind)", source);
    Assert.Contains("var name = StringCodec.DecodeArgument(__expoFields, 0, runtime, context);", source);
    Assert.Contains("__expoWriter.Add(StringCodec.EncodeResult(value.Name, runtime, context));", source);
    Assert.Contains("__expoWriter.Add(NullableCodec<int, NumberCodec<int>>.EncodeResult(value.LuckyNumber, runtime, context));", source);
    Assert.DoesNotContain("JavaScriptRecordField(\"Name\"", source);
    Assert.DoesNotContain("JavaScriptRecordField(\"LuckyNumber\"", source);
    // Only an encode that can run JavaScript sets the earlier properties first.
    Assert.DoesNotContain("__expoWriter.Flush();", source);
  }

  [Fact]
  public void GeneratorEmitsNestedSimpleRecordCodecs()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public enum Status
        {
          Draft,
          Published,
        }

        public record Address(string City);
        public record User(string Name, Address Address, Status Status);

        [ExpoModule("NestedRecords")]
        public sealed partial class NestedRecordsModule
        {
          [JS]
          public User Move(User user) => user;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    var addressCodec = RecordCodecName("Address", "global::Expo.TestModules.Address");
    var userCodec = RecordCodecName("User", "global::Expo.TestModules.User");
    Assert.Contains($"private readonly struct {addressCodec} : global::Expo.ModulesCore.Codecs.IJavaScriptCodec<global::Expo.TestModules.Address>", source);
    Assert.Contains($"private readonly struct {userCodec} : global::Expo.ModulesCore.Codecs.IJavaScriptCodec<global::Expo.TestModules.User>", source);
    Assert.Contains($"JavaScriptRecordField(\"address\", {Kind}.Value)", source);
    Assert.Contains($"var address = {addressCodec}.Decode(__expoFields.GetValue(1), runtime, context);", source);
    var statusCodec = EnumCodecName("Status", "global::Expo.TestModules.Status");
    Assert.Contains($"var status = {statusCodec}.DecodeArgument(__expoFields, 2, runtime, context);", source);
    // The encode of a nested record can run a setter, so the properties before it are set first.
    var lines = source.ReplaceLineEndings("\n");
    Assert.Contains(
        $"        __expoWriter.Flush();\n        __expoWriter.Add(global::Expo.JSI.JavaScriptResult.FromValue({addressCodec}.Encode(value.Address, runtime, context)));\n",
        lines);
    Assert.Equal(1, CountOccurrences(lines, "__expoWriter.Flush();"));
    Assert.Contains($"__expoWriter.Add({statusCodec}.EncodeResult(value.Status, runtime, context));", source);
    Assert.Contains("return new global::Expo.TestModules.User(name, address, status);", source);
  }

  [Fact]
  public void GeneratorReportsUnsupportedRecordFieldType()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public record Bad(decimal Value);

        [ExpoModule("BadRecords")]
        public sealed partial class BadRecordsModule
        {
          [JS]
          public Bad RoundTrip(Bad value) => value;
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI007");
    // The type reason keeps its exact text after the format gains a reason argument.
    Assert.Equal("Record 'Bad' field 'Value' uses unsupported type 'System.Decimal'", diagnostic.GetMessage());
  }

  // A default there can only be C# null (or a struct holding one), which is not a JavaScript
  // undefined value and which JavaScriptValueCodec.Encode rejects. The message blames the default,
  // not the type, and no codec is emitted for the record or for the struct it holds.
  [Fact]
  public void GeneratorRejectsDefaultOnJavaScriptValueRecordFields()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public record Holder(string Name, JavaScriptValue V = null);
        public readonly record struct Slot(JavaScriptValue Value);
        public record Wrapper(Slot Slot = default);
        public readonly record struct Outer(Slot Inner);
        public record DeepWrapper(Outer Outer = default);

        [ExpoModule("Holders")]
        public sealed partial class HoldersModule
        {
          [JS] public int TakeHolder(Holder holder) => 0;
          [JS] public int TakeWrapper(Wrapper wrapper) => 0;
          [JS] public int TakeDeep(DeepWrapper wrapper) => 0;
        }
        """
    );

    var messages = (result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>())
        .Where(item => item.Id == "EXPOJSI007")
        .Select(item => item.GetMessage())
        .ToArray();
    // Report order follows member analysis order, which this test does not pin.
    Assert.Equal(
        new[]
        {
          "Record 'DeepWrapper' field 'Outer' of type 'global::Expo.TestModules.Outer' cannot have a default value because the type holds a JavaScriptValue",
          "Record 'Holder' field 'V' of type 'global::Expo.JSI.JavaScriptValue' cannot have a default value",
          "Record 'Wrapper' field 'Slot' of type 'global::Expo.TestModules.Slot' cannot have a default value because the type holds a JavaScriptValue",
        },
        messages.OrderBy(message => message, StringComparer.Ordinal).ToArray()
    );
    var source = GeneratedText(result);
    Assert.DoesNotContain(RecordCodecName("Holder", "global::Expo.TestModules.Holder"), source, StringComparison.Ordinal);
    Assert.DoesNotContain(RecordCodecName("Wrapper", "global::Expo.TestModules.Wrapper"), source, StringComparison.Ordinal);
    Assert.DoesNotContain(RecordCodecName("DeepWrapper", "global::Expo.TestModules.DeepWrapper"), source, StringComparison.Ordinal);
    Assert.DoesNotContain(RecordCodecName("Slot", "global::Expo.TestModules.Slot"), source, StringComparison.Ordinal);
  }

  // Guard: without a default an omitted JavaScriptValue field already holds undefined, a method
  // parameter default keeps its behavior, and other leaf-bearing fields may default to null.
  [Fact]
  public void GeneratorAcceptsJavaScriptValueRecordFieldWithoutDefault()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public record Holder(string Name, JavaScriptValue V);
        public record OptionalBlob(ArrayBuffer? Data = null);

        [ExpoModule("Holders")]
        public sealed partial class HoldersModule
        {
          [JS] public int TakeHolder(Holder holder) => 0;
          [JS] public int TakeBlob(OptionalBlob blob) => 0;
          [JS] public int Run(JavaScriptValue value = null) => 0;
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
  }

  // Each case was a generator crash (enum), a compile error (struct default, NaN, small integers),
  // or a silent sign change (-0.0). Generated glue must compile clean and keep the constant.
  [Fact]
  public void GeneratorRendersEnumParameterDefaultsAsCasts()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public enum Mode { Slow, Fast }
        [Flags] public enum Access { None = 0, Read = 1, Write = 2 }
        public enum Wide : ulong { Max = ulong.MaxValue }
        public enum Signed : sbyte { Minus = -1 }

        [ExpoSharedObject]
        public sealed partial class Picker : SharedObject
        {
          [JS] public Picker(Mode mode = Mode.Fast, TimeSpan delay = default, double nan = double.NaN, double low = double.NegativeInfinity, double zero = -0.0) { }
          [JS] public string Again(Mode mode = Mode.Slow) => "";
        }

        [ExpoModule("Defaults", Classes = new[] { typeof(Picker) })]
        public sealed partial class DefaultsModule
        {
          [JS] public string Pick(Mode mode = Mode.Fast) => "";
          [JS] public string PickNullable(Mode? mode = Mode.Slow) => "";
          [JS] public string PickFlags(Access access = Access.Read | Access.Write) => "";
          [JS] public string PickUnnamed(Mode mode = (Mode)7) => "";
          [JS] public string PickWide(Wide wide = Wide.Max) => "";
          [JS] public string PickSigned(Signed signed = Signed.Minus) => "";
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Id == "CS8785");
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("? (global::Expo.TestModules.Mode)(1) :", source, StringComparison.Ordinal);
    Assert.Contains("? (global::Expo.TestModules.Mode)(0) :", source, StringComparison.Ordinal);
    Assert.Contains("? (global::Expo.TestModules.Access)(3) :", source, StringComparison.Ordinal);
    Assert.Contains("? (global::Expo.TestModules.Mode)(7) :", source, StringComparison.Ordinal);
    Assert.Contains("? (global::Expo.TestModules.Wide)(18446744073709551615UL) :", source, StringComparison.Ordinal);
    Assert.Contains("? (global::Expo.TestModules.Signed)(-1) :", source, StringComparison.Ordinal);
    // The shared-object constructor path renders through the same function.
    Assert.Contains("? default(global::System.TimeSpan) :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Double.NaN :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Double.NegativeInfinity :", source, StringComparison.Ordinal);
    Assert.Contains("? -0.0 :", source, StringComparison.Ordinal);
  }

  // A record field named `context` must not collide with the codec's `context` parameter.
  [Fact]
  public void GeneratorCompilesRecordFieldNamedContext()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "public record ContextRecord(string Context);",
            "[JS] public ContextRecord Echo(ContextRecord value) => value;"
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("__expoContext", source, StringComparison.Ordinal);
    Assert.Contains("\"context\"", source, StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorRendersValueTypeDefaultsAsDefaultExpressions()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "",
            """
            [JS] public string Wait(TimeSpan delay = default) => "";
            [JS] public string Id(Guid id = new()) => "";
            [JS] public string At(DateTimeOffset at = default) => "";
            [JS] public int Mem(Memory<byte> bytes = default) => 0;
            [JS] public string Maybe(TimeSpan? delay = default) => "";
            """
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("? default(global::System.TimeSpan) :", source, StringComparison.Ordinal);
    Assert.Contains("? default(global::System.Guid) :", source, StringComparison.Ordinal);
    Assert.Contains("? default(global::System.DateTimeOffset) :", source, StringComparison.Ordinal);
    Assert.Contains("? default(global::System.Memory<byte>) :", source, StringComparison.Ordinal);
    // A nullable value type keeps null, which is its default.
    Assert.Contains("? null : NullableCodec<global::System.TimeSpan, TimeSpanCodec>.DecodeArgument(", source, StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorRendersFloatingPointEdgeDefaults()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "",
            """
            [JS] public double D(double nan = double.NaN, double low = double.NegativeInfinity, double high = double.PositiveInfinity, double zero = -0.0, double tenth = 0.1, double tiny = double.Epsilon, double max = double.MaxValue) => 0;
            [JS] public float F(float nan = float.NaN, float low = float.NegativeInfinity, float zero = -0.0F, float tenth = 0.1F, float max = float.MaxValue) => 0;
            """
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("? global::System.Double.NaN :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Double.NegativeInfinity :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Double.PositiveInfinity :", source, StringComparison.Ordinal);
    Assert.Contains("? -0.0 :", source, StringComparison.Ordinal);
    Assert.Contains("? 0.10000000000000001 :", source, StringComparison.Ordinal);
    Assert.Contains("? 4.9406564584124654E-324 :", source, StringComparison.Ordinal);
    Assert.Contains("? 1.7976931348623157E+308 :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Single.NaN :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Single.NegativeInfinity :", source, StringComparison.Ordinal);
    Assert.Contains("? -0.0F :", source, StringComparison.Ordinal);
    Assert.Contains("? 0.100000001F :", source, StringComparison.Ordinal);
    Assert.Contains("? 3.40282347E+38F :", source, StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorRendersIntegerDefaultsWithTheirOwnType()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "",
            """
            [JS] public int Small(sbyte a = -5, byte b = 5, short c = -300, ushort d = 300, byte? e = 6) => 0;
            [JS] public int Wide(int a = int.MinValue, uint b = 7, long c = long.MinValue, ulong d = ulong.MaxValue) => 0;
            """
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("? (sbyte)(-5) :", source, StringComparison.Ordinal);
    Assert.Contains("? (byte)(5) :", source, StringComparison.Ordinal);
    Assert.Contains("? (short)(-300) :", source, StringComparison.Ordinal);
    Assert.Contains("? (ushort)(300) :", source, StringComparison.Ordinal);
    Assert.Contains("? (byte)(6) :", source, StringComparison.Ordinal);
    Assert.Contains("? -2147483648 :", source, StringComparison.Ordinal);
    Assert.Contains("? 7U :", source, StringComparison.Ordinal);
    Assert.Contains("? -9223372036854775808L :", source, StringComparison.Ordinal);
    Assert.Contains("? 18446744073709551615UL :", source, StringComparison.Ordinal);
  }

  // Guard: string escapes already work; this pins them so the renderer rewrite keeps them.
  [Fact]
  public void GeneratorRendersStringDefaultsWithEscapes()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "",
            """
            [JS] public string Text(string value = "q\"b\\n\n\t\u2028\u00e9\U0001F600") => value;
            """
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    Assert.Contains(
        """? "q\"b\\n\n\t\u2028é\uD83D\uDE00" :""",
        GeneratedText(result),
        StringComparison.Ordinal
    );
  }

  // Guard: char and decimal have no codec, so they are rejected before any default is rendered,
  // and the generator does not throw.
  [Fact]
  public void GeneratorReportsCharAndDecimalDefaultsAsUnsupportedTypes()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "",
            """
            [JS] public string Letter(char c = 'a') => "";
            [JS] public string Amount(decimal d = 1.5m) => "";
            """
        )
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Id == "CS8785");
    Assert.Equal(new[] { "EXPOJSI001", "EXPOJSI001" }, GeneratorDiagnosticIds(result));
  }
  // A defaulted field reads its property once and inlines the default for undefined in both
  // Decode overloads. No reflection reads the default at runtime.
  [Fact]
  public void GeneratorEmitsDefaultedRecordFieldDecode()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "public sealed record Options(string Name, int Count = 5, string? Label = \"x\");",
            "[JS] public int M(Options options) => 0;"
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    // Undefined does not end the read, because the default needs no check of the value.
    Assert.Contains($"JavaScriptRecordField(\"count\", NumberCodec<int>.FieldKind | {Kind}.AcceptsUndefined)", source, StringComparison.Ordinal);
    Assert.Contains("JavaScriptRecordField(\"name\", StringCodec.FieldKind)", source, StringComparison.Ordinal);
    Assert.Equal(1, CountOccurrences(source, "__expoFields = __expoReader.Read(1);"));
    Assert.Equal(
        1,
        CountOccurrences(
            source,
            "var count = __expoFields.IsUndefined(1) ? 5 : NumberCodec<int>.DecodeArgument(__expoFields, 1, runtime, context);"
        )
    );
    Assert.Equal(
        1,
        CountOccurrences(
            source,
            "var label = __expoFields.IsUndefined(2) ? \"x\" : NullableReferenceCodec<string, StringCodec>.DecodeArgument(__expoFields, 2, runtime, context);"
        )
    );
    // Encode ignores the default and writes every field.
    Assert.Contains("__expoWriter.Add(NumberCodec<int>.EncodeResult(value.Count, runtime, context));", source, StringComparison.Ordinal);
    Assert.DoesNotContain("ExplicitDefaultValue", source, StringComparison.Ordinal);
    Assert.DoesNotContain("System.Reflection", source, StringComparison.Ordinal);
  }

  // `string Name = null` is accepted. The author gets CS8625 on the declaration, as for a method
  // parameter, but the generated glue must add no compiler diagnostic of its own.
  [Fact]
  public void GeneratorAcceptsNullDefaultOnNonNullableReferenceWithoutGeneratedWarnings()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "public sealed record Options(string Name = null, int Count = 5);",
            "[JS] public string M(Options options) => \"\"; [JS] public string P(string name = null) => \"\";"
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    var compilerDiagnostics = result.Diagnostics
        .Where(item =>
            item.Id.StartsWith("CS", StringComparison.Ordinal) &&
            item.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
        .ToArray();
    // Only the author's own declarations may warn, and only with CS8625.
    Assert.All(compilerDiagnostics, item => Assert.Equal("CS8625", item.Id));
    var source = GeneratedText(result);
    // The record field path and the method parameter path both forgive the null default.
    Assert.Contains("__expoFields.IsUndefined(0) ? null! :", source, StringComparison.Ordinal);
    Assert.Contains("arguments.IsUndefined(0) ? null! : StringCodec.DecodeArgument(arguments, 0", source, StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorRendersRecordFieldDefaultsOfEveryConstantKind()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            """
            public enum Mode { Slow, Fast }
            public sealed record Inner(string Name);
            public readonly record struct Pair(int A, int B);
            public readonly record struct Settings(
                Mode Mode = Mode.Fast,
                TimeSpan Delay = default,
                Mode? Fallback = Mode.Slow,
                double Nan = double.NaN,
                double High = double.PositiveInfinity,
                double Zero = -0.0,
                byte Small = 7,
                string Text = "q\"b",
                ArrayBuffer? Data = null,
                Inner? Child = null,
                Pair Pair = default);
            """,
            "[JS] public int M(Settings settings) => 0;"
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains("__expoFields.IsUndefined(0) ? (global::Expo.TestModules.Mode)(1) :", source, StringComparison.Ordinal);
    Assert.Contains("__expoFields.IsUndefined(1) ? default(global::System.TimeSpan) :", source, StringComparison.Ordinal);
    Assert.Contains("__expoFields.IsUndefined(2) ? (global::Expo.TestModules.Mode)(0) :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Double.NaN :", source, StringComparison.Ordinal);
    Assert.Contains("? global::System.Double.PositiveInfinity :", source, StringComparison.Ordinal);
    Assert.Contains("? -0.0 :", source, StringComparison.Ordinal);
    Assert.Contains("? (byte)(7) :", source, StringComparison.Ordinal);
    Assert.Contains("? \"q\\\"b\" :", source, StringComparison.Ordinal);
    // The leaf local is declared before the try and only assigned here.
    Assert.Contains("data = __expoFields.IsUndefined(8) ? null : ", source, StringComparison.Ordinal);
    Assert.Contains("? default(global::Expo.TestModules.Pair) :", source, StringComparison.Ordinal);
  }
  private static string RequiredFieldCheck(string javaScriptName, int index) =>
      $"if (__expoFields.IsUndefined({index})) throw new global::System.ArgumentException(\"Value for property '{javaScriptName}' is required, got undefined\");";

  // Required fields throw a named error before their codec runs. Fields that are optional by type
  // get no check.
  [Fact]
  public void GeneratorEmitsRequiredRecordFieldCheck()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "public sealed record Person(string Name, int? Lucky, JavaScriptValue Extra, ArrayBuffer Buffer);",
            "[JS] public int M(Person person) => 0;"
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Equal(1, CountOccurrences(source, RequiredFieldCheck("name", 0)));
    Assert.Equal(1, CountOccurrences(source, RequiredFieldCheck("buffer", 3)));
    Assert.Equal(0, CountOccurrences(source, RequiredFieldCheck("lucky", 1)));
    Assert.Equal(0, CountOccurrences(source, RequiredFieldCheck("extra", 2)));
    Assert.True(
        source.IndexOf(RequiredFieldCheck("name", 0), StringComparison.Ordinal) <
        source.IndexOf("var name = StringCodec.DecodeArgument(__expoFields, 0, runtime, context);", StringComparison.Ordinal)
    );
    Assert.Contains("buffer = ArrayBufferCodec.Decode(__expoFields.GetValue(3), runtime, context);", source, StringComparison.Ordinal);
    Assert.Contains(
        "var lucky = NullableCodec<int, NumberCodec<int>>.DecodeArgument(__expoFields, 1, runtime, context);",
        source,
        StringComparison.Ordinal
    );
  }

  [Fact]
  public void GeneratorEmitsNativeModuleRegistrationForEventModule()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Device")]
        [Events("onChange", "onReady")]
        public sealed partial class DeviceModule
        {
          public DeviceModule(DotnetRuntimeContext context)
          {
          }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("context.ModuleRegistry.DefineNativeModule(modules, \"Device\")", source);
    Assert.Contains("context.Events.Attach(", source);
    Assert.Contains("instance_Device", source);
    Assert.Contains("module_Device", source);
    Assert.Contains("new[] { \"onChange\", \"onReady\" }", source);
  }

  [Fact]
  public void GeneratorReportsInvalidEventNames()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Device")]
        [Events("onChange", "", "onChange")]
        public sealed partial class DeviceModule
        {
        }
        """
    );

    var diagnostics = result.Diagnostics.Where(item => item.Id == "EXPOJSI009").ToArray();
    Assert.Equal(2, diagnostics.Length);
    Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains("empty"));
    Assert.Contains(diagnostics, diagnostic => diagnostic.GetMessage().Contains("duplicate"));
  }

  [Fact]
  public void GeneratorReportsEmptyEventsAttribute()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Device")]
        [Events]
        public sealed partial class DeviceModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI009");
    Assert.Contains("empty", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorEmitsObservingHooksForEventModule()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Device")]
        [Events("onChange")]
        public sealed partial class DeviceModule
        {
          [OnStartObserving]
          public void Start(string eventName) {}

          [OnStopObserving("onChange")]
          public void Stop() {}
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains("\"startObserving\"", source);
    Assert.Contains("\"stopObserving\"", source);
    Assert.Contains("Device_startObserving_HostFunction", source);
    Assert.Contains("Device_stopObserving_HostFunction", source);
    Assert.Contains("module.Start(__expoEventName);", source);
    Assert.Contains("module.Stop();", source);
  }

  [Fact]
  public void GeneratorReportsInvalidObservingHook()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Device")]
        public sealed partial class DeviceModule
        {
          [OnStartObserving]
          public void Start(string eventName) {}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI010");
    Assert.Contains("require an [Events] declaration", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorRejectsReservedObservingFunctionNamesOnEventModules()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Device")]
        [Events("onChange")]
        public sealed partial class DeviceModule
        {
          [JS("startObserving")]
          public void Start() {}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI004");
    Assert.Contains("reserved observing hook name", diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorEmitsLifecycleHookCallbacksForModule()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Lifecycle")]
        public sealed partial class LifecycleModule
        {
          [OnCreate]
          internal void Start() {}

          [OnDestroy]
          public void Stop() {}
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var source = Assert.Single(result.GeneratedSources).Text;
    Assert.Contains(
        "context.ModuleRegistry.GetOrCreateModule(\"Lifecycle\", static () => new global::Expo.TestModules.LifecycleModule(), static module => module.Start(), static module => module.Stop())",
        source
    );
    Assert.DoesNotContain("\"onCreate\"", source);
    Assert.DoesNotContain("\"onDestroy\"", source);
  }

  [Fact]
  public void GeneratorReportsInvalidLifecycleHook()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Lifecycle")]
        public sealed partial class LifecycleModule
        {
          [OnCreate]
          private void Start() {}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI011");
    Assert.Contains("method must be public or internal", diagnostic.GetMessage());
  }

  [Theory]
  [InlineData("[OnCreate] public static void Start() {}", "method is static")]
  [InlineData("[OnCreate] public void Start<T>() {}", "method is generic")]
  [InlineData("[OnCreate] public int Start() => 0;", "method must return void")]
  [InlineData("[OnCreate] public void Start(string value) {}", "method must not accept parameters")]
  [InlineData("[OnCreate] private void Start() {}", "method must be public or internal")]
  public void GeneratorReportsInvalidLifecycleHookShapes(
      string methodSource,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Lifecycle")]
        public sealed partial class LifecycleModule
        {
          {{methodSource}}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI011");
    Assert.Contains(expectedReason, diagnostic.GetMessage());
  }

  [Fact]
  public void CompilerRejectsLifecycleAttributeOnNonMethodMembers()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Lifecycle")]
        public sealed partial class LifecycleModule
        {
          [OnCreate]
          public int Count;
        }
        """
    );

    Assert.Contains(result.Diagnostics, item => item.Id == "CS0592");
  }

  [Fact]
  public void GeneratorReportsDuplicateLifecycleHook()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Lifecycle")]
        public sealed partial class LifecycleModule
        {
          [OnDestroy]
          public void First() {}

          [OnDestroy]
          public void Second() {}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI011");
    Assert.Contains("duplicate destroy lifecycle hook", diagnostic.GetMessage());
  }

  [Fact]
  public void TypedEventPropertiesGenerateCachedDelegatesAndProviderInitialization()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Progress(int Value);

        [ExpoModule("Device")]
        [Events("legacy")]
        public sealed partial class DeviceModule
        {
          public DeviceModule(DotnetRuntimeContext context) {}

          [OnCreate]
          internal void Initialize() {}

          [Event]
          public partial Func<Task> OnReady { get; }

          [Event("StatusChanged")]
          internal partial Func<Progress, Task> OnProgress { get; }

          [Event]
          public partial Func<string, Task> OnText { get; }

          [Event]
          public partial Func<JavaScriptValue, Task> OnValue { get; }

          [Event]
          public partial Func<ArrayBuffer, Task> OnBuffer { get; }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    Assert.Equal(2, result.GeneratedSources.Count);
    var provider = Assert.Single(result.GeneratedSources, source => source.HintName.Contains("Provider"));
    var partial = Assert.Single(result.GeneratedSources, source => source.HintName.Contains("Events"));
    Assert.Contains("private static global::Expo.TestModules.DeviceModule CreateDevice", provider.Text);
    Assert.Contains("InitializeDeviceEvents(context, module);", provider.Text);
    Assert.Contains("var emitter = context.Events;", provider.Text);
    Assert.Contains("() => emitter.EmitAsync(module, \"ready\")", provider.Text);
    Assert.Contains($"emitter.EmitAsync<{RecordCodecName("Progress", "global::Expo.TestModules.Progress")}, global::Expo.TestModules.Progress>(module, \"StatusChanged\", onProgressValue)", provider.Text);
    Assert.Contains("emitter.EmitAsync(module, \"value\", onValueValue)", provider.Text);
    Assert.Contains("emitter.EmitAsync(module, \"buffer\", onBufferValue)", provider.Text);
    Assert.Contains("GetOrCreateModule(\"Device\", () => CreateDevice(context), static module => module.Initialize(), null)", provider.Text);
    Assert.Contains("InitializeDeviceEvents(context, instance_Device);", provider.Text);
    Assert.True(
        provider.Text.IndexOf("() => CreateDevice(context)", StringComparison.Ordinal) <
        provider.Text.IndexOf("static module => module.Initialize()", StringComparison.Ordinal)
    );
    Assert.Contains("new[] { \"legacy\", \"ready\", \"StatusChanged\", \"text\", \"value\", \"buffer\" }", provider.Text);
    Assert.Contains("private global::System.Func<global::System.Threading.Tasks.Task>? __expoEvent_OnReady;", partial.Text);
    Assert.Contains("Event member 'DeviceModule.OnReady' is unavailable before module registration.", partial.Text);
    Assert.Contains("public partial global::System.Func<global::System.Threading.Tasks.Task> OnReady", partial.Text);
    Assert.Contains("internal partial global::System.Func<global::Expo.TestModules.Progress, global::System.Threading.Tasks.Task> OnProgress", partial.Text);
    Assert.DoesNotContain("ProgressCodec", partial.Text);
  }

  [Theory]
  [InlineData("[Event(null!)] public partial Func<Task> OnReady { get; }", "null")]
  [InlineData("[Event(\"\")] public partial Func<Task> OnReady { get; }", "empty")]
  [InlineData("[Event(\" \")] public partial Func<Task> OnReady { get; }", "blank")]
  [InlineData("[Event] public partial Action OnReady { get; }", "Func<Task>")]
  [InlineData("[Event] public partial Func<string> OnReady { get; }", "Func<Task>")]
  [InlineData("[Event] [JS] public partial Func<Task> OnReady { get; }", "[JS]")]
  public void TypedEventPropertyShapeFailuresRemainCompilable(string property, string reason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          {{property}}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.Contains("OnReady", diagnostic.GetMessage());
    Assert.Contains(reason, diagnostic.GetMessage(), StringComparison.OrdinalIgnoreCase);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
    Assert.Contains("partial", GeneratedText(result));
  }

  [Theory]
  [InlineData("[Event] public static partial Func<Task> OnReady { get; }", "static")]
  [InlineData("[Event] public partial Func<Task> this[int index] { get; }", "indexed")]
  [InlineData("[Event] public Func<Task> OnReady { get; }", "non-partial")]
  [InlineData("[Event] public partial Func<Task> OnReady { get; set; }", "setter")]
  [InlineData("[Event] public partial Func<Task> OnReady => null!;", "implementation")]
  [InlineData("[Event] public virtual partial Func<Task> OnReady { get; }", "virtual")]
  public void TypedEventUnsupportedSyntaxReportsEventPropertyDiagnostic(string property, string reason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          {{property}}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.Contains(reason, diagnostic.GetMessage(), StringComparison.OrdinalIgnoreCase);
  }

  [Fact]
  public void TypedEventWithAuthoredPartialImplementationIsRejectedWithoutGeneratedEventPartial()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<Task> OnReady { get; }

          public partial Func<Task> OnReady { get => static () => Task.CompletedTask; }
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.Contains("implementation", diagnostic.GetMessage(), StringComparison.OrdinalIgnoreCase);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
    Assert.DoesNotContain("__expoEvent_OnReady", GeneratedText(result));
  }

  [Theory]
  [InlineData("JavaScriptCallback<string>")]
  [InlineData("System.Collections.Generic.IReadOnlyList<JavaScriptCallback<string>>")]
  [InlineData("System.Collections.Generic.Dictionary<string, JavaScriptCallback<string>>")]
  public void TypedEventPayloadFailuresDoNotGenerateCallbackCodecs(string payloadType)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<{{payloadType}}, Task> OnPayload { get; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI019");
    Assert.DoesNotContain("JavaScriptCallbackCodec", GeneratedText(result));
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventRecordPayloadInspectsOnlySelectedConstructorParameters()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record SafePayload(string Value)
        {
          public JavaScriptCallback<string>? Ignored => null;
        }

        public sealed record UnsafePayload(JavaScriptCallback<string> Callback);

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<SafePayload, Task> OnSafe { get; }
          [Event] public partial Func<UnsafePayload, Task> OnUnsafe { get; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI019");
    var generated = GeneratedText(result);
    Assert.Contains("SafePayloadCodec", generated);
    Assert.DoesNotContain("JavaScriptCallbackCodec", generated);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData("[Event] public partial Func<Task> OnReady { get; }\n[Event(\"ready\")] public partial Func<Task> OnReadyAgain { get; }")]
  [InlineData("[Event(\"legacy\")] public partial Func<Task> OnReady { get; }")]
  public void TypedEventDuplicateNamesUseTypedEventDiagnostics(string properties)
  {
    var legacy = properties.Contains("legacy", StringComparison.Ordinal) ? "[Events(\"legacy\")]" : string.Empty;
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        {{legacy}}
        public sealed partial class DeviceModule
        {
          {{properties}}
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI020");
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  // A bare [Event] drops an On or on prefix that an uppercase letter follows, like the upstream
  // Swift and Kotlin @Event macros, so one JavaScript facade listens under the same name on every
  // platform. Other names keep the lower-camel member rule. Both a module and a shared object run
  // every row, because one helper must serve both. The single-element name list proves that the
  // C# name, the lower-camel name and the unprefixed name are never declared as aliases.
  [Theory]
  [InlineData("[Event] public partial Func<Task> OnProgress { get; }", "progress")]
  [InlineData("[Event] public partial Func<Task> OnStatusChange { get; }", "statusChange")]
  [InlineData("[Event] public partial Func<Task> onFoo { get; }", "foo")]
  [InlineData("[Event] public partial Func<Task> OnX { get; }", "x")]
  [InlineData("[Event] public partial Func<Task> OnURLChange { get; }", "uRLChange")]
  [InlineData("[Event] public partial Func<Task> Online { get; }", "online")]
  [InlineData("[Event] public partial Func<Task> On { get; }", "on")]
  [InlineData("[Event] public partial Func<Task> On1Thing { get; }", "on1Thing")]
  [InlineData("[Event] public partial Func<Task> On_Foo { get; }", "on_Foo")]
  [InlineData("[Event] public partial Func<Task> ONLine { get; }", "oNLine")]
  [InlineData("[Event] public partial Func<Task> Changed { get; }", "changed")]
  [InlineData("[Event] public partial Func<Task> @event { get; }", "event")]
  [InlineData("[Event(\"onDatabaseChange\")] public partial Func<Task> OnDatabaseChange { get; }", "onDatabaseChange")]
  [InlineData("[Event(\"StatusChanged\")] public partial Func<Task> OnStatus { get; }", "StatusChanged")]
  public void ImplicitTypedEventNameDropsOnPrefixBeforeUppercaseLetter(string member, string expectedName)
  {
    foreach (var onSharedObject in new[] { false, true })
    {
      var result = GeneratorTestHost.Run(
          onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
      );

      Assert.Empty(GeneratorDiagnosticIds(result));
      AssertNoCompilerErrors(result);
      var text = GeneratedText(result);
      Assert.Contains($"new[] {{ \"{expectedName}\" }}", text, StringComparison.Ordinal);
      Assert.Contains(
          onSharedObject
              ? $"GeneratedSharedObjectEvents.EmitAsync(context, sharedObject, \"{expectedName}\")"
              : $"emitter.EmitAsync(module, \"{expectedName}\")",
          text,
          StringComparison.Ordinal
      );
    }
  }

  // Duplicate detection compares JavaScript names, so two C# names that derive one name collide. On
  // a module the later declaration is reported and loses its dispatch glue.
  [Fact]
  public void DerivedTypedEventNamesCollideOnModule()
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[Event] public partial Func<Task> OnReady { get; }\n[Event] public partial Func<Task> Ready { get; }"
    ));

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI020");
    Assert.Contains("event property 'Ready' resolves to duplicate event name 'ready'", diagnostic.GetMessage(), StringComparison.Ordinal);
    AssertNoCompilerErrors(result);
    Assert.Contains("new[] { \"ready\" }", GeneratedText(result), StringComparison.Ordinal);
  }

  // On a shared object every declaration in a duplicate group is invalid, so neither gets glue.
  [Fact]
  public void DerivedTypedEventNamesCollideOnSharedObject()
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource(
        "[Event] public partial Func<Task> OnReady { get; }\n[Event] public partial Func<Task> Ready { get; }"
    ));

    var diagnostics = result.Diagnostics.Where(item => item.Id == "EXPOJSI028").ToArray();
    Assert.Equal(2, diagnostics.Length);
    Assert.All(diagnostics, item =>
        Assert.Contains("duplicate event name 'ready'", item.GetMessage(), StringComparison.Ordinal));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain("GeneratedSharedObjectEvents.EmitAsync", GeneratedText(result), StringComparison.Ordinal);
  }

  // Legacy [Events] names are explicit strings, so a legacy name collides with the derived name of a
  // typed event, and the old prefixed name now declares a separate event next to it.
  [Theory]
  [InlineData("status", true)]
  [InlineData("onStatus", false)]
  public void LegacyEventNameCollidesOnlyWithDerivedTypedEventName(string legacyName, bool collides)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        [Events("{{legacyName}}")]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<string, Task> OnStatus { get; }
        }
        """
    );

    AssertNoCompilerErrors(result);
    if (collides)
    {
      var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI020");
      Assert.Contains("duplicate event name 'status'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }
    else
    {
      Assert.Empty(GeneratorDiagnosticIds(result));
      Assert.Contains("new[] { \"onStatus\", \"status\" }", GeneratedText(result), StringComparison.Ordinal);
    }
  }

  // Observing hooks match merged JavaScript names, so a hook that still names the old prefixed name
  // fails the build instead of never running.
  [Theory]
  [InlineData("change", false)]
  [InlineData("onChange", true)]
  public void ObservingHookMatchesDerivedTypedEventName(string hookEventName, bool reportsUndeclared)
  {
    var result = GeneratorTestHost.Run(ModuleSource(
        string.Empty,
        "[Event] public partial Func<string, Task> OnChange { get; }\n" +
        $"[OnStopObserving(\"{hookEventName}\")] public void Stop() {{}}"
    ));

    AssertNoCompilerErrors(result);
    if (reportsUndeclared)
    {
      var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI010");
      Assert.Contains("event 'onChange' is not declared", diagnostic.GetMessage(), StringComparison.Ordinal);
    }
    else
    {
      Assert.Empty(GeneratorDiagnosticIds(result));
      Assert.Contains("module.Stop();", GeneratedText(result), StringComparison.Ordinal);
    }
  }

  // Event names are a declared-name list, never properties of the module object or the shared-object
  // prototype, so an event and a [JS] member may share a JavaScript name, as on iOS.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void TypedEventAndJavaScriptMemberMayShareName(bool onSharedObject)
  {
    const string members =
        "[Event] public partial Func<string, Task> OnStatus { get; }\n[JS] public string Status => \"\";";
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(members) : ModuleSource(string.Empty, members)
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains(
        onSharedObject
            ? "(context, sharedObject, \"status\", onStatusValue)"
            : "(module, \"status\", onStatusValue)",
        GeneratedText(result),
        StringComparison.Ordinal
    );
  }

  [Fact]
  public void TypedEventRecursiveRecordPayloadIsRejectedBeforeCodecGeneration()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Node(Branch Next);
        public sealed record Branch(Node Parent);

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<Node, Task> OnNode { get; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI019");
    Assert.DoesNotContain("NodeCodec", GeneratedText(result));
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventRepeatedNonrecursiveRecordPayloadsRemainSupported()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Leaf(string Value);
        public sealed record Pair(Leaf First, Leaf Second);

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<Pair, Task> OnPair { get; }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
    Assert.Contains("PairCodec", GeneratedText(result));
    Assert.Contains("LeafCodec", GeneratedText(result));
  }

  [Fact]
  public void TypedEventPartialsUseQualifiedHintNamesAndEscapeAuthoredIdentifiers()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Other")]
        public sealed partial class @class
        {
          [Event("line\nbreak")] public partial Func<Task> @event { get; }
        }

        [ExpoModule("Same")]
        public sealed partial class OtherModule
        {
          [Event] public partial Func<Task> OnReady { get; }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
    Assert.Equal(3, result.GeneratedSources.Count);
    var partial = Assert.Single(result.GeneratedSources, source => source.Text.Contains("partial class @class"));
    Assert.Contains("partial global::System.Func<global::System.Threading.Tasks.Task> @event", partial.Text);
    Assert.Contains("line\\nbreak", GeneratedText(result));
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventDuplicateModuleNamesStillEmitDistinctPartialHints()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Same")] public sealed partial class FirstModule { [Event] public partial Func<Task> OnFirst { get; } }
        [ExpoModule("Same")] public sealed partial class SecondModule { [Event] public partial Func<Task> OnSecond { get; } }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI006");
    Assert.Equal(3, result.GeneratedSources.Count);
    Assert.Equal(2, result.GeneratedSources.Count(source => source.HintName.EndsWith(".Events.g.cs", StringComparison.Ordinal)));
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData("public partial Func<Task> OnReady { get; set; }", "get", "set")]
  [InlineData("public partial Func<Task> OnReady { get; private set; }", "get", "private set")]
  [InlineData("public partial Func<Task> OnReady { get; init; }", "get", "init")]
  [InlineData("public partial Func<Task> OnReady { set; }", "", "set")]
  [InlineData("public partial Func<Task> OnReady { private get; set; }", "private get", "set")]
  public void TypedEventInertPartialPreservesAuthoredAccessorSyntax(string property, string getter, string setter)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public partial class DeviceModule
        {
          [Event] {{property}}
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    var partial = Assert.Single(result.GeneratedSources, source => source.HintName.EndsWith(".Events.g.cs", StringComparison.Ordinal));
    if (getter.Length > 0) Assert.Contains(getter + " =>", partial.Text);
    else Assert.DoesNotContain("get =>", partial.Text);
    Assert.Contains(setter + " =>", partial.Text);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventHintsRemainUniqueForSanitizedQualifiedTypeCollisions()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace A { [ExpoModule] public partial class B_C { [Event] public partial Func<Task> OnReady { get; } } }
        namespace A_B { [ExpoModule] public partial class C { [Event] public partial Func<Task> OnReady { get; } } }
        """
    );

    var hints = result.GeneratedSources.Where(source => source.HintName.EndsWith(".Events.g.cs", StringComparison.Ordinal)).ToArray();
    Assert.Equal(2, hints.Length);
    Assert.NotEqual(hints[0].HintName, hints[1].HintName);
    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventExplicitNamesEscapeControlAndSurrogateCharacters()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event("line\nbreak")] public partial Func<Task> OnNewline { get; }
          [Event("line\u2028break")] public partial Func<Task> OnLineSeparator { get; }
          [Event("line\u2029break")] public partial Func<Task> OnParagraphSeparator { get; }
          [Event("\uD800")] public partial Func<Task> OnSurrogate { get; }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
    var provider = Assert.Single(result.GeneratedSources, source => source.HintName.Contains("Provider"));
    Assert.Contains("line\\nbreak", provider.Text);
    Assert.Contains("line\\u2028break", provider.Text);
    Assert.Contains("line\\u2029break", provider.Text);
    Assert.Contains("\\uD800", provider.Text);
  }

  [Fact]
  public void TypedEventUnsupportedOrdinaryCodecUsesEventPayloadDiagnostic()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          [Event] public partial Func<decimal, Task> OnAmount { get; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI019");
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventParameterlessConstructorUsesCreateAndInitializeHelper()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public sealed partial class DeviceModule
        {
          public DeviceModule() {}
          [OnCreate] internal void Initialize() {}
          [Event] public partial Func<Task> OnReady { get; }
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, item => item.Severity == DiagnosticSeverity.Error);
    var provider = Assert.Single(result.GeneratedSources, source => source.HintName.Contains("Provider"));
    Assert.Contains("var module = new global::Expo.TestModules.DeviceModule();", provider.Text);
    Assert.Contains("InitializeDeviceModuleEvents(context, module);", provider.Text);
    Assert.True(provider.Text.IndexOf("() => CreateDeviceModule(context)", StringComparison.Ordinal) <
        provider.Text.IndexOf("static module => module.Initialize()", StringComparison.Ordinal));
  }

  [Theory]
  [InlineData("abstract")]
  [InlineData("extern")]
  public void TypedEventBodylessModifiersReportOnlyEventDiagnosticWithoutGeneratedPartial(string modifier)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public abstract partial class DeviceModule
        {
          [Event] public {{modifier}} partial Func<Task> OnReady { get; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.DoesNotContain("__expoEvent_OnReady", GeneratedText(result));
  }

  [Theory]
  [InlineData("virtual")]
  [InlineData("abstract")]
  [InlineData("override")]
  [InlineData("sealed")]
  [InlineData("required")]
  [InlineData("extern")]
  public void TypedEventUnsupportedModifierMatrixReportsEventDiagnostic(string modifier)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public partial class DeviceModule
        {
          [Event] public {{modifier}} partial Func<Task> OnReady { get; }
        }
        """
    );

    Assert.Contains(result.Diagnostics, item => item.Id == "EXPOJSI018");
  }

  [Theory]
  [InlineData("new", false)]
  [InlineData("unsafe", true)]
  public void TypedEventNewAndUnsafeModifiersReceiveMatchingInertImplementations(string modifier, bool allowUnsafe)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public partial class DeviceModule
        {
          [Event] public {{modifier}} partial Func<Task> OnReady { get; }
        }
        """,
        assemblyName: "Expo.TestModules",
        allowUnsafe: allowUnsafe
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    var partial = Assert.Single(result.GeneratedSources, source => source.HintName.EndsWith(".Events.g.cs", StringComparison.Ordinal));
    Assert.Contains($"public {modifier} partial", partial.Text);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData("""
    public interface IEvents { Func<Task> OnReady { get; } }
    [ExpoModule] public partial class DeviceModule : IEvents { [Event] Func<Task> IEvents.OnReady { get; } }
    """)]
  [InlineData("""
    [ExpoModule] public partial class DeviceModule { [Event] public ref Func<Task> OnReady => throw null!; }
    """)]
  [InlineData("""
    [ExpoModule] file partial class DeviceModule { [Event] public partial Func<Task> OnReady { get; } }
    """)]
  [InlineData("""
    public partial class Outer { [ExpoModule] public partial class DeviceModule { [Event] public partial Func<Task> OnReady { get; } } }
    """)]
  [InlineData("""
    [ExpoModule] public partial class DeviceModule<T> { [Event] public partial Func<Task> OnReady { get; } }
    """)]
  [InlineData("""
    [ExpoModule] public class DeviceModule { [Event] public partial Func<Task> OnReady { get; } }
    """)]
  public void TypedEventNonreproducibleShapesReportDiagnosticWithoutGeneratedPartial(string declaration)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        {{declaration}}
        """
    );

    Assert.Contains(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.DoesNotContain("__expoEvent_OnReady", GeneratedText(result));
  }

  [Theory]
  [InlineData("override")]
  [InlineData("sealed override")]
  public void TypedEventOverridingModifiersReceiveMatchingInertImplementations(string modifier)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public abstract class BaseModule
        {
          public virtual Func<Task> OnReady => null!;
        }

        [ExpoModule]
        public partial class DeviceModule : BaseModule
        {
          [Event] public {{modifier}} partial Func<Task> OnReady { get; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    var partial = Assert.Single(result.GeneratedSources, source => source.HintName.EndsWith(".Events.g.cs", StringComparison.Ordinal));
    Assert.Contains($"public {modifier} partial", partial.Text);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void TypedEventRequiredModifierReceivesMatchingInertImplementation()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Threading.Tasks;
        using System.Diagnostics.CodeAnalysis;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public partial class DeviceModule
        {
          [SetsRequiredMembers] public DeviceModule() {}
          [Event] public required partial Func<Task> OnReady { get; set; }
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.Contains("public required partial", GeneratedText(result));
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData("[Event] public static partial Func<Task> OnStatic { get; }")]
  [InlineData("[Event] public partial Func<Task> OnSetter { get; private set; }")]
  [InlineData("[Event] public virtual partial Func<Task> OnVirtual { get; }")]
  public void TypedEventReproducibleRejectedPropertiesReceiveInertMatchingImplementations(string property)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule]
        public partial class DeviceModule
        {
          {{property}}
        }
        """
    );

    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI018");
    Assert.Contains("partial", GeneratedText(result));
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorAcceptsSharedObjectDeclarationWithImplicitName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorAcceptsSharedObjectDeclarationWithExplicitName()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject("NativeCache")]
        public sealed partial class CacheEntry : SharedObject
        {
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorAcceptsSharedObjectDerivedIndirectlyThroughSharedRef()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class ImageRef : SharedRef<string>
        {
          public ImageRef(string reference) : base(reference)
          {
          }
        }

        [ExpoModule(Classes = new[] { typeof(ImageRef) })]
        public sealed partial class ImageModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void SharedObjectAuthoringApiSurfaceCompiles()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS]
          public CacheEntry()
          {
          }

          protected override void OnRelease()
          {
          }
        }

        [ExpoSharedObject]
        public sealed partial class ImageRef : SharedRef<string>
        {
          public ImageRef(string reference) : base(reference)
          {
          }

          public string Reference => Ref;
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(ImageRef) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorIgnoresTheMemoryPressureOverride()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS]
          public CacheEntry()
          {
          }

          protected override long GetAdditionalMemoryPressure() => 4096;
        }

        [ExpoSharedObject]
        public sealed partial class ImageRef : SharedRef<string>
        {
          public ImageRef(string reference) : base(reference)
          {
          }

          protected override long GetAdditionalMemoryPressure() => Ref.Length;
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(ImageRef) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    Assert.DoesNotContain(
        result.Diagnostics,
        diagnostic => diagnostic.GetMessage().Contains("AdditionalMemoryPressure", StringComparison.Ordinal)
    );
    Assert.All(
        result.GeneratedSources,
        source => Assert.DoesNotContain("AdditionalMemoryPressure", source.Text)
    );
  }

  [Fact]
  public void SharedObjectSharedRefRefPropertyIsReadOnly()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class ImageRef : SharedRef<string>
        {
          public ImageRef(string reference) : base(reference)
          {
          }
        }

        public static class Mutator
        {
          public static void Mutate(ImageRef image) => image.Ref = "other";
        }
        """
    );

    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "CS0200");
  }

  [Theory]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      public sealed class Container
      {
        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
        }
      }
      """,
      "CacheEntry",
      "top-level")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public sealed partial class CacheEntry<T> : SharedObject
      {
      }
      """,
      "CacheEntry",
      "non-generic")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public partial class CacheEntry : SharedObject
      {
      }
      """,
      "CacheEntry",
      "sealed")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public sealed class CacheEntry : SharedObject
      {
      }
      """,
      "CacheEntry",
      "partial")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public sealed partial class CacheEntry
      {
      }
      """,
      "CacheEntry",
      "derive from Expo.ModulesCore.SharedObject")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject(null)]
      public sealed partial class CacheEntry : SharedObject
      {
      }
      """,
      "CacheEntry",
      "non-empty")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("")]
      public sealed partial class CacheEntry : SharedObject
      {
      }
      """,
      "CacheEntry",
      "non-empty")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("   ")]
      public sealed partial class CacheEntry : SharedObject
      {
      }
      """,
      "CacheEntry",
      "non-empty")]
  public void GeneratorReportsInvalidSharedObjectDeclaration(
      string source,
      string typeName,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(source);

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI021");
    Assert.Contains(typeName, diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    var locatedText = diagnostic.Location.SourceTree!
        .GetText(TestContext.Current.CancellationToken)
        .ToString(diagnostic.Location.SourceSpan);
    Assert.Contains(typeName, locatedText);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData(
      """
        [JS]
        public CacheEntry()
        {
        }

        [JS]
        public CacheEntry(int size)
        {
        }
      """,
      "declares multiple [JS] constructors")]
  [InlineData(
      """
        [JS]
        private CacheEntry()
        {
        }
      """,
      "must be public or internal")]
  [InlineData(
      """
        [JS("create")]
        public CacheEntry()
        {
        }
      """,
      "must not declare an explicit JavaScript name")]
  [InlineData(
      """
        [JS]
        static CacheEntry()
        {
        }
      """,
      "must be an instance constructor")]
  public void GeneratorReportsInvalidSharedObjectConstructor(string constructor, string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
        {{constructor}}
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI022");
    Assert.Contains("CacheEntry", diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    var locatedText = diagnostic.Location.SourceTree!
        .GetText(TestContext.Current.CancellationToken)
        .ToString(diagnostic.Location.SourceSpan);
    Assert.Contains("CacheEntry", locatedText);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData(
      "[JS] public CacheEntry(decimal size) { }",
      "CacheEntry",
      "size",
      "System.Decimal")]
  [InlineData(
      "[JS] public CacheEntry(System.Span<byte> data) { }",
      "CacheEntry",
      "data",
      "Span")]
  public void GeneratorReportsSharedObjectConstructorParameterWithoutCodec(
      string constructor,
      string typeName,
      string parameterName,
      string expectedType)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          {{constructor}}
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains(typeName, diagnostic.GetMessage());
    Assert.Contains($"constructor parameter '{parameterName}'", diagnostic.GetMessage());
    Assert.Contains(expectedType, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData(
      "[JS] public CacheEntry(SharedObject value) { }",
      "polymorphic SharedObject base")]
  [InlineData(
      "[JS] public CacheEntry(SharedRef<string> value) { }",
      "managed carrier base")]
  [InlineData(
      "[JS] public CacheEntry(UnattributedEntry value) { }",
      "not marked [ExpoSharedObject]")]
  public void GeneratorReportsSharedObjectConstructorParameterBoundaryUse(
      string constructor,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed class UnattributedEntry : SharedObject
        {
        }

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          {{constructor}}
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains("CacheEntry", diagnostic.GetMessage());
    Assert.Contains("constructor parameter 'value'", diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorAcceptsOwnedSharedObjectConstructorParameter()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS]
          public CacheEntry()
          {
          }
        }

        [ExpoSharedObject]
        public sealed partial class Snapshot : SharedObject
        {
          [JS]
          public Snapshot(CacheEntry entry)
          {
          }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(Snapshot) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData("[JS] public static int GetSize() => 1;", "GetSize", "static")]
  [InlineData("[JS] public T Identity<T>(T value) => value;", "Identity", "generic")]
  [InlineData("[JS] internal protected int GetSize() => 1;", "GetSize", "public or internal")]
  [InlineData("[JS] protected override long GetAdditionalMemoryPressure() => 1;", "GetAdditionalMemoryPressure", "public or internal")]
  [InlineData("[JS] public static bool Ready => true;", "Ready", "static")]
  [InlineData("[JS] public bool this[int index] => true;", "this[]", "indexed")]
  [InlineData("[JS] public bool Ready { set { } }", "Ready", "setter-only")]
  [InlineData("[JS] public bool Ready { get; init; }", "Ready", "init")]
  [InlineData("[JS] public decimal Total => 0m;", "Total", "System.Decimal")]
  [InlineData("[JS] public decimal GetTotal() => 0m;", "GetTotal", "System.Decimal")]
  [InlineData("[JS] public void Store(decimal value) { }", "Store", "System.Decimal")]
  public void GeneratorReportsInvalidSharedObjectMember(
      string member,
      string memberName,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          {{member}}
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains(memberName, diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData(
      "[JS] public void Store(SharedObject value) { }",
      "Store",
      "polymorphic SharedObject base")]
  [InlineData(
      "[JS] public void StoreRef(SharedRef<string> value) { }",
      "StoreRef",
      "managed carrier base")]
  [InlineData(
      "[JS] public SharedObject Load() => null!;",
      "Load",
      "polymorphic SharedObject base")]
  [InlineData(
      "[JS] public System.Threading.Tasks.Task<SharedObject> LoadAsync() => null!;",
      "LoadAsync",
      "polymorphic SharedObject base")]
  [InlineData(
      "[JS] public UnattributedEntry LoadCustom() => null!;",
      "LoadCustom",
      "not marked [ExpoSharedObject]")]
  [InlineData(
      "[JS] public SharedObject Value => null!;",
      "Value",
      "polymorphic SharedObject base")]
  public void GeneratorReportsDirectSharedObjectBaseBoundaryUse(
      string member,
      string memberName,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed class UnattributedEntry : SharedObject
        {
        }

        [ExpoModule]
        public sealed partial class CacheModule
        {
          {{member}}
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains(memberName, diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  // Only the inaccessible overload may be removed from the model; the accessible overload
  // keeps its own signature. Shared-object members are validated but not emitted in this
  // slice, so survival is observed through the reserved-name validation that runs after
  // inaccessible members are filtered out: the accessible overload must still reach it.
  [Fact]
  public void GeneratorKeepsAccessibleSharedObjectOverloadOfInaccessibleMethod()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS("releaseNumber")] private void Release(int value) { }
          [JS("release")] public void Release(string value) { }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var inaccessible = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains("Release", inaccessible.GetMessage());
    Assert.Contains("not public or internal", inaccessible.GetMessage());
    var reserved = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI025");
    Assert.Contains("'release'", reserved.GetMessage());
    Assert.Contains("reserved for the shared object prototype", reserved.GetMessage());
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  // Duplicate JavaScript-name detection runs over all authored [JS] members before
  // accessibility filtering, so a private overload that also collides on the JavaScript
  // name keeps reporting both problems: EXPOJSI023 for the inaccessible member and
  // EXPOJSI025 for the authored name collision. Each diagnostic points at a distinct
  // authored issue, and neither member is emitted.
  [Fact]
  public void GeneratorReportsInaccessibleAndDuplicateSharedObjectOverloadsSeparately()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS] private void Store(int value) { }
          [JS] public void Store(string value) { }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var inaccessible = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains("Store", inaccessible.GetMessage());
    Assert.Contains("not public or internal", inaccessible.GetMessage());
    var duplicate = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI025");
    Assert.Contains("'store'", duplicate.GetMessage());
    Assert.Contains("a duplicate", duplicate.GetMessage());
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorReportsDirectSharedObjectBaseUseOnSharedObjectMember()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS] public void Store(SharedRef<string> value) { }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains("Store", diagnostic.GetMessage());
    Assert.Contains("managed carrier base", diagnostic.GetMessage());
  }

  [Theory]
  [InlineData("[JS] public void StoreAll(System.Collections.Generic.IReadOnlyList<CacheEntry> entries) { }")]
  [InlineData("[JS] public void StoreMap(System.Collections.Generic.Dictionary<string, CacheEntry> entries) { }")]
  [InlineData("[JS] public void StoreHolder(Holder holder) { }")]
  [InlineData("[JS] public void Subscribe(JavaScriptCallback<CacheEntry> callback) { }")]
  [InlineData("[JS] public System.Collections.Generic.IReadOnlyList<CacheEntry> LoadAll() => null!;")]
  public void GeneratorAcceptsConcreteSharedObjectComposition(string member)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
        }

        public sealed record Holder(CacheEntry Entry);

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
          {{member}}
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoModule(Classes = new[] { typeof(string) })]
      public sealed partial class CacheModule
      {
      }
      """,
      "string",
      "not an [ExpoSharedObject] class")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      public sealed class UnattributedEntry : SharedObject
      {
      }

      [ExpoModule(Classes = new[] { typeof(UnattributedEntry) })]
      public sealed partial class CacheModule
      {
      }
      """,
      "UnattributedEntry",
      "not an [ExpoSharedObject] class")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public sealed partial class CacheEntry : SharedObject
      {
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(CacheEntry) })]
      public sealed partial class CacheModule
      {
      }
      """,
      "CacheEntry",
      "more than once")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public sealed partial class CacheEntry : SharedObject
      {
      }
      """,
      "CacheEntry",
      "no module lists it")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject]
      public sealed partial class CacheEntry : SharedObject
      {
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
      public sealed partial class CacheModule
      {
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
      public sealed partial class BackupModule
      {
      }
      """,
      "CacheEntry",
      "multiple modules")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("Entry")]
      public sealed partial class CacheEntry : SharedObject
      {
      }

      [ExpoSharedObject("Entry")]
      public sealed partial class DiskEntry : SharedObject
      {
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(DiskEntry) })]
      public sealed partial class CacheModule
      {
      }
      """,
      "Entry",
      "already used")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("getSize")]
      public sealed partial class CacheEntry : SharedObject
      {
        [JS]
        public CacheEntry()
        {
        }
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
      public sealed partial class CacheModule
      {
        [JS] public int GetSize() => 1;
      }
      """,
      "getSize",
      "generated function 'getSize'")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("ready")]
      public sealed partial class CacheEntry : SharedObject
      {
        [JS]
        public CacheEntry()
        {
        }
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
      public sealed partial class CacheModule
      {
        [JS] public bool Ready => true;
      }
      """,
      "ready",
      "generated property 'ready'")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("Entry")]
      public sealed partial class CacheEntry : SharedObject
      {
        [JS]
        public CacheEntry()
        {
        }
      }

      [ExpoSharedObject("Entry")]
      public sealed partial class DiskEntry : SharedObject
      {
        [JS]
        public DiskEntry()
        {
        }
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(DiskEntry) })]
      public sealed partial class CacheModule
      {
      }
      """,
      "Entry",
      "already used")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("startObserving")]
      public sealed partial class CacheEntry : SharedObject
      {
        [JS]
        public CacheEntry()
        {
        }
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
      [Events("change")]
      public sealed partial class CacheModule
      {
        [OnStartObserving] public void Start(string eventName) { }
      }
      """,
      "startObserving",
      "observing hook 'startObserving'")]
  [InlineData(
      """
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("addListener")]
      public sealed partial class CacheEntry : SharedObject
      {
        [JS]
        public CacheEntry()
        {
        }
      }

      [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
      [Events("change")]
      public sealed partial class CacheModule
      {
      }
      """,
      "addListener",
      "reserved event-runtime member 'addListener'")]
  public void GeneratorReportsInvalidSharedObjectOwnership(
      string source,
      string expectedName,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(source);

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI024");
    Assert.Contains(expectedName, diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData(
      """
        [JS] public int GetSize() => 1;
        [JS("getSize")] public int Size() => 2;
      """,
      "getSize",
      "a duplicate")]
  [InlineData(
      """
        [JS] public int GetSize() => 1;
        [JS("getSize")] public bool Ready => true;
      """,
      "getSize",
      "a duplicate")]
  [InlineData(
      "[JS] public void Release() { }",
      "release",
      "reserved for the shared object prototype")]
  [InlineData(
      "[JS(\"constructor\")] public void Rebuild() { }",
      "constructor",
      "reserved for the shared object prototype")]
  [InlineData(
      "[JS(\"__proto__\")] public bool Proto => true;",
      "__proto__",
      "reserved for the shared object prototype")]
  public void GeneratorReportsDuplicateOrReservedSharedObjectMemberName(
      string members,
      string javaScriptName,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
        {{members}}
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI025");
    Assert.Contains("CacheEntry", diagnostic.GetMessage());
    Assert.Contains($"'{javaScriptName}'", diagnostic.GetMessage());
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.NotEqual(Location.None, diagnostic.Location);
    Assert.DoesNotContain(result.Diagnostics, item =>
        item.Id.StartsWith("CS", StringComparison.Ordinal) && item.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorAcceptsSharedObjectMembersAndModuleBoundaries()
  {
    var result = GeneratorTestHost.Run(
        """
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS]
          public CacheEntry(string key, int size = 16)
          {
            Key = key;
            Size = size;
          }

          [JS] public string Key { get; }
          [JS] public int Size { get; set; }
          [JS] public string Tag { get; internal set; } = "";
          [JS] public int GetCost() => Size;
          [JS("resetNow")] public void Reset() { }
          [JS] public Task Refresh() => Task.CompletedTask;
          [JS] public Task<int> LoadAsync() => Task.FromResult(Size);
          [JS] public CacheEntry Clone(CacheEntry other) => other;
        }

        [ExpoSharedObject("NativeSnapshot")]
        public sealed partial class Snapshot : SharedObject
        {
          [JS] public int Version => 1;
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry), typeof(Snapshot) })]
        public sealed partial class CacheModule
        {
          [JS] public CacheEntry MakeEntry(CacheEntry template) => template;
          [JS] public Task<Snapshot> CaptureAsync() => Task.FromResult<Snapshot>(null!);
          [JS] public CacheEntry Latest { get; set; } = null!;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorAcceptsConcreteSharedRefSubclassAtBoundary()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class ImageRef : SharedRef<string>
        {
          public ImageRef(string reference) : base(reference)
          {
          }
        }

        [ExpoModule(Classes = new[] { typeof(ImageRef) })]
        public sealed partial class ImageModule
        {
          [JS] public ImageRef Snapshot(ImageRef source) => source;
        }
        """
    );

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorEmitsSharedObjectClassInstallationAndDirectBindings()
  {
    var result = GeneratorTestHost.Run("""
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [JS]
          public CacheEntry(double start)
          {
            Total = start;
          }

          [JS]
          public double Total { get; set; }

          [JS]
          public double Increment(double by)
          {
            Total += by;
            return Total;
          }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
          [JS]
          public CacheEntry MakeEntry(double start) => new(start);

          [JS]
          public double ReadEntry(CacheEntry entry) => entry.Total;

          [JS]
          public async Task<CacheEntry> MakeEntryLater(double start)
          {
            await Task.Yield();
            return new CacheEntry(start);
          }
        }
        """);

    Assert.DoesNotContain(
        result.Diagnostics,
        diagnostic => diagnostic.Severity == DiagnosticSeverity.Error
    );
    var text = GeneratedText(result);

    // Class installation happens inside the module registration function, after the module is
    // materialized, and not in the lazy provider metadata registration.
    var installIndex = text.IndexOf("GeneratedSharedObjectClass.Install(", StringComparison.Ordinal);
    var materializeIndex = text.IndexOf("GetOrCreateModule(", StringComparison.Ordinal);
    var lazyMetadataIndex = text.IndexOf("RegisterLazyModule(", StringComparison.Ordinal);
    Assert.True(installIndex > materializeIndex && materializeIndex > 0);
    Assert.True(lazyMetadataIndex > 0 && installIndex > lazyMetadataIndex);
    Assert.DoesNotContain(
        "GeneratedSharedObjectClass.Install(",
        text.Substring(lazyMetadataIndex, materializeIndex - lazyMetadataIndex)
    );

    // The receiver resolves through SharedObjectCodec<T> and the current runtime context before
    // authored code runs, and the authored constructor/method/property are called directly.
    Assert.Contains(
        "SharedObjectCodec<global::Expo.TestModules.CacheEntry>.Decode(thisValue, runtime, __expoRuntimeContext)",
        text
    );
    Assert.Contains("new global::Expo.TestModules.CacheEntry(", text);
    Assert.Contains("module.Increment(", text);
    Assert.Contains("module.Total", text);
    Assert.Contains("typeof(global::Expo.TestModules.CacheEntry)", text);

    // Shared decode and encode pass the runtime context explicitly.
    Assert.Contains(
        "SharedObjectCodec<global::Expo.TestModules.CacheEntry>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)",
        text
    );
    Assert.Contains(
        "SharedObjectCodec<global::Expo.TestModules.CacheEntry>.Encode(module.MakeEntry(__expoArg0), runtime, __expoRuntimeContext)",
        text
    );

    // Asynchronous shared results capture the exact runtime context inside the host-function
    // frame and settle with the captured context, never the thread-static accessor.
    Assert.Contains("var __expoRuntimeContext = GeneratedFunction.CurrentRuntimeContext;", text);
    Assert.Contains(
        "SharedObjectCodec<global::Expo.TestModules.CacheEntry>.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)",
        text
    );
    var factories = AsyncSettlementFactories(text);
    Assert.NotEmpty(factories);
    foreach (var factory in factories)
    {
      Assert.DoesNotContain("CurrentRuntimeContext", factory, StringComparison.Ordinal);
    }

    // Generated paths stay free of reflection, dynamic dispatch, JSON, and boxed argument arrays.
    Assert.DoesNotContain("System.Reflection", text);
    Assert.DoesNotContain("dynamic ", text);
    Assert.DoesNotContain("Json", text);
    Assert.DoesNotContain("object?[]", text);
  }

  [Fact]
  public void GeneratorEmitsNativeCreatedOnlyClassWithoutConstructorExposure()
  {
    var result = GeneratorTestHost.Run("""
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject("NativeSnapshot")]
        public sealed partial class SnapshotEntry : SharedObject
        {
          [JS]
          public double Stamp => 7;
        }

        [ExpoModule(Classes = new[] { typeof(SnapshotEntry) })]
        public sealed partial class SnapshotModule
        {
          [JS]
          public SnapshotEntry MakeSnapshot() => new();
        }
        """);

    Assert.DoesNotContain(
        result.Diagnostics,
        diagnostic => diagnostic.Severity == DiagnosticSeverity.Error
    );
    var text = GeneratedText(result);

    // The class still installs its internal prototype under the explicit name, but no
    // constructor factory is exposed for a native-created-only class.
    Assert.Contains("GeneratedSharedObjectClass.Install(", text);
    Assert.Contains("\"NativeSnapshot\",", text);
    var installIndex = text.IndexOf("GeneratedSharedObjectClass.Install(", StringComparison.Ordinal);
    var installCall = text.Substring(installIndex, text.IndexOf(");", installIndex, StringComparison.Ordinal) - installIndex);
    Assert.Contains("null", installCall);
    Assert.DoesNotContain("ConstructSharedObject_", text);
  }

  [Fact]
  public void GeneratorEmitsAwaitableSharedObjectEventBinding()
  {
    var result = GeneratorTestHost.Run("""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Progress(double Value);

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [Event]
          public partial Func<Progress, Task> OnProgress { get; }

          [Event("ReadyNow")]
          internal partial Func<Task> OnReady { get; }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """);

    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    var text = GeneratedText(result);
    Assert.Contains("private readonly struct ProgressCodec", text);
    Assert.Contains("GeneratedSharedObjectEvents.EmitAsync<ProgressCodec", text);
    Assert.Contains("\"progress\"", text);
    Assert.Contains("\"ReadyNow\"", text);
    Assert.Contains("__ExpoModulesCoreInitializeSharedObjectEvents", text);
    Assert.Contains("private global::System.Func<global::Expo.TestModules.Progress, global::System.Threading.Tasks.Task>? __expoSharedObjectEvent_OnProgress", text);
    Assert.Contains("new[] { \"progress\", \"ReadyNow\" }", text);
    Assert.Contains("static (context, sharedObject) => InitializeSharedObjectEvents_", text);
  }

  [Theory]
  [InlineData("[Event] public partial Action OnChange { get; }", "EXPOJSI026")]
  [InlineData("[Event] public partial Func<JavaScriptCallback<string>, Task> OnChange { get; }", "EXPOJSI027")]
  [InlineData("[Event(\"same\")] public partial Func<Task> OnOther { get; }", "EXPOJSI028")]
  public void GeneratorReportsInvalidSharedObjectEvent(string member, string diagnosticId)
  {
    var duplicate = diagnosticId == "EXPOJSI028"
        ? "[Event(\"same\")] public partial Func<Task> OnChange { get; }"
        : string.Empty;
    var result = GeneratorTestHost.Run($$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          {{duplicate}}
          {{member}}
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """);

    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == diagnosticId);
    Assert.DoesNotContain(result.Diagnostics, diagnostic =>
        diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) && diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Fact]
  public void GeneratorReportsEventOnUnrelatedClass()
  {
    var result = GeneratorTestHost.Run("""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        public partial class Unrelated
        {
          [Event]
          public partial Func<Task> OnChange { get; }
        }
        """);

    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI026");
    Assert.DoesNotContain(result.Diagnostics, diagnostic =>
        diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) && diagnostic.Severity == DiagnosticSeverity.Error);
  }

  [Theory]
  [InlineData("partial Func<Task> OnChange { get; set; }")]
  [InlineData("Func<Task> OnChange { get; } = null!;")]
  public void GeneratorReportsSharedObjectEventPropertyShapes(string declaration)
  {
    var result = GeneratorTestHost.Run($$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;
        [ExpoSharedObject] public sealed partial class Entry : SharedObject
        {
          [Event] public {{declaration}}
        }
        [ExpoModule(Classes = new[] { typeof(Entry) })] public sealed partial class Owner { }
        """);
    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI026");
    Assert.Equal(6, diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1);
    Assert.Contains("OnChange", diagnostic.GetMessage());
  }

  [Theory]
  [InlineData("addListener")]
  [InlineData("removeListener")]
  [InlineData("removeAllListeners")]
  [InlineData("emit")]
  [InlineData("listenerCount")]
  [InlineData("removeSubscription")]
  public void GeneratorReservesSharedObjectEventPrototypeMethods(string name)
  {
    var result = GeneratorTestHost.Run($$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;
        [ExpoSharedObject] public sealed partial class Entry : SharedObject
        {
          [Event] public partial Func<Task> OnChange { get; }
          [JS("{{name}}")] public void Conflict() { }
        }
        [ExpoModule(Classes = new[] { typeof(Entry) })] public sealed partial class Owner { }
        """);
    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI025");
    Assert.Contains(name, diagnostic.GetMessage());
  }

  [Fact]
  public void GeneratorUsesDistinctRecordCodecsForCollidingFullyQualifiedPayloadHashes()
  {
    var result = GeneratorTestHost.Run("""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace N15qp1ec1guuw83 { public readonly record struct Progress(int ModuleValue); }
        namespace N1sm951cf6akgv { public readonly record struct Progress(string SharedValue); }

        namespace Expo.TestModules
        {
          [ExpoSharedObject]
          public sealed partial class Entry : SharedObject
          {
            [Event] public partial Func<N1sm951cf6akgv.Progress, Task> OnSharedProgress { get; }
          }

          [ExpoModule(Classes = new[] { typeof(Entry) })]
          public sealed partial class Owner
          {
            [Event] public partial Func<N15qp1ec1guuw83.Progress, Task> OnModuleProgress { get; }
          }
        }
        """);

    Assert.DoesNotContain(result.Diagnostics, diagnostic =>
        diagnostic.Severity == DiagnosticSeverity.Error);
    var text = GeneratedText(result);
    Assert.Contains("global::N15qp1ec1guuw83.Progress", text);
    Assert.Contains("global::N1sm951cf6akgv.Progress", text);
    Assert.Equal(2, text.Split("private readonly struct ProgressCodec_", StringSplitOptions.None).Length - 1);
  }

  [Theory]
  [InlineData("sealed partial record")]
  [InlineData("partial record struct")]
  public void AttributedRecordSharedObjectsReceiveControlledEventDiagnostics(string declaration)
  {
    var result = GeneratorTestHost.Run($$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        [ExpoSharedObject]
        public {{declaration}} Entry
        {
          [Event]
          public partial Func<Task> OnReady { get; }
        }
        """);

    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI021");
    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI026");
    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "CS9248");
    Assert.Contains("cannot be used because its declaration is invalid", GeneratedText(result));
  }

  [Fact]
  public void InvalidSharedObjectDeclarationStillControlsEventDiagnosticAndPartial()
  {
    var result = GeneratorTestHost.Run("""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        [ExpoSharedObject]
        public partial class InvalidEntry : SharedObject
        {
          [Event]
          public partial Func<Task> OnReady { get; }
        }
        """);

    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI021");
    Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "EXPOJSI026");
    Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "CS9248");
    Assert.Contains("cannot be used because its declaration is invalid", GeneratedText(result));
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void DuplicateSharedObjectEventNamesInvalidateEveryDeclaration(bool reverseOrder)
  {
    var first = "[Event(\"same\")] public partial Func<Task> OnFirst { get; }";
    var second = "[Event(\"same\")] public partial Func<Task> OnSecond { get; }";
    var declarations = reverseOrder ? second + "\n" + first : first + "\n" + second;
    var result = GeneratorTestHost.Run($$"""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
          {{declarations}}
        }

        [ExpoModule(Classes = new[] { typeof(Entry) })]
        public sealed partial class Owner { }
        """);

    Assert.Equal(2, result.Diagnostics.Count(diagnostic => diagnostic.Id == "EXPOJSI028"));
    Assert.DoesNotContain(result.Diagnostics, diagnostic =>
        diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) &&
        diagnostic.Severity == DiagnosticSeverity.Error);
    var text = GeneratedText(result);
    Assert.DoesNotContain("GeneratedSharedObjectEvents.EmitAsync", text);
    Assert.DoesNotContain("new[] { \"same\" }", text);
  }

  [Fact]
  public void OrphanEventHintsIncludeFullyQualifiedContainerIdentity()
  {
    var result = GeneratorTestHost.Run("""
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace A
        {
          public partial class Entry
          {
            [Event] public partial Func<Task> OnReady { get; }
          }
        }

        namespace B
        {
          public partial class Entry
          {
            [Event] public partial Func<Task> OnReady { get; }
          }
        }
        """);

    Assert.Equal(2, result.Diagnostics.Count(diagnostic => diagnostic.Id == "EXPOJSI026"));
    Assert.DoesNotContain(result.Diagnostics, diagnostic =>
        diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) &&
        diagnostic.Severity == DiagnosticSeverity.Error);
    Assert.Equal(
        2,
        result.GeneratedSources.Count(source => source.HintName.EndsWith(".OrphanEvent.g.cs", StringComparison.Ordinal))
    );
  }

  [Fact]
  public void GeneratorWrapsSupportedNullableReferenceValuesInTheNullableReferenceCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Label(string Text);

        [ExpoModule("Nullable")]
        public sealed partial class NullableModule
        {
          [JS] public string? EchoText(string? value) => value;
          [JS] public Uri? EchoUri(Uri? value) => value;
          [JS] public byte[]? EchoBytes(byte[]? value) => value;
          [JS] public Label? EchoLabel(Label? value) => value;
        }
        """
    );

    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.EncodeResult(module.EchoText(__expoArg0), runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains("NullableReferenceCodec<global::System.Uri, UriCodec>", source);
    Assert.Contains("NullableReferenceCodec<byte[], ByteArrayCodec>", source);
    Assert.Contains(
        $"NullableReferenceCodec<global::Expo.TestModules.Label, {RecordCodecName("Label", "global::Expo.TestModules.Label")}>",
        source
    );
  }

  [Fact]
  public void GeneratorEmitsDedicatedAdaptersForNullableCollectionContainers()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("NullableCollections")]
        public sealed partial class NullableCollectionsModule
        {
          [JS] public IReadOnlyList<string>? EchoList(IReadOnlyList<string>? values) => values;
          [JS] public Dictionary<string, double>? EchoMap(Dictionary<string, double>? values) => values;
          [JS] public IReadOnlyDictionary<string, double>? EchoReadOnlyMap(
              IReadOnlyDictionary<string, double>? values) => values;
        }
        """
    );

    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    // The adapters expose the plain Decode shape, so generated dispatch must not reach for the
    // DecodeToArray and DecodeToDictionary helpers of the non-nullable collection codecs.
    Assert.Contains(
        "NullableReadOnlyListCodec<string, StringCodec>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableDictionaryCodec<double, NumberCodec<double>>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableReadOnlyDictionaryCodec<double, NumberCodec<double>>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)",
        source
    );
    Assert.DoesNotContain("NullableReadOnlyListCodec<string, StringCodec>.DecodeToArray", source);
  }

  [Fact]
  public void GeneratorComposesNullableCollectionContentsRecursively()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("NullableContents")]
        public sealed partial class NullableContentsModule
        {
          [JS] public IReadOnlyList<string?> EchoElements(IReadOnlyList<string?> values) => values;
          [JS] public Dictionary<string, string?> EchoValues(Dictionary<string, string?> values) => values;
          [JS] public IReadOnlyDictionary<string, string?> EchoReadOnlyValues(
              IReadOnlyDictionary<string, string?> values) => values;
          [JS] public IReadOnlyList<IReadOnlyList<string?>?>? EchoNested(
              IReadOnlyList<IReadOnlyList<string?>?>? values) => values;
        }
        """
    );

    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains(
        "JavaScriptArrayCodec<string?, NullableReferenceCodec<string, StringCodec>>",
        source
    );
    Assert.Contains(
        "JavaScriptDictionaryCodec<string?, NullableReferenceCodec<string, StringCodec>>",
        source
    );
    Assert.Contains(
        "NullableReadOnlyListCodec<global::System.Collections.Generic.IReadOnlyList<string?>?, " +
        "NullableReadOnlyListCodec<string?, NullableReferenceCodec<string, StringCodec>>>",
        source
    );
  }

  [Fact]
  public void GeneratorUsesTheNullableReferenceCodecForNullableRecordFields()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Profile(string Name, string? Nickname, IReadOnlyList<string>? Tags);

        [ExpoModule("Profiles")]
        public sealed partial class ProfilesModule
        {
          [JS] public Profile Echo(Profile value) => value;
        }
        """
    );

    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains(
        "var nickname = NullableReferenceCodec<string, StringCodec>.DecodeArgument(__expoFields, 1, runtime, context)",
        source
    );
    Assert.Contains(
        "var tags = NullableReadOnlyListCodec<string, StringCodec>.Decode(__expoFields.GetValue(2), runtime, context)",
        source
    );
    Assert.Contains("var name = StringCodec.DecodeArgument(__expoFields, 0, runtime, context)", source);
  }

  [Fact]
  public void GeneratorCarriesNullableReferenceCodecsAcrossEveryGeneratedSurface()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject("Entry")]
        public sealed partial class Entry : SharedObject
        {
          [JS] public Entry(string? label) => Label = label;
          [JS] public string? Label { get; set; }
          [JS] public string? Read(string? value) => value;
          [Event] public partial Func<string?, Task> OnChanged { get; }
        }

        [ExpoModule("Surfaces", Classes = new[] { typeof(Entry) })]
        [Events("onLegacy")]
        public sealed partial class SurfacesModule
        {
          [JS] public string? Sync() => null;
          [JS] public Task<string?> Async() => Task.FromResult<string?>(null);
          [JS] public string? WithDefault(string? value = "fallback") => value;
          [JS] public string? Text { get; set; }
          [JS] public Entry Make(string? label) => new(label);
          [Event] public partial Func<string?, Task> OnText { get; }
        }
        """
    );

    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.EncodeResult(module.Sync(), runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)",
        source
    );
    Assert.Contains(
        "arguments.IsUndefined(0) ? \"fallback\" : " +
        "NullableReferenceCodec<string, StringCodec>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.EncodeResult(module.Text, runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "__expoValue = NullableReferenceCodec<string, StringCodec>.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "emitter.EmitAsync<NullableReferenceCodec<string, StringCodec>, string?>(module, \"text\"",
        source
    );
    Assert.Contains(
        "GeneratedSharedObjectEvents.EmitAsync<NullableReferenceCodec<string, StringCodec>, string?>(" +
        "context, sharedObject, \"changed\"",
        source
    );
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.EncodeResult(module.Read(__expoArg0), runtime, __expoRuntimeContext)",
        source
    );
    Assert.Contains(
        "NullableReferenceCodec<string, StringCodec>.EncodeResult(module.Label, runtime, __expoRuntimeContext)",
        source
    );
  }

  [Fact]
  public void GeneratorKeepsStrictCodecsForNonNullableAndObliviousReferences()
  {
    var annotated = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Strict")]
        public sealed partial class StrictModule
        {
          [JS] public string Echo(string value) => value;
          [JS] public int? EchoNullableInt(int? value) => value;
        }
        """
    );

    AssertNoCompilerDiagnostics(annotated);
    var annotatedSource = GeneratedText(annotated);
    // A non-nullable reference keeps the strict codec, so JavaScript null still fails at decode
    // time instead of reaching authored code.
    Assert.Contains("StringCodec.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)", annotatedSource);
    Assert.DoesNotContain("NullableReferenceCodec<string", annotatedSource);
    Assert.Contains("NullableCodec<int, NumberCodec<int>>", annotatedSource);
    Assert.DoesNotContain("NullableReferenceCodec<int", annotatedSource);

    var oblivious = GeneratorTestHost.Run(
        """
        #nullable disable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Oblivious")]
        public sealed partial class ObliviousModule
        {
          [JS] public string Echo(string value) => value;
        }
        """
    );

    AssertNoCompilerDiagnostics(oblivious);
    var obliviousSource = GeneratedText(oblivious);
    Assert.Contains("StringCodec.DecodeArgument(arguments, 0, runtime, __expoRuntimeContext)", obliviousSource);
    Assert.DoesNotContain("NullableReferenceCodec", obliviousSource);
  }

  [Theory]
  [InlineData("JavaScriptValue", "global::Expo.JSI.JavaScriptValue", "JavaScriptValueCodec")]
  public void GeneratorReportsMethodDiagnosticsForExcludedNullableParametersAndReturns(
      string declaredType,
      string diagnosticType,
      string forbiddenCodec)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        #nullable enable
        using Expo.ModulesCore;
        using Expo.JSI;

        namespace Expo.TestModules;

        [ExpoModule("Excluded")]
        public sealed partial class ExcludedModule
        {
          [JS] public string TakesIt({{declaredType}}? value) => "x";
          [JS] public {{declaredType}}? ReturnsIt() => null;
        }
        """
    );

    var parameterDiagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI001");
    Assert.Contains(diagnosticType, parameterDiagnostic.GetMessage());
    var returnDiagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI002");
    Assert.Contains(diagnosticType, returnDiagnostic.GetMessage());
    var source = GeneratedText(result);
    Assert.DoesNotContain(forbiddenCodec, source);
    Assert.DoesNotContain("\"takesIt\"", source);
    Assert.DoesNotContain("\"returnsIt\"", source);
    AssertNoCompilerErrors(result);
  }

  [Fact]
  public void GeneratorReportsPropertyDiagnosticForExcludedNullableProperty()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;
        using Expo.JSI;

        namespace Expo.TestModules;

        [ExpoModule("Properties")]
        public sealed partial class PropertiesModule
        {
          [JS] public JavaScriptValue? Value { get; set; }
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI015");
    Assert.Contains("global::Expo.JSI.JavaScriptValue", diagnostic.GetMessage());
    var source = GeneratedText(result);
    Assert.DoesNotContain("JavaScriptValueCodec", source);
    Assert.DoesNotContain("\"value\"", source);
    AssertNoCompilerErrors(result);
  }

  [Fact]
  public void GeneratorReportsRecordDiagnosticForExcludedNullableRecordField()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;
        using Expo.JSI;

        namespace Expo.TestModules;

        public sealed record Holder(JavaScriptValue? Value);

        [ExpoModule("Holders")]
        public sealed partial class HoldersModule
        {
          [JS] public string TakeIt(Holder value) => "x";
        }
        """
    );

    var recordDiagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI007");
    Assert.Contains("Holder", recordDiagnostic.GetMessage());
    Assert.Contains("Value", recordDiagnostic.GetMessage());
    // The layered report stays as it is: the record field and the containing parameter both report.
    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI001");
    var source = GeneratedText(result);
    Assert.DoesNotContain("JavaScriptValueCodec", source);
    Assert.DoesNotContain("HolderCodec_", source);
    AssertNoCompilerErrors(result);
  }

  [Fact]
  public void GeneratorReportsEventDiagnosticsForExcludedNullablePayloads()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Expo.ModulesCore;
        using Expo.JSI;

        namespace Expo.TestModules;

        [ExpoSharedObject("Entry")]
        public sealed partial class Entry : SharedObject
        {
          [Event] public partial Func<JavaScriptValue?, Task> OnSharedValue { get; }
        }

        [ExpoModule("Events", Classes = new[] { typeof(Entry) })]
        public sealed partial class EventsModule
        {
          [Event] public partial Func<JavaScriptValue?, Task> OnValue { get; }
        }
        """
    );

    var moduleDiagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI019");
    Assert.Contains("OnValue", moduleDiagnostic.GetMessage());
    Assert.Contains("nullable annotation", moduleDiagnostic.GetMessage());
    var sharedDiagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI027");
    Assert.Contains("OnSharedValue", sharedDiagnostic.GetMessage());
    var source = GeneratedText(result);
    Assert.DoesNotContain("\"value\"", source);
    Assert.DoesNotContain("\"sharedValue\"", source);
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData("SharedRef<string>? value", "which is the SharedRef<T> managed carrier base")]
  public void GeneratorKeepsSharedObjectDiagnosticsForNullableSharedObjectBoundaries(
      string parameter,
      string expectedReason)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject("Entry")]
        public sealed partial class Entry : SharedObject
        {
          [JS] public Entry() { }
        }

        [ExpoModule("Shared", Classes = new[] { typeof(Entry) })]
        public sealed partial class SharedModule
        {
          [JS] public string TakeIt({{parameter}}) => "x";
        }
        """
    );

    var diagnostic = Assert.Single(
        result.Diagnostics,
        item => item.Id == "EXPOJSI023" && item.GetMessage().Contains("TakeIt", StringComparison.Ordinal)
    );
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    var source = GeneratedText(result);
    Assert.DoesNotContain("\"takeIt\"", source);
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData("[JS] public string TakeIt(SharedObject? value) => \"x\";", "TakeIt", "takeIt")]
  [InlineData("[JS] public SharedObject? GiveIt() => null;", "GiveIt", "giveIt")]
  [InlineData("[JS] public System.Threading.Tasks.Task<SharedObject?> GiveItAsync() => System.Threading.Tasks.Task.FromResult<SharedObject?>(null);", "GiveItAsync", "giveItAsync")]
  [InlineData("[JS] public SharedObject? Current => null;", "Current", "current")]
  public void GeneratorReportsSharedObjectDiagnosticForNullablePolymorphicBase(
      string declaration,
      string memberName,
      string jsName)
  {
    var result = GeneratorTestHost.Run(NullableSharedObjectModuleSource(declaration));

    AssertSingleSharedObjectDiagnostic(result, memberName, jsName, "which is the polymorphic SharedObject base");
  }

  [Theory]
  [InlineData("[JS] public string TakeIt(SharedObject? value) => \"x\";", "TakeIt", "takeIt")]
  [InlineData("[JS] public SharedObject? GiveIt() => null;", "GiveIt", "giveIt")]
  [InlineData("[JS] public SharedObject? Current => null;", "Current", "current")]
  [InlineData("[JS] public System.Threading.Tasks.Task<SharedObject?> GiveItAsync() => System.Threading.Tasks.Task.FromResult<SharedObject?>(null);", "GiveItAsync", "giveItAsync")]
  public void GeneratorReportsSharedObjectDiagnosticForNullablePolymorphicBaseOnSharedObjectClass(
      string declaration,
      string memberName,
      string jsName)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject("Holder")]
        public sealed partial class Holder : SharedObject
        {
          {{declaration}}
        }

        [ExpoModule("Shared", Classes = new[] { typeof(Holder) })]
        public sealed partial class SharedModule
        {
        }
        """
    );

    AssertSingleSharedObjectDiagnostic(result, memberName, jsName, "which is the polymorphic SharedObject base");
    Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
  }

  [Fact]
  public void GeneratorReportsSharedObjectDiagnosticForNullablePolymorphicBaseConstructorParameter()
  {
    // The control proves the constructor factory text appears when the constructor is emitted.
    var control = GeneratorTestHost.Run(HolderConstructorSource("string value"));
    Assert.Contains("ConstructSharedObject_", GeneratedText(control));

    var result = GeneratorTestHost.Run(HolderConstructorSource("SharedObject? value"));

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains("its [JS] constructor parameter 'value'", diagnostic.GetMessage());
    Assert.Contains("which is the polymorphic SharedObject base", diagnostic.GetMessage());
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "EXPOJSI001" or "EXPOJSI002" or "EXPOJSI008" or "EXPOJSI015");
    var source = GeneratedText(result);
    Assert.DoesNotContain("ConstructSharedObject_", source);
    Assert.DoesNotContain("SharedObjectCodec<global::Expo.ModulesCore.SharedObject", source);
    AssertNoCompilerErrors(result);
  }

  private static string HolderConstructorSource(string parameter) =>
      $$"""
      #nullable enable
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("Holder")]
      public sealed partial class Holder : SharedObject
      {
        [JS] public Holder({{parameter}}) { }
      }

      [ExpoModule("Shared", Classes = new[] { typeof(Holder) })]
      public sealed partial class SharedModule
      {
      }
      """;

  [Theory]
  [InlineData("UnattributedEntry", "which is not marked [ExpoSharedObject]")]
  [InlineData("OpenEntry", "which must be a top-level, non-generic, sealed [ExpoSharedObject] class")]
  [InlineData("Outer.Inner", "which must be a top-level, non-generic, sealed [ExpoSharedObject] class")]
  [InlineData("Box<int>", "which must be a top-level, non-generic, sealed [ExpoSharedObject] class")]
  [InlineData("OpenUnattributed", "which is not marked [ExpoSharedObject]")]
  [InlineData("AbstractEntry", "which must be a top-level, non-generic, sealed [ExpoSharedObject] class")]
  public void GeneratorKeepsTheInvalidConcreteClassReasonForNullableParameters(string typeName, string expectedReason)
  {
    foreach (var annotation in new[] { "", "?" })
    {
      var result = GeneratorTestHost.Run(
          $$"""
          #nullable enable
          using Expo.ModulesCore;

          namespace Expo.TestModules;

          public sealed class UnattributedEntry : SharedObject
          {
          }

          [ExpoSharedObject("OpenEntry")]
          public partial class OpenEntry : SharedObject
          {
          }

          public class OpenUnattributed : SharedObject
          {
          }

          [ExpoSharedObject("AbstractEntry")]
          public abstract partial class AbstractEntry : SharedObject
          {
          }

          public static class Outer
          {
            [ExpoSharedObject]
            public sealed partial class Inner : SharedObject
            {
            }
          }

          [ExpoSharedObject]
          public sealed partial class Box<T> : SharedObject
          {
          }

          [ExpoModule("Shared")]
          public sealed partial class SharedModule
          {
            [JS] public string TakeIt({{typeName}}{{annotation}} value) => "x";
          }
          """
      );

      var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
      Assert.Contains("TakeIt", diagnostic.GetMessage());
      Assert.Contains(expectedReason, diagnostic.GetMessage());
      Assert.DoesNotContain(result.Diagnostics, item => item.Id is "EXPOJSI001" or "EXPOJSI015");
      var source = GeneratedText(result);
      Assert.DoesNotContain("\"takeIt\"", source);
      Assert.DoesNotContain("SharedObjectCodec<", source);
      Assert.DoesNotContain("SharedObjectBaseCodec", source);
      AssertNoCompilerErrors(result);
    }
  }

  [Theory]
  [InlineData("[JS] public string TakeIt(SharedRef<string>? value) => \"x\";", "TakeIt", "takeIt")]
  [InlineData("[JS] public SharedRef<string>? GiveIt() => null;", "GiveIt", "giveIt")]
  [InlineData("[JS] public System.Threading.Tasks.Task<SharedRef<string>?> GiveItAsync() => System.Threading.Tasks.Task.FromResult<SharedRef<string>?>(null);", "GiveItAsync", "giveItAsync")]
  [InlineData("[JS] public SharedRef<string>? Current => null;", "Current", "current")]
  public void GeneratorReportsSharedObjectDiagnosticForNullableSharedRefOnEveryBoundary(
      string declaration,
      string memberName,
      string jsName)
  {
    var result = GeneratorTestHost.Run(NullableSharedObjectModuleSource(declaration));

    AssertSingleSharedObjectDiagnostic(result, memberName, jsName, "which is the SharedRef<T> managed carrier base");
  }

  [Fact]
  public void GeneratorReportsComposedSharedObjectDiagnosticForNullableElement()
  {
    var result = GeneratorTestHost.Run(
        NullableSharedObjectModuleSource(
            "[JS] public string TakeAll(System.Collections.Generic.IReadOnlyList<SharedObject?> values) => \"x\";"
        )
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI023");
    Assert.Contains("TakeAll", diagnostic.GetMessage());
    Assert.Contains("inside a composed codec", diagnostic.GetMessage());
    Assert.DoesNotContain(result.Diagnostics, item => item.Id == "EXPOJSI001");
    Assert.DoesNotContain("\"takeAll\"", GeneratedText(result));
    AssertNoCompilerErrors(result);
  }

  [Fact]
  public void GeneratorAcceptsNonNullConcreteSharedObjectParameter()
  {
    var result = GeneratorTestHost.Run(NullableSharedObjectModuleSource("[JS] public string TakeIt(Entry value) => \"x\";"));

    Assert.DoesNotContain(result.Diagnostics, item => item.Id.StartsWith("EXPOJSI", StringComparison.Ordinal));
    var source = GeneratedText(result);
    Assert.Contains("SharedObjectCodec<global::Expo.TestModules.Entry>", source);
    Assert.Contains("\"takeIt\"", source);
    AssertNoCompilerErrors(result);
  }

  private static string NullableSharedObjectModuleSource(string declaration) =>
      $$"""
      #nullable enable
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      [ExpoSharedObject("Entry")]
      public sealed partial class Entry : SharedObject
      {
        [JS] public Entry() { }
      }

      [ExpoModule("Shared", Classes = new[] { typeof(Entry) })]
      public sealed partial class SharedModule
      {
        {{declaration}}
      }
      """;

  private static void AssertSingleSharedObjectDiagnostic(GeneratorRunResult result, string memberName, string jsName, string expectedReason)
  {
    var diagnostic = Assert.Single(
        result.Diagnostics,
        item => item.Id == "EXPOJSI023" && item.GetMessage().Contains(memberName, StringComparison.Ordinal)
    );
    Assert.Contains(expectedReason, diagnostic.GetMessage());
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "EXPOJSI001" or "EXPOJSI002" or "EXPOJSI008" or "EXPOJSI015");
    var source = GeneratedText(result);
    Assert.DoesNotContain($"\"{jsName}\"", source);
    Assert.DoesNotContain("SharedObjectCodec<global::Expo.ModulesCore.SharedObject", source);
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData("System.Collections.Generic.List<string>", "global::System.Collections.Generic.List<string>")]
  [InlineData("System.Collections.Generic.Dictionary<int, string>", "global::System.Collections.Generic.Dictionary<int, string>")]
  [InlineData("System.Text.StringBuilder", "global::System.Text.StringBuilder")]
  public void GeneratorReportsUnsupportedTypeForAnnotatedReferencesWithoutAnInnerCodec(
      string declaredType,
      string diagnosticType)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Unsupported")]
        public sealed partial class UnsupportedModule
        {
          [JS] public string TakeIt({{declaredType}}? value) => "x";
        }
        """
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == "EXPOJSI001");
    Assert.Contains(diagnosticType, diagnostic.GetMessage());
    var source = GeneratedText(result);
    Assert.DoesNotContain("NullableReferenceCodec", source);
    Assert.DoesNotContain("\"takeIt\"", source);
    AssertNoCompilerErrors(result);
  }

  [Fact]
  public void GeneratorKeepsListUnsupportedWithAndWithoutANullableAnnotation()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System.Collections.Generic;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoModule("Lists")]
        public sealed partial class ListsModule
        {
          [JS] public string TakeStrict(List<string> values) => "x";
          [JS] public string TakeNullable(List<string>? values) => "x";
        }
        """
    );

    Assert.Equal(2, result.Diagnostics.Count(item => item.Id == "EXPOJSI001"));
    var source = GeneratedText(result);
    Assert.DoesNotContain("NullableReadOnlyListCodec", source);
    Assert.DoesNotContain("\"takeStrict\"", source);
    Assert.DoesNotContain("\"takeNullable\"", source);
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData("", "[JS] public int Take(IReadOnlyList<IReadOnlyList<int>> grid) => 0;")]
  [InlineData("", "[JS] public int Take(IReadOnlyList<IReadOnlyList<int>>? grid) => 0;")]
  [InlineData("", "[JS] public int Take(Dictionary<string, IReadOnlyList<int>> groups) => 0;")]
  [InlineData("", "[JS] public IReadOnlyList<Dictionary<string, int>> Make() => new List<Dictionary<string, int>>();")]
  [InlineData("public sealed record Holder(IReadOnlyList<int> Values);", "[JS] public Holder Echo(Holder holder) => holder;")]
  [InlineData("public sealed record Holder(Dictionary<string, int> Values);", "[JS] public Holder Echo(Holder holder) => holder;")]
  [InlineData("", "[JS] public int Call(JavaScriptCallback<IReadOnlyList<int>> callback) => 0;")]
  [InlineData("", "[JS] public string Call(JavaScriptCallback<ValueTuple<IReadOnlyList<int>>, string> callback) => \"\";")]
  [InlineData("", "[Event] public partial Func<IReadOnlyList<int>, Task> OnChange { get; }")]
  public void GeneratorCompilesNonNullCollectionsInComposedPositions(string declarations, string members)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        {{declarations}}

        [ExpoModule("Composed")]
        public sealed partial class ComposedModule : Module
        {
          public ComposedModule(DotnetRuntimeContext context) : base(context) {}

          {{members}}
        }
        """
    );

    Assert.Empty(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
    AssertNoCompilerErrors(result);
  }

  [Fact]
  public void GeneratorCompilesNonNullCollectionEventPayloadOnSharedObject()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class CacheEntry : SharedObject
        {
          [Event]
          public partial Func<IReadOnlyList<int>, Task> OnChange { get; }
        }

        [ExpoModule(Classes = new[] { typeof(CacheEntry) })]
        public sealed partial class CacheModule
        {
        }
        """
    );

    Assert.Empty(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData("[JS] public JavaScriptCallback<int> M() => throw new NotImplementedException();", "EXPOJSI002")]
  [InlineData("[JS] public Task<JavaScriptCallback<int>> M() => throw new NotImplementedException();", "EXPOJSI002")]
  [InlineData("[JS] public JavaScriptCallback<int> M(ReadOnlySpan<byte> data) => throw new NotImplementedException();", "EXPOJSI002")]
  public void GeneratorRejectsCallbackAtEncodePositions(string member, string expectedId)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { expectedId }, GeneratorDiagnosticIds(result));
  }

  [Theory]
  [InlineData("[JS] public int M(IReadOnlyList<JavaScriptCallback<int>> value) => 0;", "EXPOJSI001")]
  [InlineData("[JS] public int M(Dictionary<string, JavaScriptCallback<int>> value) => 0;", "EXPOJSI001")]
  [InlineData("[JS] public int M(JavaScriptCallback<ValueTuple<JavaScriptCallback<int>>, int> value) => 0;", "EXPOJSI008")]
  [InlineData("[JS] public int M(JavaScriptCallback<JavaScriptCallback<int>> value) => 0;", "EXPOJSI008")]
  public void GeneratorRejectsStaticHelperCodecsInGenericPositions(string member, string expectedId)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { expectedId }, GeneratorDiagnosticIds(result));
  }

  [Theory]
  [InlineData("[JS] public Entry(IReadOnlyList<JavaScriptCallback<int>> callbacks) { }")]
  public void GeneratorRejectsStaticHelperCodecsOnSharedObjectMembers(string member)
  {
    var result = GeneratorTestHost.Run(
        $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
          {{member}}
        }

        [ExpoModule(Classes = new[] { typeof(Entry) })]
        public sealed partial class EntryModule
        {
        }
        """
    );

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI023" }, GeneratorDiagnosticIds(result));
  }

  [Theory]
  [InlineData("JavaScriptCallback<int>", "[JS] public int M(Holder holder) => 0;", "EXPOJSI007,EXPOJSI001")]
  [InlineData("JavaScriptCallback<int>", "[JS] public Holder M() => throw new NotImplementedException();", "EXPOJSI007,EXPOJSI002")]
  [InlineData("JavaScriptCallback<int>", "[JS] public Holder Value { get; } = null!;", "EXPOJSI015")]
  public void GeneratorRejectsRecordFieldsThatNeedARuntimeContext(
      string fieldType,
      string member,
      string expectedIds)
  {
    var result = GeneratorTestHost.Run(
        ModuleSource($"public sealed record Holder({fieldType} Field);", member)
    );

    AssertNoCompilerErrors(result);
    Assert.Equal(expectedIds.Split(','), GeneratorDiagnosticIds(result));
  }

  [Fact]
  public void GeneratorPassesRuntimeContextToSpanFunctionSharedObjectReturns()
  {
    var result = GeneratorTestHost.Run(
        """
        using System;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
        }

        [ExpoModule(Classes = new[] { typeof(Entry) })]
        public sealed partial class EntryModule
        {
          [JS] public Entry Make(ReadOnlySpan<byte> data) => throw new NotImplementedException();
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var source = GeneratedText(result);
    Assert.Contains(
        "SharedObjectCodec<global::Expo.TestModules.Entry>.Encode(__expoSpanBuffer0.WithReadOnlyBytes(__expoArg0 => module.Make(__expoArg0)), runtime, __expoRuntimeContext)",
        source,
        StringComparison.Ordinal
    );
  }

  [Theory]
  [InlineData("Span<byte>")]
  [InlineData("ReadOnlySpan<byte>")]
  public void GeneratorRejectsAsyncSpanResults(string resultType)
  {
    // Span cannot be a Task type argument, so the user code has CS0306. The generator must still
    // report EXPOJSI002 and must not fail (CS8785), which would drop all generated output.
    var result = GeneratorTestHost.Run(
        ModuleSource(
            string.Empty,
            $"[JS] public Task<{resultType}> M() => throw new NotImplementedException();"
        )
    );

    Assert.Contains("EXPOJSI002", GeneratorDiagnosticIds(result));
    Assert.DoesNotContain(
        result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>(),
        item => item.Id == "CS8785"
    );
  }

  [Theory]
  [InlineData("[JS] public int M(JavaScriptValue value) => 0;", 1, "__expoArg0 = JavaScriptValueCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public int M(ArrayBuffer value) => 0;", 1, "global::Expo.ModulesCore.ArrayBuffer __expoArg0 = default!;")]
  [InlineData("[JS] public JavaScriptValue M() => throw new NotImplementedException();", 1, "CodecRelease.Release<global::Expo.JSI.JavaScriptValue, JavaScriptValueCodec>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("[JS] public ArrayBuffer M() => throw new NotImplementedException();", 1, "CodecRelease.Release<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("[JS] public JavaScriptValue Value { get; set; } = null!;", 2, "__expoValue = JavaScriptValueCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public JavaScriptValue M(ReadOnlySpan<byte> data, JavaScriptValue label) => label;", 1, "global::Expo.JSI.JavaScriptValue __expoArg1 = default!;")]
  [InlineData("[JS] public int M(JavaScriptObject value) => 0;", 1, "__expoArg0 = JavaScriptObjectCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public int M(JavaScriptObject? value) => 0;", 1, "NullableReferenceCodec<global::Expo.JSI.JavaScriptObject, JavaScriptObjectCodec>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("[JS] public JavaScriptObject M() => throw new NotImplementedException();", 1, "CodecRelease.Release<global::Expo.JSI.JavaScriptObject, JavaScriptObjectCodec>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("[JS] public JavaScriptObject Value { get; set; } = null!;", 2, "__expoValue = JavaScriptObjectCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  public void GeneratorReleasesDirectLeafMembersInFinally(
      string member,
      int expectedReleaseBlockCount,
      string expectedLine)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result);
    // One release block per leaf-bearing host function replaces every per-leaf `using` and `?.Dispose()`.
    Assert.Equal(expectedReleaseBlockCount, CountOccurrences(source, "CodecRelease.ThrowIfFailed("));
    Assert.Contains(expectedLine, source, StringComparison.Ordinal);
    Assert.DoesNotContain("__expoScope", source, StringComparison.Ordinal);
    Assert.DoesNotContain("?.Dispose();", source, StringComparison.Ordinal);
    Assert.DoesNotContain("using var __expoArg", source, StringComparison.Ordinal);
    Assert.DoesNotContain("using var __expoResult", source, StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorReleasesLeavesInSharedObjectFactoryAndMembers()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
          [JS] public Entry(JavaScriptValue value) { }
          [JS] public int Read(ArrayBuffer value) => 0;
        }

        [ExpoModule(Classes = new[] { typeof(Entry) })]
        public sealed partial class EntryModule
        {
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var source = GeneratedText(result);
    // The constructor factory and the prototype member each release their own leaves.
    var normalized = source.Replace("\r\n", "\n", StringComparison.Ordinal);
    var factoryStart = normalized.IndexOf("SharedObject ConstructSharedObject_", StringComparison.Ordinal);
    Assert.True(factoryStart >= 0);
    var factory = normalized[factoryStart..normalized.IndexOf("\n  }\n", factoryStart, StringComparison.Ordinal)];
    var memberStart = normalized.IndexOf("JavaScriptResult InvokeSharedObject_", StringComparison.Ordinal);
    Assert.True(memberStart >= 0);
    var member = normalized[memberStart..normalized.IndexOf("\n  }\n", memberStart, StringComparison.Ordinal)];
    Assert.Equal(1, CountOccurrences(factory, "CodecRelease.ThrowIfFailed("));
    Assert.Equal(1, CountOccurrences(member, "CodecRelease.ThrowIfFailed("));
    // The constructor runs inside the try, so the finally releases its argument after it returns or throws.
    var tryStart = factory.IndexOf("    try\n", StringComparison.Ordinal);
    var construct = factory.IndexOf("return new global::Expo.TestModules.", StringComparison.Ordinal);
    var finallyStart = factory.IndexOf("    finally\n", StringComparison.Ordinal);
    Assert.True(tryStart >= 0 && tryStart < construct && construct < finallyStart);
  }

  [Theory]
  [InlineData("[JS] public Task M(JavaScriptValue value) => Task.CompletedTask;", "return global::Expo.JSI.JavaScriptPromiseResult.Resolve(", "", false)]
  [InlineData("[JS] public Task<int> M(ArrayBuffer value) => Task.FromResult(0);", "StrongBox<(int, global::Expo.ModulesCore.DotnetRuntimeContext, global::Expo.ModulesCore.ArrayBuffer)>((__expoResult, __expoRuntimeContext, __expoArg0))", "NumberCodec<int>.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)", true)]
  [InlineData("[JS] public Task<JavaScriptValue> M() => throw new NotImplementedException();", "new global::System.Runtime.CompilerServices.StrongBox<(global::Expo.JSI.JavaScriptValue, global::Expo.ModulesCore.DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext))", "JavaScriptValueCodec.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)", true)]
  [InlineData("[JS] public Task<ArrayBuffer> M(JavaScriptValue value) => throw new NotImplementedException();", "StrongBox<(global::Expo.ModulesCore.ArrayBuffer, global::Expo.ModulesCore.DotnetRuntimeContext, global::Expo.JSI.JavaScriptValue)>((__expoResult, __expoRuntimeContext, __expoArg0))", "ArrayBufferCodec.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)", true)]
  public void GeneratorEmitsAsyncLeafReleaseShapes(
      string member,
      string expectedFragment,
      string expectedEncode,
      bool carriesState)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    // Errors and warnings: a nullable read of the state would warn with CS8604.
    AssertNoCompilerDiagnostics(result);
    var body = HostFunctionBody(GeneratedText(result), "Rejects_m_HostFunction");
    Assert.Contains(expectedFragment, body, StringComparison.Ordinal);
    Assert.Contains(expectedEncode, body, StringComparison.Ordinal);
    // A void result has no state. Any other result travels with the context and the leaf-bearing
    // arguments in a StrongBox to the factory or the abandon callback.
    Assert.Equal(carriesState, body.Contains("StrongBox", StringComparison.Ordinal));

    // The lambda calls the method, so the method cannot run before the Promise exists.
    var lambda = body.IndexOf("async _ =>", StringComparison.Ordinal);
    var call = body.IndexOf("await module.M(", StringComparison.Ordinal);
    var lambdaEnd = body.IndexOf("createError: ", StringComparison.Ordinal);
    Assert.Equal(1, CountOccurrences(body, "module.M("));
    Assert.True(lambda >= 0 && lambda < call && call < lambdaEnd);

    // A leaf-bearing argument is declared before the outer try, so a failure before the lambda
    // starts can release it in the outer catch. AsValue runs after that catch, so the host frame
    // never touches the arguments once the Promise lambda owns them.
    if (body.Contains("__expoArg0 = default!;", StringComparison.Ordinal))
    {
      var declaration = body.IndexOf("__expoArg0 = default!;", StringComparison.Ordinal);
      var firstTry = body.IndexOf("try", StringComparison.Ordinal);
      Assert.True(declaration < firstTry);
      var outerCatch = body.IndexOf("catch (global::System.Exception exception)", StringComparison.Ordinal);
      var outerRelease = body.IndexOf("(__expoArg0, ref __expoReleaseFailures);", outerCatch, StringComparison.Ordinal);
      var rejected = body.IndexOf("return global::Expo.JSI.JavaScriptResult.FromValue(GeneratedFunction.CreateRejectedPromise(jsRuntime, exception));", StringComparison.Ordinal);
      Assert.True(outerCatch >= 0 && outerRelease > outerCatch && outerRelease < rejected);
      var asValue = body.IndexOf("return global::Expo.JSI.JavaScriptResult.FromValue(__expoPromiseValue.AsValue());", StringComparison.Ordinal);
      Assert.True(asValue > rejected);
      // The lambda calls the method inside the try whose finally or catch releases the argument.
      var lambdaTry = body.IndexOf("            try", lambda, StringComparison.Ordinal);
      var lambdaRelease = body.IndexOf("(__expoArg0, ref __expoReleaseFailures);", call, StringComparison.Ordinal);
      Assert.True(lambdaTry > lambda && lambdaTry < call && lambdaRelease > call && lambdaRelease < lambdaEnd);
    }
  }

  // An abandoned Promise never runs the factory, so the abandon callback releases the
  // leaf-bearing argument that the state carries next to a leaf-free result.
  [Fact]
  public void GeneratedAbandonCallbackReleasesLeafArgumentOfLeafFreeAsyncResult()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public Task<int> M(ArrayBuffer value) => Task.FromResult(0);"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var body = HostFunctionBody(GeneratedText(result), "Rejects_m_HostFunction");
    var abandonStart = body.IndexOf("static __expoState =>", StringComparison.Ordinal);
    Assert.True(abandonStart >= 0);
    var abandon = body[abandonStart..];
    Assert.Contains(
        "CodecRelease.Release<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>(__expoState.Value.Item3, ref __expoReleaseFailures);",
        abandon);
    Assert.DoesNotContain("Encode(", abandon);
  }

  // A faulted, canceled or encode-failing task rejects through the scheduler, so every async
  // settlement shape must hand the converter to CreatePromise.
  [Theory]
  [InlineData("[JS] public Task<int> M() => Task.FromResult(0);")]
  [InlineData("[JS] public Task M(JavaScriptValue value) => Task.CompletedTask;")]
  [InlineData("[JS] public Task<JavaScriptValue> M() => throw new NotImplementedException();")]
  public void GeneratorPassesTheErrorConverterToEveryAsyncSettlementShape(string member)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var body = HostFunctionBody(GeneratedText(result), "Rejects_m_HostFunction")
        .Replace("\r\n", "\n", StringComparison.Ordinal);
    const string argument = "          createError: GeneratedFunction.CreateJavaScriptError\n      );";
    Assert.Equal(1, CountOccurrences(body, argument));
    var create = body.IndexOf(".CreatePromise(", StringComparison.Ordinal);
    var factory = body.IndexOf(argument, StringComparison.Ordinal);
    var outerCatch = body.IndexOf("catch (global::System.Exception exception)", StringComparison.Ordinal);
    Assert.True(create >= 0 && create < factory && factory < outerCatch);
    // A throw before the task still rejects through CreateRejectedPromise, never synchronously.
    Assert.Contains("return global::Expo.JSI.JavaScriptResult.FromValue(GeneratedFunction.CreateRejectedPromise(jsRuntime, exception));", body);
  }

  // A generated record codec passes the context it receives to each field codec. A record field
  // named `context` must not collide with that parameter.
  [Fact]
  public void GeneratedRecordCodecForwardsItsContextToEveryFieldCodec()
  {
    var result = GeneratorTestHost.Run(
        """
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public record Request(string context, int Count);

        [ExpoModule("Records")]
        public sealed partial class RecordsModule
        {
          [JS]
          public Request Echo(Request request) => request;
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    // The generated text uses the platform's line ending.
    var source = Assert.Single(result.GeneratedSources).Text.ReplaceLineEndings("\n");
    var codecStart = source.IndexOf("private readonly struct RequestCodec_", StringComparison.Ordinal);
    var codec = source[codecStart..source.IndexOf("\n  }\n", codecStart, StringComparison.Ordinal)];
    var fieldCalls = CountOccurrences(codec, "Codec.DecodeArgument(") + CountOccurrences(codec, "Codec<int>.DecodeArgument(") +
        CountOccurrences(codec, "Codec.EncodeResult(") + CountOccurrences(codec, "Codec<int>.EncodeResult(");
    Assert.Equal(4, fieldCalls);
    Assert.Contains("runtime.Execute(__expoRuntime => Decode(value.Ref, __expoRuntime, context));", codec, StringComparison.Ordinal);
    Assert.Equal(fieldCalls, CountOccurrences(codec, ", runtime, context)"));
    Assert.Equal(3, CountOccurrences(codec, "global::Expo.ModulesCore.DotnetRuntimeContext context)"));
  }

  // Every codec call takes the runtime context from one local that the host function reads once,
  // so the whole call runs against the context that owns the binding.
  [Fact]
  public void GeneratedBodyReadsRuntimeContextOnceWhenItCallsACodec()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public int Add(int a, int b) => a + b;"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var body = HostFunctionBody(GeneratedText(result), "Rejects_add_HostFunction");
    Assert.Equal(1, CountOccurrences(body, "GeneratedFunction.CurrentRuntimeContext"));
    Assert.Contains("var __expoRuntimeContext = GeneratedFunction.CurrentRuntimeContext;", body);
    var codecCalls = CountOccurrences(body, ".DecodeArgument(") + CountOccurrences(body, ".EncodeResult(");
    Assert.Equal(3, codecCalls);
    Assert.Equal(codecCalls, CountOccurrences(body, ", __expoRuntimeContext)"));
  }

  // A body without a codec call has no use for the context, and the thread-static read is skipped.
  [Fact]
  public void GeneratedBodyWithoutCodecDoesNotReadRuntimeContext()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public void Ping() { }"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    Assert.DoesNotContain("CurrentRuntimeContext", GeneratedText(result));
  }

  // Promise settlement runs after the host-function frame exits. The factory is static, so the
  // context reaches it only through the state, and it never reads the thread-static accessor.
  [Fact]
  public void GeneratedAsyncFactoryIsStaticAndReadsContextFromState()
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, "[JS] public Task<string> NameAsync() => Task.FromResult(\"\");"));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var body = HostFunctionBody(GeneratedText(result), "Rejects_nameAsync_HostFunction");
    var factoryStart = body.IndexOf("static (runtime, __expoState) =>", StringComparison.Ordinal);
    Assert.True(factoryStart >= 0);
    var factory = body[factoryStart..];
    Assert.DoesNotContain("CurrentRuntimeContext", factory);
    Assert.Contains("StringCodec.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2)", factory);
    Assert.Contains("StrongBox<(string, global::Expo.ModulesCore.DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext))", body);
    Assert.Equal(1, CountOccurrences(body, "GeneratedFunction.CurrentRuntimeContext"));
  }

  [Fact]
  public void GeneratorEmitsNoReleaseForLeafFreeMembers()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Pair(string Label, int Count);

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
        }

        [ExpoModule("LeafFree", Classes = new[] { typeof(Entry) })]
        public sealed partial class LeafFreeModule
        {
          [JS] public int Int(int value) => value;
          [JS] public string Text(string value) => value;
          [JS] public int List(IReadOnlyList<int> value) => value.Count;
          [JS] public Pair Record(Pair value) => value;
          [JS] public int Callback(JavaScriptCallback<int> callback) => 0;
          [JS] public int Shared(Entry entry) => 0;
          [JS] public Task<int> CountAsync() => Task.FromResult(0);
          [JS] public string SpanToText(ReadOnlySpan<byte> value) => "";
          [Event] public partial Func<JavaScriptValue, Task> OnValue { get; }
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    // Bindings with no wrapper leaf release nothing and keep their generated text.
    var source = GeneratedText(result);
    Assert.DoesNotContain("CodecRelease", source, StringComparison.Ordinal);
    Assert.DoesNotContain("default!", source, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("", "[JS] public int M(IReadOnlyList<ArrayBuffer> value) => 0;", "JavaScriptArrayCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>.DecodeToArray(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("", "[JS] public int M(IReadOnlyList<ArrayBuffer>? value) => 0;", "NullableReadOnlyListCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>")]
  [InlineData("", "[JS] public int M(IReadOnlyList<ArrayBuffer>? buffers = null) => 0;", "arguments.Count <= 0 ||")]
  [InlineData("", "[JS] public int M(Dictionary<string, ArrayBuffer> value) => 0;", "JavaScriptDictionaryCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>.DecodeToDictionary(")]
  [InlineData("", "[JS] public IReadOnlyDictionary<string, ArrayBuffer> M() => throw new NotImplementedException();", "CodecRelease.Release<global::System.Collections.Generic.IReadOnlyDictionary<string, global::Expo.ModulesCore.ArrayBuffer>, JavaScriptDictionaryCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("", "[JS] public IReadOnlyList<ArrayBuffer> Buffers { get; } = null!;", "JavaScriptArrayCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>.Encode(__expoResult, runtime, __expoRuntimeContext)")]
  [InlineData("", "[JS] public Task<IReadOnlyList<ArrayBuffer>?> M() => throw new NotImplementedException();", "StrongBox<(global::System.Collections.Generic.IReadOnlyList<global::Expo.ModulesCore.ArrayBuffer>?, global::Expo.ModulesCore.DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext))")]
  [InlineData("", "[JS] public int M(IReadOnlyList<JavaScriptValue> value) => 0;", "JavaScriptArrayCodec<global::Expo.JSI.JavaScriptValue, JavaScriptValueCodec>")]
  [InlineData("", "[JS] public int M(Dictionary<string, JavaScriptValue> value) => 0;", "JavaScriptDictionaryCodec<global::Expo.JSI.JavaScriptValue, JavaScriptValueCodec>")]
  [InlineData("public sealed record Holder(IReadOnlyList<ArrayBuffer> Field);", "[JS] public int M(Holder holder) => 0;", "IJavaScriptCodec<global::Expo.TestModules.Holder>")]
  [InlineData("public sealed record Shelf(IReadOnlyList<Dictionary<string, ArrayBuffer>> Rows);", "[JS] public Shelf M(Shelf shelf) => shelf;", "CodecRelease.Release<global::System.Collections.Generic.IReadOnlyList<global::System.Collections.Generic.Dictionary<string, global::Expo.ModulesCore.ArrayBuffer>>, ")]
  [InlineData("public readonly record struct Slot(JavaScriptValue Value);", "[JS] public int M(Slot? slot) => 0;", "__expoArg0 = arguments.Count <= 0 ? default : NullableCodec<global::Expo.TestModules.Slot, ")]
  [InlineData("", "[JS] public int M(Dictionary<string, ArrayBuffer>? value) => 0;", "NullableDictionaryCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("", "[JS] public IReadOnlyDictionary<string, JavaScriptValue>? M() => null;", "CodecRelease.Release<global::System.Collections.Generic.IReadOnlyDictionary<string, global::Expo.JSI.JavaScriptValue>?, NullableReadOnlyDictionaryCodec<global::Expo.JSI.JavaScriptValue, JavaScriptValueCodec>>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("public sealed record Holder(ArrayBuffer Buffer);", "[JS] public int M(Holder? holder) => 0;", "__expoArg0 = arguments.Count <= 0 ? default : NullableReferenceCodec<global::Expo.TestModules.Holder, HolderCodec_")]
  public void GeneratorCompilesLeafBearingCompositesAtBoundaryPositions(
      string declarations,
      string member,
      string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    // Errors and warnings: an annotation-erased type argument would warn with CS8631.
    AssertNoCompilerDiagnostics(result);
    Assert.Contains(expectedFragment, GeneratedText(result), StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorCompilesLeafBearingCompositesOnSharedObjectMembers()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
          [JS] public Entry(Dictionary<string, ArrayBuffer> seed) { }
          [JS] public void Store(IReadOnlyList<ArrayBuffer> data) { }
        }

        [ExpoModule(Classes = new[] { typeof(Entry) })]
        public sealed partial class EntryModule
        {
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    // The constructor factory and the prototype member each release their composite leaves.
    Assert.Contains("CodecRelease.ThrowIfFailed(", GeneratedText(result), StringComparison.Ordinal);
  }

  [Fact]
  public void GeneratorRecordCodecReleasesOnlyLeafFields()
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(
            "public sealed record Mixed(ArrayBuffer Buffer, string Label);",
            "[JS] public Mixed M(Mixed mixed) => mixed;"
        )
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result).Replace("\r\n", "\n", StringComparison.Ordinal);
    // Release reaches only the leaf field; the string field has nothing to release.
    var release = RecordCodecRelease(source, "Mixed");
    Assert.Contains(
        "CodecRelease.Release<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>(value.Buffer, ref __expoReleaseFailures);",
        release,
        StringComparison.Ordinal
    );
    Assert.Equal(1, CountOccurrences(release, "CodecRelease.Release<"));
    Assert.DoesNotContain("value.Label", release, StringComparison.Ordinal);
    // Decode and Encode call the ordinary codecs of both fields.
    Assert.Contains("buffer = ArrayBufferCodec.Decode(__expoFields.GetValue(0), runtime, context);", source, StringComparison.Ordinal);
    Assert.Contains("var label = StringCodec.DecodeArgument(__expoFields, 1, runtime, context);", source, StringComparison.Ordinal);
    Assert.Contains("FromValue(ArrayBufferCodec.Encode(value.Buffer, runtime, context))", source, StringComparison.Ordinal);
    Assert.Contains("StringCodec.EncodeResult(value.Label, runtime, context)", source, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("public sealed record Boxed(ArrayBuffer Buffer);", "Boxed", true)]
  [InlineData("public readonly record struct BoxedSlot(ArrayBuffer Buffer);", "BoxedSlot", false)]
  public void GeneratorRecordReleaseNullGuardsOnlyForClassRecords(
      string declaration,
      string recordName,
      bool expectsNullGuard)
  {
    var result = GeneratorTestHost.Run(
        ModuleSource(declaration, $"[JS] public {recordName} M({recordName} value) => value;")
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var source = GeneratedText(result).Replace("\r\n", "\n", StringComparison.Ordinal);
    // A class record can be null inside a list, so Release skips it and the list still releases
    // the other elements. A record struct cannot be null and gets no guard.
    var release = RecordCodecRelease(source, recordName);
    Assert.Equal(
        expectsNullGuard,
        release.StartsWith(
            $"public static void Release(global::Expo.TestModules.{recordName} value)\n    {{\n      if (value is null) return;\n",
            StringComparison.Ordinal
        )
    );
    Assert.Equal(expectsNullGuard, release.Contains("if (value is null) return;", StringComparison.Ordinal));
  }

  [Fact]
  public void GeneratorRecordCacheHitKeepsHoldsLeaves()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using System;
        using Expo.JSI;
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed record Boxed(ArrayBuffer Buffer);

        [ExpoSharedObject]
        public sealed partial class Entry : SharedObject
        {
          [JS] public Boxed Item { get; } = null!;
        }

        [ExpoModule("Rejects", Classes = new[] { typeof(Entry) })]
        public sealed partial class RejectsModule
        {
          [JS] public int First(Boxed value) => 0;
          [JS] public Boxed Second() => throw new NotImplementedException();
        }
        """
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var source = GeneratedText(result);
    var codecName = RecordCodecName("Boxed", "global::Expo.TestModules.Boxed");
    // The second use hits the record cache, which must rebuild the leaf-bearing descriptor.
    Assert.Contains(
        $"CodecRelease.Release<global::Expo.TestModules.Boxed, {codecName}>(__expoResult, ref __expoReleaseFailures);",
        HostFunctionBody(source, "Rejects_second_HostFunction"),
        StringComparison.Ordinal
    );
    Assert.Equal(1, CountOccurrences(source, $"private readonly struct {codecName}"));
  }

  [Theory]
  [InlineData("public sealed record Holder(JavaScriptValue Value);", "[JS] public int M(JavaScriptCallback<Holder> callback) => 0;", false)]
  [InlineData("public sealed record Holder(JavaScriptValue Value);", "[JS] public int M(JavaScriptCallback<Holder?> callback) => 0;", false)]
  [InlineData("", "[JS] public int M(JavaScriptCallback<IReadOnlyList<JavaScriptValue>> callback) => 0;", false)]
  [InlineData("", "[JS] public int M(JavaScriptCallback<ValueTuple<Dictionary<string, JavaScriptValue>>, int> callback) => 0;", false)]
  [InlineData("", "[JS] public int M(JavaScriptCallback<IReadOnlyList<JavaScriptValue>?> callback) => 0;", false)]
  [InlineData("", "[JS] public void Store(JavaScriptCallback<IReadOnlyList<JavaScriptValue>> callback) { }", true)]
  [InlineData("", "[JS] public int M(JavaScriptCallback<ArrayBuffer> callback) => 0;", false)]
  [InlineData("", "[JS] public int M(JavaScriptCallback<ValueTuple<ArrayBuffer>, int> callback) => 0;", false)]
  public void GeneratorAcceptsLeafBearingCallbackTypeArguments(
      string declarations,
      string member,
      bool onSharedObject)
  {
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(declarations, member)
    );

    // Every leaf-bearing codec implements IJavaScriptCodec<T>, so it is a valid callback type argument.
    AssertNoCompilerDiagnostics(result);
    Assert.Empty(GeneratorDiagnosticIds(result));
  }

  [Theory]
  [InlineData("[JS] public int M(JavaScriptCallback<JavaScriptValue> callback) => 0;")]
  [InlineData("[JS] public int M(JavaScriptCallback<ValueTuple<JavaScriptValue>, int> callback) => 0;")]
  public void GeneratorKeepsDirectJavaScriptValueCallbackTypeArguments(string member)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
  }

  [Theory]
  [InlineData(false, "ArrayBuffer", "global::Expo.ModulesCore.ArrayBuffer", "ArrayBufferCodec")]
  [InlineData(true, "ArrayBuffer", "global::Expo.ModulesCore.ArrayBuffer", "ArrayBufferCodec")]
  [InlineData(false, "JavaScriptValue", "global::Expo.JSI.JavaScriptValue", "JavaScriptValueCodec")]
  [InlineData(true, "JavaScriptValue", "global::Expo.JSI.JavaScriptValue", "JavaScriptValueCodec")]
  public void GeneratorAcceptsNestedLeafEventPayloads(
      bool onSharedObject,
      string leaf,
      string leafType,
      string leafCodec)
  {
    var member = $"[Event] public partial Func<IReadOnlyList<{leaf}>, Task> OnLeaves {{ get; }}";
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
    );

    AssertNoCompilerErrors(result);
    Assert.Empty(GeneratorDiagnosticIds(result));
    Assert.Contains(
        $"EmitAsync<JavaScriptArrayCodec<{leafType}, {leafCodec}>, global::System.Collections.Generic.IReadOnlyList<{leafType}>>",
        GeneratedText(result),
        StringComparison.Ordinal
    );
  }

  [Theory]
  [InlineData(false, "EXPOJSI019")]
  [InlineData(true, "EXPOJSI027")]
  public void GeneratorRejectsNestedNullableLeafEventPayloads(bool onSharedObject, string expectedId)
  {
    const string member = "[Event] public partial Func<IReadOnlyList<JavaScriptValue?>, Task> OnValues { get; }";
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
    );

    var diagnostic = Assert.Single(result.Diagnostics, item => item.Id == expectedId);
    Assert.Contains("nullable annotation", diagnostic.GetMessage(), StringComparison.Ordinal);
    Assert.Equal(new[] { expectedId }, GeneratorDiagnosticIds(result));
  }

  // The codec expression of ArrayBuffer?: the type argument is the de-annotated symbol, codec names are unqualified.
  private const string Nabc = "NullableReferenceCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>";

  // Generated glue releases an ArrayBuffer? local through the nullable codec, which skips null.
  private const string NabcRelease = "CodecRelease.Release<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">(";

  [Theory]
  [InlineData("[JS] public int M(ArrayBuffer? value) => 0;", "__expoArg0 = arguments.Count <= 0 ? default : " + Nabc + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public int M(ArrayBuffer? value = null) => 0;", "__expoArg0 = arguments.Count <= 0 || arguments.IsUndefined(0) ? null : " + Nabc + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public ArrayBuffer? M() => null;", NabcRelease + "__expoResult, ref __expoReleaseFailures);")]
  [InlineData("[JS] public ArrayBuffer? M(ArrayBuffer? value) => value;", "return global::Expo.JSI.JavaScriptResult.FromValue(" + Nabc + ".Encode(__expoResult, runtime, __expoRuntimeContext));")]
  [InlineData("[JS] public Task<int> M(ArrayBuffer? value) => Task.FromResult(0);", NabcRelease + "__expoArg0, ref __expoReleaseFailures);")]
  [InlineData("[JS] public Task<ArrayBuffer?> M() => Task.FromResult<ArrayBuffer?>(null);", "StrongBox<(global::Expo.ModulesCore.ArrayBuffer?, global::Expo.ModulesCore.DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext))")]
  public void GeneratorAcceptsNullableArrayBufferParametersAndReturns(string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(NabcRelease, text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("[JS] public ArrayBuffer? Buffer { get; set; }", "__expoValue = " + Nabc + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public ArrayBuffer? Buffer => null;", "return global::Expo.JSI.JavaScriptResult.FromValue(" + Nabc + ".Encode(__expoResult, runtime, __expoRuntimeContext));")]
  public void GeneratorAcceptsNullableArrayBufferProperties(string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(NabcRelease, text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("public sealed record Holder(ArrayBuffer? Buffer);", "[JS] public Holder M(Holder holder) => holder;", Nabc + ".DecodeArgument(__expoFields, 0, runtime, context);")]
  [InlineData("public sealed record Holder(ArrayBuffer? Buffer);", "[JS] public Holder M(Holder holder) => holder;", NabcRelease + "value.Buffer, ref __expoReleaseFailures);")]
  [InlineData("public readonly record struct Slot(ArrayBuffer? Buffer);", "[JS] public int M(Slot? slot) => 0;", "CodecRelease.Release<global::Expo.TestModules.Slot?, NullableCodec<global::Expo.TestModules.Slot, ")]
  [InlineData("", "[JS] public int M(IReadOnlyList<ArrayBuffer?> values) => 0;", "JavaScriptArrayCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">.DecodeToArray(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("", "[JS] public Dictionary<string, ArrayBuffer?> M() => new();", "CodecRelease.Release<global::System.Collections.Generic.Dictionary<string, global::Expo.ModulesCore.ArrayBuffer?>, JavaScriptDictionaryCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("", "[JS] public int M(IReadOnlyDictionary<string, ArrayBuffer?> values) => 0;", "JavaScriptDictionaryCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">.DecodeToDictionary(")]
  [InlineData("", "[JS] public int M(IReadOnlyList<ArrayBuffer?>? values) => 0;", "NullableReadOnlyListCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("public sealed record Shelf(IReadOnlyList<Dictionary<string, ArrayBuffer?>> Rows);", "[JS] public Shelf M(Shelf shelf) => shelf;", "JavaScriptDictionaryCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">>>(value.Rows, ref __expoReleaseFailures);")]
  [InlineData("public sealed record Holder(ArrayBuffer? Buffer);", "[JS] public int M(IReadOnlyList<Holder> holders) => 0;", "CodecRelease.Release<global::System.Collections.Generic.IReadOnlyList<global::Expo.TestModules.Holder>, JavaScriptArrayCodec<global::Expo.TestModules.Holder, HolderCodec_")]
  public void GeneratorAcceptsNullableArrayBufferInRecordsAndCollections(
      string declarations,
      string member,
      string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(Nabc, text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("[JS] public Entry(ArrayBuffer? seed) { }", "__expoArg0 = arguments.Length <= 0 ? default : " + Nabc + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public int Measure(ArrayBuffer? value) => 0;", "__expoArg0 = arguments.Count <= 0 ? default : " + Nabc + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public ArrayBuffer? Buffer { get; set; }", NabcRelease + "__expoResult, ref __expoReleaseFailures);")]
  public void GeneratorAcceptsNullableArrayBufferOnSharedObjectMembers(string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource(member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "CS8604" or "CS8625");
    var text = GeneratedText(result);
    Assert.Contains(NabcRelease, text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  // Uint8Array resolves to Uint8ArrayCodec, an ordinary codec that holds a leaf, so it composes like
  // ArrayBuffer through the existing descriptors. Codec names are unqualified.
  private const string U8 = "global::Expo.ModulesCore.Uint8Array";
  private const string U8Release = "CodecRelease.Release<" + U8 + ", Uint8ArrayCodec>(";
  private const string Nu8c = "NullableReferenceCodec<" + U8 + ", Uint8ArrayCodec>";
  private const string Nu8cRelease = "CodecRelease.Release<" + U8 + "?, " + Nu8c + ">(";

  [Theory]
  [InlineData("", "[JS] public int M(Uint8Array value) => 0;", "__expoArg0 = Uint8ArrayCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("", "[JS] public Task<int> M(Uint8Array value) => Task.FromResult(0);", "__expoArg0 = Uint8ArrayCodec.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);")]
  [InlineData("", "[JS] public Uint8Array M() => Uint8Array.Allocate(1);", U8Release + "__expoResult, ref __expoReleaseFailures);")]
  [InlineData("", "[JS] public Uint8Array M(Uint8Array value) => value;", "return global::Expo.JSI.JavaScriptResult.FromValue(Uint8ArrayCodec.Encode(__expoResult, runtime, __expoRuntimeContext));")]
  [InlineData("", "[JS] public Task<Uint8Array> M(Uint8Array value) => Task.FromResult(value);", "StrongBox<(" + U8 + ", global::Expo.ModulesCore.DotnetRuntimeContext, " + U8 + ")>((__expoResult, __expoRuntimeContext, __expoArg0))")]
  [InlineData("", "[JS] public Uint8Array Bytes { get; set; } = null!;", "__expoValue = Uint8ArrayCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("", "[JS] public Uint8Array Bytes { get; set; } = null!;", U8Release + "__expoResult, ref __expoReleaseFailures);")]
  [InlineData("", "[JS] public int M(IReadOnlyList<Uint8Array> values) => 0;", "JavaScriptArrayCodec<" + U8 + ", Uint8ArrayCodec>.DecodeToArray(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("", "[JS] public int M(Dictionary<string, Uint8Array> values) => 0;", "JavaScriptDictionaryCodec<" + U8 + ", Uint8ArrayCodec>.DecodeToDictionary(")]
  [InlineData("", "[JS] public IReadOnlyDictionary<string, Uint8Array> M() => new Dictionary<string, Uint8Array>();", "CodecRelease.Release<global::System.Collections.Generic.IReadOnlyDictionary<string, " + U8 + ">, JavaScriptDictionaryCodec<" + U8 + ", Uint8ArrayCodec>>(__expoResult, ref __expoReleaseFailures);")]
  [InlineData("public sealed record Holder(Uint8Array Bytes, string Label);", "[JS] public Holder M(Holder holder) => holder;", "bytes = Uint8ArrayCodec.Decode(__expoFields.GetValue(0), runtime, context);")]
  [InlineData("public sealed record Holder(Uint8Array Bytes, string Label);", "[JS] public Holder M(Holder holder) => holder;", U8Release + "value.Bytes, ref __expoReleaseFailures);")]
  [InlineData("public sealed record Holder(Uint8Array Bytes, string Label);", "[JS] public Holder M(Holder holder) => holder;", "FromValue(Uint8ArrayCodec.Encode(value.Bytes, runtime, context))")]
  public void GeneratorAcceptsUint8ArrayAtArrayBufferPositions(
      string declarations,
      string member,
      string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    // A view is a leaf, so the glue releases it like a direct ArrayBuffer.
    Assert.Contains("CodecRelease.ThrowIfFailed(", text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("", "[JS] public int M(Uint8Array? value) => 0;", "__expoArg0 = arguments.Count <= 0 ? default : " + Nu8c + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("", "[JS] public int M(Uint8Array? value = null) => 0;", "__expoArg0 = arguments.Count <= 0 || arguments.IsUndefined(0) ? null : " + Nu8c + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("", "[JS] public Uint8Array? M() => null;", Nu8cRelease + "__expoResult, ref __expoReleaseFailures);")]
  [InlineData("", "[JS] public Uint8Array? M(Uint8Array? value) => value;", "return global::Expo.JSI.JavaScriptResult.FromValue(" + Nu8c + ".Encode(__expoResult, runtime, __expoRuntimeContext));")]
  [InlineData("", "[JS] public Task<Uint8Array?> M() => Task.FromResult<Uint8Array?>(null);", "StrongBox<(" + U8 + "?, global::Expo.ModulesCore.DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext))")]
  [InlineData("", "[JS] public Uint8Array? Bytes { get; set; }", "__expoValue = " + Nu8c + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("", "[JS] public int M(IReadOnlyList<Uint8Array?> values) => 0;", "JavaScriptArrayCodec<" + U8 + "?, " + Nu8c + ">.DecodeToArray(arguments.GetValue(0), runtime, __expoRuntimeContext)")]
  [InlineData("public sealed record Holder(Uint8Array? Bytes);", "[JS] public Holder M(Holder holder) => holder;", Nu8c + ".DecodeArgument(__expoFields, 0, runtime, context);")]
  public void GeneratorAcceptsNullableUint8Array(
      string declarations,
      string member,
      string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(declarations, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(Nu8c, text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("[JS] public Entry(Uint8Array seed) { }", "__expoArg0 = Uint8ArrayCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public int Measure(Uint8Array value) => 0;", "__expoArg0 = Uint8ArrayCodec.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public Task<int> MeasureLater(Uint8Array value) => Task.FromResult(0);", "__expoArg0 = Uint8ArrayCodec.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);")]
  [InlineData("[JS] public Uint8Array? Bytes { get; set; }", Nu8cRelease + "__expoResult, ref __expoReleaseFailures);")]
  public void GeneratorAcceptsUint8ArrayOnSharedObjectMembers(string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource(member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "CS8604" or "CS8625");
    Assert.Contains(expectedFragment, GeneratedText(result), StringComparison.Ordinal);
  }

  // A callback type argument takes any IJavaScriptCodec<T>, so a Uint8Array works as a callback
  // argument or result.
  [Theory]
  [InlineData(false, "[JS] public int M(JavaScriptCallback<Uint8Array> callback) => 0;", "m", "JavaScriptCallbackCodec<" + U8 + ", Uint8ArrayCodec>.Decode(")]
  [InlineData(false, "[JS] public int M(JavaScriptCallback<ValueTuple<Uint8Array>, int> callback) => 0;", "m", "ValueTupleCodec<" + U8 + ", Uint8ArrayCodec>")]
  [InlineData(false, "[JS] public int M(JavaScriptCallback<Uint8Array?> callback) => 0;", "m", "JavaScriptCallbackCodec<" + U8 + "?, " + Nu8c + ">.Decode(")]
  [InlineData(false, "[JS] public int M(JavaScriptCallback<ValueTuple<Uint8Array?>, Uint8Array?> callback) => 0;", "m", "ValueTupleCodec<" + U8 + "?, " + Nu8c + ">, " + U8 + "?, " + Nu8c + ">")]
  [InlineData(true, "[JS] public void Store(JavaScriptCallback<Uint8Array> callback) { }", "store", "JavaScriptCallbackCodec<" + U8 + ", Uint8ArrayCodec>.Decode(")]
  public void GeneratorAcceptsUint8ArrayInCallbacks(
      bool onSharedObject,
      string member,
      string jsName,
      string expectedFragment)
  {
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.Contains($"\"{jsName}\"", text, StringComparison.Ordinal);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
  }

  // A Uint8Array payload, direct or nested, encodes through its codec on the owning runtime and stays
  // with the author.
  [Theory]
  [InlineData(false, "Uint8Array", "emitter.EmitAsync<Uint8ArrayCodec, " + U8 + ">(module, \"bytes\", onBytesValue)")]
  [InlineData(true, "Uint8Array", "GeneratedSharedObjectEvents.EmitAsync<Uint8ArrayCodec, " + U8 + ">(context, sharedObject, \"bytes\", onBytesValue)")]
  [InlineData(false, "Uint8Array?", "emitter.EmitAsync<" + Nu8c + ", " + U8 + "?>(module, \"bytes\", onBytesValue)")]
  [InlineData(false, "IReadOnlyList<Uint8Array>", "emitter.EmitAsync<JavaScriptArrayCodec<" + U8 + ", Uint8ArrayCodec>, global::System.Collections.Generic.IReadOnlyList<" + U8 + ">>(module, \"bytes\", onBytesValue)")]
  public void GeneratorAcceptsUint8ArrayEventPayloads(bool onSharedObject, string payload, string expectedFragment)
  {
    var member = $"[Event] public partial Func<{payload}, Task> OnBytes {{ get; }}";
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
    );

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "CS8604" or "CS8625");
    Assert.Contains(expectedFragment, GeneratedText(result), StringComparison.Ordinal);
  }

  // Codec expressions and type arguments of two-member unions: the first holds an ArrayBuffer leaf,
  // the second holds none. Codec names are unqualified.

  // The codec expressions of JavaScriptCallback<int>? and JavaScriptCallback<ValueTuple<string>, string>?:
  // the nullable callback codec with the same type arguments as the non-null codec.
  private const string Nc1 = "NullableJavaScriptCallbackCodec<int, NumberCodec<int>>";
  private const string Nc2 = "NullableJavaScriptCallbackCodec<global::System.ValueTuple<string>, ValueTupleCodec<string, StringCodec>, string, StringCodec>";
  private const string NullableCallbackDefaultPrefix =
      "var __expoArg0 = arguments.Count <= 0 || arguments.IsUndefined(0) ? null : ";

  [Theory]
  [InlineData("[JS] public int M(JavaScriptCallback<int>? callback) => 0;", "var __expoArg0 = arguments.Count <= 0 ? default : " + Nc1 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public string M(JavaScriptCallback<ValueTuple<string>, string>? callback) => \"\";", "var __expoArg0 = arguments.Count <= 0 ? default : " + Nc2 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public Task<int> M(JavaScriptCallback<int>? callback) => Task.FromResult(0);", "var __expoArg0 = arguments.Count <= 0 ? default : " + Nc1 + ".Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);")]
  [InlineData("[JS] public Task<string> M(JavaScriptCallback<ValueTuple<string>, string>? callback) => Task.FromResult(\"\");", "var __expoArg0 = arguments.Count <= 0 ? default : " + Nc2 + ".Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);")]
  [InlineData("[JS] public int M(JavaScriptCallback<int>? callback = null) => 0;", NullableCallbackDefaultPrefix + Nc1 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public string M(JavaScriptCallback<ValueTuple<string>, string>? callback = null) => \"\";", NullableCallbackDefaultPrefix + Nc2 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public Task<int> M(JavaScriptCallback<int>? callback = null) => Task.FromResult(0);", "? null : " + Nc1 + ".Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext)")]
  [InlineData("[JS] public int M(JavaScriptCallback<ArrayBuffer>? callback) => 0;", "var __expoArg0 = arguments.Count <= 0 ? default : NullableJavaScriptCallbackCodec<global::Expo.ModulesCore.ArrayBuffer, ArrayBufferCodec>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  [InlineData("[JS] public int M(JavaScriptCallback<ValueTuple<JavaScriptValue>, int>? callback) => 0;", "var __expoArg0 = arguments.Count <= 0 ? default : NullableJavaScriptCallbackCodec<global::System.ValueTuple<global::Expo.JSI.JavaScriptValue>, ValueTupleCodec<global::Expo.JSI.JavaScriptValue, JavaScriptValueCodec>, int, NumberCodec<int>>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);")]
  public void GeneratorAcceptsNullableCallbackParameters(string member, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(ModuleSource(string.Empty, member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerDiagnostics(result);
    var text = GeneratedText(result);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
    AssertNullableCallbackCodecsOnly(text);
  }

  [Theory]
  [InlineData("[JS] public Entry(JavaScriptCallback<int>? callback) { }", "var __expoArg0 = arguments.Length <= 0 ? default : " + Nc1 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);", "ConstructSharedObject_")]
  [InlineData("[JS] public Entry(JavaScriptCallback<ValueTuple<string>, string>? callback = null) { }", "arguments.Length <= 0 || arguments.GetValue(0).Kind == global::Expo.JSI.JavaScriptValueKind.Undefined ? null : " + Nc2 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)", "ConstructSharedObject_")]
  [InlineData("[JS] public int Run(JavaScriptCallback<int>? callback) => 0;", "var __expoArg0 = arguments.Count <= 0 ? default : " + Nc1 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);", null)]
  [InlineData("[JS] public Task<string> RunAsync(JavaScriptCallback<ValueTuple<string>, string>? callback) => Task.FromResult(\"\");", "var __expoArg0 = arguments.Count <= 0 ? default : " + Nc2 + ".Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);", null)]
  [InlineData("[JS] public int Run(JavaScriptCallback<int>? callback = null) => 0;", "arguments.Count <= 0 || arguments.IsUndefined(0) ? null : " + Nc1 + ".Decode(arguments.GetValue(0), runtime, __expoRuntimeContext)", null)]
  public void GeneratorAcceptsNullableCallbackParametersOnSharedObjects(
      string member,
      string expectedFragment,
      string? extraFragment)
  {
    var result = GeneratorTestHost.Run(SharedObjectMemberSource(member));

    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "CS8604" or "CS8625");
    var text = GeneratedText(result);
    Assert.Contains(expectedFragment, text, StringComparison.Ordinal);
    if (extraFragment is not null)
    {
      Assert.Contains(extraFragment, text, StringComparison.Ordinal);
    }

    AssertNullableCallbackCodecsOnly(text);
  }

  // The spec: an annotated callback is accepted as a parameter only. The callback is
  // context-retained, so the glue neither releases nor disposes it at the end of the invocation,
  // and every callback codec in the text is the nullable one (a bare search for
  // JavaScriptCallbackCodec would match inside the nullable name).
  private static void AssertNullableCallbackCodecsOnly(string text)
  {
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
    Assert.DoesNotContain("__expoArg0.Dispose", text, StringComparison.Ordinal);
    Assert.Equal(
        CountOccurrences(text, "JavaScriptCallbackCodec<"),
        CountOccurrences(text, "NullableJavaScriptCallbackCodec<"));
  }

  // Characterization: an annotation on a callback outside a parameter changes nothing. The run
  // without the annotation is the oracle for the expected diagnostics.
  [Theory]
  [InlineData("", "[JS] public JavaScriptCallback<int>$N M() => throw new NotImplementedException();", false, "EXPOJSI002", "\"m\"")]
  [InlineData("", "[JS] public Task<JavaScriptCallback<int>$N> M() => throw new NotImplementedException();", false, "EXPOJSI002", "\"m\"")]
  [InlineData("", "[JS] public JavaScriptCallback<int>$N Callback { get; } = null!;", false, "EXPOJSI015", "\"callback\"")]
  [InlineData("public sealed record Holder(JavaScriptCallback<int>$N Field);", "[JS] public int M(Holder holder) => 0;", false, "EXPOJSI007,EXPOJSI001", "\"m\"")]
  [InlineData("", "[JS] public int M(IReadOnlyList<JavaScriptCallback<int>$N> value) => 0;", false, "EXPOJSI001", "\"m\"")]
  [InlineData("", "[JS] public int M(Dictionary<string, JavaScriptCallback<int>$N> value) => 0;", false, "EXPOJSI001", "\"m\"")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<JavaScriptCallback<int>$N> value) => 0;", false, "EXPOJSI008", "\"m\"")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<ValueTuple<JavaScriptCallback<int>$N>, int> value) => 0;", false, "EXPOJSI008", "\"m\"")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<decimal>$N callback) => 0;", false, "EXPOJSI008", "\"m\"")]
  [InlineData("", "[Event] public partial Func<JavaScriptCallback<int>$N, Task> OnCallback { get; }", false, "EXPOJSI019", "\"callback\"")]
  [InlineData("", "[Event] public partial Func<JavaScriptCallback<int>$N, Task> OnCallback { get; }", true, "EXPOJSI027", "\"callback\"")]
  [InlineData("", "[JS] public JavaScriptCallback<int>$N Make() => throw new NotImplementedException();", true, "EXPOJSI023", "\"make\"")]
  [InlineData("", "[JS] public JavaScriptCallback<int>$N Callback { get; } = null!;", true, "EXPOJSI023", "\"callback\"")]
  [InlineData("", "[JS] public void Run(JavaScriptCallback<decimal>$N callback) { }", true, "EXPOJSI023", "\"run\"")]
  [InlineData("", "[JS] public Entry(JavaScriptCallback<decimal>$N callback) { }", true, "EXPOJSI023", "ConstructSharedObject_")]
  public void GeneratorKeepsCallbackDiagnosticsForNullableCallbacks(
      string declarations,
      string member,
      bool onSharedObject,
      string expectedIds,
      string absentFragment)
  {
    foreach (var annotation in new[] { string.Empty, "?" })
    {
      var runDeclarations = declarations.Replace("$N", annotation, StringComparison.Ordinal);
      var runMember = member.Replace("$N", annotation, StringComparison.Ordinal);
      var result = GeneratorTestHost.Run(
          onSharedObject
              ? SharedObjectMemberSource(runMember, runDeclarations)
              : ModuleSource(runDeclarations, runMember)
      );

      AssertNoCompilerErrors(result);
      Assert.Equal(expectedIds.Split(','), GeneratorDiagnosticIds(result));
      var text = GeneratedText(result);
      Assert.DoesNotContain(absentFragment, text, StringComparison.Ordinal);
      Assert.DoesNotContain("NullableJavaScriptCallbackCodec", text, StringComparison.Ordinal);
    }
  }

  // The nullable shared-object codec text with the class name left as $T. A test replaces $C with
  // this text first and $T with Entry or Handle second.
  private const string NullableSharedObjectText = "NullableReferenceCodec<global::Expo.TestModules.$T, SharedObjectCodec<global::Expo.TestModules.$T>>";
  private const string NullableSharedObjectArgDecode = "var __expoArg0 = arguments.Count <= 0 ? default : $C.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);";
  private const string NullableSharedObjectArgDecodeLength = "var __expoArg0 = arguments.Length <= 0 ? default : $C.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);";
  private const string NullableSharedObjectArgDecodeAsync = "var __expoArg0 = arguments.Count <= 0 ? default : $C.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);";
  private const string NullableSharedObjectEncodeAsyncContext = "var __expoRuntimeContext = GeneratedFunction.CurrentRuntimeContext;";
  private const string NullableSharedObjectEncodeAsyncResult = "return $C.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2);";
  private const string NullableSharedObjectPropertySetter = "var __expoValue = $C.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);";
  private const string NullableSharedObjectOptionalArgDecodeCount = "var __expoArg0 = arguments.Count <= 0 || arguments.IsUndefined(0) ? null : $C.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);";
  private const string NullableSharedObjectOptionalArgDecodeLength = "var __expoArg0 = arguments.Length <= 0 || arguments.GetValue(0).Kind == global::Expo.JSI.JavaScriptValueKind.Undefined ? null : $C.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);";

  [Theory]
  [InlineData("[JS] public int M($T? value) => 0;", new[] { NullableSharedObjectArgDecode })]
  [InlineData("[JS] public int M($T? value = null) => 0;", new[] { NullableSharedObjectOptionalArgDecodeCount })]
  [InlineData("[JS] public $T? M($T? value) => value;", new[] { NullableSharedObjectArgDecode, "return global::Expo.JSI.JavaScriptResult.FromValue($C.Encode(module.M(__expoArg0), runtime, __expoRuntimeContext));" })]
  [InlineData("[JS] public Task<$T?> M($T? value) => Task.FromResult(value);", new[] { NullableSharedObjectArgDecodeAsync, NullableSharedObjectEncodeAsyncContext, NullableSharedObjectEncodeAsyncResult })]
  [InlineData("[JS] public $T? Value { get; set; }", new[] { "return global::Expo.JSI.JavaScriptResult.FromValue($C.Encode(module.Value, runtime, __expoRuntimeContext));", NullableSharedObjectPropertySetter })]
  [InlineData("[JS] public $T? Current => null;", new[] { "return global::Expo.JSI.JavaScriptResult.FromValue($C.Encode(module.Current, runtime, __expoRuntimeContext));" })]
  public void GeneratorAcceptsNullableConcreteSharedObjects(string member, string[] fragments)
  {
    foreach (var type in new[] { "Entry", "Handle" })
    {
      var result = GeneratorTestHost.Run(NullableConcreteSharedObjectSource(ExpandNullableSharedObjectText(member, type)));

      AssertNullableSharedObjectGlue(result, $"global::Expo.TestModules.{type}");
      var text = GeneratedText(result);
      foreach (var fragment in fragments)
      {
        Assert.Contains(ExpandNullableSharedObjectText(fragment, type), text, StringComparison.Ordinal);
      }
    }
  }

  [Theory]
  [InlineData("[JS] public Entry($T? source) { }", new[] { NullableSharedObjectArgDecodeLength, "ConstructSharedObject_" })]
  [InlineData("[JS] public Entry($T? source = null) { }", new[] { NullableSharedObjectOptionalArgDecodeLength })]
  [InlineData("[JS] public int Take($T? value) => 0;", new[] { NullableSharedObjectArgDecode })]
  [InlineData("[JS] public $T? Give() => null;", new[] { "return global::Expo.JSI.JavaScriptResult.FromValue($C.Encode(module.Give(), runtime, __expoRuntimeContext));" })]
  [InlineData("[JS] public Task<$T?> GiveAsync() => Task.FromResult<$T?>(null);", new[] { NullableSharedObjectEncodeAsyncContext, NullableSharedObjectEncodeAsyncResult })]
  [InlineData("[JS] public $T? Related { get; set; }", new[] { "return global::Expo.JSI.JavaScriptResult.FromValue($C.Encode(module.Related, runtime, __expoRuntimeContext));", NullableSharedObjectPropertySetter })]
  public void GeneratorAcceptsNullableConcreteSharedObjectsOnSharedObjects(string member, string[] fragments)
  {
    foreach (var type in new[] { "Entry", "Handle" })
    {
      var result = GeneratorTestHost.Run(NullableConcreteSharedObjectSource(string.Empty, ExpandNullableSharedObjectText(member, type)));

      AssertNullableSharedObjectGlue(result, $"global::Expo.TestModules.{type}");
      var text = GeneratedText(result);
      foreach (var fragment in fragments)
      {
        Assert.Contains(ExpandNullableSharedObjectText(fragment, type), text, StringComparison.Ordinal);
      }
    }
  }

  private static string ExpandNullableSharedObjectText(string text, string type) =>
      text.Replace("$C", NullableSharedObjectText, StringComparison.Ordinal).Replace("$T", type, StringComparison.Ordinal);

  // A concrete shared object composes in every position, with and without the annotation.
  [Theory]
  [InlineData("", "[JS] public int M(IReadOnlyList<Entry$N> values) => 0;", "")]
  [InlineData("", "[JS] public IReadOnlyList<Handle$N> M() => null!;", "")]
  [InlineData("", "[JS] public int M(Dictionary<string, Handle$N> values) => 0;", "")]
  [InlineData("public sealed record Holder(Entry$N Field);", "[JS] public int M(Holder holder) => 0;", "")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<Entry$N> callback) => 0;", "")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<ValueTuple<Handle$N>, int> callback) => 0;", "")]
  [InlineData("", "", "[JS] public int Take(IReadOnlyList<Handle$N> values) => 0;")]
  public void GeneratorAcceptsConcreteSharedObjectsInComposedTypes(
      string declarations,
      string moduleMembers,
      string entryMembers)
  {
    foreach (var annotation in new[] { string.Empty, "?" })
    {
      var result = GeneratorTestHost.Run(
          NullableConcreteSharedObjectSource(
              moduleMembers.Replace("$N", annotation, StringComparison.Ordinal),
              entryMembers.Replace("$N", annotation, StringComparison.Ordinal),
              declarations.Replace("$N", annotation, StringComparison.Ordinal)
          )
      );

      AssertNoCompilerErrors(result);
      Assert.Empty(GeneratorDiagnosticIds(result));
    }
  }

  // Characterization: the polymorphic bases keep their diagnostics, with and
  // without the annotation. The run without the annotation is the oracle for the expected diagnostic.
  [Theory]
  [InlineData("", "[JS] public int M(SharedObject$N value) => 0;", "", "EXPOJSI023", "M", "which is the polymorphic SharedObject base", "\"m\"")]
  [InlineData("", "[JS] public SharedRef<Resource>$N M() => null!;", "", "EXPOJSI023", "M", "which is the SharedRef<T> managed carrier base", "\"m\"")]
  [InlineData("", "", "[JS] public Entry(SharedRef<Resource>$N source) { }", "EXPOJSI023", "Entry", "which is the SharedRef<T> managed carrier base", "ConstructSharedObject_")]
  public void GeneratorKeepsSharedObjectDiagnosticsForNullableBasesAndNestedShapes(
      string declarations,
      string moduleMembers,
      string entryMembers,
      string expectedId,
      string memberName,
      string expectedReason,
      string absentFragment)
  {
    foreach (var annotation in new[] { string.Empty, "?" })
    {
      var result = GeneratorTestHost.Run(
          NullableConcreteSharedObjectSource(
              moduleMembers.Replace("$N", annotation, StringComparison.Ordinal),
              entryMembers.Replace("$N", annotation, StringComparison.Ordinal),
              declarations.Replace("$N", annotation, StringComparison.Ordinal)
          )
      );

      AssertNoCompilerErrors(result);
      Assert.Equal(new[] { expectedId }, GeneratorDiagnosticIds(result));
      var diagnostic = Assert.Single(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
      Assert.Contains($"'{memberName}'", diagnostic.GetMessage(), StringComparison.Ordinal);
      Assert.Contains(expectedReason, diagnostic.GetMessage(), StringComparison.Ordinal);
      var text = GeneratedText(result);
      Assert.DoesNotContain(absentFragment, text, StringComparison.Ordinal);
      Assert.DoesNotContain("NullableReferenceCodec<global::Expo.TestModules.", text, StringComparison.Ordinal);
    }
  }

  [Theory]
  [InlineData("[JS] public int M(PathBase path) => 0;", "", new[] { "var __expoArg0 = $B.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);" })]
  [InlineData("[JS] public string M(string name, PathBase path) => name;", "", new[] { "var __expoArg1 = $B.Decode(arguments.GetValue(1), runtime, __expoRuntimeContext);" })]
  [InlineData("[JS] public Task<int> M(PathBase path) => Task.FromResult(0);", "", new[] { "var __expoArg0 = $B.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);" })]
  [InlineData("", "[JS] public DirEntry(string name, PathBase parent) { }", new[] { "var __expoArg1 = $B.Decode(arguments.GetValue(1), runtime, __expoRuntimeContext);", "ConstructSharedObject_" })]
  [InlineData("", "[JS] public int Compare(PathBase other) => 0;", new[] { "var module = SharedObjectCodec<global::Expo.TestModules.DirEntry>.Decode(thisValue, runtime, __expoRuntimeContext);", "var __expoArg0 = $B.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);" })]
  [InlineData("", "[JS] public Task<int> CompareLater(PathBase other) => Task.FromResult(0);", new[] { "var module = SharedObjectCodec<global::Expo.TestModules.DirEntry>.Decode(thisValue, jsRuntime, __expoRuntimeContext);", "var __expoArg0 = $B.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);" })]
  public void GeneratorAcceptsSharedObjectBaseParameters(string moduleMembers, string dirMembers, string[] fragments)
  {
    var result = GeneratorTestHost.Run(SharedObjectBaseSource(moduleMembers, dirMembers));

    AssertSharedObjectBaseGlue(result, "global::Expo.TestModules.PathBase");
    var text = GeneratedText(result);
    foreach (var fragment in fragments)
    {
      Assert.Contains(fragment.Replace("$B", "SharedObjectBaseCodec<global::Expo.TestModules.PathBase>", StringComparison.Ordinal), text, StringComparison.Ordinal);
    }
  }

  // An abstract base of a SharedRef<T> subclass is still an authored abstract base: the SharedRef<T>
  // rule applies to the generic carrier itself, not to its derived classes.
  [Fact]
  public void GeneratorAcceptsAbstractBaseOfSharedRefSubclasses()
  {
    var result = GeneratorTestHost.Run(
        """
        #nullable enable
        using Expo.ModulesCore;

        namespace Expo.TestModules;

        public sealed class Resource {}

        public abstract class HandleBase : SharedRef<Resource>
        {
          protected HandleBase(Resource resource) : base(resource) { }
        }

        [ExpoSharedObject("Handle")]
        public sealed partial class Handle : HandleBase
        {
          public Handle(Resource resource) : base(resource) { }
        }

        [ExpoModule("Handles", Classes = new[] { typeof(Handle) })]
        public sealed partial class HandlesModule
        {
          [JS] public int M(HandleBase handle) => 0;
        }
        """
    );

    AssertSharedObjectBaseGlue(result, "global::Expo.TestModules.HandleBase");
    Assert.Contains(
        "var __expoArg0 = SharedObjectBaseCodec<global::Expo.TestModules.HandleBase>.Decode(arguments.GetValue(0), runtime, __expoRuntimeContext);",
        GeneratedText(result),
        StringComparison.Ordinal
    );
  }

  // An abstract base is accepted only as a parameter. The run without the annotation is the oracle;
  // the run with it stops at the nullable reason first, except where a later rule already applies.
  [Theory]
  [InlineData("", "[JS] public PathBase$N M() => null!;", "", "EXPOJSI023", "M", AbstractBaseParameterOnlyReason, AbstractBaseParameterOnlyReason, "\"m\"")]
  [InlineData("", "[JS] public Task<PathBase$N> M() => null!;", "", "EXPOJSI023", "M", AbstractBaseParameterOnlyReason, AbstractBaseParameterOnlyReason, "\"m\"")]
  [InlineData("", "[JS] public PathBase$N Stored { get; set; } = null!;", "", "EXPOJSI023", "Stored", AbstractBaseParameterOnlyReason, AbstractBaseParameterOnlyReason, "\"stored\"")]
  [InlineData("", "", "[JS] public PathBase$N Give() => null!;", "EXPOJSI023", "Give", AbstractBaseParameterOnlyReason, AbstractBaseParameterOnlyReason, "\"give\"")]
  [InlineData("", "", "[JS] public PathBase$N Link { get; set; } = null!;", "EXPOJSI023", "Link", AbstractBaseParameterOnlyReason, AbstractBaseParameterOnlyReason, "\"link\"")]
  [InlineData("", "[JS] public int M(IReadOnlyList<PathBase$N> paths) => 0;", "", "EXPOJSI023", "M", "inside a composed codec", "inside a composed codec", "\"m\"")]
  [InlineData("", "[JS] public int M(Dictionary<string, PathBase$N> paths) => 0;", "", "EXPOJSI023", "M", "inside a composed codec", "inside a composed codec", "\"m\"")]
  [InlineData("public sealed record Holder(PathBase$N Field);", "[JS] public int M(Holder holder) => 0;", "", "EXPOJSI023", "M", "inside a composed codec", "inside a composed codec", "\"m\"")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<PathBase$N> callback) => 0;", "", "EXPOJSI023", "M", "inside a composed codec", "inside a composed codec", "\"m\"")]
  [InlineData("", "[JS] public int M(JavaScriptCallback<ValueTuple<PathBase$N>, int> callback) => 0;", "", "EXPOJSI023", "M", "inside a composed codec", "inside a composed codec", "\"m\"")]
  [InlineData("", "[Event] public partial Func<PathBase$N, Task> OnPath { get; }", "", "EXPOJSI019", "OnPath", "no encode-capable codec is available", "no encode-capable codec is available", "\"path\"")]
  [InlineData("", "", "[Event] public partial Func<PathBase$N, Task> OnPath { get; }", "EXPOJSI027", "OnPath", "no encode-capable codec is available", "no encode-capable codec is available", "\"path\"")]
  [InlineData("public abstract class GenericBase<T> : SharedObject { }", "[JS] public int M(GenericBase<int>$N path) => 0;", "", "EXPOJSI023", "M", AbstractBaseShapeReason, AbstractBaseNullableReason, "\"m\"")]
  [InlineData("public static class Outer { public abstract class NestedBase : SharedObject { } }", "[JS] public int M(Outer.NestedBase$N path) => 0;", "", "EXPOJSI023", "M", AbstractBaseShapeReason, AbstractBaseNullableReason, "\"m\"")]
  [InlineData("", "[JS] public int M(SharedObject$N value) => 0;", "", "EXPOJSI023", "M", "which is the polymorphic SharedObject base", "which is the polymorphic SharedObject base", "\"m\"")]
  [InlineData("", "[JS] public int M(SharedRef<string>$N value) => 0;", "", "EXPOJSI023", "M", "which is the SharedRef<T> managed carrier base", "which is the SharedRef<T> managed carrier base", "\"m\"")]
  public void GeneratorKeepsSharedObjectDiagnosticsForBasesOutsideParameters(
      string declarations,
      string moduleMembers,
      string dirMembers,
      string expectedId,
      string memberName,
      string reason,
      string annotatedReason,
      string absentFragment)
  {
    foreach (var annotation in new[] { string.Empty, "?" })
    {
      var result = GeneratorTestHost.Run(
          SharedObjectBaseSource(
              moduleMembers.Replace("$N", annotation, StringComparison.Ordinal),
              dirMembers.Replace("$N", annotation, StringComparison.Ordinal),
              declarations.Replace("$N", annotation, StringComparison.Ordinal)
          )
      );

      AssertNoCompilerErrors(result);
      Assert.Equal(new[] { expectedId }, GeneratorDiagnosticIds(result));
      var diagnostic = Assert.Single(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
      Assert.Contains($"'{memberName}'", diagnostic.GetMessage(), StringComparison.Ordinal);
      Assert.Contains(annotation.Length == 0 ? reason : annotatedReason, diagnostic.GetMessage(), StringComparison.Ordinal);
      Assert.DoesNotContain(result.Diagnostics, item => item.Id is "EXPOJSI001" or "EXPOJSI002" or "EXPOJSI015");
      var text = GeneratedText(result);
      Assert.DoesNotContain(absentFragment, text, StringComparison.Ordinal);
      Assert.DoesNotContain("SharedObjectBaseCodec", text, StringComparison.Ordinal);
    }
  }

  // The nullable form of an abstract base at a parameter. Its non-null form is accepted, so this
  // theory cannot share the $N token of the theory above.
  [Theory]
  [InlineData("[JS] public int M(PathBase? path) => 0;", "", "M", "\"m\"")]
  [InlineData("[JS] public Task<int> M(PathBase? path) => Task.FromResult(0);", "", "M", "\"m\"")]
  [InlineData("", "[JS] public DirEntry(PathBase? parent) { }", "DirEntry", "ConstructSharedObject_")]
  [InlineData("", "[JS] public int Compare(PathBase? other) => 0;", "Compare", "\"compare\"")]
  public void GeneratorRejectsNullableSharedObjectBaseParameters(string moduleMembers, string dirMembers, string memberName, string absentFragment)
  {
    var result = GeneratorTestHost.Run(SharedObjectBaseSource(moduleMembers, dirMembers));

    AssertNoCompilerErrors(result);
    Assert.Equal(new[] { "EXPOJSI023" }, GeneratorDiagnosticIds(result));
    var diagnostic = Assert.Single(result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>());
    Assert.Contains($"'{memberName}'", diagnostic.GetMessage(), StringComparison.Ordinal);
    Assert.Contains(AbstractBaseNullableReason, diagnostic.GetMessage(), StringComparison.Ordinal);
    var text = GeneratedText(result);
    Assert.DoesNotContain(absentFragment, text, StringComparison.Ordinal);
    Assert.DoesNotContain("SharedObjectBaseCodec", text, StringComparison.Ordinal);
    Assert.DoesNotContain("NullableReferenceCodec<global::Expo.TestModules.", text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(false, "Func<ArrayBuffer?, Task> OnBuffer", "onBufferValue => emitter.EmitAsync(module, \"buffer\", onBufferValue)")]
  [InlineData(true, "Func<ArrayBuffer?, Task> OnBuffer", "onBufferValue => global::Expo.ModulesCore.GeneratedSharedObjectEvents.EmitAsync(context, sharedObject, \"buffer\", onBufferValue)")]
  [InlineData(false, "Func<IReadOnlyList<ArrayBuffer?>, Task> OnBuffers", "emitter.EmitAsync<JavaScriptArrayCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">, global::System.Collections.Generic.IReadOnlyList<global::Expo.ModulesCore.ArrayBuffer?>>(module, \"buffers\", onBuffersValue)")]
  [InlineData(true, "Func<IReadOnlyList<ArrayBuffer?>, Task> OnBuffers", "GeneratedSharedObjectEvents.EmitAsync<JavaScriptArrayCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">, global::System.Collections.Generic.IReadOnlyList<global::Expo.ModulesCore.ArrayBuffer?>>(context, sharedObject, \"buffers\", onBuffersValue)")]
  public void GeneratorAcceptsNullableArrayBufferEventPayloads(bool onSharedObject, string property, string expectedFragment)
  {
    var member = $"[Event] public partial {property} {{ get; }}";
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
    );

    // A direct payload binds to the nullable emitter overload; a nested one encodes through its codec.
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "CS8604" or "CS8625");
    Assert.Contains(expectedFragment, GeneratedText(result), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("[JS] public int M(JavaScriptCallback<ArrayBuffer?> callback) => 0;", false, "JavaScriptCallbackCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">.Decode(")]
  [InlineData("[JS] public int M(JavaScriptCallback<ValueTuple<ArrayBuffer?>, int> callback) => 0;", false, "ValueTupleCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">")]
  [InlineData("[JS] public void Run(JavaScriptCallback<ArrayBuffer?> callback) { }", true, "JavaScriptCallbackCodec<global::Expo.ModulesCore.ArrayBuffer?, " + Nabc + ">.Decode(")]
  public void GeneratorAcceptsNullableArrayBufferCallbackTypeArguments(string member, bool onSharedObject, string expectedFragment)
  {
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(member) : ModuleSource(string.Empty, member)
    );

    // The nullable codec is an ordinary IJavaScriptCodec<T>, so it follows the ArrayBuffer callback rule.
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.Contains(expectedFragment, GeneratedText(result), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("", "[JS] public int TakeValue(JavaScriptValue? value) => 0;", "[JS] public int TakeBuffer(ArrayBuffer? value) => 0;", false, "EXPOJSI001", "takeBuffer")]
  [InlineData("", "[JS] public JavaScriptValue? GiveValue() => null;", "[JS] public ArrayBuffer? GiveBuffer() => null;", false, "EXPOJSI002", "giveBuffer")]
  [InlineData("", "[JS] public JavaScriptValue? ValueProperty { get; set; }", "[JS] public ArrayBuffer? BufferProperty { get; set; }", false, "EXPOJSI015", "bufferProperty")]
  [InlineData("public sealed record ValueHolder(JavaScriptValue? Value); public sealed record BufferHolder(ArrayBuffer? Buffer);", "[JS] public int TakeValueHolder(ValueHolder holder) => 0;", "[JS] public int TakeBufferHolder(BufferHolder holder) => 0;", false, "EXPOJSI007,EXPOJSI001", "takeBufferHolder")]
  [InlineData("", "[Event] public partial Func<JavaScriptValue?, Task> OnValue { get; }", "[Event] public partial Func<ArrayBuffer?, Task> OnBuffer { get; }", false, "EXPOJSI019", "buffer")]
  [InlineData("", "[Event] public partial Func<IReadOnlyList<JavaScriptValue?>, Task> OnValues { get; }", "[Event] public partial Func<IReadOnlyList<ArrayBuffer?>, Task> OnBuffers { get; }", false, "EXPOJSI019", "buffers")]
  [InlineData("", "[JS] public int TakeValue(JavaScriptValue? value) => 0;", "[JS] public int TakeBuffer(ArrayBuffer? value) => 0;", true, "EXPOJSI023", "takeBuffer")]
  [InlineData("", "[Event] public partial Func<JavaScriptValue?, Task> OnValue { get; }", "[Event] public partial Func<ArrayBuffer?, Task> OnBuffer { get; }", true, "EXPOJSI027", "buffer")]
  public void GeneratorKeepsJavaScriptValueExclusionNextToNullableArrayBuffer(
      string declarations,
      string valueMember,
      string bufferMember,
      bool onSharedObject,
      string expectedIds,
      string acceptedJsName)
  {
    var members = valueMember + "\n" + bufferMember;
    var result = GeneratorTestHost.Run(
        onSharedObject ? SharedObjectMemberSource(members) : ModuleSource(declarations, members)
    );

    Assert.Equal(expectedIds.Split(','), GeneratorDiagnosticIds(result));
    Assert.DoesNotContain(
        result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>(),
        item => item.GetMessage().Contains("global::Expo.ModulesCore.ArrayBuffer", StringComparison.Ordinal)
    );
    Assert.Contains($"\"{acceptedJsName}\"", GeneratedText(result), StringComparison.Ordinal);
    AssertNoCompilerErrors(result);
  }

  private static string SharedObjectMemberSource(string member, string declarations = "") =>
      $$"""
      #nullable enable
      using System;
      using System.Collections.Generic;
      using System.Threading.Tasks;
      using Expo.JSI;
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      {{declarations}}

      [ExpoSharedObject]
      public sealed partial class Entry : SharedObject
      {
        {{member}}
      }

      [ExpoModule(Classes = new[] { typeof(Entry) })]
      public sealed partial class EntryModule
      {
      }
      """;

  // Entry derives from SharedObject and Handle from SharedRef<Resource>; one module owns both, so
  // neither reports EXPOJSI024. Neither class has a [JS] constructor unless entryMembers adds one.
  private static string NullableConcreteSharedObjectSource(string moduleMembers, string entryMembers = "", string declarations = "") =>
      $$"""
      #nullable enable
      using System;
      using System.Collections.Generic;
      using System.Threading.Tasks;
      using Expo.JSI;
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      {{declarations}}

      public sealed class Resource
      {
      }

      [ExpoSharedObject("Entry")]
      public sealed partial class Entry : SharedObject
      {
        {{entryMembers}}
      }

      [ExpoSharedObject("Handle")]
      public sealed partial class Handle : SharedRef<Resource>
      {
        public Handle(Resource resource) : base(resource) { }
      }

      [ExpoModule("Shared", Classes = new[] { typeof(Entry), typeof(Handle) })]
      public sealed partial class SharedModule : Module
      {
        public SharedModule(DotnetRuntimeContext context) : base(context) {}

        {{moduleMembers}}
      }
      """;

  // The generated glue of a nullable concrete shared object compiles clean and uses the nullable
  // codec for every argument decode and encode. A shared object is registry-owned, so the glue emits
  // no release. The nullable type resolves to NullableReferenceCodec over the exact codec, so the
  // exact codec is never called directly for a nullable argument or result.
  private static void AssertNullableSharedObjectGlue(GeneratorRunResult result, string typeName)
  {
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    Assert.DoesNotContain(result.Diagnostics, item => item.Id is "CS8604" or "CS8625" or "CS8634");
    var text = GeneratedText(result);
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
    Assert.DoesNotContain($"Codec<{typeName}?>", text, StringComparison.Ordinal);
    var escapedTypeName = Regex.Escape(typeName);
    Assert.Contains($"NullableReferenceCodec<{typeName}, SharedObjectCodec<{typeName}>>", text, StringComparison.Ordinal);
    Assert.DoesNotMatch($@"\bSharedObjectCodec<{escapedTypeName}>\.Decode\(arguments", text);
    Assert.DoesNotMatch($@"\bSharedObjectCodec<{escapedTypeName}>\.Encode\(", text);
  }

  // PathBase is an authored abstract base with no attribute. FileEntry and DirEntry are its
  // generated sealed subclasses, and one module owns both, so neither reports EXPOJSI024.
  // Neither class has a [JS] constructor unless dirMembers adds one.
  private static string SharedObjectBaseSource(string moduleMembers, string dirMembers = "", string declarations = "") =>
      $$"""
      #nullable enable
      using System;
      using System.Collections.Generic;
      using System.Threading.Tasks;
      using Expo.JSI;
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      {{declarations}}

      public abstract class PathBase : SharedObject
      {
      }

      [ExpoSharedObject("FileEntry")]
      public sealed partial class FileEntry : PathBase
      {
      }

      [ExpoSharedObject("DirEntry")]
      public sealed partial class DirEntry : PathBase
      {
        {{dirMembers}}
      }

      [ExpoModule("Paths", Classes = new[] { typeof(FileEntry), typeof(DirEntry) })]
      public sealed partial class PathsModule : Module
      {
        public PathsModule(DotnetRuntimeContext context) : base(context) {}

        {{moduleMembers}}
      }
      """;

  private const string AbstractBaseParameterOnlyReason = "which is an abstract shared-object base and is supported only as a parameter";
  private const string AbstractBaseNullableReason = "which is an abstract shared-object base and must be used without a nullable annotation";
  private const string AbstractBaseShapeReason = "which is an abstract shared-object base and must be a top-level, non-generic class";

  // The generated glue of an abstract shared-object base compiles clean, decodes through the
  // decode-only base codec, and never encodes or uses the concrete or nullable shared-object codecs.
  // A shared object is registry-owned, so the glue emits no release.
  private static void AssertSharedObjectBaseGlue(GeneratorRunResult result, string baseTypeName)
  {
    Assert.Empty(GeneratorDiagnosticIds(result));
    AssertNoCompilerErrors(result);
    var text = GeneratedText(result);
    Assert.DoesNotContain("CodecRelease", text, StringComparison.Ordinal);
    Assert.DoesNotContain($"SharedObjectCodec<{baseTypeName}>", text, StringComparison.Ordinal);
    Assert.DoesNotContain($"SharedObjectBaseCodec<{baseTypeName}>.Encode", text, StringComparison.Ordinal);
  }

  // The generated text of one host function, from its declaration to the next member, with
  // normalized line endings.
  private static string HostFunctionBody(string source, string hostFunctionName)
  {
    var normalized = source.Replace("\r\n", "\n", StringComparison.Ordinal);
    var start = normalized.IndexOf($"JavaScriptResult {hostFunctionName}(", StringComparison.Ordinal);
    Assert.True(start >= 0);
    var end = normalized.IndexOf("\n  private static ", start, StringComparison.Ordinal);
    return end < 0 ? normalized[start..] : normalized[start..end];
  }

  private static int CountOccurrences(string text, string value)
  {
    var count = 0;
    for (var index = text.IndexOf(value, StringComparison.Ordinal);
        index >= 0;
        index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
    {
      count++;
    }
    return count;
  }

  private static string ModuleSource(string declarations, string member) =>
      $$"""
      #nullable enable
      using System;
      using System.Collections.Generic;
      using System.Threading.Tasks;
      using Expo.JSI;
      using Expo.ModulesCore;

      namespace Expo.TestModules;

      {{declarations}}

      [ExpoModule("Rejects")]
      public sealed partial class RejectsModule : Module
      {
        public RejectsModule(DotnetRuntimeContext context) : base(context) {}

        {{member}}
      }
      """;

  // Generator diagnostic IDs in report order, so a test pins which rejections fired and in what order.
  private static string[] GeneratorDiagnosticIds(GeneratorRunResult result) =>
      (result.GeneratorDiagnostics ?? Array.Empty<Diagnostic>())
          .Select(item => item.Id)
          .ToArray();

  private static void AssertNoCompilerErrors(GeneratorRunResult result) =>
      Assert.DoesNotContain(result.Diagnostics, item =>
          item.Id.StartsWith("CS", StringComparison.Ordinal) &&
          item.Severity == DiagnosticSeverity.Error);

  // Generated nullable glue must compile clean, not merely without errors. An annotation-erased
  // codec type argument would still compile but warn with CS8631 about the codec constraint.
  private static void AssertNoCompilerDiagnostics(GeneratorRunResult result) =>
      Assert.DoesNotContain(result.Diagnostics, item =>
          item.Id.StartsWith("CS", StringComparison.Ordinal) &&
          item.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning);

  private static string GeneratedText(GeneratorRunResult result) =>
      string.Join("\n", result.GeneratedSources.Select(source => source.Text));

  // The generated Release method of a record codec, from its signature to its closing brace, in
  // normalized source text.
  private static string RecordCodecRelease(string normalizedSource, string recordName)
  {
    var start = normalizedSource.IndexOf(
        $"public static void Release(global::Expo.TestModules.{recordName} value)",
        StringComparison.Ordinal
    );
    Assert.True(start >= 0);
    return normalizedSource[start..normalizedSource.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
  }

  private static string RecordCodecName(string simpleName, string fullyQualifiedTypeName)
  {
    return $"{simpleName}Codec_{string.Concat(fullyQualifiedTypeName.Select(character => ((ushort)character).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)))}";
  }
}
