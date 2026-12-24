using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Expo.JSI.Interop;

/// <summary>Roots callback contexts behind opaque tokens while native code owns them.</summary>
/// <remarks>
/// A token is not a <see cref="System.Runtime.InteropServices.GCHandle" />. The runtime reuses the slot
/// of a freed handle, so a second release would free the handle of an unrelated object.
/// </remarks>
// @ref docs/specs/host-functions-and-errors.md "Callback Context Lifetime"
internal sealed class CallbackContextRegistry<TContext>
    where TContext : class
{
  private readonly ConcurrentDictionary<nint, TContext> activeContexts = new();

  internal int Count => activeContexts.Count;

  /// <summary>Roots the context and returns its nonzero token.</summary>
  public nint Add(TContext context)
  {
    // In a 32-bit process the counter can wrap, so zero and every active token are skipped.
    while (true)
    {
      var token = CallbackContextTokens.Next();
      if (token != 0 && activeContexts.TryAdd(token, context))
      {
        return token;
      }
    }
  }

  /// <summary>Returns the active context of the token.</summary>
  /// <exception cref="ObjectDisposedException">The token is zero, unknown, or released.</exception>
  public TContext Get(nint token) =>
      activeContexts.TryGetValue(token, out var context)
          ? context
          : throw new ObjectDisposedException(typeof(TContext).Name);

  /// <summary>
  /// Removes the token. Exactly one caller gets the context, and only that caller cleans it up.
  /// </summary>
  public bool TryRemove(nint token, [NotNullWhen(true)] out TContext? context) =>
      activeContexts.TryRemove(token, out context);
}

// All registries share one counter, so a token of one registry is unknown in every other one.
internal static class CallbackContextTokens
{
  private static long last;

  internal static nint Next() => unchecked((nint)Interlocked.Increment(ref last));
}
