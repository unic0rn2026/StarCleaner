using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace StarCleaner.Core;

public sealed record LargeFileItem(string Path, long SizeBytes, DateTime LastWriteTimeUtc);

public sealed record DuplicateFileItem(string Path, long SizeBytes, DateTime LastWriteTimeUtc);

public sealed record DuplicateGroup(long FileSizeBytes, IReadOnlyList<DuplicateFileItem> Files)
{
    public long WastedBytes => FileSizeBytes * Math.Max(0, Files.Count - 1);
}

public enum ResidualKind
{
    UninstallInstallDirectoryMissing,
    UninstallerMissing,
    StartupRegistryTargetMissing,
    ScheduledTaskTargetMissing,
    ShortcutTargetMissing,
    EmptyFolder,
    ServiceImageMissing,
    RegistryAppPathMissing,
    RegistryRegisteredApplicationMissing,
    UsageTrace,
}

public sealed record UninstallEntry(
    string DisplayName,
    string DisplayVersion,
    string Publisher,
    string InstallLocation,
    string UninstallString,
    string RegistryPath,
    bool SystemComponent = false,
    string? ParentKeyName = null,
    string? ReleaseType = null,
    RegistryHive? Hive = null,
    RegistryView? View = null,
    string? KeyPath = null);

public enum ResidualActionKind
{
    DeleteUninstallRegistryKey,
    DeleteStartupRegistryValue,
    DeleteScheduledTask,
    DeleteShortcut,
    DeleteLeftoverDirectory,
    DeleteEmptyDirectory,
    DeleteService,
    DeleteRegistryKey,
    DeleteRegistryValue,
    ClearUsageTraceDirectory,
    ClearUsageTraceRegistryKey,
}

/// <summary>
/// Structured description of what the user selected to dispose. The executor
/// validates every field again before touching the registry or file system.
/// </summary>
public sealed record ResidualAction(
    ResidualActionKind Kind,
    RegistryHive? Hive = null,
    RegistryView? View = null,
    string? RegistryKeyPath = null,
    string? ValueName = null,
    string? TaskName = null,
    string? TaskFile = null,
    string? Path = null,
    string? ServiceName = null);

public sealed record ResidualItem(
    ResidualKind Kind,
    string DisplayName,
    string Detail,
    string Location,
    string Source,
    string? OpenPath = null,
    ResidualAction? Action = null);

public sealed record StartupRegistryEntry(
    string Name,
    string Command,
    string RegistryPath,
    RegistryHive? Hive = null,
    RegistryView? View = null,
    string? KeyPath = null,
    string? ValueName = null);

public sealed record ScheduledTaskAction(string Command, string Arguments);

public sealed record ScheduledTaskEntry(string TaskName, string TaskFile, IReadOnlyList<ScheduledTaskAction> Actions);

public sealed record ServiceEntry(
    string ServiceName,
    string ImagePath,
    string RegistryPath,
    string? ExecutablePath = null,
    string? DisplayName = null);

public sealed record AppPathEntry(
    string Name,
    string TargetPath,
    RegistryHive Hive,
    RegistryView View,
    string KeyPath,
    string RegistryPath);

public sealed record RegisteredApplicationEntry(
    string Name,
    string CapabilitiesPath,
    RegistryHive Hive,
    RegistryView View,
    string KeyPath,
    string RegistryPath,
    bool CapabilitiesKeyExists);

public sealed record ShortcutEntry(string ShortcutPath, string TargetPath);

/// <summary>
/// Shared read-only file walker for the advanced tools. It never follows
/// reparse points and ignores inaccessible folders. It does not delete anything.
/// </summary>
internal static class AdvancedFileWalker
{
    public static void Walk(
        IEnumerable<string> roots,
        long minimumBytes,
        CancellationToken cancellationToken,
        Action<string, long, DateTime> onFile)
    {
        foreach (var root in NormalizeRoots(roots))
        {
            FileAttributes rootAttributes;
            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                rootAttributes = File.GetAttributes(root);
            }
            catch
            {
                continue;
            }

            if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var directory = pending.Pop();

                FileSystemInfo[] entries;
                try
                {
                    entries = Compat.GetFileSystemInfos(directory);
                }
                catch
                {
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
                    catch
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pending.Push(entry.FullName);
                        continue;
                    }

                    if (entry is not FileInfo file)
                    {
                        continue;
                    }

                    try
                    {
                        if (file.Length < minimumBytes)
                        {
                            continue;
                        }

                        onFile(file.FullName, file.Length, file.LastWriteTimeUtc);
                    }
                    catch
                    {
                        // File disappeared or is inaccessible; skip it.
                    }
                }
            }
        }
    }

    private static IReadOnlyList<string> NormalizeRoots(IEnumerable<string> roots)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string full;
            try
            {
                full = PathNormalizer.Normalize(root);
            }
            catch
            {
                continue;
            }

            if (seen.Add(full))
            {
                normalized.Add(full);
            }
        }

        // Remove roots that are already inside another root to avoid double scans.
        return normalized
            .Where(candidate => !normalized.Any(other =>
                !PathSafety.PathsEqual(candidate, other) && PathSafety.IsSubPath(candidate, other)))
            .ToList();
    }
}

public static class LargeFileScanner
{
    public static IReadOnlyList<LargeFileItem> Scan(
        IEnumerable<string> roots,
        long minimumBytes,
        int maxResults = 100,
        CancellationToken cancellationToken = default)
    {
        var threshold = Math.Max(1, minimumBytes);
        var matches = new List<LargeFileItem>();
        AdvancedFileWalker.Walk(
            roots,
            threshold,
            cancellationToken,
            (path, size, lastWriteUtc) => matches.Add(new LargeFileItem(path, size, lastWriteUtc)));

        return matches
            .OrderByDescending(item => item.SizeBytes)
            .ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, maxResults))
            .ToList();
    }
}

public static class DuplicateFileScanner
{
    private const int PartialHashBytes = 64 * 1024;

    public static IReadOnlyList<DuplicateGroup> Find(
        IEnumerable<string> roots,
        long minimumBytes,
        int maxGroups = 50,
        CancellationToken cancellationToken = default)
    {
        var threshold = Math.Max(1, minimumBytes);
        var bySize = new Dictionary<long, List<LargeFileItem>>();
        AdvancedFileWalker.Walk(
            roots,
            threshold,
            cancellationToken,
            (path, size, lastWriteUtc) =>
            {
                if (!bySize.TryGetValue(size, out var list))
                {
                    list = new List<LargeFileItem>();
                    bySize[size] = list;
                }

                list.Add(new LargeFileItem(path, size, lastWriteUtc));
            });

        var groups = new List<DuplicateGroup>();
        foreach (var group in bySize)
        {
            var size = group.Key;
            var candidates = group.Value;
            if (candidates.Count < 2)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var byPartial = new Dictionary<string, List<LargeFileItem>>(StringComparer.Ordinal);
            foreach (var candidate in candidates)
            {
                var hash = TryHash(candidate.Path, partial: true);
                if (hash is null)
                {
                    continue;
                }

                if (!byPartial.TryGetValue(hash, out var list))
                {
                    list = new List<LargeFileItem>();
                    byPartial[hash] = list;
                }

                list.Add(candidate);
            }

            foreach (var partialCandidates in byPartial.Values)
            {
                if (partialCandidates.Count < 2)
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var byFull = new Dictionary<string, List<LargeFileItem>>(StringComparer.Ordinal);
                foreach (var candidate in partialCandidates)
                {
                    var hash = TryHash(candidate.Path, partial: false);
                    if (hash is null)
                    {
                        continue;
                    }

                    if (!byFull.TryGetValue(hash, out var list))
                    {
                        list = new List<LargeFileItem>();
                        byFull[hash] = list;
                    }

                    list.Add(candidate);
                }

                foreach (var exact in byFull.Values)
                {
                    if (exact.Count < 2)
                    {
                        continue;
                    }

                    groups.Add(new DuplicateGroup(
                        size,
                        exact.Select(item => new DuplicateFileItem(item.Path, item.SizeBytes, item.LastWriteTimeUtc)).ToList()));
                }
            }
        }

        return groups
            .OrderByDescending(group => group.WastedBytes)
            .ThenBy(group => group.FileSizeBytes)
            .Take(Math.Max(0, maxGroups))
            .ToList();
    }

