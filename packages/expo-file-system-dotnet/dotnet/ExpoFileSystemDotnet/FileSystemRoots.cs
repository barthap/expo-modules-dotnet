namespace ExpoFileSystemDotnet;

internal static class FileSystemRoots
{
  // A location, not a path: parsing the path again would refuse an app folder with a Windows device
  // name, and then every write would fail.
  private static readonly Lazy<FileSystemLocation> processBundleLocation = new(() =>
      BundleLocationFromProcessPath(
          Environment.ProcessPath
              ?? throw new UnableToDetermineBundleDirectoryException(),
          PathFlavors.Current
      )
  );

  private static string? bundleOverride;

  internal static string BundleDirectory => BundleLocation.NativePath;

  internal static FileSystemLocation BundleLocation =>
      bundleOverride is null
          ? processBundleLocation.Value
          : FileSystemLocation.Parse(bundleOverride, isDirectory: true, PathFlavors.Current);

  internal static FileSystemLocation BundleLocationFromProcessPath(string processPath, PathFlavor flavor)
  {
    var directory = FileSystemLocation.Parse(processPath, isDirectory: false, flavor).Parent;
    if (flavor == PathFlavor.Posix && directory.Name == "MacOS")
    {
      var contents = directory.Parent;
      if (contents.Name == "Contents")
      {
        var app = contents.Parent;
        if (app.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
          directory = app;
        }
      }
    }
    return directory;
  }

  internal static IDisposable OverrideBundleForTests(string nativePath)
  {
    var previous = bundleOverride;
    bundleOverride = nativePath;
    return new Restore(() => bundleOverride = previous);
  }

  private sealed class Restore(Action restore) : IDisposable
  {
    public void Dispose() => restore();
  }
}
