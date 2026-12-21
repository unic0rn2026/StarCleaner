using System.IO;
using StarCleaner.Core;

namespace StarCleaner.App;

internal sealed class StartupOptions
{
    private StartupOptions(string? sandboxRoot, bool openLeftovers)
    {
        SandboxRoot = sandboxRoot;
        OpenLeftovers = openLeftovers;
    }

    public static string Usage => Localization.Get("StartupUsage");

    public string? SandboxRoot { get; }

    /// <summary>Opened by the "restart as administrator" handoff after UAC.</summary>
    public bool OpenLeftovers { get; }

    public static StartupOptions Parse(string[] args)
    {
        string? sandboxRoot = null;
        var openLeftovers = false;
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument.Equals("--sandbox", StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]) || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException(Localization.Get("CliSandboxMissing"));
                }

                sandboxRoot = Path.GetFullPath(args[++index]);
            }
            else if (argument.StartsWith("--sandbox=", StringComparison.OrdinalIgnoreCase))
            {
                var value = argument["--sandbox=".Length..];
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new ArgumentException(Localization.Get("CliSandboxMissing"));
                }

                sandboxRoot = Path.GetFullPath(value);
            }
            else if (argument.Equals("--open-leftovers", StringComparison.OrdinalIgnoreCase))
            {
                openLeftovers = true;
            }
            else if (argument.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                     argument.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                     argument.Equals("/?", StringComparison.Ordinal))
            {
                throw new ArgumentException(Localization.Get("CliGuiOnly"));
            }
            else
            {
                throw new ArgumentException(Localization.Format("CliUnknownArgument", argument));
            }
        }

        return new StartupOptions(sandboxRoot, openLeftovers);
    }
}
