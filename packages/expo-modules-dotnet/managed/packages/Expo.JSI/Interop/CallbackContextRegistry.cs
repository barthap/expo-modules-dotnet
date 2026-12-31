using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Expo.JSI.Interop;

/// <summary>Roots callback contexts behind opaque tokens while native code owns them.</summary>
/// <remarks>
/// <para>
/// A token is not a <see cref="System.Runtime.InteropServices.GCHandle" />. The runtime reuses the slot
/// of a freed handle, so a second release would free the handle of an unrelated object.
/// </para>
/// <para>
/// The low bits of a token are the index of a slot, and the high bits are the generation of that slot.
/// A slot holds one reference to an immutable entry, so a reader gets the token and the context of the
/// same entry. A released slot gets the next generation. A slot with no generation left is never used
/// again, so no two contexts of a process have the same token, also in a 32-bit process.
/// </para>
/// </remarks>
// @ref docs/specs/host-functions-and-errors.md "Callback Context Lifetime"
internal sealed class CallbackContextRegistry<TContext>
    where TContext : class
{
  private readonly int indexBits;
  private readonly Lock gate = new();
  // The tokens that the next contexts get. Each free slot is here once.
  private readonly Stack<nuint> freeTokens = new();
  // The blocks never move. Growth replaces only this array, which holds the same blocks.
  private Entry?[]?[] blocks = [];
  private int count;

  public CallbackContextRegistry()
      : this(nint.Size == 8 ? 32 : 20)
  {
  }

  // A test uses few generations to reach the last one.
  internal CallbackContextRegistry(int indexBits)
  {
    this.indexBits = indexBits;
  }

  internal int Count => Volatile.Read(ref count);

  /// <summary>Roots the context and returns its nonzero token.</summary>
  public nint Add(TContext context)
  {
    lock (gate)
    {
      if (!freeTokens.TryPop(out var token))
      {
        AddBlock();
        token = freeTokens.Pop();
      }
      SlotOf(token) = new Entry(token, context);
      count++;
      return unchecked((nint)token);
    }
  }

  /// <summary>Returns the active context of the token.</summary>
  /// <exception cref="ObjectDisposedException">The token is zero, unknown, or released.</exception>
  public TContext Get(nint token) =>
      Find(unchecked((nuint)token))?.Context ?? throw new ObjectDisposedException(typeof(TContext).Name);

  /// <summary>
  /// Removes the token. Exactly one caller gets the context, and only that caller cleans it up.
  /// </summary>
  public bool TryRemove(nint token, [NotNullWhen(true)] out TContext? context)
  {
    var entry = Find(unchecked((nuint)token));
    if (entry is null || Interlocked.CompareExchange(ref SlotOf(entry.Token), null, entry) != entry)
    {
      context = null;
      return false;
    }

    lock (gate)
    {
      count--;
      var next = unchecked(entry.Token + ((nuint)1 << indexBits));
      // Generation zero means that the generations of the slot are used up.
      if (next >> indexBits != 0)
      {
        freeTokens.Push(next);
      }
    }
    context = entry.Context;
    return true;
  }

  // Reads the slot one time. A second read could give the entry of another token.
  private Entry? Find(nuint token)
  {
    var directory = Volatile.Read(ref blocks);
    var index = IndexOf(token);
    var blockIndex = index / CallbackContextBlocks.Size;
    if (blockIndex >= (nuint)directory.Length || directory[blockIndex] is not { } block)
    {
      return null;
    }
    var entry = block[index % CallbackContextBlocks.Size];
    return entry is not null && entry.Token == token ? entry : null;
  }

  // Only for the token of a slot that exists.
  private ref Entry? SlotOf(nuint token)
  {
    var index = IndexOf(token);
    return ref blocks[index / CallbackContextBlocks.Size]![index % CallbackContextBlocks.Size];
  }

  private nuint IndexOf(nuint token) => token & (((nuint)1 << indexBits) - 1);

  private void AddBlock()
  {
    var blockIndex = CallbackContextBlocks.Next();
    var firstSlot = (nuint)blockIndex * CallbackContextBlocks.Size;
    if ((firstSlot + CallbackContextBlocks.Size - 1) >> indexBits != 0)
    {
      throw new InvalidOperationException("The process has no callback context token left.");
    }

    var directory = blocks;
    if (blockIndex >= directory.Length)
    {
      Array.Resize(ref directory, (int)BitOperations.RoundUpToPowerOf2((uint)blockIndex + 1));
    }
    directory[blockIndex] = new Entry[CallbackContextBlocks.Size];
    Volatile.Write(ref blocks, directory);

    for (nuint slot = CallbackContextBlocks.Size; slot > 0; slot--)
    {
      freeTokens.Push(((nuint)1 << indexBits) + firstSlot + slot - 1);
    }
  }

  private sealed class Entry(nuint token, TContext context)
  {
    public nuint Token { get; } = token;
    public TContext Context { get; } = context;
  }
}

// All registries take their blocks from one sequence, so a token of one registry is unknown in every
// other one.
internal static class CallbackContextBlocks
{
  internal const int Size = 64;

  private static int last = -1;

  internal static int Next() => Interlocked.Increment(ref last);
}