    private static string? TryHash(string path, bool partial)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                64 * 1024,
                FileOptions.SequentialScan);
            if (stream.Length <= 0)
            {
                return null;
            }

            if (partial)
            {
                var length = (int)Math.Min(PartialHashBytes, stream.Length);
                var buffer = new byte[length];
                Compat.ReadExactly(stream, buffer, 0, length);
                return Compat.Sha256Hex(buffer);
            }

            using var sha = SHA256.Create();
                return Compat.ToHex(sha.ComputeHash(stream));
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Read-only residual scanner. It cross-checks registry entries, scheduled task
/// definitions and shortcuts against files that actually exist on disk. It only
/// reports candidates; nothing is deleted or modified.
/// </summary>
public static class ResidualScanner
{
    private static readonly Regex ExecutablePattern = new(
        "^(?:\"(?<quoted>[^\"]+)\")|^(?<path>.+?\\.(?:exe|com|bat|cmd|scr|cpl))(?=\\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ServiceExecutablePattern = new(
        "^(?<path>.+?\\.(?:exe|com|bat|cmd|scr|cpl|sys))(?=\\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ResidualItem> ScanAll() => ScanAll(GetDefaultEmptyFolderRoots());

    public static IReadOnlyList<ResidualItem> ScanAll(IEnumerable<string> emptyFolderRoots)
    {
        try
        {
            var uninstallEntries = UninstallRegistryReader.ReadAll();
            var startupEntries = StartupRegistryReader.ReadAll();
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var tasks = ScheduledTaskReader.ReadAll(Path.Combine(windows, "System32", "Tasks"));
            var shortcuts = ShortcutScanner.ReadAll(GetShortcutRoots());
            var services = ServiceRegistryReader.ReadAll();
            var results = Find(uninstallEntries, startupEntries, tasks, shortcuts, services, File.Exists, Directory.Exists);
            var extras = new List<ResidualItem>();
            extras.AddRange(RegistryJunkReader.ReadAll());
            extras.AddRange(UsageTraceReader.ScanAll());
            if (emptyFolderRoots is not null)
            {
                extras.AddRange(ScanEmptyFolders(emptyFolderRoots));
            }

            return results
                .Concat(extras)
                .OrderBy(item => (int)item.Kind)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Source, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            // This is an audit helper; an unexpected environment failure should
            // not break the rest of the application.
            return Array.Empty<ResidualItem>();
        }
    }

    public static IReadOnlyList<ResidualItem> Find(
        IEnumerable<UninstallEntry> uninstallEntries,
        IEnumerable<StartupRegistryEntry> startupEntries,
        IEnumerable<ScheduledTaskEntry> scheduledTasks,
        IEnumerable<ShortcutEntry> shortcuts,
        Func<string, bool> fileExists,
        Func<string, bool> directoryExists) =>
        Find(
            uninstallEntries,
            startupEntries,
            scheduledTasks,
            shortcuts,
            Array.Empty<ServiceEntry>(),
            fileExists,
            directoryExists);

    public static IReadOnlyList<ResidualItem> Find(
        IEnumerable<UninstallEntry> uninstallEntries,
        IEnumerable<StartupRegistryEntry> startupEntries,
        IEnumerable<ScheduledTaskEntry> scheduledTasks,
        IEnumerable<ShortcutEntry> shortcuts,
        IEnumerable<ServiceEntry> services,
        Func<string, bool> fileExists,
        Func<string, bool> directoryExists)
    {
        Compat.ThrowIfNull(uninstallEntries);
        Compat.ThrowIfNull(startupEntries);
        Compat.ThrowIfNull(scheduledTasks);
        Compat.ThrowIfNull(shortcuts);
        Compat.ThrowIfNull(services);
        Compat.ThrowIfNull(fileExists);
        Compat.ThrowIfNull(directoryExists);

        var results = new List<ResidualItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(ResidualItem item)
        {
            var identity = $"{item.Kind}|{item.DisplayName}|{item.Location}|{item.Source}";
            if (seen.Add(identity))
            {
                results.Add(item);
            }
        }

        foreach (var entry in uninstallEntries)
        {
            if (entry is null ||
                entry.SystemComponent ||
                !string.IsNullOrWhiteSpace(entry.ParentKeyName) ||
                IsUpdateRelease(entry.ReleaseType) ||
                string.IsNullOrWhiteSpace(entry.DisplayName))
            {
                continue;
            }

            var displayName = entry.DisplayName.Trim();
            var title = string.IsNullOrWhiteSpace(entry.DisplayVersion)
                ? displayName
                : $"{displayName} {entry.DisplayVersion.Trim()}";
            var detail = entry.Publisher?.Trim() ?? string.Empty;
            var location = NormalizeInstallLocation(entry.InstallLocation);
            var uninstaller = TryExtractExecutablePath(entry.UninstallString);
            var installDirectoryExists = location is not null && Exists(directoryExists, location);
            var uninstallerExists = uninstaller is null || Exists(fileExists, uninstaller);
            ResidualAction? registryAction = entry.Hive is not null && entry.View is not null && !string.IsNullOrWhiteSpace(entry.KeyPath)
                ? new ResidualAction(
                    ResidualActionKind.DeleteUninstallRegistryKey,
                    Hive: entry.Hive,
                    View: entry.View,
                    RegistryKeyPath: entry.KeyPath)
                : null;

            if (location is not null && !installDirectoryExists)
            {
                Add(new ResidualItem(
                    ResidualKind.UninstallInstallDirectoryMissing,
                    title,
                    detail,
                    location,
                    entry.RegistryPath,
                    Action: registryAction));
                continue;
            }

            if (uninstaller is not null && !uninstallerExists)
            {
                string? openPath = null;
                if (location is not null && Exists(directoryExists, location))
                {
                    openPath = location;
                }
                else if (Path.GetDirectoryName(uninstaller) is { Length: > 0 } parent && Exists(directoryExists, parent))
                {
                    openPath = parent;
                }

                var action = location is not null && Exists(directoryExists, location)
                    ? new ResidualAction(
                        ResidualActionKind.DeleteLeftoverDirectory,
                        Hive: entry.Hive,
                        View: entry.View,
                        RegistryKeyPath: entry.KeyPath,
                        Path: location)
                    : registryAction;
                Add(new ResidualItem(
                    ResidualKind.UninstallerMissing,
                    title,
                    detail,
                    location ?? uninstaller,
                    entry.RegistryPath,
                    openPath,
                    action));
            }
        }

        foreach (var entry in startupEntries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Command))
            {
                continue;
            }

            var executable = TryExtractExecutablePath(entry.Command);
            if (executable is null || Exists(fileExists, executable))
            {
                continue;
            }

            var action = entry.Hive is not null && entry.View is not null && !string.IsNullOrWhiteSpace(entry.KeyPath)
                ? new ResidualAction(
                    ResidualActionKind.DeleteStartupRegistryValue,
                    Hive: entry.Hive,
                    View: entry.View,
                    RegistryKeyPath: entry.KeyPath,
                    ValueName: entry.ValueName ?? entry.Name)
                : null;
            Add(new ResidualItem(
                ResidualKind.StartupRegistryTargetMissing,
                entry.Name.Trim(),
                entry.Command.Trim(),
                executable,
                entry.RegistryPath,
                Action: action));
        }

        foreach (var task in scheduledTasks)
        {
            if (task is null || string.IsNullOrWhiteSpace(task.TaskName))
            {
                continue;
            }

            foreach (var action in task.Actions)
            {
                var executable = TryExtractExecutablePath(action.Command);
                if (executable is null || Exists(fileExists, executable))
                {
                    continue;
                }

                var detail = string.IsNullOrWhiteSpace(action.Arguments)
                    ? action.Command.Trim()
                    : action.Command.Trim() + " " + action.Arguments.Trim();
                Add(new ResidualItem(
                    ResidualKind.ScheduledTaskTargetMissing,
                    task.TaskName.Trim(),
                    detail,
                    executable,
                    task.TaskFile,
                    Exists(fileExists, task.TaskFile) ? task.TaskFile : null,
                    new ResidualAction(
                        ResidualActionKind.DeleteScheduledTask,
                        TaskName: task.TaskName.Trim(),
                        TaskFile: task.TaskFile)));
                break;
            }
        }

        foreach (var shortcut in shortcuts)
        {
            if (shortcut is null || string.IsNullOrWhiteSpace(shortcut.TargetPath))
            {
                continue;
            }

            var target = NormalizeTargetPath(shortcut.TargetPath);
            if (target is null)
            {
                continue;
            }

            if (Exists(fileExists, target) || Exists(directoryExists, target))
            {
                continue;
            }

            Add(new ResidualItem(
                ResidualKind.ShortcutTargetMissing,
                Path.GetFileNameWithoutExtension(shortcut.ShortcutPath),
                string.Empty,
                target,
                shortcut.ShortcutPath,
                Exists(fileExists, shortcut.ShortcutPath) ? shortcut.ShortcutPath : null,
                new ResidualAction(
                    ResidualActionKind.DeleteShortcut,
                    Path: shortcut.ShortcutPath)));
        }

        foreach (var service in services)
        {
            if (service is null ||
                string.IsNullOrWhiteSpace(service.ServiceName) ||
                string.IsNullOrWhiteSpace(service.ImagePath))
            {
                continue;
            }

            var executable = service.ExecutablePath ?? TryExtractServiceExecutablePath(service.ImagePath);
            if (executable is null || Exists(fileExists, executable))
            {
                continue;
            }

            var display = service.DisplayName?.Trim();
            if (string.IsNullOrWhiteSpace(display) || display.StartsWith("@", StringComparison.Ordinal))
            {
                display = service.ServiceName.Trim();
            }

            var parent = Path.GetDirectoryName(executable);
            var openPath = parent is not null && Exists(directoryExists, parent) ? parent : null;
            Add(new ResidualItem(
                ResidualKind.ServiceImageMissing,
                display,
                service.ImagePath.Trim(),
                executable,
                service.RegistryPath,
                openPath,
                new ResidualAction(
                    ResidualActionKind.DeleteService,
                    ServiceName: service.ServiceName.Trim())));
        }

        return results
            .OrderBy(item => (int)item.Kind)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Source, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string? TryExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var text = command.Trim();
        string token;
        if (text.StartsWith("\""))
        {
            var end = text.IndexOf('"', 1);
            if (end <= 1)
            {
                return null;
            }

                token = text.Substring(1, end - 1);
        }
        else
        {
            var match = ExecutablePattern.Match(text);
            if (!match.Success)
            {
                return null;
            }

            token = match.Groups["quoted"].Success ? match.Groups["quoted"].Value : match.Groups["path"].Value;
        }

