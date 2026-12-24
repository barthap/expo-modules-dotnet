using Xunit;

namespace ExpoFileSystemDotnet.Tests;

public sealed class FileSystemDirectoryTests
{
  private static FileSystemDirectory NewDirectory(string path) =>
      new(FileSystemLocation.Parse(path, isDirectory: true, PathFlavors.Current));

  private static void MakeHidden(string path)
  {
    if (OperatingSystem.IsWindows())
    {
      File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
    }
  }

  [Fact]
  public void SizeInfoAndListIncludeHiddenEntries()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    File.WriteAllBytes(Path.Combine(temp.Path, "a.bin"), new byte[3]);
    var hidden = Path.Combine(temp.Path, ".hidden");
    File.WriteAllBytes(hidden, new byte[4]);
    MakeHidden(hidden);
    Directory.CreateDirectory(Path.Combine(temp.Path, "sub"));
    File.WriteAllBytes(Path.Combine(temp.Path, "sub", "b.bin"), new byte[5]);
    var created = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    var written = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    Directory.SetCreationTimeUtc(temp.Path, created);
    Directory.SetLastWriteTimeUtc(temp.Path, written);
    // .NET cannot set a creation time on Linux, so read it back.
    created = Directory.GetCreationTimeUtc(temp.Path);
    var directory = NewDirectory(temp.Path);

    Assert.Equal(12, directory.Size);

    var info = directory.Info();
    Assert.True(info.Exists);
    Assert.Equal(directory.Uri, info.Uri);
    Assert.Equal(new[] { ".hidden", "a.bin", "sub" }, info.Files!.Order(StringComparer.Ordinal));
    Assert.Equal(12, info.Size);
    Assert.Equal(new DateTimeOffset(created).ToUnixTimeMilliseconds(), info.CreationTime);
    Assert.Equal(new DateTimeOffset(written).ToUnixTimeMilliseconds(), info.ModificationTime);

    var records = directory.ListAsRecords().OrderBy(r => r.Uri, StringComparer.Ordinal).ToList();
    Assert.Equal(3, records.Count);
    Assert.Equal(directory.Uri + ".hidden", records[0].Uri);
    Assert.False(records[0].IsDirectory);
    Assert.Equal(directory.Uri + "sub/", records[2].Uri);
    Assert.True(records[2].IsDirectory);
  }

  [Fact]
  public void MissingDirectory()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var directory = NewDirectory(Path.Combine(temp.Path, "missing"));

    Assert.False(directory.Exists);
    Assert.Null(directory.Size);
    Assert.Equal(new FileSystemDirectoryInfo(false, directory.Uri, null, null, null, null), directory.Info());
    Assert.Throws<DirectoryNotFoundException>(() => directory.ListAsRecords());
  }

  [Fact]
  public void CreateFileAndDirectoryReturnNewInstances()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var directory = NewDirectory(temp.Path);

    var file = directory.CreateFile("a b.txt", "ignored");
    var child = directory.CreateDirectory("sub");

    Assert.Equal(directory.Uri + "a%20b.txt", file.Uri);
    Assert.Equal(0, new FileInfo(Path.Combine(temp.Path, "a b.txt")).Length);
    Assert.Equal(directory.Uri + "sub/", child.Uri);
    Assert.True(Directory.Exists(Path.Combine(temp.Path, "sub")));
    Assert.Throws<FileAlreadyExistsException>(() => directory.CreateFile("a b.txt", null));
    Assert.Throws<InvalidNameException>(() => directory.CreateDirectory("../escape"));
  }

  [Theory]
  [InlineData("NUL.txt")]
  [InlineData("AUX")]
  [InlineData("CONIN$")]
  [InlineData("end.")]
  public void ListSkipsNamesThatTheModuleCannotAddress(string name)
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has names that a listing returns and a path cannot use.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    File.WriteAllText(Path.Combine(temp.Path, "ok.txt"), "ok");
    // The prefix turns off the Win32 name rules, so the entry really exists.
    var raw = @"\\?\" + Path.Combine(temp.Path, name);
    File.WriteAllText(raw, "data");
    try
    {
      var directory = NewDirectory(temp.Path);

      var record = Assert.Single(directory.ListAsRecords());
      Assert.Equal(directory.Uri + "ok.txt", record.Uri);
      Assert.Equal(new[] { name, "ok.txt" }.Order(), directory.Info().Files!.Order());
      Assert.Equal("data", File.ReadAllText(raw));
    }
    finally
    {
      File.Delete(raw);
    }
  }

  [Fact]
  public void AFileInAFolderWithADeviceNameStaysUsable()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var raw = (OperatingSystem.IsWindows() ? @"\\?\" : "") + Path.Combine(temp.Path, "AUX");
    Directory.CreateDirectory(raw);
    try
    {
      var path = Path.Combine(temp.Path, "AUX", "in.txt");
      File.WriteAllText(path, "in");
      var file = new FileSystemFile(FileSystemLocation.Parse(path, isDirectory: false, PathFlavors.Current));

      Assert.Equal("in", file.TextSync());
      file.Rename("out.txt");
      Assert.True(file.Exists);
      file.Delete();
      Assert.False(File.Exists(path));
    }
    finally
    {
      Directory.Delete(raw, recursive: true);
    }
  }
}
