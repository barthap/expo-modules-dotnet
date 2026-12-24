namespace ExpoFileSystemDotnet;

/// <summary>
/// Steps 3 to 7 of copy and move, then the file system work. The caller has checked permission and
/// type. A location with <see cref="FileSystemLocation.IsDirectory" /> set comes from a
/// <c>FileSystemDirectory</c>, any other from a <c>FileSystemFile</c>.
/// </summary>
internal static class FileSystemRelocation
{
  /// <summary>Moves a directory and returns <see langword="true" />, or returns <see langword="false" /> when the target is on another volume.</summary>
  internal delegate bool MoveDirectoryStep(string source, string target);

  private const int MaxLinkDepth = 40;

  private static readonly EnumerationOptions AllEntries = new()
  {
    AttributesToSkip = 0,
    IgnoreInaccessible = false,
    RecurseSubdirectories = false,
  };

  internal static void Copy(FileSystemLocation source, FileSystemLocation destination, bool overwrite)
  {
    var (target, _) = Prepare(source, destination, overwrite, move: false);
    CopyEntry(source, target);
  }

  /// <summary>Moves the source and returns the location it now has.</summary>
  internal static FileSystemLocation Move(
      FileSystemLocation source,
      FileSystemLocation destination,
      bool overwrite,
      MoveDirectoryStep? moveDirectory = null
  )
  {
    var (target, renameInPlace) = Prepare(source, destination, overwrite, move: true);
    if (renameInPlace)
    {
      // The same item in other letter case: rename it and delete nothing.
      RenameInPlace(source, target);
      return target;
    }
    if (!source.IsDirectory)
    {
      // File.Move copies and deletes by itself when the target is on another volume.
      File.Move(source.NativePath, target.NativePath);
      return target;
    }
    if (!(moveDirectory ?? TryMoveDirectory)(source.NativePath, target.NativePath))
    {
      CopyEntry(source, target);
      try
      {
        DeleteEntry(source.NativePath);
      }
      catch (Exception error) when (error is IOException or UnauthorizedAccessException)
      {
        throw new UnableToMoveException("Failed to delete source after move");
      }
    }
    return target;
  }

  /// <summary>Returns whether both paths are equal after each segment is replaced by the name its parent directory stores.</summary>
  /// <remarks>Both paths must exist.</remarks>
  internal static bool IsSameItem(string first, string second)
  {
    if (string.Equals(first, second, StringComparison.Ordinal))
    {
      return true;
    }
    // A stored name differs from a requested name only in letter case, so paths that differ in
    // more than case name different items.
    if (!string.Equals(first, second, StringComparison.OrdinalIgnoreCase))
    {
      return false;
    }
    var root = Path.GetPathRoot(first) ?? "";
    var firstSegments = first[root.Length..].Split(Path.DirectorySeparatorChar);
    var secondSegments = second[root.Length..].Split(Path.DirectorySeparatorChar);
    var parent = root;
    for (var i = 0; i < firstSegments.Length; i++)
    {
      if (
          !string.Equals(firstSegments[i], secondSegments[i], StringComparison.Ordinal)
          && !string.Equals(
              StoredName(parent, firstSegments[i]),
              StoredName(parent, secondSegments[i]),
              StringComparison.Ordinal
          )
      )
      {
        return false;
      }
      parent = Path.Join(parent, firstSegments[i]);
    }
    return true;
  }