        token = token.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string expanded;
        try
        {
            expanded = Environment.ExpandEnvironmentVariables(token);
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(expanded) ||
            expanded.Contains('%') ||
            !Compat.IsPathFullyQualified(expanded) ||
            !PathSafety.IsLocalDrivePath(expanded))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(expanded);
        }
        catch
        {
            return null;
        }
    }

    public static string? TryExtractServiceExecutablePath(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return null;
        }

        var text = imagePath.Trim();
        if (text.StartsWith("\\??\\", StringComparison.Ordinal))
        {
            text = text.Substring(4);
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(windows))
        {
            if (text.StartsWith("\\SystemRoot\\", StringComparison.OrdinalIgnoreCase))
            {
                text = Path.Combine(windows, text.Substring("\\SystemRoot\\".Length));
            }
            else if (text.StartsWith("System32\\", StringComparison.OrdinalIgnoreCase))
            {
                text = Path.Combine(windows, text);
            }
        }

        string token;
        if (text.StartsWith("\""))
        {
            var end = text.IndexOf('"', 1);
            if (end <= 1)
            {
                return null;
            }

            token = text.Substring(1, end - 1);
        }
        else
        {
            var match = ServiceExecutablePattern.Match(text);
            if (match.Success)
            {
                token = match.Groups["path"].Value;
            }
            else
            {
                var space = text.IndexOfAny(new[] { ' ', '\t' });
                token = space > 0 ? text.Substring(0, space) : text;
            }
        }

        token = token.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string expanded;
        try
        {
            expanded = Environment.ExpandEnvironmentVariables(token);
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(expanded) ||
            expanded.Contains('%') ||
            !Compat.IsPathFullyQualified(expanded) ||
            !PathSafety.IsLocalDrivePath(expanded))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(expanded);
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<ResidualItem> FindRegistryJunk(
        IEnumerable<AppPathEntry> appPaths,
        IEnumerable<RegisteredApplicationEntry> registeredApplications,
        Func<string, bool> fileExists)
    {
        Compat.ThrowIfNull(appPaths);
        Compat.ThrowIfNull(registeredApplications);
        Compat.ThrowIfNull(fileExists);

        var results = new List<ResidualItem>();
        foreach (var entry in appPaths)
        {
            if (entry is null ||
                string.IsNullOrWhiteSpace(entry.Name) ||
                string.IsNullOrWhiteSpace(entry.TargetPath) ||
                string.IsNullOrWhiteSpace(entry.KeyPath) ||
                fileExists(entry.TargetPath))
            {
                continue;
            }

            var parent = Path.GetDirectoryName(entry.TargetPath);
            results.Add(new ResidualItem(
                ResidualKind.RegistryAppPathMissing,
                entry.Name.Trim(),
                entry.TargetPath,
                entry.TargetPath,
                entry.RegistryPath,
                parent is not null && Directory.Exists(parent) ? parent : null,
                new ResidualAction(
                    ResidualActionKind.DeleteRegistryKey,
                    Hive: entry.Hive,
                    View: entry.View,
                    RegistryKeyPath: entry.KeyPath)));
        }

        foreach (var entry in registeredApplications)
        {
            if (entry is null ||
                entry.CapabilitiesKeyExists ||
                string.IsNullOrWhiteSpace(entry.Name) ||
                string.IsNullOrWhiteSpace(entry.KeyPath))
            {
                continue;
            }

            results.Add(new ResidualItem(
                ResidualKind.RegistryRegisteredApplicationMissing,
                entry.Name.Trim(),
                entry.CapabilitiesPath,
                entry.CapabilitiesPath,
                entry.RegistryPath,
                null,
                new ResidualAction(
                    ResidualActionKind.DeleteRegistryValue,
                    Hive: entry.Hive,
                    View: entry.View,
                    RegistryKeyPath: entry.KeyPath,
                    ValueName: entry.Name.Trim())));
        }

        return results;
    }

    public static IReadOnlyList<ResidualItem> ScanEmptyFolders(IEnumerable<string> roots, int maxResults = 200)
    {
        Compat.ThrowIfNull(roots);
        var limit = Math.Max(0, maxResults);
        var results = new List<ResidualItem>();
        if (limit == 0)
        {
            return results;
        }

        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawRoot in roots)
        {
            if (string.IsNullOrWhiteSpace(rawRoot))
            {
                continue;
            }

            string root;
            try
            {
                root = PathNormalizer.Normalize(rawRoot);
                if (!Directory.Exists(root) ||
                    (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 ||
                    !seenRoots.Add(root))
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            WalkEmptyTree(root, isRoot: true, results, limit);
            if (results.Count >= limit)
            {
                break;
            }
        }

        return results
            .OrderBy(item => item.Location, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    public static IReadOnlyList<string> GetDefaultEmptyFolderRoots()
    {
        var candidates = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
        };
        return candidates.Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
    }

    private static bool WalkEmptyTree(string directory, bool isRoot, List<ResidualItem> results, int limit)
    {
        if (results.Count >= limit)
        {
            return false;
        }

        try
        {
            var attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.Directory) == 0 ||
                (attributes & FileAttributes.ReparsePoint) != 0 ||
                (!isRoot && (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0))
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        FileSystemInfo[] entries;
        try
        {
            entries = new DirectoryInfo(directory).GetFileSystemInfos();
        }
        catch
        {
            return false;
        }

        var emptyChildren = new List<string>();
        var hasContent = false;
        foreach (var entry in entries)
        {
            FileAttributes entryAttributes;
            try
            {
                entryAttributes = entry.Attributes;
            }
            catch
            {
                hasContent = true;
                continue;
            }

            if ((entryAttributes & FileAttributes.ReparsePoint) != 0)
            {
                hasContent = true;
                continue;
            }

            if ((entryAttributes & FileAttributes.Directory) != 0)
            {
                if (WalkEmptyTree(entry.FullName, isRoot: false, results, limit))
                {
                    emptyChildren.Add(entry.FullName);
                }
                else
                {
                    hasContent = true;
                }

                continue;
            }

            hasContent = true;
        }

        if (!hasContent && !isRoot)
        {
            // Collapse a completely empty subtree into its top-most folder;
            // the caller reports it only when its parent has other content.
            return true;
        }

        foreach (var child in emptyChildren)
        {
            if (results.Count >= limit)
            {
                break;
            }

            string normalized;
            try
            {
                normalized = PathNormalizer.Normalize(child);
            }
            catch
            {
                continue;
            }

            var name = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            results.Add(new ResidualItem(
                ResidualKind.EmptyFolder,
                name,
                Path.GetDirectoryName(normalized) ?? string.Empty,
                normalized,
                normalized,
                normalized,
                new ResidualAction(ResidualActionKind.DeleteEmptyDirectory, Path: normalized)));
        }

        return false;
    }

    public static IReadOnlyList<string> GetShortcutRoots()
    {
        var roots = new List<string>();
        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.DesktopDirectory,
                     Environment.SpecialFolder.CommonDesktopDirectory,
                     Environment.SpecialFolder.StartMenu,
                     Environment.SpecialFolder.CommonStartMenu,
                 })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            {
                roots.Add(path);
            }
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            var quickLaunch = Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch");
            if (Directory.Exists(quickLaunch))
            {
                roots.Add(quickLaunch);
            }

            foreach (var pinnedFolder in new[] { "TaskBar", "StartMenu" })
            {
                var path = Path.Combine(quickLaunch, "User Pinned", pinnedFolder);
                if (Directory.Exists(path))
                {
                    roots.Add(path);
                }
            }
        }

        return roots;
    }

    private static bool Exists(Func<string, bool> predicate, string path)
    {
        try
        {
            return predicate(path);
        }
        catch
        {
            // An inaccessible path is unknown, not proven missing.
            return true;
        }
    }

    private static bool IsUpdateRelease(string? releaseType)
    {
        if (string.IsNullOrWhiteSpace(releaseType))
        {
            return false;
        }

        return releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
               releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase) ||
               releaseType.Contains("Security", StringComparison.OrdinalIgnoreCase) ||
               releaseType.Contains("ServicePack", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeInstallLocation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            if (string.IsNullOrWhiteSpace(expanded) ||
                expanded.Contains('%') ||
                !Compat.IsPathFullyQualified(expanded) ||
                !PathSafety.IsLocalDrivePath(expanded))
            {
                return null;
            }

            var normalized = PathNormalizer.Normalize(expanded);
            if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var parent = Path.GetDirectoryName(normalized);
                return string.IsNullOrWhiteSpace(parent) ? null : PathNormalizer.Normalize(parent);
            }

            return normalized;
        }
        catch
        {
            return null;
        }
    }

    private static string? NormalizeTargetPath(string raw)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            if (string.IsNullOrWhiteSpace(expanded) ||
                expanded.Contains('%') ||
                !Compat.IsPathFullyQualified(expanded) ||
                !PathSafety.IsLocalDrivePath(expanded))
            {
                return null;
            }

            return Path.GetFullPath(expanded);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Reads Run / RunOnce registry startup entries (read-only).</summary>
