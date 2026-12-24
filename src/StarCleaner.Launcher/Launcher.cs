using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("StarCleaner")]
[assembly: AssemblyProduct("StarCleaner")]
[assembly: AssemblyVersion("2.4.8.0")]
[assembly: AssemblyFileVersion("2.4.8.0")]
[assembly: AssemblyInformationalVersion("2.4.8")]

namespace StarCleaner.Launcher
{
    /// <summary>
    /// Single-file bootstrap for StarCleaner. The portable application payload
    /// is embedded as a zip resource and extracted once beside the executable
    /// (or LocalAppData as fallback) before starting the real StarCleaner.exe.
    /// Both the launcher and inner application use asInvoker by default so normal
    /// startup is fast and needs no UAC; residual actions that need admin use the
    /// application's explicit restart-as-administrator flow.
    /// </summary>
    internal static class Program
    {
        private const string PayloadResourceName = "StarCleanerPayload.zip";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length >= 3 && string.Equals(args[0], "--apply-update", StringComparison.OrdinalIgnoreCase))
            {
                return ApplyUpdate(args);
            }

            try
            {
                CleanupUpdateCache();
                var assembly = Assembly.GetExecutingAssembly();
                var payloadHash = ComputeResourceHash(assembly, PayloadResourceName);
                var versionName = payloadHash.Substring(0, 16);
                var launcherDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                var runtimeCandidates = new[]
                {
                    Path.Combine(launcherDirectory, "StarCleaner.runtime"),
                    Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "StarCleaner",
                        "runtime"),
                };

                Exception lastError = null;
                string readyAppDirectory = null;
                string readyAppPath = null;
                foreach (var runtimeRoot in runtimeCandidates)
                {
                    try
                    {
                        if (HasReparsePointOnPath(runtimeRoot))
                        {
                            throw new IOException("Runtime directory must not use reparse points.");
                        }

                        Directory.CreateDirectory(runtimeRoot);
                        if (HasReparsePointOnPath(runtimeRoot))
                        {
                            throw new IOException("Runtime directory must not use reparse points.");
                        }

                        HideDirectory(runtimeRoot);
                        var versionRoot = Path.Combine(runtimeRoot, versionName);
                        var appDirectory = Path.Combine(versionRoot, "StarCleaner");
                        var appPath = Path.Combine(appDirectory, "StarCleaner.exe");
                        var markerPath = Path.Combine(versionRoot, ".ready");
                        if (HasReparsePointOnPath(versionRoot))
                        {
                            throw new IOException("Runtime version directory must not use reparse points.");
                        }

                        if (!File.Exists(appPath) || !File.Exists(markerPath) ||
                            !RuntimeMatchesPayload(assembly, appDirectory))
                        {
                            ExtractPayload(assembly, runtimeRoot, versionRoot, appDirectory, appPath, markerPath);
                        }

                        CleanupOldVersions(runtimeRoot, versionName);
                        readyAppDirectory = appDirectory;
                        readyAppPath = appPath;
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                    }
                }

                if (readyAppPath == null)
                {
                    throw new InvalidOperationException("Unable to prepare the application runtime directory.", lastError);
                }

