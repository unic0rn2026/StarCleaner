using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using StarCleaner.Core;

namespace StarCleaner.App.ViewModels;

public enum AdvancedToolKind
{
    LargeFiles,
    Duplicates,
    Leftovers,
}

public sealed class LargeFileEntryViewModel
{
    public LargeFileEntryViewModel(LargeFileItem item)
    {
        FullPath = item.Path;
        Name = System.IO.Path.GetFileName(item.Path);
        Path = item.Path;
        SizeDisplay = ByteSizeFormatter.Format(item.SizeBytes);
        ModifiedDisplay = item.LastWriteTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }

    public string FullPath { get; }

    public string Name { get; }

    public string Path { get; }

    public string SizeDisplay { get; }

    public string ModifiedDisplay { get; }
}

public sealed class DuplicateFileEntryViewModel
{
    public DuplicateFileEntryViewModel(DuplicateFileItem item)
    {
        FullPath = item.Path;
        Name = System.IO.Path.GetFileName(item.Path);
        Path = item.Path;
        SizeDisplay = ByteSizeFormatter.Format(item.SizeBytes);
    }

    public string FullPath { get; }

    public string Name { get; }

    public string Path { get; }

    public string SizeDisplay { get; }
}

public sealed class DuplicateGroupViewModel
{
    public DuplicateGroupViewModel(DuplicateGroup group)
    {
        Header = Localization.Format(
            "AdvancedDupGroupHeader",
            group.Files.Count,
            ByteSizeFormatter.Format(group.FileSizeBytes),
            ByteSizeFormatter.Format(group.WastedBytes));
        Files = group.Files.Select(item => new DuplicateFileEntryViewModel(item)).ToList();
    }

    public string Header { get; }

    public IReadOnlyList<DuplicateFileEntryViewModel> Files { get; }
}

public sealed class LeftoverEntryViewModel : INotifyPropertyChanged
{
    private readonly Action<bool>? _checkedChanged;
    private bool _isChecked;

    public LeftoverEntryViewModel(ResidualItem item, bool isChecked, Action<bool>? checkedChanged = null, bool isElevated = false)
    {
        Item = item;
        _checkedChanged = checkedChanged;
        _isChecked = isChecked && item.Action is not null;
        Title = item.DisplayName;
        Meta = item.Detail;
        ReasonText = Localization.Get($"ResidualReason_{item.Kind}");
        Location = item.Location;
        Source = item.Source;
        OpenPath = item.OpenPath;
        CanOpen = !string.IsNullOrWhiteSpace(item.OpenPath) &&
                  (File.Exists(item.OpenPath) || Directory.Exists(item.OpenPath));
        CanDispose = item.Action is not null;
        NeedsElevation = ResidualElevation.RequiresElevation(item.Action);
        ShowElevationTag = NeedsElevation && !isElevated;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ResidualItem Item { get; }

    public string Title { get; }

    public string Meta { get; }

    public string ReasonText { get; }

    public string Location { get; }

    public string Source { get; }

    public string? OpenPath { get; }

    public bool CanOpen { get; }

    public bool CanDispose { get; }

    public bool NeedsElevation { get; }

    public bool ShowElevationTag { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            var next = value && CanDispose;
            if (_isChecked == next)
            {
                return;
            }

            _isChecked = next;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            _checkedChanged?.Invoke(next);
        }
    }
}

/// <summary>
/// Read-only advanced tools: large files, duplicate files and residual checks.
/// Nothing in this view model deletes files or registry entries.
/// </summary>
public sealed class AdvancedToolsViewModel : INotifyPropertyChanged
{
    private static readonly long LargeFileMinimumBytes = 50L * 1024 * 1024;
    private static readonly long DuplicateMinimumBytes = 1L * 1024 * 1024;

    private readonly AppCleanupContext _context;
    private readonly bool _isSandbox;
    private readonly bool _isElevated;

    private AdvancedToolKind _selectedTool = AdvancedToolKind.LargeFiles;
    private bool _isBusy;
    private string _errorMessage = string.Empty;

    private IReadOnlyList<LargeFileItem> _largeRaw = Array.Empty<LargeFileItem>();
    private IReadOnlyList<DuplicateGroup> _duplicatesRaw = Array.Empty<DuplicateGroup>();
    private IReadOnlyList<ResidualItem> _leftoversRaw = Array.Empty<ResidualItem>();
    private bool _largeScanned;
    private bool _duplicatesScanned;
    private bool _leftoversScanned;
    private readonly HashSet<string> _selectedResidualKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressResidualSelection;

