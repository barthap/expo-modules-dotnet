using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Expo.ModulesCore;

internal static class TypedArrayElements
{
  internal static Span<T> Cast<T>(Span<byte> bytes, string kindName)
      where T : unmanaged
  {
    ThrowIfMisaligned<T>(ref MemoryMarshal.GetReference(bytes), bytes.Length, kindName);
    return MemoryMarshal.Cast<byte, T>(bytes);
  }

  internal static ReadOnlySpan<T> Cast<T>(ReadOnlySpan<byte> bytes, string kindName)
      where T : unmanaged
  {
    ThrowIfMisaligned<T>(ref MemoryMarshal.GetReference(bytes), bytes.Length, kindName);
    return MemoryMarshal.Cast<byte, T>(bytes);
  }

  // @ref docs/specs/modules-core-codecs.md "Typed Arrays And DataView Are Buffer Views"
  // MemoryMarshal.Cast is supported only where misaligned access is allowed or the memory is
  // aligned. ArrayBufferCodec accepts any jsi::MutableBuffer, whose storage can start at any
  // address. The check runs on every target, so CI proves that JavaScript-created and
  // bridge-allocated storage pass it. Copying misaligned storage was rejected: it would hide a copy
  // behind an API that promises none, and a write would reach JavaScript only after the callback.
  private static unsafe void ThrowIfMisaligned<T>(ref byte first, int length, string kindName)
      where T : unmanaged
  {
    if (length == 0 || sizeof(T) == 1)
    {
      return;
    }
    if ((nuint)Unsafe.AsPointer(ref first) % (nuint)sizeof(T) != 0)
    {
      throw new InvalidOperationException(
          $"The storage of this {kindName} is not aligned to {sizeof(T)} bytes. Use WithBytes or ToArray."
      );
    }
  }
}
