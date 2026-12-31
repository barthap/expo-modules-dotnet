using System.Runtime.InteropServices;
using System.Text;

namespace Expo.JSI.Interop;

internal enum ExpoJsiValueKind : int
{
  Undefined = 0,
  Null = 1,
  Bool = 2,
  Number = 3,
  String = 4,
  Object = 5,
  Function = 6,
  ArrayBuffer = 7,
  Symbol = 8,
  BigInt = 9,
}

internal enum ExpoJsiTaskPriority : int
{
  Immediate = 1,
  UserBlocking = 2,
  Normal = 3,
  Low = 4,
  Idle = 5,
}

internal enum ExpoJsiValueExpectation : int
{
  Object = 1,
  Array = 2,
  Function = 3,
}

internal enum ExpoJsiPromiseSettlement : int
{
  Resolve = 0,
  Reject = 1,
}

internal enum ExpoJsiSlotTag : uint
{
  Undefined = 0,
  Null = 1,
  Bool = 2,
  Number = 3,
  String = 4,
  Value = 5,
}

internal enum ExpoJsiHostFunctionStatus : int
{
  Return = 0,
  ThrowValue = 1,
  ThrowError = 2,
}

internal enum ExpoJsiFieldsStatus : uint
{
  Ok = 0,
  Failed = 1,
  Unavailable = 2,
}

[StructLayout(LayoutKind.Sequential)]
internal struct ExpoJsiNumberRange
{
  public double Min;
  public double End;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ExpoJsiFieldDescription
{
  public byte* Name;
  public uint NameLength;
  public uint Kind;
  public ExpoJsiNumberRange* Range;
}

[StructLayout(LayoutKind.Explicit, Size = 16)]
internal unsafe struct ExpoJsiSlot
{
  [FieldOffset(0)] public ExpoJsiSlotTag Tag;
  [FieldOffset(4)] public uint Length;
  [FieldOffset(8)] public double Number;
  [FieldOffset(8)] public uint Boolean;
  [FieldOffset(8)] public byte* Utf8;
  [FieldOffset(8)] public ExpoJsiValueHandle Value;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ExpoJsiSignature
{
  public JavaScriptSlotKind* Parameters;
  public uint ParameterCount;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ExpoJsiHostFunctionResult
{
  public ExpoJsiSlot Slot;
  public nuint Capacity;
  public delegate* unmanaged[Cdecl]<byte*, nuint, nuint, void> Release;
  public ExpoJsiError Error;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct ExpoJsiError
{
  public readonly int Code;
  public readonly byte* Message;
  public readonly int MessageLength;
  public readonly nint ReleaseContext;
  public readonly delegate* unmanaged[Cdecl]<nint, void> Release;

  public ExpoJsiError(
      int code,
      byte* message,
      int messageLength,
      nint releaseContext,
      delegate* unmanaged[Cdecl]<nint, void> release
  )
  {
    Code = code;
    Message = message;
    MessageLength = messageLength;
    ReleaseContext = releaseContext;
    Release = release;
  }

  public string GetMessageAndRelease()
  {
    try
    {
      return CopyMessage();
    }
    finally
    {
      if (Release is not null)
      {
        Release(ReleaseContext);
      }
    }
  }

  private string CopyMessage()
  {
    if (Message is null || MessageLength <= 0)
    {
      return string.Empty;
    }
    return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(Message, MessageLength));
  }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiValueResult
{
  public readonly int Ok;
  public readonly ExpoJsiValueHandle Value;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0 && Value != 0;

  public ExpoJsiValueResult(int ok, ExpoJsiValueHandle value, ExpoJsiError error)
  {
    Ok = ok;
    Value = value;
    Error = error;
  }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiPromiseResult
{
  public readonly int Ok;
  public readonly ExpoJsiPromiseHandle Promise;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0 && Promise != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct ExpoJsiStringResult
{
  public readonly int Ok;
  public readonly byte* Data;
  public readonly int Length;
  public readonly nint ReleaseContext;
  public readonly delegate* unmanaged[Cdecl]<nint, void> Release;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct ExpoJsiPropertyName
{
  public readonly byte* Data;
  public readonly int Length;

  public ExpoJsiPropertyName(byte* data, int length)
  {
    Data = data;
    Length = length;
  }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct ExpoJsiPropertyNamesResult
{
  public readonly int Ok;
  public readonly ExpoJsiPropertyName* Names;
  public readonly int Count;
  public readonly nint ReleaseContext;
  public readonly delegate* unmanaged[Cdecl]<nint, void> Release;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0;

  public ExpoJsiPropertyNamesResult(
      int ok,
      ExpoJsiPropertyName* names,
      int count,
      nint releaseContext,
      delegate* unmanaged[Cdecl]<nint, void> release,
      ExpoJsiError error
  )
  {
    Ok = ok;
    Names = names;
    Count = count;
    ReleaseContext = releaseContext;
    Release = release;
    Error = error;
  }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiNativeStateToken
{
  public readonly ulong TypeId;
  public readonly ulong RegistryId;
  public readonly uint Generation;

  public ExpoJsiNativeStateToken(ulong typeId, ulong registryId, uint generation)
  {
    TypeId = typeId;
    RegistryId = registryId;
    Generation = generation;
  }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiNativeStateResult
{
  public readonly int Ok;
  public readonly int Found;
  public readonly ExpoJsiNativeStateToken Token;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0;
  public bool HasValue => IsOk && Found != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiArrayBufferResult
{
  public readonly int Ok;
  public readonly ExpoJsiArrayBufferHandle ArrayBuffer;
  public readonly int ByteLength;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0 && ArrayBuffer != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiMutableBufferResult
{
  public readonly int Ok;
  public readonly int Found;
  public readonly ExpoJsiMutableBufferHandle MutableBuffer;
  public readonly int ByteLength;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0;
  public bool HasValue => IsOk && Found != 0 && MutableBuffer != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiWeakObjectResult
{
  public readonly int Ok;
  public readonly ExpoJsiWeakObjectHandle WeakObject;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0 && WeakObject != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct ExpoJsiWeakObjectLockResult
{
  public readonly int Ok;
  public readonly int Found;
  public readonly ExpoJsiValueHandle Value;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0;
  public bool HasValue => IsOk && Found != 0 && Value != 0;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly unsafe struct ExpoJsiByteSpanResult
{
  public readonly int Ok;
  public readonly byte* Data;
  public readonly int Length;
  public readonly ExpoJsiError Error;

  public bool IsOk => Ok != 0;
}
