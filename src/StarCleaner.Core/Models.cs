using System.Globalization;

namespace StarCleaner.Core;

/// <summary>Supported cleanup categories. Order is also the display order.</summary>
public enum CleanCategoryKind
{
    SystemTemp,
    BrowserCache,
    AppCache,
    ErrorReports,
    RecycleBin,
}

public static class CleanerDefaults
{
    /// <summary>Temp/log files touched within this window are left alone.</summary>
    public const int RecentFileGraceMinutes = 10;

    public static readonly TimeSpan RecentFileGracePeriod = TimeSpan.FromMinutes(RecentFileGraceMinutes);
}

/// <summary>Immutable description of one location that may be cleaned.</summary>
public sealed class CleanTarget
{
    public CleanTarget(
        string id,
        string name,
        string path,
        string displayPath,
        bool skipRecentFiles = false,
        IReadOnlyList<string>? includeFilePatterns = null,
        bool recursive = true)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Target id is required.", nameof(id));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Target name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Target path is required.", nameof(path));

        var patterns = (includeFilePatterns ?? Array.Empty<string>())
            .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
            .Select(pattern => pattern.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (patterns.Any(pattern =>
                pattern.Length == 0 ||
                pattern.Contains('\\') ||
                pattern.Contains('/') ||
                pattern.Contains("..", StringComparison.Ordinal)))
        {
            throw new ArgumentException("Include patterns must be simple file-name wildcards without path separators.", nameof(includeFilePatterns));
        }

        Id = id;
        Name = name;
        Path = path;
        DisplayPath = string.IsNullOrWhiteSpace(displayPath) ? path : displayPath;
        SkipRecentFiles = skipRecentFiles;
        IncludeFilePatterns = patterns;
        Recursive = recursive;
    }

    public string Id { get; }

    public string Name { get; }

    /// <summary>Absolute folder path.</summary>
    public string Path { get; }

    /// <summary>Short, human friendly representation shown in the UI.</summary>
    public string DisplayPath { get; }

    /// <summary>When true, items created or modified inside the grace period are skipped.</summary>
    public bool SkipRecentFiles { get; }

    /// <summary>
    /// Optional file-name wildcard allowlist (for example <c>thumbcache_*.db</c>).
    /// When present, only matching files directly under the target root are
    /// eligible; sibling files and folders in a shared directory are untouched.
    /// </summary>
    public IReadOnlyList<string> IncludeFilePatterns { get; }

    /// <summary>When false, only the target root is inspected (no subfolders).</summary>
    public bool Recursive { get; }

    public bool HasFilePatterns => IncludeFilePatterns.Count > 0;
}

public sealed class CleanCategory
{
    public CleanCategory(
        CleanCategoryKind kind,
        string title,
        string description,
        string expandedNote,
        IReadOnlyList<CleanTarget> targets,
        bool isRecycleBin = false)
    {
        Kind = kind;
        Title = title;
        Description = description;
        ExpandedNote = expandedNote;
        Targets = targets ?? Array.Empty<CleanTarget>();
        IsRecycleBin = isRecycleBin;
    }

    public CleanCategoryKind Kind { get; }

    public string Title { get; }

    public string Description { get; }

    public string ExpandedNote { get; }

    public IReadOnlyList<CleanTarget> Targets { get; }

    public bool IsRecycleBin { get; }
}

/// <summary>Immutable set of categories and targets used by the scan/clean engine.</summary>
public sealed class CleanCatalog
{
    /// <summary>
    /// Marker file written on first launch of a sandbox folder. Existing non-empty
    /// folders without this marker are rejected so --sandbox cannot be pointed at
    /// an unrelated folder that happens to contain temp/browser/logs subfolders.
    /// </summary>
    public const string SandboxMarkerFileName = ".starcleaner-sandbox";

    private readonly Dictionary<CleanCategoryKind, CleanCategory> _byKind;

    public CleanCatalog(IReadOnlyList<CleanCategory> categories, CleanerEnvironment environment)
    {
        Categories = categories ?? throw new ArgumentNullException(nameof(categories));
        Environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _byKind = categories.ToDictionary(category => category.Kind);
    }

    public IReadOnlyList<CleanCategory> Categories { get; }

    public CleanerEnvironment Environment { get; }

    public CleanCategory GetCategory(CleanCategoryKind kind) =>
        _byKind.TryGetValue(kind, out var category)
            ? category
            : throw new KeyNotFoundException($"Unknown cleanup category: {kind}");

    public static CleanCatalog CreateDefault(CleanerEnvironment? environment = null) =>
        CleanCatalogFactory.CreateDefault(environment ?? CleanerEnvironment.FromMachine());

    /// <summary>
    /// Creates a catalog whose targets live entirely inside <paramref name="sandboxRoot"/>.
    /// Intended for safe trials, UI verification and automated tests.
    /// </summary>
    public static CleanCatalog CreateSandbox(string sandboxRoot) =>
        CleanCatalogFactory.CreateSandbox(sandboxRoot);
}

public sealed record CleanerEnvironment(
    string UserProfile,
    string LocalAppData,
    string RoamingAppData,
    string Temp,
    string SystemRoot,
    string ProgramData,
    string? SandboxRoot = null)
{
    public static CleanerEnvironment FromMachine()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(systemRoot))
        {
            systemRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        }

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(programData))
        {
            programData = Environment.GetEnvironmentVariable("ProgramData") ?? @"C:\ProgramData";
        }

        var temp = Environment.GetEnvironmentVariable("TEMP");
        if (string.IsNullOrWhiteSpace(temp))
        {
            temp = Path.Combine(localAppData, "Temp");
        }

        return new CleanerEnvironment(
            NormalizeOrFallback(userProfile, @"C:\Users\Default"),
            NormalizeOrFallback(localAppData, Path.Combine(userProfile, "AppData", "Local")),
            NormalizeOrFallback(roamingAppData, Path.Combine(userProfile, "AppData", "Roaming")),
            NormalizeOrFallback(temp, Path.Combine(localAppData, "Temp")),
            NormalizeOrFallback(systemRoot, @"C:\Windows"),
            NormalizeOrFallback(programData, @"C:\ProgramData"));
    }

    private static string NormalizeOrFallback(string? value, string fallback)
    {
        var candidate = string.IsNullOrWhiteSpace(value) ? fallback : value;
        try
        {
            return PathNormalizer.Normalize(candidate);
        }
        catch
        {
            return PathNormalizer.Normalize(Path.IsPathFullyQualified(fallback) ? fallback : @"C:\Windows");
        }
    }
}

public static class PathNormalizer
{
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path is required.", nameof(path));
        }

        var full = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(full);
    }
}

/// <summary>Formatting helpers shared by the UI, history and tests.</summary>
public static class ByteSizeFormatter
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    public static string Format(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < Units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        if (unitIndex == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes:N0} B");
        }

        var format = value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return string.Create(CultureInfo.InvariantCulture, $"{value.ToString(format, CultureInfo.InvariantCulture)} {Units[unitIndex]}");
    }

    public static string FormatCount(long count) =>
        count.ToString("N0", CultureInfo.InvariantCulture);
}
