using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using StarCleaner.Core;

namespace StarCleaner.App.ViewModels;

public sealed record UpdateInstallResult(bool Started, string? Error);

public enum UpdateCheckOutcome
{
    Skipped,
    UpdateAvailable,
    UpToDate,
    Failed,
}

public enum UpdateCheckState
{
    Idle,
    Checking,
    UpdateAvailable,
    UpToDate,
    Failed,
    Skipped,
}

/// <summary>
/// Startup update check and one-click updater for the single-file launcher.
/// The title bar shows a small status icon; clicking it opens the version popup
/// with the current state and an optional upgrade button.
/// </summary>
public sealed class UpdateViewModel : INotifyPropertyChanged
{
    private static readonly Brush UpToDateBrush = CreateBrush(0x2E, 0x9B, 0x63);
    private static readonly Brush UpdateBrush = CreateBrush(0x2E, 0x6B, 0xFF);
    private static readonly Brush NeutralBrush = CreateBrush(0x4D, 0x63, 0x84);
    private static readonly Brush FailedBrush = CreateBrush(0xD9, 0x53, 0x4F);
    private static readonly Brush UpToDateBackgroundBrush = CreateBrush(0xE8, 0xF6, 0xEE);
    private static readonly Brush UpdateBackgroundBrush = CreateBrush(0xEA, 0xF1, 0xFF);
    private static readonly Brush NeutralBackgroundBrush = CreateBrush(0xF0, 0xF4, 0xFA);
    private static readonly Brush FailedBackgroundBrush = CreateBrush(0xFD, 0xEC, 0xEF);

    private readonly bool _isSandbox;
    private readonly UpdateService? _providedService;
    private UpdateService? _service;
    private UpdateInfo? _availableUpdate;
    private UpdateCheckState _state = UpdateCheckState.Idle;
    private bool _isInstalling;
    private bool _checked;

