using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using StarCleaner.Core;

namespace StarCleaner.App.ViewModels;

internal static class UiBrushes
{
    public static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

public sealed class LocationViewModel
{
    public LocationViewModel(LocationScanResult result, bool useItemUnit)
    {
        Name = result.Name;
        Path = result.DisplayPath;
        FullPath = result.Path;
        SizeDisplay = ByteSizeFormatter.Format(result.Bytes);
        CountDisplay = Localization.Format(
            useItemUnit ? "UnitItems" : "UnitFiles",
            ByteSizeFormatter.FormatCount(result.FileCount));
    }

    public string Name { get; }

    public string Path { get; }

    public string FullPath { get; }

    public string SizeDisplay { get; }

    public string CountDisplay { get; }
}

public sealed class CategoryViewModel : INotifyPropertyChanged
{
    private static readonly SolidColorBrush ActiveSizeBrush = UiBrushes.Frozen(0x13, 0x24, 0x40);
    private static readonly SolidColorBrush MutedSizeBrush = UiBrushes.Frozen(0x95, 0xA6, 0xBF);

    private readonly SolidColorBrush _iconForeground;
    private readonly SolidColorBrush _iconBackground;

    private long _bytes;
    private long _fileCount;
    private bool _isAvailable = true;
    private bool _hasScanResult;
    private bool _isScanning;
    private bool _isScanTarget;
    private bool _isInteractive;
    private bool _isSelected;
    private bool _isExpanded;

