using Xunit;

namespace ExpoFileSystemDotnet.Tests;

/// <summary>Creates symbolic links, or skips the test where Windows does not permit it.</summary>
/// <remarks>
/// On Windows a link needs Developer Mode or an elevated process. On other systems a failure to create
/// one fails the test.
/// </remarks>
internal static class SymbolicLinks
{
  internal static void CreateFileOrSkip(string link, string target) =>
      CreateOrSkip(() => File.CreateSymbolicLink(link, target));

  internal static void CreateDirectoryOrSkip(string link, string target) =>
      CreateOrSkip(() => Directory.CreateSymbolicLink(link, target));

  private static void CreateOrSkip(Action create)
  {
    try
    {
      create();
    }
    catch (Exception error) when (
        OperatingSystem.IsWindows() && error is (UnauthorizedAccessException or IOException)
    )
    {
      Assert.Skip("Windows needs developer mode or administrator rights for a symbolic link.");
    }
  }
}
