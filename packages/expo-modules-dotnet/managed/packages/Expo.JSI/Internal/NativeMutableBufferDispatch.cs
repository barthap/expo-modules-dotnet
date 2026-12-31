using System.Threading;
using Expo.JSI.Interop;

namespace Expo.JSI.Internal;

/// <summary>
/// Owns a managed copy of the MutableBuffer ABI entries that need no runtime.
/// The ABI function targets are supplied by the bridge library and must outlive
/// every MutableBuffer that uses them.
/// </summary>
internal sealed unsafe class NativeMutableBufferDispatch
{
  private static NativeMutableBufferDispatch? defaultDispatch;
  // Not the whole API table, because each buffer that JavaScript passes gets its own copy.
  private readonly delegate* unmanaged[Cdecl]<int, ExpoJsiMutableBufferResult> allocate;
  private readonly delegate* unmanaged[Cdecl]<byte*, int, ExpoJsiMutableBufferResult> copy;
  private readonly delegate* unmanaged[Cdecl]<ExpoJsiMutableBufferHandle, ExpoJsiMutableBufferResult> clone;
  private readonly delegate* unmanaged[Cdecl]<ExpoJsiMutableBufferHandle, ExpoJsiByteSpanResult> getBytes;
  private readonly delegate* unmanaged[Cdecl]<ExpoJsiMutableBufferHandle, void> release;

  private NativeMutableBufferDispatch(ExpoJsiApi* api)
  {
    allocate = api->MutableBufferAllocate;
    copy = api->MutableBufferCopy;
    clone = api->MutableBufferCloneHandle;
    getBytes = api->MutableBufferGetBytes;
    release = api->MutableBufferRelease;
  }

  internal static NativeMutableBufferDispatch Create(ExpoJsiApi* api) => new(api);

  internal static void SetDefault(ExpoJsiApi* api)
  {
    Volatile.Write(ref defaultDispatch, new NativeMutableBufferDispatch(api));
  }

  internal static NativeMutableBufferDispatch Default =>
      Volatile.Read(ref defaultDispatch)
      ?? throw new InvalidOperationException("No JavaScript runtime has initialized the MutableBuffer ABI.");

  internal ExpoJsiMutableBufferResult Allocate(int byteLength) => allocate(byteLength);

  internal ExpoJsiMutableBufferResult Copy(ReadOnlySpan<byte> bytes)
  {
    fixed (byte* data = bytes)
    {
      return copy(data, bytes.Length);
    }
  }

  internal ExpoJsiMutableBufferResult Clone(ExpoJsiMutableBufferHandle handle) => clone(handle);

  internal ExpoJsiByteSpanResult GetBytes(ExpoJsiMutableBufferHandle handle) => getBytes(handle);

  internal void Release(ExpoJsiMutableBufferHandle handle) => release(handle);
}
