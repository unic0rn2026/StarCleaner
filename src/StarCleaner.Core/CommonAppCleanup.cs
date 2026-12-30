using System.Diagnostics;

namespace StarCleaner.Core;

public enum CommonAppKind
{
    WeChat,
    WeCom,
    QQ,
    QQMusic,
    NetEaseCloudMusic,
    DingTalk,
    WpsOffice,
    MicrosoftTeams,
    Feishu,
    WeMeet,
    BaiduNetdisk,
    TencentVideo,
    IQIYI,
    Youku,
}

public sealed class AppCleanupContext
{
    public AppCleanupContext(
        string userProfile,
        string documentsDirectory,
        string localAppData,
        string roamingAppData,
        string programFiles,
        string programFilesX86,
        Func<string, string?>? registryValue = null,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? fileExists = null,
        Func<string, string?>? fileVersion = null)
    {
        UserProfile = userProfile;
        DocumentsDirectory = documentsDirectory;
        LocalAppData = localAppData;
        RoamingAppData = roamingAppData;
        ProgramFiles = programFiles;
        ProgramFilesX86 = programFilesX86;
        GetRegistryValue = registryValue ?? (_ => null);
        DirectoryExists = directoryExists ?? Directory.Exists;
        FileExists = fileExists ?? File.Exists;
        GetFileVersion = fileVersion ?? FileVersionReader.Read;
    }

    public string UserProfile { get; }

    public string DocumentsDirectory { get; }

    public string LocalAppData { get; }

    public string RoamingAppData { get; }

    public string ProgramFiles { get; }

    public string ProgramFilesX86 { get; }

    public Func<string, string?> GetRegistryValue { get; }

    public Func<string, bool> DirectoryExists { get; }

    public Func<string, bool> FileExists { get; }

    public Func<string, string?> GetFileVersion { get; }

    public static AppCleanupContext FromMachine()
    {
        var env = CleanerEnvironment.FromMachine();
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Path.Combine(env.UserProfile, "Documents");
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return new AppCleanupContext(
            env.UserProfile,
            documents,
            env.LocalAppData,
            env.RoamingAppData,
            programFiles,
            programFilesX86,
            RegistryValueReader.Read);
    }
}

/// <summary>
/// An app-specific cleanup target plus the labels used to explain it in the
/// preview list. Every target still goes through the common safe walker.
/// </summary>
public sealed class AppCleanupTarget
{
    public AppCleanupTarget(CommonAppKind app, string appId, string variantKey, string categoryKey, CleanTarget target)
    {
        App = app;
        AppId = appId;
        VariantKey = variantKey;
        CategoryKey = categoryKey;
        Target = target;
    }

    public CommonAppKind App { get; }

    public string AppId { get; }

    public string VariantKey { get; }

    public string CategoryKey { get; }

    public CleanTarget Target { get; }

    public string DisplayName => $"{Localization.Get(VariantKey)} · {Localization.Get(CategoryKey)}";
}

public sealed class AppProfileDetection
{
    public AppProfileDetection(
        CommonAppKind kind,
        string appId,
        string installDirectory,
        IReadOnlyList<string> dataRoots,
        bool usingCustomDataRoot,
        string? customDataRoot,
        IReadOnlyList<AppCleanupTarget> targets,
        IReadOnlyList<string> variantKeys,
        bool matchedCustomRoot = false,
        string installedVersion = "")
    {
        Kind = kind;
        AppId = appId;
        InstallDirectory = installDirectory;
        DataRoots = dataRoots;
        UsingCustomDataRoot = usingCustomDataRoot;
        CustomDataRoot = customDataRoot;
        Targets = targets;
        VariantKeys = variantKeys;
        MatchedCustomRoot = matchedCustomRoot;
        InstalledVersion = installedVersion;
    }

    public CommonAppKind Kind { get; }

    public string AppId { get; }

    public string InstallDirectory { get; }

    public IReadOnlyList<string> DataRoots { get; }

    public bool UsingCustomDataRoot { get; }

