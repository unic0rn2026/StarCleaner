using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Media;
using StarCleaner.Core;

namespace StarCleaner.App.ViewModels;

public sealed class AppTargetItemViewModel : INotifyPropertyChanged
{
    private long _bytes;
    private long _fileCount;
    private bool _hasResult;
    private bool _isUnavailable;
    private bool _isSelected;
    private bool _isInteractive;

    public AppTargetItemViewModel(AppCleanupTarget info)
    {
        Info = info;
        DisplayName = info.DisplayName;
        Path = CompactPath(info.Target.DisplayPath);
        FullPath = info.Target.Path;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? SelectionChanged;

    public AppCleanupTarget Info { get; }

    public string DisplayName { get; }

    public string Path { get; }

    public string FullPath { get; }

    public long Bytes => _bytes;

    public long FileCount => _fileCount;

    public bool HasResult => _hasResult;

    public bool HasData => _hasResult && (_bytes > 0 || _fileCount > 0);

    public bool IsUnavailable => _isUnavailable;

    /// <summary>
    /// Every data folder is opt-in: nothing is checked until the user explicitly
    /// selects it. Folders without measurable junk or belonging to a running app
    /// cannot be selected.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            if (value && !CanToggle)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged(nameof(IsSelected));
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool CanToggle => _hasResult && HasData && !_isUnavailable && _isInteractive;

    public string SelectionAutomationName =>
        Localization.Format("SelectRow", DisplayName + "  " + Path);

    public string SizeDisplay => _hasResult ? ByteSizeFormatter.Format(_bytes) : "—";

    public string MetaDisplay
    {
        get
        {
            if (!_hasResult)
            {
                return Localization.Get("AppsStatusWaiting");
            }

            if (_isUnavailable)
            {
                return Localization.Get("StatusUnavailable");
            }

            return Localization.Format("UnitFiles", ByteSizeFormatter.FormatCount(_fileCount));
        }
    }

    public void Reset()
    {
        _bytes = 0;
        _fileCount = 0;
        _hasResult = false;
        _isUnavailable = false;
        _isSelected = false;
        _isInteractive = false;
        RaiseAll();
    }

    public void SetInteractive(bool value)
    {
        if (_isInteractive == value)
        {
            return;
        }

        if (!value)
        {
            _isSelected = false;
            OnPropertyChanged(nameof(IsSelected));
        }

        _isInteractive = value;
        OnPropertyChanged(nameof(CanToggle));
    }

    public void Apply(LocationScanResult? location)
    {
        if (location is null)
        {
            _bytes = 0;
            _fileCount = 0;
            _hasResult = true;
            _isUnavailable = true;
        }
        else
        {
            _bytes = location.Bytes;
            _fileCount = location.FileCount;
            _hasResult = true;
            _isUnavailable = !location.Exists || !string.IsNullOrWhiteSpace(location.Error);
        }

        RaiseAll();
    }

    private static string CompactPath(string displayPath)
    {
        const int maxLength = 62;
        if (displayPath.Length <= maxLength)
        {
            return displayPath;
        }

        // Preview must keep the target-specific tail (account/cache folder) visible;
        // the complete path remains available in the tooltip.
        var parts = displayPath.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 4)
        {
            return displayPath;
        }

        return "…\\" + string.Join("\\", parts.Skip(Math.Max(0, parts.Length - 4)));
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(Bytes));
        OnPropertyChanged(nameof(FileCount));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(IsUnavailable));
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(SelectionAutomationName));
        OnPropertyChanged(nameof(SizeDisplay));
        OnPropertyChanged(nameof(MetaDisplay));
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class AppItemViewModel : INotifyPropertyChanged
{
    private static readonly SolidColorBrush ActiveSizeBrush = UiBrushes.Frozen(0x13, 0x24, 0x40);
    private static readonly SolidColorBrush MutedSizeBrush = UiBrushes.Frozen(0x95, 0xA6, 0xBF);
    private static readonly SolidColorBrush RunningStatusBrush = UiBrushes.Frozen(0xB2, 0x77, 0x17);
    private static readonly SolidColorBrush NormalStatusBrush = UiBrushes.Frozen(0x50, 0x6A, 0x8E);
    private static readonly SolidColorBrush MutedStatusBrush = UiBrushes.Frozen(0x83, 0x94, 0xAF);
    private static readonly CleanerEnvironment MachineEnvironment = CleanerEnvironment.FromMachine();

    private readonly SolidColorBrush _iconForeground;
    private readonly SolidColorBrush _iconBackground;

    private AppProfileDetection? _detection;
    private bool _isSelected;
    private bool _isExpanded;
    private bool _isRunning;
    private bool _syncingTargetSelection;
    private bool _hasScanResult;
    private bool _isInteractive;
    private bool _isDataEditingEnabled;
    private long _totalBytes;
    private long _totalFileCount;
    private int _dataLocations;

    public AppItemViewModel(CommonAppKind kind)
    {
        Kind = kind;
        AppId = AppCleanupRules.GetAppId(kind);
        Name = Localization.Get(GetNameKey(kind));
        BadgeText = Localization.Get(GetBadgeKey(kind));

        switch (kind)
        {
            case CommonAppKind.WeChat:
                _iconForeground = UiBrushes.Frozen(0x11, 0x97, 0x5E);
                _iconBackground = UiBrushes.Frozen(0xE6, 0xF6, 0xEE);
                break;
            case CommonAppKind.WeCom:
                _iconForeground = UiBrushes.Frozen(0x1C, 0x8A, 0xCE);
                _iconBackground = UiBrushes.Frozen(0xE6, 0xF5, 0xFC);
                break;
            case CommonAppKind.QQ:
                _iconForeground = UiBrushes.Frozen(0x2B, 0x70, 0xDF);
                _iconBackground = UiBrushes.Frozen(0xE8, 0xF1, 0xFF);
                break;
            case CommonAppKind.QQMusic:
                _iconForeground = UiBrushes.Frozen(0x18, 0x9C, 0x68);
                _iconBackground = UiBrushes.Frozen(0xE8, 0xF7, 0xEF);
                break;
            case CommonAppKind.NetEaseCloudMusic:
                _iconForeground = UiBrushes.Frozen(0xCF, 0x45, 0x4C);
                _iconBackground = UiBrushes.Frozen(0xFD, 0xEC, 0xEE);
                break;
            case CommonAppKind.DingTalk:
                _iconForeground = UiBrushes.Frozen(0x2E, 0x6B, 0xE5);
                _iconBackground = UiBrushes.Frozen(0xE7, 0xF1, 0xFF);
                break;
            case CommonAppKind.WpsOffice:
                _iconForeground = UiBrushes.Frozen(0xC8, 0x4B, 0x4C);
                _iconBackground = UiBrushes.Frozen(0xFD, 0xEC, 0xEC);
                break;
            case CommonAppKind.MicrosoftTeams:
                _iconForeground = UiBrushes.Frozen(0x5B, 0x5C, 0xC7);
                _iconBackground = UiBrushes.Frozen(0xEC, 0xEC, 0xFB);
                break;
            case CommonAppKind.Feishu:
                _iconForeground = UiBrushes.Frozen(0x2F, 0x6B, 0xE5);
                _iconBackground = UiBrushes.Frozen(0xE8, 0xF1, 0xFF);
                break;
            case CommonAppKind.WeMeet:
                _iconForeground = UiBrushes.Frozen(0x0E, 0x8F, 0x8A);
                _iconBackground = UiBrushes.Frozen(0xE4, 0xF6, 0xF4);
                break;
            case CommonAppKind.BaiduNetdisk:
                _iconForeground = UiBrushes.Frozen(0x29, 0x33, 0xE0);
                _iconBackground = UiBrushes.Frozen(0xE8, 0xEA, 0xFD);
                break;
            case CommonAppKind.TencentVideo:
                _iconForeground = UiBrushes.Frozen(0x1E, 0x8B, 0xFF);
                _iconBackground = UiBrushes.Frozen(0xE7, 0xF2, 0xFF);
                break;
            case CommonAppKind.IQIYI:
                _iconForeground = UiBrushes.Frozen(0x00, 0xBE, 0x06);
                _iconBackground = UiBrushes.Frozen(0xE6, 0xF8, 0xE7);
                break;
            case CommonAppKind.Youku:
                _iconForeground = UiBrushes.Frozen(0x0D, 0x9E, 0xD8);
                _iconBackground = UiBrushes.Frozen(0xE5, 0xF6, 0xFC);
                break;
            default:
                _iconForeground = UiBrushes.Frozen(0x2E, 0x6B, 0xE5);
                _iconBackground = UiBrushes.Frozen(0xE7, 0xF1, 0xFF);
                break;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? SelectionChanged;

    public CommonAppKind Kind { get; }

    public string AppId { get; }

    public string Name { get; }

    public string BadgeText { get; }

    public Brush IconForeground => _iconForeground;

    public Brush IconBackground => _iconBackground;

    public ObservableCollection<AppTargetItemViewModel> Targets { get; } = new();

    public AppProfileDetection? Detection => _detection;

    public IReadOnlyList<AppCleanupTarget> CleanupTargets => _detection?.Targets ?? Array.Empty<AppCleanupTarget>();

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            var allowed = value && CanToggle;
            if (_isSelected == allowed)
            {
                return;
            }

            _isSelected = allowed;
            _syncingTargetSelection = true;
            try
            {
                foreach (var target in Targets)
                {
                    target.IsSelected = allowed;
                }
            }
            finally
            {
                _syncingTargetSelection = false;
            }

            OnPropertyChanged(nameof(IsSelected));
            RaiseSelectionProperties();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            OnPropertyChanged(nameof(IsExpanded));
            OnPropertyChanged(nameof(ExpandAutomationName));
        }
    }

    public bool IsRunning => _isRunning;

    public bool HasScanResult => _hasScanResult;

    public bool HasData => _hasScanResult && (_totalBytes > 0 || _totalFileCount > 0);

    public long TotalBytes => _totalBytes;

    public long TotalFileCount => _totalFileCount;

    public int DataLocations => _dataLocations;

    public bool CanToggle => _hasScanResult && HasData && _isInteractive && !_isRunning;

    public bool HasTargets => Targets.Count > 0;

    public bool NoTargets => Targets.Count == 0;

    public bool HasSelectedTargets => Targets.Any(target => target.IsSelected && target.HasData);

    public int SelectedTargetsCount => Targets.Count(target => target.IsSelected && target.HasData);

    public int ToggleableTargetsCount => Targets.Count(target => target.CanToggle);

    public int SelectedSelectableTargetsCount => Targets.Count(target => target.CanToggle && target.IsSelected);

    public long SelectedBytes => Targets
        .Where(target => target.IsSelected && target.HasData)
        .Sum(target => target.Bytes);

    public long SelectedFileCount => Targets
        .Where(target => target.IsSelected && target.HasData)
        .Sum(target => target.FileCount);

    public IReadOnlyList<AppCleanupTarget> SelectedCleanupTargets => Targets
        .Where(target => target.IsSelected && target.HasData)
        .Select(target => target.Info)
        .ToList();

    public bool HasCustomDataRoot => _detection?.UsingCustomDataRoot == true;

    /// <summary>
    /// The manual folder picker is a fallback for two cases only: the app was not
    /// detected at all (possibly installed in a custom location), or the user has
    /// already chosen a custom folder and may want to change/reset it. When auto
    /// detection found a data folder, ordinary users never need to see or understand
    /// this control.
    /// </summary>
    public bool ShowManualDataHelp => _isDataEditingEnabled && _hasScanResult &&
        (HasCustomDataRoot || (_detection is not null && _detection.DataRoots.Count == 0));

    public string ManualDataHelpTitle => Localization.Get(
        HasCustomDataRoot ? "AppsManualDataActive" : "AppsManualDataMissing");

    public string ManualDataHelpText => Localization.Get(GetDataHelpKey(Kind));

    public string ManualDataActionText => Localization.Get(
        HasCustomDataRoot ? "AppsPickDataDirAgain" : "AppsPickDataDir");

    public string ManualDataDialogDescription =>
        Localization.Format("AppsPickFolderDescription", Name, ManualDataHelpText);

    public bool IsDataEditingEnabled => _isDataEditingEnabled;

    public double RowOpacity
    {
        get
        {
            if (!_hasScanResult)
            {
                return 0.8;
            }

            return HasData && !_isRunning ? 1.0 : 0.68;
        }
    }

    public Brush SizeBrush => HasData && !_isRunning ? ActiveSizeBrush : MutedSizeBrush;

    public Brush StatusBrush => _isRunning ? RunningStatusBrush : (HasData ? NormalStatusBrush : MutedStatusBrush);

    public string SizeDisplay => !_hasScanResult ? "—" : (HasData ? ByteSizeFormatter.Format(_totalBytes) : "0 B");

    public string StatusLine
    {
        get
        {
            if (!_hasScanResult)
            {
                return Localization.Get("AppsStatusWaiting");
            }

            if (_isRunning)
            {
                return Localization.Get("AppsStatusRunning");
            }

            if (HasData)
            {
                return _dataLocations == 1
                    ? Localization.Get("AppsLocationOne")
                    : Localization.Format("AppsLocationsCount", _dataLocations);
            }

            return Targets.Count > 0
                ? Localization.Get("AppsStatusClean")
                : Localization.Get("AppsStatusNoCache");
        }
    }

    public string InstallDirectoryDisplay
    {
        get
        {
            var path = _detection?.InstallDirectory;
            return string.IsNullOrWhiteSpace(path)
                ? Localization.Get("AppsNotDetected")
                : CompactFriendlyPath(path);
        }
    }

    public string DataDirectoryDisplay
    {
        get
        {
            if (_detection is null || _detection.DataRoots.Count == 0)
            {
                return Localization.Get("AppsNotDetected");
            }

            var paths = _detection.DataRoots
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(CompactFriendlyPath);
            return string.Join("  ·  ", paths);
        }
    }

    private static string CompactFriendlyPath(string path)
    {
        var friendly = PathSafety.ToFriendlyPath(path, MachineEnvironment);
        const int maxLength = 44;
        if (friendly.Length <= maxLength)
        {
            return friendly;
        }

        // Keep the meaningful tail of long custom/sandbox paths while the full
        // path remains available in the tooltip and expanded preview.
        var markers = new[]
        {
            "\\Documents", "\\AppData", "\\Packages", "\\DingTalk", "\\Tencent",
            "\\Kingsoft", "\\NetEase", "\\DingDing", "\\Microsoft",
        };
        foreach (var marker in markers)
        {
            var index = friendly.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index >= 0 && friendly.Length - index + 1 <= maxLength + 12)
            {
                return "…" + friendly.Substring(index);
            }
        }

        var start = Math.Max(0, friendly.Length - Math.Max(0, maxLength - 1));
        return "…" + friendly.Substring(start);
    }

    public string DataDirectoryTooltip => _detection is null
        ? string.Empty
        : string.Join(Environment.NewLine, _detection.DataRoots);

    public string DataRootTag
    {
        get
        {
            if (_detection is null || _detection.DataRoots.Count == 0)
            {
                return string.Empty;
            }

            return Localization.Get(_detection.UsingCustomDataRoot ? "AppsCustomTag" : "AppsAutoTag") + "  ";
        }
    }

    public string VariantDisplay
    {
        get
        {
            if (_detection is null)
            {
                return Localization.Get("AppsNotDetected");
            }

            if (_detection.VariantKeys.Count > 0)
            {
                return string.Join(" + ", _detection.VariantKeys.Select(key => Localization.Get(key)));
            }

            // Single-variant apps are still "detected" when their data folder exists
            // even if it currently holds no known cache subfolders.
            if (_detection.IsDetected)
            {
                var defaultKey = Kind switch
                {
                    CommonAppKind.WeCom => "AppVariant_WeCom",
                    CommonAppKind.QQMusic => "AppVariant_QQMusic",
                    CommonAppKind.NetEaseCloudMusic => "AppVariant_NetEase",
                    CommonAppKind.DingTalk => "AppVariant_DingTalk",
                    CommonAppKind.WpsOffice => "AppVariant_Wps",
                    CommonAppKind.Feishu => "AppVariant_Feishu",
                    CommonAppKind.WeMeet => "AppVariant_WeMeet",
                    CommonAppKind.BaiduNetdisk => "AppVariant_BaiduNetdisk",
                    CommonAppKind.TencentVideo => "AppVariant_TencentVideo",
                    CommonAppKind.IQIYI => "AppVariant_IQIYI",
                    CommonAppKind.Youku => "AppVariant_Youku",
                    _ => null,
                };
                if (defaultKey is not null)
                {
                    return Localization.Get(defaultKey);
                }
            }

            return Localization.Get("AppsNotDetected");
        }
    }

    public string InstallInfoText => Localization.Get("AppsInstallDirLabel") + " " + InstallDirectoryDisplay;

    public string DataInfoText => Localization.Get("AppsDataDirLabel") + " " + DataDirectoryDisplay;

    public string VariantInfoText
    {
        get
        {
            var version = _detection?.InstalledVersion;
            return Localization.Get("AppsVariantLabel") + " " + VariantDisplay +
                   (string.IsNullOrWhiteSpace(version) ? string.Empty : " · " + version);
        }
    }

    public string EmptyTargetsHint => Localization.Get(
        ShowManualDataHelp ? "AppsNoTargetsHintManual" : "AppsNoTargetsHint");

    public string SafeNote => Localization.Get("AppsSafeNote");

    public string BoundaryNote => Localization.Get("AppsBoundaryNote");

    public string SelectionAutomationName => Localization.Format("SelectRow", Name);

    public string ExpandAutomationName =>
        Localization.Format(IsExpanded ? "CollapseRow" : "ExpandRow", Name);

    public string PickDataFolderAutomationName => Localization.Format("AppsPickFolderTitle", Name);

    public void BeginScan()
    {
        _hasScanResult = false;
        _isSelected = false;
        _totalBytes = 0;
        _totalFileCount = 0;
        _dataLocations = 0;
        foreach (var target in Targets)
        {
            target.Reset();
        }

        RaiseAll();
    }

    public void ApplyDetection(
        AppProfileDetection detection,
        IReadOnlyDictionary<string, LocationScanResult>? locationResults,
        bool isRunning,
        bool isInteractive,
        bool isDataEditingEnabled)
    {
        _detection = detection;
        _isRunning = isRunning;
        _isInteractive = isInteractive;
        _isDataEditingEnabled = isDataEditingEnabled;
        _hasScanResult = locationResults is not null || detection.Targets.Count == 0;
        _isExpanded = false;

        Targets.Clear();
        foreach (var target in detection.Targets)
        {
            var item = new AppTargetItemViewModel(target);
            item.SelectionChanged += OnTargetSelectionChanged;
            if (locationResults is not null)
            {
                locationResults.TryGetValue(target.Target.Id, out var location);
                item.Apply(location);
            }

            item.SetInteractive(isInteractive && !isRunning);
            Targets.Add(item);
        }

        RecalculateTotals();
        // Every data folder starts unchecked; users explicitly opt in.
        _isSelected = false;
        RaiseAll();
    }

    public void ApplyLocations(
        IReadOnlyDictionary<string, LocationScanResult>? locationResults,
        bool isRunning,
        bool isInteractive,
        bool isDataEditingEnabled)
    {
        _isRunning = isRunning;
        _isInteractive = isInteractive;
        _isDataEditingEnabled = isDataEditingEnabled;
        _hasScanResult = true;

        foreach (var target in Targets)
        {
            LocationScanResult? location = null;
            locationResults?.TryGetValue(target.Info.Target.Id, out location);
            target.Apply(location);
            target.SetInteractive(isInteractive && !isRunning);
        }

        RecalculateTotals();
        _isSelected = false;
        RaiseAll();
    }

    public void SetInteractive(bool value)
    {
        if (_isInteractive == value)
        {
            return;
        }

        _isInteractive = value;
        if (!value)
        {
            _isSelected = false;
            OnPropertyChanged(nameof(IsSelected));
        }

        foreach (var target in Targets)
        {
            target.SetInteractive(value && !_isRunning && _hasScanResult);
        }

        OnPropertyChanged(nameof(CanToggle));
        RaiseSelectionProperties();
    }

    private void OnTargetSelectionChanged(object? sender, EventArgs e)
    {
        if (_syncingTargetSelection)
        {
            return;
        }

        var selectable = Targets.Where(target => target.CanToggle).ToList();
        var allSelected = selectable.Count > 0 && selectable.All(target => target.IsSelected);
        if (_isSelected != allSelected)
        {
            _isSelected = allSelected;
            OnPropertyChanged(nameof(IsSelected));
        }

        RaiseSelectionProperties();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Selects or clears every toggleable data folder for this app (used by the apps select-all button).</summary>
    public void SetAllTargetsSelected(bool selected)
    {
        _syncingTargetSelection = true;
        try
        {
            foreach (var target in Targets)
            {
                target.IsSelected = selected;
            }
        }
        finally
        {
            _syncingTargetSelection = false;
        }

        var selectable = Targets.Where(target => target.CanToggle).ToList();
        _isSelected = selectable.Count > 0 && selectable.All(target => target.IsSelected);
        OnPropertyChanged(nameof(IsSelected));
        RaiseSelectionProperties();
    }

    private void RaiseSelectionProperties()
    {
        OnPropertyChanged(nameof(HasSelectedTargets));
        OnPropertyChanged(nameof(SelectedTargetsCount));
        OnPropertyChanged(nameof(ToggleableTargetsCount));
        OnPropertyChanged(nameof(SelectedSelectableTargetsCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedFileCount));
        OnPropertyChanged(nameof(SelectedCleanupTargets));
    }

    public void SetDataEditingEnabled(bool value)
    {
        if (_isDataEditingEnabled == value)
        {
            return;
        }

        _isDataEditingEnabled = value;
        OnPropertyChanged(nameof(IsDataEditingEnabled));
        OnPropertyChanged(nameof(ShowManualDataHelp));
    }

    private void RecalculateTotals()
    {
        _totalBytes = Targets.Sum(target => target.Bytes);
        _totalFileCount = Targets.Sum(target => target.FileCount);
        _dataLocations = Targets.Count(target => target.HasData);
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(IsExpanded));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(HasScanResult));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(HasTargets));
        OnPropertyChanged(nameof(NoTargets));
        RaiseSelectionProperties();
        OnPropertyChanged(nameof(HasCustomDataRoot));
        OnPropertyChanged(nameof(ShowManualDataHelp));
        OnPropertyChanged(nameof(ManualDataHelpTitle));
        OnPropertyChanged(nameof(ManualDataHelpText));
        OnPropertyChanged(nameof(ManualDataActionText));
        OnPropertyChanged(nameof(ManualDataDialogDescription));
        OnPropertyChanged(nameof(IsDataEditingEnabled));
        OnPropertyChanged(nameof(RowOpacity));
        OnPropertyChanged(nameof(SizeBrush));
        OnPropertyChanged(nameof(SizeDisplay));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(InstallDirectoryDisplay));
        OnPropertyChanged(nameof(DataDirectoryDisplay));
        OnPropertyChanged(nameof(DataDirectoryTooltip));
        OnPropertyChanged(nameof(DataRootTag));
        OnPropertyChanged(nameof(VariantDisplay));
        OnPropertyChanged(nameof(InstallInfoText));
        OnPropertyChanged(nameof(DataInfoText));
        OnPropertyChanged(nameof(VariantInfoText));
        OnPropertyChanged(nameof(EmptyTargetsHint));
        OnPropertyChanged(nameof(SafeNote));
        OnPropertyChanged(nameof(BoundaryNote));
        OnPropertyChanged(nameof(SelectionAutomationName));
        OnPropertyChanged(nameof(ExpandAutomationName));
        OnPropertyChanged(nameof(PickDataFolderAutomationName));
    }

    private static string GetNameKey(CommonAppKind kind) => kind switch
    {
        CommonAppKind.WeChat => "AppName_WeChat",
        CommonAppKind.WeCom => "AppName_WeCom",
        CommonAppKind.QQ => "AppName_QQ",
        CommonAppKind.QQMusic => "AppName_QQMusic",
        CommonAppKind.NetEaseCloudMusic => "AppName_NetEase",
        CommonAppKind.DingTalk => "AppName_DingTalk",
        CommonAppKind.WpsOffice => "AppName_Wps",
        CommonAppKind.MicrosoftTeams => "AppName_Teams",
        CommonAppKind.Feishu => "AppName_Feishu",
        CommonAppKind.WeMeet => "AppName_WeMeet",
        CommonAppKind.BaiduNetdisk => "AppName_BaiduNetdisk",
        CommonAppKind.TencentVideo => "AppName_TencentVideo",
        CommonAppKind.IQIYI => "AppName_IQIYI",
        CommonAppKind.Youku => "AppName_Youku",
        _ => "AppName_Teams",
    };

    private static string GetDataHelpKey(CommonAppKind kind) => kind switch
    {
        CommonAppKind.WeChat => "AppsDataHelp_WeChat",
        CommonAppKind.WeCom => "AppsDataHelp_WeCom",
        CommonAppKind.QQ => "AppsDataHelp_QQ",
        CommonAppKind.QQMusic => "AppsDataHelp_QQMusic",
        CommonAppKind.NetEaseCloudMusic => "AppsDataHelp_NetEase",
        CommonAppKind.DingTalk => "AppsDataHelp_DingTalk",
        CommonAppKind.WpsOffice => "AppsDataHelp_Wps",
        CommonAppKind.MicrosoftTeams => "AppsDataHelp_Teams",
        CommonAppKind.Feishu => "AppsDataHelp_Feishu",
        CommonAppKind.WeMeet => "AppsDataHelp_WeMeet",
        CommonAppKind.BaiduNetdisk => "AppsDataHelp_BaiduNetdisk",
        CommonAppKind.TencentVideo => "AppsDataHelp_TencentVideo",
        CommonAppKind.IQIYI => "AppsDataHelp_IQIYI",
        CommonAppKind.Youku => "AppsDataHelp_Youku",
        _ => "AppsDataHelp_Teams",
    };

    private static string GetBadgeKey(CommonAppKind kind) => kind switch
    {
        CommonAppKind.WeChat => "AppBadge_WeChat",
        CommonAppKind.WeCom => "AppBadge_WeCom",
        CommonAppKind.QQ => "AppBadge_QQ",
        CommonAppKind.QQMusic => "AppBadge_QQMusic",
        CommonAppKind.NetEaseCloudMusic => "AppBadge_NetEase",
        CommonAppKind.DingTalk => "AppBadge_DingTalk",
        CommonAppKind.WpsOffice => "AppBadge_Wps",
        CommonAppKind.MicrosoftTeams => "AppBadge_Teams",
        CommonAppKind.Feishu => "AppBadge_Feishu",
        CommonAppKind.WeMeet => "AppBadge_WeMeet",
        CommonAppKind.BaiduNetdisk => "AppBadge_BaiduNetdisk",
        CommonAppKind.TencentVideo => "AppBadge_TencentVideo",
        CommonAppKind.IQIYI => "AppBadge_IQIYI",
        CommonAppKind.Youku => "AppBadge_Youku",
        _ => "AppBadge_Teams",
    };

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
