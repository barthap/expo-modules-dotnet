using Expo.ModulesCore;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Xunit;

namespace ExpoFileSystemDotnet.Tests;

public sealed class FileSystemModuleTests
{
  private static string Eval(ExpoModuleTestHost host, string code) =>
      host.Runtime.Execute(_ =>
      {
        using var value = host.Evaluate(code, "file-system-module.js");
        return value.AsString();
      });

  [Fact]
  public void RootsAreFileUrisOfContextDirectories()
  {
    using var platform = PlatformScope.Supported();
    using var cache = new TemporaryDirectory();
    using var documents = new TemporaryDirectory();
    using var host = ExpoModuleTestHost.Create(
        new AppDirectories(cache.Path, documents.Path),
        ExpoModulesProvider_ExpoFileSystemDotnet.Register
    );
    var expectedCache = FileSystemLocation
        .Parse(cache.Path, isDirectory: true, PathFlavors.Current).Uri;
    var expectedDocuments = FileSystemLocation
        .Parse(documents.Path, isDirectory: true, PathFlavors.Current).Uri;

    Assert.Equal(expectedCache, Eval(host, "_expoDotnet.modules.FileSystem.cacheDirectory"));
    Assert.Equal(
        expectedDocuments,
        Eval(host, "_expoDotnet.modules.FileSystem.documentDirectory")
    );
    Assert.EndsWith("/", expectedCache);
    var executableDirectory = Path.GetDirectoryName(Environment.ProcessPath)!;
    Assert.Equal(
        FileSystemLocation.Parse(executableDirectory, isDirectory: true, PathFlavors.Current).NativePath,
        Eval(host, "_expoDotnet.modules.FileSystem.bundleDirectory")
    );
  }

  [Fact]
  public void UnconfiguredCacheDirectoryThrowsCatchableError()
  {
    using var platform = PlatformScope.Supported();
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoFileSystemDotnet.Register
    );

    var message = Eval(
        host,
        "(() => { try { _expoDotnet.modules.FileSystem.cacheDirectory; return 'no error'; }" +
        " catch (e) { return String(e.message); } })()"
    );

