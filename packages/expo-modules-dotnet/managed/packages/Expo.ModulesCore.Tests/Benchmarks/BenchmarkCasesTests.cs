using System.Globalization;
using Expo.ModulesCore.Benchmarks;
using Expo.ModulesCore.Testing;
using Xunit;

namespace Expo.ModulesCore.Tests.Benchmarks;

// The benchmark reports one number per case. A case that is missing, shares a name, has no control,
// or whose managed call does not do what its Verify says would turn the report into a wrong comparison.
public sealed class BenchmarkCasesTests
{
  private static bool EvaluateBoolean(ExpoModuleTestHost host, string source)
  {
    return host.Runtime.Execute(_ =>
    {
      using var result = host.Evaluate(source, "benchmark-case.js");
      return result.AsBool();
    });
  }

  private static void Run(ExpoModuleTestHost host, string source)
  {
    host.Runtime.Execute(_ =>
    {
      using var result = host.Evaluate(source, "benchmark-case.js");
      return true;
    });
  }

  private static string EvaluateString(ExpoModuleTestHost host, string source)
  {
    return host.Runtime.Execute(_ =>
    {
      using var result = host.Evaluate(source, "benchmark-case.js");
      return result.AsString();
    });
  }

  [Fact]
  public void CaseNamesWithDirectionAreUnique()
  {
    var keys = BenchmarkCases.All.Select(benchmarkCase => (benchmarkCase.Name, benchmarkCase.Direction)).ToList();

    Assert.Equal(keys.Count, keys.Distinct().Count());
    Assert.Contains(BenchmarkCases.All, benchmarkCase => benchmarkCase.Direction == BenchmarkDirection.Argument);
    Assert.Contains(BenchmarkCases.All, benchmarkCase => benchmarkCase.Direction == BenchmarkDirection.Return);
  }

  [Fact]
  public void EveryCaseExceptFloorAndAsyncHasAControl()
  {
    foreach (var benchmarkCase in BenchmarkCases.All)
    {
      var needsNoControl = benchmarkCase.Call.Length == 0 || benchmarkCase.IsAsync;
      Assert.True(
          needsNoControl || benchmarkCase.ControlCall is not null,
          $"{benchmarkCase.Name} has no control call.");
    }
  }

  [Fact]
  public void ArrayOfNumbersAndArrayOfStringsExist()
  {
    var keys = BenchmarkCases.All.Select(benchmarkCase => (benchmarkCase.Name, benchmarkCase.Direction)).ToHashSet();

    Assert.Contains(("array: 100 numbers", BenchmarkDirection.Argument), keys);
    Assert.Contains(("array: 100 numbers", BenchmarkDirection.Return), keys);
    Assert.Contains(("array: 100 strings", BenchmarkDirection.Argument), keys);
    Assert.Contains(("array: 100 strings", BenchmarkDirection.Return), keys);
  }

  [Fact]
  public void EveryUnionRowFollowsAPlainParameterRow()
  {
    var names = BenchmarkCases.All.Select(benchmarkCase => benchmarkCase.Name).ToList();
    var unionRows = names.Where(name => name.StartsWith("union:", StringComparison.Ordinal)).ToList();

    Assert.Equal(8, unionRows.Count);
    foreach (var union in unionRows)
    {
      var before = names.Take(names.IndexOf(union)).Reverse().SkipWhile(name => name.StartsWith("union:", StringComparison.Ordinal));
      var plain = before.First();
      Assert.StartsWith("parameter:", plain, StringComparison.Ordinal);
      // The pair shares one native control, so the difference between the rows is the union.
      Assert.Equal(
          BenchmarkCases.All.Single(benchmarkCase => benchmarkCase.Name == plain).ControlCall,
          BenchmarkCases.All.Single(benchmarkCase => benchmarkCase.Name == union).ControlCall);
    }
  }

  [Fact]
  public void CasesDoNotDependOnTheCurrentCulture()
  {
    var previous = CultureInfo.CurrentCulture;
    try
    {
      CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
      var expected = BenchmarkCases.Build();
      CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
      Assert.Equal(expected, BenchmarkCases.Build());
    }
    finally
    {
      CultureInfo.CurrentCulture = previous;
    }
  }

  [Fact]
  public async Task EveryManagedCallVerifies()
  {
    using var host = BenchmarkCases.CreateHost();

    foreach (var benchmarkCase in BenchmarkCases.All)
    {
      Run(host, benchmarkCase.Prelude.Length == 0 ? "undefined" : benchmarkCase.Prelude);
      if (benchmarkCase.Call.Length > 0)
      {
        if (benchmarkCase.IsAsync)
        {
          using var settled = await host.EvaluatePromiseAsync(benchmarkCase.Call, TestContext.Current.CancellationToken);
        }
        else
        {
          Run(host, benchmarkCase.Call);
        }
      }

      Assert.True(EvaluateBoolean(host, benchmarkCase.Verify), $"{benchmarkCase.Name} did not verify.");
    }
  }

  [Fact]
  public void EveryControlCallRunsWithoutThrowing()
  {
    using var host = BenchmarkCases.CreateHost();

    foreach (var benchmarkCase in BenchmarkCases.All.Where(benchmarkCase => benchmarkCase.ControlCall is not null))
    {
      Run(host, benchmarkCase.Prelude.Length == 0 ? "undefined" : benchmarkCase.Prelude);
      var exception = Record.Exception(() => Run(host, benchmarkCase.ControlCall!));
      Assert.True(exception is null, $"{benchmarkCase.Name} control threw: {exception?.Message}");
    }
  }

  [Fact]
  public void TwelveFieldRecordMatchesItsControlValue()
  {
    using var host = BenchmarkCases.CreateHost();

    Assert.Equal(
        EvaluateString(host, "JSON.stringify(__expoBenchNative.makeRecord12())"),
        EvaluateString(host, "JSON.stringify(m.makeRecord12())"));
  }
}
