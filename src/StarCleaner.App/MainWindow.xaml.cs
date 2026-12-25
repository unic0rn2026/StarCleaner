using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using StarCleaner.App.ViewModels;
using StarCleaner.Core;
using Localization = StarCleaner.Core.Localization;

namespace StarCleaner.App;

public partial class MainWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmWindowCornerPreferenceRound = 2;
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTop = IntPtr.Zero;
    private static readonly IntPtr HwndTopmost = new IntPtr(-1);
    private static readonly IntPtr HwndNotTopmost = new IntPtr(-2);

    private readonly MainViewModel _viewModel;
    private readonly bool _openLeftoversOnLoad;
    private readonly bool _openAppsOnLoad;
    private readonly bool _elevatedRestart;
    private readonly DispatcherTimer _toastTimer;
    private DispatcherTimer? _visibilityTimer;
    private HwndSource? _hwndSource;
    private bool _userRequestedMinimize;
    private bool _initialized;
    private bool _syncingLanguage;
    private ConfirmAction _confirmAction = ConfirmAction.None;
    private IReadOnlyList<CleanCategoryKind>? _confirmedCleanKinds;

    private enum ConfirmAction
    {
        None,
        SystemClean,
        AppsClean,
    }

    public MainWindow(MainViewModel viewModel, bool openLeftovers = false, bool openApps = false, bool elevatedRestart = false)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _openLeftoversOnLoad = openLeftovers;
        _openAppsOnLoad = openApps;
        _elevatedRestart = elevatedRestart;
        InitializeComponent();
        DataContext = _viewModel;
        StorageSenseButton.Visibility = WindowsSupport.IsStorageSenseSupported
            ? Visibility.Visible
            : Visibility.Collapsed;

        _viewModel.CleanCompleted += OnCleanCompleted;
        _viewModel.ToastRequested += ShowToast;

        _toastTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2.4),
        };
        _toastTimer.Tick += OnToastTimerTick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
            {
                if (WindowsSupport.IsWindows11OrLater)
                {
                    var preference = DwmWindowCornerPreferenceRound;
                    // DWMWA_WINDOW_CORNER_PREFERENCE is a Windows 11 attribute.
                    _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
                }

                // Borderless windows otherwise maximize over the taskbar. Constrain
                // the maximized bounds to the work area of the current monitor.
                _hwndSource = HwndSource.FromHwnd(handle);
                _hwndSource?.AddHook(WndProc);
            }
        }
        catch
        {
            // Rounded corners are a progressive enhancement only.
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;
        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmGetMinMaxInfo)
        {
            try
            {
                ApplyWorkAreaMaximizeBounds(hwnd, lParam);
                handled = true;
            }
            catch
            {
                handled = false;
            }
        }

        return IntPtr.Zero;
    }

    private static void ApplyWorkAreaMaximizeBounds(IntPtr hwnd, IntPtr lParam)
    {
        var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return;
        }

        var monitorInfo = new MonitorInfo
        {
            Size = Marshal.SizeOf<MonitorInfo>(),
        };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            return;
        }

        var work = monitorInfo.WorkArea;
        var screen = monitorInfo.MonitorArea;
        info.MaxPosition.X = Math.Abs(work.Left - screen.Left);
        info.MaxPosition.Y = Math.Abs(work.Top - screen.Top);
        info.MaxSize.X = Math.Abs(work.Right - work.Left);
        info.MaxSize.Y = Math.Abs(work.Bottom - work.Top);
        Marshal.StructureToPtr(info, lParam, fDeleteOld: true);
    }

    private bool StrongStartupActivation =>
        _elevatedRestart || _openLeftoversOnLoad || _openAppsOnLoad || ElevationService.IsElevated();

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        EnsureWindowVisible(StrongStartupActivation);
        ScheduleVisibilityRestore();
        if (_initialized)
        {
            return;
        }

        _syncingLanguage = true;
        try
        {
            LangZh.IsChecked = Localization.Current.Language == AppLanguage.Chinese;
            LangEn.IsChecked = Localization.Current.Language == AppLanguage.English;
        }
        finally
        {
            _syncingLanguage = false;
        }

        _initialized = true;
        try
        {
            // Start the language-preferred update check together with the first
            // scan so a slow disk scan cannot delay or block version reporting.
            _ = CheckUpdatesFromUiAsync();
            if (_openLeftoversOnLoad)
            {
                ShowTab(MainTab.Tools);
                _viewModel.Advanced.SelectTool(AdvancedToolKind.Leftovers);
            }

            await _viewModel.InitializeAsync();
            if (_openLeftoversOnLoad)
            {
                await _viewModel.Advanced.ScanAsync();
            }
            else if (_openAppsOnLoad)
            {
                ShowTab(MainTab.Apps);
            }
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastScanInitFailed", ex.Message));
        }
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        EnsureWindowVisible(StrongStartupActivation);
    }

    private void EnsureWindowVisible(bool bringToFront = false)
    {
        if (_userRequestedMinimize)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            // A UAC-elevated handoff can be created with SW_SHOWMINNOACTIVE by
            // the shell; restore both the WPF state and the native window.
            ShowWindow(handle, 9); // SW_RESTORE
            if (bringToFront)
            {
                ShowWindow(handle, 5); // SW_SHOW
                SetWindowPos(
                    handle,
                    HwndTopmost,
                    0,
                    0,
                    0,
                    0,
                    SwpNoMove | SwpNoSize | SwpShowWindow);
                SetWindowPos(
                    handle,
                    HwndNotTopmost,
                    0,
                    0,
                    0,
                    0,
                    SwpNoMove | SwpNoSize | SwpShowWindow);
                BringWindowToTop(handle);
            }
            else
            {
                SetWindowPos(
                    handle,
                    HwndTop,
                    0,
                    0,
                    0,
                    0,
                    SwpNoMove | SwpNoSize | SwpShowWindow);
            }
        }

        Activate();
        if (handle != IntPtr.Zero)
        {
            SetForegroundWindow(handle);
            if (bringToFront)
            {
                SwitchToThisWindow(handle, true);
            }
        }
    }

    private void ScheduleVisibilityRestore()
    {
        if (_visibilityTimer is not null || _userRequestedMinimize)
        {
            return;
        }

        // After a UAC handoff the shell can minimize or deactivate the new
        // process slightly after Loaded/ContentRendered. Re-assert the normal
        // visible state and top z-order for a short startup settling window.
        var intervals = StrongStartupActivation
            ? new[] { 150, 350, 500, 700 }
            : new[] { 450 };
        var tickIndex = 0;
        _visibilityTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(intervals[0]),
        };
        _visibilityTimer.Tick += (_, _) =>
        {
            if (_userRequestedMinimize)
            {
                StopVisibilityTimer();
                return;
            }

            EnsureWindowVisible(StrongStartupActivation);
            tickIndex++;
            if (tickIndex >= intervals.Length)
            {
                StopVisibilityTimer();
                return;
            }

            if (_visibilityTimer is not null)
            {
                _visibilityTimer.Interval = TimeSpan.FromMilliseconds(intervals[tickIndex]);
            }
        };
        _visibilityTimer.Start();
    }

    private void StopVisibilityTimer()
    {
        if (_visibilityTimer is null)
        {
            return;
        }

        _visibilityTimer.Stop();
        _visibilityTimer = null;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        StopVisibilityTimer();
        if (_viewModel.IsCleaning || _viewModel.IsAppsCleaning)
        {
            e.Cancel = true;
            ShowToast(Localization.Get("ToastClosingWhileCleaning"));
            return;
        }

        if (_viewModel.IsScanning)
        {
            _viewModel.CancelScan();
        }

        _toastTimer.Stop();
    }

    private void ContentHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CleanView is null || HistoryView is null || AppsView is null || AdvancedView is null)
        {
            return;
        }

        var contentWidth = Math.Min(Math.Max(e.NewSize.Width, 0), 1360);
        if (contentWidth > 0)
        {
            CleanView.Width = contentWidth;
            HistoryView.Width = contentWidth;
            AppsView.Width = contentWidth;
            AdvancedView.Width = contentWidth;
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            _userRequestedMinimize = false;
        }

        if (MaximizeGlyph is null || MaximizeButton is null)
        {
            return;
        }

        UpdateMaximizeButtonState();
    }

    private void UpdateMaximizeButtonState()
    {
        if (MaximizeGlyph is null || MaximizeButton is null)
        {
            return;
        }

        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Text = maximized ? "\uE923" : "\uE922";
        var description = Localization.Get(maximized ? "Restore" : "Maximize");
        MaximizeButton.ToolTip = description;
        AutomationProperties.SetName(MaximizeButton, description);
    }

    private async void LanguageZh_Checked(object sender, RoutedEventArgs e) =>
        await SwitchLanguageFromUiAsync(AppLanguage.Chinese);

    private async void LanguageEn_Checked(object sender, RoutedEventArgs e) =>
        await SwitchLanguageFromUiAsync(AppLanguage.English);

    private async Task SwitchLanguageFromUiAsync(AppLanguage language)
    {
        if (_syncingLanguage || !_initialized || language == _viewModel.CurrentLanguage)
        {
            return;
        }

        try
        {
            await _viewModel.SwitchLanguageAsync(language);
            UpdateMaximizeButtonState();
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (UpdateStatusOverlay.Visibility == Visibility.Visible)
            {
                UpdateStatusOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (ResidualConfirmOverlay.Visibility == Visibility.Visible)
            {
                ResidualConfirmOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (ConfirmOverlay.Visibility == Visibility.Visible)
            {
                _confirmAction = ConfirmAction.None;
                ConfirmOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (HistoryClearOverlay.Visibility == Visibility.Visible)
            {
                HistoryClearOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (ToolsOverlay.Visibility == Visibility.Visible)
            {
                ToolsOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
            else if (DonateOverlay.Visibility == Visibility.Visible)
            {
                DonateOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.F5 && !AnyOverlayVisible())
        {
            e.Handled = true;
            if (AppsView.Visibility == Visibility.Visible)
            {
                _ = ScanAppsFromUiAsync();
            }
            else if (AdvancedView.Visibility == Visibility.Visible)
            {
                _ = _viewModel.Advanced.ScanAsync();
            }
            else if (!_viewModel.IsBusy)
            {
                _ = StartScanFromUiAsync();
            }
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        _userRequestedMinimize = true;
        WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private enum MainTab
    {
        Cleanup,
        Apps,
        Tools,
        History,
    }

    private void NavClean_Checked(object sender, RoutedEventArgs e) => ShowTab(MainTab.Cleanup);

    private void NavHistory_Checked(object sender, RoutedEventArgs e) => ShowTab(MainTab.History);

    private void NavApps_Checked(object sender, RoutedEventArgs e) => ShowTab(MainTab.Apps);

    private void NavTools_Checked(object sender, RoutedEventArgs e) => ShowTab(MainTab.Tools);

    private void ShowTab(MainTab tab)
    {
        if (CleanView is null || HistoryView is null || AppsView is null || AdvancedView is null)
        {
            return;
        }

        CleanView.Visibility = tab == MainTab.Cleanup ? Visibility.Visible : Visibility.Collapsed;
        AppsView.Visibility = tab == MainTab.Apps ? Visibility.Visible : Visibility.Collapsed;
        HistoryView.Visibility = tab == MainTab.History ? Visibility.Visible : Visibility.Collapsed;
        AdvancedView.Visibility = tab == MainTab.Tools ? Visibility.Visible : Visibility.Collapsed;
        NavClean.IsChecked = tab == MainTab.Cleanup;
        NavApps.IsChecked = tab == MainTab.Apps;
        NavHistory.IsChecked = tab == MainTab.History;
        NavTools.IsChecked = tab == MainTab.Tools;

        if (tab == MainTab.History)
        {
            _viewModel.RefreshHistory();
        }
        else if (tab == MainTab.Apps)
        {
            _ = EnsureAppsScannedFromUiAsync();
        }
    }

    private async Task EnsureAppsScannedFromUiAsync()
    {
        if (_viewModel.HasAppsBeenScanned || _viewModel.IsAppsBusy)
        {
            return;
        }

        await ScanAppsFromUiAsync();
    }

    private async Task ScanAppsFromUiAsync()
    {
        if (_viewModel.IsAppsBusy)
        {
            return;
        }

        try
        {
            await _viewModel.ScanAppsAsync();
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastScanFailed", ex.Message));
        }
    }

    private void AppsSelectAll_Click(object sender, RoutedEventArgs e) => _viewModel.ToggleSelectAllApps();

    private void AdvancedTool_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } &&
            Enum.TryParse<AdvancedToolKind>(tag, out var kind))
        {
            _viewModel.Advanced.SelectTool(kind);
        }
    }

    private async void AdvancedScan_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.Advanced.ScanAsync();
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastScanFailed", ex.Message));
        }
    }

    private void ResidualSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (AnyOverlayVisible() || _viewModel.Advanced.IsBusy)
        {
            return;
        }

        _viewModel.Advanced.ToggleSelectAllResiduals();
    }

    private void ElevationRestart_Click(object sender, RoutedEventArgs e)
    {
        if (AnyOverlayVisible() || _viewModel.Advanced.IsBusy || _viewModel.Advanced.IsElevated)
        {
            return;
        }

        if (ElevationService.TryRestartElevated(out var cancelled, out var error, "--open-leftovers"))
        {
            Application.Current.Shutdown();
            return;
        }

        if (cancelled)
        {
            ShowToast(Localization.Get("AdvancedElevationCancelled"));
        }
        else
        {
            ShowToast(Localization.Format("AdvancedElevationFailed", error ?? string.Empty));
        }
    }

    private void AdvancedDispose_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.Advanced.CanDisposeResiduals || AnyOverlayVisible())
        {
            return;
        }

        ResidualConfirmOverlay.Visibility = Visibility.Visible;
    }

    private void ResidualConfirmCancel_Click(object sender, RoutedEventArgs e)
    {
        ResidualConfirmOverlay.Visibility = Visibility.Collapsed;
    }

    private void ResidualConfirmOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            ResidualConfirmOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void ResidualConfirmDispose_Click(object sender, RoutedEventArgs e)
    {
        if (ResidualConfirmOverlay.Visibility != Visibility.Visible)
        {
            return;
        }

        ResidualConfirmOverlay.Visibility = Visibility.Collapsed;
        try
        {
            var result = await _viewModel.Advanced.DisposeSelectedResidualsAsync();
            if (result is null)
            {
                return;
            }

            if (result.Failed == 0 && result.Skipped == 0)
            {
                ShowToast(Localization.Format("AdvancedDisposeResultSuccess", result.Succeeded));
            }
            else if (result.AccessDenied > 0 && !_viewModel.Advanced.IsElevated)
            {
                ShowToast(Localization.Format(
                    "AdvancedDisposeResultAccessDenied",
                    result.Succeeded,
                    result.Skipped,
                    result.Failed));
            }
            else if (result.Succeeded == 0 && result.Skipped == 0)
            {
                ShowToast(Localization.Format("AdvancedDisposeResultFailed", result.Failed));
            }
            else
            {
                ShowToast(Localization.Format("AdvancedDisposeResultMixed", result.Succeeded, result.Skipped, result.Failed));
            }
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastScanFailed", ex.Message));
        }
    }

    private void OpenLargeFileFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LargeFileEntryViewModel item })
        {
            OpenInExplorer(item.FullPath);
        }
    }

    private void OpenDuplicateFileFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DuplicateFileEntryViewModel item })
        {
            OpenInExplorer(item.FullPath);
        }
    }

    private void OpenResidualLocation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LeftoverEntryViewModel item })
        {
            OpenInExplorer(item.OpenPath);
        }
    }

    private void OpenInExplorer(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || (!File.Exists(filePath) && !Directory.Exists(filePath)))
        {
            return;
        }

        try
        {
            // Use the shell API to open the parent folder and select the item in
            // the existing Explorer window. Spawning a second explorer.exe from
            // a portable runtime working directory can fail with 0xc0000142.
            var hr = SHParseDisplayName(filePath, IntPtr.Zero, out var pidl, 0, out _);
            if (hr == 0 && pidl != IntPtr.Zero)
            {
                try
                {
                    if (SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0)
                    {
                        return;
                    }
                }
                finally
                {
                    ILFree(pidl);
                }
            }

            var explorerPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = File.Exists(explorerPath) ? explorerPath : "explorer.exe",
                Arguments = "/select,\"" + filePath.Replace("\"", string.Empty) + "\"",
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute = false,
            });
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastToolLaunchFailed", ex.Message));
        }
    }

    private async void ScanApps_Click(object sender, RoutedEventArgs e)
    {
        if (AnyOverlayVisible())
        {
            return;
        }

        await ScanAppsFromUiAsync();
    }

    private void ExpandApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppItemViewModel app })
        {
            app.IsExpanded = !app.IsExpanded;
        }
    }

    private async void PickAppDataFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AppItemViewModel app } || !_viewModel.CanEditAppData)
        {
            return;
        }

        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = app.ManualDataDialogDescription,
            ShowNewFolderButton = false,
        };
        var initialFolder = ResolveInitialAppDataFolder(app);
        if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
        {
            dialog.SelectedPath = initialFolder;
        }

        var owner = new WindowHandleWrapper(new WindowInteropHelper(this).Handle);
        if (dialog.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            return;
        }

        try
        {
            await _viewModel.SetAppDataDirectoryAsync(app.AppId, dialog.SelectedPath);
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message);
        }
    }

    private static string ResolveInitialAppDataFolder(AppItemViewModel app)
    {
        if (app.HasCustomDataRoot &&
            !string.IsNullOrWhiteSpace(app.Detection?.CustomDataRoot) &&
            Directory.Exists(app.Detection.CustomDataRoot))
        {
            return app.Detection.CustomDataRoot;
        }

        // WeChat and QQ data normally lives in Documents; the other apps keep their
        // data under LocalAppData. Starting there avoids hidden-folder navigation.
        return app.Kind is CommonAppKind.WeChat or CommonAppKind.QQ
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    }

    private async void ResetAppDataFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AppItemViewModel app } || !_viewModel.CanEditAppData)
        {
            return;
        }

        try
        {
            await _viewModel.ClearAppDataDirectoryAsync(app.AppId);
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message);
        }
    }

    private async void StartScan_Click(object sender, RoutedEventArgs e)
    {
        if (AnyOverlayVisible())
        {
            return;
        }

        await StartScanFromUiAsync();
    }

    private async Task StartScanFromUiAsync()
    {
        if (_viewModel.IsBusy)
        {
            return;
        }

        try
        {
            await _viewModel.StartScanAsync();
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastScanStartFailed", ex.Message));
        }
    }

    private void StopScan_Click(object sender, RoutedEventArgs e) => _viewModel.CancelScan();

    private void SelectAll_Click(object sender, RoutedEventArgs e) => _viewModel.ToggleSelectAll();

    private void ExpandCategory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: CategoryViewModel category } && category.HasDetails)
        {
            category.IsExpanded = !category.IsExpanded;
        }
    }

    private bool TryElevateForCleanup(bool apps)
    {
        if (ElevationService.IsElevated() || _viewModel.IsSandboxMode)
        {
            return false;
        }

        var message = Localization.Get(apps ? "ElevateAppsPrompt" : "ElevateSystemPrompt");
        var answer = MessageBox.Show(
            this,
            message,
            Localization.Get("ElevateCleanupTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return false;
        }

        if (ElevationService.TryRestartElevated(out var cancelled, out var error, apps ? "--open-apps" : null))
        {
            Application.Current.Shutdown();
            return true;
        }

        ShowToast(cancelled
            ? Localization.Get("ElevateRestartCancelled")
            : Localization.Format("ElevateRestartFailed", error ?? string.Empty));
        return true;
    }

    private void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanClean || _viewModel.IsBusy)
        {
            return;
        }

        if (TryElevateForCleanup(false))
        {
            return;
        }

        _confirmAction = ConfirmAction.SystemClean;
        _confirmedCleanKinds = _viewModel.GetSelectedKinds();
        ConfirmTitleText.Text = Localization.Get("ConfirmTitle");
        ConfirmSafeNoteText.Text = Localization.Get("ConfirmSafeNote");
        ConfirmSummaryText.Text = _viewModel.BuildConfirmationSummary();
        ConfirmItemsList.ItemsSource = _viewModel.BuildConfirmationItems();
        RecycleWarningBox.Visibility = _viewModel.SelectedIncludesRecycleBin
            ? Visibility.Visible
            : Visibility.Collapsed;
        ConfirmOverlay.Visibility = Visibility.Visible;
    }

    private void AppsClean_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.CanCleanApps || _viewModel.IsAppsBusy)
        {
            return;
        }

        if (TryElevateForCleanup(true))
        {
            return;
        }

        _confirmAction = ConfirmAction.AppsClean;
        _confirmedCleanKinds = null;
        ConfirmTitleText.Text = Localization.Get("AppsConfirmTitle");
        ConfirmSafeNoteText.Text = Localization.Get("AppsConfirmNote");
        ConfirmSummaryText.Text = _viewModel.BuildAppsConfirmationSummary();
        ConfirmItemsList.ItemsSource = _viewModel.BuildAppsConfirmationItems();
        RecycleWarningBox.Visibility = Visibility.Collapsed;
        ConfirmOverlay.Visibility = Visibility.Visible;
    }

    private void CancelConfirm_Click(object sender, RoutedEventArgs e)
    {
        _confirmAction = ConfirmAction.None;
        _confirmedCleanKinds = null;
        ConfirmOverlay.Visibility = Visibility.Collapsed;
    }

    private void ConfirmOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            _confirmAction = ConfirmAction.None;
            _confirmedCleanKinds = null;
            ConfirmOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void ModalCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private async void ConfirmClean_Click(object sender, RoutedEventArgs e)
    {
        var action = _confirmAction;
        _confirmAction = ConfirmAction.None;
        var confirmedCleanKinds = _confirmedCleanKinds;
        _confirmedCleanKinds = null;
        ConfirmOverlay.Visibility = Visibility.Collapsed;

        try
        {
            if (action == ConfirmAction.AppsClean)
            {
                if (!_viewModel.CanCleanApps || _viewModel.IsAppsBusy)
                {
                    return;
                }

                await _viewModel.CleanSelectedAppsAsync();
            }
            else if (action == ConfirmAction.SystemClean)
            {
                if (!_viewModel.CanClean || _viewModel.IsBusy)
                {
                    return;
                }

                if (confirmedCleanKinds is null ||
                    !confirmedCleanKinds.SequenceEqual(_viewModel.GetSelectedKinds()))
                {
                    ShowToast(Localization.Get("ToastSelectionChanged"));
                    return;
                }

                await _viewModel.CleanSelectedAsync(confirmedCleanKinds);
            }
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastCleanFailed", ex.Message));
        }
    }

    private void OnCleanCompleted(object? sender, EventArgs e)
    {
        ResultOverlay.Visibility = Visibility.Visible;
    }

    private async void FinishResult_Click(object sender, RoutedEventArgs e)
    {
        ResultOverlay.Visibility = Visibility.Collapsed;
        if (_viewModel.LastResultIsApps)
        {
            await ScanAppsFromUiAsync();
        }
        else
        {
            await StartScanFromUiAsync();
        }
    }

    private async Task CheckUpdatesFromUiAsync()
    {
        try
        {
            await _viewModel.Update.CheckForUpdatesAsync();
        }
        catch
        {
            // Startup update checks are best-effort and must stay silent.
        }
    }

    private void UpdateStatus_Click(object sender, RoutedEventArgs e)
    {
        UpdateStatusOverlay.Visibility = UpdateStatusOverlay.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void UpdateStatusOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            UpdateStatusOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void RecheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.Update.CanRecheck)
        {
            return;
        }

        try
        {
            await _viewModel.Update.CheckForUpdatesAsync(force: true);
        }
        catch
        {
            // Status is reflected in the popup.
        }
    }

    private async void UpdateInstall_Click(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.Update.CanUpdate)
        {
            return;
        }

        UpdateStatusOverlay.Visibility = Visibility.Collapsed;
        try
        {
            var result = await _viewModel.Update.InstallLatestAsync();
            if (result.Started)
            {
                Application.Current.Shutdown();
                return;
            }

            if (!string.IsNullOrWhiteSpace(result.Error))
            {
                ShowToast(Localization.Format("UpdateFailed", result.Error));
            }
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("UpdateFailed", ex.Message));
        }
    }

    private void Donate_Click(object sender, RoutedEventArgs e)
    {
        if (AnyOverlayVisible())
        {
            return;
        }

        DonateOverlay.Visibility = Visibility.Visible;
    }

    private void CloseDonate_Click(object sender, RoutedEventArgs e)
    {
        DonateOverlay.Visibility = Visibility.Collapsed;
    }

    private void DonateOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            DonateOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        if (AnyOverlayVisible())
        {
            return;
        }

        ToolsOverlay.Visibility = Visibility.Visible;
    }

    private void CloseTools_Click(object sender, RoutedEventArgs e)
    {
        ToolsOverlay.Visibility = Visibility.Collapsed;
    }

    private void ToolsOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            ToolsOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void OpenDiskCleanup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var cleanMgrPath = Path.Combine(windowsDirectory, "System32", "cleanmgr.exe");
            if (!File.Exists(cleanMgrPath))
            {
                ShowToast(Localization.Get("ToastDiskCleanupUnavailable"));
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = cleanMgrPath,
                UseShellExecute = true,
            });
            ToolsOverlay.Visibility = Visibility.Collapsed;
            ShowToast(Localization.Get("ToastDiskCleanupOpened"));
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastToolLaunchFailed", ex.Message));
        }
    }

    private void OpenStorageSense_Click(object sender, RoutedEventArgs e)
    {
        if (!WindowsSupport.IsStorageSenseSupported)
        {
            ShowToast(Localization.Get("ToastStorageSenseUnsupported"));
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:storagesense",
                UseShellExecute = true,
            });
            ToolsOverlay.Visibility = Visibility.Collapsed;
            ShowToast(Localization.Get("ToastStorageSenseOpened"));
        }
        catch (Exception ex)
        {
            ShowToast(Localization.Format("ToastToolLaunchFailed", ex.Message));
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.HasHistory)
        {
            HistoryClearOverlay.Visibility = Visibility.Visible;
        }
    }

    private void CancelClearHistory_Click(object sender, RoutedEventArgs e)
    {
        HistoryClearOverlay.Visibility = Visibility.Collapsed;
    }

    private void HistoryClearOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
        {
            HistoryClearOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void ConfirmClearHistory_Click(object sender, RoutedEventArgs e)
    {
        HistoryClearOverlay.Visibility = Visibility.Collapsed;
        _viewModel.ClearHistory();
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void OnToastTimerTick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        Toast.Visibility = Visibility.Collapsed;
    }

    private bool AnyOverlayVisible() =>
        UpdateStatusOverlay.Visibility == Visibility.Visible ||
        ConfirmOverlay.Visibility == Visibility.Visible ||
        ResidualConfirmOverlay.Visibility == Visibility.Visible ||
        ResultOverlay.Visibility == Visibility.Visible ||
        HistoryClearOverlay.Visibility == Visibility.Visible ||
        ToolsOverlay.Visibility == Visibility.Visible ||
        DonateOverlay.Visibility == Visibility.Visible;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszName,
        IntPtr pbc,
        out IntPtr ppidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea;
        public NativeRect WorkArea;
        public uint Flags;
    }
}

internal sealed class WindowHandleWrapper : System.Windows.Forms.IWin32Window
{
    public WindowHandleWrapper(IntPtr handle)
    {
        Handle = handle;
    }

    public IntPtr Handle { get; }
}
