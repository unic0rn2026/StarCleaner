using System.Text;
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
    private static JsonSerializerOptions CreateJsonOptions() => new()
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
            // Startup only needs the single "language" property. Reading it with
            // a tiny scanner avoids loading and JIT-compiling System.Text.Json on
            // the UI thread before the window can appear.
            try
            {
                if (!PathSafety.IsReparsePointOrUnderReparsePoint(_filePath) &&
                    File.Exists(_filePath) &&
                    new FileInfo(_filePath).Length <= 1 * 1024 * 1024)
                {
                    var json = File.ReadAllText(_filePath);
                    if (TryReadTopLevelStringValue(json, "language", out var language))
                    {
                        return Localization.ParseLanguage(language);
                    }
                }
                else if (!File.Exists(_filePath))
                {
                    return AppLanguage.Chinese;
                }
            }
            catch
            {
                // Fall through to the full deserializer for unusual files.
            }

            return Localization.ParseLanguage(LoadCore().Language);
        }
    }

    private static bool TryReadTopLevelStringValue(string json, string propertyName, out string value)
    {
        value = string.Empty;
        var depth = 0;
        for (var index = 0; index < json.Length; index++)
        {
            var character = json[index];
            if (character == '"')
            {
                var key = ReadJsonString(json, ref index, out var closed);
                if (!closed)
                {
                    return false;
                }

                var cursor = index + 1;
                while (cursor < json.Length && char.IsWhiteSpace(json[cursor]))
                {
                    cursor++;
                }

                if (cursor >= json.Length || json[cursor] != ':')
                {
                    continue;
                }

                cursor++;
                while (cursor < json.Length && char.IsWhiteSpace(json[cursor]))
                {
                    cursor++;
                }

                if (cursor >= json.Length || json[cursor] != '"')
                {
                    continue;
                }

                var stringValue = ReadJsonString(json, ref cursor, out closed);
                if (!closed)
                {
                    return false;
                }

                index = cursor;
                if (depth == 1 && string.Equals(key, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = stringValue;
                    return true;
                }

                continue;
            }

            if (character == '{' || character == '[')
            {
                depth++;
            }
            else if (character == '}' || character == ']')
            {
                depth--;
            }
        }

        return false;
    }

    private static string ReadJsonString(string json, ref int index, out bool closed)
    {
        var builder = new StringBuilder();
        index++;
        while (index < json.Length)
        {
            var character = json[index++];
            if (character == '"')
            {
                closed = true;
                return builder.ToString();
            }

            if (character != '\\')
            {
                builder.Append(character);
                continue;
            }

            if (index >= json.Length)
            {
                break;
            }

            var escaped = json[index++];
            switch (escaped)
            {
                case '"': builder.Append('"'); break;
                case '\\': builder.Append('\\'); break;
                case '/': builder.Append('/'); break;
                case 'b': builder.Append('\b'); break;
                case 'f': builder.Append('\f'); break;
                case 'n': builder.Append('\n'); break;
                case 'r': builder.Append('\r'); break;
                case 't': builder.Append('\t'); break;
                case 'u':
                    if (index + 4 <= json.Length &&
                        ushort.TryParse(json.Substring(index, 4), System.Globalization.NumberStyles.HexNumber, null, out var code))
                    {
                        builder.Append((char)code);
                        index += 4;
                    }
                    break;
                default:
                    builder.Append(escaped);
                    break;
            }
        }

        closed = false;
        return builder.ToString();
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
            if (PathSafety.IsReparsePointOrUnderReparsePoint(_filePath) ||
                !File.Exists(_filePath) ||
                new FileInfo(_filePath).Length > 1 * 1024 * 1024)
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, CreateJsonOptions()) ?? new AppSettings();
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
            if (string.IsNullOrWhiteSpace(directory) ||
                PathSafety.IsReparsePointOrUnderReparsePoint(directory))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            if (PathSafety.IsReparsePointOrUnderReparsePoint(_filePath))
            {
                return;
            }

            File.WriteAllText(_filePath, JsonSerializer.Serialize(settings, CreateJsonOptions()));
        }
        catch
        {
            // Preferences are best effort and must never interrupt the app.
        }
    }
}
