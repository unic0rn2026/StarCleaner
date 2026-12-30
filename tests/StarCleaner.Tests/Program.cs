using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using StarCleaner.Core;

namespace StarCleaner.Tests;

internal static class Program
{
    private static readonly List<(string Name, Func<Task> Run)> Tests = new();

    private static async Task<int> Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        RegisterTests();

        var passed = 0;
        var failed = 0;
        foreach (var (name, run) in Tests)
        {
            try
            {
                await run();
                passed++;
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Result: {passed} passed, {failed} failed, {Tests.Count} total");
        return failed == 0 ? 0 : 1;
    }

    private static void RegisterTests()
    {
        Tests.Add(("ByteSizeFormatter formats readable sizes", Sync(ByteSizeFormatterTests)));
        Tests.Add(("PathSafety protects system and personal roots", Sync(PathSafetyTests)));
        Tests.Add(("Default catalog has five categories and only real browser profiles", Sync(CatalogTests)));
        Tests.Add(("Sandbox catalog rejects dangerous roots and stays inside sandbox", Sync(SandboxCatalogTests)));
        Tests.Add(("Scan and clean handle temp, caches, logs, recycle bin, locks and junctions", EndToEndTests));
        Tests.Add(("Recycle bin failure is reported while other categories still clean", RecycleBinFailureTests));
        Tests.Add(("Folder recycle bin service counts and empties sandbox folder", Sync(FolderRecycleBinTests)));
        Tests.Add(("Canceled scan does not run", CancellationTests));
        Tests.Add(("HistoryStore keeps newest 30 and survives corrupt files", Sync(HistoryStoreTests)));
        Tests.Add(("Cleaner refuses to remove recent files from protected logs", RecentProtectionTests));
        Tests.Add(("Ancestor junction blocks scan and clean of nested targets", AncestorJunctionTests));
        Tests.Add(("Localization dictionaries are complete in both languages", Sync(LocalizationTests)));
        Tests.Add(("Catalog and engine strings follow the selected language", CatalogLanguageTests));
        Tests.Add(("SettingsStore persists language and tolerates corrupt files", Sync(SettingsStoreTests)));
        Tests.Add(("Pattern targets only touch allowlisted files in a shared folder", PatternTargetTests));
        Tests.Add(("Default catalog discovers deep caches while excluding user data", Sync(DeepCatalogTests)));
        Tests.Add(("WindowsSupport gates Storage Sense by Windows build", Sync(WindowsSupportTests)));
        Tests.Add(("Deep-clean end-to-end removes caches and preserves user data", DeepCleanEndToEndTests));
        Tests.Add(("WeChat 3.x and 4.x rules clean only verified caches and preserve chat data", WeChatRuleTests));
        Tests.Add(("QQ Classic and NTQQ rules clean only verified caches and preserve user data", QqRuleTests));
        Tests.Add(("QQ Music, NetEase, DingTalk, WPS and Teams use safe cache-name discovery", Sync(OtherAppsRuleTests)));
        Tests.Add(("Custom app data roots are validated, override auto roots and persist", Sync(AppCustomRootAndSettingsTests)));
        Tests.Add(("Running process detection matches app process names case-insensitively", Sync(AppProcessDetectorTests)));
        Tests.Add(("WeChat 4.x profile-root data and version-specific app folders are discovered safely", Wechat4ProfileRootAnd3xVersionTests));
        Tests.Add(("DingTalk versioned roots and WPS update packages are discovered with version info", Sync(DingTalkVersionedRootAndWpsUpdateTests)));
        Tests.Add(("QQ executable versions distinguish classic and NTQQ rule families", Sync(QqVersionFamilyTests)));
        Tests.Add(("Catalog discovers browser, component, RDP, log and graphics caches without QAX", Sync(ExpandedBrowserAndGraphicsCatalogTests)));
        Tests.Add(("Feishu and Tencent Meeting rules clean verified caches and preserve user data", Sync(FeishuAndTencentMeetingRuleTests)));
        Tests.Add(("WeCom rules clean verified caches and preserve user data", Sync(WeComRuleTests)));
        Tests.Add(("Additional common apps clean caches and preserve user data", Sync(AdditionalCommonAppsRuleTests)));
        Tests.Add(("Registry junk and usage trace checks are safe and selective", Sync(RegistryJunkAndUsageTraceTests)));
        Tests.Add(("Residual empty folders and services are scanned and cleaned safely", Sync(ResidualEmptyFolderAndServiceTests)));
        Tests.Add(("Advanced tools find large files, duplicates and dead residual items read-only", Sync(AdvancedToolsTests)));
        Tests.Add(("Residual cleanup disposes only selected registry, task, shortcut and leftover items", Sync(ResidualDisposeTests)));
        Tests.Add(("Updater checks GitHub/Gitee releases and verifies downloads", UpdateServiceTests));
        Tests.Add(("Residual elevation classification marks administrator-only actions", Sync(ResidualElevationTests)));
        Tests.Add(("Residual path boundary rejects junction ancestors and case variants", Sync(ResidualPathBoundaryTests)));
        Tests.Add(("Clean only deletes files from the scanned confirmation snapshot", CleanSnapshotTests));
    }

    private static void ByteSizeFormatterTests()
    {
        AssertEqual("0 B", ByteSizeFormatter.Format(0));
        AssertEqual("0 B", ByteSizeFormatter.Format(-10));
        AssertEqual("1,023 B", ByteSizeFormatter.Format(1023));
        AssertEqual("1 KB", ByteSizeFormatter.Format(1024));
        AssertEqual("1.5 KB", ByteSizeFormatter.Format(1536));
        AssertEqual("1 MB", ByteSizeFormatter.Format(1024L * 1024));
        AssertEqual("150 MB", ByteSizeFormatter.Format(150L * 1024 * 1024));
        AssertEqual("1.27 GB", ByteSizeFormatter.Format((long)(1.27 * 1024 * 1024 * 1024)));
        AssertEqual("1,284", ByteSizeFormatter.FormatCount(1284));
    }

    private static void PathSafetyTests()
    {
        var env = CleanerEnvironment.FromMachine();
        AssertTrue(!PathSafety.IsSafeCleanupRoot(Path.GetPathRoot(env.LocalAppData)!, env), "Drive root must be rejected.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(env.UserProfile, env), "User profile must be rejected.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(env.LocalAppData, env), "LocalAppData must be rejected.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(Path.Combine(env.UserProfile, "AppData"), env), "Ancestor of protected roots must be rejected.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(env.SystemRoot, env), "Windows folder must be rejected.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(Path.Combine(env.SystemRoot, "System32", "config"), env), "System32 subtree must be rejected.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(Path.Combine(env.UserProfile, "Documents", "CleanerCache"), env), "User documents subtree must be rejected by default.");
        AssertTrue(PathSafety.IsSafeCleanupRoot(Path.Combine(env.LocalAppData, "Temp"), env), "User Temp should be accepted.");
        AssertTrue(PathSafety.IsSafeCleanupRoot(Path.Combine(env.LocalAppData, "Microsoft", "Windows", "INetCache"), env), "INetCache should be accepted.");
        AssertTrue(PathSafety.IsSafeCleanupRoot(Path.Combine(env.SystemRoot, "Temp"), env), "Windows Temp should be accepted.");
        AssertTrue(PathSafety.IsSubPath(Path.Combine(env.LocalAppData, "D3DSCache"), env.LocalAppData), "Sub path check failed.");
        AssertTrue(!PathSafety.IsSubPath(Path.Combine(env.LocalAppData, "D3DSCache2"), Path.Combine(env.LocalAppData, "D3DSCache")), "Sibling prefix must not count as a sub path.");
        AssertTrue(PathSafety.PathsEqual(Path.Combine(env.LocalAppData, "Temp") + "\\", Path.Combine(env.LocalAppData, "temp")), "Paths should compare case-insensitively and ignore trailing separators.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(Path.Combine(env.SystemRoot, "System32", "StarCleanerSandbox"), env, allowInsideUserFolders: true), "System32 must stay blocked even when app data roots are allowed.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "StarCleanerSandbox"), env, allowInsideUserFolders: true), "Program Files must stay blocked even when app data roots are allowed.");
        AssertTrue(PathSafety.IsSafeCleanupRoot(Path.Combine(env.UserProfile, "Documents", "WeChatData"), env, allowInsideUserFolders: true), "Explicit app data roots inside user folders should be allowed.");
        AssertTrue(!PathSafety.IsSafeCleanupRoot(@"\\server\share\folder", env, allowInsideUserFolders: true), "UNC paths must be rejected.");
        AssertTrue(!PathSafety.IsLocalDrivePath(@"\\server\share\file.exe"), "UNC paths must not be treated as local paths.");
        AssertTrue(PathSafety.IsLocalDrivePath(Path.Combine(env.LocalAppData, "Temp")), "Local drive paths should be accepted.");
    }

    private static void CatalogTests()
    {
        using var scope = new TestScope("catalog");
        var root = scope.Root;
        var env = FakeEnvironment(root);
        Directory.CreateDirectory(env.Temp);
        Directory.CreateDirectory(Path.Combine(env.SystemRoot, "Temp"));

        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "Default", "Cache", "Cache_Data", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "Default", "Code Cache", "js", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "Default", "GPUCache", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "Profile 1", "Cache", "Cache_Data", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "ShaderCache", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "System Profile", "Cache", "Cache_Data", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data", "Guest Profile", "Cache", "Cache_Data", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Google", "Chrome", "User Data", "Default", "GPUCache", "x"), 10);
        CreateFile(Path.Combine(env.LocalAppData, "Mozilla", "Firefox", "Profiles", "abc.default", "cache2", "x"), 10);

        var catalog = CleanCatalog.CreateDefault(env);
        AssertEqual(5, catalog.Categories.Count);
        AssertEqual(CleanCategoryKind.SystemTemp, catalog.Categories[0].Kind);
        AssertEqual(CleanCategoryKind.RecycleBin, catalog.Categories[4].Kind);
        AssertTrue(catalog.Categories[4].IsRecycleBin, "Last category should be the recycle bin.");

        var browserTargets = catalog.GetCategory(CleanCategoryKind.BrowserCache).Targets;
        AssertEqual(8, browserTargets.Count);
        AssertTrue(browserTargets.Any(target => target.Name.Contains("Microsoft Edge · Default")), "Edge Default cache missing.");
        AssertTrue(browserTargets.Any(target => target.Name.Contains("Microsoft Edge · Profile 1")), "Edge Profile 1 cache missing.");
        AssertTrue(browserTargets.Any(target => target.Name.Contains("Guest Profile")), "Edge guest cache missing.");
        AssertTrue(browserTargets.Any(target => target.Name.Contains("Google Chrome · Default")), "Chrome cache missing.");
        AssertTrue(browserTargets.Any(target => target.Name.Contains("Mozilla Firefox")), "Firefox cache missing.");
        AssertTrue(browserTargets.Any(target => target.Id == "browser-edge-shared-shadercache" && target.Path.EndsWith(Path.Combine("User Data", "ShaderCache"), StringComparison.OrdinalIgnoreCase)), "Shared Edge shader cache should be included explicitly.");
        AssertTrue(!browserTargets.Any(target => target.Name.Contains("System Profile")), "System profile must not be treated as a user cache.");

        var allTargets = catalog.Categories.SelectMany(category => category.Targets).ToList();
        AssertEqual(allTargets.Count, allTargets.Select(target => target.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "Targets must be unique.");
        AssertTrue(allTargets.All(target => PathSafety.IsSafeCleanupRoot(target.Path, env)), "Every catalog target must pass the safe-root check.");
        AssertTrue(catalog.GetCategory(CleanCategoryKind.SystemTemp).Targets.Any(target => target.Id == "user-temp" && target.SkipRecentFiles), "Temp target must protect recent files.");
        AssertTrue(catalog.GetCategory(CleanCategoryKind.SystemTemp).Targets.Any(target => target.Id == "windows-temp"), "Windows Temp target missing.");
        var userTempDisplay = catalog.GetCategory(CleanCategoryKind.SystemTemp).Targets.Single(target => target.Id == "user-temp").DisplayPath;
        AssertContains("%LOCALAPPDATA%", userTempDisplay);
    }

    private static void SandboxCatalogTests()
    {
        using var scope = new TestScope("sandbox-catalog");
        var root = scope.Root;
        var env = CleanerEnvironment.FromMachine();

        AssertThrows<ArgumentException>(() => CleanCatalog.CreateSandbox(Path.GetPathRoot(env.LocalAppData)!));
        AssertThrows<ArgumentException>(() => CleanCatalog.CreateSandbox(env.UserProfile));
        AssertThrows<ArgumentException>(() => CleanCatalog.CreateSandbox(Path.Combine(env.SystemRoot, "System32", "sandbox")));
        AssertThrows<ArgumentException>(() => CleanCatalog.CreateSandbox(""));

        // Existing non-empty folders without the StarCleaner sandbox marker are rejected
        // so --sandbox cannot accidentally point at an ordinary folder with temp/logs.
        var unrelated = Path.Combine(root, "unrelated-existing-folder");
        Directory.CreateDirectory(unrelated);
        File.WriteAllText(Path.Combine(unrelated, "keep.txt"), "not a sandbox");
        AssertThrows<ArgumentException>(() => CleanCatalog.CreateSandbox(unrelated));

        var junctionRoot = Path.Combine(root, "sandbox-junction");
        var junctionTarget = Path.Combine(root, "sandbox-junction-target");
        Directory.CreateDirectory(junctionTarget);
        CreateJunction(junctionRoot, junctionTarget);
        AssertThrows<ArgumentException>(() => CleanCatalog.CreateSandbox(junctionRoot));

        var emptyExisting = Path.Combine(root, "empty-existing-folder");
        Directory.CreateDirectory(emptyExisting);
        AssertEqual(5, CleanCatalog.CreateSandbox(emptyExisting).Categories.Count);

        var markedExisting = Path.Combine(root, "marked-existing-folder");
        Directory.CreateDirectory(markedExisting);
        File.WriteAllText(Path.Combine(markedExisting, "custom.txt"), "fixture");
        MarkSandbox(markedExisting);
        AssertEqual(5, CleanCatalog.CreateSandbox(markedExisting).Categories.Count);

        var sandbox = Path.Combine(root, "sandbox");
        var catalog = CleanCatalog.CreateSandbox(sandbox);
        AssertEqual(5, catalog.Categories.Count);
        var targets = catalog.Categories.SelectMany(category => category.Targets).ToList();
        AssertTrue(targets.Count >= 8, "Sandbox should expose sample targets.");
        AssertTrue(targets.All(target => PathSafety.IsSubPath(target.Path, sandbox)), "All sandbox targets must stay inside the sandbox root.");
        AssertTrue(targets.All(target => target.DisplayPath.StartsWith("%SANDBOX%", StringComparison.Ordinal)), "Sandbox paths should use the %SANDBOX% prefix.");
    }

    private static async Task EndToEndTests()
    {
        using var scope = new TestScope("e2e");
        var sandbox = Path.Combine(scope.Root, "sandbox");
        var now = DateTime.UtcNow;
        var old = now.AddHours(-2);
        var recent = now.AddMinutes(-1);

        var tempFile = WriteAgedFile(sandbox, Path.Combine("temp", "old.tmp"), 4096, old);
        WriteAgedFile(sandbox, Path.Combine("temp", "nested", "deep", "old2.log"), 3000, old);
        WriteAgedFile(sandbox, Path.Combine("temp", "readonly.tmp"), 2048, old, readOnly: true);
        WriteAgedFile(sandbox, Path.Combine("temp", "recent.tmp"), 1024, recent);
        var sentinel = WriteAgedFile(scope.Root, Path.Combine("outside", "sentinel.txt"), 5000, old);
        var junctionPath = Path.Combine(sandbox, "temp", "junction-to-outside");
        CreateJunction(junctionPath, Path.GetDirectoryName(sentinel)!);

        // Browser cache is cleaned regardless of file age, including fresh files.
        WriteAgedFile(sandbox, Path.Combine("browser", "edge", "Default", "Cache", "Cache_Data", "cache.bin"), 8192, recent);
        WriteAgedFile(sandbox, Path.Combine("app-cache", "D3DSCache", "shader.bin"), 3000, old);
        var lockedFile = WriteAgedFile(sandbox, Path.Combine("app-cache", "INetCache", "locked.bin"), 2048, old);
        WriteAgedFile(sandbox, Path.Combine("logs", "CrashDumps", "crash.dmp"), 1500, old);
        WriteAgedFile(sandbox, Path.Combine("logs", "CrashDumps", "fresh.dmp"), 700, recent);
        WriteAgedFile(sandbox, Path.Combine("recycle-bin", "folder", "a.bin"), 6000, old);
        WriteAgedFile(sandbox, Path.Combine("recycle-bin", "b.bin"), 1000, old);
        MarkSandbox(sandbox);

        var catalog = CleanCatalog.CreateSandbox(sandbox);
        var recycleBinFolder = Path.Combine(sandbox, "recycle-bin");
        var engine = new CleanerEngine(catalog, new FolderRecycleBinService(recycleBinFolder), () => now);

        var scanProgress = new List<ScanProgress>();
        var report = await engine.ScanAsync(new SynchronousProgress<ScanProgress>(scanProgress.Add));

        AssertEqual(5, report.Categories.Count);
        AssertEqual(9144L, Category(report, CleanCategoryKind.SystemTemp).Bytes);
        AssertEqual(3L, Category(report, CleanCategoryKind.SystemTemp).FileCount);
        AssertEqual(8192L, Category(report, CleanCategoryKind.BrowserCache).Bytes);
        AssertEqual(5048L, Category(report, CleanCategoryKind.AppCache).Bytes);
        AssertEqual(1500L, Category(report, CleanCategoryKind.ErrorReports).Bytes);
        AssertEqual(7000L, Category(report, CleanCategoryKind.RecycleBin).Bytes);
        AssertEqual(2L, Category(report, CleanCategoryKind.RecycleBin).FileCount);
        AssertEqual(30884L, report.TotalBytes);
        AssertEqual(9L, report.TotalItems);

        var tempLocations = Category(report, CleanCategoryKind.SystemTemp).Locations;
        AssertEqual(1, tempLocations.Count);
        AssertEqual(9144L, tempLocations.Single(location => location.Id == "sandbox-temp").Bytes);
        AssertTrue(tempLocations.Single(location => location.Id == "sandbox-temp").Exists, "Sandbox temp should exist.");
        AssertTrue(!tempLocations.Single(location => location.Id == "sandbox-temp").DisplayPath.Contains("junction", StringComparison.OrdinalIgnoreCase), "Unexpected location name.");
        AssertTrue(scanProgress.Count > 5, "Scan should report progress.");
        AssertEqual(100.0, scanProgress[scanProgress.Count - 1].Percent, 0.001);

        var expectedCounts = report.Categories.ToDictionary(category => category.Kind, category => category.FileCount);
        CleanResult result;
        using (var lockStream = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var cleanProgress = new List<CleanProgress>();
            result = await engine.CleanAsync(
                report.Categories.Select(category => category.Kind).ToList(),
                new SynchronousProgress<CleanProgress>(cleanProgress.Add),
                expectedCounts);

            AssertTrue(cleanProgress.Count > 0, "Clean should report progress.");
            AssertEqual(100.0, cleanProgress[cleanProgress.Count - 1].Percent, 0.001);
            AssertTrue(result.Duration >= TimeSpan.Zero, "Duration must be non-negative.");
        }

        AssertEqual(28836L, result.FreedBytes);
        AssertEqual(6L, result.DeletedFileCount);
        AssertEqual(1L, result.SkippedFileCount);
        AssertTrue(result.RecycleBinCleared, "Sandbox recycle bin should be cleared.");
        AssertEqual(7000L, result.RecycleBinFreedBytes);
        AssertEqual(2L, result.RecycleBinItemCount);
        AssertEqual(0, result.Errors.Count);

        AssertTrue(!File.Exists(tempFile), "Old temp file should be deleted.");
        AssertTrue(File.Exists(Path.Combine(sandbox, "temp", "recent.tmp")), "Recent temp file must be preserved.");
        AssertTrue(!File.Exists(Path.Combine(sandbox, "temp", "readonly.tmp")), "Read-only old temp file should be deleted.");
        AssertTrue(!Directory.Exists(Path.Combine(sandbox, "temp", "nested")), "Empty nested temp folders should be removed.");
        AssertTrue(Directory.Exists(Path.Combine(sandbox, "temp")), "Target root itself must be preserved.");
        AssertTrue(File.Exists(sentinel), "A junction must never lead deletion outside the target root.");
        AssertTrue(File.Exists(lockedFile), "Locked file must be preserved.");
        AssertTrue(!File.Exists(Path.Combine(sandbox, "browser", "edge", "Default", "Cache", "Cache_Data", "cache.bin")), "Browser cache should be deleted.");
        AssertTrue(Directory.Exists(Path.Combine(sandbox, "browser", "edge", "Default", "Cache", "Cache_Data")), "Browser cache root should be preserved.");
        AssertTrue(File.Exists(Path.Combine(sandbox, "logs", "CrashDumps", "fresh.dmp")), "Fresh crash dump must be preserved.");
        AssertTrue(!File.Exists(Path.Combine(sandbox, "logs", "CrashDumps", "crash.dmp")), "Old crash dump should be deleted.");
        AssertTrue(!File.Exists(Path.Combine(sandbox, "recycle-bin", "b.bin")), "Sandbox recycle bin should be emptied.");
        AssertTrue(Directory.Exists(recycleBinFolder), "Sandbox recycle bin folder root should stay.");
        AssertTrue(Directory.Exists(junctionPath), "The junction itself is not removed.");

        // The locked file should be discovered again and cleaned once the handle is closed.
        var secondReport = await engine.ScanAsync();
        AssertEqual(2048L, secondReport.TotalBytes);
        AssertEqual(1L, secondReport.TotalItems);
        AssertEqual(2048L, Category(secondReport, CleanCategoryKind.AppCache).Bytes);
        AssertEqual(0L, Category(secondReport, CleanCategoryKind.SystemTemp).Bytes);
        AssertEqual(0L, Category(secondReport, CleanCategoryKind.RecycleBin).Bytes);

        var secondResult = await engine.CleanAsync(
            secondReport.Categories.Select(category => category.Kind).ToList(),
            expectedFileCounts: secondReport.Categories.ToDictionary(category => category.Kind, category => category.FileCount));
        AssertEqual(2048L, secondResult.FreedBytes);
        AssertEqual(1L, secondResult.DeletedFileCount);
        AssertEqual(0L, secondResult.SkippedFileCount);
        AssertTrue(!File.Exists(lockedFile), "Previously locked file should now be deleted.");
        AssertTrue(File.Exists(sentinel), "External sentinel must still be intact after second clean.");
    }

    private static async Task RecycleBinFailureTests()
    {
        using var scope = new TestScope("recycle-failure");
        var sandbox = Path.Combine(scope.Root, "sandbox");
        var old = DateTime.UtcNow.AddHours(-1);
        var tempFile = WriteAgedFile(sandbox, Path.Combine("temp", "a.tmp"), 1234, old);
        MarkSandbox(sandbox);
        var engine = new CleanerEngine(
            CleanCatalog.CreateSandbox(sandbox),
            new FakeRecycleBinService(new RecycleBinInfo(true, 5000, 3), new RecycleBinEmptyResult(false, 0, 3, "0x80004005")));

        var report = await engine.ScanAsync();
        AssertEqual(1234L + 5000L, report.TotalBytes);
        var result = await engine.CleanAsync(
            new[] { CleanCategoryKind.SystemTemp, CleanCategoryKind.RecycleBin },
            expectedFileCounts: report.Categories.ToDictionary(category => category.Kind, category => category.FileCount));

        AssertTrue(!File.Exists(tempFile), "Other categories must still be cleaned when the recycle bin fails.");
        AssertEqual(1234L, result.FreedBytes);
        AssertEqual(1L, result.DeletedFileCount);
        AssertTrue(!result.RecycleBinCleared, "Recycle bin should be reported as not cleared.");
        AssertTrue(result.Errors.Count == 1 && result.Errors[0].Contains("回收站清空失败") && result.Errors[0].Contains("0x80004005"), "Recycle bin error should be surfaced.");
        AssertEqual(1234L, result.Categories.Single(category => category.Kind == CleanCategoryKind.SystemTemp).FreedBytes);
        AssertEqual(0L, result.Categories.Single(category => category.Kind == CleanCategoryKind.RecycleBin).FreedBytes);
    }

    private static void FolderRecycleBinTests()
    {
        using var scope = new TestScope("folder-recycle");
        var folder = Path.Combine(scope.Root, "recycle-bin");
        var service = new FolderRecycleBinService(folder);

        var empty = service.Query();
        AssertTrue(empty.Available && empty.Bytes == 0 && empty.ItemCount == 0, "Missing folder should behave as an empty recycle bin.");
        AssertTrue(service.Empty().Succeeded, "Emptying a missing folder should succeed.");

        WriteAgedFile(scope.Root, Path.Combine("recycle-bin", "one.bin"), 1111, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(scope.Root, Path.Combine("recycle-bin", "nested", "two.bin"), 2222, DateTime.UtcNow.AddHours(-1));
        var populated = service.Query();
        AssertTrue(populated.Available, "Populated sandbox recycle bin should be available.");
        AssertEqual(3333L, populated.Bytes);
        AssertEqual(2L, populated.ItemCount);

        var emptied = service.Empty();
        AssertTrue(emptied.Succeeded, "Sandbox recycle bin should empty successfully.");
        AssertEqual(3333L, emptied.FreedBytes);
        AssertEqual(2L, emptied.ItemCount);
        AssertTrue(Directory.Exists(folder), "Recycle bin folder root should remain.");
        AssertTrue(!Directory.Exists(Path.Combine(folder, "nested")), "Empty nested folder should be removed.");
        AssertEqual(0L, service.Query().Bytes);
    }

    private static async Task CancellationTests()
    {
        using var scope = new TestScope("cancel");
        var sandbox = Path.Combine(scope.Root, "sandbox");
        var engine = new CleanerEngine(CleanCatalog.CreateSandbox(sandbox), new FolderRecycleBinService(Path.Combine(sandbox, "recycle-bin")));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var scanCanceled = false;
        try
        {
            await engine.ScanAsync(cancellationToken: cts.Token);
        }
        catch (OperationCanceledException)
        {
            scanCanceled = true;
        }

        AssertTrue(scanCanceled, "A pre-canceled scan token should cancel the returned task.");

        var cleanCanceled = false;
        try
        {
            await engine.CleanAsync(new[] { CleanCategoryKind.SystemTemp }, cancellationToken: cts.Token);
        }
        catch (OperationCanceledException)
        {
            cleanCanceled = true;
        }

        AssertTrue(cleanCanceled, "A pre-canceled clean token should cancel the returned task.");
    }

    private static void HistoryStoreTests()
    {
        using var scope = new TestScope("history");
        var path = Path.Combine(scope.Root, "data", "history.json");
        var store = new HistoryStore(path);
        AssertEqual(0, store.Load().Count);

        var baseTime = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.FromHours(8));
        for (var index = 0; index < 32; index++)
        {
            store.Add(new HistoryEntry
            {
                Timestamp = baseTime.AddMinutes(index),
                FreedBytes = index * 1024L,
                DeletedFileCount = index,
                SkippedFileCount = index % 3,
                Categories = new List<string> { "系统临时文件", "", "浏览器缓存", "浏览器缓存" },
            });
        }

        var loaded = store.Load();
        AssertEqual(HistoryStore.MaxEntries, loaded.Count);
        AssertEqual(baseTime.AddMinutes(31), loaded[0].Timestamp);
        AssertEqual(baseTime.AddMinutes(2), loaded[loaded.Count - 1].Timestamp);
        AssertEqual(2, loaded[0].Categories.Count);
        AssertTrue(File.Exists(path), "History file should be written.");

        File.WriteAllText(path, "{ not valid json");
        AssertEqual(0, store.Load().Count);
        File.WriteAllText(path, new string(' ', 4 * 1024 * 1024 + 16));
        AssertEqual(0, store.Load().Count);
        store.Add(new HistoryEntry { Timestamp = baseTime.AddDays(1), FreedBytes = 99, Categories = new List<string> { "回收站" } });
        AssertEqual(1, store.Load().Count);
        AssertEqual(99L, store.Load()[0].FreedBytes);

        store.Clear();
        AssertEqual(0, store.Load().Count);
        AssertTrue(!File.Exists(path), "Clear should remove the history file.");
    }

    private static async Task RecentProtectionTests()
    {
        using var scope = new TestScope("recent");
        var sandbox = Path.Combine(scope.Root, "sandbox");
        var now = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
        var exactlyTenMinutesAgo = now.AddMinutes(-10);
        var elevenMinutesAgo = now.AddMinutes(-11);

        WriteAgedFile(sandbox, Path.Combine("temp", "older.tmp"), 100, elevenMinutesAgo);
        WriteAgedFile(sandbox, Path.Combine("temp", "boundary-created-now.tmp"), 200, elevenMinutesAgo, overrideCreationTimeUtc: now.AddMinutes(-5));
        WriteAgedFile(sandbox, Path.Combine("temp", "boundary-old.tmp"), 300, exactlyTenMinutesAgo, overrideCreationTimeUtc: exactlyTenMinutesAgo);
        WriteAgedFile(sandbox, Path.Combine("logs", "WER", "fresh.log"), 400, now.AddMinutes(-2));
        WriteAgedFile(sandbox, Path.Combine("logs", "WER", "old.log"), 500, now.AddMinutes(-30));
        MarkSandbox(sandbox);

        var engine = new CleanerEngine(
            CleanCatalog.CreateSandbox(sandbox),
            new FolderRecycleBinService(Path.Combine(sandbox, "recycle-bin")),
            () => now);
        var report = await engine.ScanAsync();

        AssertEqual(400L, Category(report, CleanCategoryKind.SystemTemp).Bytes); // older 100 + boundary-old 300
        AssertEqual(2L, Category(report, CleanCategoryKind.SystemTemp).FileCount);
        AssertEqual(500L, Category(report, CleanCategoryKind.ErrorReports).Bytes); // only old.log
        AssertEqual(1L, Category(report, CleanCategoryKind.ErrorReports).FileCount);

        var result = await engine.CleanAsync(new[] { CleanCategoryKind.SystemTemp, CleanCategoryKind.ErrorReports });
        AssertEqual(900L, result.FreedBytes);
        AssertTrue(File.Exists(Path.Combine(sandbox, "temp", "boundary-created-now.tmp")), "Recently created file must be preserved.");
        AssertTrue(!File.Exists(Path.Combine(sandbox, "temp", "boundary-old.tmp")), "File at the exact grace boundary should be eligible.");
        AssertTrue(File.Exists(Path.Combine(sandbox, "logs", "WER", "fresh.log")), "Fresh log must be preserved.");
        AssertTrue(!File.Exists(Path.Combine(sandbox, "logs", "WER", "old.log")), "Old log should be deleted.");
    }

    private static async Task AncestorJunctionTests()
    {
        using var scope = new TestScope("ancestor-junction");
        var old = DateTime.UtcNow.AddHours(-2);
        var sentinel = WriteAgedFile(scope.Root, Path.Combine("outside", "child", "sentinel.bin"), 4096, old);
        var linkedParent = Path.Combine(scope.Root, "linked-parent");
        CreateJunction(linkedParent, Path.GetDirectoryName(Path.GetDirectoryName(sentinel))!);

        var target = new CleanTarget(
            "linked-target",
            "联接下的缓存",
            Path.Combine(linkedParent, "child"),
            "linked-parent\\child",
            skipRecentFiles: false);
        var category = new CleanCategory(
            CleanCategoryKind.SystemTemp,
            "测试分类",
            "测试",
            "测试",
            new[] { target });
        var catalog = new CleanCatalog(new[] { category }, CleanerEnvironment.FromMachine());
        var engine = new CleanerEngine(
            catalog,
            new FakeRecycleBinService(new RecycleBinInfo(true, 0, 0), new RecycleBinEmptyResult(true, 0, 0)));

        var report = await engine.ScanAsync();
        AssertEqual(0L, report.TotalBytes);
        AssertEqual(0L, report.TotalItems);

        var result = await engine.CleanAsync(new[] { CleanCategoryKind.SystemTemp });
        AssertEqual(0L, result.FreedBytes);
        AssertEqual(0L, result.DeletedFileCount);
        AssertTrue(File.Exists(sentinel), "A file reached through an ancestor junction must never be deleted.");
    }

    private static (AppCleanupContext Context, Dictionary<string, string> Registry) CreateAppTestContext(
        string root,
        Dictionary<string, string>? fileVersions = null)
    {
        var user = Path.Combine(root, "user");
        var documents = Path.Combine(user, "Documents");
        var local = Path.Combine(root, "local");
        var roaming = Path.Combine(root, "roaming");
        var programFiles = Path.Combine(root, "pf");
        var programFilesX86 = Path.Combine(root, "pf86");
        foreach (var directory in new[] { user, documents, local, roaming, programFiles, programFilesX86 })
        {
            Directory.CreateDirectory(directory);
        }

        var registry = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var context = new AppCleanupContext(
            user,
            documents,
            local,
            roaming,
            programFiles,
            programFilesX86,
            key => registry.TryGetValue(key, out var value) ? value : null,
            fileVersion: path => fileVersions is not null && fileVersions.TryGetValue(path, out var version) ? version : null);
        return (context, registry);
    }

    private static async Task WeChatRuleTests()
    {
        using var scope = new TestScope("app-wechat");
        var root = scope.Root;
        var old = DateTime.UtcNow.AddHours(-2);
        var (context, registry) = CreateAppTestContext(root);

        // Install detection through registry
        var installDir = Path.Combine(root, "pf86", "Tencent", "WeChat");
        CreateFile(Path.Combine(installDir, "WeChat.exe"), 10);
        registry[@"HKCU\Software\Tencent\WeChat\InstallPath"] = installDir;

        // WeChat 3.x: cleanable caches/logs
        var v3Root = Path.Combine("user", "Documents", "WeChat Files", "wxid_old");
        var v3Allowed = new[]
        {
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Cache", "c.dat"), 100, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Thumb", "t.dat"), 110, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Web", "w.dat"), 120, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "VideoCache", "v.dat"), 130, old),
            WriteAgedFile(root, Path.Combine(v3Root, "Cache", "root.dat"), 140, old),
            WriteAgedFile(root, Path.Combine(v3Root, "Logs", "l.txt"), 150, old),
            WriteAgedFile(root, Path.Combine(v3Root, "WebView", "wv.dat"), 160, old),
        };
        var v3Protected = new[]
        {
            WriteAgedFile(root, Path.Combine(v3Root, "Msg", "MSG.db"), 5000, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Image", "photo.jpg"), 5000, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "File", "report.pdf"), 5000, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Temp", "maybe-user.tmp"), 1000, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Fav", "fav.dat"), 1000, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "CustomEmotion", "emoji.gif"), 1000, old),
            WriteAgedFile(root, Path.Combine(v3Root, "FileStorage", "Video", "clip.mp4"), 5000, old),
        };

        // WeChat 4.x: cleanable caches + protected RWTemp / favorites / databases / files
        var v4Root = Path.Combine("user", "Documents", "xwechat_files", "wxid_new");
        var v4Allowed = new[]
        {
            WriteAgedFile(root, Path.Combine(v4Root, "cache", "c.dat"), 200, old),
            WriteAgedFile(root, Path.Combine(v4Root, "apm_record", "r.log"), 210, old),
            WriteAgedFile(root, Path.Combine(v4Root, "business", "xweb", "w.dat"), 220, old),
            WriteAgedFile(root, Path.Combine(v4Root, "business", "xeditor", "e.dat"), 230, old),
            WriteAgedFile(root, Path.Combine(v4Root, "business", "InputTemp", "i.tmp"), 240, old),
        };
        var v4Protected = new[]
        {
            WriteAgedFile(root, Path.Combine(v4Root, "db_storage", "message.db"), 9000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "msg", "file", "received.pdf"), 9000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "msg", "video", "clip.mp4"), 9000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "temp", "RWTemp", "2026-12", "chat-copy.jpg"), 9000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "temp", "other.tmp"), 1000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "business", "favorite", "fav.dat"), 1000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "business", "emoticon", "emo.dat"), 1000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "business", "migrate", "move.dat"), 1000, old),
            WriteAgedFile(root, Path.Combine(v4Root, "resource", "res.dat"), 1000, old),
        };

        var profile = AppCleanupRules.Detect(CommonAppKind.WeChat, context);
        AssertEqual(installDir, profile.InstallDirectory);
        AssertTrue(profile.VariantKeys.Contains("AppVariant_WeChat3") && profile.VariantKeys.Contains("AppVariant_WeChat4"), "Both WeChat rule families should be detected.");
        AssertEqual(12, profile.Targets.Count);
        var forbidden = new[] { "\\Msg\\", "\\Image\\", "\\File\\", "\\FileStorage\\Temp\\", "\\Fav\\", "\\CustomEmotion\\", "\\Video\\", "\\db_storage\\", "\\temp\\", "\\favorite\\", "\\emoticon\\", "\\migrate\\", "\\resource\\" };
        var documentsPrefix = context.DocumentsDirectory + Path.DirectorySeparatorChar;
        foreach (var target in profile.Targets)
        {
            // Check only the part below Documents so the test runner's own %TEMP%
            // folder does not look like a "temp" data directory.
            var pathToCheck = target.Target.Path.StartsWith(documentsPrefix, StringComparison.OrdinalIgnoreCase)
                ? target.Target.Path.Substring(documentsPrefix.Length)
                : target.Target.Path;
            AssertTrue(!forbidden.Any(segment => pathToCheck.Contains(segment, StringComparison.OrdinalIgnoreCase)), $"WeChat user data must never be a target: {target.Target.Path}");
        }

        // Preview and clean through the shared engine
        const long expectedBytes = 100 + 110 + 120 + 130 + 140 + 150 + 160 + 200 + 210 + 220 + 230 + 240;
        var engine = AppCleanupEngineFactory.CreateEngine(profile.Targets);
        var report = await engine.ScanAsync();
        AssertEqual(expectedBytes, report.TotalBytes);
        AssertEqual(12L, report.TotalItems);
        var result = await engine.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: report.Categories.ToDictionary(category => category.Kind, category => category.FileCount));
        AssertEqual(expectedBytes, result.FreedBytes);
        AssertEqual(12L, result.DeletedFileCount);
        AssertEqual(0L, result.SkippedFileCount);
        AssertTrue(v3Allowed.Concat(v4Allowed).All(path => !File.Exists(path)), "All verified WeChat cache files should be deleted.");
        AssertTrue(v3Protected.Concat(v4Protected).All(File.Exists), "All WeChat user-data, chat-copy, favorite and database files must be preserved.");
    }

    private static async Task QqRuleTests()
    {
        using var scope = new TestScope("app-qq");
        var root = scope.Root;
        var old = DateTime.UtcNow.AddHours(-2);
        var (context, registry) = CreateAppTestContext(root);
        var installDir = Path.Combine(root, "pf", "Tencent", "QQNT");
        CreateFile(Path.Combine(installDir, "QQ.exe"), 10);
        registry[@"HKCU\Software\Tencent\QQNT\Install"] = Path.Combine(installDir, "QQ.exe");

        // Classic QQ account with an embedded NTQQ data tree
        var classic = Path.Combine("user", "Documents", "Tencent Files", "123456789");
        var allowed = new List<string>
        {
            WriteAgedFile(root, Path.Combine(classic, "Cache", "c.dat"), 100, old),
            WriteAgedFile(root, Path.Combine(classic, "Temp", "t.tmp"), 110, old),
            WriteAgedFile(root, Path.Combine(classic, "Thumb", "th.dat"), 120, old),
            WriteAgedFile(root, Path.Combine(classic, "Logs", "l.log"), 130, old),
            WriteAgedFile(root, Path.Combine(classic, "nt_qq", "nt_temp", "nt.tmp"), 140, old),
            WriteAgedFile(root, Path.Combine(classic, "nt_qq", "nt_data", "Emoji", "e.dat"), 150, old),
        };

        // NTQQ root under LocalAppData, including global and account folders
        var ntRoot = Path.Combine("local", "Tencent", "QQ", "nt_qq");
        allowed.AddRange(new[]
        {
            WriteAgedFile(root, Path.Combine(ntRoot, "global", "nt_data", "Emoji", "e.dat"), 200, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "global", "nt_data", "Log", "l.log"), 210, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "global", "nt_temp", "t.tmp"), 220, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_data", "Skin", "s.dat"), 230, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_data", "onlineStatus", "o.dat"), 240, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_data", "Log", "a.log"), 250, old),
        });

        // Global cache folders
        allowed.AddRange(new[]
        {
            WriteAgedFile(root, Path.Combine("local", "Tencent", "QQ", "Cache", "g.dat"), 300, old),
            WriteAgedFile(root, Path.Combine("local", "Tencent", "QQ", "Temp", "gt.tmp"), 310, old),
            WriteAgedFile(root, Path.Combine("local", "Tencent", "QQ", "WebCache", "gw.dat"), 320, old),
            WriteAgedFile(root, Path.Combine("roaming", "Tencent", "QQ", "Logs", "rl.log"), 330, old),
        });

        // User data and intentionally excluded NTQQ folders
        var protectedFiles = new[]
        {
            WriteAgedFile(root, Path.Combine(classic, "Msg", "msg.db"), 5000, old),
            WriteAgedFile(root, Path.Combine(classic, "FileRecv", "got.pdf"), 5000, old),
            WriteAgedFile(root, Path.Combine(classic, "Image", "photo.jpg"), 5000, old),
            WriteAgedFile(root, Path.Combine(classic, "nt_qq", "nt_data", "Pic", "p.jpg"), 5000, old),
            WriteAgedFile(root, Path.Combine(classic, "nt_qq", "nt_msg", "chat.db"), 5000, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "global", "nt_data", "Pic", "p.jpg"), 5000, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "global", "nt_db", "q.db"), 5000, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_data", "mmkv", "m.dat"), 1000, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_data", "Login", "login.dat"), 1000, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_data", "File", "f.pdf"), 5000, old),
            WriteAgedFile(root, Path.Combine(ntRoot, "987654321", "nt_msg", "chat.db"), 5000, old),
        };

        var profile = AppCleanupRules.Detect(CommonAppKind.QQ, context);
        AssertEqual(installDir, profile.InstallDirectory);
        AssertTrue(profile.VariantKeys.Contains("AppVariant_QqClassic") && profile.VariantKeys.Contains("AppVariant_QqNt"), "Both QQ rule families should be detected.");
        var forbidden = new[] { "\\Msg\\", "\\Msg2\\", "\\FileRecv\\", "\\Image\\", "\\nt_msg\\", "\\nt_db\\", "\\nt_data\\Pic\\", "\\nt_data\\File\\", "\\nt_data\\mmkv\\", "\\nt_data\\Login\\" };
        foreach (var target in profile.Targets)
        {
            AssertTrue(!forbidden.Any(segment => target.Target.Path.Contains(segment, StringComparison.OrdinalIgnoreCase)), $"QQ user data must never be a target: {target.Target.Path}");
        }

        var expectedBytes = allowed.Count * 0L; // calculated below from exact fixture sizes
        expectedBytes = 100 + 110 + 120 + 130 + 140 + 150 + 200 + 210 + 220 + 230 + 240 + 250 + 300 + 310 + 320 + 330;
        var engine = AppCleanupEngineFactory.CreateEngine(profile.Targets);
        var report = await engine.ScanAsync();
        AssertEqual(expectedBytes, report.TotalBytes);
        AssertEqual((long)allowed.Count, report.TotalItems);
        var result = await engine.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: report.Categories.ToDictionary(category => category.Kind, category => category.FileCount));
        AssertEqual(expectedBytes, result.FreedBytes);
        AssertEqual((long)allowed.Count, result.DeletedFileCount);
        AssertEqual(0L, result.SkippedFileCount);
        AssertTrue(allowed.All(path => !File.Exists(path)), "All verified QQ cache/log/temp files should be deleted.");
        AssertTrue(protectedFiles.All(File.Exists), "QQ chat databases, images, received files, mmkv, login and NTQQ media must be preserved.");
    }

    private static void OtherAppsRuleTests()
    {
        using var scope = new TestScope("app-others");
        var root = scope.Root;
        var (context, _) = CreateAppTestContext(root);

        // QQ Music
        var qqMusicLocal = Path.Combine("local", "Tencent", "QQMusic");
        WriteAgedFile(root, Path.Combine(qqMusicLocal, "Cache", "c.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(qqMusicLocal, "Logs", "l.log"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(qqMusicLocal, "Config", "config.ini"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(qqMusicLocal, "Download", "song.mp3"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine("roaming", "Tencent", "QQMusic", "Code Cache", "c.bin"), 100, DateTime.UtcNow.AddHours(-1));
        var qqMusic = AppCleanupRules.Detect(CommonAppKind.QQMusic, context);
        AssertTrue(HasTargetEnding(qqMusic, Path.Combine("Tencent", "QQMusic", "Cache")), "QQ Music Cache target missing.");
        AssertTrue(HasTargetEnding(qqMusic, Path.Combine("Tencent", "QQMusic", "Logs")), "QQ Music Logs target missing.");
        AssertTrue(HasTargetEnding(qqMusic, Path.Combine("Tencent", "QQMusic", "Code Cache")), "QQ Music Code Cache target missing.");
        AssertNoTargetContains(qqMusic, "\\Config\\", "\\Download\\");

        // NetEase Cloud Music
        var cloud = Path.Combine("local", "NetEase", "CloudMusic");
        WriteAgedFile(root, Path.Combine(cloud, "Cache", "Cache", "a.uc"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(cloud, "Logs", "l.log"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(cloud, "config", "c.ini"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(cloud, "webdata", "w.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(cloud, "localdata", "ld.dat"), 100, DateTime.UtcNow.AddHours(-1));
        var netEase = AppCleanupRules.Detect(CommonAppKind.NetEaseCloudMusic, context);
        AssertTrue(HasTargetEnding(netEase, Path.Combine("NetEase", "CloudMusic", "Cache")), "NetEase Cache target missing.");
        AssertTrue(HasTargetEnding(netEase, Path.Combine("NetEase", "CloudMusic", "Logs")), "NetEase Logs target missing.");
        AssertNoTargetContains(netEase, "\\config\\", "\\webdata\\", "\\localdata\\");

        // DingTalk
        WriteAgedFile(root, Path.Combine("roaming", "DingTalk", "Cache", "c.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine("roaming", "DingTalk", "media_cache", "m.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine("roaming", "DingTalk", "databases", "db.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine("local", "DingTalk", "Default", "Cache", "c.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine("local", "DingTalk", "Default", "Local Storage", "leveldb", "ls.dat"), 100, DateTime.UtcNow.AddHours(-1));
        var dingTalk = AppCleanupRules.Detect(CommonAppKind.DingTalk, context);
        AssertTrue(HasTargetEnding(dingTalk, Path.Combine("DingTalk", "Cache")), "DingTalk Roaming Cache target missing.");
        AssertTrue(HasTargetEnding(dingTalk, Path.Combine("DingTalk", "Default", "Cache")), "DingTalk Local Cache target missing.");
        AssertNoTargetContains(dingTalk, "\\media_cache", "\\databases", "\\Local Storage");

        // WPS Office
        var kingsoft = Path.Combine("roaming", "Kingsoft");
        WriteAgedFile(root, Path.Combine(kingsoft, "office6", "cache", "c.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(kingsoft, "office6", "log", "w.log"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(kingsoft, "office6", "backup", "backup.doc"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(kingsoft, "office6", "config", "config.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(kingsoft, "pdf", "cache", "p.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine("local", "Kingsoft", "wpsoffice", "cache", "w.dat"), 100, DateTime.UtcNow.AddHours(-1));
        var wps = AppCleanupRules.Detect(CommonAppKind.WpsOffice, context);
        AssertTrue(HasTargetEnding(wps, Path.Combine("Kingsoft", "office6", "cache")), "WPS office6 cache target missing.");
        AssertTrue(HasTargetEnding(wps, Path.Combine("Kingsoft", "office6", "log")), "WPS office6 log target missing.");
        AssertTrue(HasTargetEnding(wps, Path.Combine("Kingsoft", "pdf", "cache")), "WPS PDF cache target missing.");
        AssertTrue(HasTargetEnding(wps, Path.Combine("Kingsoft", "wpsoffice", "cache")), "WPS wpsoffice cache target missing.");
        AssertNoTargetContains(wps, "\\backup\\", "\\config\\");

        // Microsoft Teams classic + new (MSIX EBWebView)
        var teamsClassic = Path.Combine("roaming", "Microsoft", "Teams");
        WriteAgedFile(root, Path.Combine(teamsClassic, "Cache", "c.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(teamsClassic, "GPUCache", "g.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(teamsClassic, "Code Cache", "cc.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(teamsClassic, "Service Worker", "CacheStorage", "sw.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(teamsClassic, "databases", "db.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(teamsClassic, "blob_storage", "b.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(teamsClassic, "logs.txt"), 100, DateTime.UtcNow.AddHours(-1));
        var newTeams = Path.Combine("local", "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache", "Microsoft", "MSTeams");
        WriteAgedFile(root, Path.Combine(newTeams, "EBWebView", "Default", "Cache", "Cache_Data", "c.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(newTeams, "EBWebView", "Default", "GPUCache", "g.dat"), 100, DateTime.UtcNow.AddHours(-1));
        WriteAgedFile(root, Path.Combine(newTeams, "EBWebView", "Default", "Local Storage", "leveldb", "ls.dat"), 100, DateTime.UtcNow.AddHours(-1));
        var teams = AppCleanupRules.Detect(CommonAppKind.MicrosoftTeams, context);
        AssertTrue(teams.VariantKeys.Contains("AppVariant_TeamsClassic") && teams.VariantKeys.Contains("AppVariant_TeamsNew"), "Both Teams variants should be detected.");
        AssertTrue(HasTargetEnding(teams, Path.Combine("Teams", "Cache")), "Teams Cache target missing.");
        AssertTrue(HasTargetEnding(teams, Path.Combine("Teams", "GPUCache")), "Teams GPUCache target missing.");
        AssertTrue(HasTargetEnding(teams, Path.Combine("Teams", "Code Cache")), "Teams Code Cache target missing.");
        AssertTrue(HasTargetEnding(teams, Path.Combine("Teams", "Service Worker", "CacheStorage")), "Teams Service Worker cache target missing.");
        AssertTrue(HasTargetEnding(teams, Path.Combine("MSTeams", "EBWebView", "Default", "Cache")), "New Teams web cache target missing.");
        AssertTrue(HasTargetEnding(teams, Path.Combine("MSTeams", "EBWebView", "Default", "GPUCache")), "New Teams GPU cache target missing.");
        AssertNoTargetContains(teams, "\\databases", "\\blob_storage", "\\Local Storage");
        var logsTarget = teams.Targets.Single(target =>
            target.Target.Path.EndsWith(Path.Combine("Microsoft", "Teams"), StringComparison.OrdinalIgnoreCase) &&
            target.Target.HasFilePatterns);
        AssertTrue(!logsTarget.Target.Recursive && logsTarget.Target.IncludeFilePatterns.Contains("logs.txt"), "Teams logs must use a non-recursive file allowlist.");
    }

    private static void AppCustomRootAndSettingsTests()
    {
        using var scope = new TestScope("app-custom-root");
        var root = scope.Root;
        var old = DateTime.UtcNow.AddHours(-2);
        var (context, _) = CreateAppTestContext(root);

        // Default WeChat 3 data exists; custom WeChat 4 root must fully override the default root.
        WriteAgedFile(root, Path.Combine("user", "Documents", "WeChat Files", "wxid_default", "FileStorage", "Cache", "default.dat"), 100, old);
        var customBase = Path.Combine(root, "custom", "WeChatData");
        WriteAgedFile(root, Path.Combine("custom", "WeChatData", "xwechat_files", "wxid_custom", "db_storage", "chat.db"), 100, old);
        var customCache = WriteAgedFile(root, Path.Combine("custom", "WeChatData", "xwechat_files", "wxid_custom", "cache", "custom.dat"), 100, old);

        AssertTrue(AppCleanupRules.ValidateCustomDataRoot(CommonAppKind.WeChat, customBase, context, out var customProfile), "A folder containing xwechat_files/account/cache should validate as a custom root.");
        AssertTrue(customProfile.UsingCustomDataRoot && customProfile.MatchedCustomRoot, "Custom root flags should be set.");
        AssertTrue(customProfile.Targets.Any(target => PathSafety.PathsEqual(target.Target.Path, Path.GetDirectoryName(customCache)!)), "Custom cache should be a target.");
        AssertTrue(customProfile.Targets.All(target => !target.Target.Path.Contains("wxid_default", StringComparison.OrdinalIgnoreCase)), "Custom root must override automatic roots.");

        var accountRoot = Path.Combine(customBase, "xwechat_files", "wxid_custom");
        AssertTrue(AppCleanupRules.ValidateCustomDataRoot(CommonAppKind.WeChat, accountRoot, context, out _), "Selecting the account folder directly should also validate.");

        var random = Path.Combine(root, "custom", "RandomFolder");
        Directory.CreateDirectory(random);
        AssertTrue(!AppCleanupRules.ValidateCustomDataRoot(CommonAppKind.WeChat, random, context, out var invalidProfile), "An unrelated folder must be rejected.");
        AssertEqual(0, invalidProfile.Targets.Count);
        AssertTrue(!AppCleanupRules.ValidateCustomDataRoot(CommonAppKind.WeChat, Path.Combine(root, "does-not-exist"), context, out _), "A missing folder must be rejected.");
        var filteredRoots = AppCleanupRules.FilterValidCustomDataRoots(
            context,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["wechat"] = customBase,
                ["qq"] = random,
                ["unknown-app"] = customBase,
            });
        AssertTrue(filteredRoots.ContainsKey("wechat") && PathSafety.PathsEqual(filteredRoots["wechat"], customBase),
            "A valid persisted custom root should pass re-validation.");
        AssertTrue(!filteredRoots.ContainsKey("qq"), "A tampered/unrelated persisted root must be rejected on load.");
        AssertTrue(!filteredRoots.ContainsKey("unknown-app"), "An unknown app id must not be accepted from settings.");

        var customKingsoft = Path.Combine(root, "custom", "Kingsoft");
        WriteAgedFile(root, Path.Combine("custom", "Kingsoft", "office6", "cache", "c.dat"), 100, old);
        AssertTrue(AppCleanupRules.ValidateCustomDataRoot(CommonAppKind.WpsOffice, customKingsoft, context, out var wpsProfile), "WPS custom Kingsoft root should validate.");
        AssertTrue(!AppCleanupRules.ValidateCustomDataRoot(CommonAppKind.WpsOffice, random, context, out _), "Random WPS root must be rejected.");

        // Engine factory must refuse any target under protected system locations even
        // if it was constructed outside the normal detection flow.
        var unsafeTarget = new AppCleanupTarget(
            CommonAppKind.WeChat,
            "wechat",
            "AppVariant_WeChat4",
            "AppCat_Cache",
            new CleanTarget(
                "unsafe-target",
                "Unsafe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "StarCleanerUnsafeTarget"),
                "%ProgramFiles%\\StarCleanerUnsafeTarget"));
        AssertThrows<ArgumentException>(() => AppCleanupEngineFactory.CreateEngine(new[] { unsafeTarget }));

        // SettingsStore persists app directories and language together
        var settingsPath = Path.Combine(root, "data", "settings.json");
        var store = new SettingsStore(settingsPath);
        store.SaveLanguage(AppLanguage.English);
        store.SetAppDataDirectory("wechat", customBase);
        AssertEqual(AppLanguage.English, store.LoadLanguage());
        var directories = store.LoadAppDataDirectories();
        AssertTrue(directories.TryGetValue("wechat", out var stored) && PathSafety.PathsEqual(stored, customBase), "Custom data directory should persist.");
        store.SaveLanguage(AppLanguage.Chinese);
        AssertTrue(store.LoadAppDataDirectories().ContainsKey("wechat"), "Saving language must not erase custom app directories.");
        store.SetAppDataDirectory("wechat", null);
        AssertTrue(!store.LoadAppDataDirectories().ContainsKey("wechat"), "Null override should clear the stored directory.");
        AssertEqual(AppLanguage.Chinese, store.LoadLanguage());
        File.WriteAllText(settingsPath, "{ invalid");
        AssertEqual(0, store.LoadAppDataDirectories().Count);
    }

    private static void AppProcessDetectorTests()
    {
        var running = new[] { "explorer", "WeChat", "CLOUDMUSIC", "wps", "MS-TEAMS", "Feishu", "wemeetapp" };
        AssertTrue(CommonAppProcessDetector.IsRunning(CommonAppKind.WeChat, running), "WeChat process should match.");
        AssertTrue(CommonAppProcessDetector.IsRunning(CommonAppKind.NetEaseCloudMusic, running), "NetEase process match should be case-insensitive.");
        AssertTrue(CommonAppProcessDetector.IsRunning(CommonAppKind.WpsOffice, running), "WPS process should match.");
        AssertTrue(CommonAppProcessDetector.IsRunning(CommonAppKind.MicrosoftTeams, running), "Teams process match should be case-insensitive.");
        AssertTrue(!CommonAppProcessDetector.IsRunning(CommonAppKind.QQ, running), "QQ should not match when not running.");
        AssertTrue(!CommonAppProcessDetector.IsRunning(CommonAppKind.QQMusic, running), "QQ Music should not match other processes.");
        AssertTrue(CommonAppProcessDetector.GetProcessNames(CommonAppKind.DingTalk).Contains("DingTalk"), "DingTalk process name missing.");
        AssertTrue(CommonAppProcessDetector.IsRunning(CommonAppKind.Feishu, running), "Feishu process should match.");
        AssertTrue(CommonAppProcessDetector.IsRunning(CommonAppKind.WeMeet, running), "Tencent Meeting process should match.");
    }

    private static async Task Wechat4ProfileRootAnd3xVersionTests()
    {
        using var scope = new TestScope("wechat-version-paths");
        var old = DateTime.UtcNow.AddHours(-2);

        // Weixin 4.x: data root at %USERPROFILE%\xwechat_files + roaming app folders.
        var root4 = Path.Combine(scope.Root, "wechat4");
        var versions4 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (context4, registry4) = CreateAppTestContext(root4, versions4);
        var install4 = Path.Combine(root4, "pf86", "Tencent", "Weixin");
        var exe4 = Path.Combine(install4, "Weixin.exe");
        CreateFile(exe4, 10);
        versions4[exe4] = "4.2.1.11";
        registry4[@"HKCU\Software\Tencent\Weixin\InstallPath"] = install4;

        var account4 = Path.Combine("user", "xwechat_files", "wxid_me");
        var cache4 = WriteAgedFile(root4, Path.Combine(account4, "cache", "c.dat"), 1000, old);
        var xweb4 = WriteAgedFile(root4, Path.Combine(account4, "business", "xweb", "w.dat"), 100, old);
        WriteAgedFile(root4, Path.Combine(account4, "db_storage", "message.db"), 100, old);
        var protectedRw = WriteAgedFile(root4, Path.Combine(account4, "temp", "RWTemp", "chat.jpg"), 1000, old);
        var protectedFav = WriteAgedFile(root4, Path.Combine(account4, "business", "favorite", "fav.dat"), 100, old);
        var globalLog4 = WriteAgedFile(root4, Path.Combine("roaming", "Tencent", "xwechat", "log", "mm.xlog"), 200, old);
        var globalCrash4 = WriteAgedFile(root4, Path.Combine("roaming", "Tencent", "xwechat", "crashinfo", "c.dmp"), 50, old);
        var globalUpdate4 = WriteAgedFile(root4, Path.Combine("roaming", "Tencent", "xwechat", "update", "download", "pkg.zip"), 60, old);
        var protectedLogin4 = WriteAgedFile(root4, Path.Combine("roaming", "Tencent", "xwechat", "login", "account.dat"), 100, old);
        var legacyV3Log = WriteAgedFile(root4, Path.Combine("roaming", "Tencent", "WeChat", "log", "old.log"), 70, old);

        var profile4 = AppCleanupRules.Detect(CommonAppKind.WeChat, context4);
        AssertEqual(install4, profile4.InstallDirectory);
        AssertEqual("4.2.1.11", profile4.InstalledVersion);
        AssertTrue(profile4.VariantKeys.Contains("AppVariant_WeChat4"), "WeChat 4.x version should be recognized.");
        AssertTrue(!profile4.VariantKeys.Contains("AppVariant_WeChat3"), "3.x app-global paths must not be added when only 4.x is detected.");
        AssertTrue(profile4.DataRoots.Any(root => PathSafety.PathsEqual(root, Path.Combine(root4, "user", "xwechat_files"))), "Profile-root xwechat_files must be discovered.");
        AssertTrue(HasTargetEnding(profile4, Path.Combine("xwechat_files", "wxid_me", "cache")), "WeChat 4.x profile-root account cache missing.");
        AssertTrue(HasTargetEnding(profile4, Path.Combine("xwechat", "log")), "WeChat 4.x roaming log folder missing.");
        AssertTrue(HasTargetEnding(profile4, Path.Combine("xwechat", "update")), "WeChat 4.x update package folder missing.");
        AssertNoTargetContains(profile4, "\\RWTemp\\", "\\favorite\\", "\\login\\", "\\db_storage\\", "\\Tencent\\WeChat\\");
        AssertTrue(!profile4.Targets.Any(target => PathSafety.PathsEqual(target.Target.Path, Path.GetDirectoryName(legacyV3Log)!)), "Legacy 3.x app data should stay untouched in a 4.x-only profile.");

        var engine4 = AppCleanupEngineFactory.CreateEngine(profile4.Targets);
        var report4 = await engine4.ScanAsync();
        AssertEqual(1410L, report4.TotalBytes);
        AssertEqual(5L, report4.TotalItems);
        var result4 = await engine4.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: report4.Categories.ToDictionary(category => category.Kind, category => category.FileCount));
        AssertEqual(1410L, result4.FreedBytes);
        AssertEqual(5L, result4.DeletedFileCount);
        AssertTrue(new[] { cache4, xweb4, globalLog4, globalCrash4, globalUpdate4 }.All(path => !File.Exists(path)), "Verified WeChat 4.x profile-root and roaming caches should be deleted.");
        AssertTrue(new[] { protectedRw, protectedFav, protectedLogin4, legacyV3Log }.All(File.Exists), "WeChat 4.x protected data and legacy 3.x folders must be preserved.");

        // WeChat 3.x: version-specific roaming paths, including only safe xweb subfolders.
        var root3 = Path.Combine(scope.Root, "wechat3");
        var versions3 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (context3, registry3) = CreateAppTestContext(root3, versions3);
        var install3 = Path.Combine(root3, "pf86", "Tencent", "WeChat");
        var exe3 = Path.Combine(install3, "WeChat.exe");
        CreateFile(exe3, 10);
        versions3[exe3] = "3.9.12.17";
        registry3[@"HKCU\Software\Tencent\WeChat\InstallPath"] = install3;

        var account3 = Path.Combine("user", "Documents", "WeChat Files", "wxid_old");
        var cache3 = WriteAgedFile(root3, Path.Combine(account3, "FileStorage", "Cache", "c.dat"), 100, old);
        var log3 = WriteAgedFile(root3, Path.Combine("roaming", "Tencent", "WeChat", "log", "a.log"), 80, old);
        var xweb3 = WriteAgedFile(root3, Path.Combine("roaming", "Tencent", "WeChat", "xweb", "web_ng", "Cache", "c.dat"), 90, old);
        var crash3 = WriteAgedFile(root3, Path.Combine("roaming", "Tencent", "WeChat", "xweb", "crash", "Crashpad", "r.dmp"), 40, old);
        var protected3a = WriteAgedFile(root3, Path.Combine("roaming", "Tencent", "WeChat", "xweb", "web_ng", "Local Storage", "leveldb", "ls.dat"), 100, old);
        var protected3b = WriteAgedFile(root3, Path.Combine("roaming", "Tencent", "WeChat", "xweb", "web_ng", "databases", "db.dat"), 100, old);
        WriteAgedFile(root3, Path.Combine(account3, "Msg", "MSG.db"), 500, old);

        var profile3 = AppCleanupRules.Detect(CommonAppKind.WeChat, context3);
        AssertEqual("3.9.12.17", profile3.InstalledVersion);
        AssertTrue(profile3.VariantKeys.Contains("AppVariant_WeChat3") && !profile3.VariantKeys.Contains("AppVariant_WeChat4"), "WeChat 3.x version should select only 3.x rules.");
        AssertTrue(HasTargetEnding(profile3, Path.Combine("WeChat", "log")), "WeChat 3.x roaming log target missing.");
        AssertTrue(HasTargetEnding(profile3, Path.Combine("xweb", "web_ng", "Cache")), "WeChat 3.x xweb cache target missing.");
        AssertNoTargetContains(profile3, "\\Local Storage\\", "\\databases\\", "\\Msg\\");

        var engine3 = AppCleanupEngineFactory.CreateEngine(profile3.Targets);
        var report3 = await engine3.ScanAsync();
        AssertEqual(310L, report3.TotalBytes);
        var result3 = await engine3.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: report3.Categories.ToDictionary(category => category.Kind, category => category.FileCount));
        AssertEqual(310L, result3.FreedBytes);
        AssertTrue(new[] { cache3, log3, xweb3, crash3 }.All(path => !File.Exists(path)), "Verified WeChat 3.x caches should be deleted.");
        AssertTrue(File.Exists(protected3a) && File.Exists(protected3b), "WeChat 3.x browser databases and local storage must be preserved.");
    }

    private static void DingTalkVersionedRootAndWpsUpdateTests()
    {
        using var scope = new TestScope("dingtalk-wps-paths");
        var old = DateTime.UtcNow.AddHours(-2);
        var root = scope.Root;
        var (context, _) = CreateAppTestContext(root);

        // DingTalk 8.x/9.x uses %LOCALAPPDATA%\DingTalk_<build> instead of DingTalk.
        var cache = WriteAgedFile(root, Path.Combine("local", "DingTalk_91", "Cache", "c.dat"), 100, old);
        var codeCache = WriteAgedFile(root, Path.Combine("local", "DingTalk_91", "Code Cache", "js", "c.js"), 100, old);
        var swCache = WriteAgedFile(root, Path.Combine("local", "DingTalk_91", "Service Worker", "CacheStorage", "sw.dat"), 100, old);
        var log = WriteAgedFile(root, Path.Combine("local", "DingTalk_91", "logs", "l.log"), 100, old);
        var db = WriteAgedFile(root, Path.Combine("local", "DingTalk_91", "databases", "db.dat"), 100, old);
        var localStorage = WriteAgedFile(root, Path.Combine("local", "DingTalk_91", "Local Storage", "leveldb", "ls.dat"), 100, old);

        var dingTalk = AppCleanupRules.Detect(CommonAppKind.DingTalk, context);
        AssertTrue(dingTalk.DataRoots.Any(directory => PathSafety.PathsEqual(directory, Path.Combine(root, "local", "DingTalk_91"))), "DingTalk_91 root should be discovered.");
        AssertTrue(HasTargetEnding(dingTalk, Path.Combine("DingTalk_91", "Cache")), "DingTalk_91 Cache target missing.");
        AssertTrue(HasTargetEnding(dingTalk, Path.Combine("DingTalk_91", "Code Cache")), "DingTalk_91 Code Cache target missing.");
        AssertTrue(HasTargetEnding(dingTalk, Path.Combine("Service Worker", "CacheStorage")), "DingTalk_91 Service Worker cache target missing.");
        AssertTrue(HasTargetEnding(dingTalk, Path.Combine("DingTalk_91", "logs")), "DingTalk_91 log target missing.");
        AssertNoTargetContains(dingTalk, "\\databases\\", "\\Local Storage\\");

        var dingTalkEngine = AppCleanupEngineFactory.CreateEngine(dingTalk.Targets);
        var dingTalkReport = dingTalkEngine.ScanAsync().GetAwaiter().GetResult();
        AssertEqual(400L, dingTalkReport.TotalBytes);
        dingTalkEngine.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: dingTalkReport.Categories.ToDictionary(category => category.Kind, category => category.FileCount)).GetAwaiter().GetResult();
        AssertTrue(new[] { cache, codeCache, swCache, log }.All(path => !File.Exists(path)), "DingTalk_91 caches should be deleted.");
        AssertTrue(File.Exists(db) && File.Exists(localStorage), "DingTalk_91 databases and local storage must be preserved.");

        // WPS version from nested version folder + explicit update-package folder.
        var wpsRoot = Path.Combine(scope.Root, "wps");
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (wpsContext, _) = CreateAppTestContext(wpsRoot, versions);
        var wpsExe = Path.Combine(wpsRoot, "pf86", "Kingsoft", "WPS Office", "12.1.0.25225", "office6", "wps.exe");
        CreateFile(wpsExe, 10);
        versions[wpsExe] = "12.1.0.25225";
        WriteAgedFile(wpsRoot, Path.Combine("roaming", "Kingsoft", "office6", "cache", "c.dat"), 100, old);
        var update = WriteAgedFile(wpsRoot, Path.Combine("roaming", "Kingsoft", "wpsphoto+", "download", "kaiphoto", "2.3.0.40", "kaiphoto.zip"), 150, old);
        var backup = WriteAgedFile(wpsRoot, Path.Combine("roaming", "Kingsoft", "office6", "backup", "important.docx"), 100, old);
        var config = WriteAgedFile(wpsRoot, Path.Combine("roaming", "Kingsoft", "office6", "config", "config.dat"), 100, old);

        var wps = AppCleanupRules.Detect(CommonAppKind.WpsOffice, wpsContext);
        AssertEqual("12.1.0.25225", wps.InstalledVersion);
        AssertTrue(HasTargetEnding(wps, Path.Combine("Kingsoft", "office6", "cache")), "WPS office6 cache target missing.");
        AssertTrue(HasTargetEnding(wps, Path.Combine("Kingsoft", "wpsphoto+", "download")), "WPS photo component update packages target missing.");
        AssertNoTargetContains(wps, "\\backup\\", "\\config\\");
        AssertTrue(File.Exists(update) && File.Exists(backup) && File.Exists(config), "Sanity: WPS fixture files should exist before cleaning.");
    }

    private static void QqVersionFamilyTests()
    {
        using var scope = new TestScope("qq-version-family");
        var old = DateTime.UtcNow.AddHours(-2);

        // NTQQ 9.9+ with QQNT install path.
        var ntRoot = Path.Combine(scope.Root, "qqnt");
        var ntVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (ntContext, ntRegistry) = CreateAppTestContext(ntRoot, ntVersions);
        var ntExe = Path.Combine(ntRoot, "pf", "Tencent", "QQNT", "QQ.exe");
        CreateFile(ntExe, 10);
        ntVersions[ntExe] = "9.9.15.30000";
        ntRegistry[@"HKCU\Software\Tencent\QQNT\Install"] = ntExe;
        WriteAgedFile(ntRoot, Path.Combine("local", "Tencent", "QQ", "nt_qq", "global", "nt_data", "Log", "l.log"), 100, old);

        var nt = AppCleanupRules.Detect(CommonAppKind.QQ, ntContext);
        AssertEqual("9.9.15.30000", nt.InstalledVersion);
        AssertTrue(nt.VariantKeys.Contains("AppVariant_QqNt"), "NTQQ version should select NTQQ rules.");
        AssertTrue(HasTargetEnding(nt, Path.Combine("nt_data", "Log")), "NTQQ global log target missing.");

        // Classic QQ 9.7.
        var classicRoot = Path.Combine(scope.Root, "qq-classic");
        var classicVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (classicContext, classicRegistry) = CreateAppTestContext(classicRoot, classicVersions);
        var classicExe = Path.Combine(classicRoot, "pf86", "Tencent", "QQ", "Bin", "QQ.exe");
        CreateFile(classicExe, 10);
        classicVersions[classicExe] = "9.7.20.30000";
        classicRegistry[@"HKCU\Software\Tencent\QQ\Install"] = classicExe;
        var classicCache = WriteAgedFile(classicRoot, Path.Combine("user", "Documents", "Tencent Files", "12345", "Cache", "c.dat"), 100, old);
        WriteAgedFile(classicRoot, Path.Combine("user", "Documents", "Tencent Files", "12345", "Msg", "MSG.db"), 500, old);

        var classic = AppCleanupRules.Detect(CommonAppKind.QQ, classicContext);
        AssertEqual("9.7.20.30000", classic.InstalledVersion);
        AssertTrue(classic.VariantKeys.Contains("AppVariant_QqClassic"), "QQ 9.7 version should select classic rules.");
        AssertTrue(!classic.VariantKeys.Contains("AppVariant_QqNt"), "Classic QQ should not be labeled as NTQQ.");
        AssertTrue(classic.Targets.Any(target => PathSafety.PathsEqual(target.Target.Path, Path.GetDirectoryName(classicCache)!)), "Classic QQ Cache target missing.");
        AssertNoTargetContains(classic, "\\Msg\\");
    }

    private static void ExpandedBrowserAndGraphicsCatalogTests()
    {
        using var scope = new TestScope("expanded-browser-graphics");
        var root = scope.Root;
        var old = DateTime.UtcNow.AddHours(-2);
        var env = FakeEnvironment(root);

        // QAX Browser cache is intentionally excluded from cleanup.
        WriteAgedFile(root, Path.Combine("local", "Qaxbrowser", "User Data", "Default", "Cache", "Cache_Data", "c.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("local", "Qaxbrowser", "User Data", "GraphiteDawnCache", "g.dat"), 100, old);

        // Chromium shared component cache and complete profile Cache folder.
        WriteAgedFile(root, Path.Combine("local", "Google", "Chrome", "User Data", "component_crx_cache", "comp.crx"), 100, old);
        WriteAgedFile(root, Path.Combine("local", "Google", "Chrome", "User Data", "Default", "Cache", "No_Vary_Search", "cache.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("local", "BraveSoftware", "Brave-Browser-Beta", "User Data", "Default", "GPUCache", "bb.dat"), 100, old);

        // Remote Desktop cache and Windows system logs.
        WriteAgedFile(root, Path.Combine("local", "Microsoft", "Terminal Server Client", "Cache", "Cache0000.bin"), 100, old);
        WriteAgedFile(root, Path.Combine("windows", "Logs", "CBS", "CbsPersist_old.log"), 100, old);

        // Extra graphics/vendor caches and live kernel reports.
        WriteAgedFile(root, Path.Combine("local", "NVIDIA", "ComputeCache", "n.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("local", "NVIDIA Corporation", "NV_Cache", "n.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("local", "AMD", "Dx9Cache", "a.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("windows", "LiveKernelReports", "k.dmp"), 100, old);

        // Additional Chromium channels and Opera profile-root caches.
        WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge Beta", "User Data", "Default", "Cache", "Cache_Data", "eb.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("local", "Google", "Chrome Dev", "User Data", "Default", "GPUCache", "cd.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("roaming", "Opera Software", "Opera Stable", "Cache", "o.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("roaming", "Opera Software", "Opera Stable", "Crashpad", "reports", "r.dmp"), 100, old);
        WriteAgedFile(root, Path.Combine("roaming", "Opera Software", "Opera Stable", "Local Storage", "leveldb", "ls.dat"), 100, old);
        WriteAgedFile(root, Path.Combine("roaming", "Opera Software", "Opera GX Stable", "Code Cache", "js", "og.js"), 100, old);

        var catalog = CleanCatalog.CreateDefault(env);
        var browsers = catalog.GetCategory(CleanCategoryKind.BrowserCache).Targets;
        AssertTrue(!browsers.Any(target => target.Path.Contains("Qaxbrowser", StringComparison.OrdinalIgnoreCase)), "QAX Browser must not be targeted.");
        AssertTrue(browsers.Any(target => target.Id == "browser-chrome-shared-componentcrxcache"), "Chromium component update cache target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Chrome", "User Data", "Default", "Cache"), StringComparison.OrdinalIgnoreCase)), "Complete Chromium Cache target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Brave-Browser-Beta", "User Data", "Default", "GPUCache"), StringComparison.OrdinalIgnoreCase)), "Brave Beta cache target missing.");

        var appCaches = catalog.GetCategory(CleanCategoryKind.AppCache).Targets;
        AssertTrue(appCaches.Any(target => target.Id == "app-nvidia-compute"), "NVIDIA ComputeCache target missing.");
        AssertTrue(appCaches.Any(target => target.Id == "app-nvidia-nv"), "NVIDIA NV_Cache target missing.");
        AssertTrue(appCaches.Any(target => target.Id == "app-amd-dx9"), "AMD Dx9Cache target missing.");
        AssertTrue(appCaches.Any(target => target.Id == "app-rdp-cache"), "Remote Desktop cache target missing.");
        var reports = catalog.GetCategory(CleanCategoryKind.ErrorReports).Targets;
        AssertTrue(reports.Any(target => target.Id == "reports-live-kernel"), "LiveKernelReports target missing.");
        AssertTrue(reports.Any(target => target.Id == "reports-windows-logs"), "Windows system logs target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Edge Beta", "User Data", "Default", "Cache"), StringComparison.OrdinalIgnoreCase)), "Edge Beta cache target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Chrome Dev", "User Data", "Default", "GPUCache"), StringComparison.OrdinalIgnoreCase)), "Chrome Dev cache target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Opera Stable", "Cache"), StringComparison.OrdinalIgnoreCase)), "Opera cache target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Opera Stable", "Crashpad", "reports"), StringComparison.OrdinalIgnoreCase)), "Opera crash reports target missing.");
        AssertTrue(browsers.Any(target => target.Path.EndsWith(Path.Combine("Opera GX Stable", "Code Cache"), StringComparison.OrdinalIgnoreCase)), "Opera GX code cache target missing.");
        AssertTrue(!browsers.Any(target => target.Path.Contains(Path.Combine("Opera Stable", "Local Storage"), StringComparison.OrdinalIgnoreCase)), "Opera Local Storage must not be a target.");
    }

    private static void FeishuAndTencentMeetingRuleTests()
    {
        using var scope = new TestScope("feishu-wemeet");
        var old = DateTime.UtcNow.AddHours(-2);

        // Feishu: Electron user data caches/logs; user databases/storage excluded.
        var feishuRoot = Path.Combine(scope.Root, "feishu");
        var feishuVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (feishuContext, _) = CreateAppTestContext(feishuRoot, feishuVersions);
        var feishuExe = Path.Combine(feishuRoot, "local", "Programs", "Feishu", "Feishu.exe");
        CreateFile(feishuExe, 10);
        feishuVersions[feishuExe] = "7.28.5";
        var fBase = Path.Combine("local", "Feishu");
        var fCache = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "Cache", "Cache_Data", "c.dat"), 100, old);
        var fCode = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "Code Cache", "js", "cc.js"), 100, old);
        var fGpu = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "GPUCache", "g.dat"), 100, old);
        var fSw = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "Service Worker", "CacheStorage", "sw.dat"), 100, old);
        var fLog = WriteAgedFile(feishuRoot, Path.Combine(fBase, "logs", "l.log"), 100, old);
        var fLocalStorage = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "Local Storage", "leveldb", "ls.dat"), 100, old);
        var fDb = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "databases", "db.dat"), 100, old);
        var fIdb = WriteAgedFile(feishuRoot, Path.Combine(fBase, "User Data", "Default", "IndexedDB", "idb.dat"), 100, old);
        var fConfig = WriteAgedFile(feishuRoot, Path.Combine(fBase, "config", "config.dat"), 100, old);

        var feishu = AppCleanupRules.Detect(CommonAppKind.Feishu, feishuContext);
        AssertEqual("7.28.5", feishu.InstalledVersion);
        AssertTrue(feishu.VariantKeys.Contains("AppVariant_Feishu"), "Feishu variant should be detected.");
        AssertTrue(HasTargetEnding(feishu, Path.Combine("Feishu", "User Data", "Default", "Cache")), "Feishu Cache target missing. targets=" + string.Join(" | ", feishu.Targets.Select(t => t.Target.Path)));
        AssertTrue(HasTargetEnding(feishu, Path.Combine("Feishu", "User Data", "Default", "Code Cache")), "Feishu Code Cache target missing.");
        AssertTrue(HasTargetEnding(feishu, Path.Combine("Feishu", "User Data", "Default", "GPUCache")), "Feishu GPUCache target missing.");
        AssertTrue(HasTargetEnding(feishu, Path.Combine("Service Worker", "CacheStorage")), "Feishu Service Worker cache target missing.");
        AssertTrue(HasTargetEnding(feishu, Path.Combine("Feishu", "logs")), "Feishu logs target missing.");
        AssertNoTargetContains(feishu, "\\Local Storage\\", "\\databases\\", "\\IndexedDB\\", "\\config\\");

        var feishuEngine = AppCleanupEngineFactory.CreateEngine(feishu.Targets);
        var feishuReport = feishuEngine.ScanAsync().GetAwaiter().GetResult();
        AssertEqual(500L, feishuReport.TotalBytes);
        feishuEngine.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: feishuReport.Categories.ToDictionary(category => category.Kind, category => category.FileCount)).GetAwaiter().GetResult();
        AssertTrue(new[] { fCache, fCode, fGpu, fSw, fLog }.All(path => !File.Exists(path)), "Feishu caches/logs should be deleted.");
        AssertTrue(new[] { fLocalStorage, fDb, fIdb, fConfig }.All(File.Exists), "Feishu user data must be preserved.");

        // Tencent Meeting (WeMeet): explicit Global cache/log/package folders only.
        var wmRoot = Path.Combine(scope.Root, "wemeet");
        var wmVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (wmContext, _) = CreateAppTestContext(wmRoot, wmVersions);
        var wmExe = Path.Combine(wmRoot, "pf", "Tencent", "WeMeet", "wemeetapp_new.exe");
        CreateFile(wmExe, 10);
        wmVersions[wmExe] = "3.50.0.441";
        var wmBase = Path.Combine("roaming", "Tencent", "WeMeet");
        var wmLog = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Logs", "l.log"), 100, old);
        var wmUpdate = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "UpdatePackages", "pkg.zip"), 100, old);
        var wmWeb = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Data", "WebkitCacheData", "c.dat"), 100, old);
        var wmResPkg = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Data", "DynamicResourcePackage", "res.zip"), 100, old);
        var wmDb = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Database", "db.dat"), 100, old);
        var wmRuntime = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Data", "DynamicResource", "runtime.dll"), 100, old);
        var wmAvatar = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Data", "Avatars", "avatar.png"), 100, old);
        var wmUser = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Users", "Default", "IMFiles", "chat.bin"), 100, old);
        var wmPrefs = WriteAgedFile(wmRoot, Path.Combine(wmBase, "Global", "Preferences", "pref.json"), 100, old);

        var wemeet = AppCleanupRules.Detect(CommonAppKind.WeMeet, wmContext);
        AssertEqual("3.50.0.441", wemeet.InstalledVersion);
        AssertTrue(wemeet.VariantKeys.Contains("AppVariant_WeMeet"), "Tencent Meeting variant should be detected.");
        AssertTrue(wemeet.DataRoots.Any(root => PathSafety.PathsEqual(root, Path.Combine(wmRoot, "roaming", "Tencent", "WeMeet"))), "WeMeet data root missing.");
        AssertTrue(HasTargetEnding(wemeet, Path.Combine("Global", "Logs")), "WeMeet Logs target missing.");
        AssertTrue(HasTargetEnding(wemeet, Path.Combine("Global", "UpdatePackages")), "WeMeet UpdatePackages target missing.");
        AssertTrue(HasTargetEnding(wemeet, Path.Combine("Global", "Data", "WebkitCacheData")), "WeMeet WebkitCacheData target missing.");
        AssertTrue(HasTargetEnding(wemeet, Path.Combine("Global", "Data", "DynamicResourcePackage")), "WeMeet DynamicResourcePackage target missing.");
        AssertNoTargetContains(wemeet, "\\Database\\", "\\Data\\DynamicResource\\", "\\Avatars\\", "\\WeMeet\\Users\\", "\\Preferences\\");

        var wmEngine = AppCleanupEngineFactory.CreateEngine(wemeet.Targets);
        var wmReport = wmEngine.ScanAsync().GetAwaiter().GetResult();
        AssertEqual(400L, wmReport.TotalBytes);
        wmEngine.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: wmReport.Categories.ToDictionary(category => category.Kind, category => category.FileCount)).GetAwaiter().GetResult();
        AssertTrue(new[] { wmLog, wmUpdate, wmWeb, wmResPkg }.All(path => !File.Exists(path)), "WeMeet Global caches/logs/updates should be deleted.");
        AssertTrue(new[] { wmDb, wmRuntime, wmAvatar, wmUser, wmPrefs }.All(File.Exists), "WeMeet databases, runtime resources and user files must be preserved.");
    }

    private static void WeComRuleTests()
    {
        using var scope = new TestScope("wecom");
        var old = DateTime.UtcNow.AddHours(-2);
        var root = Path.Combine(scope.Root, "wecom-app");
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (context, _) = CreateAppTestContext(root, versions);
        var exe = Path.Combine(root, "pf", "WXWork", "WXWork.exe");
        CreateFile(exe, 10);
        versions[exe] = "4.1.20.6008";

        var docsBase = Path.Combine("user", "Documents", "WXWork");
        var cache = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "Cache", "c.dat"), 100, old);
        var temp = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "Temp", "t.tmp"), 100, old);
        var log = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "Log", "l.log"), 100, old);
        var crash = WriteAgedFile(root, Path.Combine(docsBase, "Global", "Crash", "crash.dmp"), 100, old);
        var update = WriteAgedFile(root, Path.Combine(docsBase, "Global", "Update", "u.zip"), 100, old);
        var appDataLog = WriteAgedFile(root, Path.Combine("roaming", "Tencent", "WXWork", "log", "l.log"), 100, old);
        var fileRecv = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "FileRecv", "doc.pdf"), 100, old);
        var image = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "Image", "img.jpg"), 100, old);
        var database = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "Data", "chat.db"), 100, old);
        var config = WriteAgedFile(root, Path.Combine(docsBase, "corp1", "Config", "conf.dat"), 100, old);

        var profile = AppCleanupRules.Detect(CommonAppKind.WeCom, context);
        AssertEqual("4.1.20.6008", profile.InstalledVersion);
        AssertTrue(profile.VariantKeys.Contains("AppVariant_WeCom"), "WeCom variant should be detected.");
        AssertTrue(profile.DataRoots.Any(dir => PathSafety.PathsEqual(dir, Path.Combine(root, docsBase))), "WeCom Documents\\WXWork root missing.");
        AssertTrue(HasTargetEnding(profile, Path.Combine("WXWork", "corp1", "Cache")), "WeCom account Cache target missing. targets=" + string.Join(" | ", profile.Targets.Select(t => t.Target.Path)));
        AssertTrue(HasTargetEnding(profile, Path.Combine("WXWork", "corp1", "Temp")), "WeCom account Temp target missing.");
        AssertTrue(HasTargetEnding(profile, Path.Combine("WXWork", "corp1", "Log")), "WeCom account Log target missing.");
        AssertTrue(HasTargetEnding(profile, Path.Combine("WXWork", "Global", "Crash")), "WeCom Global Crash target missing.");
        AssertTrue(HasTargetEnding(profile, Path.Combine("WXWork", "Global", "Update")), "WeCom Global Update target missing.");
        AssertTrue(HasTargetEnding(profile, Path.Combine("Tencent", "WXWork", "log")), "WeCom roaming log target missing.");
        AssertNoTargetContains(profile, "\\FileRecv", "\\Image", "\\Data", "\\Config");

        var engine = AppCleanupEngineFactory.CreateEngine(profile.Targets);
        var report = engine.ScanAsync().GetAwaiter().GetResult();
        AssertEqual(600L, report.TotalBytes);
        engine.CleanAsync(
            new[] { CleanCategoryKind.AppCache },
            expectedFileCounts: report.Categories.ToDictionary(category => category.Kind, category => category.FileCount)).GetAwaiter().GetResult();
        AssertTrue(new[] { cache, temp, log, crash, update, appDataLog }.All(path => !File.Exists(path)), "WeCom caches, temp, logs and update packages should be deleted.");
        AssertTrue(new[] { fileRecv, image, database, config }.All(File.Exists), "WeCom chat files, images, databases and config must be preserved.");
    }

    private static void AdditionalCommonAppsRuleTests()
    {
        using var scope = new TestScope("additional-common-apps");
        var old = DateTime.UtcNow.AddHours(-2);

        // Baidu Netdisk: caches/logs/temp are cleaned; user data is preserved.
        var baiduRoot = Path.Combine(scope.Root, "baidu");
        var (baiduContext, _) = CreateAppTestContext(baiduRoot);
        var baiduCache = WriteAgedFile(baiduRoot, Path.Combine("roaming", "baidu", "BaiduNetdisk", "Cache", "c.dat"), 100, old);
        var baiduLog = WriteAgedFile(baiduRoot, Path.Combine("roaming", "baidu", "BaiduNetdisk", "log", "l.log"), 100, old);
        var baiduTemp = WriteAgedFile(baiduRoot, Path.Combine("roaming", "baidu", "BaiduNetdisk", "Temp", "t.tmp"), 100, old);
        var baiduUserData = WriteAgedFile(baiduRoot, Path.Combine("roaming", "baidu", "BaiduNetdisk", "userdata", "file.dat"), 100, old);
        var baidu = AppCleanupRules.Detect(CommonAppKind.BaiduNetdisk, baiduContext);
        AssertTrue(baidu.VariantKeys.Contains("AppVariant_BaiduNetdisk"), "Baidu Netdisk variant should be detected.");
        AssertTrue(HasTargetEnding(baidu, Path.Combine("BaiduNetdisk", "Cache")), "Baidu Netdisk Cache target missing.");
        AssertTrue(HasTargetEnding(baidu, Path.Combine("BaiduNetdisk", "Temp")), "Baidu Netdisk Temp target missing.");
        AssertNoTargetContains(baidu, "\\userdata");
        var baiduEngine = AppCleanupEngineFactory.CreateEngine(baidu.Targets);
        var baiduReport = baiduEngine.ScanAsync().GetAwaiter().GetResult();
        AssertEqual(300L, baiduReport.TotalBytes);
        baiduEngine.CleanAsync(new[] { CleanCategoryKind.AppCache }, expectedFileCounts: baiduReport.Categories.ToDictionary(c => c.Kind, c => c.FileCount)).GetAwaiter().GetResult();
        AssertTrue(new[] { baiduCache, baiduLog, baiduTemp }.All(p => !File.Exists(p)), "Baidu Netdisk caches/logs/temp should be cleaned.");
        AssertTrue(File.Exists(baiduUserData), "Baidu Netdisk user data must be preserved.");

        // Tencent Video / iQIYI / Youku: cache/log discovery and user download preservation.
        var videoRoot = Path.Combine(scope.Root, "video");
        var (videoContext, _) = CreateAppTestContext(videoRoot);
        var qqCache = WriteAgedFile(videoRoot, Path.Combine("local", "Tencent", "QQLive", "Cache", "c.dat"), 100, old);
        var qqDownload = WriteAgedFile(videoRoot, Path.Combine("local", "Tencent", "QQLive", "Download", "movie.mp4"), 100, old);
        var iqCache = WriteAgedFile(videoRoot, Path.Combine("local", "iQIYI", "Cache", "c.dat"), 100, old);
        var iqUserData = WriteAgedFile(videoRoot, Path.Combine("local", "iQIYI", "UserData", "profile.dat"), 100, old);
        var youkuLog = WriteAgedFile(videoRoot, Path.Combine("roaming", "Youku", "Logs", "l.log"), 100, old);
        var youkuVideo = WriteAgedFile(videoRoot, Path.Combine("roaming", "Youku", "Download", "show.mp4"), 100, old);
        var qq = AppCleanupRules.Detect(CommonAppKind.TencentVideo, videoContext);
        var iq = AppCleanupRules.Detect(CommonAppKind.IQIYI, videoContext);
        var youku = AppCleanupRules.Detect(CommonAppKind.Youku, videoContext);
        AssertTrue(qq.VariantKeys.Contains("AppVariant_TencentVideo") && HasTargetEnding(qq, Path.Combine("QQLive", "Cache")), "Tencent Video Cache target missing.");
        AssertTrue(iq.VariantKeys.Contains("AppVariant_IQIYI") && HasTargetEnding(iq, Path.Combine("iQIYI", "Cache")), "iQIYI Cache target missing.");
        AssertTrue(youku.VariantKeys.Contains("AppVariant_Youku") && HasTargetEnding(youku, Path.Combine("Youku", "Logs")), "Youku Logs target missing.");
        AssertNoTargetContains(qq, "\\Download");
        AssertNoTargetContains(iq, "\\UserData");
        AssertNoTargetContains(youku, "\\Download");

        var videoEngine = AppCleanupEngineFactory.CreateEngine(qq.Targets.Concat(iq.Targets).Concat(youku.Targets).ToList());
        var videoReport = videoEngine.ScanAsync().GetAwaiter().GetResult();
        videoEngine.CleanAsync(new[] { CleanCategoryKind.AppCache }, expectedFileCounts: videoReport.Categories.ToDictionary(c => c.Kind, c => c.FileCount)).GetAwaiter().GetResult();
        AssertTrue(new[] { qqCache, iqCache, youkuLog }.All(p => !File.Exists(p)), "Video app caches/logs should be cleaned.");
        AssertTrue(new[] { qqDownload, iqUserData, youkuVideo }.All(File.Exists), "Video downloads and user data must be preserved.");
    }

    private static void RegistryJunkAndUsageTraceTests()
    {
        using var scope = new TestScope("registry-junk-usage-trace");
        var presentExe = WriteAgedFile(scope.Root, Path.Combine("app", "present.exe"), 10, DateTime.UtcNow);
        var missingExe = Path.Combine(scope.Root, "app", "missing.exe");
        var appPaths = new[]
        {
            new AppPathEntry("Present.exe", presentExe, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Windows\CurrentVersion\App Paths\Present.exe", @"HKCU\Software\Microsoft\Windows\CurrentVersion\App Paths\Present.exe"),
            new AppPathEntry("Gone.exe", missingExe, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Microsoft\Windows\CurrentVersion\App Paths\Gone.exe", @"HKCU\Software\Microsoft\Windows\CurrentVersion\App Paths\Gone.exe"),
        };
        var registered = new[]
        {
            new RegisteredApplicationEntry("GoodApp", @"Software\Good\Capabilities", RegistryHive.CurrentUser, RegistryView.Default, @"Software\RegisteredApplications", @"HKCU\Software\RegisteredApplications\GoodApp", true),
            new RegisteredApplicationEntry("DeadApp", @"Software\Dead\Capabilities", RegistryHive.CurrentUser, RegistryView.Default, @"Software\RegisteredApplications", @"HKCU\Software\RegisteredApplications\DeadApp", false),
        };

        var junk = ResidualScanner.FindRegistryJunk(appPaths, registered, File.Exists);
        AssertEqual(2, junk.Count);
        var appPathItem = junk.Single(item => item.Kind == ResidualKind.RegistryAppPathMissing);
        AssertEqual("Gone.exe", appPathItem.DisplayName);
        AssertEqual(missingExe, appPathItem.Location);
        AssertEqual(ResidualActionKind.DeleteRegistryKey, appPathItem.Action!.Kind);
        AssertTrue(!ResidualElevation.RequiresElevation(appPathItem.Action), "HKCU App Paths cleanup should not require admin.");
        var regAppItem = junk.Single(item => item.Kind == ResidualKind.RegistryRegisteredApplicationMissing);
        AssertEqual("DeadApp", regAppItem.DisplayName);
        AssertEqual(ResidualActionKind.DeleteRegistryValue, regAppItem.Action!.Kind);
        AssertEqual("DeadApp", regAppItem.Action.ValueName);
        AssertTrue(ResidualElevation.RequiresElevation(new ResidualAction(ResidualActionKind.DeleteRegistryKey, Hive: RegistryHive.LocalMachine, View: RegistryView.Default, RegistryKeyPath: @"Software\Microsoft\Windows\CurrentVersion\App Paths\Gone.exe")), "HKLM App Paths cleanup should require admin.");

        AssertTrue(ResidualScanner.TryExtractServiceExecutablePath(Path.Combine(scope.Root, "app", "present.exe")) == presentExe, "Absolute service/App Path command should parse.");

        // Forged actions outside the allowlists must be rejected without touching the registry.
        var rejected = ResidualDisposer.Dispose(
            new[]
            {
                new ResidualItem(
                    ResidualKind.RegistryAppPathMissing,
                    "BadKey",
                    missingExe,
                    missingExe,
                    @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\BadKey",
                    null,
                    new ResidualAction(ResidualActionKind.DeleteRegistryKey, Hive: RegistryHive.CurrentUser, View: RegistryView.Default, RegistryKeyPath: @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BadKey")),
                new ResidualItem(
                    ResidualKind.RegistryRegisteredApplicationMissing,
                    "BadValue",
                    @"Software\Bad\Capabilities",
                    @"Software\Bad\Capabilities",
                    @"HKCU\Software\RegisteredApplications",
                    null,
                    new ResidualAction(ResidualActionKind.DeleteRegistryValue, Hive: RegistryHive.CurrentUser, View: RegistryView.Default, RegistryKeyPath: @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName: "BadValue")),
                new ResidualItem(
                    ResidualKind.UsageTrace,
                    "BadTrace",
                    string.Empty,
                    scope.Root,
                    scope.Root,
                    scope.Root,
                    new ResidualAction(ResidualActionKind.ClearUsageTraceDirectory, Path: scope.Root)),
                new ResidualItem(
                    ResidualKind.UsageTrace,
                    "BadTraceKey",
                    string.Empty,
                    @"HKCU\Software\Test",
                    @"HKCU\Software\Test",
                    null,
                    new ResidualAction(ResidualActionKind.ClearUsageTraceRegistryKey, Hive: RegistryHive.CurrentUser, View: RegistryView.Default, RegistryKeyPath: @"Software\Test")),
            },
            emptyFolderRoots: new[] { scope.Root });
        AssertEqual(4, rejected.Failed);
        AssertEqual(0, rejected.Succeeded);

        var traces = UsageTraceReader.ScanAll();
        AssertTrue(traces.All(item => item.Kind == ResidualKind.UsageTrace && item.Action is not null), "Usage trace items must carry an allowed cleanup action.");
        AssertTrue(!ResidualElevation.RequiresElevation(new ResidualAction(ResidualActionKind.ClearUsageTraceRegistryKey, Hive: RegistryHive.CurrentUser, View: RegistryView.Default, RegistryKeyPath: @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU")), "HKCU usage trace cleanup should not require admin.");
    }

    private static void ResidualEmptyFolderAndServiceTests()
    {
        using var scope = new TestScope("residual-empty-service");
        var contentRoot = Path.Combine(scope.Root, "content");
        var emptyLeaf = Path.Combine(contentRoot, "Empty Leaf");
        Directory.CreateDirectory(emptyLeaf);
        var emptyTree = Path.Combine(contentRoot, "Empty Tree");
        Directory.CreateDirectory(Path.Combine(emptyTree, "Nested", "Deep"));
        var parentWithFile = Path.Combine(contentRoot, "ParentWithFile");
        var emptyChild = Path.Combine(parentWithFile, "EmptyChild");
        Directory.CreateDirectory(emptyChild);
        File.WriteAllText(Path.Combine(parentWithFile, "keep.txt"), "keep");
        var hiddenEmpty = Path.Combine(contentRoot, "HiddenEmpty");
        Directory.CreateDirectory(hiddenEmpty);
        File.SetAttributes(hiddenEmpty, File.GetAttributes(hiddenEmpty) | FileAttributes.Hidden);

        var emptyItems = ResidualScanner.ScanEmptyFolders(new[] { contentRoot }, 50);
        AssertTrue(emptyItems.Any(item => item.Kind == ResidualKind.EmptyFolder && PathSafety.PathsEqual(item.Location, emptyLeaf)), "Empty leaf folder should be found.");
        AssertTrue(emptyItems.Any(item => item.Kind == ResidualKind.EmptyFolder && PathSafety.PathsEqual(item.Location, emptyTree)), "Empty folder tree should collapse to its top-most folder.");
        AssertTrue(!emptyItems.Any(item => item.Location.IndexOf("Deep", StringComparison.OrdinalIgnoreCase) >= 0), "Descendants of an empty tree must not be reported separately.");
        AssertTrue(emptyItems.Any(item => PathSafety.PathsEqual(item.Location, emptyChild)), "Empty child under a non-empty folder should be found.");
        AssertTrue(emptyItems.All(item => !PathSafety.PathsEqual(item.Location, contentRoot) && !PathSafety.PathsEqual(item.Location, hiddenEmpty)), "Root and hidden folders must not be reported.");
        AssertTrue(ResidualDisposer.IsSafeEmptyDirectory(emptyLeaf, new[] { contentRoot }), "Folder inside an allowed content root should be accepted.");
        AssertTrue(!ResidualDisposer.IsSafeEmptyDirectory(contentRoot, new[] { contentRoot }), "The content root itself must be rejected.");
        AssertTrue(!ResidualDisposer.IsSafeEmptyDirectory(Path.Combine(scope.Root, "outside"), new[] { contentRoot }), "Folders outside allowed roots must be rejected.");
        AssertTrue(!ResidualDisposer.IsSafeEmptyDirectory(Path.GetPathRoot(contentRoot)!, new[] { contentRoot }), "Drive root must be rejected.");

        var disposed = ResidualDisposer.Dispose(emptyItems, emptyFolderRoots: new[] { contentRoot });
        AssertEqual(emptyItems.Count, disposed.Succeeded);
        AssertTrue(!Directory.Exists(emptyLeaf) && !Directory.Exists(emptyTree) && !Directory.Exists(emptyChild), "Selected empty folders should be removed.");
        AssertTrue(Directory.Exists(parentWithFile) && File.Exists(Path.Combine(parentWithFile, "keep.txt")), "Non-empty parent must be preserved.");

        var changed = Path.Combine(contentRoot, "ChangedAfterScan");
        Directory.CreateDirectory(changed);
        var changedItem = new ResidualItem(
            ResidualKind.EmptyFolder,
            "ChangedAfterScan",
            contentRoot,
            changed,
            changed,
            changed,
            new ResidualAction(ResidualActionKind.DeleteEmptyDirectory, Path: changed));
        File.WriteAllText(Path.Combine(changed, "new.txt"), "new");
        var skipped = ResidualDisposer.Dispose(new[] { changedItem }, emptyFolderRoots: new[] { contentRoot });
        AssertEqual(1, skipped.Skipped);
        AssertTrue(Directory.Exists(changed) && File.Exists(Path.Combine(changed, "new.txt")), "Folder that became non-empty after scan must be kept.");

        var goodExe = WriteAgedFile(scope.Root, Path.Combine("svc", "good.exe"), 10, DateTime.UtcNow);
        var missingExe = Path.Combine(scope.Root, "svc", "missing.exe");
        var services = new[]
        {
            new ServiceEntry("GoodSvc", goodExe, @"HKLM\SYSTEM\CurrentControlSet\Services\GoodSvc", goodExe, "Good Service"),
            new ServiceEntry("DeadSvc", "\"" + missingExe + "\" --service", @"HKLM\SYSTEM\CurrentControlSet\Services\DeadSvc", missingExe, "Dead Service"),
            new ServiceEntry("BareCommandSvc", "svchost.exe -k netsvcs", @"HKLM\SYSTEM\CurrentControlSet\Services\BareCommandSvc"),
        };
        var residuals = ResidualScanner.Find(
            Array.Empty<UninstallEntry>(),
            Array.Empty<StartupRegistryEntry>(),
            Array.Empty<ScheduledTaskEntry>(),
            Array.Empty<ShortcutEntry>(),
            services,
            File.Exists,
            Directory.Exists);
        AssertEqual(1, residuals.Count);
        var deadService = residuals[0];
        AssertEqual(ResidualKind.ServiceImageMissing, deadService.Kind);
        AssertEqual("Dead Service", deadService.DisplayName);
        AssertEqual(missingExe, deadService.Location);
        AssertEqual(ResidualActionKind.DeleteService, deadService.Action!.Kind);
        AssertEqual("DeadSvc", deadService.Action.ServiceName);
        AssertTrue(ResidualElevation.RequiresElevation(deadService.Action), "Service cleanup should require administrator rights.");
        AssertTrue(!ResidualElevation.RequiresElevation(new ResidualAction(ResidualActionKind.DeleteEmptyDirectory, Path: emptyLeaf)), "Empty folder cleanup should not require administrator rights.");
        AssertEqual(goodExe, ResidualScanner.TryExtractServiceExecutablePath("\"" + goodExe + "\" --run"));
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        AssertEqual(
            Path.GetFullPath(Path.Combine(windows, "System32", "drivers", "sample.sys")),
            ResidualScanner.TryExtractServiceExecutablePath("\\SystemRoot\\System32\\drivers\\sample.sys"));
        AssertTrue(ResidualScanner.TryExtractServiceExecutablePath("svchost.exe -k netsvcs") is null, "Bare service commands must not be treated as missing files.");

        var invalidService = new ResidualItem(
            ResidualKind.ServiceImageMissing,
            "Invalid",
            "bad",
            missingExe,
            @"HKLM\SYSTEM\CurrentControlSet\Services\bad",
            null,
            new ResidualAction(ResidualActionKind.DeleteService, ServiceName: "bad\\name"));
        var invalidResult = ResidualDisposer.Dispose(new[] { invalidService }, emptyFolderRoots: new[] { contentRoot });
        AssertEqual(1, invalidResult.Failed);
    }

    private static void AdvancedToolsTests()
    {
        using var scope = new TestScope("advanced-tools");

        // Large files: threshold, ordering and result limit.
        var largeRoot = Path.Combine(scope.Root, "large");
        var big = WriteAgedFile(largeRoot, Path.Combine("a", "big.bin"), 9000, DateTime.UtcNow.AddDays(-1));
        var medium = WriteAgedFile(largeRoot, Path.Combine("b", "medium.bin"), 8000, DateTime.UtcNow.AddDays(-1));
        WriteAgedFile(largeRoot, Path.Combine("c", "small.bin"), 1000, DateTime.UtcNow.AddDays(-1));
        var large = LargeFileScanner.Scan(new[] { largeRoot }, 6000, 10);
        AssertEqual(2, large.Count);
        AssertEqual(big, large[0].Path);
        AssertEqual(9000L, large[0].SizeBytes);
        AssertEqual(medium, large[1].Path);
        AssertEqual(1, LargeFileScanner.Scan(new[] { largeRoot }, 6000, 1).Count);

        // Duplicates: same-size + identical SHA-256 only; tiny files ignored.
        var dupRoot = Path.Combine(scope.Root, "dup");
        var dupA = Path.Combine(dupRoot, "a.bin");
        var dupB = Path.Combine(dupRoot, "nested", "b.bin");
        var diff = Path.Combine(dupRoot, "c.bin");
        var tinyA = Path.Combine(dupRoot, "tiny-a.bin");
        var tinyB = Path.Combine(dupRoot, "tiny-b.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(dupA)!);
        Directory.CreateDirectory(Path.GetDirectoryName(dupB)!);
        File.WriteAllBytes(dupA, Enumerable.Repeat((byte)0x11, 4096).ToArray());
        File.WriteAllBytes(dupB, Enumerable.Repeat((byte)0x11, 4096).ToArray());
        File.WriteAllBytes(diff, Enumerable.Repeat((byte)0x22, 4096).ToArray());
        File.WriteAllBytes(tinyA, new byte[100]);
        File.WriteAllBytes(tinyB, new byte[100]);
        var duplicates = DuplicateFileScanner.Find(new[] { dupRoot }, 1024, 50);
        AssertEqual(1, duplicates.Count);
        AssertEqual(4096L, duplicates[0].FileSizeBytes);
        AssertEqual(2, duplicates[0].Files.Count);
        AssertEqual(4096L, duplicates[0].WastedBytes);
        AssertTrue(duplicates[0].Files.Any(file => file.Path == dupA) && duplicates[0].Files.Any(file => file.Path == dupB), "Exact duplicate files should be grouped.");
        AssertTrue(duplicates[0].Files.All(file => file.Path != diff), "Same-size files with different content must not be grouped.");

        // Residual scanner: orphaned uninstall keys and half-uninstalled leftover files.
        var present = Path.Combine(scope.Root, "present");
        Directory.CreateDirectory(present);
        var presentUninstaller = WriteAgedFile(present, "unins000.exe", 10, DateTime.UtcNow);
        var halfUninstalled = Path.Combine(scope.Root, "half-uninstalled");
        Directory.CreateDirectory(halfUninstalled);
        var missingUninstaller = Path.Combine(scope.Root, "half-uninstalled-gone", "unins000.exe");
        var gone = Path.Combine(scope.Root, "missing-gone");
        var quotedGone = Path.Combine(scope.Root, "missing-quoted");
        var entries = new[]
        {
            new UninstallEntry("Gone App", "1.0", "Pub", gone, "uninstall.exe", @"HKCU\Software\...\Gone"),
            new UninstallEntry("Quoted Gone", "1.1", "Pub", "\"" + quotedGone + "\"", "uninstall.exe", @"HKLM\Software\...\Quoted"),
            new UninstallEntry("Present App", "2.0", "Pub", present, "\"" + presentUninstaller + "\" /SILENT", @"HKCU\Software\...\Present"),
            new UninstallEntry("Half Uninstalled", "3.0", "Pub", halfUninstalled, "\"" + missingUninstaller + "\" /SILENT", @"HKCU\Software\...\Half"),
            new UninstallEntry("System Component", "", "", gone, "", @"HKCU\Software\...\Sys", SystemComponent: true),
            new UninstallEntry("Security Update", "", "", gone, "", @"HKCU\Software\...\Update", ReleaseType: "Security Update"),
            new UninstallEntry("Child App", "", "", gone, "", @"HKCU\Software\...\Child", ParentKeyName: "Parent"),
            new UninstallEntry("No Location", "", "", "", "", @"HKCU\Software\...\NoLoc"),
        };

        // Startup registry entries: only concrete absolute executables that are missing.
        var startupGood = WriteAgedFile(scope.Root, Path.Combine("startup-good", "app.exe"), 10, DateTime.UtcNow);
        var startupMissing = Path.Combine(scope.Root, "startup-missing", "app.exe");
        var startupEntries = new[]
        {
            new StartupRegistryEntry("GoodStartup", "\"" + startupGood + "\" --minimized", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GoodStartup"),
            new StartupRegistryEntry("DeadStartup", "\"" + startupMissing + "\" --minimized", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DeadStartup"),
            new StartupRegistryEntry("ShellCommand", "rundll32.exe shell32.dll,Control_RunDLL", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run\ShellCommand"),
        };

        // Scheduled tasks: parse real XML and flag only missing Exec commands.
        var tasksDirectory = Path.Combine(scope.Root, "Tasks");
        var goodTaskFile = Path.Combine(tasksDirectory, "Good", "GoodTask");
        Directory.CreateDirectory(Path.GetDirectoryName(goodTaskFile)!);
        File.WriteAllText(goodTaskFile, $"<Task><Actions><Exec><Command>{System.Security.SecurityElement.Escape(startupGood)}</Command><Arguments>/quiet</Arguments></Exec></Actions></Task>");
        var deadTaskFile = Path.Combine(tasksDirectory, "Old", "DeadTask");
        Directory.CreateDirectory(Path.GetDirectoryName(deadTaskFile)!);
        File.WriteAllText(deadTaskFile, $"<Task><Actions><Exec><Command>{System.Security.SecurityElement.Escape(startupMissing)}</Command><Arguments>--update</Arguments></Exec></Actions></Task>");
        var tasks = ScheduledTaskReader.ReadAll(tasksDirectory);
        AssertEqual(2, tasks.Count);
        AssertTrue(tasks.Any(task => task.TaskName == @"\Old\DeadTask" && task.Actions.Single().Arguments == "--update"), "Scheduled task XML action should be parsed.");

        // Shortcuts: create real .lnk files and let WScript.Shell resolve stored targets.
        var shortcutRoot = Path.Combine(scope.Root, "shortcuts");
        Directory.CreateDirectory(shortcutRoot);
        var goodShortcut = Path.Combine(shortcutRoot, "Good App.lnk");
        CreateTestShortcut(goodShortcut, startupGood);
        var deadShortcut = Path.Combine(shortcutRoot, "Dead App.lnk");
        CreateTestShortcut(deadShortcut, startupMissing);
        var shortcuts = ShortcutScanner.ReadAll(new[] { shortcutRoot });
        AssertEqual(2, shortcuts.Count);

        AssertEqual(Path.Combine(scope.Root, "Program Files", "app.exe"), ResidualScanner.TryExtractExecutablePath(Path.Combine(scope.Root, "Program Files", "app.exe") + " /x"));
        AssertTrue(ResidualScanner.TryExtractExecutablePath("rundll32.exe shell32.dll") is null, "Bare commands relying on PATH must not be treated as missing files.");

        var residuals = ResidualScanner.Find(entries, startupEntries, tasks, shortcuts, File.Exists, Directory.Exists);
        AssertEqual(6, residuals.Count);
        AssertTrue(residuals.Any(item => item.Kind == ResidualKind.UninstallInstallDirectoryMissing && item.DisplayName == "Gone App 1.0"), "Missing install folder should be reported.");
        AssertTrue(residuals.Any(item => item.Kind == ResidualKind.UninstallInstallDirectoryMissing && item.DisplayName == "Quoted Gone 1.1" && item.Location == quotedGone), "Quoted install paths should be normalized.");
        AssertTrue(residuals.Any(item => item.Kind == ResidualKind.UninstallerMissing && item.DisplayName == "Half Uninstalled 3.0" && item.Location == halfUninstalled && item.OpenPath == halfUninstalled), "Existing install folder with a missing uninstaller should be reported as leftover files.");
        AssertTrue(residuals.Any(item => item.Kind == ResidualKind.StartupRegistryTargetMissing && item.DisplayName == "DeadStartup" && item.Location == startupMissing), "Dead startup entry should be reported.");
        AssertTrue(residuals.Any(item => item.Kind == ResidualKind.ScheduledTaskTargetMissing && item.DisplayName == @"\Old\DeadTask" && item.Location == startupMissing && item.OpenPath == deadTaskFile), "Dead scheduled task should be reported.");
        AssertTrue(residuals.Any(item => item.Kind == ResidualKind.ShortcutTargetMissing && item.DisplayName == "Dead App" && item.Location == startupMissing && item.OpenPath == deadShortcut), "Dead shortcut should be reported.");
        AssertTrue(residuals.All(item => item.DisplayName != "Present App 2.0" && item.DisplayName != "GoodStartup" && item.DisplayName != @"\Good\GoodTask" && item.DisplayName != "Good App" && item.DisplayName != "System Component" && item.DisplayName != "Security Update" && item.DisplayName != "Child App"), "Healthy, non-app or skipped entries must not be reported.");
    }

    private static async Task UpdateServiceTests()
    {
        using var scope = new TestScope("update-service");
        var sha = new string('A', 64);

        var githubJson = "{\"tag_name\":\"v2.4.0\",\"name\":\"StarCleaner 2.4.0\",\"body\":\"SHA256: " + sha + "\",\"assets\":[{\"name\":\"StarCleaner.exe\",\"browser_download_url\":\"https://github.com/example/StarCleaner/releases/download/v2.4.0/StarCleaner.exe\",\"size\":61000000}]}";
        using (var client = new HttpClient(new StubHttpMessageHandler(request =>
                   new HttpResponseMessage(HttpStatusCode.OK)
                   {
                       Content = new StringContent(githubJson, Encoding.UTF8, "application/json"),
                   })))
        using (var service = new UpdateService(client, "example/StarCleaner", string.Empty))
        {
            var result = await service.CheckForUpdatesAsync(new Version(2, 3, 0, 0));
            AssertTrue(result.HasUpdate, "Newer GitHub release should be reported.");
            AssertEqual(new Version(2, 4, 0, 0), result.Update!.Version);
            AssertEqual("GitHub", result.Update.Source);
            AssertEqual(sha, result.Update.Sha256);
            AssertEqual("https://github.com/example/StarCleaner/releases/download/v2.4.0/StarCleaner.exe", result.Update.DownloadUrl);

            var same = await service.CheckForUpdatesAsync(new Version(2, 4, 0, 0));
            AssertTrue(!same.HasUpdate, "Equal versions must not report an update.");
            AssertTrue(same.CheckSucceeded, "Successful release check with equal version should report up-to-date state.");
        }

        using (var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))))
        using (var service = new UpdateService(client, "example/StarCleaner", "example/StarCleaner"))
        {
            var failed = await service.CheckForUpdatesAsync(new Version(2, 4, 1, 0));
            AssertTrue(!failed.HasUpdate, "Failed checks must not report an update.");
            AssertTrue(!failed.CheckSucceeded, "Failed checks must not report up-to-date.");
        }

        using (var client = new HttpClient(new StubHttpMessageHandler(request =>
               {
                   if (request.RequestUri!.Host == "api.github.com")
                   {
                       return new HttpResponseMessage(HttpStatusCode.NotFound);
                   }

                   var giteeJson = "{\"tag_name\":\"v2.5.0\",\"name\":\"2.5.0\",\"body\":\"SHA256: " + sha + "\",\"assets\":[{\"name\":\"StarCleaner.exe\",\"browser_download_url\":\"https://gitee.com/example/StarCleaner/releases/download/v2.5.0/StarCleaner.exe\",\"size\":123}]}";
                   return new HttpResponseMessage(HttpStatusCode.OK)
                   {
                       Content = new StringContent(giteeJson, Encoding.UTF8, "application/json"),
                   };
               })))
        using (var service = new UpdateService(client, "example/StarCleaner", "example/StarCleaner"))
        {
            var result = await service.CheckForUpdatesAsync(new Version(2, 3, 0, 0));
            AssertTrue(result.HasUpdate && result.Update!.Source == "Gitee", "Gitee release should be used when GitHub fails.");
            AssertEqual(new Version(2, 5, 0, 0), result.Update!.Version);
        }

        // GitHub asset digest is accepted even when the release body omits SHA256.
        var digestJson = "{\"tag_name\":\"v2.6.0\",\"name\":\"2.6.0\",\"body\":\"release notes\",\"assets\":[{\"name\":\"StarCleaner.exe\",\"browser_download_url\":\"https://github.com/example/StarCleaner/releases/download/v2.6.0/StarCleaner.exe\",\"digest\":\"sha256:" + sha.ToLowerInvariant() + "\"}]}";
        using (var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
               {
                   Content = new StringContent(digestJson, Encoding.UTF8, "application/json"),
               })))
        using (var service = new UpdateService(client, "example/StarCleaner", string.Empty))
        {
            var result = await service.CheckForUpdatesAsync(new Version(2, 4, 0, 0), UpdateSourcePreference.GitHubFirst);
            AssertTrue(result.HasUpdate, "GitHub asset digest should be used when release body lacks SHA256.");
            AssertEqual(sha, result.Update!.Sha256);
        }

        // Language preference: Chinese users try Gitee first and do not wait for GitHub.
        var githubHits = 0;
        var giteeHits = 0;
        using (var client = new HttpClient(new StubHttpMessageHandler(request =>
               {
                   if (request.RequestUri!.Host == "api.github.com")
                   {
                       githubHits++;
                       return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                   }

                   giteeHits++;
                   return new HttpResponseMessage(HttpStatusCode.OK)
                   {
                       Content = new StringContent(digestJson.Replace("github.com", "gitee.com"), Encoding.UTF8, "application/json"),
                   };
               })))
        using (var service = new UpdateService(client, "example/StarCleaner", "example/StarCleaner"))
        {
            var result = await service.CheckForUpdatesAsync(new Version(2, 4, 0, 0), UpdateSourcePreference.GiteeFirst);
            AssertTrue(result.HasUpdate && result.Update!.Source == "Gitee", "Chinese users should use Gitee as the preferred source.");
            AssertEqual(0, githubHits);
            AssertEqual(1, giteeHits);
        }

        // Gitee-first falls back to GitHub when Gitee is unavailable.
        githubHits = 0;
        giteeHits = 0;
        using (var client = new HttpClient(new StubHttpMessageHandler(request =>
               {
                   if (request.RequestUri!.Host == "gitee.com")
                   {
                       giteeHits++;
                       return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                   }

                   githubHits++;
                   return new HttpResponseMessage(HttpStatusCode.OK)
                   {
                       Content = new StringContent(digestJson, Encoding.UTF8, "application/json"),
                   };
               })))
        using (var service = new UpdateService(client, "example/StarCleaner", "example/StarCleaner"))
        {
            var result = await service.CheckForUpdatesAsync(new Version(2, 4, 0, 0), UpdateSourcePreference.GiteeFirst);
            AssertTrue(result.HasUpdate && result.Update!.Source == "GitHub", "Gitee-first should fall back to GitHub on failure.");
            AssertEqual(1, giteeHits);
            AssertEqual(1, githubHits);
        }

        // English users prefer GitHub; a healthy GitHub response avoids Gitee.
        githubHits = 0;
        giteeHits = 0;
        using (var client = new HttpClient(new StubHttpMessageHandler(request =>
               {
                   if (request.RequestUri!.Host == "api.github.com")
                   {
                       githubHits++;
                       return new HttpResponseMessage(HttpStatusCode.OK)
                       {
                           Content = new StringContent(digestJson, Encoding.UTF8, "application/json"),
                       };
                   }

                   giteeHits++;
                   return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
               })))
        using (var service = new UpdateService(client, "example/StarCleaner", "example/StarCleaner"))
        {
            var result = await service.CheckForUpdatesAsync(new Version(2, 4, 0, 0), UpdateSourcePreference.GitHubFirst);
            AssertTrue(result.HasUpdate && result.Update!.Source == "GitHub", "English users should prefer GitHub.");
            AssertEqual(1, githubHits);
            AssertEqual(0, giteeHits);
        }

        // Download: matching SHA-256 writes the file and removes temp; mismatching SHA fails.
        var payload = new byte[1024 * 1024 + 16];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 251);
        }

        var payloadHash = Compat.Sha256Hex(payload);
        using (var client = new HttpClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
               {
                   Content = new ByteArrayContent(payload),
               })))
        using (var service = new UpdateService(client, string.Empty, string.Empty))
        {
            var update = new UpdateInfo(new Version(2, 4, 0), "v2.4.0", "StarCleaner 2.4.0", string.Empty, "https://github.com/example/StarCleaner/releases/download/v2.4.0/StarCleaner.exe", "GitHub", payloadHash, payload.Length);
            var path = await service.DownloadUpdateAsync(update, scope.Root);
            AssertTrue(File.Exists(path), "Downloaded update should exist.");
            AssertEqual((long)payload.Length, new FileInfo(path).Length);
            AssertEqual(payloadHash, Compat.Sha256Hex(File.ReadAllBytes(path)));

            var badUpdate = update with { Sha256 = new string('B', 64) };
            var failed = false;
            try
            {
                await service.DownloadUpdateAsync(badUpdate, scope.Root);
            }
            catch (InvalidDataException)
            {
                failed = true;
            }

            AssertTrue(failed, "Checksum mismatch must reject downloaded update.");

            var missingHash = update with { Sha256 = null };
            var missingHashRejected = false;
            try
            {
                await service.DownloadUpdateAsync(missingHash, scope.Root);
            }
            catch (InvalidDataException)
            {
                missingHashRejected = true;
            }

            AssertTrue(missingHashRejected, "An update without SHA-256 must be rejected.");
        }

        // Redirects are followed only over HTTPS and only on official release hosts.
        var redirectHits = 0;
        using (var client = new HttpClient(new StubHttpMessageHandler(request =>
               {
                   redirectHits++;
                   if (request.RequestUri!.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                   {
                       var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                       redirect.Headers.Location = new Uri("https://objects.githubusercontent.com/StarCleaner.exe");
                       return redirect;
                   }

                   return new HttpResponseMessage(HttpStatusCode.OK)
                   {
                       Content = new ByteArrayContent(payload),
                   };
               })))
        using (var service = new UpdateService(client, string.Empty, string.Empty))
        {
            var update = new UpdateInfo(new Version(2, 4, 1), "v2.4.1", "StarCleaner 2.4.1", string.Empty, "https://github.com/example/StarCleaner/releases/download/v2.4.1/StarCleaner.exe", "GitHub", payloadHash, payload.Length);
            var path = await service.DownloadUpdateAsync(update, scope.Root);
            AssertTrue(File.Exists(path), "HTTPS GitHub redirect should be followed.");
            AssertEqual(2, redirectHits);
        }

        using (var client = new HttpClient(new StubHttpMessageHandler(_ =>
               {
                   var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                   redirect.Headers.Location = new Uri("http://example.com/StarCleaner.exe");
                   return redirect;
               })))
        using (var service = new UpdateService(client, string.Empty, string.Empty))
        {
            var update = new UpdateInfo(new Version(2, 4, 2), "v2.4.2", "StarCleaner 2.4.2", string.Empty, "https://github.com/example/StarCleaner/releases/download/v2.4.2/StarCleaner.exe", "GitHub", payloadHash, payload.Length);
            var blocked = false;
            try
            {
                await service.DownloadUpdateAsync(update, scope.Root);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
            {
                blocked = true;
            }

            AssertTrue(blocked, "A redirect from HTTPS to HTTP must be rejected.");
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_handler(request));
    }

    private static void ResidualDisposeTests()
    {
        using var scope = new TestScope("residual-dispose");
        var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
        const string uninstallBase = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        const string runPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        var suffix = Guid.NewGuid().ToString("N");
        var uninstallKeyName = "StarCleanerTest_" + suffix;
        var compositeKeyName = "StarCleanerTestComposite_" + suffix;
        var startupName = "StarCleanerTestStartup_" + suffix;
        var uninstallFullPath = uninstallBase + "\\" + uninstallKeyName;
        var compositeFullPath = uninstallBase + "\\" + compositeKeyName;

        try
        {
            using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
            {
                using var uninstallRoot = baseKey.CreateSubKey(uninstallBase)!;
                using var testKey = uninstallRoot.CreateSubKey(uninstallKeyName)!;
                testKey.SetValue("DisplayName", "StarCleaner Test Orphan");
                using var compositeKey = uninstallRoot.CreateSubKey(compositeKeyName)!;
                compositeKey.SetValue("DisplayName", "StarCleaner Test Composite");
                using var runKey = baseKey.CreateSubKey(runPath)!;
                runKey.SetValue(startupName, "C:\\StarCleaner-missing\\app.exe");
            }

            var tasksRoot = Path.Combine(scope.Root, "Tasks");
            var taskFile = Path.Combine(tasksRoot, "Test", "FakeTask");
            Directory.CreateDirectory(Path.GetDirectoryName(taskFile)!);
            File.WriteAllText(taskFile, "<Task />");

            var shortcutRoot = Path.Combine(scope.Root, "Shortcuts");
            Directory.CreateDirectory(shortcutRoot);
            var missingTarget = Path.Combine(scope.Root, "missing-app", "app.exe");
            var deadShortcut = Path.Combine(shortcutRoot, "Dead App.lnk");
            CreateTestShortcut(deadShortcut, missingTarget);

            var leftoverDirectory = Path.Combine(scope.Root, "Programs", "ResidualApp");
            var leftoverFile = WriteAgedFile(leftoverDirectory, Path.Combine("nested", "leftover.dat"), 128, DateTime.UtcNow.AddDays(-1));
            var compositeDirectory = Path.Combine(scope.Root, "Programs", "CompositeApp");
            var compositeFile = WriteAgedFile(compositeDirectory, "leftover.bin", 256, DateTime.UtcNow.AddDays(-1));

            var items = new[]
            {
                new ResidualItem(
                    ResidualKind.UninstallInstallDirectoryMissing,
                    "Orphan",
                    string.Empty,
                    missingTarget,
                    uninstallFullPath,
                    Action: new ResidualAction(
                        ResidualActionKind.DeleteUninstallRegistryKey,
                        Hive: RegistryHive.CurrentUser,
                        View: view,
                        RegistryKeyPath: uninstallFullPath)),
                new ResidualItem(
                    ResidualKind.StartupRegistryTargetMissing,
                    "Startup",
                    "C:\\StarCleaner-missing\\app.exe",
                    missingTarget,
                    runPath,
                    Action: new ResidualAction(
                        ResidualActionKind.DeleteStartupRegistryValue,
                        Hive: RegistryHive.CurrentUser,
                        View: view,
                        RegistryKeyPath: runPath,
                        ValueName: startupName)),
                new ResidualItem(
                    ResidualKind.ScheduledTaskTargetMissing,
                    "\\Test\\FakeTask",
                    "C:\\StarCleaner-missing\\app.exe",
                    missingTarget,
                    taskFile,
                    taskFile,
                    new ResidualAction(
                        ResidualActionKind.DeleteScheduledTask,
                        TaskName: "\\Test\\FakeTask",
                        TaskFile: taskFile)),
                new ResidualItem(
                    ResidualKind.ShortcutTargetMissing,
                    "Dead App",
                    string.Empty,
                    missingTarget,
                    deadShortcut,
                    deadShortcut,
                    new ResidualAction(ResidualActionKind.DeleteShortcut, Path: deadShortcut)),
                new ResidualItem(
                    ResidualKind.UninstallerMissing,
                    "Leftover Files",
                    string.Empty,
                    leftoverDirectory,
                    "HKCU\\Test",
                    leftoverDirectory,
                    new ResidualAction(ResidualActionKind.DeleteLeftoverDirectory, Path: leftoverDirectory)),
                new ResidualItem(
                    ResidualKind.UninstallerMissing,
                    "Composite Leftover",
                    string.Empty,
                    compositeDirectory,
                    compositeFullPath,
                    compositeDirectory,
                    new ResidualAction(
                        ResidualActionKind.DeleteLeftoverDirectory,
                        Hive: RegistryHive.CurrentUser,
                        View: view,
                        RegistryKeyPath: compositeFullPath,
                        Path: compositeDirectory)),
            };

            var result = ResidualDisposer.Dispose(items, new[] { shortcutRoot }, tasksRoot);
            AssertEqual(6, result.Succeeded);
            AssertEqual(0, result.Skipped);
            AssertEqual(0, result.Failed);
            AssertTrue(!File.Exists(taskFile), "Selected task definition should be removed.");
            AssertTrue(!File.Exists(deadShortcut), "Selected broken shortcut should be removed.");
            AssertTrue(!File.Exists(leftoverFile) && !Directory.Exists(leftoverDirectory), "Selected leftover directory should be removed.");
            AssertTrue(!File.Exists(compositeFile) && !Directory.Exists(compositeDirectory), "Composite leftover directory should be removed.");

            using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
            {
                using var uninstallRoot = baseKey.OpenSubKey(uninstallBase);
                AssertTrue(uninstallRoot is null || !uninstallRoot.GetSubKeyNames().Contains(uninstallKeyName), "Selected uninstall registry key should be removed.");
                AssertTrue(uninstallRoot is null || !uninstallRoot.GetSubKeyNames().Contains(compositeKeyName), "Composite uninstall registry key should be removed.");
                using var runKey = baseKey.OpenSubKey(runPath);
                AssertTrue(runKey is null || runKey.GetValue(startupName) is null, "Selected startup registry value should be removed.");
            }

            // A shortcut whose target now exists must be kept and reported as skipped.
            var existingTarget = WriteAgedFile(scope.Root, Path.Combine("valid-app", "app.exe"), 32, DateTime.UtcNow);
            var validShortcut = Path.Combine(shortcutRoot, "Valid App.lnk");
            CreateTestShortcut(validShortcut, existingTarget);
            var skipped = ResidualDisposer.Dispose(
                new[]
                {
                    new ResidualItem(
                        ResidualKind.ShortcutTargetMissing,
                        "Valid App",
                        string.Empty,
                        existingTarget,
                        validShortcut,
                        validShortcut,
                        new ResidualAction(ResidualActionKind.DeleteShortcut, Path: validShortcut)),
                },
                new[] { shortcutRoot },
                tasksRoot);
            AssertEqual(0, skipped.Succeeded);
            AssertEqual(1, skipped.Skipped);
            AssertEqual(0, skipped.Failed);
            AssertTrue(File.Exists(validShortcut), "A shortcut whose target still exists must never be deleted.");

            // Protected directories are rejected before any delete attempt.
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(desktop), "Desktop must not be accepted as a leftover directory.");
            AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(Path.GetPathRoot(desktop)!), "Drive root must not be accepted as a leftover directory.");
            AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(Path.Combine(windows, "Temp")), "Windows subfolders must not be accepted as leftover directories.");
            AssertTrue(ResidualDisposer.IsSafeResidualDirectory(Path.Combine(scope.Root, "Programs", "SafeApp")), "A normal app folder under a custom root should be accepted.");
            var rejected = ResidualDisposer.Dispose(
                new[]
                {
                    new ResidualItem(
                        ResidualKind.UninstallerMissing,
                        "Protected",
                        string.Empty,
                        desktop,
                        "HKCU\\Test",
                        desktop,
                        new ResidualAction(ResidualActionKind.DeleteLeftoverDirectory, Path: desktop)),
                },
                new[] { shortcutRoot },
                tasksRoot);
            AssertEqual(0, rejected.Succeeded);
            AssertEqual(1, rejected.Failed);
            AssertTrue(Directory.Exists(desktop), "Rejected protected directories must remain untouched.");
        }
        finally
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
                using var uninstallRoot = baseKey.OpenSubKey(uninstallBase, writable: true);
                uninstallRoot?.DeleteSubKeyTree(uninstallKeyName, false);
                uninstallRoot?.DeleteSubKeyTree(compositeKeyName, false);
                using var runKey = baseKey.OpenSubKey(runPath, writable: true);
                runKey?.DeleteValue(startupName, false);
            }
            catch
            {
                // Best-effort cleanup of test registry entries.
            }
        }
    }

    private static void ResidualElevationTests()
    {
        var scopeRoot = Path.Combine(Path.GetTempPath(), "StarCleanerTests", "residual-elevation");
        var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
        const string uninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\StarCleanerTest";
        const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        AssertTrue(
            ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteUninstallRegistryKey,
                Hive: RegistryHive.LocalMachine,
                View: view,
                RegistryKeyPath: uninstallKey)),
            "HKLM uninstall entries should be flagged as administrator-only.");
        AssertTrue(
            !ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteUninstallRegistryKey,
                Hive: RegistryHive.CurrentUser,
                View: view,
                RegistryKeyPath: uninstallKey)),
            "HKCU uninstall entries should not be flagged.");
        AssertTrue(
            ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteStartupRegistryValue,
                Hive: RegistryHive.LocalMachine,
                View: view,
                RegistryKeyPath: runKey,
                ValueName: "StarCleanerTest")),
            "HKLM startup values should be flagged.");
        AssertTrue(
            !ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteStartupRegistryValue,
                Hive: RegistryHive.CurrentUser,
                View: view,
                RegistryKeyPath: runKey,
                ValueName: "StarCleanerTest")),
            "HKCU startup values should not be flagged.");
        AssertTrue(
            ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteScheduledTask,
                TaskName: @"\Test\Task")),
            "Scheduled task deletion should be flagged.");

        var commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (!string.IsNullOrWhiteSpace(commonDesktop))
        {
            AssertTrue(
                ResidualElevation.RequiresElevation(new ResidualAction(
                    ResidualActionKind.DeleteShortcut,
                    Path: Path.Combine(commonDesktop, "StarCleanerTest.lnk"))),
                "All-users desktop shortcuts should be flagged.");
        }

        AssertTrue(
            !ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteShortcut,
                Path: Path.Combine(scopeRoot, "StarCleanerTest.lnk"))),
            "User-writable shortcut paths should not be flagged.");

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            AssertTrue(
                ResidualElevation.RequiresElevation(new ResidualAction(
                    ResidualActionKind.DeleteLeftoverDirectory,
                    Path: Path.Combine(programFiles, "StarCleanerTestResidual"))),
                "Leftover directories under Program Files should be flagged.");
        }

        AssertTrue(
            !ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteLeftoverDirectory,
                Path: Path.Combine(scopeRoot, "Programs", "StarCleanerTestResidual"))),
            "Leftover directories in ordinary user-writable locations should not be flagged.");
        AssertTrue(
            ResidualElevation.RequiresElevation(new ResidualAction(
                ResidualActionKind.DeleteLeftoverDirectory,
                Hive: RegistryHive.LocalMachine,
                View: view,
                RegistryKeyPath: uninstallKey,
                Path: Path.Combine(scopeRoot, "Programs", "StarCleanerTestResidual"))),
            "Leftover folders tied to an HKLM uninstall key should be flagged.");
        AssertTrue(!ResidualElevation.RequiresElevation(null), "No action means no elevation requirement.");
        AssertEqual(0, new ResidualDisposeResult(1, 1, 1, Array.Empty<string>()).AccessDenied);
    }

    private static void ResidualPathBoundaryTests()
    {
        using var scope = new TestScope("residual-boundary");
        var outside = Path.Combine(scope.Root, "outside");
        var victim = Path.Combine(outside, "victim");
        Directory.CreateDirectory(victim);
        var sentinel = Path.Combine(victim, "sentinel.txt");
        File.WriteAllText(sentinel, "keep");
        var link = Path.Combine(scope.Root, "junction");
        CreateJunction(link, outside);
        var viaLink = Path.Combine(link, "victim");

        AssertTrue(Directory.Exists(viaLink), "Junction fixture should resolve.");
        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(viaLink), "A path through a junction ancestor must be rejected.");
        var result = ResidualDisposer.Dispose(
            new[]
            {
                new ResidualItem(
                    ResidualKind.UninstallerMissing,
                    "Junction",
                    string.Empty,
                    viaLink,
                    viaLink,
                    viaLink,
                    new ResidualAction(ResidualActionKind.DeleteLeftoverDirectory, Path: viaLink)),
            },
            new[] { scope.Root },
            Path.Combine(scope.Root, "tasks"));
        AssertEqual(0, result.Succeeded);
        AssertEqual(1, result.Failed);
        AssertTrue(File.Exists(sentinel), "A target reached through a junction ancestor must not be deleted.");

        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(@"C:\$RECYCLE.BIN\victim"), "Recycle Bin name must be rejected case-insensitively.");
        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(@"C:\system volume information\victim"), "System Volume Information must be rejected case-insensitively.");
        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(@"C:\RECOVERY\victim"), "Recovery must be rejected case-insensitively.");

        // Shared/public profiles are not disposable app leftovers.
        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(@"C:\Users\Public"), "The Public profile root must be rejected.");
        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(@"C:\Users\Default"), "The Default profile root must be rejected.");
        var publicRoot = Environment.GetEnvironmentVariable("PUBLIC");
        if (!string.IsNullOrWhiteSpace(publicRoot))
        {
            AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(Path.Combine(publicRoot, "StarCleanerTestLeftover")), "Paths inside the Public profile must be rejected.");
        }

        var commonDocuments = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
        if (!string.IsNullOrWhiteSpace(commonDocuments))
        {
            AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(Path.Combine(commonDocuments, "StarCleanerTestLeftover")), "All-users documents must be rejected.");
        }

        AssertTrue(PathSafety.IsReparsePointOrUnderReparsePoint(link), "Junction paths must be detected.");
        AssertTrue(!PathSafety.IsReparsePointOrUnderReparsePoint(scope.Root), "An ordinary directory must not be treated as a reparse point.");
        AssertTrue(ResidualScanner.TryExtractExecutablePath(@"\\server\share\app.exe") is null, "UNC startup paths must not be inspected.");
        AssertTrue(!ResidualDisposer.IsSafeResidualDirectory(@"\\server\share\a\b"), "UNC leftover paths must be rejected.");

        // Writes must fail closed when a user-writable data folder is a junction.
        var settingsTarget = Path.Combine(outside, "settings-target");
        Directory.CreateDirectory(settingsTarget);
        var settingsLink = Path.Combine(scope.Root, "settings-junction");
        CreateJunction(settingsLink, settingsTarget);
        new SettingsStore(Path.Combine(settingsLink, "settings.json")).SaveLanguage(AppLanguage.English);
        AssertTrue(!File.Exists(Path.Combine(settingsTarget, "settings.json")), "Settings must not be written through a junction.");

        // Scheduled-task XML must not expand DTDs or external entities.
        var taskDirectory = Path.Combine(scope.Root, "tasks-dtd");
        Directory.CreateDirectory(taskDirectory);
        var externalFile = Path.Combine(outside, "external.txt");
        File.WriteAllText(externalFile, "xxe-sentinel");
        File.WriteAllText(
            Path.Combine(taskDirectory, "EvilTask"),
            "<?xml version=\"1.0\"?><!DOCTYPE Tasks [<!ENTITY xxe SYSTEM \"" + new Uri(externalFile).AbsoluteUri +
            "\">]><Tasks><Actions><Exec><Command>&xxe;</Command></Exec></Actions></Tasks>");
        AssertEqual(0, ScheduledTaskReader.ReadAll(taskDirectory).Count, "Task XML with DTD/entities must be rejected.");

        var badTask = ResidualDisposer.Dispose(
            new[]
            {
                new ResidualItem(
                    ResidualKind.ScheduledTaskTargetMissing,
                    "BadTask",
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    null,
                    new ResidualAction(
                        ResidualActionKind.DeleteScheduledTask,
                        TaskName: @"\..\EvilTask",
                        TaskFile: Path.Combine(taskDirectory, "EvilTask"))),
            },
            new[] { scope.Root },
            taskDirectory);
        AssertEqual(0, badTask.Succeeded);
        AssertEqual(1, badTask.Failed);
        AssertTrue(File.Exists(Path.Combine(taskDirectory, "EvilTask")), "A task name with parent traversal must not be deleted.");
    }

    private static async Task CleanSnapshotTests()
    {
        using var scope = new TestScope("clean-snapshot");
        var root = scope.Root;
        var env = FakeEnvironment(root);
        Directory.CreateDirectory(env.Temp);
        var now = DateTime.UtcNow;
        var old = now.AddHours(-1);
        var first = WriteAgedFile(root, Path.Combine("local", "Temp", "first.tmp"), 100, old);

        var catalog = CleanCatalog.CreateDefault(env);
        var engine = new CleanerEngine(
            catalog,
            new FakeRecycleBinService(new RecycleBinInfo(true, 0, 0), new RecycleBinEmptyResult(true, 0, 0)),
            () => now);
        var report = await engine.ScanAsync();
        var tempResult = Category(report, CleanCategoryKind.SystemTemp);
        AssertTrue(tempResult.Locations.SelectMany(location => location.Files).Any(file => PathSafety.PathsEqual(file.Path, first)),
            "The scan must record the files shown in the confirmation snapshot.");

        var snapshot = report.Categories
            .SelectMany(category => category.Locations)
            .SelectMany(location => location.Files)
            .ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        var late = WriteAgedFile(root, Path.Combine("local", "Temp", "late-after-scan.tmp"), 200, old);
        var counts = new Dictionary<CleanCategoryKind, long> { [CleanCategoryKind.SystemTemp] = tempResult.FileCount };
        var result = await engine.CleanAsync(
            new[] { CleanCategoryKind.SystemTemp },
            expectedFileCounts: counts,
            cancellationToken: default,
            expectedFiles: snapshot,
            scanTimeUtc: report.ScanTimeUtc);

        AssertTrue(!File.Exists(first), "A file in the scanned snapshot should be deleted.");
        AssertTrue(File.Exists(late), "A file added after the scan was not confirmed and must be left alone.");
        AssertEqual(1L, result.DeletedFileCount);
        AssertEqual(1L, result.SkippedFileCount);
    }

    private static bool HasTargetEnding(AppProfileDetection profile, string suffix) =>
        profile.Targets.Any(target => target.Target.Path.EndsWith(Path.DirectorySeparatorChar + suffix, StringComparison.OrdinalIgnoreCase) ||
                                     target.Target.Path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    private static void AssertNoTargetContains(AppProfileDetection profile, params string[] forbiddenSegments)
    {
        foreach (var target in profile.Targets)
        {
            foreach (var segment in forbiddenSegments)
            {
                AssertTrue(!target.Target.Path.Contains(segment, StringComparison.OrdinalIgnoreCase), $"Forbidden path segment {segment} found in target: {target.Target.Path}");
            }
        }
    }

    private static async Task DeepCleanEndToEndTests()
    {
        using var scope = new TestScope("deep-e2e");
        var root = scope.Root;
        var env = FakeEnvironment(root);
        var now = DateTime.UtcNow;
        var old = now.AddHours(-2);
        var recent = now.AddMinutes(-2);

        // Cleanable caches and logs
        var userTemp = WriteAgedFile(root, Path.Combine("local", "Temp", "old-user.tmp"), 1000, old);
        var edgeCache = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Default", "Cache", "Cache_Data", "web.bin"), 1500, old);
        var edgeSw = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Default", "Service Worker", "CacheStorage", "sw.bin"), 2000, old);
        var edgeShader = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "ShaderCache", "gpu.bin"), 3000, old);
        var edgeOldCrash = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Crashpad", "reports", "old.dmp"), 4000, old);
        var uwpWeb = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "AC", "INetCache", "web.bin"), 1200, old);
        var uwpOldTemp = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "AC", "Temp", "old.tmp"), 2200, old);
        var uwpTempState = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "TempState", "state.tmp"), 600, old);
        var thumb = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Windows", "Explorer", "thumbcache_96.db"), 111, old);
        var icon = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Windows", "Explorer", "iconcache_32.db"), 222, old);
        var werTemp = WriteAgedFile(root, Path.Combine("programdata", "Microsoft", "Windows", "WER", "Temp", "old.tmp"), 400, old);
        var oldDump = WriteAgedFile(root, Path.Combine("windows", "Minidump", "old.dmp"), 500, old);

        // User data, unrelated files and recent files that must survive
        var edgeIndexedDb = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Default", "IndexedDB", "state.bin"), 5000, old);
        var edgeLocalStorage = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Default", "Local Storage", "leveldb.bin"), 5000, old);
        var edgeCookies = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Default", "Network", "Cookies"), 5000, old);
        var edgeRecentCrash = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Edge", "User Data", "Crashpad", "reports", "new.dmp"), 800, recent);
        var uwpRecentTemp = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "AC", "Temp", "recent.tmp"), 700, recent);
        var uwpLocalState = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "LocalState", "app.db"), 9000, old);
        var uwpLocalCache = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "LocalCache", "data.bin"), 8000, old);
        var uwpSettings = WriteAgedFile(root, Path.Combine("local", "Packages", "Microsoft.WindowsStore_8wekyb3d8bbwe", "Settings", "settings.dat"), 500, old);
        var explorerLog = WriteAgedFile(root, Path.Combine("local", "Microsoft", "Windows", "Explorer", "ExplorerStartupLog.etl"), 333, old);
        var recentDump = WriteAgedFile(root, Path.Combine("windows", "Minidump", "recent.dmp"), 800, recent);

        var catalog = CleanCatalog.CreateDefault(env);
        var engine = new CleanerEngine(
            catalog,
            new FakeRecycleBinService(new RecycleBinInfo(true, 0, 0), new RecycleBinEmptyResult(true, 0, 0)));
        var report = await engine.ScanAsync();
        AssertEqual(16733L, report.TotalBytes);
        AssertEqual(12L, report.TotalItems);

        var selectedKinds = report.Categories
            .Where(category => category.Kind != CleanCategoryKind.RecycleBin)
            .Select(category => category.Kind)
            .ToList();
        var result = await engine.CleanAsync(
            selectedKinds,
            expectedFileCounts: report.Categories.ToDictionary(category => category.Kind, category => category.FileCount));

        AssertEqual(16733L, result.FreedBytes);
        AssertEqual(12L, result.DeletedFileCount);
        AssertEqual(0L, result.SkippedFileCount);
        AssertEqual(0, result.Errors.Count);
        foreach (var deleted in new[] { userTemp, edgeCache, edgeSw, edgeShader, edgeOldCrash, uwpWeb, uwpOldTemp, uwpTempState, thumb, icon, werTemp, oldDump })
        {
            AssertTrue(!File.Exists(deleted), $"Expected cache/log file to be deleted: {deleted}");
        }

        foreach (var preserved in new[] { edgeIndexedDb, edgeLocalStorage, edgeCookies, edgeRecentCrash, uwpRecentTemp, uwpLocalState, uwpLocalCache, uwpSettings, explorerLog, recentDump })
        {
            AssertTrue(File.Exists(preserved), $"User data, unrelated file or recent file must be preserved: {preserved}");
        }
    }

    private static async Task PatternTargetTests()
    {
        using var scope = new TestScope("pattern-target");
        var shared = Path.Combine(scope.Root, "shared");
        var old = DateTime.UtcNow.AddHours(-2);
        var thumb = WriteAgedFile(shared, "thumbcache_96.db", 3000, old);
        var icon = WriteAgedFile(shared, "iconcache_32.db", 2000, old);
        var upper = WriteAgedFile(shared, "THUMBCACHE_256.DB", 500, old);
        var locked = WriteAgedFile(shared, "thumbcache_locked.db", 1000, old);
        var keep = WriteAgedFile(shared, "keep-me.txt", 1500, old);
        var backup = WriteAgedFile(shared, "thumbcache_96.db.bak", 700, old);
        var nested = WriteAgedFile(Path.Combine(shared, "sub"), "thumbcache_1.db", 900, old);
        var nestedKeep = WriteAgedFile(Path.Combine(shared, "sub"), "keep.txt", 100, old);

        var target = new CleanTarget(
            "pattern-target",
            "Pattern cache",
            shared,
            shared,
            skipRecentFiles: false,
            includeFilePatterns: new[] { "thumbcache_*.db", "iconcache_*.db" },
            recursive: false);
        var category = new CleanCategory(CleanCategoryKind.AppCache, "Pattern", "Pattern", "Pattern", new[] { target });
        var catalog = new CleanCatalog(new[] { category }, CleanerEnvironment.FromMachine());
        var engine = new CleanerEngine(
            catalog,
            new FakeRecycleBinService(new RecycleBinInfo(true, 0, 0), new RecycleBinEmptyResult(true, 0, 0)));

        var report = await engine.ScanAsync();
        AssertEqual(6500L, report.TotalBytes);
        AssertEqual(4L, report.TotalItems);
        var location = report.Categories.Single().Locations.Single();
        AssertEqual(6500L, location.Bytes);
        AssertEqual(4L, location.FileCount);

        CleanResult result;
        using (var lockStream = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await engine.CleanAsync(new[] { CleanCategoryKind.AppCache });
        }

        AssertEqual(5500L, result.FreedBytes);
        AssertEqual(3L, result.DeletedFileCount);
        AssertEqual(1L, result.SkippedFileCount);
        AssertTrue(!File.Exists(thumb) && !File.Exists(icon) && !File.Exists(upper), "Allowlisted root cache files should be deleted.");
        AssertTrue(File.Exists(locked), "Locked allowlisted file must be skipped.");
        AssertTrue(File.Exists(keep), "Unrelated file in the shared folder must never be touched.");
        AssertTrue(File.Exists(backup), "File not matching the allowlist must remain.");
        AssertTrue(File.Exists(nested), "Non-recursive pattern target must not enter subfolders.");
        AssertTrue(File.Exists(nestedKeep), "Nested unrelated file must remain.");
        AssertTrue(Directory.Exists(shared) && Directory.Exists(Path.Combine(shared, "sub")), "Shared folders must not be removed.");

        AssertThrows<ArgumentException>(() => new CleanTarget("bad", "Bad", shared, shared, includeFilePatterns: new[] { "..\\thumbcache_*.db" }));
        AssertThrows<ArgumentException>(() => new CleanTarget("bad", "Bad", shared, shared, includeFilePatterns: new[] { "sub/thumbcache_*.db" }));
    }

    private static void DeepCatalogTests()
    {
        using var scope = new TestScope("deep-catalog");
        var env = FakeEnvironment(scope.Root) with { Temp = Path.Combine(scope.Root, "custom-temp") };
        Directory.CreateDirectory(env.Temp);
        Directory.CreateDirectory(Path.Combine(env.LocalAppData, "Temp"));
        Directory.CreateDirectory(Path.Combine(env.SystemRoot, "Temp"));
        Directory.CreateDirectory(Path.Combine(env.SystemRoot, "Minidump"));

        var edge = Path.Combine(env.LocalAppData, "Microsoft", "Edge", "User Data");
        CreateFile(Path.Combine(edge, "Default", "Cache", "Cache_Data", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "Service Worker", "CacheStorage", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "Service Worker", "ScriptCache", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "Media Cache", "c"), 10);
        CreateFile(Path.Combine(edge, "ShaderCache", "c"), 10);
        CreateFile(Path.Combine(edge, "DawnCache", "c"), 10);
        CreateFile(Path.Combine(edge, "Crashpad", "reports", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "IndexedDB", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "Local Storage", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "Session Storage", "c"), 10);
        CreateFile(Path.Combine(edge, "Default", "Network", "c"), 10);

        var vivaldi = Path.Combine(env.LocalAppData, "Vivaldi", "User Data");
        CreateFile(Path.Combine(vivaldi, "Default", "GPUCache", "c"), 10);

        var firefoxProfiles = Path.Combine(env.LocalAppData, "Mozilla", "Firefox", "Profiles");
        CreateFile(Path.Combine(firefoxProfiles, "abc.default", "cache2", "c"), 10);
        CreateFile(Path.Combine(firefoxProfiles, "abc.default", "startupCache", "c"), 10);
        CreateFile(Path.Combine(env.RoamingAppData, "Mozilla", "Firefox", "Crash Reports", "pending", "c"), 10);
        CreateFile(Path.Combine(env.RoamingAppData, "Mozilla", "Firefox", "Crash Reports", "submitted", "c"), 10);

        Directory.CreateDirectory(Path.Combine(env.LocalAppData, "AMD", "GLCache"));
        var explorer = Path.Combine(env.LocalAppData, "Microsoft", "Windows", "Explorer");
        CreateFile(Path.Combine(explorer, "thumbcache_96.db"), 10);
        CreateFile(Path.Combine(explorer, "iconcache_32.db"), 10);
        CreateFile(Path.Combine(explorer, "keep-me.txt"), 10);

        var packages = Path.Combine(env.LocalAppData, "Packages");
        var store = Path.Combine(packages, "Microsoft.WindowsStore_8wekyb3d8bbwe");
        CreateFile(Path.Combine(store, "AC", "INetCache", "cache.bin"), 10);
        CreateFile(Path.Combine(store, "AC", "Temp", "temp.tmp"), 10);
        CreateFile(Path.Combine(store, "TempState", "state.tmp"), 10);
        CreateFile(Path.Combine(store, "LocalState", "user.db"), 10);
        CreateFile(Path.Combine(store, "LocalCache", "app.dat"), 10);
        CreateFile(Path.Combine(store, "Settings", "settings.dat"), 10);
        CreateFile(Path.Combine(packages, "Microsoft.Sensitive_8wekyb3d8bbwe", "LocalState", "user.db"), 10);
        Directory.CreateDirectory(Path.Combine(packages, "Microsoft.Empty_8wekyb3d8bbwe", "AC", "Temp"));
        var zeroOnlyTemp = Path.Combine(packages, "Microsoft.ZeroOnly_8wekyb3d8bbwe", "AC", "Temp");
        Directory.CreateDirectory(zeroOnlyTemp);
        File.WriteAllBytes(Path.Combine(zeroOnlyTemp, "placeholder.tmp"), Array.Empty<byte>());

        Directory.CreateDirectory(Path.Combine(env.LocalAppData, "Microsoft", "Windows", "WER", "Temp"));
        Directory.CreateDirectory(Path.Combine(env.ProgramData, "Microsoft", "Windows", "WER", "Temp"));

        var catalog = CleanCatalog.CreateDefault(env);
        var all = catalog.Categories.SelectMany(category => category.Targets).ToList();
        var ids = new HashSet<string>(all.Select(target => target.Id), StringComparer.OrdinalIgnoreCase);

        AssertEqual(3, catalog.GetCategory(CleanCategoryKind.SystemTemp).Targets.Count);
        AssertTrue(ids.Contains("user-temp") && ids.Contains("local-temp") && ids.Contains("windows-temp"), "All three temp locations should be present when TEMP is custom.");
        foreach (var expected in new[]
                 {
                     "browser-edge-default-swcache", "browser-edge-default-swscripts", "browser-edge-default-mediacache",
                     "browser-edge-shared-shadercache", "browser-edge-shared-dawncache", "browser-edge-shared-crashpadreports",
                     "browser-vivaldi-default-gpucache", "browser-firefox-abc-default-cache2", "browser-firefox-abc-default-startupcache",
                     "browser-firefox-crash-pending", "browser-firefox-crash-submitted", "app-amd-gl", "app-explorer-thumbs",
                     "reports-user-temp", "reports-system-temp", "reports-minidump",
                 })
        {
            AssertTrue(ids.Contains(expected), $"Expected deep-clean target {expected}.");
        }

        AssertTrue(ids.Any(id => id.StartsWith("uwp-microsoft-windowsstore-", StringComparison.Ordinal) && id.EndsWith("-inetcache", StringComparison.Ordinal)), "Store INetCache target missing.");
        AssertTrue(ids.Any(id => id.StartsWith("uwp-microsoft-windowsstore-", StringComparison.Ordinal) && id.EndsWith("-actemp", StringComparison.Ordinal)), "Store AC Temp target missing.");
        AssertTrue(ids.Any(id => id.StartsWith("uwp-microsoft-windowsstore-", StringComparison.Ordinal) && id.EndsWith("-tempstate", StringComparison.Ordinal)), "Store TempState target missing.");
        AssertTrue(!ids.Any(id => id.Contains("sensitive", StringComparison.OrdinalIgnoreCase)), "Packages without eligible cache folders must not be included.");
        AssertTrue(!ids.Any(id => id.Contains("empty", StringComparison.OrdinalIgnoreCase)), "Packages with empty cache folders must not be included.");
        AssertTrue(!ids.Any(id => id.Contains("zeroonly", StringComparison.OrdinalIgnoreCase)), "Packages with only zero-byte placeholders must not be included.");

        var forbiddenSegments = new[] { "\\LocalState", "\\LocalCache", "\\RoamingState", "\\Settings", "\\IndexedDB", "\\Local Storage", "\\Session Storage", "\\Network" };
        foreach (var target in all)
        {
            AssertTrue(!forbiddenSegments.Any(segment => target.Path.Contains(segment, StringComparison.OrdinalIgnoreCase)), $"User data folder must never be targeted: {target.Path}");
            AssertTrue(PathSafety.IsSafeCleanupRoot(target.Path, env), $"Deep target must pass safety validation: {target.Path}");
        }

        var explorerTarget = all.Single(target => target.Id == "app-explorer-thumbs");
        AssertTrue(explorerTarget.HasFilePatterns && !explorerTarget.Recursive, "Explorer cache must be a non-recursive pattern target.");
        AssertTrue(explorerTarget.IncludeFilePatterns.Contains("thumbcache_*.db") && explorerTarget.IncludeFilePatterns.Contains("iconcache_*.db"), "Explorer pattern allowlist missing.");
        AssertTrue(all.Single(target => target.Id.EndsWith("-inetcache", StringComparison.Ordinal) && target.Id.StartsWith("uwp-", StringComparison.Ordinal)).SkipRecentFiles == false, "UWP web cache should not use temp grace period.");
        AssertTrue(all.Single(target => target.Id.EndsWith("-actemp", StringComparison.Ordinal) && target.Id.StartsWith("uwp-", StringComparison.Ordinal)).SkipRecentFiles, "UWP AC Temp must protect recent files.");
        AssertEqual(all.Count, all.Select(target => target.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    private static void WindowsSupportTests()
    {
        AssertTrue(!WindowsSupport.SupportsStorageSense(14393), "Windows 10 1607 should not expose Storage Sense settings.");
        AssertTrue(!WindowsSupport.SupportsStorageSense(WindowsSupport.StorageSenseMinimumBuild - 1), "Builds below 15063 are unsupported.");
        AssertTrue(WindowsSupport.SupportsStorageSense(15063), "Windows 10 1703 introduced Storage Sense.");
        AssertTrue(WindowsSupport.SupportsStorageSense(19045), "Windows 10 22H2 should be supported.");
        AssertTrue(WindowsSupport.SupportsStorageSense(22000), "Windows 11 21H2 should be supported.");
        AssertTrue(!WindowsSupport.SupportsStorageSense(17763, true), "Windows Server should use disk cleanup instead of Storage Sense.");
        AssertTrue(!WindowsSupport.SupportsStorageSense(22000, true), "Windows Server 2025 should not expose consumer Storage Sense.");
        AssertTrue(WindowsSupport.IsStorageSenseSupported == WindowsSupport.SupportsStorageSense(Environment.OSVersion.Version.Build, WindowsSupport.IsWindowsServer), "Current host availability must match the detected build and SKU.");
    }

    private static void LocalizationTests()
    {
        var chineseKeys = Localization.KeysFor(AppLanguage.Chinese);
        var englishKeys = Localization.KeysFor(AppLanguage.English);
        AssertTrue(chineseKeys.Count >= 200, "Expected at least 200 localization keys.");
        AssertEqual(chineseKeys.Count, englishKeys.Count);
        AssertTrue(chineseKeys.OrderBy(key => key, StringComparer.Ordinal).SequenceEqual(englishKeys.OrderBy(key => key, StringComparer.Ordinal)), "Chinese and English key sets must match.");

        try
        {
            Localization.Current.SetLanguage(AppLanguage.English);
            AssertEqual("StarCleaner", Localization.Get("AppName"));
            AssertEqual("en-US", Localization.Current.CultureName);
            AssertEqual("2 categories found", Localization.Format("SummaryFound", 2));
            foreach (var key in englishKeys)
            {
                AssertTrue(!string.IsNullOrWhiteSpace(Localization.Current[key]), $"Empty English value for {key}");
            }

            Localization.Current.SetLanguage(AppLanguage.Chinese);
            AssertEqual("星辰清理", Localization.Get("AppName"));
            AssertEqual("zh-CN", Localization.Current.CultureName);
            AssertEqual("发现 2 类垃圾", Localization.Format("SummaryFound", 2));
            foreach (var key in chineseKeys)
            {
                AssertTrue(!string.IsNullOrWhiteSpace(Localization.Current[key]), $"Empty Chinese value for {key}");
            }
        }
        finally
        {
            Localization.Current.SetLanguage(AppLanguage.Chinese);
        }
    }

    private static async Task CatalogLanguageTests()
    {
        using var scope = new TestScope("catalog-language");
        var env = FakeEnvironment(scope.Root);
        Directory.CreateDirectory(env.Temp);
        Directory.CreateDirectory(Path.Combine(env.SystemRoot, "Temp"));

        try
        {
            Localization.Current.SetLanguage(AppLanguage.English);
            var catalog = CleanCatalog.CreateDefault(env);
            AssertEqual("Temporary Files", catalog.GetCategory(CleanCategoryKind.SystemTemp).Title);
            AssertEqual("User temp files", catalog.GetCategory(CleanCategoryKind.SystemTemp).Targets.Single(target => target.Id == "user-temp").Name);
            AssertEqual("Recycle Bin", catalog.GetCategory(CleanCategoryKind.RecycleBin).Title);

            var engine = new CleanerEngine(
                catalog,
                new FakeRecycleBinService(new RecycleBinInfo(true, 0, 0), new RecycleBinEmptyResult(true, 0, 0)));
            var messages = new List<ScanProgress>();
            await engine.ScanAsync(new SynchronousProgress<ScanProgress>(messages.Add));

            AssertTrue(messages.Count > 0, "English scan should report progress.");
            AssertTrue(messages.Any(message => message.Message.StartsWith("Checking Temporary Files", StringComparison.Ordinal)), "English target progress was expected.");
            AssertTrue(messages.Any(message => message.Message.Contains("Recycle Bin", StringComparison.Ordinal)), "English recycle bin messages were expected.");
            AssertTrue(messages.All(message => !message.Message.Any(character => character >= 0x4E00 && character <= 0x9FFF)), "English scan messages must not contain Chinese text.");

            Localization.Current.SetLanguage(AppLanguage.Chinese);
            var chineseCatalog = CleanCatalog.CreateDefault(env);
            AssertEqual("系统临时文件", chineseCatalog.GetCategory(CleanCategoryKind.SystemTemp).Title);
            AssertEqual("用户临时文件", chineseCatalog.GetCategory(CleanCategoryKind.SystemTemp).Targets.Single(target => target.Id == "user-temp").Name);
        }
        finally
        {
            Localization.Current.SetLanguage(AppLanguage.Chinese);
        }
    }

    private static void SettingsStoreTests()
    {
        using var scope = new TestScope("settings");
        var path = Path.Combine(scope.Root, "data", "settings.json");
        var store = new SettingsStore(path);
        AssertEqual(AppLanguage.Chinese, store.LoadLanguage());

        store.SaveLanguage(AppLanguage.English);
        AssertEqual(AppLanguage.English, store.LoadLanguage());
        AssertTrue(File.ReadAllText(path).Contains("en-US", StringComparison.Ordinal), "Settings should persist en-US.");

        store.SaveLanguage(AppLanguage.Chinese);
        AssertEqual(AppLanguage.Chinese, store.LoadLanguage());

        File.WriteAllText(path, "{ not valid json");
        AssertEqual(AppLanguage.Chinese, store.LoadLanguage());
        File.WriteAllText(path, new string(' ', 1024 * 1024 + 16));
        AssertEqual(AppLanguage.Chinese, store.LoadLanguage());
        AssertEqual(0, store.LoadAppDataDirectories().Count);
        store.SaveLanguage(AppLanguage.English);
        AssertEqual(AppLanguage.English, store.LoadLanguage());
    }

    private static Func<Task> Sync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };

    private static CleanerEnvironment FakeEnvironment(string root)
    {
        var local = Path.Combine(root, "local");
        return new CleanerEnvironment(
            UserProfile: Path.Combine(root, "user"),
            LocalAppData: local,
            RoamingAppData: Path.Combine(root, "roaming"),
            Temp: Path.Combine(local, "Temp"),
            SystemRoot: Path.Combine(root, "windows"),
            ProgramData: Path.Combine(root, "programdata"));
    }

    private static CategoryScanResult Category(ScanReport report, CleanCategoryKind kind) =>
        report.Categories.Single(category => category.Kind == kind);

    private static void MarkSandbox(string sandbox)
    {
        Directory.CreateDirectory(sandbox);
        var marker = Path.Combine(sandbox, CleanCatalog.SandboxMarkerFileName);
        if (!File.Exists(marker))
        {
            File.WriteAllText(marker, "StarCleaner sandbox marker\n");
        }
    }

    private static void CreateFile(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private static string WriteAgedFile(
        string root,
        string relativePath,
        int size,
        DateTime timestampUtc,
        bool readOnly = false,
        DateTime? overrideCreationTimeUtc = null)
    {
        var fullPath = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, Enumerable.Repeat((byte)0x5A, size).ToArray());
        File.SetCreationTimeUtc(fullPath, overrideCreationTimeUtc ?? timestampUtc);
        File.SetLastWriteTimeUtc(fullPath, timestampUtc);
        File.SetLastAccessTimeUtc(fullPath, timestampUtc);
        if (readOnly)
        {
            File.SetAttributes(fullPath, File.GetAttributes(fullPath) | FileAttributes.ReadOnly);
        }

        return fullPath;
    }

    private static void CreateTestShortcut(string shortcutPath, string targetPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is unavailable.");
        object? shell = null;
        object? shortcut = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember(
                "CreateShortcut",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });
            shortcut!.GetType().InvokeMember(
                "TargetPath",
                System.Reflection.BindingFlags.SetProperty,
                null,
                shortcut,
                new object[] { targetPath });
            shortcut.GetType().InvokeMember(
                "Save",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                shortcut,
                null);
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

    private static void CreateJunction(string linkPath, string targetPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        var startInfo = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"";

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start cmd.exe to create a junction.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(10_000);
        if (process.ExitCode != 0 || !Directory.Exists(linkPath))
        {
            throw new InvalidOperationException($"Failed to create junction (exit {process.ExitCode}): {output} {error}");
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{message ?? "Values differ."} Expected: {expected}; Actual: {actual}");
        }
    }

    private static void AssertEqual(double expected, double actual, double tolerance)
    {
        if (Math.Abs(expected - actual) > tolerance)
        {
            throw new InvalidOperationException($"Values differ. Expected: {expected}; Actual: {actual}; Tolerance: {tolerance}");
        }
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void AssertContains(string expectedSubstring, string actual)
    {
        if (!actual.Contains(expectedSubstring, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Expected '{actual}' to contain '{expectedSubstring}'.");
        }
    }

    private static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name} to be thrown.");
    }

    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SynchronousProgress(Action<T> handler)
        {
            _handler = handler;
        }

        public void Report(T value) => _handler(value);
    }

    private sealed class FakeRecycleBinService : IRecycleBinService
    {
        private readonly RecycleBinInfo _info;
        private readonly RecycleBinEmptyResult _emptyResult;

        public FakeRecycleBinService(RecycleBinInfo info, RecycleBinEmptyResult emptyResult)
        {
            _info = info;
            _emptyResult = emptyResult;
        }

        public RecycleBinInfo Query() => _info;

        public RecycleBinEmptyResult Empty() => _emptyResult;
    }

    private sealed class TestScope : IDisposable
    {
        public TestScope(string name)
        {
            var baseDirectory = Environment.GetEnvironmentVariable("STARCLEANER_TEST_ROOT");
            if (string.IsNullOrWhiteSpace(baseDirectory))
            {
                baseDirectory = Path.Combine(Path.GetTempPath(), "StarCleanerTests");
            }

            Root = Path.Combine(baseDirectory, $"{name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                DeleteTreeSafe(Root);
            }
            catch
            {
                // Best-effort cleanup of test fixtures only.
            }
        }

        private static void DeleteTreeSafe(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (var entry in Directory.GetFileSystemEntries(path))
            {
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(entry);
                }
                catch
                {
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    try
                    {
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            Directory.Delete(entry, recursive: false);
                        }
                        else
                        {
                            File.Delete(entry);
                        }
                    }
                    catch
                    {
                        // Ignore links that were already removed.
                    }
                }
                else if ((attributes & FileAttributes.Directory) != 0)
                {
                    DeleteTreeSafe(entry);
                }
                else
                {
                    try
                    {
                        File.SetAttributes(entry, FileAttributes.Normal);
                        File.Delete(entry);
                    }
                    catch
                    {
                        // Ignore files that are already removed.
                    }
                }
            }

            Directory.Delete(path, recursive: false);
        }
    }
}
