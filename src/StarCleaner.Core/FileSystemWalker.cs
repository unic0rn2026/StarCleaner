using System.IO.Enumeration;

namespace StarCleaner.Core;

internal sealed class WalkStats
{
    public bool Exists { get; set; }

    public string? Error { get; set; }

    public long EligibleFiles { get; set; }

    public long EligibleBytes { get; set; }

    public long SkippedRecentFiles { get; set; }

    public long SkippedReparsePoints { get; set; }

    public long UnreadableDirectories { get; set; }

    public long SkippedEntries { get; set; }
}

internal enum DeleteOutcome
{
    Deleted,
    AlreadyGone,
    Failed,
}

internal static class FileDeleter
{
    public static DeleteOutcome TryDelete(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0 ||
                (attributes & FileAttributes.ReparsePoint) != 0)
            {
                return DeleteOutcome.Failed;
            }

            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }

            File.Delete(path);
            return DeleteOutcome.Deleted;
        }
        catch (FileNotFoundException)
        {
            return DeleteOutcome.AlreadyGone;
        }
        catch (DirectoryNotFoundException)
        {
            return DeleteOutcome.AlreadyGone;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            return DeleteOutcome.Failed;
        }
    }
}

/// <summary>
/// Walks a single whitelisted target directory without following reparse points
/// (junctions and symlinks). Both scanning and cleaning use this same walker so
/// the files counted in the UI are exactly the files eligible for deletion.
/// </summary>
internal static class SafeDirectoryWalker
{
    public static WalkStats Walk(
        CleanTarget target,
        DateTime utcNow,
        TimeSpan recentFileGracePeriod,
        CancellationToken cancellationToken,
        Action<string, long, DateTime> onFile,
        List<string>? directoriesToTrim = null)
    {
        var stats = new WalkStats();
        string root;
        try
        {
            root = PathNormalizer.Normalize(target.Path);
        }
        catch (Exception ex)
        {
            stats.Error = ex.Message;
            return stats;
        }

        if (!Directory.Exists(root))
        {
            stats.Exists = false;
            return stats;
        }

        stats.Exists = true;

        FileAttributes rootAttributes;
        try
        {
            rootAttributes = File.GetAttributes(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            stats.Error = ex.Message;
            return stats;
        }

        if ((rootAttributes & FileAttributes.Directory) == 0)
        {
            stats.Error = Localization.Get("Error_NotFolder");
            return stats;
        }

        if ((rootAttributes & FileAttributes.ReparsePoint) != 0 || HasReparsePointAncestor(root))
        {
            // A junction or symlink on the target itself, or on any of its parent
            // directories, is never followed. This keeps deletion inside the
            // literal target path even when a parent folder redirects elsewhere.
            stats.SkippedReparsePoints++;
            return stats;
        }

        var cutoffUtc = utcNow - recentFileGracePeriod;
        var pendingDirectories = new Stack<string>();
        pendingDirectories.Push(root);

        // Directory enumeration already carries attributes, timestamps and file
        // sizes from the OS find data. Using those cached values avoids two extra
        // metadata calls per entry, which matters for browser caches with tens of
        // thousands of tiny files (and for real-time antivirus filters).
        var enumerationOptions = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = 0,
            MatchType = MatchType.Simple,
        };

        while (pendingDirectories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pendingDirectories.Pop();

            // Re-check after the pop: a child directory may have been swapped for a
            // junction/symlink after its parent listing was captured.
            try
            {
                var currentAttributes = File.GetAttributes(directory);
                if ((currentAttributes & FileAttributes.ReparsePoint) != 0 ||
                    (currentAttributes & FileAttributes.Directory) == 0)
                {
                    stats.SkippedReparsePoints++;
                    continue;
                }
            }
            catch (Exception ex) when (IsRecoverableFileSystemException(ex))
            {
                stats.UnreadableDirectories++;
                continue;
            }

            FileSystemInfo[] entries;
            try
            {
                entries = new DirectoryInfo(directory).GetFileSystemInfos("*", enumerationOptions);
            }
            catch (Exception ex) when (IsRecoverableFileSystemException(ex))
            {
                stats.UnreadableDirectories++;
                continue;
            }

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FileAttributes attributes;
                try
                {
                    attributes = entry.Attributes;
                }
                catch (Exception ex) when (IsRecoverableFileSystemException(ex))
                {
                    stats.SkippedEntries++;
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // Never descend into, count, or delete a link. This prevents a
                    // junction inside a cache folder from escaping the whitelist.
                    stats.SkippedReparsePoints++;
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!target.Recursive)
                    {
                        continue;
                    }

                    pendingDirectories.Push(entry.FullName);
                    if (!target.HasFilePatterns)
                    {
                        // Pattern targets only delete selected files in a shared
                        // folder, so they never remove directories around them.
                        directoriesToTrim?.Add(entry.FullName);
                    }

                    continue;
                }

                if (entry is not FileInfo fileInfo)
                {
                    stats.SkippedEntries++;
                    continue;
                }

                if (target.HasFilePatterns && !MatchesAnyPattern(fileInfo.Name, target.IncludeFilePatterns))
                {
                    // A shared directory may contain unrelated user or app data.
                    // Only files matching the explicit allowlist are considered.
                    continue;
                }

                try
                {
                    if (target.SkipRecentFiles)
                    {
                        var lastWriteUtc = fileInfo.LastWriteTimeUtc;
                        var createdUtc = fileInfo.CreationTimeUtc;
                        if (lastWriteUtc > cutoffUtc || createdUtc > cutoffUtc)
                        {
                            stats.SkippedRecentFiles++;
                            continue;
                        }
                    }

                    var length = fileInfo.Length;
                    onFile(fileInfo.FullName, length, fileInfo.LastWriteTimeUtc);
                    stats.EligibleFiles++;
                    stats.EligibleBytes += length;
                }
                catch (Exception ex) when (IsRecoverableFileSystemException(ex))
                {
                    stats.SkippedEntries++;
                }
            }
        }

        return stats;
    }

    private static bool MatchesAnyPattern(string fileName, IReadOnlyList<string> patterns)
    {
        for (var index = 0; index < patterns.Count; index++)
        {
            if (FileSystemName.MatchesSimpleExpression(patterns[index], fileName, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool HasReparsePointAncestor(string root)
    {
        var parent = Path.GetDirectoryName(root);
        while (!string.IsNullOrWhiteSpace(parent))
        {
            try
            {
                if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }
            catch
            {
                // If an ancestor cannot be inspected, treat it as blocked rather
                // than risk following an unverified redirect.
                return true;
            }

            var next = Path.GetDirectoryName(parent);
            if (string.IsNullOrWhiteSpace(next) || string.Equals(next, parent, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            parent = next;
        }

        return false;
    }

    private static bool IsRecoverableFileSystemException(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException;
}