    public UpdateViewModel(bool isSandbox, UpdateService? service = null)
    {
        _isSandbox = isSandbox;
        _providedService = service;
        CurrentVersion = NormalizeVersion(typeof(UpdateViewModel).Assembly.GetName().Version ?? new Version(2, 4, 3, 0));
        if (_isSandbox)
        {
            _state = UpdateCheckState.Skipped;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Version CurrentVersion { get; }

    public string CurrentVersionText => "v" + CurrentVersion.ToString(3);

    public string CurrentVersionLabel => Localization.Format("UpdateCurrentVersion", CurrentVersionText);

    public UpdateCheckState State => _state;

    public bool IsUpdateAvailable => _availableUpdate is not null;

    public bool CanUpdate => _availableUpdate is not null && !_isInstalling;

    public bool IsInstalling => _isInstalling;

    public bool CanRecheck => !_isSandbox && !_isInstalling && _state != UpdateCheckState.Checking;

    public string StatusTitle => _state switch
    {
        UpdateCheckState.Checking => Localization.Get("UpdateStatusChecking"),
        UpdateCheckState.UpdateAvailable => Localization.Format(
            "UpdateStatusAvailable",
            _availableUpdate?.Version.ToString(3) ?? string.Empty),
        UpdateCheckState.UpToDate => Localization.Get("UpdateStatusUpToDate"),
        UpdateCheckState.Failed => Localization.Get("UpdateStatusFailed"),
        UpdateCheckState.Skipped => Localization.Get("UpdateStatusSandbox"),
        _ => Localization.Get("UpdateStatusIdle"),
    };

    public string StatusDetail => _state switch
    {
        UpdateCheckState.UpdateAvailable => _availableUpdate?.ReleaseName ?? string.Empty,
        UpdateCheckState.Failed => Localization.Get("UpdateFailedHint"),
        UpdateCheckState.Skipped => Localization.Get("UpdateSandboxDisabled"),
        _ => string.Empty,
    };

    public bool HasStatusDetail => !string.IsNullOrWhiteSpace(StatusDetail);

    public string Tooltip => Localization.Format("UpdateTooltip", StatusTitle, CurrentVersionText);

    public string IconGlyph => _state switch
    {
        UpdateCheckState.Checking => "\uE895",
        UpdateCheckState.UpdateAvailable => "\uE896",
        UpdateCheckState.UpToDate => "\uE73E",
        UpdateCheckState.Failed => "\uE711",
        _ => "\uE896",
    };

    public Brush IconBrush => _state switch
    {
        UpdateCheckState.UpToDate => UpToDateBrush,
        UpdateCheckState.UpdateAvailable => UpdateBrush,
        UpdateCheckState.Failed => FailedBrush,
        _ => NeutralBrush,
    };

    public Brush IconBackground => _state switch
    {
        UpdateCheckState.UpToDate => UpToDateBackgroundBrush,
        UpdateCheckState.UpdateAvailable => UpdateBackgroundBrush,
        UpdateCheckState.Failed => FailedBackgroundBrush,
        _ => NeutralBackgroundBrush,
    };

    public string InstallButtonText => _isInstalling
        ? Localization.Get("UpdateButtonInstalling")
        : Localization.Format("UpdateUpgradeTo", _availableUpdate?.Version.ToString(3) ?? string.Empty);

    public string RecheckButtonText => Localization.Get("UpdateCheckAgain");

    public async Task<UpdateCheckOutcome> CheckForUpdatesAsync(bool force = false)
    {
        if (_isSandbox)
        {
            SetState(UpdateCheckState.Skipped);
            return UpdateCheckOutcome.Skipped;
        }

        if (_checked && !force)
        {
            return _state == UpdateCheckState.UpdateAvailable
                ? UpdateCheckOutcome.UpdateAvailable
                : _state == UpdateCheckState.UpToDate
                    ? UpdateCheckOutcome.UpToDate
                    : UpdateCheckOutcome.Failed;
        }

        _checked = true;
        SetState(UpdateCheckState.Checking);
        try
        {
            var preference = Localization.Current.Language == AppLanguage.English
                ? UpdateSourcePreference.GitHubFirst
                : UpdateSourcePreference.GiteeFirst;
            var result = await Service.CheckForUpdatesAsync(CurrentVersion, preference).ConfigureAwait(true);
            if (result.Update is not null)
            {
                _availableUpdate = result.Update;
                SetState(UpdateCheckState.UpdateAvailable);
                return UpdateCheckOutcome.UpdateAvailable;
            }

            _availableUpdate = null;
            if (result.CheckSucceeded)
            {
                SetState(UpdateCheckState.UpToDate);
                return UpdateCheckOutcome.UpToDate;
            }

            SetState(UpdateCheckState.Failed);
            return UpdateCheckOutcome.Failed;
        }
        catch
        {
            _availableUpdate = null;
            SetState(UpdateCheckState.Failed);
            return UpdateCheckOutcome.Failed;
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
            var downloadedPath = await Service.DownloadUpdateAsync(update, updatesDirectory).ConfigureAwait(true);
            if (!UpdateInstaller.StartUpdater(downloadedPath, update.Sha256, out var error))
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

    private UpdateService Service => _service ??= _providedService ?? new UpdateService();

    private void SetState(UpdateCheckState state)
    {
        _state = state;
        NotifyUpdateProperties();
    }

    private static Version NormalizeVersion(Version version) =>
        new(
            Math.Max(version.Major, 0),
            Math.Max(version.Minor, 0),
            Math.Max(version.Build, 0));

    private static Brush CreateBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    private void NotifyUpdateProperties()
    {
        OnPropertyChanged(nameof(CurrentVersionText));
        OnPropertyChanged(nameof(CurrentVersionLabel));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(CanRecheck));
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(HasStatusDetail));
        OnPropertyChanged(nameof(Tooltip));
        OnPropertyChanged(nameof(IconGlyph));
        OnPropertyChanged(nameof(IconBrush));
        OnPropertyChanged(nameof(IconBackground));
        OnPropertyChanged(nameof(InstallButtonText));
        OnPropertyChanged(nameof(RecheckButtonText));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