  // Returns the target. RenameInPlace is true for a move that only changes letter case.
  private static (FileSystemLocation Target, bool RenameInPlace) Prepare(
      FileSystemLocation source,
      FileSystemLocation destination,
      bool overwrite,
      bool move
  )
  {
    var target = ResolveTarget(source, destination);
    // The destination was checked before. A destination outside the bundle can still resolve to a
    // target that is the bundle itself.
    FileSystemPath.EnsureWritable(target);
    var sourcePath = source.NativePath;
    if (source.IsDirectory ? !Directory.Exists(sourcePath) : !File.Exists(sourcePath))
    {
      throw source.IsDirectory
          ? new DirectoryNotFoundException($"Could not find a part of the path '{sourcePath}'.")
          : new FileNotFoundException($"Could not find file '{sourcePath}'.", sourcePath);
    }
    var targetPath = target.NativePath;
    var targetExists = File.Exists(targetPath) || Directory.Exists(targetPath);
    if (targetExists && IsSameItem(sourcePath, targetPath))
    {
      if (!move)
      {
        throw new UnableToCopyException("source and destination are the same");
      }
      if (string.Equals(source.Uri, target.Uri, StringComparison.Ordinal))
      {
        throw new UnableToMoveException("source and destination are the same");
      }
      return (target, true);
    }
    if (source.IsDirectory && target.IsWithin(source))
    {
      throw move
          ? new UnableToMoveException("destination is inside the source")
          : new UnableToCopyException("destination is inside the source");
    }
    if (targetExists)
    {
      if (!overwrite)
      {
        throw new DestinationAlreadyExistsException();
      }
      // Deleting the target must never delete the source: it must not be the target or inside it,
      // however links and letter case name the two paths.
      var resolvedSource = ResolveParents(sourcePath);
      var resolvedTarget = ResolveParents(targetPath);
      if (string.Equals(resolvedSource, resolvedTarget, StringComparison.Ordinal))
      {
        throw move
            ? new UnableToMoveException("source and destination are the same")
            : new UnableToCopyException("source and destination are the same");
      }
      if (resolvedSource.StartsWith(resolvedTarget + Path.DirectorySeparatorChar, StringComparison.Ordinal))
      {
        throw move
            ? new UnableToMoveException("destination contains the source")
            : new UnableToCopyException("destination contains the source");
      }
      // The copy checks each name again, but then the existing target is gone. A move on one volume
      // copies nothing.
      if (source.IsDirectory && (!move || !OnSameVolume(sourcePath, targetPath)))
      {
        EnsureNoDevices(new DirectoryInfo(sourcePath), target);
      }
      DeleteEntry(targetPath);
    }
    return (target, false);
  }

  private static FileSystemLocation ResolveTarget(FileSystemLocation source, FileSystemLocation destination)
  {
    if (destination.IsDirectory)
    {
      if (Directory.Exists(destination.NativePath))
      {
        return destination.Child(source.Name, source.IsDirectory);
      }
      if (!source.IsDirectory || !Directory.Exists(destination.Parent.NativePath))
      {
        throw new DestinationDoesNotExistException();
      }
      return destination;
    }
    if (source.IsDirectory)
    {
      throw new CopyOrMoveDirectoryToFileException();
    }
    if (!Directory.Exists(destination.Parent.NativePath))
    {
      throw new DestinationDoesNotExistException();
    }
    return destination;
  }

  // Copies the source to a target that does not exist. A target that exists now was created by
  // another writer: the copy fails and deletes nothing. On any later failure, removes what it
  // created and rethrows the original error.
  internal static void CopyEntry(FileSystemLocation source, FileSystemLocation target)
  {
    if (File.Exists(target.NativePath) || Directory.Exists(target.NativePath))
    {
      throw new DestinationAlreadyExistsException();
    }
    try
    {
      if (source.IsDirectory)
      {
        CopyDirectory(source.NativePath, target.NativePath, target);
      }
      else
      {
        File.Copy(source.NativePath, target.NativePath, overwrite: false);
      }
    }
    catch
    {
      try
      {
        DeleteEntry(target.NativePath);
      }
      catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
      {
        // The original error is the one to report.
      }
      throw;
    }
  }

