using System.Diagnostics;

namespace StarCleaner.Core;

public sealed record ScanProgress(
    CleanCategoryKind Kind,
    string CategoryTitle,
    string? LocationName,
    double Percent,
    long BytesFound,
    long FilesFound,
    string Message);

public sealed record ScannedFileInfo(string Path, long Length, DateTime LastWriteTimeUtc);

public sealed class LocationScanResult
{
    public LocationScanResult(
        string id,
        string name,
        string path,
        string displayPath,
        long bytes,
        long fileCount,
        bool exists,
        string? error = null,
        IReadOnlyList<ScannedFileInfo>? files = null)
    {
        Id = id;
        Name = name;
        Path = path;
        DisplayPath = displayPath;
        Bytes = bytes;
        FileCount = fileCount;
        Exists = exists;
        Error = error;
        Files = files ?? Array.Empty<ScannedFileInfo>();
    }

    public string Id { get; }

    public string Name { get; }

    public string Path { get; }

    public string DisplayPath { get; }

    public long Bytes { get; }

    public long FileCount { get; }

    public bool Exists { get; }

    public string? Error { get; }

    public IReadOnlyList<ScannedFileInfo> Files { get; }
}

public sealed class CategoryScanResult
{
    public CategoryScanResult(
        CleanCategory category,
        bool isAvailable,
        long bytes,
        long fileCount,
        string? error,
        IReadOnlyList<LocationScanResult> locations)
    {
        Category = category;
        IsAvailable = isAvailable;
        Bytes = bytes;
        FileCount = fileCount;
        Error = error;
        Locations = locations;
    }

    public CleanCategory Category { get; }

    public CleanCategoryKind Kind => Category.Kind;

    public bool IsAvailable { get; }

    public long Bytes { get; }

    public long FileCount { get; }

    public string? Error { get; }

    public IReadOnlyList<LocationScanResult> Locations { get; }
}

public sealed class ScanReport
{
    public ScanReport(
        DateTimeOffset startedAt,
        TimeSpan duration,
        IReadOnlyList<CategoryScanResult> categories,
        int existingLocationCount,
        DateTime scanTimeUtc = default)
    {
        StartedAt = startedAt;
        Duration = duration;
        Categories = categories;
        ExistingLocationCount = existingLocationCount;
        ScanTimeUtc = scanTimeUtc;
    }

    public DateTimeOffset StartedAt { get; }

    public TimeSpan Duration { get; }

    public IReadOnlyList<CategoryScanResult> Categories { get; }

    public int ExistingLocationCount { get; }

    public DateTime ScanTimeUtc { get; }

    public long TotalBytes => Categories.Sum(category => category.Bytes);

    public long TotalItems => Categories.Sum(category => category.FileCount);
}

public sealed record CleanProgress(
    CleanCategoryKind? Kind,
    string Message,
    double Percent,
    long FreedBytes,
    long DeletedFiles,
    long SkippedFiles);

public sealed class CategoryCleanResult
{
    public CategoryCleanResult(
        CleanCategoryKind kind,
        long freedBytes,
        long deletedFileCount,
        long skippedFileCount,
        bool recycleBinCleared)
    {
        Kind = kind;
        FreedBytes = freedBytes;
        DeletedFileCount = deletedFileCount;
        SkippedFileCount = skippedFileCount;
        RecycleBinCleared = recycleBinCleared;
    }

    public CleanCategoryKind Kind { get; }

    public long FreedBytes { get; }

    public long DeletedFileCount { get; }

    public long SkippedFileCount { get; }

    public bool RecycleBinCleared { get; }
}

public sealed class CleanResult
{
    public CleanResult(
        DateTimeOffset startedAt,
        TimeSpan duration,
        long freedBytes,
        long deletedFileCount,
        long skippedFileCount,
        bool recycleBinCleared,
        long recycleBinFreedBytes,
        long recycleBinItemCount,
        IReadOnlyList<CategoryCleanResult> categories,
        IReadOnlyList<string> errors)
    {
        StartedAt = startedAt;
        Duration = duration;
        FreedBytes = freedBytes;
        DeletedFileCount = deletedFileCount;
        SkippedFileCount = skippedFileCount;
        RecycleBinCleared = recycleBinCleared;
        RecycleBinFreedBytes = recycleBinFreedBytes;
        RecycleBinItemCount = recycleBinItemCount;
        Categories = categories;
        Errors = errors;
    }

