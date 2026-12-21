using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace StarCleaner.Launcher
{
    /// <summary>
    /// Single-file bootstrap for StarCleaner. The portable application payload
    /// is embedded as a zip resource and extracted once beside the executable
    /// (or LocalAppData as fallback) before starting the real StarCleaner.exe.
    /// The launcher manifest requires administrator rights, and the extracted
    /// application also requests elevation, so all operations run elevated.
    /// </summary>
    internal static class Program
    {
        private const string PayloadResourceName = "StarCleanerPayload.zip";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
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
                foreach (var runtimeRoot in runtimeCandidates)
                {
                    try
                    {
                        Directory.CreateDirectory(runtimeRoot);
                        HideDirectory(runtimeRoot);
                        var versionRoot = Path.Combine(runtimeRoot, versionName);
                        var appDirectory = Path.Combine(versionRoot, "StarCleaner");
                        var appPath = Path.Combine(appDirectory, "StarCleaner.exe");
                        var markerPath = Path.Combine(versionRoot, ".ready");

                        if (!File.Exists(appPath) || !File.Exists(markerPath))
                        {
                            ExtractPayload(assembly, runtimeRoot, versionRoot, appDirectory, appPath, markerPath);
                        }

                        CleanupOldVersions(runtimeRoot, versionName);
                        var startInfo = new ProcessStartInfo
                        {
                            FileName = appPath,
                            WorkingDirectory = appDirectory,
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Normal,
                            Arguments = BuildArguments(args),
                        };
                        Process.Start(startInfo);
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                    }
                }

                throw new InvalidOperationException("Unable to prepare the application runtime directory.", lastError);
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

                ZipFile.ExtractToDirectory(tempZip, tempDirectory);
                var extractedApp = Path.Combine(tempDirectory, "StarCleaner", "StarCleaner.exe");
                if (!File.Exists(extractedApp))
                {
                    throw new InvalidOperationException("Embedded application payload is incomplete.");
                }

                for (var attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        if (Directory.Exists(versionRoot))
                        {
                            Directory.Delete(versionRoot, true);
                        }

                        Directory.Move(tempDirectory, versionRoot);
                        File.WriteAllText(markerPath, "ready");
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
                    if (string.Equals(name, currentVersion, StringComparison.OrdinalIgnoreCase))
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