    public AdvancedToolsViewModel(AppCleanupContext context, bool isSandbox, bool? isElevated = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _isSandbox = isSandbox;
        _isElevated = isElevated ?? ElevationService.IsElevated();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<LargeFileEntryViewModel> LargeFiles { get; } = new();

    public ObservableCollection<DuplicateGroupViewModel> DuplicateGroups { get; } = new();

    public ObservableCollection<LeftoverEntryViewModel> Leftovers { get; } = new();

    public AdvancedToolKind SelectedTool => _selectedTool;

    public bool IsLargeFilesSelected => _selectedTool == AdvancedToolKind.LargeFiles;

    public bool IsDuplicatesSelected => _selectedTool == AdvancedToolKind.Duplicates;

    public bool IsLeftoversSelected => _selectedTool == AdvancedToolKind.Leftovers;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value)
            {
                return;
            }

            _isBusy = value;
            OnPropertyChanged();
            NotifyComputed();
        }
    }

    public bool CanScan => !IsBusy;

    public string ToolTitle => _selectedTool switch
    {
        AdvancedToolKind.LargeFiles => Localization.Get("AdvancedLargeTitle"),
        AdvancedToolKind.Duplicates => Localization.Get("AdvancedDupTitle"),
        _ => Localization.Get("AdvancedLeftTitle"),
    };

    public string ToolDescription => _selectedTool switch
    {
        AdvancedToolKind.LargeFiles => Localization.Get("AdvancedLargeDesc"),
        AdvancedToolKind.Duplicates => Localization.Get("AdvancedDupDesc"),
        _ => Localization.Get("AdvancedLeftDesc"),
    };

    public string PrimaryButtonText => IsBusy
        ? Localization.Get("AdvancedScanning")
        : HasResultForCurrentTool
            ? Localization.Get("AdvancedRescan")
            : Localization.Get("AdvancedScan");

    public string Intro => Localization.Get("AdvancedIntro");

    public string Badge => Localization.Get("AdvancedBadge");

    public string BadgeRight => Localization.Get("AdvancedBadgeRight");

    public string SafetyNote => Localization.Get("AdvancedSafetyNote");

    public string FooterNote => Localization.Get("AdvancedFooterNote");

    public bool ShowResidualActions => IsLeftoversSelected && HasResultForCurrentTool && _leftoversRaw.Count > 0;

    public bool CanSelectResiduals => ShowResidualActions && !IsBusy && _leftoversRaw.Any(item => item.Action is not null);

    public bool? ResidualSelectAllState
    {
        get
        {
            var selectable = Leftovers.Where(entry => entry.CanDispose).ToList();
            if (selectable.Count == 0)
            {
                return false;
            }

            var selected = selectable.Count(entry => entry.IsChecked);
            if (selected == 0)
            {
                return false;
            }

            return selected == selectable.Count ? true : null;
        }
    }

    public string ResidualSelectAllLabel =>
        Localization.Get(ResidualSelectAllState == true ? "DeselectAll" : "SelectAll");

    public int SelectedResidualCount => Leftovers.Count(entry => entry.IsChecked && entry.CanDispose);

    public string SelectedResidualSummary => Localization.Format("AdvancedResidualSelectedSummary", SelectedResidualCount);

    public bool CanDisposeResiduals => !IsBusy && !_isSandbox && SelectedResidualCount > 0;

    public string ResidualDisposeButtonText => Localization.Format("AdvancedDisposeButton", SelectedResidualCount);

    public bool IsElevated => _isElevated;

    public bool ShowElevationPrompt => !_isSandbox && !_isElevated && IsLeftoversSelected;

    public string ElevationHint => Localization.Get("AdvancedElevationHint");

    public string ElevationButtonText => Localization.Get("AdvancedElevationButton");

    public int SelectedResidualNeedsElevationCount =>
        Leftovers.Count(entry => entry.IsChecked && entry.CanDispose && entry.NeedsElevation);

    public bool HasSelectedResidualsNeedingElevation =>
        !_isElevated && SelectedResidualNeedsElevationCount > 0;

    public string ResidualElevationConfirmNote =>
        Localization.Format("AdvancedElevationConfirmNote", SelectedResidualNeedsElevationCount);

    public IReadOnlyList<LeftoverEntryViewModel> SelectedResidualEntries =>
        Leftovers.Where(entry => entry.IsChecked && entry.CanDispose).ToList();

    public bool HasResultForCurrentTool => _selectedTool switch
    {
        AdvancedToolKind.LargeFiles => _largeScanned,
        AdvancedToolKind.Duplicates => _duplicatesScanned,
        _ => _leftoversScanned,
    };

    public int ResultsCount => _selectedTool switch
    {
        AdvancedToolKind.LargeFiles => _largeRaw.Count,
        AdvancedToolKind.Duplicates => _duplicatesRaw.Count,
        _ => _leftoversRaw.Count,
    };

    public bool ShowEmptyState => !HasResultForCurrentTool || ResultsCount == 0;

    public string EmptyStateText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_errorMessage))
            {
                return _errorMessage;
            }

            if (!HasResultForCurrentTool)
            {
                return Localization.Get("AdvancedEmptyHint");
            }

            return _selectedTool switch
            {
                AdvancedToolKind.LargeFiles => Localization.Get("AdvancedLargeEmpty"),
                AdvancedToolKind.Duplicates => Localization.Get("AdvancedDupEmpty"),
                _ => Localization.Get("AdvancedLeftEmpty"),
            };
        }
    }

    public string ResultSummary
    {
        get
        {
            if (!HasResultForCurrentTool)
            {
                return string.Empty;
            }

            return _selectedTool switch
            {
                AdvancedToolKind.LargeFiles => Localization.Format(
                    "AdvancedLargeSummary",
                    _largeRaw.Count,
                    ByteSizeFormatter.Format(_largeRaw.Sum(item => item.SizeBytes))),
                AdvancedToolKind.Duplicates => Localization.Format(
                    "AdvancedDupSummary",
                    _duplicatesRaw.Count,
                    ByteSizeFormatter.Format(_duplicatesRaw.Sum(group => group.WastedBytes))),
                _ => Localization.Format("AdvancedLeftSummary", _leftoversRaw.Count),
            };
        }
    }

    public void SelectTool(AdvancedToolKind tool)
    {
        if (IsBusy || _selectedTool == tool)
        {
            return;
        }

        _selectedTool = tool;
        _errorMessage = string.Empty;
        OnPropertyChanged(nameof(SelectedTool));
        OnPropertyChanged(nameof(IsLargeFilesSelected));
        OnPropertyChanged(nameof(IsDuplicatesSelected));
        OnPropertyChanged(nameof(IsLeftoversSelected));
        NotifyComputed();
    }

    public void RefreshLocalization()
    {
        RebuildLargeFiles();
        RebuildDuplicateGroups();
        RebuildLeftovers();
        NotifyComputed();
    }

    public void ToggleSelectAllResiduals()
    {
        if (!CanSelectResiduals)
        {
            return;
        }

        var select = ResidualSelectAllState != true;
        _suppressResidualSelection = true;
        try
        {
            foreach (var entry in Leftovers.Where(entry => entry.CanDispose))
            {
                entry.IsChecked = select;
            }
        }
        finally
        {
            _suppressResidualSelection = false;
        }

        NotifyComputed();
    }

    public async Task<ResidualDisposeResult?> DisposeSelectedResidualsAsync()
    {
        if (IsBusy || _isSandbox || SelectedResidualCount == 0)
        {
            return null;
        }

        var selected = Leftovers
            .Where(entry => entry.IsChecked && entry.CanDispose)
            .Select(entry => entry.Item)
            .ToList();
        if (selected.Count == 0)
        {
            return null;
        }

        IsBusy = true;
        _errorMessage = string.Empty;
        try
        {
                var emptyRoots = BuildScanRoots();
                var result = await Task.Run(() => ResidualDisposer.Dispose(selected, emptyFolderRoots: emptyRoots)).ConfigureAwait(true);
                _selectedResidualKeys.Clear();
                var refreshed = await Task.Run(() => ResidualScanner.ScanAll(emptyRoots)).ConfigureAwait(true);
            _leftoversRaw = refreshed;
            _leftoversScanned = true;
            RebuildLeftovers();
            return result;
        }
        catch (Exception ex)
        {
            _errorMessage = Localization.Format("ToastScanFailed", ex.Message);
            return new ResidualDisposeResult(0, 0, selected.Count, new[] { ex.Message });
        }
        finally
        {
            IsBusy = false;
            NotifyComputed();
        }
    }

    public async Task ScanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        _errorMessage = string.Empty;
        var tool = _selectedTool;
        try
        {
            var roots = BuildScanRoots();
            if (tool == AdvancedToolKind.LargeFiles)
            {
                _largeRaw = Array.Empty<LargeFileItem>();
                _largeScanned = false;
                RebuildLargeFiles();
                NotifyComputed();

                var results = await Task.Run(() => LargeFileScanner.Scan(roots, LargeFileMinimumBytes, 100))
                    .ConfigureAwait(true);
                _largeRaw = results;
                _largeScanned = true;
                RebuildLargeFiles();
            }
            else if (tool == AdvancedToolKind.Duplicates)
            {
                _duplicatesRaw = Array.Empty<DuplicateGroup>();
                _duplicatesScanned = false;
                RebuildDuplicateGroups();
                NotifyComputed();

                var results = await Task.Run(() => DuplicateFileScanner.Find(roots, DuplicateMinimumBytes, 50))
                    .ConfigureAwait(true);
                _duplicatesRaw = results;
                _duplicatesScanned = true;
                RebuildDuplicateGroups();
            }
            else
            {
                _leftoversRaw = Array.Empty<ResidualItem>();
                _leftoversScanned = false;
                _selectedResidualKeys.Clear();
                RebuildLeftovers();
                NotifyComputed();

                var results = _isSandbox
                    ? Array.Empty<ResidualItem>()
                    : await Task.Run(() => ResidualScanner.ScanAll(roots)).ConfigureAwait(true);
                _leftoversRaw = results;
                _leftoversScanned = true;
                RebuildLeftovers();
            }
        }
        catch (Exception ex)
        {
            _errorMessage = Localization.Format("ToastScanFailed", ex.Message);
        }
        finally
        {
            IsBusy = false;
            NotifyComputed();
        }
    }

    private IReadOnlyList<string> BuildScanRoots()
    {
        var roots = new List<string>();
        if (_isSandbox)
        {
            AddIfPresent(roots, _context.DocumentsDirectory);
            AddIfPresent(roots, Path.Combine(_context.UserProfile, "Desktop"));
            AddIfPresent(roots, Path.Combine(_context.UserProfile, "Downloads"));
            AddIfPresent(roots, Path.Combine(_context.UserProfile, "Pictures"));
            AddIfPresent(roots, Path.Combine(_context.UserProfile, "Videos"));
            AddIfPresent(roots, Path.Combine(_context.UserProfile, "Music"));
            return roots;
        }

        AddIfPresent(roots, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        AddIfPresent(roots, _context.DocumentsDirectory);
        AddIfPresent(roots, Path.Combine(_context.UserProfile, "Downloads"));
        AddIfPresent(roots, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        AddIfPresent(roots, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        AddIfPresent(roots, Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        return roots;
    }

    private static void AddIfPresent(List<string> roots, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
        {
            roots.Add(path);
        }
    }

    private void RebuildLargeFiles()
    {
        LargeFiles.Clear();
        foreach (var item in _largeRaw)
        {
            LargeFiles.Add(new LargeFileEntryViewModel(item));
        }
    }

    private void RebuildDuplicateGroups()
    {
        DuplicateGroups.Clear();
        foreach (var group in _duplicatesRaw)
        {
            DuplicateGroups.Add(new DuplicateGroupViewModel(group));
        }
    }

    private void RebuildLeftovers()
    {
        Leftovers.Clear();
        foreach (var item in _leftoversRaw)
        {
            var key = ResidualKey(item);
            var isChecked = _selectedResidualKeys.Contains(key);
            Leftovers.Add(new LeftoverEntryViewModel(item, isChecked, checkedNow =>
            {
                if (checkedNow)
                {
                    _selectedResidualKeys.Add(key);
                }
                else
                {
                    _selectedResidualKeys.Remove(key);
                }

                if (!_suppressResidualSelection)
                {
                    NotifyComputed();
                }
            }, _isElevated));
        }
    }

    private static string ResidualKey(ResidualItem item) =>
        $"{item.Kind}|{item.Source}|{item.Location}";

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(SelectedTool));
        OnPropertyChanged(nameof(IsLargeFilesSelected));
        OnPropertyChanged(nameof(IsDuplicatesSelected));
        OnPropertyChanged(nameof(IsLeftoversSelected));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(ToolTitle));
        OnPropertyChanged(nameof(ToolDescription));
        OnPropertyChanged(nameof(PrimaryButtonText));
        OnPropertyChanged(nameof(Intro));
        OnPropertyChanged(nameof(Badge));
        OnPropertyChanged(nameof(BadgeRight));
        OnPropertyChanged(nameof(SafetyNote));
        OnPropertyChanged(nameof(FooterNote));
        OnPropertyChanged(nameof(ShowResidualActions));
        OnPropertyChanged(nameof(CanSelectResiduals));
        OnPropertyChanged(nameof(ResidualSelectAllState));
        OnPropertyChanged(nameof(ResidualSelectAllLabel));
        OnPropertyChanged(nameof(SelectedResidualCount));
        OnPropertyChanged(nameof(SelectedResidualSummary));
        OnPropertyChanged(nameof(CanDisposeResiduals));
        OnPropertyChanged(nameof(ResidualDisposeButtonText));
        OnPropertyChanged(nameof(IsElevated));
        OnPropertyChanged(nameof(ShowElevationPrompt));
        OnPropertyChanged(nameof(ElevationHint));
        OnPropertyChanged(nameof(ElevationButtonText));
        OnPropertyChanged(nameof(SelectedResidualNeedsElevationCount));
        OnPropertyChanged(nameof(HasSelectedResidualsNeedingElevation));
        OnPropertyChanged(nameof(ResidualElevationConfirmNote));
        OnPropertyChanged(nameof(SelectedResidualEntries));
        OnPropertyChanged(nameof(HasResultForCurrentTool));
        OnPropertyChanged(nameof(ResultsCount));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(ResultSummary));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
