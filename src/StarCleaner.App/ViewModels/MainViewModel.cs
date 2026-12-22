using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using StarCleaner.Core;

namespace StarCleaner.App.ViewModels;

public enum CleanerUiState
{
    Idle,
    Scanning,
    Scanned,
    Cleaning,
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly Func<CleanCatalog> _catalogFactory;
    private readonly IRecycleBinService _recycleBinService;
    private readonly HistoryStore _historyStore;
    private readonly SettingsStore _settingsStore;
    private readonly AppCleanupContext _appContext;
    private readonly bool _isSandboxMode;
    private CleanerEngine? _engine;

    private CancellationTokenSource? _activeCts;
    private CancellationTokenSource? _appsCts;
    private bool _appsScanInProgress;
    private bool _appsCleanInProgress;
    private bool _appsHaveBeenScanned;
    private bool _appsReviewChecked;
    private bool _updatingAppsSelection;
    private bool _lastResultIsApps;
    private string _appsStatusMessage = string.Empty;
    private string _appsSummaryText = string.Empty;
    private string _appsTotalBytesDisplay = "0 B";
    private string _appsTotalLocationsDisplay = string.Empty;
    private bool _hasRunningApps;
    private string _appsRunningWarning = string.Empty;
    private CleanCategoryKind? _lastScanningKind;
    private bool _updatingSelection;

    private CleanerUiState _state = CleanerUiState.Idle;
    private ScanReport? _lastAppScanReport;
    private double _ringProgress;
    private string _ringValueText = "—";
    private string _ringCaption = string.Empty;
    private string _ringDetail = string.Empty;
    private bool _hasRingDetail;
    private string _progressMessage = string.Empty;
    private string _categorySummary = string.Empty;
    private string _locationsSummary = string.Empty;

    private bool _hasHistory;
    private string _historyTotalFreedText = "0 B";
    private string _historyCountText = string.Empty;
    private string _historyLastText = "—";
    private string _historyAverageText = "—";

    private string _resultTitle = string.Empty;
    private string _resultFreedText = "0 B";
    private string _resultSummaryText = string.Empty;
    private string _resultWarningText = string.Empty;
    private bool _hasResultWarning;

