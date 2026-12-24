using Xunit;

namespace ExpoFileSystemDotnet.Tests;

public sealed class FileSystemRelocationTests
{
  private static FileSystemFile NewFile(string path) =>
      new(FileSystemLocation.Parse(path, isDirectory: false, PathFlavors.Current));

  private static FileSystemDirectory NewDirectory(string path) =>
      new(FileSystemLocation.Parse(path, isDirectory: true, PathFlavors.Current));

  // Every entry under root as "relative path=contents" (directories as "relative path/"), so a
  // test can assert that a failed call changed nothing.
  private static string[] Tree(string root) =>
      Directory
          .EnumerateFileSystemEntries(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
          .Select(path =>
          {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            return Directory.Exists(path) ? relative + "/" : relative + "=" + File.ReadAllText(path);
          })
          .Order(StringComparer.Ordinal)
          .ToArray();

  private static string Write(string path, string contents)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, contents);
    return path;
  }

  [Fact]
  public void FileIntoAnExistingDirectory()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var source = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    var directory = NewDirectory(Path.Combine(temp.Path, "d"));
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));

    source.CopySync(directory);
    Assert.Equal(new[] { "a.txt=A", "d/", "d/a.txt=A" }, Tree(temp.Path));

    source.MoveSync(directory, new RelocationOptions(Overwrite: true));
    Assert.Equal(new[] { "d/", "d/a.txt=A" }, Tree(temp.Path));
    Assert.Equal(directory.Uri + "a.txt", source.Uri);
  }

  [Fact]
  public void FileOntoAFile()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var source = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    var target = NewFile(Path.Combine(temp.Path, "b.txt"));

    source.CopySync(target);
    Assert.Equal(new[] { "a.txt=A", "b.txt=A" }, Tree(temp.Path));

    var moved = NewFile(Path.Combine(temp.Path, "c.txt"));
    source.MoveSync(moved);
    Assert.Equal(new[] { "b.txt=A", "c.txt=A" }, Tree(temp.Path));
    Assert.Equal(moved.Uri, source.Uri);
  }

  [Fact]
  public void DirectoryIntoAnExistingAndAMissingDirectory()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "nested", "n.txt"), "N");
    var hidden = Write(Path.Combine(temp.Path, "s", ".hidden"), "H");
    if (OperatingSystem.IsWindows())
    {
      File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
    }
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));
    var source = NewDirectory(Path.Combine(temp.Path, "s"));

    source.CopySync(NewDirectory(Path.Combine(temp.Path, "d")));
    source.CopySync(NewDirectory(Path.Combine(temp.Path, "n")));

    Assert.Equal(Tree(Path.Combine(temp.Path, "s")), Tree(Path.Combine(temp.Path, "d", "s")));
    Assert.Equal(Tree(Path.Combine(temp.Path, "s")), Tree(Path.Combine(temp.Path, "n")));
    Assert.Equal(new[] { ".hidden=H", "nested/", "nested/n.txt=N" }, Tree(Path.Combine(temp.Path, "n")));

    var target = NewDirectory(Path.Combine(temp.Path, "m"));
    source.MoveSync(target);
    Assert.Equal(target.Uri, source.Uri);
    Assert.False(Directory.Exists(Path.Combine(temp.Path, "s")));
    Assert.Equal(new[] { ".hidden=H", "nested/", "nested/n.txt=N" }, Tree(Path.Combine(temp.Path, "m")));
  }

  [Fact]
  public void PreconditionsFailInOrderWithoutSideEffects()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    Write(Path.Combine(temp.Path, "s", "x.txt"), "X");
    var directory = NewDirectory(Path.Combine(temp.Path, "s"));
    var existing = NewFile(Write(Path.Combine(temp.Path, "b.txt"), "B"));
    var before = Tree(temp.Path);

    void Fails<T>(string code, Action action)
        where T : FileSystemException
    {
      var error = Assert.Throws<T>(action);
      Assert.Equal(code, error.Code);
      Assert.Equal(before, Tree(temp.Path));
    }

    Fails<DestinationDoesNotExistException>(
        "ERR_DESTINATION_DOES_NOT_EXIST",
        () => file.CopySync(NewDirectory(Path.Combine(temp.Path, "missing"))));
    Fails<DestinationDoesNotExistException>(
        "ERR_DESTINATION_DOES_NOT_EXIST",
        () => file.CopySync(NewFile(Path.Combine(temp.Path, "missing", "c.txt"))));
    Fails<DestinationDoesNotExistException>(
        "ERR_DESTINATION_DOES_NOT_EXIST",
        () => directory.CopySync(NewDirectory(Path.Combine(temp.Path, "missing", "deeper"))));
    Fails<CopyOrMoveDirectoryToFileException>(
        "ERR_COPY_OR_MOVE_DIRECTORY_TO_FILE",
        () => directory.CopySync(NewFile(Path.Combine(temp.Path, "c.txt"))));
    Fails<DestinationAlreadyExistsException>(
        "ERR_DESTINATION_ALREADY_EXISTS",
        () => file.CopySync(existing));
    Fails<DestinationAlreadyExistsException>(
        "ERR_DESTINATION_ALREADY_EXISTS",
        () => file.MoveSync(existing));
    Fails<UnableToCopyException>(
        "ERR_UNABLE_TO_COPY",
        () => directory.CopySync(NewDirectory(Path.Combine(temp.Path, "s"))));
    Fails<UnableToMoveException>(
        "ERR_UNABLE_TO_MOVE",
        () => directory.MoveSync(NewDirectory(Path.Combine(temp.Path, "s", "inner"))));
    Fails<UnableToCopyException>("ERR_UNABLE_TO_COPY", () => file.CopySync(file));
    Fails<UnableToCopyException>(
        "ERR_UNABLE_TO_COPY",
        () => file.CopySync(file, new RelocationOptions(Overwrite: true)));
    Fails<UnableToMoveException>(
        "ERR_UNABLE_TO_MOVE",
        () => file.MoveSync(NewFile(Path.Combine(temp.Path, "a.txt")), new RelocationOptions(Overwrite: true)));

    var nested = Assert.Throws<UnableToCopyException>(
        () => directory.CopySync(NewDirectory(Path.Combine(temp.Path, "s"))));
    Assert.Equal("Unable to copy file or directory: destination is inside the source", nested.Message);
    var same = Assert.Throws<UnableToCopyException>(() => file.CopySync(file, new RelocationOptions(Overwrite: true)));
    Assert.Equal("Unable to copy file or directory: source and destination are the same", same.Message);

    var missing = NewFile(Path.Combine(temp.Path, "gone.txt"));
    Assert.Throws<FileNotFoundException>(
        () => missing.CopySync(existing, new RelocationOptions(Overwrite: true)));
    Assert.Equal(before, Tree(temp.Path));
    Assert.Throws<DirectoryNotFoundException>(
        () => NewDirectory(Path.Combine(temp.Path, "nope")).CopySync(NewDirectory(Path.Combine(temp.Path, "s"))));
    Assert.Equal(before, Tree(temp.Path));
  }

  [Fact]
  public void OverwriteReplacesAnEntryOfEitherType()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    Write(Path.Combine(temp.Path, "d", "a.txt", "deep.txt"), "D");
    Write(Path.Combine(temp.Path, "s", "x.txt"), "X");
    Write(Path.Combine(temp.Path, "t", "s"), "file in the way");

    file.CopySync(NewDirectory(Path.Combine(temp.Path, "d")), new RelocationOptions(Overwrite: true));
    NewDirectory(Path.Combine(temp.Path, "s")).CopySync(
        NewDirectory(Path.Combine(temp.Path, "t")),
        new RelocationOptions(Overwrite: true));

    Assert.Equal(
        new[] { "a.txt=A", "d/", "d/a.txt=A", "s/", "s/x.txt=X", "t/", "t/s/", "t/s/x.txt=X" },
        Tree(temp.Path));
  }

  [Fact]
  public void TypeAndPermissionAreCheckedFirst()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Directory.CreateDirectory(Path.Combine(temp.Path, "folder"));
    var notAFile = NewFile(Path.Combine(temp.Path, "folder"));
    var file = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    var notADirectory = NewDirectory(Path.Combine(temp.Path, "a.txt"));

    Assert.Throws<InvalidTypeFileException>(() => notAFile.CopySync(NewDirectory(temp.Path)));
    Assert.Throws<InvalidTypeDirectoryException>(() => file.CopySync(notADirectory));

    using var bundle = FileSystemRoots.OverrideBundleForTests(Path.Combine(temp.Path, "folder"));
    var bundled = NewDirectory(Path.Combine(temp.Path, "folder"));
    var copyError = Assert.Throws<MissingPermissionException>(() => notAFile.CopySync(bundled));
    Assert.Equal($"Missing permission for uri: {bundled.Uri}", copyError.Message);
    var moveError = Assert.Throws<MissingPermissionException>(() => notAFile.MoveSync(NewDirectory(temp.Path)));
    Assert.Equal($"Missing permission for uri: {notAFile.Uri}", moveError.Message);
  }

  // The bundle root is a child of the destination, so the resolved target is the bundle itself.
  [Theory]
  [InlineData(false, false)]
  [InlineData(false, true)]
  [InlineData(true, false)]
  [InlineData(true, true)]
  public void OverwriteNeverReplacesTheBundleThroughItsParent(bool isDirectory, bool move)
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "app", "bundle.txt"), "BUNDLE");
    var sourcePath = Path.Combine(temp.Path, "out", "app");
    if (isDirectory)
    {
      Write(Path.Combine(sourcePath, "x.txt"), "X");
    }
    else
    {
      Write(sourcePath, "X");
    }
    using var bundle = FileSystemRoots.OverrideBundleForTests(Path.Combine(temp.Path, "app"));
    FileSystemPath source = isDirectory ? NewDirectory(sourcePath) : NewFile(sourcePath);
    var destination = NewDirectory(temp.Path);
    var before = Tree(temp.Path);

    var options = new RelocationOptions(Overwrite: true);
    var error = Assert.Throws<MissingPermissionException>(
        () =>
        {
          if (isDirectory)
          {
            var directory = (FileSystemDirectory)source;
            if (move) directory.MoveSync(destination, options); else directory.CopySync(destination, options);
          }
          else
          {
            var file = (FileSystemFile)source;
            if (move) file.MoveSync(destination, options); else file.CopySync(destination, options);
          }
        });

    var targetUri = isDirectory ? NewDirectory(Path.Combine(temp.Path, "app")).Uri : NewFile(Path.Combine(temp.Path, "app")).Uri;
    Assert.Equal($"Missing permission for uri: {targetUri}", error.Message);
    Assert.Equal(before, Tree(temp.Path));
  }

  [Fact]
  public void CaseOnlyMoveRenamesInPlaceOnACaseInsensitiveVolume()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var path = Write(Path.Combine(temp.Path, "a.txt"), "A");
    var caseInsensitive = File.Exists(Path.Combine(temp.Path, "A.TXT"));
    var file = NewFile(path);
    var renamed = NewFile(Path.Combine(temp.Path, "A.txt"));

    if (!caseInsensitive)
    {
      // On a case-sensitive volume, A.txt is another item, so the move is an ordinary move.
      file.MoveSync(renamed);
      Assert.Equal(new[] { "A.txt=A" }, Tree(temp.Path));
      return;
    }

    file.MoveSync(renamed);

    Assert.Equal(new[] { "A.txt=A" }, Tree(temp.Path));
    Assert.Equal(renamed.Uri, file.Uri);
  }

  // The target differs from the source path only in the letter case of a parent, so the stored
  // name is already right and nothing is renamed.
  [Fact]
  public void DirectoryMoveThroughAParentInOtherCaseChangesNothingOnDisk()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "d", "s", "n.txt"), "N");
    Assert.SkipUnless(
        Directory.Exists(Path.Combine(temp.Path, "D")),
        "On a case-sensitive volume, D is another directory.");
    var source = NewDirectory(Path.Combine(temp.Path, "d", "s"));
    var destination = NewDirectory(Path.Combine(temp.Path, "D"));

    // The open file blocks a rename of its directory on Windows, also one to a temporary name and back.
    using (FileLocks.BlockDelete(Path.Combine(temp.Path, "d", "s", "n.txt")))
    {
      source.MoveSync(destination);
    }

    Assert.Equal(new[] { "d/", "d/s/", "d/s/n.txt=N" }, Tree(temp.Path));
    Assert.Equal(NewDirectory(Path.Combine(temp.Path, "D", "s")).Uri, source.Uri);
  }

  [Fact]
  public void DirectoryMoveRenamesAStoredNameInOtherCase()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "d", "s", "n.txt"), "N");
    Assert.SkipUnless(
        Directory.Exists(Path.Combine(temp.Path, "D")),
        "On a case-sensitive volume, D is another directory.");
    var source = NewDirectory(Path.Combine(temp.Path, "d", "S"));
    var destination = NewDirectory(Path.Combine(temp.Path, "D"));

    source.MoveSync(destination);

    Assert.Equal(new[] { "d/", "d/S/", "d/S/n.txt=N" }, Tree(temp.Path));
    Assert.Equal(source.Uri, NewDirectory(Path.Combine(temp.Path, "D", "S")).Uri);
  }

  // Asserts that copy and move with overwrite fail with the given message and change nothing.
  private static void AssertRejectedWithOverwrite(
      FileSystemPath source,
      FileSystemDirectory destination,
      string root,
      string reason)
  {
    var before = Tree(root);
    var overwrite = new RelocationOptions(Overwrite: true);

    var copyError = Assert.Throws<UnableToCopyException>(() => Copy(source, destination, overwrite));
    Assert.Equal("ERR_UNABLE_TO_COPY", copyError.Code);
    Assert.Equal($"Unable to copy file or directory: {reason}", copyError.Message);
    Assert.Equal(before, Tree(root));

    var moveError = Assert.Throws<UnableToMoveException>(() => Move(source, destination, overwrite));
    Assert.Equal("ERR_UNABLE_TO_MOVE", moveError.Code);
    Assert.Equal($"Unable to move file or directory: {reason}", moveError.Message);
    Assert.Equal(before, Tree(root));
  }

  private static void Copy(FileSystemPath source, FileSystemDirectory destination, RelocationOptions options)
  {
    if (source is FileSystemFile file)
    {
      file.CopySync(destination, options);
    }
    else
    {
      ((FileSystemDirectory)source).CopySync(destination, options);
    }
  }

  private static void Move(FileSystemPath source, FileSystemDirectory destination, RelocationOptions options)
  {
    if (source is FileSystemFile file)
    {
      file.MoveSync(destination, options);
    }
    else
    {
      ((FileSystemDirectory)source).MoveSync(destination, options);
    }
  }

  [Fact]
  public void OverwriteNeverDeletesASourceInsideTheTarget()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    // Directory a/c/c resolves into a/c, and file a/f/f into the directory a/f. Each target holds the source.
    Write(Path.Combine(temp.Path, "a", "c", "c", "n.txt"), "N");
    Write(Path.Combine(temp.Path, "a", "f", "f"), "F");
    var destination = NewDirectory(Path.Combine(temp.Path, "a"));

    AssertRejectedWithOverwrite(
        NewDirectory(Path.Combine(temp.Path, "a", "c", "c")), destination, temp.Path, "destination contains the source");
    AssertRejectedWithOverwrite(
        NewFile(Path.Combine(temp.Path, "a", "f", "f")), destination, temp.Path, "destination contains the source");
  }

  [Fact]
  public void OverwriteStillReplacesATargetWhenOnlyTheDestinationHoldsTheSource()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    // The destination a/ contains the source a/b/f, but the target a/f does not.
    Write(Path.Combine(temp.Path, "a", "f"), "old");
    Write(Path.Combine(temp.Path, "a", "b", "f"), "F");

    NewFile(Path.Combine(temp.Path, "a", "b", "f"))
        .MoveSync(NewDirectory(Path.Combine(temp.Path, "a")), new RelocationOptions(Overwrite: true));

    Assert.Equal(new[] { "a/", "a/b/", "a/f=F" }, Tree(temp.Path));
  }

  [Fact]
  public void OverwriteComparesWholePathSegments()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    // The target a/c is not a parent of a/cc/c, though its path is a prefix of the source path.
    Write(Path.Combine(temp.Path, "a", "c", "old.txt"), "old");
    Write(Path.Combine(temp.Path, "a", "cc", "c", "n.txt"), "N");

    NewDirectory(Path.Combine(temp.Path, "a", "cc", "c"))
        .MoveSync(NewDirectory(Path.Combine(temp.Path, "a")), new RelocationOptions(Overwrite: true));

    Assert.Equal(new[] { "a/", "a/c/", "a/c/n.txt=N", "a/cc/" }, Tree(temp.Path));
  }

  [Fact]
  public void OverwriteNeverDeletesASourceReachedThroughALink()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "a", "s", "n.txt"), "N");
    Write(Path.Combine(temp.Path, "a", "c", "c", "m.txt"), "M");
    Write(Path.Combine(temp.Path, "a", "c", "f"), "F");
    Directory.CreateDirectory(Path.Combine(temp.Path, "links"));
    SymbolicLinks.CreateDirectoryOrSkip(Path.Combine(temp.Path, "links", "up"), Path.Combine(temp.Path, "a"));
    var up = NewDirectory(Path.Combine(temp.Path, "links", "up"));

    // links/up/s is a/s, the source itself.
    AssertRejectedWithOverwrite(
        NewDirectory(Path.Combine(temp.Path, "a", "s")), up, temp.Path, "source and destination are the same");
    // links/up/c is a/c, which contains the sources a/c/c and a/c/f.
    AssertRejectedWithOverwrite(
        NewDirectory(Path.Combine(temp.Path, "a", "c", "c")), up, temp.Path, "destination contains the source");
    AssertRejectedWithOverwrite(
        NewFile(Path.Combine(temp.Path, "a", "c", "f")),
        NewDirectory(Path.Combine(temp.Path, "links", "up", "c")),
        temp.Path,
        "source and destination are the same");
  }

  [Fact]
  public void OverwriteRemovesALinkTargetWithoutFollowingIt()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "a", "s", "n.txt"), "N");
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));
    SymbolicLinks.CreateDirectoryOrSkip(Path.Combine(temp.Path, "d", "s"), Path.Combine(temp.Path, "a"));

    // The target d/s is a link to the directory that holds the source. Only the link goes.
    NewDirectory(Path.Combine(temp.Path, "a", "s"))
        .CopySync(NewDirectory(Path.Combine(temp.Path, "d")), new RelocationOptions(Overwrite: true));

    Assert.Null(new DirectoryInfo(Path.Combine(temp.Path, "d", "s")).LinkTarget);
    Assert.Equal("N", File.ReadAllText(Path.Combine(temp.Path, "a", "s", "n.txt")));
    Assert.Equal("N", File.ReadAllText(Path.Combine(temp.Path, "d", "s", "n.txt")));
  }

  [Fact]
  public void SameItemComparesStoredNames()
  {
    using var temp = new TemporaryDirectory();
    var stored = Write(Path.Combine(temp.Path, "Dir", "a.txt"), "A");
    var other = Path.Combine(temp.Path, "dir", "A.txt");
    var caseInsensitive = File.Exists(other);
    if (!caseInsensitive)
    {
      // IsSameItem compares existing entries. On a case-sensitive volume this is a second item.
      Write(other, "B");
    }

    Assert.True(FileSystemRelocation.IsSameItem(stored, stored));
    Assert.False(FileSystemRelocation.IsSameItem(stored, Path.Combine(temp.Path, "Dir", "b.txt")));
    Assert.Equal(caseInsensitive, FileSystemRelocation.IsSameItem(stored, other));
  }

  [Fact]
  public void SymbolicLinksAreCopiedAsLinks()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var outside = Write(Path.Combine(temp.Path, "outside.txt"), "O");
    Directory.CreateDirectory(Path.Combine(temp.Path, "outsideDir"));
    Directory.CreateDirectory(Path.Combine(temp.Path, "s"));
    SymbolicLinks.CreateFileOrSkip(Path.Combine(temp.Path, "s", "file-link"), outside);
    SymbolicLinks.CreateDirectoryOrSkip(Path.Combine(temp.Path, "s", "dir-link"), Path.Combine(temp.Path, "outsideDir"));

    NewDirectory(Path.Combine(temp.Path, "s")).CopySync(NewDirectory(Path.Combine(temp.Path, "c")));

    Assert.Equal(outside, new FileInfo(Path.Combine(temp.Path, "c", "file-link")).LinkTarget);
    Assert.Equal(
        Path.Combine(temp.Path, "outsideDir"),
        new DirectoryInfo(Path.Combine(temp.Path, "c", "dir-link")).LinkTarget);
    Assert.Equal("O", File.ReadAllText(outside));
  }

  [Fact]
  public void FailedDirectoryCopyRemovesWhatItCreated()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "a.txt"), "A");
    var locked = Write(Path.Combine(temp.Path, "s", "z", "locked.txt"), "L");
    var before = Tree(Path.Combine(temp.Path, "s"));
    var source = NewDirectory(Path.Combine(temp.Path, "s"));

    Exception error;
    using (FileLocks.BlockRead(locked))
    {
      error = Assert.ThrowsAny<Exception>(() => source.CopySync(NewDirectory(Path.Combine(temp.Path, "c"))));
    }

    Assert.True(error is IOException or UnauthorizedAccessException, error.GetType().FullName);
    Assert.False(Directory.Exists(Path.Combine(temp.Path, "c")));
    Assert.Equal(before, Tree(Path.Combine(temp.Path, "s")));
  }

  // A target that another writer creates after the precondition checks is not ours to delete.
  [Fact]
  public void FailedFallbackCopyKeepsADirectoryAnotherWriterCreated()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "x.txt"), "SOURCE");
    var foreign = Path.Combine(temp.Path, "m", "x.txt");
    var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "s"), isDirectory: true, PathFlavors.Current);
    var destination = FileSystemLocation.Parse(Path.Combine(temp.Path, "m"), isDirectory: true, PathFlavors.Current);

    var error = Assert.Throws<DestinationAlreadyExistsException>(
        () => FileSystemRelocation.Move(
            source,
            destination,
            overwrite: false,
            (_, target) =>
            {
              Write(foreign, "FOREIGN");
              return false;
            }));

    Assert.Equal("ERR_DESTINATION_ALREADY_EXISTS", error.Code);
    Assert.Equal(new[] { "x.txt=FOREIGN" }, Tree(Path.Combine(temp.Path, "m")));
    Assert.Equal(new[] { "x.txt=SOURCE" }, Tree(Path.Combine(temp.Path, "s")));
  }

  [Fact]
  public void FileCopyKeepsATargetThatAppearedAfterTheChecks()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "a.txt"), "SOURCE");
    var foreign = Write(Path.Combine(temp.Path, "b.txt"), "FOREIGN");
    var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "a.txt"), isDirectory: false, PathFlavors.Current);
    var target = FileSystemLocation.Parse(foreign, isDirectory: false, PathFlavors.Current);

    Assert.Throws<DestinationAlreadyExistsException>(() => FileSystemRelocation.CopyEntry(source, target));

    Assert.Equal(new[] { "a.txt=SOURCE", "b.txt=FOREIGN" }, Tree(temp.Path));
  }

  // On Windows the read-only attribute blocks File.Delete and Directory.Delete, and File.Copy copies
  // it. On macOS and Linux the attribute removes the write bits, which does not block a delete,
  // so these three tests guard Windows only.
  private static string WriteReadOnly(string path, string contents)
  {
    Write(path, contents);
    File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
    return path;
  }

  [Fact]
  public void OverwriteDeletesReadOnlyEntries()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "x.txt"), "X");
    WriteReadOnly(Path.Combine(temp.Path, "t", "s", "old.txt"), "OLD");
    WriteReadOnly(Path.Combine(temp.Path, "t", "s", "deep", "older.txt"), "OLDER");
    var file = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    WriteReadOnly(Path.Combine(temp.Path, "d", "a.txt"), "OLD");

    NewDirectory(Path.Combine(temp.Path, "s")).CopySync(
        NewDirectory(Path.Combine(temp.Path, "t")),
        new RelocationOptions(Overwrite: true));
    file.CopySync(NewDirectory(Path.Combine(temp.Path, "d")), new RelocationOptions(Overwrite: true));

    Assert.Equal(new[] { "x.txt=X" }, Tree(Path.Combine(temp.Path, "t", "s")));
    Assert.Equal(new[] { "a.txt=A" }, Tree(Path.Combine(temp.Path, "d")));
  }

  [Fact]
  public void FailedDirectoryCopyRemovesReadOnlyFilesItCopied()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    WriteReadOnly(Path.Combine(temp.Path, "s", "a.txt"), "A");
    var locked = Write(Path.Combine(temp.Path, "s", "z", "locked.txt"), "L");
    var source = NewDirectory(Path.Combine(temp.Path, "s"));

    using (FileLocks.BlockRead(locked))
    {
      Assert.ThrowsAny<Exception>(() => source.CopySync(NewDirectory(Path.Combine(temp.Path, "c"))));
    }

    Assert.False(Directory.Exists(Path.Combine(temp.Path, "c")));
  }

  [Fact]
  public void FallbackMoveDeletesAReadOnlySource()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    WriteReadOnly(Path.Combine(temp.Path, "s", "nested", "n.txt"), "N");
    var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "s"), isDirectory: true, PathFlavors.Current);
    var destination = FileSystemLocation.Parse(Path.Combine(temp.Path, "m"), isDirectory: true, PathFlavors.Current);

    FileSystemRelocation.Move(source, destination, overwrite: false, (_, _) => false);

    Assert.False(Directory.Exists(Path.Combine(temp.Path, "s")));
    Assert.Equal(new[] { "m/", "m/nested/", "m/nested/n.txt=N" }, Tree(temp.Path));
  }

  [Fact]
  public void DirectoryMoveToAnotherVolumeCopiesThenDeletes()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "nested", "n.txt"), "N");
    var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "s"), isDirectory: true, PathFlavors.Current);
    var destination = FileSystemLocation.Parse(Path.Combine(temp.Path, "m"), isDirectory: true, PathFlavors.Current);

    var moved = FileSystemRelocation.Move(source, destination, overwrite: false, (_, _) => false);

    Assert.Equal(destination.Uri, moved.Uri);
    Assert.Equal(new[] { "m/", "m/nested/", "m/nested/n.txt=N" }, Tree(temp.Path));
  }

  // The other fallback tests inject the move step. This one runs the default step between two real
  // volumes, so it needs the test output and the temporary directory on different ones.
  [Fact]
  public void DirectoryMovesBetweenTwoRealVolumes()
  {
    Assert.SkipWhen(
        string.Equals(
            Path.GetPathRoot(AppContext.BaseDirectory),
            Path.GetPathRoot(Path.GetTempPath()),
            StringComparison.OrdinalIgnoreCase),
        "The test output and the temporary directory are on one volume.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    using var other = new TemporaryDirectory(AppContext.BaseDirectory);
    // The test output is the real bundle, which refuses a move into it.
    using var bundle = FileSystemRoots.OverrideBundleForTests(Path.Combine(temp.Path, "app"));
    Write(Path.Combine(temp.Path, "s", "nested", "n.txt"), "N");
    var source = NewDirectory(Path.Combine(temp.Path, "s"));

    source.MoveSync(NewDirectory(other.Path));

    Assert.Empty(Tree(temp.Path));
    Assert.Equal(new[] { "s/", "s/nested/", "s/nested/n.txt=N" }, Tree(other.Path));
    Assert.Equal(NewDirectory(Path.Combine(other.Path, "s")).Uri, source.Uri);
  }

  [Fact]
  public void FailedFallbackCopyKeepsTheSource()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "a.txt"), "A");
    var locked = Write(Path.Combine(temp.Path, "s", "z", "locked.txt"), "L");
    var before = Tree(Path.Combine(temp.Path, "s"));
    var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "s"), isDirectory: true, PathFlavors.Current);
    var destination = FileSystemLocation.Parse(Path.Combine(temp.Path, "m"), isDirectory: true, PathFlavors.Current);

    Exception error;
    using (FileLocks.BlockRead(locked))
    {
      error = Assert.ThrowsAny<Exception>(
          () => FileSystemRelocation.Move(source, destination, overwrite: false, (_, _) => false));
    }

    Assert.True(error is IOException or UnauthorizedAccessException, error.GetType().FullName);
    Assert.False(Directory.Exists(Path.Combine(temp.Path, "m")));
    Assert.Equal(before, Tree(Path.Combine(temp.Path, "s")));
  }

  // The default move step falls back to copy and delete only for another volume. Any other
  // failure of Directory.Move propagates, and nothing is copied.
  [Fact]
  public void SameVolumeMoveFailurePropagates()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = Write(Path.Combine(temp.Path, "s", "a.txt"), "A");
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));
    var source = NewDirectory(Path.Combine(temp.Path, "s"));
    var uri = source.Uri;

    Exception error;
    using (FileLocks.BlockDelete(file))
    {
      error = Assert.ThrowsAny<Exception>(() => source.MoveSync(NewDirectory(Path.Combine(temp.Path, "d"))));
    }

    Assert.True(error is IOException or UnauthorizedAccessException, error.GetType().FullName);
    Assert.Equal(uri, source.Uri);
    Assert.Equal(new[] { "d/", "s/", "s/a.txt=A" }, Tree(temp.Path));
  }

  [Fact]
  public void SourceDeleteFailureAfterAFullCopyKeepsTheTarget()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "a.txt"), "A");
    var stuck = Write(Path.Combine(temp.Path, "s", "z", "stuck.txt"), "S");
    var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "s"), isDirectory: true, PathFlavors.Current);
    var destination = FileSystemLocation.Parse(Path.Combine(temp.Path, "m"), isDirectory: true, PathFlavors.Current);

    UnableToMoveException error;
    using (FileLocks.BlockDelete(stuck))
    {
      error = Assert.Throws<UnableToMoveException>(
          () => FileSystemRelocation.Move(source, destination, overwrite: false, (_, _) => false));
    }

    Assert.Equal("Unable to move file or directory: Failed to delete source after move", error.Message);
    Assert.Equal(new[] { "a.txt=A", "z/", "z/stuck.txt=S" }, Tree(Path.Combine(temp.Path, "m")));
    Assert.True(File.Exists(stuck));
  }

  [Fact]
  public async Task AsyncFormsHonorOverwriteAndUpdateTheUri()
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));
    var directory = NewDirectory(Path.Combine(temp.Path, "d"));

    await file.Copy(directory);
    await Assert.ThrowsAsync<DestinationAlreadyExistsException>(() => file.Copy(directory));
    File.WriteAllText(Path.Combine(temp.Path, "d", "a.txt"), "old");
    await file.Copy(directory, new RelocationOptions(Overwrite: true));
    Assert.Equal(new[] { "a.txt=A", "d/", "d/a.txt=A" }, Tree(temp.Path));
    await file.Move(directory, new RelocationOptions(Overwrite: true));

    Assert.Equal(directory.Uri + "a.txt", file.Uri);
    Assert.Equal(new[] { "d/", "d/a.txt=A" }, Tree(temp.Path));
    var error = await Assert.ThrowsAsync<DestinationDoesNotExistException>(
        () => file.Move(NewDirectory(Path.Combine(temp.Path, "missing"))));
    Assert.Equal(directory.Uri + "a.txt", file.Uri);
    Assert.Equal("ERR_DESTINATION_DOES_NOT_EXIST", error.Code);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task AsyncFormsUseTheLocationsCapturedAtTheCall(bool move)
  {
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var file = NewFile(Write(Path.Combine(temp.Path, "a.txt"), "A"));
    Directory.CreateDirectory(Path.Combine(temp.Path, "d"));
    var directory = NewDirectory(Path.Combine(temp.Path, "d"));
    using var release = new ManualResetEventSlim();
    // These keep every pool thread busy, so the operation starts only after the rename. The tests of
    // this assembly do not run in parallel, so no other test waits for a pool thread.
    var blockers = Enumerable
        .Range(0, Environment.ProcessorCount * 4)
        .Select(_ => Task.Run(() => release.Wait()))
        .ToArray();

    Task pending;
    try
    {
      pending = move ? file.Move(directory) : file.Copy(directory);
      directory.Rename("e");
    }
    finally
    {
      release.Set();
      await Task.WhenAll(blockers);
    }

    await Assert.ThrowsAsync<DestinationDoesNotExistException>(() => pending);
    Assert.Equal(new[] { "a.txt=A", "e/" }, Tree(temp.Path));
  }

  // From a network share, Windows would copy the entry into the device without an error, and a move
  // would then delete the source. The name check does not depend on where the source is.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void ADirectoryCopyRefusesAnEntryWithADeviceName(bool move)
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Device names are a Windows rule.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Write(Path.Combine(temp.Path, "s", "a.txt"), "A");
    Directory.CreateDirectory(Path.Combine(temp.Path, "s", "z"));
    // The prefix turns off the Win32 name rules, so the entry really exists.
    var raw = @"\\?\" + Path.Combine(temp.Path, "s", "z", "NUL.txt");
    File.WriteAllText(raw, "data");
    try
    {
      var source = FileSystemLocation.Parse(Path.Combine(temp.Path, "s"), isDirectory: true, PathFlavors.Current);
      var destination = FileSystemLocation.Parse(Path.Combine(temp.Path, "m"), isDirectory: true, PathFlavors.Current);

      var error = Assert.Throws<InvalidNameException>(() =>
      {
        if (move)
        {
          FileSystemRelocation.Move(source, destination, overwrite: false, (_, _) => false);
        }
        else
        {
          FileSystemRelocation.Copy(source, destination, overwrite: false);
        }
      });

      Assert.Equal("Invalid file name: 'NUL.txt'", error.Message);
      Assert.False(Directory.Exists(destination.NativePath));
      Assert.Equal("data", File.ReadAllText(raw));
      Assert.True(File.Exists(Path.Combine(temp.Path, "s", "a.txt")));
    }
    finally
    {
      File.Delete(raw);
    }
  }

  [Fact]
  public void AnOverwriteKeepsTheTargetWhenTheSourceHoldsADeviceName()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Device names are a Windows rule.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    Directory.CreateDirectory(Path.Combine(temp.Path, "s", "z"));
    var old = Write(Path.Combine(temp.Path, "t", "s", "old.txt"), "O");
    // The prefix turns off the Win32 name rules, so the entry really exists.
    var raw = @"\\?\" + Path.Combine(temp.Path, "s", "z", "NUL.txt");
    var moved = @"\\?\" + Path.Combine(temp.Path, "t", "s", "z", "NUL.txt");
    File.WriteAllText(raw, "data");
    try
    {
      var source = NewDirectory(Path.Combine(temp.Path, "s"));
      var target = NewDirectory(Path.Combine(temp.Path, "t"));

      Assert.Throws<InvalidNameException>(() => source.CopySync(target, new RelocationOptions(Overwrite: true)));
      Assert.Equal("O", File.ReadAllText(old));
      Assert.Equal("data", File.ReadAllText(raw));

      // On one volume, a move renames the directory and does not touch its entries.
      source.MoveSync(target, new RelocationOptions(Overwrite: true));
      Assert.False(File.Exists(old));
      Assert.Equal("data", File.ReadAllText(moved));
    }
    finally
    {
      if (File.Exists(raw))
      {
        File.Delete(raw);
      }
      if (Directory.Exists(Path.Combine(temp.Path, "t", "s", "z")))
      {
        File.Delete(moved);
      }
    }
  }

  // The copy creates the link again and does not read the directory behind it.
  [Fact]
  public void AnOverwriteAcceptsALinkToADirectoryThatHoldsADeviceName()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Device names are a Windows rule.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var outside = Path.Combine(temp.Path, "outside");
    Directory.CreateDirectory(outside);
    Directory.CreateDirectory(Path.Combine(temp.Path, "s"));
    Write(Path.Combine(temp.Path, "t", "s", "old.txt"), "O");
    SymbolicLinks.CreateDirectoryOrSkip(Path.Combine(temp.Path, "s", "link"), outside);
    // The prefix turns off the Win32 name rules, so the entry really exists.
    var raw = @"\\?\" + Path.Combine(outside, "NUL.txt");
    File.WriteAllText(raw, "data");
    try
    {
      NewDirectory(Path.Combine(temp.Path, "s"))
          .CopySync(NewDirectory(Path.Combine(temp.Path, "t")), new RelocationOptions(Overwrite: true));

      var copied = Assert.Single(new DirectoryInfo(Path.Combine(temp.Path, "t", "s")).GetFileSystemInfos());
      Assert.Equal(outside, copied.LinkTarget);
    }
    finally
    {
      File.Delete(raw);
    }
  }

  // NTFS accepts a name that is not valid UTF-16. No location can name the entry, but a copy of its
  // directory keeps it.
  [Fact]
  public void ADirectoryCopyKeepsANameThatNoLocationAccepts()
  {
    Assert.SkipUnless(OperatingSystem.IsWindows(), "Other file systems refuse a lone surrogate.");
    using var platform = PlatformScope.Supported();
    using var temp = new TemporaryDirectory();
    var name = "x" + (char)0xD800 + ".txt";
    Write(Path.Combine(temp.Path, "s", name), "S");

    NewDirectory(Path.Combine(temp.Path, "s")).CopySync(NewDirectory(Path.Combine(temp.Path, "m")));

    Assert.Equal("S", File.ReadAllText(Path.Combine(temp.Path, "m", name)));
  }
}
