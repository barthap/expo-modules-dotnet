using System.Diagnostics;
using System.Runtime.CompilerServices;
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
    var token = registry.Add(context);
    var removals = 0;
    using var start = new Barrier(16);

    var threads = Enumerable.Range(0, 16).Select(_ => new Thread(() =>
    {
      start.SignalAndWait();
      if (registry.TryRemove(token, out var removed) && ReferenceEquals(context, removed))
      {
        Interlocked.Increment(ref removals);
      }
    })).ToArray();
    Array.ForEach(threads, thread => thread.Start());
    Array.ForEach(threads, thread => thread.Join());

    Assert.Equal(1, removals);
    Assert.Equal(0, registry.Count);
  }

  // Many tokens, because two threads must be between the read and the removal of the same slot.
  [Fact]
  public void ConcurrentReleasesRemoveEachOfManyTokensExactlyOnce()
  {
    var registry = new CallbackContextRegistry<object>();
    var tokens = Enumerable.Range(0, 100_000).Select(_ => registry.Add(new object())).ToArray();
    var removals = 0;
    using var start = new Barrier(4);

    var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
    {
      start.SignalAndWait();
      foreach (var token in tokens)
      {
        if (registry.TryRemove(token, out var _))
        {
          Interlocked.Increment(ref removals);
        }
      }
    })).ToArray();
    Array.ForEach(threads, thread => thread.Start());
    Array.ForEach(threads, thread => thread.Join());

    Assert.Equal(tokens.Length, removals);
    Assert.Equal(0, registry.Count);
    // A slot that is free two times would give one token to two contexts.
    Assert.Equal(tokens.Length, tokens.Select(_ => registry.Add(new object())).Distinct().Count());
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

  // Native can release a context late and twice. The slot then belongs to another context.
  [Fact]
  public void AStaleTokenDoesNothingWhenAnotherContextTookItsSlot()
  {
    var registry = new CallbackContextRegistry<object>();
    var stale = registry.Add(new object());
    Assert.True(registry.TryRemove(stale, out _));
    var context = new object();
    var token = registry.Add(context);
    Assert.Equal((uint)stale, (uint)token);

    Assert.False(registry.TryRemove(stale, out var removed));
    Assert.Null(removed);
    Assert.Throws<ObjectDisposedException>(() => registry.Get(stale));

    Assert.Same(context, registry.Get(token));
    Assert.Equal(1, registry.Count);
    Assert.True(registry.TryRemove(token, out removed));
    Assert.Same(context, removed);
  }

  [Fact]
  public void ManyContextsKeepTheirTokensWhileTheRegistryGrows()
  {
    var registry = new CallbackContextRegistry<object>();
    var contexts = Enumerable.Range(0, 1000).Select(_ => new object()).ToArray();

    var tokens = contexts.Select(registry.Add).ToArray();

    Assert.Equal(1000, tokens.Distinct().Count());
    Assert.Equal(contexts, tokens.Select(registry.Get));
    Assert.Equal(1000, registry.Count);
    Assert.All(tokens, token => Assert.True(registry.TryRemove(token, out _)));
    Assert.Equal(0, registry.Count);
  }

  // A 32-bit process has few generations. A slot that used all of them must not give a token again.
  [Fact]
  public void NoTokenRepeatsAfterASlotUsedItsLastGeneration()
  {
    // The high two bits are the generation, so a slot has three generations.
    var registry = new CallbackContextRegistry<object>(nint.Size * 8 - 2);
    var tokens = new HashSet<nint>();

    for (var index = 0; index < 1000; index++)
    {
      var token = registry.Add(new object());
      Assert.NotEqual(0, token);
      Assert.True(tokens.Add(token));
      Assert.True(registry.TryRemove(token, out _));
    }

    Assert.All(tokens, token => Assert.False(registry.TryRemove(token, out _)));
  }

  [Fact]
  public void AddFailsWhenNoTokenIsLeft()
  {
    // One block of slots, which another registry has.
    new CallbackContextRegistry<object>().Add(new object());
    var registry = new CallbackContextRegistry<object>(indexBits: 6);

    Assert.Throws<InvalidOperationException>(() => registry.Add(new object()));
    Assert.Equal(0, registry.Count);
  }

  // The slot gets a new context all the time, so a token that is not compared finds another context.
  [Fact]
  public async Task AConcurrentGetNeverReturnsTheContextOfAnotherToken()
  {
    var registry = new CallbackContextRegistry<StrongBox<nint>>();
    nint published = 0;
    var stop = false;
    long found = 0;

    var readers = Enumerable.Range(0, 3).Select(_ => Task.Factory.StartNew(() =>
    {
      while (!Volatile.Read(ref stop))
      {
        var token = Volatile.Read(ref published);
        try
        {
          Assert.Equal(token, Volatile.Read(ref registry.Get(token).Value));
          Interlocked.Increment(ref found);
        }
        catch (ObjectDisposedException)
        {
        }
      }
    }, TaskCreationOptions.LongRunning)).ToArray();

    var elapsed = Stopwatch.StartNew();
    while (elapsed.ElapsedMilliseconds < 300 || (Interlocked.Read(ref found) == 0 && elapsed.ElapsedMilliseconds < 10_000))
    {
      var context = new StrongBox<nint>();
      var token = registry.Add(context);
      Volatile.Write(ref context.Value, token);
      Volatile.Write(ref published, token);
      Thread.SpinWait(20);
      Assert.True(registry.TryRemove(token, out var removed));
      Assert.Same(context, removed);
    }
    Volatile.Write(ref stop, true);
    await Task.WhenAll(readers);

    Assert.NotEqual(0, found);
  }
}
