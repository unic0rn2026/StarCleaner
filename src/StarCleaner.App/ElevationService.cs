using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace StarCleaner.App;

/// <summary>
/// Process-elevation helpers retained for compatibility. The application now
/// requests administrator rights in its manifest, so IsElevated() is normally
/// true at startup and the on-demand restart prompt is not shown.
/// </summary>
internal static class ElevationService
{
    private const int ErrorCancelled = 1223;

    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryRestartElevated(out bool cancelled, out string? error)
    {
        cancelled = false;
        error = null;

        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable))
            {
                error = "cannot resolve the current executable path";
                return false;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            };

            // Preserve --sandbox and the optional post-elevation page switch.
            // When hosted by "dotnet app.dll", the first argument is the assembly
            // path and must be passed through as well.
            var arguments = Environment.GetCommandLineArgs();
            var first = Path.GetFileNameWithoutExtension(executable)
                .Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                ? 0
                : 1;
            for (var index = first; index < arguments.Length; index++)
            {
                startInfo.ArgumentList.Add(arguments[index]);
            }

            Process.Start(startInfo);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            cancelled = true;
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
