using System.Text.Encodings.Web;
using System.Text.Json;

namespace StarCleaner.Core;

public sealed class HistoryEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;

    public long FreedBytes { get; set; }

    public long DeletedFileCount { get; set; }

    public long SkippedFileCount { get; set; }

    public bool RecycleBinCleared { get; set; }

    public List<string> Categories { get; set; } = new();
}

/// <summary>
/// Stores the latest cleanup results in a local JSON file. History is purely a
/// convenience: I/O failures never interrupt cleanup itself.
/// </summary>
public sealed class HistoryStore
{
    public const int MaxEntries = 30;

    private static JsonSerializerOptions CreateJsonOptions() => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly object _gate = new();
    private readonly string _filePath;

    public HistoryStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("History file path is required.", nameof(filePath));
        }

        _filePath = Path.GetFullPath(filePath);
    }

    public string FilePath => _filePath;

    public IReadOnlyList<HistoryEntry> Load()
    {
        lock (_gate)
        {
            return LoadCore();
        }
    }

    public IReadOnlyList<HistoryEntry> Add(HistoryEntry entry)
    {
        Compat.ThrowIfNull(entry);
        lock (_gate)
        {
            var entries = LoadCore().ToList();
            entries.Insert(0, entry);
            if (entries.Count > MaxEntries)
            {
                entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
            }

            SaveCore(entries);
            return entries;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            try
            {
                if (!PathSafety.IsReparsePointOrUnderReparsePoint(_filePath) && File.Exists(_filePath))
                {
                    File.Delete(_filePath);
                }
            }
            catch
            {
                // Clearing history is best effort.
            }
        }
    }

    private List<HistoryEntry> LoadCore()
    {
        try
        {
            if (PathSafety.IsReparsePointOrUnderReparsePoint(_filePath) ||
                !File.Exists(_filePath) ||
                new FileInfo(_filePath).Length > 4 * 1024 * 1024)
            {
                // History is capped at 30 small entries; refuse unexpectedly huge or
                // corrupted files instead of loading them into memory.
                return new List<HistoryEntry>();
            }

            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<List<HistoryEntry>>(json, CreateJsonOptions()) ?? new List<HistoryEntry>();
            return loaded
                .Where(item => item is not null)
                .Select(Sanitize)
                .OrderByDescending(item => item.Timestamp)
                .Take(MaxEntries)
                .ToList();
        }
        catch
        {
            // A missing, unreadable, or corrupt history file must not break the app.
            return new List<HistoryEntry>();
        }
    }

    private void SaveCore(List<HistoryEntry> entries)
    {
        // History must never make a successful cleanup look like a failure.
        // Atomic replace can transiently fail on Windows when an antivirus or
        // indexer is inspecting the freshly written file, so retry briefly.
        var directory = Path.GetDirectoryName(_filePath);
        var temporaryPath = _filePath + ".tmp";
        var json = JsonSerializer.Serialize(entries, CreateJsonOptions());

        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(directory) ||
                    PathSafety.IsReparsePointOrUnderReparsePoint(directory))
                {
                    return;
                }

                Directory.CreateDirectory(directory);
                if (PathSafety.IsReparsePointOrUnderReparsePoint(temporaryPath) ||
                    PathSafety.IsReparsePointOrUnderReparsePoint(_filePath))
                {
                    return;
                }

                File.WriteAllText(temporaryPath, json);
                Compat.MoveFileOverwrite(temporaryPath, _filePath);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    if (File.Exists(temporaryPath))
                    {
                        File.Delete(temporaryPath);
                    }
                }
                catch
                {
                    // The next attempt overwrites the temporary file anyway.
                }

                if (attempt < 3)
                {
                    Thread.Sleep(25 * (attempt + 1));
                }
            }
            catch
            {
                return;
            }
        }

        try
        {
            if (!PathSafety.IsReparsePointOrUnderReparsePoint(_filePath))
            {
                File.WriteAllText(_filePath, json);
            }
        }
        catch
        {
            // Best effort only; cleanup results are still shown to the user.
        }
    }

    private static HistoryEntry Sanitize(HistoryEntry entry) =>
        new()
        {
            Timestamp = entry.Timestamp,
            FreedBytes = Math.Max(0, entry.FreedBytes),
            DeletedFileCount = Math.Max(0, entry.DeletedFileCount),
            SkippedFileCount = Math.Max(0, entry.SkippedFileCount),
            RecycleBinCleared = entry.RecycleBinCleared,
            Categories = (entry.Categories ?? new List<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .ToList(),
        };
}