    public CategoryViewModel(CleanCategory category)
    {
        Kind = category.Kind;
        Title = category.Title;
        Description = category.Description;
        ExpandedNote = category.ExpandedNote;
        Locations = new ObservableCollection<LocationViewModel>();

        switch (category.Kind)
        {
            case CleanCategoryKind.SystemTemp:
                IconGlyph = "\uE8B7";
                _iconForeground = UiBrushes.Frozen(0x24, 0x6F, 0xE5);
                _iconBackground = UiBrushes.Frozen(0xE7, 0xF1, 0xFF);
                EmptyHint = Localization.Get("Empty_SystemTemp");
                break;
            case CleanCategoryKind.BrowserCache:
                IconGlyph = "\uE774";
                _iconForeground = UiBrushes.Frozen(0x4B, 0x63, 0xE8);
                _iconBackground = UiBrushes.Frozen(0xEA, 0xEE, 0xFF);
                EmptyHint = Localization.Get("Empty_BrowserCache");
                break;
            case CleanCategoryKind.AppCache:
                IconGlyph = "\uE7B8";
                _iconForeground = UiBrushes.Frozen(0x76, 0x59, 0xDD);
                _iconBackground = UiBrushes.Frozen(0xF0, 0xEC, 0xFF);
                EmptyHint = Localization.Get("Empty_AppCache");
                break;
            case CleanCategoryKind.ErrorReports:
                IconGlyph = "\uE7BA";
                _iconForeground = UiBrushes.Frozen(0xB2, 0x77, 0x17);
                _iconBackground = UiBrushes.Frozen(0xFF, 0xF3, 0xDD);
                EmptyHint = Localization.Get("Empty_ErrorReports");
                break;
            case CleanCategoryKind.RecycleBin:
                IconGlyph = "\uE74D";
                _iconForeground = UiBrushes.Frozen(0xCB, 0x56, 0x63);
                _iconBackground = UiBrushes.Frozen(0xFD, 0xEB, 0xEE);
                EmptyHint = Localization.Get("Empty_RecycleBin");
                break;
            default:
                IconGlyph = "\uE8B7";
                _iconForeground = UiBrushes.Frozen(0x24, 0x6F, 0xE5);
                _iconBackground = UiBrushes.Frozen(0xE7, 0xF1, 0xFF);
                EmptyHint = Localization.Get("Empty_Default");
                break;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? SelectionChanged;

    public CleanCategoryKind Kind { get; }

    public string Title { get; }

    public string Description { get; }

    public string ExpandedNote { get; }

    public string IconGlyph { get; }

    public string EmptyHint { get; }

    public Brush IconForeground => _iconForeground;

    public Brush IconBackground => _iconBackground;

    public ObservableCollection<LocationViewModel> Locations { get; }

    public long Bytes => _bytes;

    public long FileCount => _fileCount;

    public bool IsAvailable => _isAvailable;

    public bool HasScanResult => _hasScanResult;

    public bool HasData => _hasScanResult && _isAvailable && (_bytes > 0 || _fileCount > 0);

    public bool HasLocations => Locations.Count > 0;

    public bool NoLocations => Locations.Count == 0;

    public bool HasDetails => _hasScanResult && (HasLocations || Kind == CleanCategoryKind.RecycleBin);

    public bool CanToggle => _hasScanResult && HasData && _isInteractive;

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

    public bool IsScanTarget
    {
        get => _isScanTarget;
        set
        {
            if (_isScanTarget == value)
            {
                return;
            }

            _isScanTarget = value;
            OnPropertyChanged(nameof(IsScanTarget));
            RaiseComputedProperties();
        }
    }

    public double RowOpacity
    {
        get
        {
            if (_isScanTarget)
            {
                return 1.0;
            }

            if (!_hasScanResult)
            {
                return 0.76;
            }

            return HasData ? 1.0 : 0.62;
        }
    }

    public Brush SizeBrush => HasData ? ActiveSizeBrush : MutedSizeBrush;

    public string SizeDisplay
    {
        get
        {
            if (!_hasScanResult || _isScanTarget)
            {
                return "—";
            }

            return _isAvailable && HasData ? ByteSizeFormatter.Format(_bytes) : "0 B";
        }
    }

    public string MetaDisplay
    {
        get
        {
            if (_isScanTarget)
            {
                return Localization.Get("StatusScanning");
            }

            if (!_hasScanResult)
            {
                return Localization.Get(_isScanning ? "StatusWaiting" : "StatusNotScanned");
            }

            if (!_isAvailable)
            {
                return Localization.Get("StatusUnavailable");
            }

            if (!HasData)
            {
                return Localization.Get("StatusAllClean");
            }

            return Localization.Format(
                Kind == CleanCategoryKind.RecycleBin ? "UnitItems" : "UnitFiles",
                ByteSizeFormatter.FormatCount(_fileCount));
        }
    }

    public string SelectionAutomationName => Localization.Format("SelectRow", Title);

    public string ExpandAutomationName =>
        Localization.Format(IsExpanded ? "CollapseRow" : "ExpandRow", Title);

    public void ResetForScan()
    {
        _bytes = 0;
        _fileCount = 0;
        _isAvailable = true;
        _hasScanResult = false;
        _isScanning = true;
        _isScanTarget = false;
        _isInteractive = false;
        _isSelected = false;
        _isExpanded = false;
        Locations.Clear();
        RaiseEverything();
    }

    public void SetPending()
    {
        _bytes = 0;
        _fileCount = 0;
        _isAvailable = true;
        _hasScanResult = false;
        _isScanning = false;
        _isScanTarget = false;
        _isInteractive = false;
        _isSelected = false;
        _isExpanded = false;
        Locations.Clear();
        RaiseEverything();
    }

    public void SetScanTarget(bool value) => IsScanTarget = value;

    public void SetInteractive(bool interactive)
    {
        if (_isInteractive == interactive)
        {
            return;
        }

        _isInteractive = interactive;
        OnPropertyChanged(nameof(CanToggle));
    }

    public void ApplyScanResult(CategoryScanResult result, bool selectByDefault)
    {
        _bytes = result.Bytes;
        _fileCount = result.FileCount;
        _isAvailable = result.IsAvailable;
        _hasScanResult = true;
        _isScanning = false;
        _isScanTarget = false;
        _isExpanded = false;

        Locations.Clear();
        foreach (var location in result.Locations)
        {
            if (Kind == CleanCategoryKind.RecycleBin)
            {
                if (result.IsAvailable)
                {
                    Locations.Add(new LocationViewModel(location, useItemUnit: true));
                }

                continue;
            }

            if (location.Exists && (location.Bytes > 0 || location.FileCount > 0))
            {
                Locations.Add(new LocationViewModel(location, useItemUnit: false));
            }
        }

        _isSelected = selectByDefault && HasData && _isAvailable;
        RaiseEverything();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseComputedProperties()
    {
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(HasLocations));
        OnPropertyChanged(nameof(NoLocations));
        OnPropertyChanged(nameof(HasDetails));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(RowOpacity));
        OnPropertyChanged(nameof(SizeBrush));
        OnPropertyChanged(nameof(SizeDisplay));
        OnPropertyChanged(nameof(MetaDisplay));
        OnPropertyChanged(nameof(ExpandAutomationName));
    }

    private void RaiseEverything()
    {
        OnPropertyChanged(nameof(Bytes));
        OnPropertyChanged(nameof(FileCount));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(HasScanResult));
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(IsExpanded));
        OnPropertyChanged(nameof(IsScanTarget));
        RaiseComputedProperties();
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class HistoryEntryViewModel
{
    private static readonly SolidColorBrush SuccessBackground = UiBrushes.Frozen(0xE8, 0xF1, 0xFF);
    private static readonly SolidColorBrush SuccessForeground = UiBrushes.Frozen(0x24, 0x64, 0xDB);
    private static readonly SolidColorBrush WarningBackground = UiBrushes.Frozen(0xFF, 0xF3, 0xDD);
    private static readonly SolidColorBrush WarningForeground = UiBrushes.Frozen(0xA8, 0x6C, 0x12);

    public HistoryEntryViewModel(HistoryEntry entry)
    {
        var localTime = entry.Timestamp.ToLocalTime();
        var now = DateTimeOffset.Now;
        var isEnglish = Localization.Current.Language == AppLanguage.English;
        TimeText = FormatTime(localTime, now, isEnglish);
        CategorySummary = entry.Categories.Count > 0
            ? string.Join(" · ", entry.Categories.Select(LocalizeCategoryName))
            : Localization.Get("HistoryFallbackCategory");
        FreedText = ByteSizeFormatter.Format(entry.FreedBytes);

        var details = new List<string>();
        if (entry.DeletedFileCount > 0)
        {
            details.Add(Localization.Format("HistoryDeleteFiles", ByteSizeFormatter.FormatCount(entry.DeletedFileCount)));
        }

        if (entry.RecycleBinCleared)
        {
            details.Add(Localization.Get("HistoryRecycleCleared"));
        }

        if (entry.SkippedFileCount > 0)
        {
            details.Add(Localization.Format("HistorySkippedFiles", ByteSizeFormatter.FormatCount(entry.SkippedFileCount)));
        }

        DetailText = details.Count > 0
            ? string.Join(" · ", details)
            : Localization.Get("HistoryNoFiles");

        var partial = entry.SkippedFileCount > 0;
        StatusText = Localization.Get(partial ? "StatusPartial" : "StatusDone");
        StatusBackground = partial ? WarningBackground : SuccessBackground;
        StatusForeground = partial ? WarningForeground : SuccessForeground;
    }

    public string TimeText { get; }

    public string CategorySummary { get; }

    public string DetailText { get; }

    public string FreedText { get; }

    public string StatusText { get; }

    public Brush StatusBackground { get; }

    public Brush StatusForeground { get; }

    private static string FormatTime(DateTimeOffset localTime, DateTimeOffset now, bool isEnglish)
    {
        if (isEnglish)
        {
            var culture = CultureInfo.GetCultureInfo("en-US");
            return localTime.ToString(localTime.Year == now.Year ? "MMM d, HH:mm" : "MMM d, yyyy · HH:mm", culture);
        }

        return localTime.Year == now.Year
            ? $"{localTime.Month}月{localTime.Day}日 {localTime.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : $"{localTime.Year}年{localTime.Month}月{localTime.Day}日 {localTime.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    private static string LocalizeCategoryName(string value)
    {
        if (value.StartsWith("App:", StringComparison.OrdinalIgnoreCase) &&
            AppCleanupRules.TryParseAppId(value.Substring(4), out var appKind))
        {
            return Localization.Get(GetAppNameKey(appKind));
        }

        if (Enum.TryParse<CleanCategoryKind>(value, ignoreCase: true, out var kind))
        {
            return Localization.Get($"Category_{kind}_Title");
        }

        // History written by older versions (or hand-edited files) may still use
        // localized category names; map those to the current interface language.
        CleanCategoryKind? legacyKind = value switch
        {
            "系统临时文件" or "Temporary Files" => CleanCategoryKind.SystemTemp,
            "浏览器缓存" or "Browser Cache" => CleanCategoryKind.BrowserCache,
            "应用与图形缓存" or "App & Graphics Cache" or "App & GPU Cache" => CleanCategoryKind.AppCache,
            "错误报告与日志" or "Error Reports & Logs" => CleanCategoryKind.ErrorReports,
            "回收站" or "Recycle Bin" => CleanCategoryKind.RecycleBin,
            _ => null,
        };

        return legacyKind.HasValue
            ? Localization.Get($"Category_{legacyKind.Value}_Title")
            : value;
    }

    private static string GetAppNameKey(CommonAppKind kind) => kind switch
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
}

public sealed record ConfirmationItem(string Title, string SizeDisplay);
