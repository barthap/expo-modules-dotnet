using Xunit;

namespace ExpoFileSystemDotnet.Tests;

public sealed class FileSystemRootsTests
{
  [Theory]
  [InlineData("/Applications/My App.app/Contents/MacOS/MyApp", "/Applications/My App.app")]
  [InlineData("/opt/tools/myapp", "/opt/tools")]
  [InlineData("/x/Contents/MacOS/MyApp", "/x/Contents/MacOS")]
  public void PosixBundleDirectory(string processPath, string expected)
  {
    Assert.Equal(
        expected,
        FileSystemRoots.BundleLocationFromProcessPath(processPath, PathFlavor.Posix).NativePath
    );
  }

  [Theory]
  [InlineData(@"C:\Program Files\My App\MyApp.exe", @"C:\Program Files\My App")]
  [InlineData(@"C:\apps\AUX\MyApp.exe", @"C:\apps\AUX")]
  public void WindowsBundleDirectoryIsExecutableDirectory(string processPath, string expected)
  {
    var location = FileSystemRoots.BundleLocationFromProcessPath(processPath, PathFlavor.Windows);
    Assert.Equal(expected, location.NativePath);
    Assert.True(location.IsDirectory);
  }

  [Fact]
  public void PlatformGuardRejectsOnlyAnUnsupportedOs()
  {
    // The other tests override the check, so only this line runs the real one.
    var defaultError = Record.Exception(FileSystemPlatform.EnsureSupported);
    Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), defaultError is null);

    using var _ = FileSystemPlatform.OverrideForTests(false);
    var error = Assert.Throws<PlatformNotSupportedException>(FileSystemPlatform.EnsureSupported);
    Assert.Equal("ExpoFileSystemDotnet supports only Windows and macOS.", error.Message);
  }
}
