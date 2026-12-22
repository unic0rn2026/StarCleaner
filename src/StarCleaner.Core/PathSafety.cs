namespace StarCleaner.Core;

/// <summary>
/// Central guard that decides whether a folder is an acceptable cleanup root.
/// Deletion code never accepts an arbitrary user supplied file path; targets come
/// from the catalog and are validated here before use.
/// </summary>
public static class PathSafety
{
    public static bool IsSafeCleanupRoot(string path, CleanerEnvironment environment, bool allowInsideUserFolders = false)
    {
        string candidate;
        try
        {
            candidate = PathNormalizer.Normalize(path);
        }
        catch
        {
            return false;
        }

        if (!Compat.IsPathFullyQualified(candidate) || !IsLocalDrivePath(candidate))
        {
            return false;
        }

        var driveRoot = Path.GetPathRoot(candidate);
        if (string.IsNullOrWhiteSpace(driveRoot) || PathsEqual(candidate, driveRoot))
        {
            return false;
        }

        var structuralRoots = BuildStructuralRoots(environment);
        foreach (var root in structuralRoots)
        {
            if (PathsEqual(candidate, root) || IsAncestor(candidate, root))
            {
                return false;
            }
        }

        foreach (var criticalRoot in BuildCriticalRoots(environment))
        {
            if (PathsEqual(candidate, criticalRoot) || IsSubPath(candidate, criticalRoot))
            {
                return false;
            }
        }

        if (!allowInsideUserFolders)
        {
            foreach (var userFolder in BuildUserFolders(environment))
            {
                if (PathsEqual(candidate, userFolder) || IsSubPath(candidate, userFolder))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Only local drive-letter paths are eligible for cleanup/scanning. UNC
    /// shares and device paths are rejected so a malicious shortcut, startup
    /// entry or install location cannot make the app contact a remote SMB host.
    /// </summary>
    public static bool IsLocalDrivePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = PathNormalizer.Normalize(path);
        }
        catch
        {
            return false;
        }

        if (normalized.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var root = Path.GetPathRoot(normalized);
        return !string.IsNullOrWhiteSpace(root) &&
               root.Length >= 2 &&
               char.IsLetter(root[0]) &&
               root[1] == ':';
    }

    /// <summary>
    /// Returns true when <paramref name="path"/> itself or any existing parent
    /// is a reparse point (junction/symlink). Callers that write or recursively
    /// delete through a path use this to fail closed instead of following a
    /// user-controlled redirect.
    /// </summary>
    public static bool IsReparsePointOrUnderReparsePoint(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        string current;
        try
        {
            current = Path.GetFullPath(path);
        }
        catch
        {
            return true;
        }

        if (current.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        while (!string.IsNullOrWhiteSpace(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }
            catch (FileNotFoundException)
            {
                // Not created yet; inspect its parent next.
            }
            catch (DirectoryNotFoundException)
            {
                // Not created yet; inspect its parent next.
            }
            catch
            {
                // Fail closed when an existing component cannot be inspected.
                return true;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrWhiteSpace(parent) ||
                string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent;
        }

        return false;
    }

    public static bool PathsEqual(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        return string.Equals(NormalizeForCompare(left), NormalizeForCompare(right), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when <paramref name="candidate"/> is strictly inside <paramref name="parent"/>.</summary>
    public static bool IsSubPath(string candidate, string parent)
    {
        var normalizedCandidate = NormalizeForCompare(candidate);
        var normalizedParent = NormalizeForCompare(parent);
        if (string.Equals(normalizedCandidate, normalizedParent, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var prefix = normalizedParent.EndsWith(Path.DirectorySeparatorChar.ToString())
            ? normalizedParent
            : normalizedParent + Path.DirectorySeparatorChar;
        return normalizedCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAncestor(string candidateAncestor, string descendant) => IsSubPath(descendant, candidateAncestor);

    public static bool IsSameOrAncestor(string candidateAncestor, string descendant) =>
        PathsEqual(candidateAncestor, descendant) || IsAncestor(candidateAncestor, descendant);

    /// <summary>Replaces a known environment prefix with a readable token.</summary>
    public static string ToFriendlyPath(string path, CleanerEnvironment environment)
    {
        string full;
        try
        {
            full = PathNormalizer.Normalize(path);
        }
        catch
        {
            return path;
        }

        var replacements = new List<(string Root, string Token)>
        {
            (environment.LocalAppData, "%LOCALAPPDATA%"),
            (environment.RoamingAppData, "%APPDATA%"),
            (environment.ProgramData, "%ProgramData%"),
            (environment.SystemRoot, "%SystemRoot%"),
            (environment.UserProfile, "%USERPROFILE%"),
        };

        if (!string.IsNullOrWhiteSpace(environment.SandboxRoot))
        {
            replacements.Insert(0, (environment.SandboxRoot!, "%SANDBOX%"));
        }

        foreach (var (root, token) in replacements
                     .Where(item => !string.IsNullOrWhiteSpace(item.Root))
                     .Select(item => (Root: NormalizeForCompare(item.Root), item.Token))
                     .OrderByDescending(item => item.Root.Length))
        {
            if (PathsEqual(full, root))
            {
                return token;
            }

            if (IsSubPath(full, root))
            {
                return token + full.Substring(root.Length);
            }
        }

        return full;
    }

    private static string NormalizeForCompare(string path)
    {
        try
        {
            return PathNormalizer.Normalize(path);
        }
        catch
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static IEnumerable<string> BuildStructuralRoots(CleanerEnvironment env)
    {
        var roots = new List<string>
        {
            env.UserProfile,
            env.LocalAppData,
            env.RoamingAppData,
            env.SystemRoot,
            env.ProgramData,
        };
        AddSpecialFolder(roots, Environment.SpecialFolder.ProgramFiles);
        AddSpecialFolder(roots, Environment.SpecialFolder.ProgramFilesX86);
        AddSpecialFolder(roots, Environment.SpecialFolder.CommonProgramFiles);
        AddSpecialFolder(roots, Environment.SpecialFolder.CommonProgramFilesX86);
        AddUserFolders(roots, env);
        return DistinctValid(roots);
    }

    private static IEnumerable<string> BuildCriticalRoots(CleanerEnvironment env)
    {
        var roots = new List<string>
        {
            Path.Combine(env.SystemRoot, "System32"),
            Path.Combine(env.SystemRoot, "SysWOW64"),
            Path.Combine(env.SystemRoot, "WinSxS"),
            Path.Combine(env.SystemRoot, "System"),
        };
        AddSpecialFolder(roots, Environment.SpecialFolder.ProgramFiles);
        AddSpecialFolder(roots, Environment.SpecialFolder.ProgramFilesX86);
        AddSpecialFolder(roots, Environment.SpecialFolder.CommonProgramFiles);
        AddSpecialFolder(roots, Environment.SpecialFolder.CommonProgramFilesX86);
        AddSpecialFolder(roots, Environment.SpecialFolder.Startup);
        AddSpecialFolder(roots, Environment.SpecialFolder.CommonStartup);
        return DistinctValid(roots);
    }

    private static IEnumerable<string> BuildUserFolders(CleanerEnvironment env)
    {
        var roots = new List<string>();
        AddUserFolders(roots, env);
        return DistinctValid(roots);
    }

    private static void AddUserFolders(List<string> roots, CleanerEnvironment env)
    {
        AddSpecialFolder(roots, Environment.SpecialFolder.DesktopDirectory);
        AddSpecialFolder(roots, Environment.SpecialFolder.MyDocuments);
        AddSpecialFolder(roots, Environment.SpecialFolder.MyPictures);
        AddSpecialFolder(roots, Environment.SpecialFolder.MyMusic);
        AddSpecialFolder(roots, Environment.SpecialFolder.MyVideos);
        AddSpecialFolder(roots, Environment.SpecialFolder.Favorites);

        if (!string.IsNullOrWhiteSpace(env.UserProfile))
        {
            roots.Add(Path.Combine(env.UserProfile, "Downloads"));
            roots.Add(Path.Combine(env.UserProfile, "OneDrive"));
        }
    }

    private static void AddSpecialFolder(List<string> roots, Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);
        if (!string.IsNullOrWhiteSpace(path))
        {
            roots.Add(path);
        }
    }

    private static IEnumerable<string> DistinctValid(IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            string normalized;
            try
            {
                normalized = PathNormalizer.Normalize(path);
            }
            catch
            {
                continue;
            }

            if (seen.Add(normalized))
            {
                yield return normalized;
            }
        }
    }
}
