using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using StarCleaner.Core;

namespace StarCleaner.App.ViewModels;

public sealed record UpdateInstallResult(bool Started, string? Error);

/// <summary>
/// Startup update check and one-click updater for the single-file launcher.
/// Network failures never interrupt startup and simply leave the update button
/// hidden when no newer release can be determined.
/// </summary>
public sealed class UpdateViewModel : INotifyPropertyChanged
{
    private readonly bool _isSandbox;
    private readonly UpdateService _service;
    private UpdateInfo? _availableUpdate;
    private bool _isInstalling;
    private bool _checked;

    public UpdateViewModel(bool isSandbox, UpdateService? service = null)
    {
        _isSandbox = isSandbox;
        _service = service ?? new UpdateService();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsUpdateAvailable => _availableUpdate is not null;

    public bool CanUpdate => _availableUpdate is not null && !_isInstalling;

    public bool IsInstalling => _isInstalling;

    public string ButtonText => _isInstalling
        ? Localization.Get("UpdateButtonInstalling")
        : Localization.Get("UpdateButton");

    public string ButtonTooltip => _availableUpdate is null
        ? string.Empty
        : Localization.Format("UpdateAvailableTooltip", _availableUpdate.Version.ToString(3));

    public string? AvailableVersion => _availableUpdate?.Version.ToString(3);

    public async Task CheckForUpdatesAsync()
    {
        if (_isSandbox || _checked)
        {
            return;
        }

        _checked = true;
        try
        {
            var currentVersion = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(2, 3, 0, 0);
            var result = await _service.CheckForUpdatesAsync(currentVersion).ConfigureAwait(true);
            if (result.Update is not null)
            {
                _availableUpdate = result.Update;
                NotifyUpdateProperties();
            }
        }
        catch
        {
            // Startup update checks are best-effort and must stay silent.
        }
    }

    public async Task<UpdateInstallResult> InstallLatestAsync()
    {
        var update = _availableUpdate;
        if (update is null || _isInstalling)
        {
            return new UpdateInstallResult(false, null);
        }

        if (_isSandbox)
        {
            return new UpdateInstallResult(false, Localization.Get("UpdateSandboxDisabled"));
        }

        var launcherPath = UpdateInstaller.ResolveLauncherPath();
        if (launcherPath is null)
        {
            return new UpdateInstallResult(false, Localization.Get("UpdateLauncherMissing"));
        }

        _isInstalling = true;
        NotifyUpdateProperties();
        try
        {
            var updatesDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "StarCleaner",
                "updates");
            var downloadedPath = await _service.DownloadUpdateAsync(update, updatesDirectory).ConfigureAwait(true);
            if (!UpdateInstaller.StartUpdater(downloadedPath, out var error))
            {
                return new UpdateInstallResult(false, error ?? Localization.Get("UpdateLauncherMissing"));
            }

            return new UpdateInstallResult(true, null);
        }
        catch (Exception ex)
        {
            return new UpdateInstallResult(false, ex.Message);
        }
        finally
        {
            _isInstalling = false;
            NotifyUpdateProperties();
        }
    }

    public void RefreshLocalization()
    {
        NotifyUpdateProperties();
    }

    private void NotifyUpdateProperties()
    {
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(ButtonTooltip));
        OnPropertyChanged(nameof(AvailableVersion));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