public static class StartupRegistryReader
{
    public static IReadOnlyList<StartupRegistryEntry> ReadAll()
    {
        var results = new List<StartupRegistryEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Environment.Is64BitOperatingSystem)
        {
            ReadView(RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU", results, seen);
            ReadView(RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU (32-bit)", results, seen);
            ReadView(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM", results, seen);
            ReadView(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM (32-bit)", results, seen);
        }
        else
        {
            ReadView(RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU", results, seen);
            ReadView(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM", results, seen);
        }

        return results
            .OrderBy(entry => entry.RegistryPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ReadView(
        RegistryHive hive,
        RegistryView view,
        string displayHive,
        List<StartupRegistryEntry> results,
        HashSet<string> seen)
    {
        var paths = new[]
        {
            @"Software\Microsoft\Windows\CurrentVersion\Run",
            @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
        };

        foreach (var path in paths)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(path, writable: false);
                if (key is null)
                {
                    continue;
                }

                foreach (var valueName in key.GetValueNames())
                {
                    try
                    {
                        if (key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command ||
                            string.IsNullOrWhiteSpace(command))
                        {
                            continue;
                        }

                        var name = string.IsNullOrWhiteSpace(valueName) ? "(Default)" : valueName;
                        var registryPath = $@"{displayHive}\{path}\{name}";
                        if (seen.Add(registryPath))
                        {
                            results.Add(new StartupRegistryEntry(
                                name,
                                command,
                                registryPath,
                                hive,
                                view,
                                path,
                                valueName));
                        }
                    }
                    catch
                    {
                        // Skip inaccessible values; this audit is read-only.
                    }
                }
            }
            catch
            {
                // Registry access is optional; missing access yields no entries.
            }
        }
    }
}

/// <summary>Parses scheduled task XML definitions from the Tasks folder (read-only).</summary>
public static class ScheduledTaskReader
{
    private const long MaxTaskFileBytes = 4L * 1024 * 1024;

    public static IReadOnlyList<ScheduledTaskEntry> ReadAll(string tasksDirectory)
    {
        var results = new List<ScheduledTaskEntry>();
        if (string.IsNullOrWhiteSpace(tasksDirectory) || !Directory.Exists(tasksDirectory))
        {
            return results;
        }

        string[] files;
        try
        {
            files = Compat.EnumerateFilesRecursive(tasksDirectory, "*").ToArray();
        }
        catch
        {
            return results;
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length <= 0 || info.Length > MaxTaskFileBytes)
                {
                    continue;
                }

                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                var readerSettings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaxTaskFileBytes,
                };
                using var reader = XmlReader.Create(stream, readerSettings);
                var document = XDocument.Load(reader);
                var actions = new List<ScheduledTaskAction>();
                foreach (var exec in document.Descendants().Where(element =>
                             element.Name.LocalName.Equals("Exec", StringComparison.OrdinalIgnoreCase)))
                {
                    var command = exec.Elements()
                        .FirstOrDefault(element => element.Name.LocalName.Equals("Command", StringComparison.OrdinalIgnoreCase))
                        ?.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(command))
                    {
                        continue;
                    }

                    var arguments = exec.Elements()
                        .FirstOrDefault(element => element.Name.LocalName.Equals("Arguments", StringComparison.OrdinalIgnoreCase))
                        ?.Value?.Trim() ?? string.Empty;
                    actions.Add(new ScheduledTaskAction(command, arguments));
                }

                if (actions.Count == 0)
                {
                    continue;
                }

                var relative = Compat.GetRelativePath(tasksDirectory, file).Replace(Path.DirectorySeparatorChar, '\\');
                results.Add(new ScheduledTaskEntry("\\" + relative, file, actions));
            }
            catch
            {
                // Non-XML or inaccessible task definitions are skipped.
            }
        }

        return results
            .OrderBy(task => task.TaskName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>Reads Windows service registrations from CurrentControlSet (read-only).</summary>
public static class ServiceRegistryReader
{
    private const string ServicesRegistryPath = @"SYSTEM\CurrentControlSet\Services";

    public static IReadOnlyList<ServiceEntry> ReadAll()
    {
        var results = new List<ServiceEntry>();
        try
        {
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var servicesKey = baseKey.OpenSubKey(ServicesRegistryPath, writable: false);
            if (servicesKey is null)
            {
                return results;
            }

            foreach (var serviceName in servicesKey.GetSubKeyNames())
            {
                try
                {
                    using var serviceKey = servicesKey.OpenSubKey(serviceName, writable: false);
                    if (serviceKey is null)
                    {
                        continue;
                    }

                    var imagePath = serviceKey.GetValue("ImagePath") as string;
                    if (string.IsNullOrWhiteSpace(imagePath))
                    {
                        continue;
                    }

                    var displayName = serviceKey.GetValue("DisplayName") as string;
                    var executable = ResidualScanner.TryExtractServiceExecutablePath(imagePath);
                    results.Add(new ServiceEntry(
                        serviceName,
                        imagePath,
                        @"HKLM\" + ServicesRegistryPath + @"\" + serviceName,
                        executable,
                        displayName));
                }
                catch
                {
                    // Inaccessible individual service keys are ignored.
                }
            }
        }
        catch
        {
            // Registry access is best effort; other residual checks still run.
        }

        return results
            .OrderBy(entry => entry.ServiceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>Reads orphaned App Paths and RegisteredApplications registry entries.</summary>
public static class RegistryJunkReader
{
    private const string AppPathsPath = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
    private const string RegisteredApplicationsPath = @"Software\RegisteredApplications";

    public static IReadOnlyList<ResidualItem> ReadAll()
    {
        var appPaths = new List<AppPathEntry>();
        var registeredApplications = new List<RegisteredApplicationEntry>();
        try
        {
            ReadHive(RegistryHive.CurrentUser, RegistryView.Default, appPaths, registeredApplications);
            if (Environment.Is64BitOperatingSystem)
            {
                ReadHive(RegistryHive.LocalMachine, RegistryView.Registry64, appPaths, registeredApplications);
                ReadHive(RegistryHive.LocalMachine, RegistryView.Registry32, appPaths, registeredApplications);
            }
            else
            {
                ReadHive(RegistryHive.LocalMachine, RegistryView.Default, appPaths, registeredApplications);
            }
        }
        catch
        {
            // Registry scanning is best effort.
        }

        return ResidualScanner.FindRegistryJunk(appPaths, registeredApplications, File.Exists);
    }

    private static void ReadHive(
        RegistryHive hive,
        RegistryView view,
        List<AppPathEntry> appPaths,
        List<RegisteredApplicationEntry> registeredApplications)
    {
        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        try
        {
            using var appPathsKey = baseKey.OpenSubKey(AppPathsPath, writable: false);
            if (appPathsKey is not null)
            {
                foreach (var name in appPathsKey.GetSubKeyNames())
                {
                    try
                    {
                        using var subKey = appPathsKey.OpenSubKey(name, writable: false);
                        if (subKey is null)
                        {
                            continue;
                        }

                        var value = subKey.GetValue(string.Empty) as string;
                        var target = ResidualScanner.TryExtractServiceExecutablePath(value);
                        if (string.IsNullOrWhiteSpace(target))
                        {
                            continue;
                        }

                        var keyPath = AppPathsPath + "\\" + name;
                        appPaths.Add(new AppPathEntry(
                            name,
                            target,
                            hive,
                            view,
                            keyPath,
                            hive + "\\" + keyPath));
                    }
                    catch
                    {
                        // Ignore malformed individual App Paths keys.
                    }
                }
            }
        }
        catch
        {
            // Ignore inaccessible App Paths roots.
        }

        try
        {
            using var appsKey = baseKey.OpenSubKey(RegisteredApplicationsPath, writable: false);
            if (appsKey is not null)
            {
                foreach (var valueName in appsKey.GetValueNames())
                {
                    try
                    {
                        var data = appsKey.GetValue(valueName) as string;
                        if (string.IsNullOrWhiteSpace(data) || data.TrimStart().StartsWith("@", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var capabilitiesPath = data.Trim().TrimStart('\\');
                        if (string.IsNullOrWhiteSpace(capabilitiesPath))
                        {
                            continue;
                        }

                        bool exists;
                        try
                        {
                            using var capabilityKey = baseKey.OpenSubKey(capabilitiesPath, writable: false);
                            exists = capabilityKey is not null;
                        }
                        catch
                        {
                            // An unreadable capabilities key must not be reported as missing.
                            exists = true;
                        }

                        registeredApplications.Add(new RegisteredApplicationEntry(
                            valueName,
                            capabilitiesPath,
                            hive,
                            view,
                            RegisteredApplicationsPath,
                            hive + "\\" + RegisteredApplicationsPath + "\\" + valueName,
                            exists));
                    }
                    catch
                    {
                        // Ignore malformed individual registered application values.
                    }
                }
            }
        }
        catch
        {
            // Ignore inaccessible RegisteredApplications keys.
        }
    }
}

/// <summary>Reports common Windows usage traces (recent items, jump lists, Explorer MRU).</summary>
public static class UsageTraceReader
{
    public static IReadOnlyList<ResidualItem> ScanAll()
    {
        var results = new List<ResidualItem>();
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var recent = Path.Combine(appData, "Microsoft", "Windows", "Recent");
            AddDirectoryTrace(results, recent, "ResidualUsageTrace_Recent");
            AddDirectoryTrace(results, Path.Combine(recent, "AutomaticDestinations"), "ResidualUsageTrace_JumpLists");
            AddDirectoryTrace(results, Path.Combine(recent, "CustomDestinations"), "ResidualUsageTrace_CustomJumpLists");

            AddRegistryTrace(results, @"Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs", "ResidualUsageTrace_RecentDocs");
            AddRegistryTrace(results, @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU", "ResidualUsageTrace_RunDialog");
            AddRegistryTrace(results, @"Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths", "ResidualUsageTrace_TypedPaths");
        }
        catch
        {
            // Usage trace scanning is best effort and never blocks residual checks.
        }

        return results;
    }

    private static void AddDirectoryTrace(List<ResidualItem> results, string directory, string displayKey)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                return;
            }

            var entries = new DirectoryInfo(directory).GetFileSystemInfos();
            var hasFile = entries.Any(entry =>
                (entry.Attributes & FileAttributes.Directory) == 0 &&
                (entry.Attributes & FileAttributes.ReparsePoint) == 0);
            if (!hasFile)
            {
                return;
            }

            results.Add(new ResidualItem(
                ResidualKind.UsageTrace,
                Localization.Get(displayKey),
                string.Empty,
                directory,
                directory,
                directory,
                new ResidualAction(ResidualActionKind.ClearUsageTraceDirectory, Path: directory)));
        }
        catch
        {
            // Inaccessible trace locations are skipped.
        }
    }

    private static void AddRegistryTrace(List<ResidualItem> results, string keyPath, string displayKey)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
            using var key = baseKey.OpenSubKey(keyPath, writable: false);
            if (key is null)
            {
                return;
            }

            var meaningful = key.GetValueNames().Any(name =>
                                 !name.Equals("MRUList", StringComparison.OrdinalIgnoreCase) &&
                                 !name.Equals("MRUListEx", StringComparison.OrdinalIgnoreCase)) ||
                             key.GetSubKeyNames().Length > 0;
            if (!meaningful)
            {
                return;
            }

            var registryPath = @"HKCU\" + keyPath;
            results.Add(new ResidualItem(
                ResidualKind.UsageTrace,
                Localization.Get(displayKey),
                string.Empty,
                registryPath,
                registryPath,
                null,
                new ResidualAction(
                    ResidualActionKind.ClearUsageTraceRegistryKey,
                    Hive: RegistryHive.CurrentUser,
                    View: RegistryView.Default,
                    RegistryKeyPath: keyPath)));
        }
        catch
        {
            // Individual MRU keys are best effort.
        }
    }
}

/// <summary>Finds .lnk shortcuts under the given roots and reads their stored target paths.</summary>
public static class ShortcutScanner
{
    public static IReadOnlyList<ShortcutEntry> ReadAll(IEnumerable<string> roots)
    {
        var results = new List<ShortcutEntry>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawRoot in roots)
        {
            if (string.IsNullOrWhiteSpace(rawRoot))
            {
                continue;
            }

            string root;
            try
            {
                root = PathNormalizer.Normalize(rawRoot);
                if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            IEnumerable<string> files;
            try
            {
                files = Compat.EnumerateFilesRecursive(root, "*.lnk");
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                string normalized;
                try
                {
                    normalized = PathNormalizer.Normalize(file);
                }
                catch
                {
                    continue;
                }

                if (!seenFiles.Add(normalized))
                {
                    continue;
                }

                var target = ShellLinkTargetReader.TryRead(normalized);
                if (string.IsNullOrWhiteSpace(target))
                {
                    continue;
                }

                string expanded;
                try
                {
                    expanded = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(expanded) ||
                    expanded.Contains('%') ||
                    !Compat.IsPathFullyQualified(expanded) ||
                    !PathSafety.IsLocalDrivePath(expanded))
                {
                    continue;
                }

                try
                {
                    results.Add(new ShortcutEntry(normalized, Path.GetFullPath(expanded)));
                }
                catch
                {
                    // Skip malformed target paths.
                }
            }
        }

        return results
            .OrderBy(entry => entry.ShortcutPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>Reads the target path stored in a Windows .lnk file via WScript.Shell (read-only).</summary>
public static class ShellLinkTargetReader
{
    public static string? TryRead(string shortcutPath)
    {
        if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
        {
            return null;
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return null;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return null;
            }

            shortcut = shellType.InvokeMember(
                "CreateShortcut",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });
            if (shortcut is null)
            {
                return null;
            }

            return (shortcut.GetType().InvokeMember(
                "TargetPath",
                System.Reflection.BindingFlags.GetProperty,
                null,
                shortcut,
                null) as string)?.Trim();
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shortcut is not null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut))
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
            }

            if (shell is not null && System.Runtime.InteropServices.Marshal.IsComObject(shell))
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }
    }
}

/// <summary>Reads uninstall registry entries from HKCU and both HKLM views (read-only).</summary>
public static class UninstallRegistryReader
{
    public static IReadOnlyList<UninstallEntry> ReadAll()
    {
        var results = new List<UninstallEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ReadView(RegistryHive.CurrentUser, RegistryView.Default, results, seen);
        ReadView(RegistryHive.LocalMachine, RegistryView.Registry64, results, seen);
        ReadView(RegistryHive.LocalMachine, RegistryView.Registry32, results, seen);
        return results;
    }

    private static void ReadView(
        RegistryHive hive,
        RegistryView view,
        List<UninstallEntry> results,
        HashSet<string> seen)
    {
        const string uninstallPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(uninstallPath, writable: false);
            if (root is null)
            {
                return;
            }

            foreach (var subKeyName in root.GetSubKeyNames())
            {
                try
                {
                    using var key = root.OpenSubKey(subKeyName, writable: false);
                    if (key is null)
                    {
                        continue;
                    }

                    var displayName = key.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        continue;
                    }

                    var registryPath = $@"{hive}\{uninstallPath}\{subKeyName}";
                    if (!seen.Add(registryPath))
                    {
                        continue;
                    }

                    var systemComponent = key.GetValue("SystemComponent") is int systemValue && systemValue == 1;
                    results.Add(new UninstallEntry(
                        displayName,
                        key.GetValue("DisplayVersion") as string ?? string.Empty,
                        key.GetValue("Publisher") as string ?? string.Empty,
                        key.GetValue("InstallLocation") as string ?? string.Empty,
                        key.GetValue("UninstallString") as string ?? string.Empty,
                        registryPath,
                        systemComponent,
                        key.GetValue("ParentKeyName") as string,
                        key.GetValue("ReleaseType") as string,
                        hive,
                        view,
                        uninstallPath + "\\" + subKeyName));
                }
                catch
                {
                    // Skip inaccessible uninstall keys; this is a read-only audit.
                }
            }
        }
        catch
        {
            // Registry access is optional; missing access yields an empty result.
        }
    }
}

