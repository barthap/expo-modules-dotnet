using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Expo.JSI;
using Expo.ModulesCore;
using Expo.ModulesCore.Codecs;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

public sealed class GeneratedAsyncModuleTests
{
  [Fact]
  public async Task GeneratedAsyncArgumentCountFailureRejectsPromise()
  {
    var outcome = await EvaluateAsyncFunctionOutcomeAsync(
        "globalThis._expoDotnet.modules.Async.requiresInt()"
    );

    AssertPromiseRejected(outcome);
    Assert.Contains("expects 1 arguments", outcome.ErrorMessage);
  }

  private static async Task<PromiseOutcome> EvaluateAsyncFunctionOutcomeAsync(string expression)
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.Runtime.Execute(runtime =>
    {
      using var context = new DotnetRuntimeContext(runtime);
      using var modules = context.ModuleRegistry.GetOrCreateDotnetModulesObject();
      GeneratedAsyncModuleProvider.Register(context, modules);

      using var setup = fixture.Evaluate(
          $$"""
          globalThis.__generatedAsyncOutcome = {
            SyncThrow: false,
            IsPromise: false,
            Status: 'pending',
            ErrorName: null,
            ErrorMessage: null
          };

          try {
            const promise = {{expression}};
            globalThis.__generatedAsyncOutcome.IsPromise = promise instanceof Promise;
            promise.then(
              () => {
                globalThis.__generatedAsyncOutcome.Status = 'fulfilled';
              },
              error => {
                globalThis.__generatedAsyncOutcome.Status = 'rejected';
                globalThis.__generatedAsyncOutcome.ErrorName = error && error.name;
                globalThis.__generatedAsyncOutcome.ErrorMessage =
                  error && error.message ? error.message : String(error);
              }
            );
          } catch (error) {
            globalThis.__generatedAsyncOutcome.SyncThrow = true;
            globalThis.__generatedAsyncOutcome.Status = 'sync-thrown';
            globalThis.__generatedAsyncOutcome.ErrorName = error && error.name;
            globalThis.__generatedAsyncOutcome.ErrorMessage =
              error && error.message ? error.message : String(error);
          }

          true;
          """,
          "generated-async-module-outcome.js"
      );
      return true;
    });

    await WaitForPromiseOutcomeAsync(fixture);

    return fixture.Runtime.Execute(_ =>
    {
      using var outcomeValue = fixture.Evaluate(
          "globalThis.__generatedAsyncOutcome",
          "generated-async-module-outcome-read.js"
      );
      using var outcome = outcomeValue.AsObject();
      return ReadPromiseOutcome(outcome);
    });
  }

  private static PromiseOutcome ReadPromiseOutcome(JavaScriptObject outcome)
  {
    using var syncThrow = outcome.GetProperty("SyncThrow");
    using var isPromise = outcome.GetProperty("IsPromise");
    using var status = outcome.GetProperty("Status");
    using var errorName = outcome.GetProperty("ErrorName");
    using var errorMessage = outcome.GetProperty("ErrorMessage");

    return new PromiseOutcome(
        syncThrow.AsBool(),
        isPromise.AsBool(),
        status.AsString(),
        IsNullish(errorName) ? null : errorName.AsString(),
        IsNullish(errorMessage) ? null : errorMessage.AsString()
    );
  }

  private static bool IsNullish(JavaScriptValue value) => value.IsNullish;

  private static async Task WaitForPromiseOutcomeAsync(HermesRuntimeFixture fixture)
  {
    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
    while (DateTime.UtcNow < deadline)
    {
      fixture.DrainTasks();
      var settled = fixture.Runtime.Execute(_ =>
      {
        using var value = fixture.Evaluate(
            "globalThis.__generatedAsyncOutcome.Status !== 'pending'",
            "generated-async-module-outcome-settled.js"
        );
        return value.AsBool();
      });

      if (settled)
      {
        return;
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.Fail("Timed out waiting for async module Promise outcome.");
  }

  private static void AssertPromiseRejected(PromiseOutcome outcome)
  {
    Assert.False(outcome.SyncThrow);
    Assert.True(outcome.IsPromise);
    Assert.Equal("rejected", outcome.Status);
    Assert.Equal("Error", outcome.ErrorName);
  }

  private sealed record PromiseOutcome(
      bool SyncThrow,
      bool IsPromise,
      string Status,
      string? ErrorName,
      string? ErrorMessage
  );

  private sealed class AsyncModule
  {
    public async Task<int> RequiresIntAsync(int value)
    {
      await Task.Yield();
      return value;
    }
  }

  private static class GeneratedAsyncModuleProvider
  {
    public static void Register(DotnetRuntimeContext context, JavaScriptObject modules)
    {
      using var asyncModule = context.ModuleRegistry.DefineModule(modules, "Async");
      var module = context.ModuleRegistry.GetOrCreateModule("Async", static () => new AsyncModule());

      GeneratedFunction.DefineAsync(
          context,
          asyncModule,
          "requiresInt",
          1,
          RequiresIntHostFunction,
          module
      );
    }

    private static JavaScriptValue RequiresIntHostFunction(
        JavaScriptRuntime jsRuntime,
        JavaScriptValueRef thisValue,
        JavaScriptArguments arguments,
        object context)
    {
      try
      {
        GeneratedFunction.RequireArgumentCount("Async.requiresInt", arguments, 1);
        var __expoRuntimeContext = GeneratedFunction.CurrentRuntimeContext;
        var module = (AsyncModule)context;
        var __expoArg0 = NumberCodec<int>.Decode(arguments.GetValue(0), jsRuntime, __expoRuntimeContext);
        using var __expoPromiseValue = jsRuntime.CreatePromise(
            async _ =>
            {
              var __expoResult = await module.RequiresIntAsync(__expoArg0).ConfigureAwait(false);
              return JavaScriptPromiseResult.ResolveOwned(
                  new StrongBox<(int, DotnetRuntimeContext)>((__expoResult, __expoRuntimeContext)),
                  static (runtime, __expoState) =>
                  {
                    return NumberCodec<int>.Encode(__expoState.Value.Item1, runtime, __expoState.Value.Item2);
                  },
                  static __expoState =>
                  {
                  }
              );
            }
        );
        return __expoPromiseValue.AsValue();
      }
      catch (Exception exception)
      {
        return GeneratedFunction.CreateRejectedPromise(jsRuntime, exception);
      }
    }
  }
}