  private static void CopyDirectory(string source, string target, FileSystemLocation root)
  {
    Directory.CreateDirectory(target);
    foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos("*", AllEntries))
    {
      EnsureNotDevice(entry, root);
      var destination = Path.Join(target, entry.Name);
      if (entry.LinkTarget is { } linkTarget)
      {
        if (entry is DirectoryInfo)
        {
          Directory.CreateSymbolicLink(destination, linkTarget);
        }
        else
        {
          File.CreateSymbolicLink(destination, linkTarget);
        }
      }
      else if (entry is DirectoryInfo)
      {
        CopyDirectory(entry.FullName, destination, root);
      }
      else
      {
        File.Copy(entry.FullName, destination, overwrite: false);
      }
    }
  }

  // Without this check, File.Copy from a network share writes `NUL.txt` to a device and reports success.
  // @ref docs/specs/modules/expo-file-system.md "Expo File System Dotnet Refuses Windows Device Names"
  private static void EnsureNotDevice(FileSystemInfo entry, FileSystemLocation root)
  {
    if (root.OpensDevice(entry.Name))
    {
      throw new InvalidNameException(entry.Name);
    }
  }

  private static void EnsureNoDevices(DirectoryInfo source, FileSystemLocation root)
  {
    foreach (var entry in source.EnumerateFileSystemInfos("*", AllEntries))
    {
      EnsureNotDevice(entry, root);
      if (entry is DirectoryInfo directory && entry.LinkTarget is null)
      {
        EnsureNoDevices(directory, root);
      }
    }
  }

  // Renames an item to the same name in other letter case. A path that differs only in a parent's
  // case needs no rename. A directory goes through a temporary sibling name, so the result does not
  // depend on how Directory.Move treats a target that differs only in letter case. On Windows it
  // accepts one, and FileSystemPath.RenameCore uses that.
  private static void RenameInPlace(FileSystemLocation source, FileSystemLocation target)
  {
    var sourcePath = source.NativePath;
    var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(sourcePath))!;
    if (string.Equals(StoredName(parent, source.Name), target.Name, StringComparison.Ordinal))
    {
      return;
    }
    if (!source.IsDirectory)
    {
      File.Move(sourcePath, target.NativePath);
      return;
    }
    var temporary = Path.Join(parent, $".{Guid.NewGuid():N}.tmp");
    Directory.Move(sourcePath, temporary);
    try
    {
      Directory.Move(temporary, Path.Join(parent, target.Name));
    }
    catch
    {
      Directory.Move(temporary, sourcePath);
      throw;
    }
  }

  // Deletes a file, a link, or a directory tree. A link is removed, never followed. On Windows a
  // read-only file, directory, or link cannot be deleted, so the attribute is cleared first.
  // @ref docs/specs/modules/expo-file-system.md "Expo File System Dotnet Removes Read-Only Entries"
  internal static void DeleteEntry(string path)
  {
    FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
    if (!entry.Exists && entry.LinkTarget is null)
    {
      return;
    }
    if (OperatingSystem.IsWindows())
    {
      // A normal path to an entry such as `AUX` or `end.` opens a device or another entry.
      var literal = LiteralPath(path);
      ClearReadOnly(entry is DirectoryInfo ? new DirectoryInfo(literal) : new FileInfo(literal));
    }
    if (entry is DirectoryInfo directory && entry.LinkTarget is null)
    {
      directory.Delete(recursive: true);
    }
    else
    {
      entry.Delete();
    }
  }

  // Returns the form of an absolute Windows path that turns off the Win32 name rules.
  private static string LiteralPath(string path) =>
      path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

  private static void ClearReadOnly(FileSystemInfo entry)
  {
    if (entry is DirectoryInfo directory && entry.LinkTarget is null)
    {
      foreach (var child in directory.EnumerateFileSystemInfos("*", AllEntries))
      {
        ClearReadOnly(child);
      }
    }
    // Windows changes the attribute of a link itself, not of its target.
    if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
    {
      entry.Attributes &= ~FileAttributes.ReadOnly;
    }
  }

  private static bool TryMoveDirectory(string source, string target)
  {
    try
    {
      Directory.Move(source, target);
      return true;
    }
    catch (IOException) when (!OnSameVolume(source, target))
    {
      return false;
    }
  }

  private static bool OnSameVolume(string source, string target)
  {
    var comparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
    var roots = DriveInfo.GetDrives().Select(drive => drive.RootDirectory.FullName).ToList();
    var targetParent = Path.GetDirectoryName(target) ?? target;
    return string.Equals(
        FileSystemModule.SelectDriveRoot(source, roots, comparison),
        FileSystemModule.SelectDriveRoot(targetParent, roots, comparison),
        comparison
    );
  }

  // Returns the path with every link in its parent directories replaced by its final target and
  // every segment replaced by its stored name. The last segment is not followed: a link there is
  // removed or moved as a link. All segments must exist.
  private static string ResolveParents(string path, int depth = 0)
  {
    // A link cycle makes the loop below run forever.
    if (depth > MaxLinkDepth)
    {
      throw new IOException($"Too many levels of symbolic links in '{path}'.");
    }
    var trimmed = Path.TrimEndingDirectorySeparator(path);
    var root = Path.GetPathRoot(trimmed) ?? "";
    var segments = trimmed[root.Length..].Split(Path.DirectorySeparatorChar);
    var resolved = root;
    for (var i = 0; i < segments.Length; i++)
    {
      resolved = Path.Join(resolved, StoredName(resolved, segments[i]));
      if (i < segments.Length - 1 && new DirectoryInfo(resolved).ResolveLinkTarget(returnFinalTarget: true) is { } link)
      {
        resolved = ResolveParents(link.FullName, depth + 1);
      }
    }
    return resolved;
  }

  private static string StoredName(string parent, string name)
  {
    string? caseMatch = null;
    foreach (var entry in Directory.EnumerateFileSystemEntries(parent, "*", AllEntries))
    {
      var stored = Path.GetFileName(entry);
      if (string.Equals(stored, name, StringComparison.Ordinal))
      {
        return stored;
      }
      if (caseMatch is null && string.Equals(stored, name, StringComparison.OrdinalIgnoreCase))
      {
        caseMatch = stored;
      }
    }
    return caseMatch ?? name;
  }
}
