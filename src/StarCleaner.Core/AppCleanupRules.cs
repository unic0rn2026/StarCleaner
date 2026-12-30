namespace StarCleaner.Core;

/// <summary>
/// Conservative, version-aware rules for popular desktop apps. The rule set is
/// deliberately an allowlist of cache/temp/log/crash/update folders; chat
/// databases, media, received files, favorites, settings and account data are
/// never registered as cleanup targets.
/// </summary>
public static class AppCleanupRules
{
    public static readonly CommonAppKind[] SupportedApps =
    {
        CommonAppKind.WeChat,
        CommonAppKind.WeCom,
        CommonAppKind.QQ,
        CommonAppKind.QQMusic,
        CommonAppKind.NetEaseCloudMusic,
        CommonAppKind.DingTalk,
        CommonAppKind.WpsOffice,
        CommonAppKind.MicrosoftTeams,
        CommonAppKind.Feishu,
        CommonAppKind.WeMeet,
        CommonAppKind.BaiduNetdisk,
        CommonAppKind.TencentVideo,
        CommonAppKind.IQIYI,
        CommonAppKind.Youku,
    };

    private static readonly HashSet<string> SafeCacheDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cache", "code cache", "gpucache", "grshadercache", "shadercache",
        "dawncache", "dawngraphitecache", "dawnwebgpucache", "webcache",
    };

    private static readonly HashSet<string> SafeLogDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "log", "logs",
    };

    private static readonly HashSet<string> SafeCrashDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "crashpad", "crashdumps", "crash",
    };

    // Directories that usually contain user content or account/session state.
    // Generic discovery never descends into them.
    private static readonly HashSet<string> ExcludedDiscoveryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "files", "filerecv", "download", "downloads", "image", "images", "img",
        "video", "videos", "audio", "ptt", "music", "media", "media_cache",
        "userdata", "user data", "account", "accounts", "config", "configs", "login",
        "database", "databases", "db", "local storage", "indexeddb", "session storage",
        "network", "cookies", "backup", "backups", "blob_storage", "extensions",
        "addons", "plugins", "skin", "skins", "theme", "themes", "favorite", "favorites",
        "fav", "emoticon", "emoticons", "msg", "message", "messages", "nt_msg", "nt_db",
    };

    private static readonly HashSet<string> IgnoredContainerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "all users", "backup", "applet", "wmpf", "all_users", "temp", "cache",
        "filestorage", "msg", "db_storage", "business", "logs", "log", "webview",
        "wechatappex", "nt_data", "nt_db", "nt_msg", "nt_temp",
    };

    public static string GetAppId(CommonAppKind kind) => kind switch
    {
        CommonAppKind.WeChat => "wechat",
        CommonAppKind.WeCom => "wecom",
        CommonAppKind.QQ => "qq",
        CommonAppKind.QQMusic => "qqmusic",
        CommonAppKind.NetEaseCloudMusic => "netease",
        CommonAppKind.DingTalk => "dingtalk",
        CommonAppKind.WpsOffice => "wps",
        CommonAppKind.MicrosoftTeams => "teams",
        CommonAppKind.Feishu => "feishu",
        CommonAppKind.WeMeet => "wemeet",
        CommonAppKind.BaiduNetdisk => "baidunetdisk",
        CommonAppKind.TencentVideo => "tencentvideo",
        CommonAppKind.IQIYI => "iqiyi",
        CommonAppKind.Youku => "youku",
        _ => kind.ToString().ToLowerInvariant(),
    };

    public static bool TryParseAppId(string appId, out CommonAppKind kind)
    {
        foreach (var candidate in SupportedApps)
        {
            if (GetAppId(candidate).Equals(appId, StringComparison.OrdinalIgnoreCase))
            {
                kind = candidate;
                return true;
            }
        }

        kind = default;
        return false;
    }

    public static AppProfileDetection Detect(CommonAppKind kind, AppCleanupContext context, string? customDataRoot = null)
    {
        Compat.ThrowIfNull(context);
        var environment = CleanerEnvironment.FromMachine();
        var normalizedCustom = NormalizeExistingDirectory(context, customDataRoot);
        var builder = new TargetBuilder(kind, context, environment, normalizedCustom);

        var result = kind switch
        {
            CommonAppKind.WeChat => DetectWeChat(context, normalizedCustom, builder),
            CommonAppKind.WeCom => DetectWeCom(context, normalizedCustom, builder),
            CommonAppKind.QQ => DetectQq(context, normalizedCustom, builder),
            CommonAppKind.QQMusic => DetectGenericApp(
                context, normalizedCustom, builder, "AppVariant_QQMusic",
                new[] { "qqmusic" },
                new[]
                {
                    Path.Combine(context.LocalAppData, "Tencent", "QQMusic"),
                    Path.Combine(context.RoamingAppData, "Tencent", "QQMusic"),
                },
                depth: 3,
                installCandidates: new[]
                {
                    Path.Combine(context.ProgramFilesX86, "Tencent", "QQMusic"),
                    Path.Combine(context.ProgramFiles, "Tencent", "QQMusic"),
                    Path.Combine(context.LocalAppData, "Tencent", "QQMusic"),
                }),
            CommonAppKind.NetEaseCloudMusic => DetectGenericApp(
                context, normalizedCustom, builder, "AppVariant_NetEase",
                new[] { "netease" },
                new[]
                {
                    Path.Combine(context.LocalAppData, "NetEase", "CloudMusic"),
                    Path.Combine(context.RoamingAppData, "NetEase", "CloudMusic"),
                },
                depth: 2,
                installCandidates: new[]
                {
                    Path.Combine(context.ProgramFilesX86, "NetEase", "CloudMusic"),
                    Path.Combine(context.ProgramFiles, "NetEase", "CloudMusic"),
                }),
            CommonAppKind.DingTalk => DetectGenericApp(
                context, normalizedCustom, builder, "AppVariant_DingTalk",
                new[] { "dingtalk" },
                GetDingTalkRoots(context),
                depth: 3,
                installCandidates: new[]
                {
                    Path.Combine(context.ProgramFilesX86, "DingDing"),
                    Path.Combine(context.ProgramFiles, "DingDing"),
                    Path.Combine(context.LocalAppData, "Programs", "DingTalk"),
                }),
            CommonAppKind.WpsOffice => DetectGenericApp(
                context, normalizedCustom, builder, "AppVariant_Wps",
                new[] { "wps" },
                new[]
                {
                    Path.Combine(context.RoamingAppData, "Kingsoft"),
                    Path.Combine(context.LocalAppData, "Kingsoft"),
                },
                depth: 3,
                installCandidates: new[]
                {
                    Path.Combine(context.ProgramFilesX86, "Kingsoft", "WPS Office"),
                    Path.Combine(context.ProgramFiles, "WPS Office"),
                    Path.Combine(context.LocalAppData, "Kingsoft", "WPS Office"),
                },
                addExtraTargets: AddWpsExtraTargets),
            CommonAppKind.MicrosoftTeams => DetectTeams(context, normalizedCustom, builder),
            CommonAppKind.Feishu => DetectFeishu(context, normalizedCustom, builder),
            CommonAppKind.WeMeet => DetectWeMeet(context, normalizedCustom, builder),
            CommonAppKind.BaiduNetdisk => DetectBaiduNetdisk(context, normalizedCustom, builder),
            CommonAppKind.TencentVideo => DetectTencentVideo(context, normalizedCustom, builder),
            CommonAppKind.IQIYI => DetectIQIYI(context, normalizedCustom, builder),
            CommonAppKind.Youku => DetectYouku(context, normalizedCustom, builder),
            _ => null,
        };

        return result ?? new AppProfileDetection(
            kind, GetAppId(kind), string.Empty, Array.Empty<string>(), normalizedCustom is not null, normalizedCustom,
            Array.Empty<AppCleanupTarget>(), Array.Empty<string>());
    }

    public static IReadOnlyList<AppProfileDetection> DetectAll(
        AppCleanupContext context,
        IReadOnlyDictionary<string, string>? customDataRoots = null)
    {
        var results = new List<AppProfileDetection>(SupportedApps.Length);
        foreach (var kind in SupportedApps)
        {
            var appId = GetAppId(kind);
            string? custom = null;
            customDataRoots?.TryGetValue(appId, out custom);
            results.Add(Detect(kind, context, custom));
        }

        return results;
    }

    public static bool ValidateCustomDataRoot(
        CommonAppKind kind,
        string path,
        AppCleanupContext context,
        out AppProfileDetection detection)
    {
        detection = Detect(kind, context, path);
        return detection.UsingCustomDataRoot &&
               detection.MatchedCustomRoot &&
               detection.Targets.Count > 0;
    }

    /// <summary>
    /// settings.json is user-writable. Re-validate every persisted override with
    /// the same checks as the interactive folder picker before trusting it, so a
    /// tampered settings file cannot feed an arbitrary path to an elevated scan.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FilterValidCustomDataRoots(
        AppCleanupContext context,
        IReadOnlyDictionary<string, string>? candidates)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (candidates is null)
        {
            return result;
        }

        foreach (var pair in candidates)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) ||
                string.IsNullOrWhiteSpace(pair.Value) ||
                !TryParseAppId(pair.Key, out var kind))
            {
                continue;
            }

            if (ValidateCustomDataRoot(kind, pair.Value, context, out _))
            {
                result[pair.Key] = pair.Value;
            }
        }

        return result;
    }

    // ------------------------------------------------------------------
    // WeChat 3.x / 4.x
    // ------------------------------------------------------------------
    private static AppProfileDetection DetectWeChat(AppCleanupContext ctx, string? customRoot, TargetBuilder builder)
    {
        var install = FindInstallDirectory(ctx, new[]
        {
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\Weixin\InstallPath"),
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\WeChat\InstallPath"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "Weixin"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "Weixin"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "WeChat"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "WeChat"),
        });
        var version = ReadInstalledVersion(ctx, install, "Weixin.exe", "WeChat.exe", Path.Combine("Bin", "WeChat.exe"));
        var installedFamily = ClassifyWechatFamily(ctx, install, version);

        var roots = new List<string>();
        if (customRoot is not null)
        {
            roots.Add(customRoot);
        }
        else
        {
            AddWechatRegistryRoot(ctx, @"HKCU\Software\Tencent\Weixin\FileSavePath", roots);
            AddWechatRegistryRoot(ctx, @"HKCU\Software\Tencent\Weixin\OldFileSavePath", roots);
            AddWechatRegistryRoot(ctx, @"HKCU\Software\Tencent\WeChat\FileSavePath", roots);
            AddWechatRegistryRoot(ctx, @"HKCU\Software\Tencent\WeChat\OldFileSavePath", roots);
            AddIfExists(ctx, roots, Path.Combine(ctx.DocumentsDirectory, "WeChat Files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.DocumentsDirectory, "xwechat_files"));
            if (!PathSafety.PathsEqual(ctx.DocumentsDirectory, Path.Combine(ctx.UserProfile, "Documents")))
            {
                AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "Documents", "WeChat Files"));
                AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "Documents", "xwechat_files"));
            }

            // WeChat 4.x (Weixin) also stores its default data folder at the user profile
            // root instead of Documents on some installs/versions.
            AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "xwechat_files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "WeChat Files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "OneDrive", "Documents", "xwechat_files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "OneDrive", "Documents", "WeChat Files"));

            if (install is not null)
            {
                var parent = Path.GetDirectoryName(install);
                foreach (var baseDir in new[] { install, parent })
                {
                    if (string.IsNullOrWhiteSpace(baseDir))
                    {
                        continue;
                    }

                    AddIfExists(ctx, roots, Path.Combine(baseDir, "WeChat Files"));
                    AddIfExists(ctx, roots, Path.Combine(baseDir, "xwechat_files"));
                }
            }
        }

        roots = DistinctExistingDirectories(ctx, roots);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            TraverseWechatContainer(root, depth: 0, maxDepth: 2, ctx, builder, visited);
        }

        // Version-aware app-global folders: Weixin 4.x and legacy WeChat 3.x use
        // separate roaming folders. Only the families actually observed or
        // installed are included so a 3.x leftover is not mislabeled as 4.x.
        if (installedFamily is not null)
        {
            builder.MarkVariant(installedFamily);
        }

        if (builder.VariantKeys.Contains("AppVariant_WeChat4"))
        {
            AddWechatV4GlobalTargets(ctx, builder);
        }

        if (builder.VariantKeys.Contains("AppVariant_WeChat3"))
        {
            AddWechatV3GlobalTargets(ctx, builder);
        }

        IReadOnlyList<string> dataRoots = customRoot is not null ? new List<string> { customRoot } : roots;
        return new AppProfileDetection(
            CommonAppKind.WeChat, "wechat", install ?? string.Empty, dataRoots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    // ------------------------------------------------------------------
    // Enterprise WeChat (WeCom / WXWork)
    // ------------------------------------------------------------------
    private static AppProfileDetection DetectWeCom(AppCleanupContext ctx, string? customRoot, TargetBuilder builder)
    {
        var install = FindInstallDirectory(ctx, new[]
        {
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\WXWork\InstallPath"),
            Path.Combine(ctx.ProgramFilesX86, "WXWork", "WXWork.exe"),
            Path.Combine(ctx.ProgramFiles, "WXWork", "WXWork.exe"),
            Path.Combine(ctx.LocalAppData, "Programs", "WXWork", "WXWork.exe"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "WXWork", "WXWork.exe"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "WXWork", "WXWork.exe"),
        });
        var version = ReadAppInstalledVersion(ctx, CommonAppKind.WeCom, install);

        IReadOnlyList<string> roots = customRoot is not null
            ? new List<string> { customRoot }
            : DistinctExistingDirectories(ctx, new[]
            {
                Path.Combine(ctx.DocumentsDirectory, "WXWork"),
                Path.Combine(ctx.UserProfile, "Documents", "WXWork"),
                Path.Combine(ctx.RoamingAppData, "Tencent", "WXWork"),
                Path.Combine(ctx.LocalAppData, "Tencent", "WXWork"),
                Path.Combine(ctx.RoamingAppData, "WXWork"),
                Path.Combine(ctx.LocalAppData, "WXWork"),
            });

        var explicitTargets = new (string Relative, string CategoryKey, bool SkipRecent)[]
        {
            ("Cache", "AppCat_Cache", false),
            ("Temp", "AppCat_Temp", true),
            ("Log", "AppCat_Logs", false),
            ("Logs", "AppCat_Logs", false),
            ("Crash", "AppCat_Crash", true),
            ("Crashpad", "AppCat_Crash", true),
            ("Update", "AppCat_Update", false),
            ("update", "AppCat_Update", false),
            (Path.Combine("Global", "Cache"), "AppCat_Cache", false),
            (Path.Combine("Global", "Temp"), "AppCat_Temp", true),
            (Path.Combine("Global", "Log"), "AppCat_Logs", false),
            (Path.Combine("Global", "Logs"), "AppCat_Logs", false),
            (Path.Combine("Global", "Crash"), "AppCat_Crash", true),
            (Path.Combine("Global", "Crashpad"), "AppCat_Crash", true),
            (Path.Combine("Global", "Update"), "AppCat_Update", false),
            (Path.Combine("Global", "Updater"), "AppCat_Update", false),
        };

        foreach (var root in roots)
        {
            DiscoverSafeNamedCaches(root, "AppVariant_WeCom", ctx, builder, maxDepth: 4);
            DiscoverWeComExtraFolders(root, ctx, builder, maxDepth: 4);
            foreach (var (relative, categoryKey, skipRecent) in explicitTargets)
            {
                builder.Add("AppVariant_WeCom", categoryKey, Path.Combine(root, relative), skipRecent);
            }
        }

        if (install is not null || roots.Count > 0 || builder.Targets.Count > 0)
        {
            builder.MarkVariant("AppVariant_WeCom");
        }

        return new AppProfileDetection(
            CommonAppKind.WeCom, "wecom", install ?? string.Empty, roots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static void DiscoverWeComExtraFolders(
        string root,
        AppCleanupContext ctx,
        TargetBuilder builder,
        int maxDepth)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Walk(root, 0);

        void Walk(string directory, int depth)
        {
            if (depth >= maxDepth)
            {
                return;
            }

            var normalized = NormalizeDirectory(directory);
            if (normalized is null || !ctx.DirectoryExists(normalized) || !visited.Add(normalized))
            {
                return;
            }

            string[] children;
            try
            {
                children = Directory.GetDirectories(normalized);
            }
            catch
            {
                return;
            }

            Array.Sort(children, StringComparer.OrdinalIgnoreCase);
            foreach (var child in children)
            {
                if (IsReparsePoint(child))
                {
                    continue;
                }

                var name = Path.GetFileName(child);
                var lower = name.ToLowerInvariant();
                if (lower == "temp")
                {
                    builder.Add("AppVariant_WeCom", "AppCat_Temp", child, skipRecentFiles: true);
                    continue;
                }

                if (lower is "update" or "updater" or "updatepackages")
                {
                    builder.Add("AppVariant_WeCom", "AppCat_Update", child);
                    continue;
                }

                if (name.StartsWith(".") || ExcludedDiscoveryNames.Contains(lower))
                {
                    continue;
                }

                Walk(child, depth + 1);
            }
        }
    }

    private static string? ClassifyWechatFamily(AppCleanupContext ctx, string? installDirectory, string? version)
    {
        if (!string.IsNullOrWhiteSpace(version))
        {
            if (version.StartsWith("4.", StringComparison.Ordinal)) return "AppVariant_WeChat4";
            if (version.StartsWith("3.", StringComparison.Ordinal)) return "AppVariant_WeChat3";
        }

        if (!string.IsNullOrWhiteSpace(installDirectory))
        {
            if (ctx.FileExists(Path.Combine(installDirectory, "Weixin.exe")) ||
                installDirectory.Contains("Weixin", StringComparison.OrdinalIgnoreCase))
            {
                return "AppVariant_WeChat4";
            }

            if (ctx.FileExists(Path.Combine(installDirectory, "WeChat.exe")) ||
                installDirectory.Contains("WeChat", StringComparison.OrdinalIgnoreCase))
            {
                return "AppVariant_WeChat3";
            }
        }

        if (!string.IsNullOrWhiteSpace(ctx.GetRegistryValue(@"HKCU\Software\Tencent\Weixin\InstallPath")))
        {
            return "AppVariant_WeChat4";
        }

        if (!string.IsNullOrWhiteSpace(ctx.GetRegistryValue(@"HKCU\Software\Tencent\WeChat\InstallPath")))
        {
            return "AppVariant_WeChat3";
        }

        return null;
    }

    private static void AddWechatV4GlobalTargets(AppCleanupContext ctx, TargetBuilder builder)
    {
        var root = Path.Combine(ctx.RoamingAppData, "Tencent", "xwechat");
        builder.Add("AppVariant_WeChat4", "AppCat_Logs", Path.Combine(root, "log"));
        builder.Add("AppVariant_WeChat4", "AppCat_Crash", Path.Combine(root, "crashinfo"), skipRecentFiles: true);
        builder.Add("AppVariant_WeChat4", "AppCat_Crash", Path.Combine(root, "crash"), skipRecentFiles: true);
        builder.Add("AppVariant_WeChat4", "AppCat_Update", Path.Combine(root, "update"));
    }

    private static void AddWechatV3GlobalTargets(AppCleanupContext ctx, TargetBuilder builder)
    {
        var root = Path.Combine(ctx.RoamingAppData, "Tencent", "WeChat");
        builder.Add("AppVariant_WeChat3", "AppCat_Logs", Path.Combine(root, "log"));
        builder.Add("AppVariant_WeChat3", "AppCat_Crash", Path.Combine(root, "crash"), skipRecentFiles: true);
        builder.Add("AppVariant_WeChat3", "AppCat_Temp", Path.Combine(root, "temp"), skipRecentFiles: true);

        // WeChat 3.x embedded browser cache. Databases/IndexedDB/Local Storage
        // below xweb\web_ng are intentionally excluded.
        var web = Path.Combine(root, "xweb", "web_ng");
        builder.Add("AppVariant_WeChat3", "AppCat_Web", Path.Combine(web, "Cache"));
        builder.Add("AppVariant_WeChat3", "AppCat_Cache", Path.Combine(web, "Code Cache"));
        builder.Add("AppVariant_WeChat3", "AppCat_Cache", Path.Combine(web, "GPUCache"));
        builder.Add("AppVariant_WeChat3", "AppCat_Crash", Path.Combine(root, "xweb", "crash", "Crashpad"), skipRecentFiles: true);
    }

    private static void AddWechatRegistryRoot(AppCleanupContext ctx, string registryPath, List<string> roots)
    {
        var value = ctx.GetRegistryValue(registryPath);
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (value.Equals("MyDocument:", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("My Documents:", StringComparison.OrdinalIgnoreCase))
        {
            AddIfExists(ctx, roots, Path.Combine(ctx.DocumentsDirectory, "WeChat Files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.DocumentsDirectory, "xwechat_files"));
            return;
        }

        AddIfExists(ctx, roots, NormalizeDirectory(value));
    }

    private static void TraverseWechatContainer(
        string directory,
        int depth,
        int maxDepth,
        AppCleanupContext ctx,
        TargetBuilder builder,
        HashSet<string> visited)
    {
        var normalized = NormalizeDirectory(directory);
        if (normalized is null || !ctx.DirectoryExists(normalized) || !visited.Add(normalized))
        {
            return;
        }

        if (IsWechatV4Account(ctx, normalized))
        {
            AddWechatV4Targets(ctx, builder, normalized);
            return;
        }

        if (IsWechatV3Account(ctx, normalized))
        {
            AddWechatV3Targets(ctx, builder, normalized);
            return;
        }

        if (depth >= maxDepth)
        {
            return;
        }

        string[] children;
        try
        {
            children = Directory.GetDirectories(normalized);
        }
        catch
        {
            return;
        }

        Array.Sort(children, StringComparer.OrdinalIgnoreCase);
        foreach (var child in children)
        {
            if (IsReparsePoint(child))
            {
                continue;
            }

            var name = Path.GetFileName(child);
            if (name.StartsWith(".") || IgnoredContainerNames.Contains(name))
            {
                continue;
            }

            TraverseWechatContainer(child, depth + 1, maxDepth, ctx, builder, visited);
        }
    }

    private static bool IsWechatV4Account(AppCleanupContext ctx, string accountDirectory) =>
        ctx.DirectoryExists(Path.Combine(accountDirectory, "db_storage"));

    private static bool IsWechatV3Account(AppCleanupContext ctx, string accountDirectory) =>
        ctx.DirectoryExists(Path.Combine(accountDirectory, "FileStorage")) ||
        ctx.DirectoryExists(Path.Combine(accountDirectory, "Msg"));

    private static void AddWechatV4Targets(AppCleanupContext ctx, TargetBuilder builder, string accountDirectory)
    {
        // Verified 4.x layout. Deliberately NOT included:
        //   temp (contains RWTemp plaintext chat copies), msg, db_storage,
        //   business\favorite, business\emoticon, business\migrate, resource.
        var allowed = new (string Relative, string Category)[]
        {
            ("cache", "AppCat_Cache"),
            ("apm_record", "AppCat_Logs"),
            (Path.Combine("business", "xweb"), "AppCat_Cache"),
            (Path.Combine("business", "xeditor"), "AppCat_Cache"),
            (Path.Combine("business", "InputTemp"), "AppCat_Temp"),
        };

        foreach (var (relative, category) in allowed)
        {
            var path = Path.Combine(accountDirectory, relative);
            if (ctx.DirectoryExists(path))
            {
                builder.Add("AppVariant_WeChat4", category, path, skipRecentFiles: category == "AppCat_Temp");
            }
        }
    }

    private static void AddWechatV3Targets(AppCleanupContext ctx, TargetBuilder builder, string accountDirectory)
    {
        // Verified 3.x cache/log locations. Deliberately NOT included:
        //   Msg, FileStorage\File, Image, Video, MsgAttach, Fav, Sns,
        //   CustomEmotion, FileStorage\Temp, FileStorage\General, Applet.
        var fileStorage = Path.Combine(accountDirectory, "FileStorage");
        var fileStorageTargets = new (string Relative, string Category)[]
        {
            ("Cache", "AppCat_Cache"),
            ("Thumb", "AppCat_Thumb"),
            ("Web", "AppCat_Web"),
            ("VideoCache", "AppCat_Cache"),
        };

        foreach (var (relative, category) in fileStorageTargets)
        {
            var path = Path.Combine(fileStorage, relative);
            if (ctx.DirectoryExists(path))
            {
                builder.Add("AppVariant_WeChat3", category, path);
            }
        }

        var rootTargets = new (string Relative, string Category)[]
        {
            ("Cache", "AppCat_Cache"),
            ("Logs", "AppCat_Logs"),
            ("log", "AppCat_Logs"),
            ("WebView", "AppCat_Web"),
            ("WMPF", "AppCat_Cache"),
            ("WeChatAppEx", "AppCat_Cache"),
        };

        foreach (var (relative, category) in rootTargets)
        {
            var path = Path.Combine(accountDirectory, relative);
            if (ctx.DirectoryExists(path))
            {
                builder.Add("AppVariant_WeChat3", category, path);
            }
        }
    }

    // ------------------------------------------------------------------
    // QQ Classic / NTQQ
    // ------------------------------------------------------------------
    private static AppProfileDetection DetectQq(AppCleanupContext ctx, string? customRoot, TargetBuilder builder)
    {
        var install = FindInstallDirectory(ctx, new[]
        {
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQNT\Install"),
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQNT\InstallPath"),
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQNT\InstallDir"),
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQ\Install"),
            RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQ\InstallPath"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "QQNT"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "QQNT"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "QQ"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "QQ"),
        });
        var version = ReadInstalledVersion(ctx, install, "QQ.exe", Path.Combine("Bin", "QQ.exe"), Path.Combine("QQNT", "QQ.exe"));
        var installedFamily = ClassifyQqFamily(ctx, install, version);

        var roots = new List<string>();
        if (customRoot is not null)
        {
            roots.Add(customRoot);
        }
        else
        {
            AddIfExists(ctx, roots, RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQ\PersonalFolder"));
            AddIfExists(ctx, roots, RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQNT\PersonalPath"));
            AddIfExists(ctx, roots, RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQNT\DataPath"));
            AddIfExists(ctx, roots, RegistryDirectory(ctx, @"HKCU\Software\Tencent\QQNT\PersonalFolder"));

            AddIfExists(ctx, roots, Path.Combine(ctx.DocumentsDirectory, "Tencent Files"));
            if (!PathSafety.PathsEqual(ctx.DocumentsDirectory, Path.Combine(ctx.UserProfile, "Documents")))
            {
                AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "Documents", "Tencent Files"));
            }

            AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "Tencent Files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.UserProfile, "OneDrive", "Documents", "Tencent Files"));
            AddIfExists(ctx, roots, Path.Combine(ctx.LocalAppData, "Tencent", "QQ", "nt_qq"));

            if (install is not null)
            {
                var parent = Path.GetDirectoryName(install);
                foreach (var baseDir in new[] { install, parent })
                {
                    if (string.IsNullOrWhiteSpace(baseDir))
                    {
                        continue;
                    }

                    AddIfExists(ctx, roots, Path.Combine(baseDir, "nt_qq"));
                    AddIfExists(ctx, roots, Path.Combine(baseDir, "data", "nt_qq"));
                    if (!PathSafety.IsSubPath(baseDir, ctx.ProgramFiles) &&
                        !PathSafety.IsSubPath(baseDir, ctx.ProgramFilesX86))
                    {
                        AddIfExists(ctx, roots, Path.Combine(baseDir, "data"));
                        AddIfExists(ctx, roots, Path.Combine(baseDir, "Tencent Files"));
                    }
                }
            }
        }

        roots = DistinctExistingDirectories(ctx, roots);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            TraverseQqContainer(root, depth: 0, maxDepth: 3, ctx, builder, visited, isCustomRoot: customRoot is not null);
        }

        if (installedFamily is not null)
        {
            builder.MarkVariant(installedFamily);
        }

        // App-global NTQQ / classic QQ caches. They are safe regardless of the
        // per-account data location and therefore remain eligible with a custom root.
        var ntqqRoot = Path.Combine(ctx.LocalAppData, "Tencent", "QQ");
        AddGlobalCache(ctx, builder, "AppVariant_QqNt", Path.Combine(ntqqRoot, "Cache"), "AppCat_Cache");
        AddGlobalCache(ctx, builder, "AppVariant_QqNt", Path.Combine(ntqqRoot, "Temp"), "AppCat_Temp", skipRecentFiles: true);
        AddGlobalCache(ctx, builder, "AppVariant_QqNt", Path.Combine(ntqqRoot, "Logs"), "AppCat_Logs");
        AddGlobalCache(ctx, builder, "AppVariant_QqNt", Path.Combine(ntqqRoot, "WebCache"), "AppCat_Web");

        var classicRoot = Path.Combine(ctx.RoamingAppData, "Tencent", "QQ");
        AddGlobalCache(ctx, builder, "AppVariant_QqClassic", Path.Combine(classicRoot, "Temp"), "AppCat_Temp", skipRecentFiles: true);
        AddGlobalCache(ctx, builder, "AppVariant_QqClassic", Path.Combine(classicRoot, "Cache"), "AppCat_Cache");
        AddGlobalCache(ctx, builder, "AppVariant_QqClassic", Path.Combine(classicRoot, "Logs"), "AppCat_Logs");
        AddGlobalCache(ctx, builder, "AppVariant_QqClassic", Path.Combine(classicRoot, "WebCache"), "AppCat_Web");

        IReadOnlyList<string> dataRoots = customRoot is not null ? new List<string> { customRoot } : roots;
        return new AppProfileDetection(
            CommonAppKind.QQ, "qq", install ?? string.Empty, dataRoots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static string? ClassifyQqFamily(AppCleanupContext ctx, string? installDirectory, string? version)
    {
        var ntRegistry = ctx.GetRegistryValue(@"HKCU\Software\Tencent\QQNT\Install");
        if (!string.IsNullOrWhiteSpace(ntRegistry) ||
            (!string.IsNullOrWhiteSpace(installDirectory) &&
             installDirectory.Contains("QQNT", StringComparison.OrdinalIgnoreCase)))
        {
            return "AppVariant_QqNt";
        }

        if (!string.IsNullOrWhiteSpace(version) && TryParseMajorMinor(version, out var major, out var minor))
        {
            if (major > 9 || (major == 9 && minor >= 9))
            {
                return "AppVariant_QqNt";
            }

            return "AppVariant_QqClassic";
        }

        if (!string.IsNullOrWhiteSpace(ctx.GetRegistryValue(@"HKCU\Software\Tencent\QQ\Install")) ||
            !string.IsNullOrWhiteSpace(installDirectory))
        {
            return "AppVariant_QqClassic";
        }

        return null;
    }

    private static bool TryParseMajorMinor(string version, out int major, out int minor)
    {
        major = 0;
        minor = 0;
        var parts = version.Split(new[] { '.', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 &&
               int.TryParse(parts[0], out major) &&
               int.TryParse(parts[1], out minor);
    }

    private static void TraverseQqContainer(
        string directory,
        int depth,
        int maxDepth,
        AppCleanupContext ctx,
        TargetBuilder builder,
        HashSet<string> visited,
        bool isCustomRoot)
    {
        var normalized = NormalizeDirectory(directory);
        if (normalized is null || !ctx.DirectoryExists(normalized) || !visited.Add(normalized))
        {
            return;
        }

        if (IsNtqqAccountDirectory(ctx, normalized))
        {
            AddNtqqTargets(ctx, builder, normalized);
            return;
        }

        if (IsClassicQqAccountDirectory(ctx, normalized))
        {
            AddClassicQqTargets(ctx, builder, normalized);
            var nested = Path.Combine(normalized, "nt_qq");
            if (ctx.DirectoryExists(nested))
            {
                if (IsNtqqAccountDirectory(ctx, nested))
                {
                    AddNtqqTargets(ctx, builder, nested);
                }
                else
                {
                    TraverseQqContainer(nested, depth + 1, maxDepth, ctx, builder, visited, isCustomRoot);
                }
            }

            return;
        }

        if (depth >= maxDepth)
        {
            return;
        }

        string[] children;
        try
        {
            children = Directory.GetDirectories(normalized);
        }
        catch
        {
            return;
        }

        Array.Sort(children, StringComparer.OrdinalIgnoreCase);
        foreach (var child in children)
        {
            if (IsReparsePoint(child))
            {
                continue;
            }

            var name = Path.GetFileName(child);
            if (name.StartsWith(".") || IgnoredContainerNames.Contains(name))
            {
                continue;
            }

            TraverseQqContainer(child, depth + 1, maxDepth, ctx, builder, visited, isCustomRoot);
        }
    }

    private static bool IsNtqqAccountDirectory(AppCleanupContext ctx, string directory) =>
        ctx.DirectoryExists(Path.Combine(directory, "nt_data")) ||
        ctx.DirectoryExists(Path.Combine(directory, "nt_temp")) ||
        ctx.DirectoryExists(Path.Combine(directory, "nt_db")) ||
        ctx.DirectoryExists(Path.Combine(directory, "nt_msg"));

    private static bool IsClassicQqAccountDirectory(AppCleanupContext ctx, string directory)
    {
        var markers = new[] { "Msg", "Msg2", "FileRecv", "Database", "Image" };
        foreach (var marker in markers)
        {
            if (ctx.DirectoryExists(Path.Combine(directory, marker)))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddNtqqTargets(AppCleanupContext ctx, TargetBuilder builder, string accountDirectory)
    {
        // Keep Login, mmkv, msf, search and all media/message/database folders out.
        var temp = Path.Combine(accountDirectory, "nt_temp");
        if (ctx.DirectoryExists(temp))
        {
            builder.Add("AppVariant_QqNt", "AppCat_Temp", temp, skipRecentFiles: true);
        }

        var ntData = Path.Combine(accountDirectory, "nt_data");
        var safeDataDirs = new (string Relative, string Category, bool SkipRecent)[]
        {
            ("Log", "AppCat_Logs", false),
            ("Emoji", "AppCat_Cache", false),
            ("PokeFace", "AppCat_Cache", false),
            ("Skin", "AppCat_Cache", false),
            ("ntnnModel", "AppCat_Cache", false),
            ("onlineStatus", "AppCat_Cache", false),
        };

        foreach (var (relative, category, skipRecent) in safeDataDirs)
        {
            var path = Path.Combine(ntData, relative);
            if (ctx.DirectoryExists(path))
            {
                builder.Add("AppVariant_QqNt", category, path, skipRecent);
            }
        }
    }

    private static void AddClassicQqTargets(AppCleanupContext ctx, TargetBuilder builder, string accountDirectory)
    {
        var allowed = new (string Relative, string Category, bool SkipRecent)[]
        {
            ("Cache", "AppCat_Cache", false),
            ("Temp", "AppCat_Temp", true),
            ("Thumb", "AppCat_Thumb", false),
            ("Log", "AppCat_Logs", false),
            ("Logs", "AppCat_Logs", false),
        };

        foreach (var (relative, category, skipRecent) in allowed)
        {
            var path = Path.Combine(accountDirectory, relative);
            if (ctx.DirectoryExists(path))
            {
                builder.Add("AppVariant_QqClassic", category, path, skipRecent);
            }
        }
    }

    private static void AddGlobalCache(
        AppCleanupContext ctx,
        TargetBuilder builder,
        string variantKey,
        string path,
        string categoryKey,
        bool skipRecentFiles = false)
    {
        if (ctx.DirectoryExists(path))
        {
            builder.Add(variantKey, categoryKey, path, skipRecentFiles);
        }
    }

    // ------------------------------------------------------------------
    // Generic apps with conservative cache-name discovery
    // ------------------------------------------------------------------
    private static AppProfileDetection DetectGenericApp(
        AppCleanupContext ctx,
        string? customRoot,
        TargetBuilder builder,
        string variantKey,
        string[] variantKeys,
        string[] defaultRoots,
        int depth,
        string[] installCandidates,
        Action<AppCleanupContext, TargetBuilder>? addExtraTargets = null)
    {
        var install = FindInstallDirectory(ctx, installCandidates);
        var version = ReadAppInstalledVersion(ctx, builder.Kind, install);
        IReadOnlyList<string> roots = customRoot is not null
            ? new List<string> { customRoot }
            : DistinctExistingDirectories(ctx, defaultRoots);

        foreach (var root in roots)
        {
            DiscoverSafeNamedCaches(root, variantKey, ctx, builder, maxDepth: depth);
        }

        if (install is not null || roots.Count > 0 || builder.Targets.Count > 0)
        {
            builder.MarkVariant(variantKey);
        }

        addExtraTargets?.Invoke(ctx, builder);

        return new AppProfileDetection(
            builder.Kind, builder.AppId, install ?? string.Empty, roots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static string[] GetDingTalkRoots(AppCleanupContext ctx)
    {
        var roots = new List<string>
        {
            Path.Combine(ctx.RoamingAppData, "DingTalk"),
            Path.Combine(ctx.LocalAppData, "DingTalk"),
        };

        // Newer DingTalk builds store their Electron/CEF cache under a
        // version-suffixed folder such as %LOCALAPPDATA%\DingTalk_91.
        foreach (var baseDir in new[] { ctx.LocalAppData, ctx.RoamingAppData })
        {
            try
            {
                if (!ctx.DirectoryExists(baseDir))
                {
                    continue;
                }

                foreach (var directory in Directory.GetDirectories(baseDir))
                {
                    var name = Path.GetFileName(directory);
                    if (name.Equals("DingTalk", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("DingTalk_", StringComparison.OrdinalIgnoreCase))
                    {
                        roots.Add(directory);
                    }
                }
            }
            catch
            {
                // Best effort: a missing or inaccessible folder never fails detection.
            }
        }

        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void AddWpsExtraTargets(AppCleanupContext ctx, TargetBuilder builder)
    {
        // WPS Photo downloads component packages here; these are update/install
        // packages, not user photos (user photos live in Documents/Pictures).
        builder.Add(
            "AppVariant_Wps",
            "AppCat_Update",
            Path.Combine(ctx.RoamingAppData, "Kingsoft", "wpsphoto+", "download"));
        builder.Add(
            "AppVariant_Wps",
            "AppCat_Update",
            Path.Combine(ctx.LocalAppData, "Kingsoft", "WPS Cloud Files", "update"));
    }

    private static AppProfileDetection DetectTeams(AppCleanupContext ctx, string? customRoot, TargetBuilder builder)
    {
        var classicRoot = Path.Combine(ctx.RoamingAppData, "Microsoft", "Teams");
        var newTeamsRoot = Path.Combine(
            ctx.LocalAppData, "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache", "Microsoft", "MSTeams");
        var install = FindInstallDirectory(ctx, new[]
        {
            Path.Combine(ctx.LocalAppData, "Microsoft", "Teams", "current"),
            Path.Combine(ctx.LocalAppData, "Microsoft", "Teams"),
            Path.Combine(ctx.LocalAppData, "Programs", "Teams"),
        });
        var version = ReadAppInstalledVersion(ctx, CommonAppKind.MicrosoftTeams, install);

        var roots = new List<string>();
        if (customRoot is not null)
        {
            roots.Add(customRoot);
        }
        else
        {
            AddIfExists(ctx, roots, classicRoot);
            AddIfExists(ctx, roots, newTeamsRoot);
        }

        roots = DistinctExistingDirectories(ctx, roots);
        foreach (var root in roots)
        {
            var isNewTeams = customRoot is null &&
                             PathSafety.PathsEqual(root, newTeamsRoot);
            var variantKey = isNewTeams ? "AppVariant_TeamsNew" : "AppVariant_TeamsClassic";

            if (customRoot is not null && ctx.DirectoryExists(Path.Combine(root, "EBWebView")))
            {
                variantKey = "AppVariant_TeamsNew";
            }

            DiscoverSafeNamedCaches(
                root,
                variantKey,
                ctx,
                builder,
                maxDepth: isNewTeams || variantKey == "AppVariant_TeamsNew" ? 6 : 2);

            // Classic Teams writes a single logs.txt in the root. File-level allowlist only.
            if (ctx.FileExists(Path.Combine(root, "logs.txt")))
            {
                builder.Add(
                    variantKey,
                    "AppCat_Logs",
                    root,
                    skipRecentFiles: false,
                    includeFilePatterns: new[] { "logs.txt" },
                    recursive: false);
            }
        }

        return new AppProfileDetection(
            CommonAppKind.MicrosoftTeams, "teams", install ?? string.Empty, roots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static AppProfileDetection DetectFeishu(
        AppCleanupContext ctx,
        string? customRoot,
        TargetBuilder builder)
    {
        var install = FindInstallDirectory(ctx, new[]
        {
            Path.Combine(ctx.LocalAppData, "Programs", "Feishu", "Feishu.exe"),
            Path.Combine(ctx.LocalAppData, "Feishu", "Feishu.exe"),
            Path.Combine(ctx.ProgramFiles, "Feishu", "Feishu.exe"),
            Path.Combine(ctx.ProgramFilesX86, "Feishu", "Feishu.exe"),
            Path.Combine(ctx.LocalAppData, "Programs", "Lark", "Lark.exe"),
            Path.Combine(ctx.ProgramFiles, "Lark", "Lark.exe"),
        });
        var version = ReadAppInstalledVersion(ctx, CommonAppKind.Feishu, install);
        IReadOnlyList<string> roots = customRoot is not null
            ? new List<string> { customRoot }
            : DistinctExistingDirectories(ctx, new[]
            {
                Path.Combine(ctx.LocalAppData, "Feishu"),
                Path.Combine(ctx.RoamingAppData, "Feishu"),
                Path.Combine(ctx.LocalAppData, "Lark"),
                Path.Combine(ctx.RoamingAppData, "Lark"),
            });

        foreach (var root in roots)
        {
            DiscoverSafeNamedCaches(root, "AppVariant_Feishu", ctx, builder, maxDepth: 4);

            // Feishu/Lark are Electron apps: caches live inside User Data\Default.
            // "user data" is normally an excluded container for generic discovery,
            // so descend into this one explicitly for Feishu only.
            var userData = Path.Combine(root, "User Data");
            if (ctx.DirectoryExists(userData))
            {
                DiscoverSafeNamedCaches(userData, "AppVariant_Feishu", ctx, builder, maxDepth: 4);
            }
        }

        if (install is not null || roots.Count > 0 || builder.Targets.Count > 0)
        {
            builder.MarkVariant("AppVariant_Feishu");
        }

        return new AppProfileDetection(
            CommonAppKind.Feishu, "feishu", install ?? string.Empty, roots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static AppProfileDetection DetectWeMeet(
        AppCleanupContext ctx,
        string? customRoot,
        TargetBuilder builder)
    {
        // Tencent Meeting (WeMeet) keeps downloaded/log/cache data under
        // %APPDATA%\Tencent\WeMeet\Global. Per-user folders (Users\*) and
        // extracted runtime resources (Global\Data\DynamicResource) are excluded.
        var install = FindInstallDirectory(ctx, new[]
        {
            Path.Combine(ctx.ProgramFiles, "Tencent", "WeMeet", "wemeetapp_new.exe"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "WeMeet", "wemeetapp.exe"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "WeMeet", "wemeetapp.exe"),
            Path.Combine(ctx.ProgramFiles, "Tencent", "WeMeet"),
            Path.Combine(ctx.ProgramFilesX86, "Tencent", "WeMeet"),
        });
        var version = ReadAppInstalledVersion(ctx, CommonAppKind.WeMeet, install);
        IReadOnlyList<string> roots = customRoot is not null
            ? new List<string> { customRoot }
            : DistinctExistingDirectories(ctx, new[]
            {
                Path.Combine(ctx.RoamingAppData, "Tencent", "WeMeet"),
                Path.Combine(ctx.LocalAppData, "Tencent", "Wemeet"),
                Path.Combine(ctx.LocalAppData, "Tencent", "WeMeet"),
            });

        var explicitTargets = new (string Relative, string CategoryKey, bool SkipRecent)[]
        {
            (Path.Combine("Global", "Logs"), "AppCat_Logs", false),
            (Path.Combine("Global", "UpdatePackages"), "AppCat_Update", false),
            (Path.Combine("Global", "Data", "WebkitCacheData"), "AppCat_Web", false),
            (Path.Combine("Global", "Data", "DynamicResourcePackage"), "AppCat_Cache", false),
        };

        foreach (var root in roots)
        {
            foreach (var (relative, categoryKey, skipRecent) in explicitTargets)
            {
                builder.Add("AppVariant_WeMeet", categoryKey, Path.Combine(root, relative), skipRecent);
            }
        }

        if (install is not null || roots.Count > 0 || builder.Targets.Count > 0)
        {
            builder.MarkVariant("AppVariant_WeMeet");
        }

        return new AppProfileDetection(
            CommonAppKind.WeMeet, "wemeet", install ?? string.Empty, roots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static AppProfileDetection DetectSimpleApp(
        AppCleanupContext ctx,
        string? customRoot,
        TargetBuilder builder,
        string variantKey,
        string[] defaultRoots,
        string[] installCandidates,
        string[] executableNames,
        int depth = 4)
    {
        var install = FindInstallDirectory(ctx, installCandidates);
        var version = ReadInstalledVersion(ctx, install, executableNames);
        IReadOnlyList<string> roots = customRoot is not null
            ? new List<string> { customRoot }
            : DistinctExistingDirectories(ctx, defaultRoots);

        var relativeTargets = new (string Relative, string CategoryKey, bool SkipRecent)[]
        {
            ("Cache", "AppCat_Cache", false),
            ("Temp", "AppCat_Temp", true),
            ("Log", "AppCat_Logs", false),
            ("Logs", "AppCat_Logs", false),
            ("Crash", "AppCat_Crash", true),
            ("Crashpad", "AppCat_Crash", true),
            ("Update", "AppCat_Update", false),
            ("Updater", "AppCat_Update", false),
            (Path.Combine("Global", "Cache"), "AppCat_Cache", false),
            (Path.Combine("Global", "Temp"), "AppCat_Temp", true),
            (Path.Combine("Global", "Log"), "AppCat_Logs", false),
            (Path.Combine("Global", "Logs"), "AppCat_Logs", false),
            (Path.Combine("Global", "Crash"), "AppCat_Crash", true),
            (Path.Combine("Global", "Update"), "AppCat_Update", false),
        };

        foreach (var root in roots)
        {
            DiscoverSafeNamedCaches(root, variantKey, ctx, builder, maxDepth: depth);
            foreach (var (relative, categoryKey, skipRecent) in relativeTargets)
            {
                builder.Add(variantKey, categoryKey, Path.Combine(root, relative), skipRecent);
            }
        }

        if (install is not null || roots.Count > 0 || builder.Targets.Count > 0)
        {
            builder.MarkVariant(variantKey);
        }

        return new AppProfileDetection(
            builder.Kind, builder.AppId, install ?? string.Empty, roots,
            customRoot is not null, customRoot, builder.Targets, builder.VariantKeys.ToArray(),
            matchedCustomRoot: builder.MatchedCustomRoot,
            installedVersion: version ?? string.Empty);
    }

    private static AppProfileDetection DetectBaiduNetdisk(AppCleanupContext ctx, string? customRoot, TargetBuilder builder) =>
        DetectSimpleApp(
            ctx,
            customRoot,
            builder,
            "AppVariant_BaiduNetdisk",
            new[]
            {
                Path.Combine(ctx.RoamingAppData, "baidu", "BaiduNetdisk"),
                Path.Combine(ctx.LocalAppData, "baidu", "BaiduNetdisk"),
            },
            new[]
            {
                Path.Combine(ctx.ProgramFilesX86, "Baidu", "BaiduNetdisk", "BaiduNetdisk.exe"),
                Path.Combine(ctx.ProgramFiles, "Baidu", "BaiduNetdisk", "BaiduNetdisk.exe"),
                Path.Combine(ctx.LocalAppData, "baidu", "BaiduNetdisk", "BaiduNetdisk.exe"),
            },
            new[] { "BaiduNetdisk.exe" });

    private static AppProfileDetection DetectTencentVideo(AppCleanupContext ctx, string? customRoot, TargetBuilder builder) =>
        DetectSimpleApp(
            ctx,
            customRoot,
            builder,
            "AppVariant_TencentVideo",
            new[]
            {
                Path.Combine(ctx.RoamingAppData, "Tencent", "QQLive"),
                Path.Combine(ctx.LocalAppData, "Tencent", "QQLive"),
            },
            new[]
            {
                Path.Combine(ctx.ProgramFilesX86, "Tencent", "QQLive", "QQLive.exe"),
                Path.Combine(ctx.ProgramFiles, "Tencent", "QQLive", "QQLive.exe"),
                Path.Combine(ctx.LocalAppData, "Tencent", "QQLive", "QQLive.exe"),
            },
            new[] { "QQLive.exe" });

    private static AppProfileDetection DetectIQIYI(AppCleanupContext ctx, string? customRoot, TargetBuilder builder) =>
        DetectSimpleApp(
            ctx,
            customRoot,
            builder,
            "AppVariant_IQIYI",
            new[]
            {
                Path.Combine(ctx.LocalAppData, "iQIYI"),
                Path.Combine(ctx.RoamingAppData, "iQIYI"),
            },
            new[]
            {
                Path.Combine(ctx.ProgramFilesX86, "iQIYI", "QyClient.exe"),
                Path.Combine(ctx.ProgramFiles, "iQIYI", "QyClient.exe"),
                Path.Combine(ctx.LocalAppData, "iQIYI", "QyClient.exe"),
                Path.Combine(ctx.LocalAppData, "iQIYI", "iQIYI.exe"),
            },
            new[] { "QyClient.exe", "iQIYI.exe", "IQIYI.exe" });

    private static AppProfileDetection DetectYouku(AppCleanupContext ctx, string? customRoot, TargetBuilder builder) =>
        DetectSimpleApp(
            ctx,
            customRoot,
            builder,
            "AppVariant_Youku",
            new[]
            {
                Path.Combine(ctx.LocalAppData, "Youku"),
                Path.Combine(ctx.RoamingAppData, "Youku"),
            },
            new[]
            {
                Path.Combine(ctx.ProgramFilesX86, "Youku", "YoukuClient.exe"),
                Path.Combine(ctx.ProgramFiles, "Youku", "YoukuClient.exe"),
                Path.Combine(ctx.LocalAppData, "Youku", "YoukuClient.exe"),
            },
            new[] { "YoukuClient.exe", "Youku.exe" });

    private static void DiscoverSafeNamedCaches(
        string root,
        string variantKey,
        AppCleanupContext ctx,
        TargetBuilder builder,
        int maxDepth)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Walk(root, 0);

        void Walk(string directory, int depth)
        {
            if (depth >= maxDepth)
            {
                return;
            }

            var normalized = NormalizeDirectory(directory);
            if (normalized is null || !ctx.DirectoryExists(normalized) || !visited.Add(normalized))
            {
                return;
            }

            string[] children;
            try
            {
                children = Directory.GetDirectories(normalized);
            }
            catch
            {
                return;
            }

            Array.Sort(children, StringComparer.OrdinalIgnoreCase);
            foreach (var child in children)
            {
                if (IsReparsePoint(child))
                {
                    continue;
                }

                var name = Path.GetFileName(child);
                var lower = name.ToLowerInvariant();

                if (SafeCacheDirectoryNames.Contains(lower))
                {
                    builder.Add(variantKey, "AppCat_Cache", child);
                    continue;
                }

                if (SafeLogDirectoryNames.Contains(lower))
                {
                    builder.Add(variantKey, "AppCat_Logs", child);
                    continue;
                }

                if (SafeCrashDirectoryNames.Contains(lower))
                {
                    if (lower == "crashpad")
                    {
                        var reports = Path.Combine(child, "reports");
                        if (ctx.DirectoryExists(reports))
                        {
                            builder.Add(variantKey, "AppCat_Crash", reports, skipRecentFiles: true);
                        }
                    }
                    else
                    {
                        builder.Add(variantKey, "AppCat_Crash", child, skipRecentFiles: true);
                    }

                    continue;
                }

                if (lower == "service worker")
                {
                    foreach (var sub in new[] { "CacheStorage", "ScriptCache" })
                    {
                        var path = Path.Combine(child, sub);
                        if (ctx.DirectoryExists(path))
                        {
                            builder.Add(variantKey, "AppCat_Cache", path);
                        }
                    }

                    continue;
                }

                if (ExcludedDiscoveryNames.Contains(lower))
                {
                    continue;
                }

                Walk(child, depth + 1);
            }
        }
    }

    // ------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------
    private static string? FindInstallDirectory(AppCleanupContext ctx, IEnumerable<string?> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var normalized = NormalizeDirectory(candidate);
            if (normalized is null)
            {
                continue;
            }

            if (ctx.DirectoryExists(normalized))
            {
                return normalized;
            }

            if (ctx.FileExists(normalized))
            {
                var parent = Path.GetDirectoryName(normalized);
                if (!string.IsNullOrWhiteSpace(parent) && ctx.DirectoryExists(parent))
                {
                    return NormalizeDirectory(parent);
                }
            }
        }

        return null;
    }

    private static string? ReadAppInstalledVersion(AppCleanupContext ctx, CommonAppKind kind, string? installDirectory)
    {
        if (string.IsNullOrWhiteSpace(installDirectory))
        {
            return null;
        }

        return kind switch
        {
            CommonAppKind.WeChat => ReadInstalledVersion(ctx, installDirectory, "Weixin.exe", "WeChat.exe", Path.Combine("Bin", "WeChat.exe")),
            CommonAppKind.WeCom => ReadInstalledVersion(ctx, installDirectory, "WXWork.exe", "WXWorkApp.exe"),
            CommonAppKind.QQ => ReadInstalledVersion(ctx, installDirectory, "QQ.exe", Path.Combine("Bin", "QQ.exe"), Path.Combine("QQNT", "QQ.exe")),
            CommonAppKind.QQMusic => ReadInstalledVersion(ctx, installDirectory, "QQMusic.exe", Path.Combine("Bin", "QQMusic.exe")),
            CommonAppKind.NetEaseCloudMusic => ReadInstalledVersion(ctx, installDirectory, "cloudmusic.exe"),
            CommonAppKind.DingTalk => ReadInstalledVersion(ctx, installDirectory, "DingTalk.exe", "DingtalkLauncher.exe"),
            CommonAppKind.WpsOffice => ReadWpsInstalledVersion(ctx, installDirectory),
            CommonAppKind.MicrosoftTeams => ReadInstalledVersion(ctx, installDirectory, Path.Combine("current", "Teams.exe"), "Teams.exe", "ms-teams.exe"),
            CommonAppKind.Feishu => ReadInstalledVersion(ctx, installDirectory, "Feishu.exe", "Lark.exe"),
            CommonAppKind.WeMeet => ReadInstalledVersion(ctx, installDirectory, "wemeetapp_new.exe", "wemeetapp.exe"),
            _ => null,
        };
    }

    private static string? ReadWpsInstalledVersion(AppCleanupContext ctx, string installDirectory)
    {
        return ReadInstalledVersion(ctx, installDirectory, Path.Combine("office6", "wps.exe"), "wps.exe")
               ?? ReadInstalledVersionInChildDirectories(ctx, installDirectory, Path.Combine("office6", "wps.exe"));
    }

    private static string? ReadInstalledVersion(AppCleanupContext ctx, string? installDirectory, params string[] relativeExePaths)
    {
        if (string.IsNullOrWhiteSpace(installDirectory))
        {
            return null;
        }

        foreach (var relative in relativeExePaths)
        {
            var executable = Path.Combine(installDirectory, relative);
            if (!ctx.FileExists(executable))
            {
                continue;
            }

            var version = ctx.GetFileVersion(executable);
            if (!string.IsNullOrWhiteSpace(version))
            {
                return version.Trim();
            }
        }

        return null;
    }

    private static string? ReadInstalledVersionInChildDirectories(
        AppCleanupContext ctx,
        string installDirectory,
        string relativeExePath)
    {
        try
        {
            if (!ctx.DirectoryExists(installDirectory))
            {
                return null;
            }

            foreach (var child in Directory.GetDirectories(installDirectory)
                         .OrderByDescending(directory => Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase))
            {
                var version = ReadInstalledVersion(ctx, child, relativeExePath);
                if (!string.IsNullOrWhiteSpace(version))
                {
                    return version;
                }
            }
        }
        catch
        {
            // Nested version folders are best effort and never fail detection.
        }

        return null;
    }

    private static string? RegistryDirectory(AppCleanupContext ctx, string registryPath)
    {
        var value = ctx.GetRegistryValue(registryPath);
        return string.IsNullOrWhiteSpace(value) ? null : NormalizeDirectory(value);
    }

    private static string? NormalizeDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var trimmed = path.Trim().Trim('"');
            if (trimmed.Length == 0)
            {
                return null;
            }

            if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var parent = Path.GetDirectoryName(trimmed);
                return string.IsNullOrWhiteSpace(parent) ? null : PathNormalizer.Normalize(parent);
            }

            return PathNormalizer.Normalize(trimmed);
        }
        catch
        {
            return null;
        }
    }

    private static string? NormalizeExistingDirectory(AppCleanupContext ctx, string? path)
    {
        var normalized = NormalizeDirectory(path);
        return normalized is not null && ctx.DirectoryExists(normalized) ? normalized : null;
    }

    private static void AddIfExists(AppCleanupContext ctx, List<string> list, string? path)
    {
        var normalized = NormalizeDirectory(path);
        if (normalized is not null && ctx.DirectoryExists(normalized))
        {
            list.Add(normalized);
        }
    }

    private static List<string> DistinctExistingDirectories(AppCleanupContext ctx, IEnumerable<string?> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var path in paths)
        {
            var normalized = NormalizeDirectory(path);
            if (normalized is not null && ctx.DirectoryExists(normalized) && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
    }

    private sealed class TargetBuilder
    {
        private readonly AppCleanupContext _context;
        private readonly CleanerEnvironment _environment;
        private readonly string? _customRoot;
        private readonly HashSet<string> _seenPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _variantKeys = new();

        public TargetBuilder(CommonAppKind kind, AppCleanupContext context, CleanerEnvironment environment, string? customRoot)
        {
            Kind = kind;
            AppId = GetAppId(kind);
            _context = context;
            _environment = environment;
            _customRoot = customRoot;
        }

        public CommonAppKind Kind { get; }

        public string AppId { get; }

        public List<AppCleanupTarget> Targets { get; } = new();

        public IReadOnlyList<string> VariantKeys => _variantKeys;

        public bool MatchedCustomRoot { get; private set; }

        public void Add(
            string variantKey,
            string categoryKey,
            string path,
            bool skipRecentFiles = false,
            IReadOnlyList<string>? includeFilePatterns = null,
            bool recursive = true)
        {
            var normalized = NormalizeDirectory(path);
            if (normalized is null || !_context.DirectoryExists(normalized) || IsReparsePoint(normalized))
            {
                return;
            }

            // Custom app data roots are user-selected. Never allow a discovered
            // cleanup target to escape into protected system/Program Files roots,
            // even if a folder there mimics an app's cache layout.
            if (!PathSafety.IsSafeCleanupRoot(normalized, _environment, allowInsideUserFolders: true))
            {
                return;
            }

            if (!_seenPaths.Add(normalized))
            {
                return;
            }

            if (_customRoot is not null &&
                (PathSafety.PathsEqual(normalized, _customRoot) || PathSafety.IsSubPath(normalized, _customRoot)))
            {
                MatchedCustomRoot = true;
            }

            var displayPath = PathSafety.ToFriendlyPath(normalized, _environment);
            var label = $"{Localization.Get(variantKey)} · {Localization.Get(categoryKey)}";
            var index = Targets.Count + 1;
            var id = $"app-{AppId}-{index:000}-{variantKey.Replace("AppVariant_", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}-{categoryKey.Replace("AppCat_", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}";
            var cleanTarget = new CleanTarget(id, label, normalized, displayPath, skipRecentFiles, includeFilePatterns, recursive);
            Targets.Add(new AppCleanupTarget(Kind, AppId, variantKey, categoryKey, cleanTarget));
            MarkVariant(variantKey);
        }

        public void MarkVariant(string variantKey)
        {
            if (!string.IsNullOrWhiteSpace(variantKey) &&
                !_variantKeys.Contains(variantKey, StringComparer.OrdinalIgnoreCase))
            {
                _variantKeys.Add(variantKey);
            }
        }
    }
}

/// <summary>Builds a tiny in-memory CleanerEngine for app-specific preview/clean.</summary>
public static class AppCleanupEngineFactory
{
    public static CleanerEngine CreateEngine(IReadOnlyList<AppCleanupTarget> targets)
    {
        Compat.ThrowIfNull(targets);
        var environment = CleanerEnvironment.FromMachine();
        foreach (var target in targets)
        {
            if (!PathSafety.IsSafeCleanupRoot(target.Target.Path, environment, allowInsideUserFolders: true))
            {
                throw new ArgumentException("Unsafe cleanup target path.", nameof(targets));
            }
        }

        var category = new CleanCategory(
            CleanCategoryKind.AppCache,
            Localization.Get("AppsCleanCategoryTitle"),
            Localization.Get("AppsCleanCategoryDesc"),
            Localization.Get("AppsCleanCategoryNote"),
            targets.Select(target => target.Target).ToArray());
        var catalog = new CleanCatalog(new[] { category }, environment);
        return new CleanerEngine(catalog, NoopRecycleBinService.Instance);
    }

    private sealed class NoopRecycleBinService : IRecycleBinService
    {
        public static readonly NoopRecycleBinService Instance = new();

        public RecycleBinInfo Query() => new(false, 0, 0, null);

        public RecycleBinEmptyResult Empty() => new(false, 0, 0, null);
    }
}
