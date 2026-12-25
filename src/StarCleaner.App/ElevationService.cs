using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace StarCleaner.App;

/// <summary>
/// Process-elevation helpers for residual disposal. The application manifest
/// uses asInvoker for fast normal startup; a UAC prompt is only shown after the
/// user explicitly clicks "restart as administrator" in the residual check.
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

    public static bool TryRestartElevated(out bool cancelled, out string? error, string? openPageArgument = null)
    {
        cancelled = false;
        error = null;

        try
        {
            var executable = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                             ?? System.Reflection.Assembly.GetEntryAssembly()?.Location;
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
                WindowStyle = ProcessWindowStyle.Normal,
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
            var forwarded = new List<string>();
            for (var index = first; index < arguments.Length; index++)
            {
                var argument = arguments[index];
                if (argument.Equals("--open-leftovers", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("--open-apps", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("--elevated-restart", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                forwarded.Add(argument);
            }

            if (!string.IsNullOrWhiteSpace(openPageArgument))
            {
                forwarded.Add(openPageArgument);
            }

            forwarded.Add("--elevated-restart");
            startInfo.Arguments = string.Join(" ", forwarded.Select(QuoteArgument));
            var elevatedProcess = Process.Start(startInfo);
            if (elevatedProcess != null)
            {
                // Let the new elevated process take foreground after the UAC
                // transition instead of staying behind/minimized.
                AllowSetForegroundWindow(elevatedProcess.Id);
            }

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

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    private static string QuoteArgument(string argument)
    {
        if (string.IsNullOrEmpty(argument))
        {
            return "\"\"";
        }

        if (argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
        {
            return argument;
        }

        var builder = new System.Text.StringBuilder();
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