    public MainViewModel(
        Func<CleanCatalog> catalogFactory,
        IRecycleBinService recycleBinService,
        HistoryStore historyStore,
        SettingsStore settingsStore,
        AppCleanupContext appContext,
        bool isSandboxMode)
    {
        _catalogFactory = catalogFactory ?? throw new ArgumentNullException(nameof(catalogFactory));
        _recycleBinService = recycleBinService ?? throw new ArgumentNullException(nameof(recycleBinService));
        _historyStore = historyStore ?? throw new ArgumentNullException(nameof(historyStore));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _appContext = appContext ?? throw new ArgumentNullException(nameof(appContext));
        _isSandboxMode = isSandboxMode;
        Advanced = new AdvancedToolsViewModel(_appContext, _isSandboxMode);
        Update = new UpdateViewModel(_isSandboxMode);

        Categories = new ObservableCollection<CategoryViewModel>();
        HistoryEntries = new ObservableCollection<HistoryEntryViewModel>();
        Apps = new ObservableCollection<AppItemViewModel>();
        // Catalog creation probes every installed browser profile and store-app
        // cache. Use a lightweight shell first so the window can appear while the
        // real catalog is built on a background thread during the first scan.
        RebuildCategories(CreateCategoryShells());
        RebuildAppsForLanguage();

        _ringValueText = "—";
        _ringCaption = Localization.Get("RingReadyCaption");
        _progressMessage = Localization.Get("RingReadyMessage");
        _categorySummary = Localization.Get("SummaryPreparing");
        _locationsSummary = Localization.Get("SummaryPreparing");
        _historyCountText = Localization.Get("HistoryCountZero");
        _resultTitle = Localization.Get("ResultTitleDone");
        _appsStatusMessage = Localization.Get("AppsEmptyMessage");
        _appsSummaryText = Localization.Get("AppsSummaryNone");
        _appsTotalBytesDisplay = "0 B";
        _appsTotalLocationsDisplay = Localization.Format("AppsOverviewItems", 0);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? CleanCompleted;

    public event Action<string>? ToastRequested;

    public bool IsSandboxMode => _isSandboxMode;

    public AdvancedToolsViewModel Advanced { get; }

    public UpdateViewModel Update { get; }

    public AppLanguage CurrentLanguage => Localization.Current.Language;

    public ObservableCollection<CategoryViewModel> Categories { get; }

    public ObservableCollection<HistoryEntryViewModel> HistoryEntries { get; }

    public ObservableCollection<AppItemViewModel> Apps { get; }

    public ScanReport? LastScanReport { get; private set; }

    public CleanResult? LastCleanResult { get; private set; }

    public CleanerUiState State => _state;

    public bool IsIdle => _state == CleanerUiState.Idle;

    public bool IsScanning => _state == CleanerUiState.Scanning;

    public bool IsCleaning => _state == CleanerUiState.Cleaning;

    public bool IsBusy => IsScanning || IsCleaning || IsAppsBusy;

    public bool CanChangeLanguage => !IsBusy && !IsAppsBusy;

    public bool ShowScannedActions => _state == CleanerUiState.Scanned;

    public bool CanClean => _state == CleanerUiState.Scanned && !IsAppsBusy && SelectedCount > 0;

    public bool CanSelectAll => _state == CleanerUiState.Scanned && !IsAppsBusy && Categories.Any(category => category.CanToggle);

    public int SelectedCount => Categories.Count(category => category.IsSelected && category.HasData && category.IsAvailable);

    public long SelectedBytes => Categories
        .Where(category => category.IsSelected && category.HasData && category.IsAvailable)
        .Sum(category => category.Bytes);

    public long SelectedItems => Categories
        .Where(category => category.IsSelected && category.HasData && category.IsAvailable)
        .Sum(category => category.FileCount);

    public string SelectedBytesDisplay => ByteSizeFormatter.Format(SelectedBytes);

    public bool? SelectAllState
    {
        get
        {
            var selectable = Categories.Where(category => category.CanToggle).ToList();
            if (selectable.Count == 0)
            {
                return false;
            }

            var selected = selectable.Count(category => category.IsSelected);
            if (selected == 0)
            {
                return false;
            }

            return selected == selectable.Count ? true : null;
        }
    }

    public string SelectAllLabel => Localization.Get(SelectAllState == true ? "DeselectAll" : "SelectAll");

    public bool SelectedIncludesRecycleBin => Categories.Any(category =>
        category.IsSelected && category.HasData && category.IsAvailable && category.Kind == CleanCategoryKind.RecycleBin);

    public double RingProgress
    {
        get => _ringProgress;
        private set => SetField(ref _ringProgress, value);
    }

    public string RingValueText
    {
        get => _ringValueText;
        private set => SetField(ref _ringValueText, value);
    }

    public string RingCaption
    {
        get => _ringCaption;
        private set => SetField(ref _ringCaption, value);
    }

    public string RingDetail
    {
        get => _ringDetail;
        private set => SetField(ref _ringDetail, value);
    }

    public bool HasRingDetail
    {
        get => _hasRingDetail;
        private set => SetField(ref _hasRingDetail, value);
    }

    public string ProgressMessage
    {
        get => _progressMessage;
        private set => SetField(ref _progressMessage, value);
    }

    public string CategorySummary
    {
        get => _categorySummary;
        private set => SetField(ref _categorySummary, value);
    }

    public string LocationsSummary
    {
        get => _locationsSummary;
        private set => SetField(ref _locationsSummary, value);
    }

    public bool HasHistory
    {
        get => _hasHistory;
        private set
        {
            if (SetField(ref _hasHistory, value))
            {
                OnPropertyChanged(nameof(NoHistory));
            }
        }
    }

    public bool NoHistory => !HasHistory;

    public string HistoryTotalFreedText
    {
        get => _historyTotalFreedText;
        private set => SetField(ref _historyTotalFreedText, value);
    }

    public string HistoryCountText
    {
        get => _historyCountText;
        private set => SetField(ref _historyCountText, value);
    }

    public string HistoryLastText
    {
        get => _historyLastText;
        private set => SetField(ref _historyLastText, value);
    }

    public string HistoryAverageText
    {
        get => _historyAverageText;
        private set => SetField(ref _historyAverageText, value);
    }

    public bool IsAppsScanning => _appsScanInProgress;

    public bool IsAppsCleaning => _appsCleanInProgress;

    public bool IsAppsBusy => _appsScanInProgress || _appsCleanInProgress;

    public bool HasAppsBeenScanned => _appsHaveBeenScanned;

    public bool CanScanApps => !IsAppsBusy;

    public string AppsScanButtonText => Localization.Get(
        IsAppsScanning ? "AppsScanningButton" : (HasAppsBeenScanned ? "Rescan" : "AppsScanButton"));

    public bool CanReviewApps => HasAppsBeenScanned && !IsAppsBusy && !IsBusy && SelectedAppsCount > 0;

    public bool CanEditAppData => !_isSandboxMode && !IsAppsBusy;

    public string AppsStatusMessage
    {
        get => _appsStatusMessage;
        private set => SetField(ref _appsStatusMessage, value);
    }

    public string AppsSummaryText
    {
        get => _appsSummaryText;
        private set => SetField(ref _appsSummaryText, value);
    }

    public string AppsTotalBytesDisplay
    {
        get => _appsTotalBytesDisplay;
        private set => SetField(ref _appsTotalBytesDisplay, value);
    }

    public string AppsTotalLocationsDisplay
    {
        get => _appsTotalLocationsDisplay;
        private set => SetField(ref _appsTotalLocationsDisplay, value);
    }

    public bool HasRunningApps
    {
        get => _hasRunningApps;
        private set => SetField(ref _hasRunningApps, value);
    }

    public string AppsRunningWarning
    {
        get => _appsRunningWarning;
        private set => SetField(ref _appsRunningWarning, value);
    }

    public bool AppsReviewChecked
    {
        get => _appsReviewChecked;
        set
        {
            var allowed = value && HasAppsBeenScanned && !IsAppsBusy && SelectedAppsCount > 0;
            if (_appsReviewChecked == allowed)
            {
                return;
            }

            _appsReviewChecked = allowed;
            OnPropertyChanged(nameof(AppsReviewChecked));
            OnPropertyChanged(nameof(CanCleanApps));
        }
    }

    public int SelectedAppsCount => Apps.Count(app => app.HasSelectedTargets && app.HasData && !app.IsRunning);

    public long SelectedAppsBytes => Apps
        .Where(app => app.HasSelectedTargets && app.HasData && !app.IsRunning)
        .Sum(app => app.SelectedBytes);

    public string SelectedAppsBytesDisplay => ByteSizeFormatter.Format(SelectedAppsBytes);

    public int TotalSelectableAppTargets => Apps.Sum(app => app.IsRunning ? 0 : app.ToggleableTargetsCount);

    public int SelectedAppTargetsCount => Apps.Sum(app => app.IsRunning ? 0 : app.SelectedSelectableTargetsCount);

    public bool? AppsSelectAllState
    {
        get
        {
            var total = TotalSelectableAppTargets;
            if (total == 0)
            {
                return false;
            }

            var selected = SelectedAppTargetsCount;
            if (selected == 0)
            {
                return false;
            }

            return selected == total ? true : null;
        }
    }

    public string AppsSelectAllLabel => Localization.Get(AppsSelectAllState == true ? "DeselectAll" : "SelectAll");

    public string AppsFooterSummary =>
        Localization.Format("AppsSelectedTargetsSummary", SelectedAppTargetsCount, TotalSelectableAppTargets);

    public bool CanSelectAllApps => HasAppsBeenScanned && !IsAppsBusy && !IsBusy && TotalSelectableAppTargets > 0;

    public void ToggleSelectAllApps()
    {
        if (!CanSelectAllApps)
        {
            return;
        }

        var select = AppsSelectAllState != true;
        _updatingAppsSelection = true;
        try
        {
            foreach (var app in Apps)
            {
                app.SetAllTargetsSelected(select);
            }
        }
        finally
        {
            _updatingAppsSelection = false;
        }

        if (_appsReviewChecked)
        {
            _appsReviewChecked = false;
            OnPropertyChanged(nameof(AppsReviewChecked));
        }

        NotifyAppsSelectionProperties();
    }

    public bool CanCleanApps => HasAppsBeenScanned && !IsAppsBusy && !IsBusy &&
                                AppsReviewChecked && SelectedAppsCount > 0;

    public bool LastResultIsApps => _lastResultIsApps;

    public string ResultTitle
    {
        get => _resultTitle;
        private set => SetField(ref _resultTitle, value);
    }

    public string ResultFreedText
    {
        get => _resultFreedText;
        private set => SetField(ref _resultFreedText, value);
    }

    public string ResultSummaryText
    {
        get => _resultSummaryText;
        private set => SetField(ref _resultSummaryText, value);
    }

    public string ResultWarningText
    {
        get => _resultWarningText;
        private set => SetField(ref _resultWarningText, value);
    }

    public bool HasResultWarning
    {
        get => _hasResultWarning;
        private set => SetField(ref _hasResultWarning, value);
    }

    public async Task InitializeAsync()
    {
        var historyTask = RefreshHistoryAsync();
        await StartScanAsync();
        await historyTask;
    }

    /// <summary>
    /// Switches the whole interface and engine vocabulary immediately, persists the
    /// preference and restarts the scan so every label reflects the new language.
    /// </summary>
    public async Task SwitchLanguageAsync(AppLanguage language)
    {
        if (IsBusy || IsAppsBusy || language == Localization.Current.Language)
        {
            return;
        }

        var hadAppsScan = _appsHaveBeenScanned;
        Localization.Current.SetLanguage(language);
        _settingsStore.SaveLanguage(language);

        // Rebuild the catalog lazily on the next scan so switching language
        // never blocks the UI thread on package-cache inspection.
        _engine = null;
        _updatingSelection = true;
        try
        {
            RebuildCategories(CreateCategoryShells());
        }
        finally
        {
            _updatingSelection = false;
        }

        RebuildAppsForLanguage();
        Advanced.RefreshLocalization();
        Update.RefreshLocalization();
        RefreshHistory();
        ResultTitle = Localization.Get("ResultTitleDone");
        ResultFreedText = "0 B";
        ResultSummaryText = string.Empty;
        ResultWarningText = string.Empty;
        HasResultWarning = false;
        NotifySelectionProperties();
        NotifyAppsSelectionProperties();
        ToastRequested?.Invoke(Localization.Get("ToastLanguageSwitched"));

        await StartScanAsync();
        if (hadAppsScan)
        {
            await ScanAppsAsync();
        }
    }

    public async Task StartScanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _activeCts?.Dispose();
        var cts = new CancellationTokenSource();
        _activeCts = cts;

        _updatingSelection = true;
        try
        {
            foreach (var category in Categories)
            {
                category.ResetForScan();
            }
        }
        finally
        {
            _updatingSelection = false;
        }

        _state = CleanerUiState.Scanning;
        RaiseStateProperties();
        NotifySelectionProperties();

        _lastScanningKind = null;
        RingProgress = 0;
        RingValueText = "0 B";
        RingCaption = Localization.Get("RingScanningCaption");
        RingDetail = string.Empty;
        HasRingDetail = false;
        ProgressMessage = Localization.Get("MessagePreparingScan");
        CategorySummary = Localization.Get("SummaryScanning");
        LocationsSummary = Localization.Get("SummaryChecking");

        var progress = new Progress<ScanProgress>(item =>
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                OnScanProgress(item);
            }
        });

        try
        {
            if (_engine is null)
            {
                var catalog = await Task.Run(() => _catalogFactory(), cts.Token).ConfigureAwait(true);
                if (!ReferenceEquals(_activeCts, cts) || cts.IsCancellationRequested)
                {
                    return;
                }

                _engine = new CleanerEngine(catalog, _recycleBinService);
                _updatingSelection = true;
                try
                {
                    RebuildCategories();
                    foreach (var category in Categories)
                    {
                        category.ResetForScan();
                    }
                }
                finally
                {
                    _updatingSelection = false;
                }

                NotifySelectionProperties();
            }

            var report = await _engine.ScanAsync(progress, cts.Token).ConfigureAwait(true);
            if (!ReferenceEquals(_activeCts, cts) || cts.IsCancellationRequested)
            {
                return;
            }

            ApplyScanReport(report);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                ApplyScanInterrupted();
            }
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                ApplyScanFailure(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                _activeCts = null;
                cts.Dispose();
            }
        }
    }

    public void CancelScan()
    {
        if (_state != CleanerUiState.Scanning)
        {
            return;
        }

        ProgressMessage = Localization.Get("MessageStoppingScan");
        _activeCts?.Cancel();
    }

    public void ToggleSelectAll()
    {
        if (_state != CleanerUiState.Scanned)
        {
            return;
        }

        var selectable = Categories.Where(category => category.CanToggle).ToList();
        if (selectable.Count == 0)
        {
            return;
        }

        var allSelected = selectable.All(category => category.IsSelected);
        _updatingSelection = true;
        try
        {
            foreach (var category in selectable)
            {
                category.IsSelected = !allSelected;
            }
        }
        finally
        {
            _updatingSelection = false;
        }

        NotifySelectionProperties();
        UpdateSelectionSummary();
    }

    public IReadOnlyList<ConfirmationItem> BuildConfirmationItems() =>
        Categories
            .Where(category => category.IsSelected && category.HasData && category.IsAvailable)
            .Select(category => new ConfirmationItem(category.Title, ByteSizeFormatter.Format(category.Bytes)))
            .ToList();

    public IReadOnlyList<CleanCategoryKind> GetSelectedKinds() =>
        Categories
            .Where(category => category.IsSelected && category.HasData && category.IsAvailable)
            .Select(category => category.Kind)
            .ToList();

    public string BuildConfirmationSummary()
    {
        var count = SelectedCount;
        return count == 0
            ? Localization.Get("MessageNoSelection")
            : Localization.Format("ConfirmSummary", count, SelectedBytesDisplay);
    }

    private static IReadOnlyDictionary<string, ScannedFileInfo>? BuildExpectedFileSnapshot(ScanReport? report)
    {
        if (report is null)
        {
            return null;
        }

        var snapshot = new Dictionary<string, ScannedFileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in report.Categories)
        {
            foreach (var location in category.Locations)
            {
                foreach (var file in location.Files)
                {
                    snapshot[file.Path] = file;
                }
            }
        }

        return snapshot.Count == 0 ? null : snapshot;
    }

    public async Task CleanSelectedAsync(IReadOnlyList<CleanCategoryKind>? confirmedKinds = null)
    {
        if (_state != CleanerUiState.Scanned || !CanClean || IsAppsBusy || _activeCts is not null)
        {
            return;
        }

        var selected = Categories
            .Where(category => category.IsSelected && category.HasData && category.IsAvailable &&
                               (confirmedKinds is null || confirmedKinds.Contains(category.Kind)))
            .ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var kinds = selected.Select(category => category.Kind).ToList();
        var expectedCounts = selected.ToDictionary(category => category.Kind, category => category.FileCount);
        var expectedFiles = BuildExpectedFileSnapshot(LastScanReport);
        var scanTimeUtc = LastScanReport?.ScanTimeUtc;

        foreach (var category in Categories)
        {
            category.SetInteractive(false);
        }

        _state = CleanerUiState.Cleaning;
        RaiseStateProperties();
        NotifySelectionProperties();

        var cts = new CancellationTokenSource();
        _activeCts = cts;

        RingProgress = 0;
        RingValueText = "0 B";
        RingCaption = Localization.Get("RingCleaningCaption");
        RingDetail = string.Empty;
        HasRingDetail = false;
        ProgressMessage = Localization.Get("MessagePreparingClean");
        CategorySummary = Localization.Get("SummaryCleaning");
        LocationsSummary = Localization.Get("SummaryPleaseWait");

        var progress = new Progress<CleanProgress>(item =>
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                OnCleanProgress(item);
            }
        });

        CleanResult result;
        try
        {
            result = await _engine
                .CleanAsync(kinds, progress, expectedCounts, cts.Token, expectedFiles, scanTimeUtc)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            result = new CleanResult(
                DateTimeOffset.Now,
                TimeSpan.Zero,
                0,
                0,
                0,
                false,
                0,
                0,
                Array.Empty<CategoryCleanResult>(),
                new[] { Localization.Format("MessageCleanException", ex.Message) });
        }
        finally
        {
            if (ReferenceEquals(_activeCts, cts))
            {
                _activeCts = null;
                cts.Dispose();
            }
        }

        OnCleanFinished(result, kinds);
    }

    public Task RescanAfterCleanAsync() => StartScanAsync();

    private int _historyLoadVersion;

    public void RefreshHistory()
    {
        _historyLoadVersion++;
        ApplyHistory(_historyStore.Load());
    }

    private async Task RefreshHistoryAsync()
    {
        var version = ++_historyLoadVersion;
        IReadOnlyList<HistoryEntry> entries;
        try
        {
            entries = await Task.Run(() => _historyStore.Load()).ConfigureAwait(true);
        }
        catch
        {
            entries = Array.Empty<HistoryEntry>();
        }

        if (version == _historyLoadVersion)
        {
            ApplyHistory(entries);
        }
    }

    private void ApplyHistory(IReadOnlyList<HistoryEntry> entries)
    {
        HistoryEntries.Clear();
        foreach (var entry in entries)
        {
            HistoryEntries.Add(new HistoryEntryViewModel(entry));
        }

        HasHistory = HistoryEntries.Count > 0;
        var totalFreed = entries.Sum(entry => entry.FreedBytes);
        HistoryTotalFreedText = ByteSizeFormatter.Format(totalFreed);
        HistoryCountText = entries.Count > 0
            ? Localization.Format("HistoryCount", entries.Count)
            : Localization.Get("HistoryCountZero");
        HistoryLastText = entries.Count > 0 ? FormatHistoryTime(entries[0].Timestamp) : "—";
        HistoryAverageText = entries.Count > 0 ? ByteSizeFormatter.Format(totalFreed / entries.Count) : "—";
    }

    public void ClearHistory()
    {
        _historyStore.Clear();
        RefreshHistory();
        ToastRequested?.Invoke(Localization.Get("ToastHistoryCleared"));
    }

    public async Task EnsureAppsScannedAsync()
    {
        if (_appsHaveBeenScanned || IsAppsBusy)
        {
            return;
        }

        await ScanAppsAsync();
    }

    public async Task ScanAppsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _appsCts?.Dispose();
        var cts = new CancellationTokenSource();
        _appsCts = cts;
        _appsScanInProgress = true;
        _appsCleanInProgress = false;
        _appsReviewChecked = false;
        _appsHaveBeenScanned = false;
        _lastAppScanReport = null;

        _updatingAppsSelection = true;
        try
        {
            foreach (var app in Apps)
            {
                app.BeginScan();
                app.SetDataEditingEnabled(false);
            }
        }
        finally
        {
            _updatingAppsSelection = false;
        }

        AppsStatusMessage = Localization.Get("AppsPreparing");
        AppsSummaryText = Localization.Get("AppsScanningMessage");
        AppsTotalBytesDisplay = "0 B";
        AppsTotalLocationsDisplay = Localization.Format("AppsOverviewItems", 0);
        HasRunningApps = false;
        AppsRunningWarning = string.Empty;
        NotifyAppsStateProperties();
        NotifyAppsSelectionProperties();

        var progress = new Progress<ScanProgress>(item =>
        {
            if (ReferenceEquals(_appsCts, cts))
            {
                AppsStatusMessage = item.Message;
            }
        });

        try
        {
            var customRoots = AppCleanupRules.FilterValidCustomDataRoots(
                _appContext,
                _settingsStore.LoadAppDataDirectories());
            var payload = await Task.Run(async () =>
            {
                var detections = AppCleanupRules.DetectAll(_appContext, customRoots);
                var targets = detections.SelectMany(detection => detection.Targets).ToList();
                ScanReport? report = null;
                if (targets.Count > 0)
                {
                    var engine = AppCleanupEngineFactory.CreateEngine(targets);
                    report = await engine.ScanAsync(progress, cts.Token).ConfigureAwait(false);
                }

                // Sandbox mode touches only sandbox fixture folders, so real running
                // apps must not block or label the preview.
                var runningNames = _isSandboxMode
                    ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    : CommonAppProcessDetector.GetRunningProcessNames();
                return new AppScanPayload(detections, report, runningNames);
            }, cts.Token).ConfigureAwait(true);

            if (!ReferenceEquals(_appsCts, cts) || cts.IsCancellationRequested)
            {
                return;
            }

            ApplyAppScanPayload(payload);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_appsCts, cts))
            {
                _appsScanInProgress = false;
                AppsStatusMessage = Localization.Get("AppsEmptyMessage");
                NotifyAppsStateProperties();
            }
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_appsCts, cts))
            {
                _appsScanInProgress = false;
                AppsStatusMessage = Localization.Get("AppsNothingMessage");
                NotifyAppsStateProperties();
                ToastRequested?.Invoke(Localization.Format("ToastScanFailed", ex.Message));
            }
        }
        finally
        {
            if (ReferenceEquals(_appsCts, cts))
            {
                _appsCts = null;
                cts.Dispose();
            }
        }
    }

    public async Task SetAppDataDirectoryAsync(string appId, string path)
    {
        if (!CanEditAppData || !AppCleanupRules.TryParseAppId(appId, out var kind))
        {
            return;
        }

        if (!AppCleanupRules.ValidateCustomDataRoot(kind, path, _appContext, out _))
        {
            var app = Apps.FirstOrDefault(item => item.Kind == kind);
            ToastRequested?.Invoke(Localization.Format(
                "AppsInvalidCustomPath",
                app?.Name ?? appId,
                app?.ManualDataHelpText ?? string.Empty));
            return;
        }

        _settingsStore.SetAppDataDirectory(appId, path);
        ToastRequested?.Invoke(Localization.Get("AppsCustomPathApplied"));
        await ScanAppsAsync();
    }

    public async Task ClearAppDataDirectoryAsync(string appId)
    {
        if (!CanEditAppData || !AppCleanupRules.TryParseAppId(appId, out _))
        {
            return;
        }

        _settingsStore.SetAppDataDirectory(appId, null);
        ToastRequested?.Invoke(Localization.Get("AppsCustomPathCleared"));
        await ScanAppsAsync();
    }

    public IReadOnlyList<ConfirmationItem> BuildAppsConfirmationItems() =>
        Apps
            .Where(app => app.HasSelectedTargets && app.HasData && !app.IsRunning)
            .Select(app => new ConfirmationItem(app.Name, ByteSizeFormatter.Format(app.SelectedBytes)))
            .ToList();

    public string BuildAppsConfirmationSummary()
    {
        var count = SelectedAppsCount;
        return count == 0
            ? Localization.Get("AppsNoSelection")
            : Localization.Format("AppsConfirmSummary", count, SelectedAppsBytesDisplay);
    }

    public async Task CleanSelectedAppsAsync()
    {
        if (!CanCleanApps || IsAppsBusy)
        {
            return;
        }

        var runningNow = _isSandboxMode
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : await Task.Run(CommonAppProcessDetector.GetRunningProcessNames).ConfigureAwait(true);
        var selected = Apps.Where(app => app.HasSelectedTargets && app.HasData && !app.IsRunning).ToList();
        var blocked = selected
            .Where(app => CommonAppProcessDetector.IsRunning(app.Kind, runningNow))
            .Select(app => app.Name)
            .ToList();
        if (blocked.Count > 0)
        {
            var separator = Localization.Current.Language == AppLanguage.English ? ", " : "、";
            ToastRequested?.Invoke(Localization.Format("AppsStillRunningToast", string.Join(separator, blocked)));
            await ScanAppsAsync();
            return;
        }

        if (selected.Count == 0)
        {
            return;
        }

        var targets = selected.SelectMany(app => app.SelectedCleanupTargets).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        _appsScanInProgress = false;
        _appsCleanInProgress = true;
        _appsReviewChecked = false;
        foreach (var app in Apps)
        {
            app.SetInteractive(false);
            app.SetDataEditingEnabled(false);
        }

        NotifyAppsStateProperties();
        NotifyAppsSelectionProperties();
        AppsStatusMessage = Localization.Get("AppsCleaningMessage");

        _appsCts?.Dispose();
        var cts = new CancellationTokenSource();
        _appsCts = cts;
        var progress = new Progress<CleanProgress>(item =>
        {
            if (ReferenceEquals(_appsCts, cts))
            {
                AppsStatusMessage = item.Message;
            }
        });

        CleanResult result;
        try
        {
            var expectedCounts = new Dictionary<CleanCategoryKind, long>
            {
                [CleanCategoryKind.AppCache] = selected.Sum(app => app.SelectedFileCount),
            };
            var engine = AppCleanupEngineFactory.CreateEngine(targets);
            var expectedFiles = BuildExpectedFileSnapshot(_lastAppScanReport);
            var scanTimeUtc = _lastAppScanReport?.ScanTimeUtc;
            result = await engine
                .CleanAsync(new[] { CleanCategoryKind.AppCache }, progress, expectedCounts, cts.Token, expectedFiles, scanTimeUtc)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            result = new CleanResult(
                DateTimeOffset.Now,
                TimeSpan.Zero,
                0,
                0,
                0,
                false,
                0,
                0,
                Array.Empty<CategoryCleanResult>(),
                new[] { Localization.Format("MessageCleanException", ex.Message) });
        }
        finally
        {
            if (ReferenceEquals(_appsCts, cts))
            {
                _appsCts = null;
                cts.Dispose();
            }
        }

        OnAppsCleanFinished(result, selected);
    }

    public Task RescanAppsAfterCleanAsync() => ScanAppsAsync();

    private void ApplyAppScanPayload(AppScanPayload payload)
    {
        _lastAppScanReport = payload.Report;
        var locations = payload.Report?.Categories
            .SelectMany(category => category.Locations)
            .ToDictionary(location => location.Id, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, LocationScanResult>(StringComparer.OrdinalIgnoreCase);

        _updatingAppsSelection = true;
        try
        {
            for (var index = 0; index < Apps.Count && index < payload.Detections.Count; index++)
            {
                var app = Apps[index];
                var detection = payload.Detections[index];
                var running = CommonAppProcessDetector.IsRunning(app.Kind, payload.RunningNames);
                app.ApplyDetection(
                    detection,
                    locations,
                    running,
                    isInteractive: true,
                    isDataEditingEnabled: !_isSandboxMode);
            }
        }
        finally
        {
            _updatingAppsSelection = false;
        }

        _appsScanInProgress = false;
        _appsCleanInProgress = false;
        _appsHaveBeenScanned = true;
        _appsReviewChecked = false;

        var appsWithData = Apps.Count(app => app.HasData);
        var cleanableApps = Apps.Count(app => app.HasData && !app.IsRunning);
        var runningApps = Apps.Where(app => app.IsRunning).Select(app => app.Name).ToList();
        var separator = Localization.Current.Language == AppLanguage.English ? ", " : "、";

        AppsTotalBytesDisplay = ByteSizeFormatter.Format(Apps.Sum(app => app.TotalBytes));
        AppsTotalLocationsDisplay = Localization.Format("AppsOverviewItems", Apps.Sum(app => app.DataLocations));
        AppsSummaryText = appsWithData > 0
            ? Localization.Format("AppsSummaryDetected", appsWithData)
            : Localization.Get("AppsSummaryNone");
        AppsStatusMessage = cleanableApps > 0
            ? Localization.Format("AppsReadyMessage", cleanableApps)
            : Localization.Get("AppsNothingMessage");
        HasRunningApps = runningApps.Count > 0;
        AppsRunningWarning = HasRunningApps
            ? Localization.Format("AppsRunningWarning", string.Join(separator, runningApps))
            : string.Empty;

        NotifyAppsStateProperties();
        NotifyAppsSelectionProperties();
    }

    private void OnAppsCleanFinished(CleanResult result, IReadOnlyList<AppItemViewModel> selectedApps)
    {
        _appsScanInProgress = false;
        _appsCleanInProgress = false;
        _lastResultIsApps = true;
        LastCleanResult = result;

        var summaryParts = new List<string>();
        if (result.DeletedFileCount > 0)
        {
            summaryParts.Add(Localization.Format("ResultItemDeleted", ByteSizeFormatter.FormatCount(result.DeletedFileCount)));
        }

        if (result.SkippedFileCount > 0)
        {
            summaryParts.Add(Localization.Format("ResultItemSkipped", ByteSizeFormatter.FormatCount(result.SkippedFileCount)));
        }

        if (summaryParts.Count == 0)
        {
            summaryParts.Add(Localization.Get("ResultItemNoFiles"));
        }

        ResultSummaryText = string.Join(" · ", summaryParts) + Localization.Get("SentenceEnd");
        ResultFreedText = ByteSizeFormatter.Format(result.FreedBytes);
        ResultTitle = result.Errors.Count > 0 && result.FreedBytes == 0
            ? Localization.Get("ResultTitleIncomplete")
            : Localization.Get("ResultTitleDone");

        var warnings = new List<string>();
        if (result.SkippedFileCount > 0)
        {
            warnings.Add(Localization.Get("ResultWarningSkip"));
        }

        if (result.Errors.Count > 0)
        {
            warnings.AddRange(result.Errors.Distinct(StringComparer.Ordinal));
        }

        if (result.FreedBytes == 0 &&
            result.DeletedFileCount == 0 &&
            result.SkippedFileCount == 0 &&
            result.Errors.Count == 0)
        {
            warnings.Add(Localization.Get("ResultWarningNothing"));
        }

        HasResultWarning = warnings.Count > 0;
        ResultWarningText = string.Join("\n", warnings);

        if (result.DeletedFileCount > 0 || result.FreedBytes > 0)
        {
            _historyStore.Add(new HistoryEntry
            {
                Timestamp = result.StartedAt,
                FreedBytes = result.FreedBytes,
                DeletedFileCount = result.DeletedFileCount,
                SkippedFileCount = result.SkippedFileCount,
                RecycleBinCleared = false,
                Categories = selectedApps.Select(app => "App:" + app.AppId).ToList(),
            });
            RefreshHistory();
        }

        AppsStatusMessage = result.FreedBytes > 0
            ? Localization.Format("MessageFreedRescan", ByteSizeFormatter.Format(result.FreedBytes))
            : Localization.Get("MessageCleanedRescan");
        NotifyAppsStateProperties();
        NotifyAppsSelectionProperties();
        CleanCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildAppsForLanguage()
    {
        _appsCts?.Dispose();
        _appsCts = null;
        _lastAppScanReport = null;
        Apps.Clear();
        foreach (var kind in AppCleanupRules.SupportedApps)
        {
            var viewModel = new AppItemViewModel(kind);
            viewModel.SelectionChanged += OnAppSelectionChanged;
            Apps.Add(viewModel);
        }

        _appsScanInProgress = false;
        _appsCleanInProgress = false;
        _appsHaveBeenScanned = false;
        _appsReviewChecked = false;
        _hasRunningApps = false;
        _appsRunningWarning = string.Empty;
        _appsStatusMessage = Localization.Get("AppsEmptyMessage");
        _appsSummaryText = Localization.Get("AppsSummaryNone");
        _appsTotalBytesDisplay = "0 B";
        _appsTotalLocationsDisplay = Localization.Format("AppsOverviewItems", 0);
        OnPropertyChanged(nameof(AppsStatusMessage));
        OnPropertyChanged(nameof(AppsSummaryText));
        OnPropertyChanged(nameof(AppsTotalBytesDisplay));
        OnPropertyChanged(nameof(AppsTotalLocationsDisplay));
        OnPropertyChanged(nameof(HasRunningApps));
        OnPropertyChanged(nameof(AppsRunningWarning));
        NotifyAppsStateProperties();
        NotifyAppsSelectionProperties();
    }

    private void OnAppSelectionChanged(object? sender, EventArgs e)
    {
        if (_updatingAppsSelection)
        {
            return;
        }

        if (_appsReviewChecked)
        {
            _appsReviewChecked = false;
            OnPropertyChanged(nameof(AppsReviewChecked));
        }

        NotifyAppsSelectionProperties();
    }

    private void NotifyAppsStateProperties()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanClean));
        OnPropertyChanged(nameof(CanSelectAll));
        OnPropertyChanged(nameof(IsAppsScanning));
        OnPropertyChanged(nameof(IsAppsCleaning));
        OnPropertyChanged(nameof(IsAppsBusy));
        OnPropertyChanged(nameof(HasAppsBeenScanned));
        OnPropertyChanged(nameof(CanScanApps));
        OnPropertyChanged(nameof(CanEditAppData));
        OnPropertyChanged(nameof(CanChangeLanguage));
        OnPropertyChanged(nameof(AppsReviewChecked));
        OnPropertyChanged(nameof(CanCleanApps));
        OnPropertyChanged(nameof(CanReviewApps));
        OnPropertyChanged(nameof(CanSelectAllApps));
        OnPropertyChanged(nameof(AppsSelectAllState));
        OnPropertyChanged(nameof(AppsSelectAllLabel));
        OnPropertyChanged(nameof(AppsScanButtonText));
    }

    private void NotifyAppsSelectionProperties()
    {
        OnPropertyChanged(nameof(SelectedAppsCount));
        OnPropertyChanged(nameof(SelectedAppsBytes));
        OnPropertyChanged(nameof(SelectedAppsBytesDisplay));
        OnPropertyChanged(nameof(TotalSelectableAppTargets));
        OnPropertyChanged(nameof(SelectedAppTargetsCount));
        OnPropertyChanged(nameof(AppsSelectAllState));
        OnPropertyChanged(nameof(AppsSelectAllLabel));
        OnPropertyChanged(nameof(AppsFooterSummary));
        OnPropertyChanged(nameof(CanSelectAllApps));
        OnPropertyChanged(nameof(CanCleanApps));
        OnPropertyChanged(nameof(CanReviewApps));
        OnPropertyChanged(nameof(AppsReviewChecked));
    }

    private sealed record AppScanPayload(
        IReadOnlyList<AppProfileDetection> Detections,
        ScanReport? Report,
        HashSet<string> RunningNames);

    private void RebuildCategories() =>
        RebuildCategories(_engine?.Catalog.Categories ?? CreateCategoryShells());

    private void RebuildCategories(IReadOnlyList<CleanCategory> catalogCategories)
    {
        Categories.Clear();
        foreach (var category in catalogCategories)
        {
            var viewModel = new CategoryViewModel(category);
            viewModel.SelectionChanged += OnCategorySelectionChanged;
            Categories.Add(viewModel);
        }
    }

    private static IReadOnlyList<CleanCategory> CreateCategoryShells()
    {
        var kinds = new[]
        {
            CleanCategoryKind.SystemTemp,
            CleanCategoryKind.BrowserCache,
            CleanCategoryKind.AppCache,
            CleanCategoryKind.ErrorReports,
            CleanCategoryKind.RecycleBin,
        };
        var categories = new List<CleanCategory>(kinds.Length);
        foreach (var kind in kinds)
        {
            categories.Add(new CleanCategory(
                kind,
                Localization.Get($"Category_{kind}_Title"),
                Localization.Get($"Category_{kind}_Desc"),
                Localization.Get($"Category_{kind}_Note"),
                Array.Empty<CleanTarget>(),
                isRecycleBin: kind == CleanCategoryKind.RecycleBin));
        }

        return categories;
    }

    private void OnScanProgress(ScanProgress progress)
    {
        if (_lastScanningKind != progress.Kind)
        {
            _lastScanningKind = progress.Kind;
            foreach (var category in Categories)
            {
                category.SetScanTarget(category.Kind == progress.Kind);
            }
        }

        RingProgress = progress.Percent;
        RingValueText = ByteSizeFormatter.Format(progress.BytesFound);
        ProgressMessage = progress.Message;
    }

    private void ApplyScanReport(ScanReport report)
    {
        LastScanReport = report;
        _lastScanningKind = null;

        _updatingSelection = true;
        try
        {
            foreach (var category in Categories)
            {
                var result = report.Categories.FirstOrDefault(item => item.Kind == category.Kind);
                if (result is null)
                {
                    category.SetPending();
                }
                else
                {
                    category.ApplyScanResult(result, selectByDefault: true);
                }

                category.SetInteractive(true);
            }
        }
        finally
        {
            _updatingSelection = false;
        }

        _state = CleanerUiState.Scanned;
        RingProgress = 100;
        RingValueText = ByteSizeFormatter.Format(report.TotalBytes);
        RingCaption = Localization.Get(report.TotalBytes > 0 ? "RingReclaimableCaption" : "StatusAllClean");
        HasRingDetail = report.TotalItems > 0;
        RingDetail = report.TotalItems > 0
            ? Localization.Format("RingTotalItems", ByteSizeFormatter.FormatCount(report.TotalItems))
            : string.Empty;

        var activeCount = Categories.Count(category => category.HasData && category.IsAvailable);
        ProgressMessage = report.TotalBytes > 0
            ? Localization.Format("MessageFoundSelected", activeCount)
            : Localization.Get("MessageNothingFound");
        CategorySummary = report.TotalBytes > 0
            ? Localization.Format("SummaryFound", activeCount)
            : Localization.Get("SummaryNothingFound");
        LocationsSummary = Localization.Format("SummaryCheckedLocations", report.ExistingLocationCount);

        RaiseStateProperties();
        NotifySelectionProperties();
        UpdateSelectionSummary();
    }

    private void ApplyScanInterrupted()
    {
        _lastScanningKind = null;
        _updatingSelection = true;
        try
        {
            foreach (var category in Categories)
            {
                category.SetPending();
            }
        }
        finally
        {
            _updatingSelection = false;
        }

        _state = CleanerUiState.Idle;
        RingProgress = 0;
        RingValueText = "—";
        RingCaption = Localization.Get("RingScanStopped");
        RingDetail = string.Empty;
        HasRingDetail = false;
        ProgressMessage = Localization.Get("MessageScanStopped");
        CategorySummary = Localization.Get("SummaryScanStopped");
        LocationsSummary = Localization.Get("SummaryIncomplete");

        RaiseStateProperties();
        NotifySelectionProperties();
    }

    private void ApplyScanFailure(Exception exception)
    {
        _lastScanningKind = null;
        _updatingSelection = true;
        try
        {
            foreach (var category in Categories)
            {
                category.SetPending();
            }
        }
        finally
        {
            _updatingSelection = false;
        }

        _state = CleanerUiState.Idle;
        RingProgress = 0;
        RingValueText = "—";
        RingCaption = Localization.Get("RingScanIncomplete");
        RingDetail = string.Empty;
        HasRingDetail = false;
        ProgressMessage = Localization.Get("MessageScanIncomplete");
        CategorySummary = Localization.Get("SummaryScanIncomplete");
        LocationsSummary = Localization.Get("SummaryIncomplete");

        RaiseStateProperties();
        NotifySelectionProperties();
        ToastRequested?.Invoke(Localization.Format("ToastScanFailed", exception.Message));
    }

    private void OnCleanProgress(CleanProgress progress)
    {
        RingProgress = progress.Percent;
        RingValueText = ByteSizeFormatter.Format(progress.FreedBytes);
        ProgressMessage = progress.Message;
    }

    private void OnCleanFinished(CleanResult result, IReadOnlyList<CleanCategoryKind> selectedKinds)
    {
        _lastResultIsApps = false;
        LastCleanResult = result;
        _lastScanningKind = null;

        RingProgress = 100;
        RingValueText = ByteSizeFormatter.Format(result.FreedBytes);
        RingCaption = Localization.Get("RingFreedCaption");
        RingDetail = string.Empty;
        HasRingDetail = false;
        ProgressMessage = result.FreedBytes > 0
            ? Localization.Format("MessageFreedRescan", ByteSizeFormatter.Format(result.FreedBytes))
            : Localization.Get("MessageCleanedRescan");
        CategorySummary = Localization.Get("SummaryCleanDone");
        LocationsSummary = Localization.Get("SummaryRescanning");

        var summaryParts = new List<string>();
        if (result.DeletedFileCount > 0)
        {
            summaryParts.Add(Localization.Format("ResultItemDeleted", ByteSizeFormatter.FormatCount(result.DeletedFileCount)));
        }

        if (result.RecycleBinCleared)
        {
            summaryParts.Add(result.RecycleBinItemCount > 0
                ? Localization.Format("ResultItemRecycle", ByteSizeFormatter.FormatCount(result.RecycleBinItemCount))
                : Localization.Get("ResultItemRecycleEmpty"));
        }

        if (result.SkippedFileCount > 0)
        {
            summaryParts.Add(Localization.Format("ResultItemSkipped", ByteSizeFormatter.FormatCount(result.SkippedFileCount)));
        }

        if (summaryParts.Count == 0)
        {
            summaryParts.Add(Localization.Get("ResultItemNoFiles"));
        }

        ResultSummaryText = string.Join(" · ", summaryParts) + Localization.Get("SentenceEnd");
        ResultFreedText = ByteSizeFormatter.Format(result.FreedBytes);
        ResultTitle = result.Errors.Count > 0 && result.FreedBytes == 0 && !result.RecycleBinCleared
            ? Localization.Get("ResultTitleIncomplete")
            : Localization.Get("ResultTitleDone");

        var warnings = new List<string>();
        if (result.SkippedFileCount > 0)
        {
            warnings.Add(Localization.Get("ResultWarningSkip"));
        }

        if (result.Errors.Count > 0)
        {
            warnings.AddRange(result.Errors.Distinct(StringComparer.Ordinal));
        }

        if (result.FreedBytes == 0 &&
            result.DeletedFileCount == 0 &&
            result.SkippedFileCount == 0 &&
            result.Errors.Count == 0)
        {
            warnings.Add(Localization.Get("ResultWarningNothing"));
        }

        HasResultWarning = warnings.Count > 0;
        ResultWarningText = string.Join("\n", warnings);

        var shouldRecord = result.DeletedFileCount > 0 || result.RecycleBinCleared || result.FreedBytes > 0;
        if (shouldRecord)
        {
            _historyStore.Add(new HistoryEntry
            {
                Timestamp = result.StartedAt,
                FreedBytes = result.FreedBytes,
                DeletedFileCount = result.DeletedFileCount,
                SkippedFileCount = result.SkippedFileCount,
                RecycleBinCleared = result.RecycleBinCleared,
                Categories = selectedKinds.Select(kind => kind.ToString()).ToList(),
            });
            RefreshHistory();
        }

        _state = CleanerUiState.Scanned;
        RaiseStateProperties();
        NotifySelectionProperties();
        CleanCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void OnCategorySelectionChanged(object? sender, EventArgs e)
    {
        if (_updatingSelection)
        {
            return;
        }

        NotifySelectionProperties();
        UpdateSelectionSummary();
    }

    /// <summary>
    /// Keeps the overview ring and status line in sync with the current selection
    /// once a scan has finished. During scanning/cleaning the ring is owned by the
    /// engine progress and completed-clean summary instead.
    /// </summary>
    private void UpdateSelectionSummary()
    {
        if (_state != CleanerUiState.Scanned)
        {
            return;
        }

        var activeCount = Categories.Count(category => category.HasData && category.IsAvailable);
        if (activeCount == 0)
        {
            return;
        }

        var selectedCount = SelectedCount;
        var selectedItems = SelectedItems;

        RingValueText = ByteSizeFormatter.Format(SelectedBytes);
        RingCaption = Localization.Get("RingReclaimableCaption");
        HasRingDetail = selectedCount > 0 && selectedItems > 0;
        RingDetail = HasRingDetail
            ? Localization.Format("RingTotalItems", ByteSizeFormatter.FormatCount(selectedItems))
            : string.Empty;

        ProgressMessage = selectedCount == 0
            ? Localization.Get("MessageNoSelection")
            : selectedCount == activeCount
                ? Localization.Format("MessageFoundSelected", activeCount)
                : Localization.Format("MessageFoundPartial", activeCount, selectedCount);
    }

    private void RaiseStateProperties()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsScanning));
        OnPropertyChanged(nameof(IsCleaning));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanChangeLanguage));
        OnPropertyChanged(nameof(ShowScannedActions));
        OnPropertyChanged(nameof(CanClean));
        OnPropertyChanged(nameof(CanSelectAll));
        OnPropertyChanged(nameof(SelectAllState));
        OnPropertyChanged(nameof(SelectAllLabel));
        OnPropertyChanged(nameof(CanCleanApps));
        OnPropertyChanged(nameof(CanReviewApps));
    }

    private void NotifySelectionProperties()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedBytesDisplay));
        OnPropertyChanged(nameof(SelectedIncludesRecycleBin));
        OnPropertyChanged(nameof(SelectAllState));
        OnPropertyChanged(nameof(SelectAllLabel));
        OnPropertyChanged(nameof(CanClean));
        OnPropertyChanged(nameof(CanSelectAll));
    }

    private static string FormatHistoryTime(DateTimeOffset timestamp)
    {
        var local = timestamp.ToLocalTime();
        var now = DateTimeOffset.Now;
        if (Localization.Current.Language == AppLanguage.English)
        {
            return local.ToString(
                local.Year == now.Year ? "MMM d, HH:mm" : "MMM d, yyyy",
                CultureInfo.GetCultureInfo("en-US"));
        }

        return local.Year == now.Year
            ? $"{local.Month}月{local.Day}日 {local.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : $"{local.Year}年{local.Month}月{local.Day}日";
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged(string? propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
