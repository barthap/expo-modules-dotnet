using System.Threading.Tasks;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// The generated glue creates the Promise before it calls the authored async method.
public sealed partial class LeafReleaseModuleTests
{
  // The first call of this constructor throws and puts the original back, so the glue can still
  // create the rejected Promise.
  private const string FailNextPromise =
      "const original = globalThis.Promise; " +
      "globalThis.Promise = function () { globalThis.Promise = original; throw new Error('no promise'); };";

  [Theory]
  [InlineData("measureAsync")]
  [InlineData("touchAsync")]
  public async Task FailedPromiseCreationNeverStartsTheMethodAndReleasesOnce(string method)
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run("globalThis.b = new ArrayBuffer(4); globalThis.s = _expoDotnet.modules.AsyncStart; true");
    leaf.Fixture.WaitUntilIdle();
    leaf.Fixture.ResetCounters();

    leaf.StartOutcome($"(() => {{ {FailNextPromise} return s.{method}(b); }})()");
    await leaf.WaitForOutcomeAsync();
    leaf.Fixture.WaitUntilIdle();

    Assert.Equal("0", leaf.ReadString("String(s.starts)"));
    Assert.Equal("rejected:no promise", leaf.ReadString("`${__outcome.status}:${__outcome.message}`"));
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);
  }

  [Theory]
  [InlineData("s", "countAsync")]
  [InlineData("s", "runAsync")]
  [InlineData("e", "countAsync")]
  public async Task FailedPromiseCreationNeverStartsAMethodWithoutLeaves(string target, string method)
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run("globalThis.s = _expoDotnet.modules.AsyncStart; globalThis.e = new s.AsyncStartEntry(); true");

    leaf.StartOutcome($"(() => {{ {FailNextPromise} return {target}.{method}(); }})()");
    await leaf.WaitForOutcomeAsync();

    Assert.Equal("0", leaf.ReadString($"String({target}.starts)"));
    Assert.Equal("rejected:no promise", leaf.ReadString("`${__outcome.status}:${__outcome.message}`"));

    // The next call finds the original constructor and runs once.
    leaf.StartOutcome($"{target}.{method}()");
    await leaf.WaitForOutcomeAsync();
    Assert.Equal("fulfilled:1", leaf.ReadString($"`${{__outcome.status}}:${{{target}.starts}}`"));
  }

  [Theory]
  [InlineData("failResultAsync")]
  [InlineData("failVoidAsync")]
  public async Task AMethodThatThrowsBeforeItsTaskRejectsWithItsCodeAndReleasesOnce(string method)
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Run("globalThis.b = new ArrayBuffer(4); globalThis.s = _expoDotnet.modules.AsyncStart; true");
    leaf.Fixture.WaitUntilIdle();
    leaf.Fixture.ResetCounters();

    leaf.StartOutcome($"s.{method}(b)");
    await leaf.WaitForOutcomeAsync();
    leaf.Fixture.WaitUntilIdle();

    Assert.Equal(
        "rejected:ERR_CUSTOM:custom code",
        leaf.ReadString("`${__outcome.status}:${__outcome.code}:${__outcome.message}`")
    );
    Assert.Equal(1u, leaf.Fixture.Counters.LongLivedArrayBuffersReleased);
  }

  // The release failure replaces the authored exception, but the call still returns a Promise.
  [Fact]
  public async Task AReleaseFailureAfterAThrowBeforeTheTaskRejectsThePromise()
  {
    using var leaf = LeafReleaseFixture.Create();

    leaf.StartOutcome(
        "(() => { try { return _expoDotnet.modules.AsyncStart.failWithFailingReleaseAsync({ buffer: new ArrayBuffer(4) }); } " +
        "catch (error) { return Promise.reject(new Error('thrown by the call: ' + error.message)); } })()"
    );
    await leaf.WaitForOutcomeAsync();

    Assert.Equal("rejected:ERR_UNEXPECTED", leaf.ReadString("`${__outcome.status}:${__outcome.code}`"));
    var message = leaf.ReadString("__outcome.message");
    Assert.Contains("release failed", message);
    Assert.DoesNotContain("thrown by the call", message);
  }

  // The host has no synchronous execution, so Invoke works only inside the host-function frame.
  [Fact]
  public async Task TheSynchronousPartOfAnAsyncMethodHasRuntimeAccess()
  {
    using var leaf = LeafReleaseFixture.Create();
    leaf.Fixture.Runtime.Execute(_ =>
    {
      leaf.Fixture.SetSyncExecutionSupportedForTesting(false);
      try
      {
        using var order = leaf.Fixture.Evaluate(
            "globalThis.order = []; globalThis.__outcome = { status: 'pending' }; " +
            "_expoDotnet.modules.AsyncStart.callThenWaitAsync(() => { order.push('callback'); return 7; })" +
            ".then(value => { __outcome = { status: 'fulfilled', value }; }, " +
            "error => { __outcome = { status: String(error) }; }); " +
            "order.push('returned'); order.join()",
            "async-start-callback.js"
        );
        Assert.Equal("callback,returned", order.AsString());
      }
      finally
      {
        leaf.Fixture.SetSyncExecutionSupportedForTesting(true);
      }
      return true;
    });

    await leaf.WaitForOutcomeAsync();
    Assert.Equal("fulfilled:7", leaf.ReadString("`${__outcome.status}:${__outcome.value}`"));
  }
}