/// <summary>
/// Executes only the actions explicitly selected by the user in the residual
/// check list. Every action is validated again against allowed registry keys,
/// task/shortcut roots and protected directories before anything is changed.
/// </summary>
public static class ResidualDisposer
{
    private const string UninstallRegistryPrefix = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    private const string AppPathsRegistryPrefix = @"Software\Microsoft\Windows\CurrentVersion\App Paths\";
    private const string RegisteredApplicationsKey = @"Software\RegisteredApplications";

    private static readonly string[] UsageTraceRegistryKeys =
    {
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\TypedPaths",
    };

    private static readonly string[] StartupRegistryKeys =
    {
        @"Software\Microsoft\Windows\CurrentVersion\Run",
        @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
    };

    public static ResidualDisposeResult Dispose(
        IEnumerable<ResidualItem> items,
        IEnumerable<string>? shortcutRoots = null,
        string? tasksRoot = null,
        IEnumerable<string>? emptyFolderRoots = null)
    {
        Compat.ThrowIfNull(items);

        var roots = (shortcutRoots ?? ResidualScanner.GetShortcutRoots())
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .ToList();
        var defaultTasksRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "Tasks");
        var taskDirectory = tasksRoot ?? defaultTasksRoot;
        var emptyRoots = (emptyFolderRoots ?? ResidualScanner.GetDefaultEmptyFolderRoots())
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .ToList();

        var succeeded = 0;
        var skipped = 0;
        var failed = 0;
        var accessDenied = 0;
        var errors = new List<string>();
        foreach (var item in items)
        {
            if (item?.Action is null)
            {
                skipped++;
                continue;
            }

            var outcome = Execute(item.Action, roots, taskDirectory, emptyRoots, out var error);
            if (outcome == ResidualDisposeOutcome.Succeeded)
            {
                succeeded++;
            }
            else if (outcome == ResidualDisposeOutcome.Skipped)
            {
                skipped++;
            }
            else
            {
                failed++;
                if (outcome == ResidualDisposeOutcome.AccessDenied)
                {
                    accessDenied++;
                }

                if (!string.IsNullOrWhiteSpace(error))
                {
                    errors.Add(error);
                }
            }
        }