    Assert.Contains("CacheDirectory", message);
  }

  [Theory]
  [InlineData("m.bundleDirectory")]
  [InlineData("m.cacheDirectory")]
  [InlineData("m.documentDirectory")]
  [InlineData("m.totalDiskSpace")]
  [InlineData("m.availableDiskSpace")]
  [InlineData("m.info('file:///C:/a')")]
  [InlineData("new m.FileSystemFile('file:///C:/a')")]
  [InlineData("new m.FileSystemDirectory('file:///C:/a')")]
  public void UnsupportedPlatformThrowsCatchableError(string expression)
  {
    using var platform = FileSystemPlatform.OverrideForTests(false);
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoFileSystemDotnet.Register
    );

    var message = Eval(
        host,
        "(() => { const m = _expoDotnet.modules.FileSystem;" +
        $" try {{ {expression}; return 'no error'; }}" +
        " catch (e) { return String(e.message); } })()"
    );

    Assert.Equal("ExpoFileSystemDotnet supports only Windows and macOS.", message);
  }

  [Fact]
  public void InfoReportsKind()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "x");
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoFileSystemDotnet.Register
    );
    var dir = FileSystemLocation.Parse(temp.Path, isDirectory: true, PathFlavors.Current).Uri;

    var result = Eval(
        host,
        $"(() => {{ const m = _expoDotnet.modules.FileSystem;" +
        $" const f = m.info('{dir}a.txt'); const d = m.info('{dir}');" +
        $" const n = m.info('{dir}missing');" +
        $" return [f.exists, f.isDirectory, d.isDirectory, n.exists, n.isDirectory].join(','); }})()"
    );

    Assert.Equal("true,false,true,false,", result);
  }

  [Fact]
  public void DiskSpaceIsThatOfTheDocumentsDrive()
  {
    using var platform = PlatformScope.Supported();
    using var documents = new TemporaryDirectory();
    using var host = ExpoModuleTestHost.Create(
        new AppDirectories(persistentFilesDirectory: documents.Path),
        ExpoModulesProvider_ExpoFileSystemDotnet.Register
    );

    var result = Eval(
        host,
        "(() => { const m = _expoDotnet.modules.FileSystem;" +
        " return [m.totalDiskSpace, m.availableDiskSpace].join(','); })()"
    ).Split(',').Select(long.Parse).ToArray();

    var drive = new DriveInfo(Path.GetPathRoot(documents.Path)!);
    // Other processes change the free space during the test.
    const long Tolerance = 1L << 30;
    Assert.Equal(drive.TotalSize, result[0]);
    Assert.InRange(
        result[1],
        drive.AvailableFreeSpace - Tolerance,
        drive.AvailableFreeSpace + Tolerance);
  }

  [Fact]
  public void DiskSpaceIsNullWithoutADocumentsDirectory()
  {
    using var platform = PlatformScope.Supported();
    using var host = ExpoModuleTestHost.Create(ExpoModulesProvider_ExpoFileSystemDotnet.Register);

    var result = Eval(
        host,
        "(() => { const m = _expoDotnet.modules.FileSystem;" +
        " return [m.totalDiskSpace, m.availableDiskSpace].map(String).join(','); })()"
    );

    Assert.Equal("null,null", result);
  }

  [Fact]
  public void DiskSpaceIsFoundForADriveLetterInLowerCase()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has drive letters.");
    using var platform = PlatformScope.Supported();
    using var documents = new TemporaryDirectory();
    var root = Path.GetPathRoot(documents.Path)!;
    using var host = ExpoModuleTestHost.Create(
        new AppDirectories(persistentFilesDirectory: root.ToLowerInvariant() + documents.Path[root.Length..]),
        ExpoModulesProvider_ExpoFileSystemDotnet.Register
    );

    var total = Eval(host, "String(_expoDotnet.modules.FileSystem.totalDiskSpace)");

    Assert.Equal(new DriveInfo(root).TotalSize.ToString(), total);
  }

  [Theory]
  [InlineData("/Volumes/Data2/x", "/")]
  [InlineData("/Volumes/Data/x", "/Volumes/Data")]
  public void DriveRootMatchingRequiresASeparatorBoundary(string path, string expected)
  {
    Assert.Equal(
        expected,
        FileSystemModule.SelectDriveRoot(path, ["/", "/Volumes/Data"], StringComparison.Ordinal)
    );
  }

  [Fact]
  public void DriveRootMatchingIsCaseInsensitiveOnWindowsRoots()
  {
    Assert.Equal(
        @"C:\",
        FileSystemModule.SelectDriveRoot(@"c:\x", [@"C:\", @"D:\"], StringComparison.OrdinalIgnoreCase)
    );
  }

  [Theory]
  [InlineData(true, @"C:\")]
  [InlineData(false, null)]
  public void OnlyTheDriveOfThePathIsProbed(bool ready, string? expected)
  {
    var probed = new List<string>();

    var drive = FileSystemModule.SelectReadyDrive(
        @"c:\x",
        [@"C:\", @"Z:\"],
        root => root,
        root =>
        {
          probed.Add(root);
          return ready;
        },
        StringComparison.OrdinalIgnoreCase
    );

    Assert.Equal(expected, drive);
    Assert.Equal([@"C:\"], probed);
  }

  [Fact]
  public void AShorterRootDoesNotReplaceADriveThatIsNotReady()
  {
    var drive = FileSystemModule.SelectReadyDrive(
        "/Volumes/Data/x",
        ["/", "/Volumes/Data"],
        root => root,
        root => root == "/",
        StringComparison.Ordinal
    );

    Assert.Null(drive);
  }
}