    public DateTimeOffset StartedAt { get; }

    public TimeSpan Duration { get; }

    public long FreedBytes { get; }

    public long DeletedFileCount { get; }

    public long SkippedFileCount { get; }

    public bool RecycleBinCleared { get; }

    public long RecycleBinFreedBytes { get; }

    public long RecycleBinItemCount { get; }

    public IReadOnlyList<CategoryCleanResult> Categories { get; }

    public IReadOnlyList<string> Errors { get; }
}

/// <summary>Safe, whitelist-driven scan and clean engine.</summary>
public sealed class CleanerEngine
{
    private readonly CleanCatalog _catalog;
    private readonly IRecycleBinService _recycleBin;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _recentFileGracePeriod;

    public CleanerEngine(
        CleanCatalog catalog,
        IRecycleBinService recycleBinService,
        Func<DateTime>? utcNow = null,
        TimeSpan? recentFileGracePeriod = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _recycleBin = recycleBinService ?? throw new ArgumentNullException(nameof(recycleBinService));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _recentFileGracePeriod = recentFileGracePeriod ?? CleanerDefaults.RecentFileGracePeriod;
        if (_recentFileGracePeriod < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(recentFileGracePeriod));
        }
    }

    public CleanCatalog Catalog => _catalog;

    public Task<ScanReport> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => ScanCore(progress, cancellationToken), cancellationToken);

    public Task<CleanResult> CleanAsync(
        IReadOnlyCollection<CleanCategoryKind> kinds,
        IProgress<CleanProgress>? progress = null,
        IReadOnlyDictionary<CleanCategoryKind, long>? expectedFileCounts = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, ScannedFileInfo>? expectedFiles = null,
        DateTime? scanTimeUtc = null)
    {
        Compat.ThrowIfNull(kinds);
        var requested = new HashSet<CleanCategoryKind>(kinds.Distinct());
        return Task.Run(
            () => CleanCore(requested, progress, expectedFileCounts, cancellationToken, expectedFiles, scanTimeUtc),
            cancellationToken);
    }

    private ScanReport ScanCore(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.Now;
        var stopwatch = Stopwatch.StartNew();
        var now = _utcNow();
        var categories = _catalog.Categories;
        var categoryCount = Math.Max(categories.Count, 1);
        var results = new List<CategoryScanResult>(categories.Count);
        long totalBytes = 0;
        long totalItems = 0;
        var existingLocationCount = 0;

        for (var categoryIndex = 0; categoryIndex < categories.Count; categoryIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var category = categories[categoryIndex];
            var categoryStartPercent = categoryIndex * 100.0 / categoryCount;

            if (category.IsRecycleBin)
            {
                progress?.Report(new ScanProgress(
                    category.Kind,
                    category.Title,
                    Localization.Get("Target_RecycleAllDrives"),
                    categoryStartPercent,
                    totalBytes,
                    totalItems,
                    Localization.Format("Progress_CheckingRecycle", category.Title)));

                RecycleBinInfo info;
                try
                {
                    info = _recycleBin.Query();
                }
                catch (Exception ex)
                {
                    info = new RecycleBinInfo(false, 0, 0, ex.Message);
                }

                var recycleName = Localization.Get("Target_RecycleAllDrives");
                var recycleManaged = Localization.Get("Target_RecycleManaged");
                var location = new LocationScanResult(
                    "recycle-bin",
                    recycleName,
                    recycleManaged,
                    recycleManaged,
                    info.Bytes,
                    info.ItemCount,
                    exists: info.Available,
                    error: info.Error);

                results.Add(new CategoryScanResult(category, info.Available, info.Bytes, info.ItemCount, info.Error, new[] { location }));
                totalBytes += info.Bytes;
                totalItems += info.ItemCount;
                if (info.Available)
                {
                    existingLocationCount++;
                }

                progress?.Report(new ScanProgress(
                    category.Kind,
                    category.Title,
                    null,
                    (categoryIndex + 1) * 100.0 / categoryCount,
                    totalBytes,
                    totalItems,
                    info.Available
                        ? (info.ItemCount > 0
                            ? Localization.Format("Progress_RecycleFound", category.Title, ByteSizeFormatter.FormatCount(info.ItemCount))
                            : Localization.Format("Progress_RecycleClean", category.Title))
                        : Localization.Format("Progress_RecycleUnavailable", category.Title)));
                continue;
            }

            var targets = category.Targets;
            var locations = new List<LocationScanResult>(targets.Count);
            long categoryBytes = 0;
            long categoryFiles = 0;
            var errors = new List<string>();
            var targetCount = Math.Max(targets.Count, 1);

            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = targets[targetIndex];
                var startPercent = (categoryIndex + (double)targetIndex / targetCount) * 100.0 / categoryCount;

                progress?.Report(new ScanProgress(
                    category.Kind,
                    category.Title,
                    target.Name,
                    startPercent,
                    totalBytes + categoryBytes,
                    totalItems + categoryFiles,
                    Localization.Format("Progress_CheckingTarget", category.Title, target.Name)));

                var bytesBeforeTarget = categoryBytes;
                var filesBeforeTarget = categoryFiles;
                var scannedFiles = new List<ScannedFileInfo>();
                WalkStats walk;
                try
                {
                    walk = SafeDirectoryWalker.Walk(
                        target,
                        now,
                        _recentFileGracePeriod,
                        cancellationToken,
                        onFile: (path, length, lastWriteUtc) =>
                        {
                            categoryBytes += length;
                            categoryFiles++;
                            scannedFiles.Add(new ScannedFileInfo(path, length, lastWriteUtc));
                        });
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    walk = new WalkStats { Exists = true, Error = ex.Message };
                }

                if (!string.IsNullOrWhiteSpace(walk.Error))
                {
                    errors.Add($"{target.Name}: {walk.Error}");
                }

                locations.Add(new LocationScanResult(
                    target.Id,
                    target.Name,
                    target.Path,
                    target.DisplayPath,
                    categoryBytes - bytesBeforeTarget,
                    categoryFiles - filesBeforeTarget,
                    walk.Exists,
                    walk.Error,
                    scannedFiles));

                if (walk.Exists)
                {
                    existingLocationCount++;
                }

                var afterPercent = (categoryIndex + (double)(targetIndex + 1) / targetCount) * 100.0 / categoryCount;
                progress?.Report(new ScanProgress(
                    category.Kind,
                    category.Title,
                    target.Name,
                    afterPercent,
                    totalBytes + categoryBytes,
                    totalItems + categoryFiles,
                    Localization.Format("Progress_CheckedTarget", category.Title, target.Name)));
            }

            var result = new CategoryScanResult(
                category,
                isAvailable: true,
                bytes: categoryBytes,
                fileCount: categoryFiles,
                error: errors.Count == 0 ? null : string.Join("; ", errors.Take(3)),
                locations: locations);

            results.Add(result);
            totalBytes += categoryBytes;
            totalItems += categoryFiles;

            progress?.Report(new ScanProgress(
                category.Kind,
                category.Title,
                null,
                (categoryIndex + 1) * 100.0 / categoryCount,
                totalBytes,
                totalItems,
                categoryBytes > 0
                    ? Localization.Format("Progress_CategoryFound", category.Title, ByteSizeFormatter.Format(categoryBytes))
                    : Localization.Format("Progress_CategoryClean", category.Title)));
        }

        stopwatch.Stop();
        return new ScanReport(startedAt, stopwatch.Elapsed, results, existingLocationCount, now);
    }

    private CleanResult CleanCore(
        HashSet<CleanCategoryKind> requested,
        IProgress<CleanProgress>? progress,
        IReadOnlyDictionary<CleanCategoryKind, long>? expectedFileCounts,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, ScannedFileInfo>? expectedFiles = null,
        DateTime? scanTimeUtc = null)
    {
        var startedAt = DateTimeOffset.Now;
        var stopwatch = Stopwatch.StartNew();
        var selectedCategories = _catalog.Categories.Where(category => requested.Contains(category.Kind)).ToList();
        var categoryResults = new List<CategoryCleanResult>(selectedCategories.Count);
        var errors = new List<string>();

        long freedBytes = 0;
        long deletedFiles = 0;
        long skippedFiles = 0;
        long recycleBinFreed = 0;
        long recycleBinItems = 0;
        var recycleBinCleared = false;

        var weights = new Dictionary<CleanCategoryKind, double>();
        foreach (var category in selectedCategories)
        {
            double weight;
            if (category.IsRecycleBin)
            {
                weight = 100;
            }
            else if (expectedFileCounts is not null &&
                     expectedFileCounts.TryGetValue(category.Kind, out var expected) &&
                     expected > 0)
            {
                weight = expected;
            }
            else
            {
                weight = 100;
            }

            weights[category.Kind] = Math.Max(weight, 1);
        }

        var totalWeight = Math.Max(weights.Values.Sum(), 1);
        double completedWeight = 0;
        var lastReportedPercent = -1.0;

        void Report(string message, double percent, CleanCategoryKind? kind = null, bool force = false)
        {
            if (!force && percent - lastReportedPercent < 0.3)
            {
                return;
            }

            lastReportedPercent = Math.Max(lastReportedPercent, percent);
            progress?.Report(new CleanProgress(
                kind,
                message,
                Compat.Clamp(percent, 0, 100),
                freedBytes,
                deletedFiles,
                skippedFiles));
        }

        foreach (var category in selectedCategories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var categoryWeight = weights[category.Kind];
            var categoryFreedBefore = freedBytes;
            var categoryDeletedBefore = deletedFiles;
            var categorySkippedBefore = skippedFiles;
            var categoryBaseWeight = completedWeight;

            if (category.IsRecycleBin)
            {
                Report(Localization.Format("Progress_CleaningRecycle", category.Title), completedWeight / totalWeight * 100, category.Kind, force: true);

                RecycleBinEmptyResult emptyResult;
                try
                {
                    emptyResult = _recycleBin.Empty();
                }
                catch (Exception ex)
                {
                    emptyResult = new RecycleBinEmptyResult(false, 0, 0, ex.Message);
                }

                if (emptyResult.Succeeded)
                {
                    recycleBinCleared = true;
                    recycleBinFreed = emptyResult.FreedBytes;
                    recycleBinItems = emptyResult.ItemCount;
                    freedBytes += emptyResult.FreedBytes;
                }
                else
                {
                    if (emptyResult.FreedBytes > 0)
                    {
                        freedBytes += emptyResult.FreedBytes;
                    }

                    errors.Add(Localization.Format("Error_RecycleEmpty", emptyResult.Error ?? Localization.Get("Error_Unknown")));
                }

                completedWeight = categoryBaseWeight + categoryWeight;
                categoryResults.Add(new CategoryCleanResult(
                    category.Kind,
                    freedBytes - categoryFreedBefore,
                    deletedFiles - categoryDeletedBefore,
                    skippedFiles - categorySkippedBefore,
                    emptyResult.Succeeded && recycleBinCleared));

                Report(
                    Localization.Format(emptyResult.Succeeded ? "Progress_RecycleEmptied" : "Progress_RecycleEmptyFailed", category.Title),
                    completedWeight / totalWeight * 100,
                    category.Kind,
                    force: true);
                continue;
            }

            var targets = category.Targets;
            var targetCount = Math.Max(targets.Count, 1);
            var targetWeight = categoryWeight / targetCount;
            var expectedForCategory = expectedFileCounts is not null &&
                                      expectedFileCounts.TryGetValue(category.Kind, out var expectedValue) &&
                                      expectedValue > 0
                ? expectedValue
                : 0;
            var expectedPerTarget = expectedForCategory > 0 ? Math.Max(1.0, (double)expectedForCategory / targetCount) : 0;

            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = targets[targetIndex];
                var targetBaseWeight = categoryBaseWeight + targetWeight * targetIndex;
                var directoriesToTrim = new List<string>();
                long processedInTarget = 0;

                Report(
                    Localization.Format("Progress_CleaningTarget", category.Title, target.Name),
                    targetBaseWeight / totalWeight * 100,
                    category.Kind,
                    force: true);

                try
                {
                    SafeDirectoryWalker.Walk(
                        target,
                        scanTimeUtc ?? _utcNow(),
                        _recentFileGracePeriod,
                        cancellationToken,
                        onFile: (file, length, lastWriteUtc) =>
                        {
                            processedInTarget++;
                            var inSnapshot = expectedFiles is null ||
                                             (expectedFiles.TryGetValue(file, out var fingerprint) &&
                                              fingerprint.Length == length &&
                                              fingerprint.LastWriteTimeUtc == lastWriteUtc);
                            if (!inSnapshot)
                            {
                                // The confirmation was for the scanned snapshot only.
                                // A file added or changed after the scan is left alone.
                                skippedFiles++;
                            }
                            else
                            {
                                var outcome = FileDeleter.TryDelete(file);
                                if (outcome == DeleteOutcome.Deleted)
                                {
                                    freedBytes += length;
                                    deletedFiles++;
                                }
                                else if (outcome == DeleteOutcome.Failed)
                                {
                                    skippedFiles++;
                                }
                            }

                            double fraction;
                            if (expectedPerTarget > 0)
                            {
                                fraction = Math.Min(processedInTarget / expectedPerTarget, 1.0);
                            }
                            else
                            {
                                fraction = Math.Min(processedInTarget / 64.0, 0.8);
                            }

                            var percent = (targetBaseWeight + targetWeight * fraction) / totalWeight * 100;
                            Report(Localization.Format("Progress_CleaningTarget", category.Title, target.Name), percent, category.Kind);
                        },
                        directoriesToTrim: directoriesToTrim);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add($"{target.Name}: {ex.Message}");
                }

                RemoveEmptyDirectories(directoriesToTrim);

                completedWeight = targetBaseWeight + targetWeight;
                Report(
                    Localization.Format("Progress_CleanedTarget", category.Title, target.Name),
                    completedWeight / totalWeight * 100,
                    category.Kind,
                    force: true);
            }

            // Guard against an empty or unusual target list so category weights
            // always reach their boundary before the next category starts.
            completedWeight = Math.Max(completedWeight, categoryBaseWeight + categoryWeight);

            categoryResults.Add(new CategoryCleanResult(
                category.Kind,
                freedBytes - categoryFreedBefore,
                deletedFiles - categoryDeletedBefore,
                skippedFiles - categorySkippedBefore,
                false));
        }

        stopwatch.Stop();
        progress?.Report(new CleanProgress(
            null,
            Localization.Get("Progress_CleanDone"),
            100,
            freedBytes,
            deletedFiles,
            skippedFiles));

        return new CleanResult(
            startedAt,
            stopwatch.Elapsed,
            freedBytes,
            deletedFiles,
            skippedFiles,
            recycleBinCleared,
            recycleBinFreed,
            recycleBinItems,
            categoryResults,
            errors);
    }

    private static void RemoveEmptyDirectories(List<string> directories)
    {
        for (var index = directories.Count - 1; index >= 0; index--)
        {
            var directory = directories[index];
            try
            {
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                var attributes = File.GetAttributes(directory);
                if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                    SafeDirectoryWalker.HasReparsePointAncestor(directory))
                {
                    continue;
                }

                // Non-recursive delete only removes a directory when it is empty.
                Directory.Delete(directory, recursive: false);
            }
            catch
            {
                // Still in use, not empty, or not ours to remove; leave it in place.
            }
        }
    }
}
