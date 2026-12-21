namespace StarCleaner.Core;

/// <summary>OS capability checks used to keep optional features version-safe.</summary>
public static class WindowsSupport
{
    /// <summary>Storage Sense was introduced with Windows 10 version 1703 (build 15063).</summary>
    public const int StorageSenseMinimumBuild = 15063;

    public const int Windows11FirstBuild = 22000;

    public static bool SupportsStorageSense(int buildNumber) => buildNumber >= StorageSenseMinimumBuild;

    /// <summary>
    /// Accurate on Windows 10/11 because the application manifest declares
    /// Windows 10 compatibility. Used only to hide UI that does not exist on
    /// older builds; all cleaning targets are existence-checked anyway.
    /// </summary>
    public static bool IsStorageSenseSupported => SupportsStorageSense(Environment.OSVersion.Version.Build);

    public static bool IsWindows11OrLater => Environment.OSVersion.Version.Build >= Windows11FirstBuild;
}
