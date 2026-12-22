namespace StarCleaner.Core;

internal static class CleanCatalogFactory
{
    public static CleanCatalog CreateDefault(CleanerEnvironment environment)
    {
        Compat.ThrowIfNull(environment);
        var collector = new TargetCollector(environment);

        // 1. Temporary files -------------------------------------------------
        AddFixed(collector, CleanCategoryKind.SystemTemp, "user-temp", "Target_UserTemp",
            environment.Temp, skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.SystemTemp, "local-temp", "Target_LocalAppDataTemp",
            Path.Combine(environment.LocalAppData, "Temp"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.SystemTemp, "windows-temp", "Target_WindowsTemp",
            Path.Combine(environment.SystemRoot, "Temp"), skipRecentFiles: true);

        // 2. Browser caches --------------------------------------------------
        AddChromiumBrowser(collector, "Microsoft Edge", "edge",
            Path.Combine(environment.LocalAppData, "Microsoft", "Edge", "User Data"));
        AddChromiumBrowser(collector, "Microsoft Edge Beta", "edge-beta",
            Path.Combine(environment.LocalAppData, "Microsoft", "Edge Beta", "User Data"));
        AddChromiumBrowser(collector, "Microsoft Edge Dev", "edge-dev",
            Path.Combine(environment.LocalAppData, "Microsoft", "Edge Dev", "User Data"));
        AddChromiumBrowser(collector, "Microsoft Edge Canary", "edge-canary",
            Path.Combine(environment.LocalAppData, "Microsoft", "Edge SxS", "User Data"));
        AddChromiumBrowser(collector, "Google Chrome", "chrome",
            Path.Combine(environment.LocalAppData, "Google", "Chrome", "User Data"));
        AddChromiumBrowser(collector, "Google Chrome Beta", "chrome-beta",
            Path.Combine(environment.LocalAppData, "Google", "Chrome Beta", "User Data"));
        AddChromiumBrowser(collector, "Google Chrome Dev", "chrome-dev",
            Path.Combine(environment.LocalAppData, "Google", "Chrome Dev", "User Data"));
        AddChromiumBrowser(collector, "Google Chrome Canary", "chrome-canary",
            Path.Combine(environment.LocalAppData, "Google", "Chrome SxS", "User Data"));
        AddChromiumBrowser(collector, "Brave", "brave",
            Path.Combine(environment.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data"));
        AddChromiumBrowser(collector, "Brave Beta", "brave-beta",
            Path.Combine(environment.LocalAppData, "BraveSoftware", "Brave-Browser-Beta", "User Data"));
        AddChromiumBrowser(collector, "Brave Nightly", "brave-nightly",
            Path.Combine(environment.LocalAppData, "BraveSoftware", "Brave-Browser-Nightly", "User Data"));
        AddChromiumBrowser(collector, "Vivaldi", "vivaldi",
            Path.Combine(environment.LocalAppData, "Vivaldi", "User Data"));
        AddOperaBrowser(collector, environment);
        AddFirefoxBrowser(collector,
            Path.Combine(environment.LocalAppData, "Mozilla", "Firefox", "Profiles"),
            environment);

        // 3. Windows / graphics / store-app caches ---------------------------
        AddFixed(collector, CleanCategoryKind.AppCache, "app-inetcache", "Target_AppInetCache",
            Path.Combine(environment.LocalAppData, "Microsoft", "Windows", "INetCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-d3d", "Target_AppD3D",
            Path.Combine(environment.LocalAppData, "D3DSCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-nvidia-dx", "Target_AppNvidiaDx",
            Path.Combine(environment.LocalAppData, "NVIDIA", "DXCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-nvidia-gl", "Target_AppNvidiaGl",
            Path.Combine(environment.LocalAppData, "NVIDIA", "GLCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-amd-dx", "Target_AppAmdDx",
            Path.Combine(environment.LocalAppData, "AMD", "DxCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-amd-gl", "Target_AppAmdGl",
            Path.Combine(environment.LocalAppData, "AMD", "GLCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-intel-shader", "Target_AppIntelShader",
            Path.Combine(environment.LocalAppData, "Intel", "ShaderCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-nvidia-compute", "Target_AppNvidiaCompute",
            Path.Combine(environment.LocalAppData, "NVIDIA", "ComputeCache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-nvidia-nv", "Target_AppNvidiaNvCache",
            Path.Combine(environment.LocalAppData, "NVIDIA Corporation", "NV_Cache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-amd-dx9", "Target_AppAmdDx9",
            Path.Combine(environment.LocalAppData, "AMD", "Dx9Cache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-directx-shader-extra", "Target_AppDirectXShaderExtra",
            Path.Combine(environment.LocalAppData, "Microsoft", "DirectX Shader Cache"));
        AddFixed(collector, CleanCategoryKind.AppCache, "app-rdp-cache", "Target_RdpCache",
            Path.Combine(environment.LocalAppData, "Microsoft", "Terminal Server Client", "Cache"),
            skipRecentFiles: true);
        AddExplorerCacheTarget(collector, environment);
        AddStoreAppCaches(collector, Path.Combine(environment.LocalAppData, "Packages"));

        // 4. Crash dumps and Windows Error Reporting ------------------------
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-crashdumps", "Target_CrashDumps",
            Path.Combine(environment.LocalAppData, "CrashDumps"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-user-archive", "Target_UserWerArchive",
            Path.Combine(environment.LocalAppData, "Microsoft", "Windows", "WER", "ReportArchive"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-user-queue", "Target_UserWerQueue",
            Path.Combine(environment.LocalAppData, "Microsoft", "Windows", "WER", "ReportQueue"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-user-temp", "Target_UserWerTemp",
            Path.Combine(environment.LocalAppData, "Microsoft", "Windows", "WER", "Temp"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-system-archive", "Target_SystemWerArchive",
            Path.Combine(environment.ProgramData, "Microsoft", "Windows", "WER", "ReportArchive"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-system-queue", "Target_SystemWerQueue",
            Path.Combine(environment.ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-system-temp", "Target_SystemWerTemp",
            Path.Combine(environment.ProgramData, "Microsoft", "Windows", "WER", "Temp"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-minidump", "Target_Minidump",
            Path.Combine(environment.SystemRoot, "Minidump"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-live-kernel", "Target_LiveKernelReports",
            Path.Combine(environment.SystemRoot, "LiveKernelReports"), skipRecentFiles: true);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "reports-windows-logs", "Target_WindowsLogs",
            Path.Combine(environment.SystemRoot, "Logs"), skipRecentFiles: true);

        return Build(collector, environment);
    }

    public static CleanCatalog CreateSandbox(string sandboxRoot)
    {
        if (string.IsNullOrWhiteSpace(sandboxRoot))
        {
            throw new ArgumentException(Localization.Get("Error_SandboxEmpty"), nameof(sandboxRoot));
        }

        var root = PathNormalizer.Normalize(sandboxRoot);
        var hostEnvironment = CleanerEnvironment.FromMachine();
        if (!PathSafety.IsSafeCleanupRoot(root, hostEnvironment, allowInsideUserFolders: true))
        {
            throw new ArgumentException(Localization.Get("Error_SandboxUnsafe"), nameof(sandboxRoot));
        }

        if (File.Exists(root))
        {
            throw new ArgumentException(Localization.Get("Error_SandboxUnsafe"), nameof(sandboxRoot));
        }

        try
        {
            if ((Directory.Exists(root) &&
                 (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0) ||
                SafeDirectoryWalker.HasReparsePointAncestor(root))
            {
                throw new ArgumentException(Localization.Get("Error_SandboxUnsafe"), nameof(sandboxRoot));
            }
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch
        {
            throw new ArgumentException(Localization.Get("Error_SandboxUnsafe"), nameof(sandboxRoot));
        }

        if (Directory.Exists(root) &&
            !File.Exists(Path.Combine(root, CleanCatalog.SandboxMarkerFileName)))
        {
            bool isEmpty;
            try
            {
                isEmpty = !Directory.EnumerateFileSystemEntries(root).Any();
            }
            catch
            {
                throw new ArgumentException(Localization.Get("Error_SandboxUnsafe"), nameof(sandboxRoot));
            }

            if (!isEmpty)
            {
                // Never treat an existing unrelated folder (which may already contain
                // temp/browser/logs subfolders) as a disposable sandbox.
                throw new ArgumentException(Localization.Get("Error_SandboxNotEmpty"), nameof(sandboxRoot));
            }
        }

        var environment = hostEnvironment with { SandboxRoot = root };
        var collector = new TargetCollector(environment);
        const bool allowUserFolders = true;

        AddFixed(collector, CleanCategoryKind.SystemTemp, "sandbox-temp", "Target_SandboxTemp",
            Path.Combine(root, "temp"), skipRecentFiles: true, allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.BrowserCache, "sandbox-edge-cache", "Target_SandboxEdgeCache",
            Path.Combine(root, "browser", "edge", "Default", "Cache", "Cache_Data"), allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.BrowserCache, "sandbox-edge-code", "Target_SandboxEdgeCode",
            Path.Combine(root, "browser", "edge", "Default", "Code Cache"), allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.BrowserCache, "sandbox-firefox-cache", "Target_SandboxFirefoxCache",
            Path.Combine(root, "browser", "firefox", "cache2"), allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.AppCache, "sandbox-inetcache", "Target_SandboxInetCache",
            Path.Combine(root, "app-cache", "INetCache"), allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.AppCache, "sandbox-d3d", "Target_SandboxD3D",
            Path.Combine(root, "app-cache", "D3DSCache"), allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "sandbox-crashdumps", "Target_SandboxCrashDumps",
            Path.Combine(root, "logs", "CrashDumps"), skipRecentFiles: true, allowInsideUserFolders: allowUserFolders);
        AddFixed(collector, CleanCategoryKind.ErrorReports, "sandbox-wer", "Target_SandboxWer",
            Path.Combine(root, "logs", "WER"), skipRecentFiles: true, allowInsideUserFolders: allowUserFolders);

        return Build(collector, environment);
    }

    private static CleanCatalog Build(TargetCollector collector, CleanerEnvironment environment)
    {
        var categories = new List<CleanCategory>
        {
            CreateCategory(CleanCategoryKind.SystemTemp, collector),
            CreateCategory(CleanCategoryKind.BrowserCache, collector),
            CreateCategory(CleanCategoryKind.AppCache, collector),
            CreateCategory(CleanCategoryKind.ErrorReports, collector),
            new(CleanCategoryKind.RecycleBin,
                Localization.Get("Category_RecycleBin_Title"),
                Localization.Get("Category_RecycleBin_Desc"),
                Localization.Get("Category_RecycleBin_Note"),
                Array.Empty<CleanTarget>(),
                isRecycleBin: true),
        };

        return new CleanCatalog(categories, environment);
    }

    private static CleanCategory CreateCategory(CleanCategoryKind kind, TargetCollector collector) =>
        new(kind,
            Localization.Get($"Category_{kind}_Title"),
            Localization.Get($"Category_{kind}_Desc"),
            Localization.Get($"Category_{kind}_Note"),
            collector.For(kind));

    private static void AddFixed(
        TargetCollector collector,
        CleanCategoryKind kind,
        string id,
        string nameKey,
        string path,
        bool skipRecentFiles = false,
        bool allowInsideUserFolders = false,
        IReadOnlyList<string>? includeFilePatterns = null,
        bool recursive = true)
    {
        collector.TryAdd(
            kind,
            id,
            Localization.Get(nameKey),
            path,
            skipRecentFiles,
            allowInsideUserFolders,
            includeFilePatterns,
            recursive);
    }

    private static void AddChromiumBrowser(
        TargetCollector collector,
        string browserName,
        string slug,
        string userDataRoot)
    {
        if (!Directory.Exists(userDataRoot))
        {
            return;
        }

        // Cache-only folders shared by every profile inside User Data.
        var sharedCaches = new (string RelativePath, string SuffixKey, string IdSuffix, bool SkipRecent)[]
        {
            ("ShaderCache", "Suffix_ShaderCache", "shadercache", false),
            ("GrShaderCache", "Suffix_GrShaderCache", "grshadercache", false),
            ("DawnCache", "Suffix_DawnCache", "dawncache", false),
            ("DawnGraphiteCache", "Suffix_DawnGraphiteCache", "dawngraphitecache", false),
            ("DawnWebGPUCache", "Suffix_DawnWebGpuCache", "dawnwebgpucache", false),
            ("GraphiteDawnCache", "Suffix_GraphiteDawnCache", "graphitedawncache", false),
            ("component_crx_cache", "Suffix_ComponentCrxCache", "componentcrxcache", false),
            (Path.Combine("Crashpad", "reports"), "Suffix_CrashReports", "crashpadreports", true),
        };

        foreach (var (relativePath, suffixKey, idSuffix, skipRecent) in sharedCaches)
        {
            var cachePath = Path.Combine(userDataRoot, relativePath);
            if (!Directory.Exists(cachePath))
            {
                continue;
            }

            collector.TryAdd(
                CleanCategoryKind.BrowserCache,
                $"browser-{slug}-shared-{idSuffix}",
                $"{browserName}{Localization.Get(suffixKey)}",
                cachePath,
                skipRecent);
        }

        string[] profileDirectories;
        try
        {
            profileDirectories = Directory.GetDirectories(userDataRoot);
        }
        catch
        {
            return;
        }

        Array.Sort(profileDirectories, StringComparer.OrdinalIgnoreCase);
        foreach (var profileDirectory in profileDirectories)
        {
            var profileName = Path.GetFileName(profileDirectory);
            if (!IsChromiumProfile(profileName))
            {
                continue;
            }

            var profileSlug = Slug(profileName);
            var cacheLocations = new (string RelativePath, string Suffix, string IdSuffix)[]
            {
                ("Cache", string.Empty, "cache"),
                ("Code Cache", Localization.Get("Suffix_CodeCache"), "codecache"),
                ("GPUCache", Localization.Get("Suffix_GpuCache"), "gpucache"),
                (Path.Combine("Service Worker", "CacheStorage"), Localization.Get("Suffix_ServiceWorkerCache"), "swcache"),
                (Path.Combine("Service Worker", "ScriptCache"), Localization.Get("Suffix_ServiceWorkerScripts"), "swscripts"),
                ("Media Cache", Localization.Get("Suffix_MediaCache"), "mediacache"),
            };

            foreach (var (relativePath, suffix, idSuffix) in cacheLocations)
            {
                var cachePath = Path.Combine(profileDirectory, relativePath);
                if (!Directory.Exists(cachePath))
                {
                    continue;
                }

                collector.TryAdd(
                    CleanCategoryKind.BrowserCache,
                    $"browser-{slug}-{profileSlug}-{idSuffix}",
                    $"{browserName} · {profileName}{suffix}",
                    cachePath,
                    skipRecentFiles: false);
            }
        }
    }

    private static void AddOperaBrowser(TargetCollector collector, CleanerEnvironment environment)
    {
        // Opera stores its Chromium profile directly in Opera Stable (no Default
        // subfolder); cache folders can live under Roaming or LocalAppData.
        var roots = new (string Path, string Name, string Slug)[]
        {
            (Path.Combine(environment.RoamingAppData, "Opera Software", "Opera Stable"), "Opera", "opera"),
            (Path.Combine(environment.LocalAppData, "Opera Software", "Opera Stable"), "Opera", "opera"),
            (Path.Combine(environment.RoamingAppData, "Opera Software", "Opera GX Stable"), "Opera GX", "operagx"),
            (Path.Combine(environment.LocalAppData, "Opera Software", "Opera GX Stable"), "Opera GX", "operagx"),
        };

        var cacheLocations = new (string RelativePath, string SuffixKey, string IdSuffix, bool SkipRecent)[]
        {
            ("Cache", string.Empty, "cache", false),
            ("Code Cache", "Suffix_CodeCache", "codecache", false),
            ("GPUCache", "Suffix_GpuCache", "gpucache", false),
            ("ShaderCache", "Suffix_ShaderCache", "shadercache", false),
            ("GrShaderCache", "Suffix_GrShaderCache", "grshadercache", false),
            (Path.Combine("Service Worker", "CacheStorage"), "Suffix_ServiceWorkerCache", "swcache", false),
            (Path.Combine("Service Worker", "ScriptCache"), "Suffix_ServiceWorkerScripts", "swscripts", false),
            ("Media Cache", "Suffix_MediaCache", "mediacache", false),
            (Path.Combine("Crashpad", "reports"), "Suffix_CrashReports", "crashpadreports", true),
        };

        foreach (var (rootPath, browserName, slug) in roots)
        {
            if (!Directory.Exists(rootPath))
            {
                continue;
            }

            foreach (var (relativePath, suffixKey, idSuffix, skipRecent) in cacheLocations)
            {
                var cachePath = Path.Combine(rootPath, relativePath);
                if (!Directory.Exists(cachePath))
                {
                    continue;
                }

                var suffix = string.IsNullOrEmpty(suffixKey) ? string.Empty : Localization.Get(suffixKey);
                collector.TryAdd(
                    CleanCategoryKind.BrowserCache,
                    $"browser-{slug}-{idSuffix}",
                    $"{browserName}{suffix}",
                    cachePath,
                    skipRecent);
            }
        }
    }

    private static void AddFirefoxBrowser(
        TargetCollector collector,
        string profilesRoot,
        CleanerEnvironment environment)
    {
        if (Directory.Exists(profilesRoot))
        {
            string[] profileDirectories;
            try
            {
                profileDirectories = Directory.GetDirectories(profilesRoot);
            }
            catch
            {
                profileDirectories = Array.Empty<string>();
            }

            Array.Sort(profileDirectories, StringComparer.OrdinalIgnoreCase);
            foreach (var profileDirectory in profileDirectories)
            {
                var profileName = Path.GetFileName(profileDirectory);
                var profileSlug = Slug(profileName);
                var cacheLocations = new (string RelativePath, string Suffix, string IdSuffix)[]
                {
                    ("cache2", string.Empty, "cache2"),
                    ("startupCache", Localization.Get("Suffix_StartupCache"), "startupcache"),
                };

                foreach (var (relativePath, suffix, idSuffix) in cacheLocations)
                {
                    var cachePath = Path.Combine(profileDirectory, relativePath);
                    if (!Directory.Exists(cachePath))
                    {
                        continue;
                    }

                    collector.TryAdd(
                        CleanCategoryKind.BrowserCache,
                        $"browser-firefox-{profileSlug}-{idSuffix}",
                        $"Mozilla Firefox · {profileName}{suffix}",
                        cachePath,
                        skipRecentFiles: false);
                }
            }
        }

        var crashReportsRoot = Path.Combine(environment.RoamingAppData, "Mozilla", "Firefox", "Crash Reports");
        var reportFolders = new (string Folder, string IdSuffix)[]
        {
            ("pending", "pending"),
            ("submitted", "submitted"),
        };

        foreach (var (folder, idSuffix) in reportFolders)
        {
            var reportPath = Path.Combine(crashReportsRoot, folder);
            if (!Directory.Exists(reportPath))
            {
                continue;
            }

            collector.TryAdd(
                CleanCategoryKind.BrowserCache,
                $"browser-firefox-crash-{idSuffix}",
                $"Mozilla Firefox{Localization.Get("Suffix_CrashReports")}",
                reportPath,
                skipRecentFiles: true);
        }
    }

    private static void AddExplorerCacheTarget(TargetCollector collector, CleanerEnvironment environment)
    {
        var explorerDirectory = Path.Combine(environment.LocalAppData, "Microsoft", "Windows", "Explorer");
        if (!Directory.Exists(explorerDirectory))
        {
            return;
        }

        // Shared Explorer folder: only exact thumbnail/icon cache databases are
        // eligible. Everything else in that folder stays untouched.
        collector.TryAdd(
            CleanCategoryKind.AppCache,
            "app-explorer-thumbs",
            Localization.Get("Target_ExplorerThumbs"),
            explorerDirectory,
            skipRecentFiles: false,
            includeFilePatterns: new[] { "thumbcache_*.db", "iconcache_*.db" },
            recursive: false);
    }

    private static void AddStoreAppCaches(TargetCollector collector, string packagesRoot)
    {
        if (!Directory.Exists(packagesRoot))
        {
            return;
        }

        string[] packageDirectories;
        try
        {
            packageDirectories = Directory.GetDirectories(packagesRoot);
        }
        catch
        {
            return;
        }

        Array.Sort(packageDirectories, StringComparer.OrdinalIgnoreCase);
        foreach (var packageDirectory in packageDirectories)
        {
            var folderName = Path.GetFileName(packageDirectory);
            var appName = GetPackageDisplayName(folderName);
            if (string.IsNullOrWhiteSpace(appName))
            {
                continue;
            }

            var packageSlug = Slug(folderName);
            // Only web/temp caches are eligible. LocalState, LocalCache,
            // RoamingState and Settings hold app data and are never targeted.
            var cacheLocations = new (string RelativePath, string NameKey, string IdSuffix, bool SkipRecent)[]
            {
                (Path.Combine("AC", "INetCache"), "Target_UwpInetCache", "inetcache", false),
                (Path.Combine("AC", "Temp"), "Target_UwpTemp", "actemp", true),
                ("TempState", "Target_UwpTempState", "tempstate", true),
            };

            foreach (var (relativePath, nameKey, idSuffix, skipRecent) in cacheLocations)
            {
                var cachePath = Path.Combine(packageDirectory, relativePath);
                if (!HasNonEmptyFile(cachePath))
                {
                    // Hundreds of installed packages have empty cache folders or
                    // only zero-byte placeholders. Register folders that can free
                    // real space, keeping the UI and scan focused.
                    continue;
                }

                collector.TryAdd(
                    CleanCategoryKind.AppCache,
                    $"uwp-{packageSlug}-{idSuffix}",
                    Localization.Format(nameKey, appName),
                    cachePath,
                    skipRecent);
            }
        }
    }

    private static bool HasNonEmptyFile(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return false;
            }

            foreach (var path in Compat.EnumerateFilesRecursive(directory, "*"))
            {
                try
                {
                    if (new FileInfo(path).Length > 0)
                    {
                        return true;
                    }
                }
                catch (IOException)
                {
                    // Skip files that disappear while inspecting the folder.
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip inaccessible files.
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string GetPackageDisplayName(string packageFolderName)
    {
        var separator = packageFolderName.IndexOf('_');
        var name = separator > 0 ? packageFolderName.Substring(0, separator) : packageFolderName;
        return name.Trim();
    }

    private static bool IsChromiumProfile(string profileName) =>
        profileName.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
        profileName.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase) ||
        profileName.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase);

    private static string Slug(string value)
    {
        var characters = value
            .Trim()
            .ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray();
        return new string(characters).Trim('-');
    }

    private sealed class TargetCollector
    {
        private readonly CleanerEnvironment _environment;
        private readonly List<Entry> _entries = new();

        public TargetCollector(CleanerEnvironment environment)
        {
            _environment = environment;
        }

        public void TryAdd(
            CleanCategoryKind kind,
            string id,
            string name,
            string path,
            bool skipRecentFiles,
            bool allowInsideUserFolders = false,
            IReadOnlyList<string>? includeFilePatterns = null,
            bool recursive = true)
        {
            string normalized;
            try
            {
                normalized = PathNormalizer.Normalize(path);
            }
            catch
            {
                return;
            }

            if (!PathSafety.IsSafeCleanupRoot(normalized, _environment, allowInsideUserFolders))
            {
                return;
            }

            if (_entries.Any(entry => entry.Target.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            // Exact duplicates and nested roots would double count the same files.
            // Keep the broader root that was registered first.
            if (_entries.Any(entry => PathSafety.IsSameOrAncestor(entry.Target.Path, normalized)))
            {
                return;
            }

            var nested = _entries
                .Where(entry => PathSafety.IsSubPath(entry.Target.Path, normalized))
                .ToList();
            foreach (var entry in nested)
            {
                _entries.Remove(entry);
            }

            var displayPath = PathSafety.ToFriendlyPath(normalized, _environment);
            _entries.Add(new Entry(
                kind,
                new CleanTarget(id, name, normalized, displayPath, skipRecentFiles, includeFilePatterns, recursive)));
        }

        public IReadOnlyList<CleanTarget> For(CleanCategoryKind kind) =>
            _entries.Where(entry => entry.Kind == kind).Select(entry => entry.Target).ToList();

        private sealed record Entry(CleanCategoryKind Kind, CleanTarget Target);
    }
}