                // Host the inner WPF application in a separate AppDomain inside
                // this process instead of spawning a second process. This avoids
                // a second process-creation/AV scan on every start while keeping
                // the launcher and inner assemblies isolated.
                Environment.SetEnvironmentVariable(
                    "STARCLEANER_LAUNCHER_PATH",
                    Assembly.GetExecutingAssembly().Location,
                    EnvironmentVariableTarget.Process);
                return RunInnerApplication(readyAppDirectory, readyAppPath, args);
            }
            catch (Exception ex)
            {
                try
                {
                    Console.Error.WriteLine(ex.ToString());
                    if (Environment.GetEnvironmentVariable("STARCLEANER_LAUNCHER_NO_DIALOG") != "1")
                    {
                        MessageBox.Show(
                            "星辰清理启动失败：\r\n" + ex.Message,
                            "星辰清理",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                }
                catch
                {
                    // There is no useful recovery if even the error dialog fails.
                }

                return 1;
            }
        }

        private static int ApplyUpdate(string[] args)
        {
            try
            {
                var targetPath = Path.GetFullPath(args[1]);
                if (HasReparsePointOnPath(targetPath))
                {
                    throw new InvalidOperationException("Update target must be a local path without reparse points.");
                }

                if (!string.Equals(Path.GetFileName(targetPath), "StarCleaner.exe", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Update target must be StarCleaner.exe.");
                }

                if (!File.Exists(targetPath))
                {
                    throw new FileNotFoundException("Target launcher was not found.", targetPath);
                }

                var targetVersion = FileVersionInfo.GetVersionInfo(targetPath);
                if (!string.Equals(targetVersion.ProductName, "StarCleaner", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Update target is not a StarCleaner launcher.");
                }

                int previousProcessId;
                if (int.TryParse(args[2], out previousProcessId))
                {
                    try
                    {
                        var previous = Process.GetProcessById(previousProcessId);
                        if (string.Equals(previous.ProcessName, "StarCleaner", StringComparison.OrdinalIgnoreCase))
                        {
                            previous.WaitForExit(30000);
                        }
                    }
                    catch
                    {
                        // The previous process may already have exited.
                    }
                }

                var sourcePath = Assembly.GetExecutingAssembly().Location;
                var copied = false;
                Exception lastCopyError = null;
                if (!string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    for (var attempt = 0; attempt < 20; attempt++)
                    {
                        try
                        {
                            File.Copy(sourcePath, targetPath, true);
                            copied = true;
                            break;
                        }
                        catch (Exception ex)
                        {
                            lastCopyError = ex;
                            Thread.Sleep(500);
                        }
                    }
                }
                else
                {
                    copied = true;
                }

                if (!copied)
                {
                    throw new IOException("无法替换原程序文件，可能被占用或没有写入权限。", lastCopyError);
                }

                var remaining = new string[Math.Max(0, args.Length - 3)];
                if (remaining.Length > 0)
                {
                    Array.Copy(args, 3, remaining, 0, remaining.Length);
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = targetPath,
                    WorkingDirectory = Path.GetDirectoryName(targetPath) ?? string.Empty,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Normal,
                    Arguments = BuildArguments(remaining),
                };
                Process.Start(startInfo);
                return 0;
            }
            catch (Exception ex)
            {
                try
                {
                    if (Environment.GetEnvironmentVariable("STARCLEANER_LAUNCHER_NO_DIALOG") != "1")
                    {
                        MessageBox.Show(
                            "星辰清理升级失败：\r\n" + ex.Message,
                            "星辰清理",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                }
                catch
                {
                }

                return 1;
            }
        }

        private static void CleanupUpdateCache()
        {
            try
            {
                var directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "StarCleaner",
                    "updates");
                if (HasReparsePointOnPath(directory) || !Directory.Exists(directory))
                {
                    return;
                }

                // Only remove files this updater creates; never wipe an arbitrary
                // directory that was redirected here through a junction/symlink.
                foreach (var pattern in new[] { "StarCleaner-*.exe", "StarCleaner-*.exe.download" })
                {
                    foreach (var file in Directory.GetFiles(directory, pattern))
                    {
                        try
                        {
                            if (!HasReparsePointOnPath(file))
                            {
                                File.Delete(file);
                            }
                        }
                        catch
                        {
                            // The downloaded updater may still be exiting.
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static string ComputeResourceHash(Assembly assembly, string resourceName)
        {
            using (var stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("Embedded application payload is missing.");
                }

                using (var sha = SHA256.Create())
                {
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
                }
            }
        }

        private static void ExtractPayload(
            Assembly assembly,
            string runtimeRoot,
            string versionRoot,
            string appDirectory,
            string appPath,
            string markerPath)
        {
            if (HasReparsePointOnPath(runtimeRoot) ||
                HasReparsePointOnPath(versionRoot) ||
                HasReparsePointOnPath(markerPath))
            {
                throw new IOException("Runtime directory must not use reparse points.");
            }

            Directory.CreateDirectory(runtimeRoot);
            var tempId = Guid.NewGuid().ToString("N");
            var tempZip = Path.Combine(runtimeRoot, "payload-" + tempId + ".zip");
            var tempDirectory = Path.Combine(runtimeRoot, "extract-" + tempId);

            try
            {
                using (var input = assembly.GetManifestResourceStream(PayloadResourceName))
                using (var output = File.Create(tempZip))
                {
                    if (input == null)
                    {
                        throw new InvalidOperationException("Embedded application payload is missing.");
                    }

                    input.CopyTo(output);
                }

                ExtractPayloadZip(tempZip, tempDirectory);
                var extractedDirectory = Path.Combine(tempDirectory, "StarCleaner");
                var extractedApp = Path.Combine(extractedDirectory, "StarCleaner.exe");
                if (!File.Exists(extractedApp) || !RuntimeMatchesPayload(assembly, extractedDirectory))
                {
                    throw new InvalidOperationException("Embedded application payload is incomplete.");
                }

                for (var attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        if (Directory.Exists(versionRoot))
                        {
                            if (HasReparsePointOnPath(versionRoot))
                            {
                                throw new IOException("Runtime version directory must not use reparse points.");
                            }

                            Directory.Delete(versionRoot, true);
                        }

                        Directory.Move(tempDirectory, versionRoot);
                        File.WriteAllText(markerPath, PayloadResourceName);
                        break;
                    }
                    catch (IOException)
                    {
                        if (attempt >= 9)
                        {
                            throw;
                        }

                        // Another instance may be finishing the same one-time extraction.
                        Thread.Sleep(250);
                        if (File.Exists(appPath) && File.Exists(markerPath))
                        {
                            break;
                        }
                    }
                }

                if (!File.Exists(appPath))
                {
                    throw new IOException("Unable to prepare the application runtime directory.");
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempZip))
                    {
                        File.Delete(tempZip);
                    }
                }
                catch
                {
                }

                try
                {
                    if (Directory.Exists(tempDirectory))
                    {
                        Directory.Delete(tempDirectory, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static void HideDirectory(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.Hidden) == 0)
                {
                    File.SetAttributes(path, attributes | FileAttributes.Hidden);
                }
            }
            catch
            {
            }
        }

        private static void CleanupOldVersions(string runtimeRoot, string currentVersion)
        {
            try
            {
                foreach (var directory in Directory.GetDirectories(runtimeRoot))
                {
                    var name = Path.GetFileName(directory);
                    if (!IsPayloadVersionName(name) ||
                        string.Equals(name, currentVersion, StringComparison.OrdinalIgnoreCase) ||
                        HasReparsePointOnPath(directory))
                    {
                        continue;
                    }

                    try
                    {
                        Directory.Delete(directory, true);
                    }
                    catch
                    {
                        // A previous version may still be running.
                    }
                }
            }
            catch
            {
            }
        }

        private static bool IsPayloadVersionName(string name)
        {
            if (name.Length != 16)
            {
                return false;
            }

            foreach (var character in name)
            {
                if (!Uri.IsHexDigit(character))
                {
                    return false;
                }
            }

            return true;
        }

        private static void ExtractPayloadZip(string zipPath, string destinationDirectory)
        {
            var root = Path.GetFullPath(destinationDirectory);
            var appDirectory = Path.Combine(root, "StarCleaner");
            var appPrefix = Path.GetFullPath(appDirectory) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(appDirectory);
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (name.EndsWith("/", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!name.StartsWith("StarCleaner/", StringComparison.Ordinal))
                    {
                        throw new InvalidDataException("Unexpected payload entry.");
                    }

                    var relative = name.Substring("StarCleaner/".Length);
                    if (relative.Length == 0)
                    {
                        continue;
                    }

                    var target = Path.GetFullPath(Path.Combine(
                        appDirectory,
                        relative.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(appPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("Payload entry escapes the runtime directory.");
                    }

                    var parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrWhiteSpace(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    entry.ExtractToFile(target, overwrite: false);
                }
            }
        }

        private static bool RuntimeMatchesPayload(Assembly assembly, string appDirectory)
        {
            try
            {
                if (!Directory.Exists(appDirectory) || HasReparsePointOnPath(appDirectory))
                {
                    return false;
                }

                var appRoot = Path.GetFullPath(appDirectory);
                var appPrefix = appRoot + Path.DirectorySeparatorChar;
                using (var input = assembly.GetManifestResourceStream(PayloadResourceName))
                {
                    if (input == null)
                    {
                        return false;
                    }

                    using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
                    {
                        var fileCount = 0;
                        foreach (var entry in archive.Entries)
                        {
                            var name = entry.FullName.Replace('\\', '/');
                            if (name.EndsWith("/", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            if (!name.StartsWith("StarCleaner/", StringComparison.Ordinal))
                            {
                                return false;
                            }

                            var relative = name.Substring("StarCleaner/".Length);
                            if (relative.Length == 0)
                            {
                                continue;
                            }

                            var target = Path.GetFullPath(Path.Combine(
                                appRoot,
                                relative.Replace('/', Path.DirectorySeparatorChar)));
                            if (!target.StartsWith(appPrefix, StringComparison.OrdinalIgnoreCase) ||
                                !File.Exists(target) ||
                                HasReparsePointOnPath(target))
                            {
                                return false;
                            }

                            string expectedHash;
                            using (var expectedStream = entry.Open())
                            {
                                expectedHash = ComputeStreamHash(expectedStream);
                            }

                            string actualHash;
                            using (var actualStream = File.OpenRead(target))
                            {
                                actualHash = ComputeStreamHash(actualStream);
                            }

                            if (!expectedHash.Equals(actualHash, StringComparison.OrdinalIgnoreCase))
                            {
                                return false;
                            }

                            fileCount++;
                        }

                        return fileCount > 0;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ComputeStreamHash(Stream stream)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
            }
        }

        private static bool HasReparsePointOnPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return true;
            }

            string current;
            try
            {
                current = Path.GetFullPath(path);
            }
            catch
            {
                return true;
            }

            if (current.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return true;
            }

            while (!string.IsNullOrWhiteSpace(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }
                catch (FileNotFoundException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch
                {
                    return true;
                }

                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrWhiteSpace(parent) ||
                    string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                current = parent;
            }

            return false;
        }

        private static string _runtimeDirectory;
        private static bool _runtimeResolverInstalled;

        private static Assembly ResolveRuntimeAssembly(object sender, ResolveEventArgs eventArgs)
        {
            try
            {
                var assemblyName = new AssemblyName(eventArgs.Name).Name;
                var path = Path.Combine(_runtimeDirectory, assemblyName + ".dll");
                if (File.Exists(path))
                {
                    return Assembly.Load(File.ReadAllBytes(path));
                }
            }
            catch
            {
                // Fall back to the default probing rules.
            }

            return null;
        }

        private static int RunInnerApplication(string appDirectory, string appPath, string[] args)
        {
            var previousDirectory = Environment.CurrentDirectory;
            try
            {
                Environment.CurrentDirectory = appDirectory;
                _runtimeDirectory = appDirectory;
                if (!_runtimeResolverInstalled)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += ResolveRuntimeAssembly;
                    _runtimeResolverInstalled = true;
                }

                // Load from bytes instead of AppDomain.ExecuteAssembly/LoadFrom.
                // ExecuteAssembly treats some local Unicode/Desktop paths as remote
                // and throws FileLoadException on .NET Framework unless
                // loadFromRemoteSources is enabled in a separate config file.
                // The files were already verified against the embedded payload hash.
                var runtimeAssembly = Assembly.Load(File.ReadAllBytes(appPath));
                var entryPoint = runtimeAssembly.EntryPoint;
                if (entryPoint == null)
                {
                    throw new InvalidOperationException("Embedded application entry point is missing.");
                }

                try
                {
                    var parameters = entryPoint.GetParameters();
                    var invokeArgs = parameters.Length == 0 ? null : new object[] { args ?? new string[0] };
                    var result = entryPoint.Invoke(null, invokeArgs);
                    return result is int ? (int)result : 0;
                }
                catch (TargetInvocationException ex)
                {
                    if (ex.InnerException != null)
                    {
                        throw ex.InnerException;
                    }

                    throw;
                }
            }
            finally
            {
                try
                {
                    Environment.CurrentDirectory = previousDirectory;
                }
                catch
                {
                    // The process is usually exiting; restoring cwd is best effort.
                }
            }
        }

        private static string BuildArguments(string[] args)
        {
            var builder = new StringBuilder();
            foreach (var argument in args)
            {
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(QuoteArgument(argument ?? string.Empty));
            }

            return builder.ToString();
        }

        private static string QuoteArgument(string argument)
        {
            if (argument.Length == 0)
            {
                return "\"\"";
            }

            if (argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
            {
                return argument;
            }

            var builder = new StringBuilder();
            builder.Append('"');
            var backslashes = 0;
            foreach (var character in argument)
            {
                if (character == '\\')
                {
                    backslashes++;
                }
                else if (character == '"')
                {
                    builder.Append('\\', backslashes * 2 + 1);
                    builder.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        builder.Append('\\', backslashes);
                        backslashes = 0;
                    }

                    builder.Append(character);
                }
            }

            if (backslashes > 0)
            {
                builder.Append('\\', backslashes * 2);
            }

            builder.Append('"');
            return builder.ToString();
        }
    }
}
