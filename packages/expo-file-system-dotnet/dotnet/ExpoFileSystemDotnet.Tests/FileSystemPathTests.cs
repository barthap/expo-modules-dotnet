using Xunit;

namespace ExpoFileSystemDotnet.Tests;

public sealed class FileSystemPathTests
{
  private static FileSystemFile NewFile(string path) =>
      new(FileSystemLocation.Parse(path, isDirectory: false, PathFlavors.Current));

  private static FileSystemDirectory NewDirectory(string path) =>
      new(FileSystemLocation.Parse(path, isDirectory: true, PathFlavors.Current));

  [Fact]
  public void FileCreateMakesEmptyFile()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = NewFile(Path.Combine(temp.Path, "a.txt"));

    file.Create();

    Assert.True(file.Exists);
    Assert.Equal(0, new FileInfo(Path.Combine(temp.Path, "a.txt")).Length);
  }

  [Fact]
  public void FileCreateWithoutOverwriteKeepsContents()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "a.txt");
    File.WriteAllText(path, "keep");
    var file = NewFile(path);

    var error = Assert.Throws<FileAlreadyExistsException>(() => file.Create());

    Assert.Equal("ERR_FILE_ALREADY_EXISTS", error.Code);
    Assert.Equal($"File '{file.Uri}' already exists", error.Message);
    Assert.Equal("keep", File.ReadAllText(path));
  }

  [Fact]
  public void FileCreateWithOverwriteTruncates()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "a.txt");
    File.WriteAllText(path, "old");

    NewFile(path).Create(new CreateOptions(Overwrite: true));

    Assert.Equal(string.Empty, File.ReadAllText(path));
  }

  [Fact]
  public void FileCreateNeedsIntermediatesForMissingParent()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "x", "y", "a.txt");

    var error = Assert.Throws<UnableToCreateException>(() => NewFile(path).Create());
    Assert.StartsWith("Unable to create file or directory: ", error.Message);
    Assert.Equal("ERR_UNABLE_TO_CREATE", error.Code);
    Assert.Null(error.InnerException);
    Assert.False(Directory.Exists(Path.Combine(temp.Path, "x")));

    NewFile(path).Create(new CreateOptions(Intermediates: true));
    Assert.True(File.Exists(path));
  }

  [Fact]
  public void DirectoryCreateRules()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "d");
    var directory = NewDirectory(path);

    directory.Create();
    File.WriteAllText(Path.Combine(path, "child.txt"), "x");

    var error = Assert.Throws<FileAlreadyExistsException>(() => directory.Create());
    Assert.Equal($"File '{directory.Uri}' already exists", error.Message);

    directory.Create(new CreateOptions(Idempotent: true));
    Assert.True(File.Exists(Path.Combine(path, "child.txt")));

    directory.Create(new CreateOptions(Overwrite: true));
    Assert.Empty(Directory.EnumerateFileSystemEntries(path));
  }

  [Fact]
  public void DirectoryCreateWithoutIntermediatesFailsForMissingParent()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "x", "d");

    var error = Assert.Throws<UnableToCreateException>(() => NewDirectory(path).Create());
    Assert.Equal("Unable to create file or directory: parent directory does not exist", error.Message);
    Assert.False(Directory.Exists(Path.Combine(temp.Path, "x")));

    NewDirectory(path).Create(new CreateOptions(Intermediates: true));
    Assert.True(Directory.Exists(path));
  }

  [Fact]
  public void TypeMismatchFailsBeforeSideEffects()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var dirPath = Path.Combine(temp.Path, "d");
    Directory.CreateDirectory(dirPath);
    var filePath = Path.Combine(temp.Path, "f");
    File.WriteAllText(filePath, "x");

    var fileError = Assert.Throws<InvalidTypeFileException>(() => NewFile(dirPath).Delete());
    Assert.Equal("ERR_INVALID_TYPE_FILE", fileError.Code);
    Assert.Equal("A folder with the same name already exists in the file location", fileError.Message);
    var dirError = Assert.Throws<InvalidTypeDirectoryException>(() => NewDirectory(filePath).Delete());
    Assert.Equal("ERR_INVALID_TYPE_DIRECTORY", dirError.Code);
    Assert.Equal("A file with the same name already exists in the directory location", dirError.Message);
    Assert.True(Directory.Exists(dirPath));
    Assert.True(File.Exists(filePath));
    Assert.False(NewFile(dirPath).Exists);
    Assert.False(NewDirectory(filePath).Exists);
  }

  [Fact]
  public void DeleteIsRecursiveAndRejectsMissing()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "d");
    Directory.CreateDirectory(Path.Combine(path, "nested"));
    File.WriteAllText(Path.Combine(path, "nested", "a.txt"), "x");

    NewDirectory(path).Delete();
    Assert.False(Directory.Exists(path));

    var error = Assert.Throws<UnableToDeleteException>(() => NewDirectory(path).Delete());
    Assert.Equal("ERR_UNABLE_TO_DELETE", error.Code);
    Assert.Equal("Unable to delete file or directory: path does not exist", error.Message);
  }

  [Fact]
  public void RenameUpdatesUriInPlace()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "a.txt");
    File.WriteAllText(path, "x");
    var file = NewFile(path);

    file.Rename("b.txt");

    Assert.EndsWith("/b.txt", file.Uri);
    Assert.True(File.Exists(Path.Combine(temp.Path, "b.txt")));
    Assert.False(File.Exists(path));
    Assert.Throws<InvalidNameException>(() => file.Rename("../c.txt"));
  }

  [Fact]
  public void BundleTreeIsReadOnly()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    using var bundle = FileSystemRoots.OverrideBundleForTests(temp.Path);
    var path = Path.Combine(temp.Path, "a.txt");
    File.WriteAllText(path, "x");
    var file = NewFile(path);

    var error = Assert.Throws<MissingPermissionException>(() => file.Delete());
    Assert.Equal("ERR_MISSING_PERMISSION", error.Code);
    Assert.Equal($"Missing permission for uri: {file.Uri}", error.Message);
    Assert.Throws<MissingPermissionException>(() => file.Rename("b.txt"));
    Assert.Throws<MissingPermissionException>(() => NewFile(Path.Combine(temp.Path, "n.txt")).Create());
    Assert.True(File.Exists(path));
    Assert.False(File.Exists(Path.Combine(temp.Path, "n.txt")));
  }

  [Fact]
  public void BundleDirectoriesAreReadOnly()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    using var bundle = FileSystemRoots.OverrideBundleForTests(temp.Path);
    var subPath = Path.Combine(temp.Path, "sub");
    var childPath = Path.Combine(subPath, "child.txt");
    Directory.CreateDirectory(subPath);
    File.WriteAllText(childPath, "x");

    void AssertDenied(string uri, Action action)
    {
      var error = Assert.Throws<MissingPermissionException>(action);
      Assert.Equal($"Missing permission for uri: {uri}", error.Message);
      Assert.True(File.Exists(childPath));
      Assert.Equal("x", File.ReadAllText(childPath));
    }

    var sub = NewDirectory(subPath);
    AssertDenied(sub.Uri, () => sub.Create(new CreateOptions(Overwrite: true)));
    AssertDenied(sub.Uri, () => sub.Delete());
    AssertDenied(sub.Uri, () => sub.Rename("other"));
    Assert.False(Directory.Exists(Path.Combine(temp.Path, "other")));

    var root = NewDirectory(temp.Path);
    AssertDenied(root.Uri, () => root.Delete());

    var child = NewFile(childPath);
    AssertDenied(child.Uri, () => child.Rename("renamed.txt"));
    Assert.False(File.Exists(Path.Combine(subPath, "renamed.txt")));

    var created = NewFile(Path.Combine(subPath, "new.txt"));
    AssertDenied(created.Uri, () => created.Create());
    Assert.False(File.Exists(Path.Combine(subPath, "new.txt")));
  }

  [Fact]
  public void FileCreateWithOverwriteReplacesSymlinkWithoutWritingThrough()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var target = Path.Combine(temp.Path, "target.txt");
    var link = Path.Combine(temp.Path, "link.txt");
    File.WriteAllText(target, "keep");
    var linked = true;
    try
    {
      File.CreateSymbolicLink(link, target);
    }
    catch (Exception error) when (error is UnauthorizedAccessException or IOException)
    {
      // Windows can need a privilege for symlinks; still assert the regular-file overwrite.
      linked = false;
      File.WriteAllText(link, "old");
    }

    NewFile(link).Create(new CreateOptions(Overwrite: true));

    Assert.Equal("keep", File.ReadAllText(target));
    var info = new FileInfo(link);
    Assert.Null(info.LinkTarget);
    Assert.Equal(0, info.Length);
    Assert.True(linked || OperatingSystem.IsWindows(), "symlinks must work off Windows");
  }

  [Fact]
  public void RenameOfARootFailsBeforeAnyIo()
  {
    using var platform = PlatformScope.Supported();
    var root = Path.GetPathRoot(Path.GetTempPath())!;

    var error = Assert.Throws<InvalidNameException>(() => NewDirectory(root).Rename("x"));
    Assert.Equal("Invalid file name: 'x'", error.Message);
  }

  [Fact]
  public void ValidatePathChecksTrailingSlash()
  {
    using var platform = PlatformScope.Supported();
    var root = Path.GetPathRoot(Path.GetTempPath())!;
    var error = Assert.Throws<WrongTypeException>(() => NewFile(root).ValidatePath());
    Assert.Equal("ERR_WRONG TYPE", error.Code);
    Assert.Equal("tried to create a file with a directory path", error.Message);
    NewDirectory(root).ValidatePath();
  }

  [Fact]
  public void CreateAndDeleteFailuresKeepTheReasonAndHaveNoCause()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var stuck = Path.Combine(temp.Path, "d", "z", "stuck.txt");
    Directory.CreateDirectory(Path.GetDirectoryName(stuck)!);
    File.WriteAllText(stuck, "S");
    var directory = NewDirectory(Path.Combine(temp.Path, "d"));
    var stuckFile = NewFile(stuck);

    UnableToCreateException createError;
    UnableToDeleteException deleteError;
    using (FileLocks.BlockDelete(stuck))
    {
      createError = Assert.Throws<UnableToCreateException>(
          () => directory.Create(new CreateOptions(Overwrite: true)));
      deleteError = Assert.Throws<UnableToDeleteException>(() => stuckFile.Delete());
    }

    Assert.Equal("ERR_UNABLE_TO_CREATE", createError.Code);
    Assert.StartsWith("Unable to create file or directory: ", createError.Message);
    Assert.True(createError.Message.Length > "Unable to create file or directory: ".Length);
    Assert.Null(createError.InnerException);
    Assert.Equal("ERR_UNABLE_TO_DELETE", deleteError.Code);
    Assert.StartsWith("Unable to delete file or directory: ", deleteError.Message);
    Assert.True(deleteError.Message.Length > "Unable to delete file or directory: ".Length);
    Assert.Null(deleteError.InnerException);
    Assert.True(File.Exists(stuck));
  }

  [Theory]
  [InlineData("NUL")]
  [InlineData("NUL.txt")]
  public void ADeviceNameNeverReplacesOrLosesAFile(string name)
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Device names are a Windows rule.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "c.txt");
    File.WriteAllText(path, "0123456789");
    var file = NewFile(path);
    var uri = file.Uri;
    var directory = NewDirectory(temp.Path);

    Assert.Throws<InvalidNameException>(() => file.Rename(name));
    Assert.Throws<InvalidNameException>(() => directory.CreateFile(name, null));
    Assert.Throws<InvalidNameException>(() => directory.CreateDirectory(name));
    Assert.Throws<InvalidLocationException>(() => new FileSystemFile(Path.Combine(temp.Path, name)));
    Assert.Throws<InvalidLocationException>(() => new FileSystemDirectory(directory.Uri + name));

    Assert.Equal(uri, file.Uri);
    Assert.Equal("0123456789", File.ReadAllText(path));
    Assert.Equal(path, Assert.Single(Directory.GetFileSystemEntries(temp.Path)));
  }

  private static string WriteReadOnly(string path)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, "old");
    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
    return path;
  }

  [Fact]
  public void DeleteRemovesReadOnlyFiles()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = WriteReadOnly(Path.Combine(temp.Path, "a.txt"));
    WriteReadOnly(Path.Combine(temp.Path, "d", "b.txt"));
    WriteReadOnly(Path.Combine(temp.Path, "d", "nested", "c.txt"));

    NewFile(file).Delete();
    NewDirectory(Path.Combine(temp.Path, "d")).Delete();

    Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
  }

  [Fact]
  public void CreateWithOverwriteReplacesAReadOnlyFile()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = WriteReadOnly(Path.Combine(temp.Path, "a.txt"));

    NewFile(path).Create(new CreateOptions(Overwrite: true));

    Assert.Equal("", File.ReadAllText(path));
    Assert.False(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
  }

  [Fact]
  public void CreateWithOverwriteReplacesATreeWithAReadOnlyFile()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "d");
    WriteReadOnly(Path.Combine(path, "nested", "c.txt"));

    NewDirectory(path).Create(new CreateOptions(Overwrite: true));

    Assert.Empty(Directory.GetFileSystemEntries(path));
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void ReadOnlyDirectoriesAreRemovedOnWindows(bool create)
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Elsewhere a directory without write permission keeps its entries.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Path.Combine(temp.Path, "d");
    var nested = Path.Combine(path, "nested");
    WriteReadOnly(Path.Combine(nested, "c.txt"));
    new DirectoryInfo(nested).Attributes |= FileAttributes.ReadOnly;
    new DirectoryInfo(path).Attributes |= FileAttributes.ReadOnly;

    if (create)
    {
      NewDirectory(path).Create(new CreateOptions(Overwrite: true));
      Assert.Empty(Directory.GetFileSystemEntries(path));
    }
    else
    {
      NewDirectory(path).Delete();
      Assert.False(Directory.Exists(path));
    }
  }

  [Fact]
  public void DeleteRemovesALinkAndKeepsItsReadOnlyTarget()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var target = WriteReadOnly(Path.Combine(temp.Path, "target", "t.txt"));
    var tree = Path.Combine(temp.Path, "tree");
    var link = Path.Combine(temp.Path, "link");
    Directory.CreateDirectory(tree);
    try
    {
      Directory.CreateSymbolicLink(Path.Combine(tree, "inner"), Path.GetDirectoryName(target)!);
      Directory.CreateSymbolicLink(link, Path.GetDirectoryName(target)!);
    }
    catch (IOException) when (OperatingSystem.IsWindows())
    {
      Assert.Skip("Windows needs developer mode or administrator rights for a symbolic link.");
    }
    if (OperatingSystem.IsWindows())
    {
      // The attribute of the link itself. Other systems would change the target.
      new DirectoryInfo(Path.Combine(tree, "inner")).Attributes |= FileAttributes.ReadOnly;
      new DirectoryInfo(link).Attributes |= FileAttributes.ReadOnly;
    }

    NewDirectory(tree).Delete();
    NewDirectory(link).Delete();

    Assert.False(Directory.Exists(tree));
    Assert.False(Directory.Exists(link));
    Assert.Equal("old", File.ReadAllText(target));
    Assert.True(File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly));
  }

  [Fact]
  public void RenameChangesOnlyTheLetterCase()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "A");
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));
    File.WriteAllText(Path.Combine(temp.Path, "d", "n.txt"), "N");
    var file = NewFile(Path.Combine(temp.Path, "a.txt"));
    var directory = NewDirectory(Path.Combine(temp.Path, "d"));

    file.Rename("A.txt");
    directory.Rename("D");

    Assert.Equal(
        new[] { "A.txt", "D" },
        Directory.GetFileSystemEntries(temp.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    Assert.EndsWith("/A.txt", file.Uri);
    Assert.EndsWith("/D/", directory.Uri);
    Assert.Equal("A", File.ReadAllText(Path.Combine(temp.Path, "A.txt")));
    Assert.Equal("N", File.ReadAllText(Path.Combine(temp.Path, "D", "n.txt")));
  }

  // A normal path to one of these entries opens a device or another entry, so the step that clears
  // the attribute must not use one.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void ATreeWithNamesThatNoLocationAcceptsIsRemoved(bool create)
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these names.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var outside = WriteReadOnly(Path.Combine(temp.Path, "outside", "a"));
    var path = Path.Combine(temp.Path, "d");
    var raw = @"\\?\" + path;
    Directory.CreateDirectory(Path.Combine(raw, "AUX"));
    File.WriteAllText(Path.Combine(raw, "AUX", "in.txt"), "in");
    WriteReadOnly(Path.Combine(raw, "CON"));
    WriteReadOnly(Path.Combine(raw, "NUL.txt"));
    WriteReadOnly(Path.Combine(raw, "end.", "a"));
    try
    {
      // A normal path to `end.\a` leads through this link to the file outside.
      Directory.CreateSymbolicLink(Path.Combine(path, "end"), Path.GetDirectoryName(outside)!);
    }
    catch (IOException)
    {
      // No right to create a link: the other entries still make the test useful.
    }

    if (create)
    {
      NewDirectory(path).Create(new CreateOptions(Overwrite: true));
      Assert.Empty(Directory.GetFileSystemEntries(path));
    }
    else
    {
      NewDirectory(path).Delete();
      Assert.False(Directory.Exists(path));
    }
    Assert.Equal("old", File.ReadAllText(outside));
    Assert.True(File.GetAttributes(outside).HasFlag(FileAttributes.ReadOnly));
  }
}
