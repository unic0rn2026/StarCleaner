using System.ComponentModel;
using System.Globalization;

namespace StarCleaner.Core;

public enum AppLanguage
{
    Chinese,
    English,
}

/// <summary>
/// Process-wide UI and engine strings. The singleton implements INotifyPropertyChanged
/// so WPF indexer bindings refresh immediately when the language changes.
/// </summary>
public sealed class Localization : INotifyPropertyChanged
{
    private static readonly CultureInfo ChineseCulture = CultureInfo.GetCultureInfo("zh-CN");
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");

    private AppLanguage _language = AppLanguage.Chinese;

    private Localization()
    {
    }

    public static Localization Current { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? LanguageChanged;

    public AppLanguage Language => _language;

    public CultureInfo Culture => _language == AppLanguage.English ? EnglishCulture : ChineseCulture;

    public string CultureName => _language == AppLanguage.English ? "en-US" : "zh-CN";

    public string this[string key] => GetString(key);

    public void SetLanguage(AppLanguage language)
    {
        if (_language == language)
        {
            return;
        }

        _language = language;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CultureName)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetString(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        var active = DictionaryFor(_language);
        if (active.TryGetValue(key, out var value))
        {
            return value;
        }

        var fallback = DictionaryFor(_language == AppLanguage.English ? AppLanguage.Chinese : AppLanguage.English);
        return fallback.TryGetValue(key, out value) ? value : key;
    }

    public static string Get(string key) => Current.GetString(key);

    public static string Format(string key, params object?[] args) =>
        string.Format(Current.Culture, Current.GetString(key), args);

    public static string ToLanguageCode(AppLanguage language) =>
        language == AppLanguage.English ? "en-US" : "zh-CN";

    public static AppLanguage ParseLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return AppLanguage.Chinese;
        }

        return code.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.English
            : AppLanguage.Chinese;
    }

    public static IReadOnlyCollection<string> KeysFor(AppLanguage language) => DictionaryFor(language).Keys.ToArray();

    public static bool HasTranslation(AppLanguage language, string key) => DictionaryFor(language).ContainsKey(key);

    private static IReadOnlyDictionary<string, string> DictionaryFor(AppLanguage language) =>
        language == AppLanguage.English ? LocalizationEn.Strings : LocalizationZh.Strings;
}