    public string? CustomDataRoot { get; }

    public IReadOnlyList<AppCleanupTarget> Targets { get; }

    public IReadOnlyList<string> VariantKeys { get; }

    public bool MatchedCustomRoot { get; }

    /// <summary>Best-effort version read from the installed executable (e.g. "4.2.1.11").</summary>
    public string InstalledVersion { get; }

    public bool IsDetected => Targets.Count > 0 || !string.IsNullOrWhiteSpace(InstallDirectory) || DataRoots.Count > 0;
}

public static class CommonAppProcessDetector
{
    private static readonly IReadOnlyDictionary<CommonAppKind, string[]> ProcessNames =
        new Dictionary<CommonAppKind, string[]>
        {
        [CommonAppKind.WeChat] = new[] { "WeChat", "Weixin" },
        [CommonAppKind.WeCom] = new[] { "WXWork", "WXWorkApp" },
        [CommonAppKind.QQ] = new[] { "QQ" },
            [CommonAppKind.QQMusic] = new[] { "QQMusic" },
            [CommonAppKind.NetEaseCloudMusic] = new[] { "cloudmusic" },
            [CommonAppKind.DingTalk] = new[] { "DingTalk" },
            [CommonAppKind.WpsOffice] = new[] { "wps", "et", "wpp", "wpspdf", "wpscloudsvr", "wpscenter" },
            [CommonAppKind.MicrosoftTeams] = new[] { "Teams", "ms-teams" },
            [CommonAppKind.Feishu] = new[] { "Feishu", "Lark" },
        [CommonAppKind.WeMeet] = new[] { "wemeetapp", "wemeet", "TencentMeeting" },
        [CommonAppKind.BaiduNetdisk] = new[] { "BaiduNetdisk" },
        [CommonAppKind.TencentVideo] = new[] { "QQLive", "QQVideo" },
        [CommonAppKind.IQIYI] = new[] { "QyClient", "iQIYI" },
        [CommonAppKind.Youku] = new[] { "YoukuClient", "Youku" },
    };

    public static IReadOnlyList<string> GetProcessNames(CommonAppKind kind) => ProcessNames[kind];

    public static bool IsRunning(CommonAppKind kind, IEnumerable<string> runningProcessNames)
    {
        var names = ProcessNames[kind];
        foreach (var running in runningProcessNames)
        {
            foreach (var candidate in names)
            {
                if (running.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Reads current process names; never throws on protected processes.</summary>
    public static HashSet<string> GetRunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                names.Add(process.ProcessName);
            }
            catch
            {
                // Process exited or access was denied; it cannot be a user app we target.
            }
            finally
            {
                process.Dispose();
            }
        }

        return names;
    }
}

internal static class FileVersionReader
{
    public static string? Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var raw = !string.IsNullOrWhiteSpace(info.FileVersion) ? info.FileVersion : info.ProductVersion;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var normalized = raw.Trim().Replace(", ", ".").Replace(',', '.').Replace(" ", string.Empty);
            return normalized.Length == 0 ? null : normalized;
        }
        catch
        {
            return null;
        }
    }
}

internal static class RegistryValueReader
{
    public static string? Read(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var separator = path.LastIndexOf('\\');
        if (separator <= 0 || separator == path.Length - 1)
        {
            return null;
        }

        var keyPath = path.Substring(0, separator);
        var valueName = path.Substring(separator + 1);
        var parts = keyPath.Split(new[] { '\\' }, 2);
        if (parts.Length != 2)
        {
            return null;
        }

        var hive = parts[0].Equals("HKLM", StringComparison.OrdinalIgnoreCase)
            ? Microsoft.Win32.RegistryHive.LocalMachine
            : Microsoft.Win32.RegistryHive.CurrentUser;

        try
        {
            foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            {
                using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(parts[1], writable: false);
                if (key?.GetValue(valueName) is string value && !string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim().Trim('"');
                }
            }
        }
        catch
        {
            // Registry is an optional detection hint; missing access is fine.
        }

        return null;
    }
}
