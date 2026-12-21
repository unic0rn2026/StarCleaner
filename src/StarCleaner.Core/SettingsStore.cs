using System.Text.Encodings.Web;
using System.Text.Json;

namespace StarCleaner.Core;

public sealed class AppSettings
{
    public string Language { get; set; } = "zh-CN";

    public Dictionary<string, string> AppDataDirectories { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Small per-user settings file next to the local cleanup history.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly object _gate = new();
    private readonly string _filePath;

    public SettingsStore(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Settings file path is required.", nameof(filePath));
        }

        _filePath = Path.GetFullPath(filePath);
    }

    public string FilePath => _filePath;

    public AppLanguage LoadLanguage()
    {
        lock (_gate)
        {
            return Localization.ParseLanguage(LoadCore().Language);
        }
    }

    public void SaveLanguage(AppLanguage language)
    {
        lock (_gate)
        {
            var settings = LoadCore();
            settings.Language = Localization.ToLanguageCode(language);
            SaveCore(settings);
        }
    }

    public IReadOnlyDictionary<string, string> LoadAppDataDirectories()
    {
        lock (_gate)
        {
            var settings = LoadCore();
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in settings.AppDataDirectories)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                {
                    result[pair.Key] = pair.Value;
                }
            }

            return result;
        }
    }

    /// <summary>Stores a user-selected data folder for an app; null clears the override.</summary>
    public void SetAppDataDirectory(string appId, string? path)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            throw new ArgumentException("App id is required.", nameof(appId));
        }

        lock (_gate)
        {
            var settings = LoadCore();
            var directories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in settings.AppDataDirectories)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value) &&
                    !pair.Key.Equals(appId, StringComparison.OrdinalIgnoreCase))
                {
                    directories[pair.Key] = pair.Value;
                }
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                try
                {
                    directories[appId] = PathNormalizer.Normalize(path);
                }
                catch
                {
                    // Ignore an invalid override; it must not break stored settings.
                }
            }

            settings.AppDataDirectories = directories;
            SaveCore(settings);
        }
    }

    private AppSettings LoadCore()
    {
        try
        {
            if (!File.Exists(_filePath) || new FileInfo(_filePath).Length > 1 * 1024 * 1024)
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            if (settings.AppDataDirectories is null)
            {
                settings.AppDataDirectories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    private void SaveCore(AppSettings settings)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_filePath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Preferences are best effort and must never interrupt the app.
        }
    }
}
