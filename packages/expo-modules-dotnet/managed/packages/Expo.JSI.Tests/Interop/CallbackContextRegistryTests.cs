using Expo.JSI.Interop;
using Xunit;

namespace Expo.JSI.Tests.Interop;

public sealed class CallbackContextRegistryTests
{
  [Fact]
  public void ConcurrentReleaseRemovesATokenExactlyOnce()
  {
    var registry = new CallbackContextRegistry<object>();
    var context = new object();
    const int rounds = 1000;
    var tokens = Enumerable.Range(0, rounds).Select(_ => registry.Add(context)).ToArray();
    var removals = 0;
    using var start = new Barrier(16);

    var threads = Enumerable.Range(0, 16).Select(_ => new Thread(() =>
    {
      foreach (var token in tokens)
      {
        start.SignalAndWait();
        if (registry.TryRemove(token, out var removed) && ReferenceEquals(context, removed))
        {
          Interlocked.Increment(ref removals);
        }
      }
    })).ToArray();
    Array.ForEach(threads, thread => thread.Start());
    Array.ForEach(threads, thread => thread.Join());

    Assert.Equal(rounds, removals);
    Assert.Equal(0, registry.Count);
  }

  [Fact]
  public void ATokenOfOneRegistryIsUnknownInAnother()
  {
    var first = new CallbackContextRegistry<object>();
    var second = new CallbackContextRegistry<string>();
    var context = new object();
    var token = first.Add(context);
    second.Add("other");

    Assert.NotEqual(0, token);
    Assert.Throws<ObjectDisposedException>(() => second.Get(token));
    Assert.False(second.TryRemove(token, out _));
    Assert.Same(context, first.Get(token));
  }

  [Fact]
  public void ZeroAndReleasedTokensAreUnknown()
  {
    var registry = new CallbackContextRegistry<object>();
    var released = registry.Add(new object());
    Assert.True(registry.TryRemove(released, out _));

    var next = registry.Add(new object());

    Assert.NotEqual(released, next);
    Assert.Throws<ObjectDisposedException>(() => registry.Get(0));
    Assert.Throws<ObjectDisposedException>(() => registry.Get(released));
    Assert.False(registry.TryRemove(0, out _));
    Assert.False(registry.TryRemove(released, out _));
  }
}
