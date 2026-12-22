namespace StarCleaner.Core;

/// <summary>OS capability checks used to keep optional features version-safe.</summary>
public static class WindowsSupport
{
    /// <summary>Storage Sense was introduced with Windows 10 version 1703 (build 15063).</summary>
    public const int StorageSenseMinimumBuild = 15063;

    public const int Windows11FirstBuild = 22000;

    public static bool SupportsStorageSense(int buildNumber) => SupportsStorageSense(buildNumber, false);

    public static bool SupportsStorageSense(int buildNumber, bool isWindowsServer) =>
        !isWindowsServer && buildNumber >= StorageSenseMinimumBuild;

    /// <summary>
    /// Reads InstallationType from the current Windows installation. Windows
    /// Server exposes disk cleanup but not the consumer Storage Sense settings.
    /// </summary>
    public static bool IsWindowsServer
    {
        get
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                           @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false))
                {
                    var installationType = key?.GetValue("InstallationType") as string;
                    return !string.IsNullOrWhiteSpace(installationType) &&
                           installationType.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Accurate on Windows 7/8/8.1/10/11 and Windows Server because the
    /// application manifest declares every supportedOS GUID. Used only to hide
    /// UI that does not exist on older builds; all cleaning targets are
    /// existence-checked anyway.
    /// </summary>
    public static bool IsStorageSenseSupported =>
        SupportsStorageSense(Environment.OSVersion.Version.Build, IsWindowsServer);

    public static bool IsWindows11OrLater =>
        !IsWindowsServer && Environment.OSVersion.Version.Build >= Windows11FirstBuild;
}
