using System.Runtime.InteropServices;
using Expo.JSI.Interop;
using Xunit;

namespace Expo.JSI.Tests.Interop;

public sealed class ExpoJsiApiTests
{
  [Fact]
  public unsafe void AbiVersionAndSizeIncludeExternalMemoryPressureTail()
  {
    Assert.Equal(27u, ExpoJsiApi.ExpectedVersion);
    Assert.Equal((uint)sizeof(ExpoJsiApi), ExpoJsiApi.ExpectedSize);

    var truncated = new FakeExpoJsiApi
    {
      Size = ExpoJsiApi.ExpectedSize - (uint)IntPtr.Size,
      Version = ExpoJsiApi.ExpectedVersion,
    };
    var truncatedPointer = (nint)(&truncated);
    Assert.Throws<InvalidOperationException>(() =>
      JavaScriptRuntime.FromNative(truncatedPointer, 1)
    );
  }

  [Fact]
  public unsafe void FromNativeReportsBothNativeAndManagedAbiVersions()
  {
    var api = new FakeExpoJsiApi
    {
      Size = (uint)sizeof(ExpoJsiApi),
      Version = ExpoJsiApi.ExpectedVersion + 1,
    };
    var apiPtr = (nint)(&api);

    var exception = Assert.Throws<InvalidOperationException>(() =>
      JavaScriptRuntime.FromNative(apiPtr, 1)
    );

    Assert.Equal(
      $"Expo JSI ABI version mismatch: native={api.Version} managed={ExpoJsiApi.ExpectedVersion}.",
      exception.Message
    );
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct FakeExpoJsiApi
  {
    public uint Size;
    public uint Version;
  }
}