        return new ResidualDisposeResult(succeeded, skipped, failed, errors, accessDenied);
    }

    private static ResidualDisposeOutcome Execute(
        ResidualAction action,
        IReadOnlyList<string> shortcutRoots,
        string tasksRoot,
        IReadOnlyList<string> emptyFolderRoots,
        out string? error)
    {
        error = null;
        try
        {
            return action.Kind switch
            {
                ResidualActionKind.DeleteUninstallRegistryKey => DeleteUninstallKey(action),
                ResidualActionKind.DeleteStartupRegistryValue => DeleteStartupValue(action),
                ResidualActionKind.DeleteScheduledTask => DeleteScheduledTask(action, tasksRoot),
                ResidualActionKind.DeleteShortcut => DeleteShortcut(action, shortcutRoots),
                ResidualActionKind.DeleteLeftoverDirectory => DeleteLeftoverDirectory(action),
                ResidualActionKind.DeleteEmptyDirectory => DeleteEmptyDirectory(action, emptyFolderRoots),
                ResidualActionKind.DeleteService => DeleteServiceRegistration(action),
                ResidualActionKind.DeleteRegistryKey => DeleteRegistryKey(action),
                ResidualActionKind.DeleteRegistryValue => DeleteRegistryValue(action),
                ResidualActionKind.ClearUsageTraceDirectory => ClearUsageTraceDirectory(action),
                ResidualActionKind.ClearUsageTraceRegistryKey => ClearUsageTraceRegistryKey(action),
                _ => ResidualDisposeOutcome.Failed,
            };
        }
        catch (Exception ex) when (IsAccessDenied(ex))
        {
            error = ex.Message;
            return ResidualDisposeOutcome.AccessDenied;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            error = ex.Message;
            return ResidualDisposeOutcome.Failed;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return ResidualDisposeOutcome.Failed;
        }
    }

    private static bool IsAccessDenied(Exception exception) =>
        exception is UnauthorizedAccessException or System.Security.SecurityException ||
        (exception is IOException && exception.HResult == unchecked((int)0x80070005));

    private static ResidualDisposeOutcome DeleteUninstallKey(ResidualAction action)
    {
        if (action.Hive is null || action.View is null || string.IsNullOrWhiteSpace(action.RegistryKeyPath))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var fullPath = action.RegistryKeyPath.Trim();
        if (!fullPath.StartsWith(UninstallRegistryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var subKeyName = fullPath.Substring(UninstallRegistryPrefix.Length).Trim('\\');
        if (string.IsNullOrWhiteSpace(subKeyName) ||
            subKeyName.Contains("\\") ||
            subKeyName.Contains("/") ||
            subKeyName is "." or "..")
        {
            return ResidualDisposeOutcome.Failed;
        }

        using var baseKey = RegistryKey.OpenBaseKey(action.Hive.Value, action.View.Value);
        using var root = baseKey.OpenSubKey(UninstallRegistryPrefix.TrimEnd('\\'), writable: true);
        if (root is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        var exists = root.GetSubKeyNames().Any(name => name.Equals(subKeyName, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        root.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome DeleteStartupValue(ResidualAction action)
    {
        if (action.Hive is null ||
            action.View is null ||
            string.IsNullOrWhiteSpace(action.RegistryKeyPath) ||
            action.ValueName is null)
        {
            return ResidualDisposeOutcome.Failed;
        }

        var keyPath = action.RegistryKeyPath.Trim().TrimEnd('\\');
        if (!StartupRegistryKeys.Any(allowed => allowed.Equals(keyPath, StringComparison.OrdinalIgnoreCase)))
        {
            return ResidualDisposeOutcome.Failed;
        }

        using var baseKey = RegistryKey.OpenBaseKey(action.Hive.Value, action.View.Value);
        using var key = baseKey.OpenSubKey(keyPath, writable: true);
        if (key is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        var actualName = key.GetValueNames()
            .FirstOrDefault(name => name.Equals(action.ValueName, StringComparison.OrdinalIgnoreCase));
        if (actualName is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        key.DeleteValue(actualName, throwOnMissingValue: false);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome DeleteRegistryKey(ResidualAction action)
    {
        if (action.Hive is null || action.View is null || string.IsNullOrWhiteSpace(action.RegistryKeyPath))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var keyPath = action.RegistryKeyPath.Trim();
        if (!keyPath.StartsWith(AppPathsRegistryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var subKeyName = keyPath.Substring(AppPathsRegistryPrefix.Length).Trim('\\');
        if (string.IsNullOrWhiteSpace(subKeyName) ||
            subKeyName.Contains("\\") ||
            subKeyName.Contains("/") ||
            subKeyName is "." or "..")
        {
            return ResidualDisposeOutcome.Failed;
        }

        using var baseKey = RegistryKey.OpenBaseKey(action.Hive.Value, action.View.Value);
        using var parent = baseKey.OpenSubKey(AppPathsRegistryPrefix.TrimEnd('\\'), writable: true);
        if (parent is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        var actualName = parent.GetSubKeyNames()
            .FirstOrDefault(name => name.Equals(subKeyName, StringComparison.OrdinalIgnoreCase));
        if (actualName is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        using (var key = parent.OpenSubKey(actualName, writable: false))
        {
            var value = key?.GetValue(string.Empty) as string;
            var target = ResidualScanner.TryExtractServiceExecutablePath(value);
            if (target is null || File.Exists(target))
            {
                return ResidualDisposeOutcome.Skipped;
            }
        }

        parent.DeleteSubKeyTree(actualName, throwOnMissingSubKey: false);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome DeleteRegistryValue(ResidualAction action)
    {
        if (action.Hive is null ||
            action.View is null ||
            string.IsNullOrWhiteSpace(action.RegistryKeyPath) ||
            action.ValueName is null ||
            !action.RegistryKeyPath.Trim().TrimEnd('\\').Equals(RegisteredApplicationsKey, StringComparison.OrdinalIgnoreCase))
        {
            return ResidualDisposeOutcome.Failed;
        }

        using var baseKey = RegistryKey.OpenBaseKey(action.Hive.Value, action.View.Value);
        using var key = baseKey.OpenSubKey(RegisteredApplicationsKey, writable: true);
        if (key is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        var actualName = key.GetValueNames()
            .FirstOrDefault(name => name.Equals(action.ValueName, StringComparison.OrdinalIgnoreCase));
        if (actualName is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        var data = key.GetValue(actualName) as string;
        if (string.IsNullOrWhiteSpace(data) || data.TrimStart().StartsWith("@", StringComparison.Ordinal))
        {
            return ResidualDisposeOutcome.Skipped;
        }

        var capabilitiesPath = data.Trim().TrimStart('\\');
        if (string.IsNullOrWhiteSpace(capabilitiesPath))
        {
            return ResidualDisposeOutcome.Skipped;
        }

        using (var capabilityKey = baseKey.OpenSubKey(capabilitiesPath, writable: false))
        {
            if (capabilityKey is not null)
            {
                return ResidualDisposeOutcome.Skipped;
            }
        }

        key.DeleteValue(actualName, throwOnMissingValue: false);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome ClearUsageTraceDirectory(ResidualAction action)
    {
        var normalized = NormalizePathOrNull(action.Path);
        if (normalized is null || !GetUsageTraceDirectories().Any(dir => PathSafety.PathsEqual(normalized, dir)))
        {
            return ResidualDisposeOutcome.Failed;
        }

        if (!Directory.Exists(normalized))
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        if ((File.GetAttributes(normalized) & FileAttributes.ReparsePoint) != 0 ||
            SafeDirectoryWalker.HasReparsePointAncestor(normalized))
        {
            return ResidualDisposeOutcome.Failed;
        }

        foreach (var entry in new DirectoryInfo(normalized).GetFileSystemInfos())
        {
            if ((entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                continue;
            }

            try
            {
                if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(entry.FullName, entry.Attributes & ~FileAttributes.ReadOnly);
                }

                File.Delete(entry.FullName);
            }
            catch (Exception ex) when (IsAccessDenied(ex))
            {
                return ResidualDisposeOutcome.AccessDenied;
            }
            catch
            {
                return ResidualDisposeOutcome.Failed;
            }
        }

        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome ClearUsageTraceRegistryKey(ResidualAction action)
    {
        if (action.Hive != RegistryHive.CurrentUser ||
            action.View is null ||
            string.IsNullOrWhiteSpace(action.RegistryKeyPath))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var keyPath = action.RegistryKeyPath.Trim().TrimEnd('\\');
        if (!UsageTraceRegistryKeys.Any(allowed => allowed.Equals(keyPath, StringComparison.OrdinalIgnoreCase)))
        {
            return ResidualDisposeOutcome.Failed;
        }

        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, action.View.Value);
        using var key = baseKey.OpenSubKey(keyPath, writable: true);
        if (key is null)
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        foreach (var subKey in key.GetSubKeyNames())
        {
            key.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
        }

        foreach (var valueName in key.GetValueNames())
        {
            key.DeleteValue(valueName, throwOnMissingValue: false);
        }

        return ResidualDisposeOutcome.Succeeded;
    }

    private static IReadOnlyList<string> GetUsageTraceDirectories()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var recent = Path.Combine(appData, "Microsoft", "Windows", "Recent");
        return new[]
            {
                recent,
                Path.Combine(recent, "AutomaticDestinations"),
                Path.Combine(recent, "CustomDestinations"),
            }
            .Select(NormalizePathOrNull)
            .Where(path => path is not null)
            .Cast<string>()
            .ToList();
    }

    private static ResidualDisposeOutcome DeleteScheduledTask(ResidualAction action, string tasksRoot)
    {
        if (string.IsNullOrWhiteSpace(action.TaskName))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var taskName = action.TaskName.Trim();
        if (!IsSafeTaskName(taskName))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var normalizedTasksRoot = NormalizePathOrNull(tasksRoot);
        if (normalizedTasksRoot is null)
        {
            return ResidualDisposeOutcome.Failed;
        }

        var defaultTasksRoot = NormalizePathOrNull(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "Tasks"));
        var isDefaultRoot = defaultTasksRoot is not null &&
                            PathSafety.PathsEqual(normalizedTasksRoot, defaultTasksRoot);

        if (isDefaultRoot && TryDeleteTaskViaCom(taskName))
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        // Fallback (also used by isolated tests): remove only the task definition
        // file when it is strictly inside the Tasks directory and is not a link.
        var taskFile = NormalizePathOrNull(action.TaskFile);
        if (taskFile is null ||
            !PathSafety.IsSubPath(taskFile, normalizedTasksRoot) ||
            SafeDirectoryWalker.HasReparsePointAncestor(taskFile))
        {
            return ResidualDisposeOutcome.Failed;
        }

        if (!File.Exists(taskFile))
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        var attributes = File.GetAttributes(taskFile);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            return ResidualDisposeOutcome.Failed;
        }

        File.Delete(taskFile);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static bool IsSafeTaskName(string taskName)
    {
        if (string.IsNullOrWhiteSpace(taskName) ||
            taskName.Length < 2 ||
            taskName[0] != '\\' ||
            taskName[1] == '\\')
        {
            return false;
        }

        foreach (var segment in taskName.Substring(1).Split('\\'))
        {
            if (string.IsNullOrWhiteSpace(segment) ||
                segment == "." ||
                segment == ".." ||
                segment.IndexOf('/') >= 0 ||
                segment.IndexOf('\0') >= 0)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryDeleteTaskViaCom(string taskName)
    {
        object? service = null;
        object? folder = null;
        try
        {
            var serviceType = Type.GetTypeFromProgID("Schedule.Service");
            if (serviceType is null)
            {
                return false;
            }

            service = Activator.CreateInstance(serviceType);
            if (service is null)
            {
                return false;
            }

            dynamic scheduler = service;
            scheduler.Connect();
            var trimmed = taskName.TrimStart('\\');
            var lastSlash = trimmed.LastIndexOf('\\');
            var folderPath = lastSlash > 0 ? "\\" + trimmed.Substring(0, lastSlash) : "\\";
            var leafName = lastSlash >= 0 ? trimmed.Substring(lastSlash + 1) : trimmed;
            if (string.IsNullOrWhiteSpace(leafName))
            {
                return false;
            }

            folder = scheduler.GetFolder(folderPath);
            dynamic taskFolder = folder;
            taskFolder.DeleteTask(leafName, 0);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (folder is not null && System.Runtime.InteropServices.Marshal.IsComObject(folder))
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(folder);
            }

            if (service is not null && System.Runtime.InteropServices.Marshal.IsComObject(service))
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(service);
            }
        }
    }

    private static ResidualDisposeOutcome DeleteShortcut(ResidualAction action, IReadOnlyList<string> shortcutRoots)
    {
        var normalized = NormalizePathOrNull(action.Path);
        if (normalized is null || !normalized.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return ResidualDisposeOutcome.Failed;
        }

        if (!File.Exists(normalized))
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        if (SafeDirectoryWalker.HasReparsePointAncestor(normalized))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var inAllowedRoot = shortcutRoots.Any(root =>
        {
            var normalizedRoot = NormalizePathOrNull(root);
            return normalizedRoot is not null && PathSafety.IsSubPath(normalized, normalizedRoot);
        });
        if (!inAllowedRoot)
        {
            return ResidualDisposeOutcome.Failed;
        }

        var attributes = File.GetAttributes(normalized);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            return ResidualDisposeOutcome.Failed;
        }

        // Re-check at execution time: if the target was restored or can no longer
        // be read safely, keep the shortcut.
        var target = ShellLinkTargetReader.TryRead(normalized);
        if (string.IsNullOrWhiteSpace(target))
        {
            return ResidualDisposeOutcome.Skipped;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
            if (expanded.Contains('%') || File.Exists(expanded) || Directory.Exists(expanded))
            {
                return ResidualDisposeOutcome.Skipped;
            }
        }
        catch
        {
            return ResidualDisposeOutcome.Skipped;
        }

        File.Delete(normalized);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome DeleteLeftoverDirectory(ResidualAction action)
    {
        var normalized = NormalizePathOrNull(action.Path);
        if (normalized is null || !IsSafeResidualDirectory(normalized))
        {
            return ResidualDisposeOutcome.Failed;
        }

        var hasRegistryTarget =
            action.Hive is not null &&
            action.View is not null &&
            !string.IsNullOrWhiteSpace(action.RegistryKeyPath);

        if (Directory.Exists(normalized))
        {
            var attributes = File.GetAttributes(normalized);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return ResidualDisposeOutcome.Failed;
            }

            var treeOutcome = DeleteDirectoryTree(normalized);
            if (treeOutcome != ResidualDisposeOutcome.Succeeded)
            {
                return treeOutcome;
            }
        }
        else if (File.Exists(normalized))
        {
            return ResidualDisposeOutcome.Failed;
        }

        if (hasRegistryTarget)
        {
            return DeleteUninstallKey(action);
        }

        return ResidualDisposeOutcome.Succeeded;
    }

    private static ResidualDisposeOutcome DeleteEmptyDirectory(ResidualAction action, IReadOnlyList<string> emptyFolderRoots)
    {
        var normalized = NormalizePathOrNull(action.Path);
        if (normalized is null || !IsSafeEmptyDirectory(normalized, emptyFolderRoots))
        {
            return ResidualDisposeOutcome.Failed;
        }

        if (!Directory.Exists(normalized))
        {
            return ResidualDisposeOutcome.Succeeded;
        }

        if (!IsEmptyDirectoryTree(normalized, depth: 0))
        {
            // A file or link appeared after the scan: keep the whole folder so
            // the user can review it instead of deleting user data.
            return ResidualDisposeOutcome.Skipped;
        }

        DeleteEmptyDirectoryTree(normalized, depth: 0);
        return ResidualDisposeOutcome.Succeeded;
    }

    private static bool IsEmptyDirectoryTree(string directory, int depth)
    {
        if (depth > 64)
        {
            return false;
        }

        var attributes = File.GetAttributes(directory);
        if ((attributes & FileAttributes.Directory) == 0 ||
            (attributes & FileAttributes.ReparsePoint) != 0 ||
            SafeDirectoryWalker.HasReparsePointAncestor(directory))
        {
            return false;
        }

        var entries = new DirectoryInfo(directory).GetFileSystemInfos();
        foreach (var entry in entries)
        {
            var entryAttributes = entry.Attributes;
            if ((entryAttributes & FileAttributes.ReparsePoint) != 0 ||
                (entryAttributes & FileAttributes.Directory) == 0)
            {
                return false;
            }

            if (!IsEmptyDirectoryTree(entry.FullName, depth + 1))
            {
                return false;
            }
        }

        return true;
    }

    private static void DeleteEmptyDirectoryTree(string directory, int depth)
    {
        if (depth > 64)
        {
            return;
        }

        var entries = new DirectoryInfo(directory).GetFileSystemInfos();
        foreach (var entry in entries)
        {
            if ((entry.Attributes & FileAttributes.Directory) != 0 &&
                (entry.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                DeleteEmptyDirectoryTree(entry.FullName, depth + 1);
            }
        }

        Directory.Delete(directory, recursive: false);
    }

    public static bool IsSafeEmptyDirectory(string path, IEnumerable<string>? allowedRoots = null)
    {
        var normalized = NormalizePathOrNull(path);
        if (normalized is null || !PathSafety.IsLocalDrivePath(normalized))
        {
            return false;
        }

        var driveRoot = Path.GetPathRoot(normalized);
        if (string.IsNullOrWhiteSpace(driveRoot) || PathSafety.PathsEqual(normalized, driveRoot))
        {
            return false;
        }

        var roots = (allowedRoots ?? ResidualScanner.GetDefaultEmptyFolderRoots())
            .Select(NormalizePathOrNull)
            .Where(root => root is not null)
            .Cast<string>()
            .ToList();
        var isInsideAllowedRoot = roots.Any(root =>
            PathSafety.IsSubPath(normalized, root) && !PathSafety.PathsEqual(normalized, root));
        if (!isInsideAllowedRoot)
        {
            return false;
        }

        try
        {
            if (SafeDirectoryWalker.HasReparsePointAncestor(normalized))
            {
                return false;
            }

            if (Directory.Exists(normalized) &&
                (File.GetAttributes(normalized) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        return true;
    }

    private static ResidualDisposeOutcome DeleteServiceRegistration(ResidualAction action)
    {
        var serviceName = action.ServiceName?.Trim();
        if (string.IsNullOrWhiteSpace(serviceName) ||
            serviceName.Length > 256 ||
            serviceName.IndexOfAny(new[] { '\\', '/', '\0' }) >= 0 ||
            serviceName is "." or "..")
        {
            return ResidualDisposeOutcome.Failed;
        }

        // Re-check the service image at execution time: never delete a service
        // whose binary has been restored or whose ImagePath cannot be parsed.
        string? imagePath;
        try
        {
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var serviceKey = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName, writable: false);
            if (serviceKey is null)
            {
                return ResidualDisposeOutcome.Succeeded;
            }

            imagePath = serviceKey.GetValue("ImagePath") as string;
        }
        catch (Exception ex) when (IsAccessDenied(ex))
        {
            return ResidualDisposeOutcome.AccessDenied;
        }

        var executable = ResidualScanner.TryExtractServiceExecutablePath(imagePath);
        if (executable is null || File.Exists(executable))
        {
            return ResidualDisposeOutcome.Skipped;
        }

        return DeleteServiceNative(serviceName);
    }

    private static ResidualDisposeOutcome DeleteServiceNative(string serviceName)
    {
        const uint ScManagerConnect = 0x0001;
        const uint ServiceDelete = 0x00010000;
        var manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            var errorCode = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            if (errorCode == 5)
            {
                return ResidualDisposeOutcome.AccessDenied;
            }

            throw new InvalidOperationException(new System.ComponentModel.Win32Exception(errorCode).Message);
        }

        try
        {
            var service = OpenService(manager, serviceName, ServiceDelete);
            if (service == IntPtr.Zero)
            {
                var errorCode = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (errorCode == 1060)
                {
                    return ResidualDisposeOutcome.Succeeded;
                }

                if (errorCode == 5)
                {
                    return ResidualDisposeOutcome.AccessDenied;
                }

                throw new InvalidOperationException(new System.ComponentModel.Win32Exception(errorCode).Message);
            }

            try
            {
                if (DeleteService(service))
                {
                    return ResidualDisposeOutcome.Succeeded;
                }

                var errorCode = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (errorCode == 1060 || errorCode == 1072)
                {
                    return ResidualDisposeOutcome.Succeeded;
                }

                if (errorCode == 5)
                {
                    return ResidualDisposeOutcome.AccessDenied;
                }

                throw new InvalidOperationException(new System.ComponentModel.Win32Exception(errorCode).Message);
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr serviceManager, string serviceName, uint desiredAccess);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DeleteService(IntPtr service);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    public static bool IsSafeResidualDirectory(string path)
    {
        var normalized = NormalizePathOrNull(path);
        if (normalized is null || !PathSafety.IsLocalDrivePath(normalized))
        {
            return false;
        }

        var driveRoot = Path.GetPathRoot(normalized);
        if (string.IsNullOrWhiteSpace(driveRoot) || PathSafety.PathsEqual(normalized, driveRoot))
        {
            return false;
        }

        var relative = normalized.Length > driveRoot.Length ? normalized.Substring(driveRoot.Length) : string.Empty;
        var segments = relative.Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        if (segments[0].Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
            segments[0].Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
            segments[0].Equals("Recovery", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Never treat a whole user profile (C:\Users\<name>, Public, Default,
        // All Users) as a disposable leftover directory.
        if (segments[0].Equals("Users", StringComparison.OrdinalIgnoreCase) && segments.Length <= 2)
        {
            return false;
        }

        try
        {
            if (Directory.Exists(normalized) &&
                ((File.GetAttributes(normalized) & FileAttributes.ReparsePoint) != 0 ||
                 SafeDirectoryWalker.HasReparsePointAncestor(normalized)))
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        var env = CleanerEnvironment.FromMachine();
        var commonDocuments = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
        var publicRoot = Environment.GetEnvironmentVariable("PUBLIC");
        if (string.IsNullOrWhiteSpace(publicRoot) && !string.IsNullOrWhiteSpace(commonDocuments))
        {
            publicRoot = Path.GetDirectoryName(commonDocuments);
        }

        var protectedExactOrAncestors = new List<string?>
        {
            env.UserProfile,
            env.LocalAppData,
            env.RoamingAppData,
            env.ProgramData,
            env.SystemRoot,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            commonDocuments,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            publicRoot,
        };

        foreach (var root in protectedExactOrAncestors)
        {
            if (!string.IsNullOrWhiteSpace(root) && PathSafety.IsSameOrAncestor(normalized, root))
            {
                return false;
            }
        }

        var userFolders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            commonDocuments,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            publicRoot,
            Path.Combine(env.UserProfile, "Downloads"),
            Path.Combine(env.UserProfile, "OneDrive"),
        };
        foreach (var folder in userFolders)
        {
            if (!string.IsNullOrWhiteSpace(folder) && PathSafety.IsSubPath(normalized, folder))
            {
                return false;
            }
        }

        // Leftover directories may live in the current user's profile, but never
        // in another profile, the Public profile, Default or All Users.
        var usersRoot = Path.GetDirectoryName(env.UserProfile);
        if (!string.IsNullOrWhiteSpace(usersRoot) &&
            PathSafety.IsSubPath(normalized, usersRoot) &&
            !PathSafety.IsSubPath(normalized, env.UserProfile))
        {
            return false;
        }

        var protectedSubtrees = new[]
        {
            env.SystemRoot,
            Path.Combine(env.LocalAppData, "Microsoft"),
            Path.Combine(env.LocalAppData, "Packages"),
            Path.Combine(env.RoamingAppData, "Microsoft"),
            Path.Combine(env.ProgramData, "Microsoft"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"),
        };
        foreach (var subtree in protectedSubtrees)
        {
            if (!string.IsNullOrWhiteSpace(subtree) && PathSafety.IsSubPath(normalized, subtree))
            {
                return false;
            }
        }

        return true;
    }

    private static ResidualDisposeOutcome DeleteDirectoryTree(string directory)
    {
        try
        {
            var directoryAttributes = File.GetAttributes(directory);
            if ((directoryAttributes & FileAttributes.Directory) == 0 ||
                (directoryAttributes & FileAttributes.ReparsePoint) != 0 ||
                SafeDirectoryWalker.HasReparsePointAncestor(directory))
            {
                return ResidualDisposeOutcome.Failed;
            }
        }
        catch (Exception ex) when (IsAccessDenied(ex))
        {
            return ResidualDisposeOutcome.AccessDenied;
        }
        catch
        {
            return ResidualDisposeOutcome.Failed;
        }

        FileSystemInfo[] entries;
        try
        {
            entries = new DirectoryInfo(directory).GetFileSystemInfos();
        }
        catch (Exception ex) when (IsAccessDenied(ex))
        {
            return ResidualDisposeOutcome.AccessDenied;
        }
        catch
        {
            return ResidualDisposeOutcome.Failed;
        }

        var outcome = ResidualDisposeOutcome.Succeeded;
        foreach (var entry in entries)
        {
            FileAttributes attributes;
            try
            {
                attributes = entry.Attributes;
            }
            catch (Exception ex) when (IsAccessDenied(ex))
            {
                outcome = Worst(outcome, ResidualDisposeOutcome.AccessDenied);
                continue;
            }
            catch
            {
                outcome = Worst(outcome, ResidualDisposeOutcome.Failed);
                continue;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                // Never follow or delete a junction/symlink; leave the folder for
                // manual review and report partial failure.
                outcome = Worst(outcome, ResidualDisposeOutcome.Failed);
                continue;
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                outcome = Worst(outcome, DeleteDirectoryTree(entry.FullName));
                continue;
            }

            try
            {
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(entry.FullName, attributes & ~FileAttributes.ReadOnly);
                }

                File.Delete(entry.FullName);
            }
            catch (Exception ex) when (IsAccessDenied(ex))
            {
                outcome = Worst(outcome, ResidualDisposeOutcome.AccessDenied);
            }
            catch
            {
                outcome = Worst(outcome, ResidualDisposeOutcome.Failed);
            }
        }

        try
        {
            var latestAttributes = File.GetAttributes(directory);
            if ((latestAttributes & FileAttributes.ReparsePoint) != 0)
            {
                return Worst(outcome, ResidualDisposeOutcome.Failed);
            }

            Directory.Delete(directory, recursive: false);
        }
        catch (Exception ex) when (IsAccessDenied(ex))
        {
            outcome = Worst(outcome, ResidualDisposeOutcome.AccessDenied);
        }
        catch
        {
            outcome = Worst(outcome, ResidualDisposeOutcome.Failed);
        }

        return outcome;
    }

    private static ResidualDisposeOutcome Worst(ResidualDisposeOutcome left, ResidualDisposeOutcome right)
    {
        if (left == ResidualDisposeOutcome.AccessDenied || right == ResidualDisposeOutcome.AccessDenied)
        {
            return ResidualDisposeOutcome.AccessDenied;
        }

        if (left == ResidualDisposeOutcome.Failed || right == ResidualDisposeOutcome.Failed)
        {
            return ResidualDisposeOutcome.Failed;
        }

        return left == ResidualDisposeOutcome.Skipped || right == ResidualDisposeOutcome.Skipped
            ? ResidualDisposeOutcome.Skipped
            : ResidualDisposeOutcome.Succeeded;
    }

    private static string? NormalizePathOrNull(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return PathNormalizer.Normalize(path);
        }
        catch
        {
            return null;
        }
    }
}

public sealed record ResidualDisposeResult(
    int Succeeded,
    int Skipped,
    int Failed,
    IReadOnlyList<string> Errors,
    int AccessDenied = 0)
{
    public int Total => Succeeded + Skipped + Failed;
}

internal enum ResidualDisposeOutcome
{
    Succeeded,
    Skipped,
    Failed,
    AccessDenied,
}

/// <summary>
/// Heuristically classifies residual disposal actions that need an elevated
/// (administrator) token on a default Windows installation. The app runs as
/// asInvoker and never elevates by itself; this classification only drives UI
/// hints and never widens what the disposer is allowed to touch.
/// </summary>
public static class ResidualElevation
{
    public static bool RequiresElevation(ResidualAction? action)
    {
        if (action is null)
        {
            return false;
        }

        return action.Kind switch
        {
            ResidualActionKind.DeleteUninstallRegistryKey or ResidualActionKind.DeleteStartupRegistryValue =>
                action.Hive == RegistryHive.LocalMachine,
            ResidualActionKind.DeleteScheduledTask => true,
            ResidualActionKind.DeleteService => true,
            ResidualActionKind.DeleteShortcut => IsUnderCommonShortcutRoot(action.Path),
            ResidualActionKind.DeleteLeftoverDirectory =>
                action.Hive == RegistryHive.LocalMachine || IsMachineWidePath(action.Path),
            ResidualActionKind.DeleteEmptyDirectory => false,
            ResidualActionKind.DeleteRegistryKey or ResidualActionKind.DeleteRegistryValue =>
                action.Hive == RegistryHive.LocalMachine,
            ResidualActionKind.ClearUsageTraceDirectory or ResidualActionKind.ClearUsageTraceRegistryKey => false,
            _ => false,
        };
    }

    private static bool IsUnderCommonShortcutRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        foreach (var folder in new[]
                 {
                     Environment.SpecialFolder.CommonDesktopDirectory,
                     Environment.SpecialFolder.CommonStartMenu,
                 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(root) && PathSafety.IsSubPath(path, root))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMachineWidePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        };
        foreach (var root in roots)
        {
            if (!string.IsNullOrWhiteSpace(root) && PathSafety.IsSubPath(path, root))
            {
                return true;
            }
        }

        return false;
    }
}
