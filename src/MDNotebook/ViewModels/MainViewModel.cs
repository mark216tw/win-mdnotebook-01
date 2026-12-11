using System.Collections.ObjectModel;
using System.Text;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
using Com.MdNotebook.Core.Helpers;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly VaultService _vaultService;
    private readonly VaultIndexService _indexService;
    private readonly MarkdownParserService _parserService;
    private readonly DailyNoteService _dailyNoteService;
    private readonly TemplateService _templateService;
    private readonly ThemeService _themeService;
    private readonly ILogger<MainViewModel> _logger;

    private readonly Dictionary<WorkspaceTabViewModel, CancellationTokenSource> _autoSaveTokens = [];
    private readonly Dictionary<WorkspaceTabViewModel, CancellationTokenSource> _parseTokens = [];
    private readonly List<(string RelativePath, int? Line)> _navigationBack = [];
    private readonly List<(string RelativePath, int? Line)> _navigationForward = [];
    private readonly List<string> _closedTabs = [];
    private readonly List<string> _recentNotes = [];
    private readonly HashSet<string> _externalConflictTabs = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressHistory;
    private int _refreshRunning;
    private int _refreshPending;
    private bool _globalGraphDirty;
    private string? _autocompleteSignature;
    private CancellationTokenSource? _refreshCts;

    public SettingsService SettingsService => _settingsService;
    public ThemeService ThemeService => _themeService;
    public VaultService VaultService => _vaultService;
    public VaultIndexService IndexService => _indexService;
    public TemplateService TemplateService => _templateService;

    public ObservableCollection<FileTreeNodeViewModel> FileTree { get; } = [];
    public ObservableCollection<WorkspaceTabViewModel> Tabs { get; } = [];
    public ObservableCollection<SearchResultItem> SearchResults { get; } = [];
    public ObservableCollection<TagNode> TagTree { get; } = [];
    public ObservableCollection<HeadingItem> OutlineHeadings { get; } = [];
    public ObservableCollection<BacklinkItem> Backlinks { get; } = [];
    public ObservableCollection<BacklinkItem> UnlinkedMentions { get; } = [];
    public ObservableCollection<NoteLink> OutgoingLinks { get; } = [];
    public ObservableCollection<NoteSummary> AllNotes { get; } = [];
    public ObservableCollection<string> RecentVaults { get; } = [];
    public ObservableCollection<BookmarkItem> Bookmarks { get; } = [];

    private bool _hasOpenVault;
    private string _currentVaultName = string.Empty;
    private string _currentVaultPath = string.Empty;
    private bool _isLoading;
    private string? _errorMessage;
    private bool _isLeftPaneOpen = true;
    private bool _isRightPaneOpen = true;
    private LeftPanelKind _activeLeftPanel = LeftPanelKind.Files;
    private RightPanelKind _activeRightPanel = RightPanelKind.Outline;
    private WorkspaceTabViewModel? _activeTab;
    private WorkspaceTabViewModel? _secondaryTab;
    private bool _isSplitViewOpen;
    private string _searchQuery = string.Empty;
    private string _replaceQuery = string.Empty;
    private bool _searchUseRegex;
    private bool _searchCaseSensitive;
    private string _searchTagFilter = string.Empty;
    private string _searchFolderFilter = string.Empty;
    private string _searchResultSummary = string.Empty;
    private string _fileFilterText = string.Empty;
    private bool _isRefreshing;
    private string _statusSaveText = string.Empty;
    private string _statusWordCountText = string.Empty;
    private string _statusLineCountText = string.Empty;
    private string _statusCursorText = string.Empty;
    private string _statusModeText = string.Empty;
    private string _graphTagFilter = string.Empty;
    private string _graphFolderFilter = string.Empty;
    private GraphData _globalGraphData = new();
    private GraphData _localGraphData = new();

    public bool HasOpenVault { get => _hasOpenVault; set => SetProperty(ref _hasOpenVault, value); }
    public string CurrentVaultName { get => _currentVaultName; set => SetProperty(ref _currentVaultName, value); }
    public string CurrentVaultPath { get => _currentVaultPath; set => SetProperty(ref _currentVaultPath, value); }
    public bool IsLoading { get => _isLoading; set => SetProperty(ref _isLoading, value); }
    public string? ErrorMessage { get => _errorMessage; set => SetProperty(ref _errorMessage, value); }
    public bool IsLeftPaneOpen { get => _isLeftPaneOpen; set => SetProperty(ref _isLeftPaneOpen, value); }
    public bool IsRightPaneOpen { get => _isRightPaneOpen; set => SetProperty(ref _isRightPaneOpen, value); }
    public LeftPanelKind ActiveLeftPanel { get => _activeLeftPanel; set => SetProperty(ref _activeLeftPanel, value); }
    public RightPanelKind ActiveRightPanel { get => _activeRightPanel; set => SetProperty(ref _activeRightPanel, value); }
    public string SearchQuery { get => _searchQuery; set => SetProperty(ref _searchQuery, value); }
    public string ReplaceQuery { get => _replaceQuery; set => SetProperty(ref _replaceQuery, value); }
    public bool SearchUseRegex { get => _searchUseRegex; set => SetProperty(ref _searchUseRegex, value); }
    public bool IsSplitViewOpen { get => _isSplitViewOpen; set => SetProperty(ref _isSplitViewOpen, value); }
    public bool SearchCaseSensitive { get => _searchCaseSensitive; set => SetProperty(ref _searchCaseSensitive, value); }
    public string SearchTagFilter { get => _searchTagFilter; set => SetProperty(ref _searchTagFilter, value); }
    public string SearchFolderFilter { get => _searchFolderFilter; set => SetProperty(ref _searchFolderFilter, value); }
    public string SearchResultSummary { get => _searchResultSummary; set => SetProperty(ref _searchResultSummary, value); }
    public string FileFilterText { get => _fileFilterText; set => SetProperty(ref _fileFilterText, value); }
    public bool IsRefreshing { get => _isRefreshing; set => SetProperty(ref _isRefreshing, value); }
    public string StatusSaveText { get => _statusSaveText; set => SetProperty(ref _statusSaveText, value); }
    public string StatusWordCountText { get => _statusWordCountText; set => SetProperty(ref _statusWordCountText, value); }
    public string StatusLineCountText { get => _statusLineCountText; set => SetProperty(ref _statusLineCountText, value); }
    public string StatusCursorText { get => _statusCursorText; set => SetProperty(ref _statusCursorText, value); }
    public string StatusModeText { get => _statusModeText; set => SetProperty(ref _statusModeText, value); }
    public string GraphTagFilter { get => _graphTagFilter; set => SetProperty(ref _graphTagFilter, value); }
    public string GraphFolderFilter { get => _graphFolderFilter; set => SetProperty(ref _graphFolderFilter, value); }
    public bool CanGoBack => _navigationBack.Count > 0;
    public bool CanGoForward => _navigationForward.Count > 0;
    public IReadOnlyList<string> RecentNotePaths => _recentNotes;
    public GraphData GlobalGraphData { get => _globalGraphData; set => SetProperty(ref _globalGraphData, value); }
    public GraphData LocalGraphData { get => _localGraphData; set => SetProperty(ref _localGraphData, value); }

    public WorkspaceTabViewModel? ActiveTab
    {
        get => _activeTab;
        set
        {
            if (SetProperty(ref _activeTab, value))
            {
                OnActiveTabChanged(value);
            }
        }
    }

    public WorkspaceTabViewModel? SecondaryTab
    {
        get => _secondaryTab;
        set
        {
            if (SetProperty(ref _secondaryTab, value))
            {
                IsSplitViewOpen = value is not null;
                if (value is { Kind: TabKind.Note })
                {
                    SecondaryNoteContentLoaded?.Invoke(this, value);
                }
            }
        }
    }

    public event EventHandler<WorkspaceTabViewModel>? ActiveNoteContentLoaded;
    public event EventHandler<WorkspaceTabViewModel>? SecondaryNoteContentLoaded;
    public event EventHandler<string>? NoteTabClosed;
    public event EventHandler<int>? ScrollToLineRequested;
    public event EventHandler? GraphDataUpdated;
    public event EventHandler? AutocompleteDataUpdated;
    public event EventHandler<ExternalContentConflictEventArgs>? ExternalContentConflictDetected;

    public MainViewModel(
        SettingsService settingsService,
        VaultService vaultService,
        VaultIndexService indexService,
        MarkdownParserService parserService,
        DailyNoteService dailyNoteService,
        TemplateService templateService,
        ThemeService themeService,
        ILogger<MainViewModel> logger)
    {
        _settingsService = settingsService;
        _vaultService = vaultService;
        _indexService = indexService;
        _parserService = parserService;
        _dailyNoteService = dailyNoteService;
        _templateService = templateService;
        _themeService = themeService;
        _logger = logger;

        CurrentVaultName = string.Empty;
        CurrentVaultPath = string.Empty;
        IsLeftPaneOpen = true;
        IsRightPaneOpen = true;
        ActiveLeftPanel = LeftPanelKind.Files;
        ActiveRightPanel = RightPanelKind.Outline;
        SearchQuery = string.Empty;
        SearchTagFilter = string.Empty;
        GlobalGraphData = new GraphData();
        LocalGraphData = new GraphData();

        StatusSaveText = ResourceHelper.GetString("Status_Saved", "已儲存");
        StatusWordCountText = ResourceHelper.Format("Status_WordsFormat", 0);
        StatusLineCountText = ResourceHelper.Format("Status_LinesFormat", 0);
        StatusCursorText = string.Empty;
        StatusModeText = ResourceHelper.GetString("Mode_LivePreview", "即時預覽");
    }

    public async Task InitializeAsync()
    {
        if (!_settingsService.IsLoaded)
        {
            await _settingsService.LoadAsync();
        }

        IsLeftPaneOpen = _settingsService.Current.WindowState.IsLeftPaneOpen;
        IsRightPaneOpen = _settingsService.Current.WindowState.IsRightPaneOpen;
        RefreshRecentVaults();

        var lastVault = _settingsService.Current.CurrentVaultPath;
        if (!string.IsNullOrWhiteSpace(lastVault) && Directory.Exists(lastVault))
        {
            await OpenVaultAsync(lastVault);
        }
    }

    public async Task OpenVaultAsync(string vaultPath)
    {
        // Cancel any index work still running for the previous vault.
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _refreshCts = new CancellationTokenSource();

        IsLoading = true;
        ErrorMessage = null;
        try
        {
            _vaultService.OpenVault(vaultPath);
            _settingsService.AddRecentVault(vaultPath);
            await _settingsService.SaveAsync();

            CurrentVaultPath = _vaultService.CurrentVaultPath ?? vaultPath;
            CurrentVaultName = Path.GetFileName(CurrentVaultPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            HasOpenVault = true;
            RefreshRecentVaults();

            CancelAllPendingTimers();
            FileTree.Clear();
            Tabs.Clear();
            _navigationBack.Clear();
            _navigationForward.Clear();
            _closedTabs.Clear();
            _recentNotes.Clear();
            SearchResults.Clear();
            SearchResultSummary = string.Empty;
            SearchTagFilter = string.Empty;
            SearchFolderFilter = string.Empty;
            GraphTagFilter = string.Empty;
            GraphFolderFilter = string.Empty;
            ActiveTab = null;
            SecondaryTab = null;
            RefreshBookmarks();

            await RefreshVaultAsync();

            if (!await RestoreSessionAsync())
            {
                // Open welcome note or first note automatically if available
                var firstNote = AllNotes.FirstOrDefault(n => n.NoteName.Contains("歡迎", StringComparison.OrdinalIgnoreCase))
                                ?? AllNotes.FirstOrDefault();
                if (firstNote is not null)
                {
                    await OpenNoteTabAsync(firstNote.RelativePath);
                }
            }

            NotifyHistoryStateChanged();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "開啟知識庫失敗：{Path}", vaultPath);
            ErrorMessage = $"開啟知識庫失敗：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task CreateAndOpenSampleVaultAsync()
    {
        var defaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "MD筆記知識庫");

        await _vaultService.CreateSampleVaultAsync(defaultPath);
        await OpenVaultAsync(defaultPath);
    }

    public async Task RefreshVaultAsync()
    {
        if (!HasOpenVault)
        {
            return;
        }

        // Coalesce bursts of file-system events instead of dropping refreshes
        // that arrive while one is already running.
        Interlocked.Exchange(ref _refreshPending, 1);
        if (Interlocked.CompareExchange(ref _refreshRunning, 1, 0) != 0)
        {
            return;
        }

        var cancellationToken = _refreshCts?.Token ?? CancellationToken.None;
        IsRefreshing = true;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Interlocked.Exchange(ref _refreshPending, 0);
                await RefreshVaultCoreAsync(cancellationToken);
                if (Volatile.Read(ref _refreshPending) == 0)
                {
                    break;
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshRunning, 0);
            IsRefreshing = false;

            // A request that arrived in the exit window (or a vault switch that
            // replaced the token) must not be lost.
            if (HasOpenVault && Volatile.Read(ref _refreshPending) == 1)
            {
                _ = RefreshVaultAsync();
            }
        }
    }

    private async Task RefreshVaultCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var tree = await Task.Run(() => _vaultService.GetFileTree(_settingsService.Current.FileSortOrder));
            SyncFileTreeNodes(FileTree, tree);

            ApplyFileFilter();

            await _indexService.InitializeAndIndexVaultAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await DetectExternalChangesAsync(cancellationToken);
            await RefreshIndexDerivedDataAsync();
        }
        catch (OperationCanceledException)
        {
            // Vault switched while indexing; ignore the abandoned refresh.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "重新整理知識庫失敗");
            ErrorMessage = $"重新整理知識庫失敗：{ex.Message}";
        }
    }

    public async Task RefreshIndexDerivedDataAsync()
    {
        await RefreshSummariesAsync();
        await RefreshTagsAsync();
        await RefreshGlobalGraphAsync();

        if (ActiveTab is { Kind: TabKind.Note, RelativePath: not null })
        {
            await RefreshActiveNoteInspectorsAsync(ActiveTab);
        }

        NotifyAutocompleteIfChanged();
        GraphDataUpdated?.Invoke(this, EventArgs.Empty);
    }

    private async Task RefreshSummariesAsync()
    {
        var summaries = await _indexService.GetAllNoteSummariesAsync();
        AllNotes.Clear();
        foreach (var note in summaries)
        {
            AllNotes.Add(note);
        }
    }

    private async Task RefreshTagsAsync()
    {
        var tags = await _indexService.GetTagTreeAsync();
        TagTree.Clear();
        foreach (var t in tags)
        {
            TagTree.Add(t);
        }
    }

    private async Task RefreshGlobalGraphAsync()
    {
        GlobalGraphData = await _indexService.GetGlobalGraphAsync(
            _settingsService.Current.ShowOrphansInGraph,
            _settingsService.Current.ShowUnresolvedInGraph,
            string.IsNullOrWhiteSpace(GraphTagFilter) ? null : GraphTagFilter,
            string.IsNullOrWhiteSpace(GraphFolderFilter) ? null : GraphFolderFilter);
        _globalGraphDirty = false;
    }

    public async Task RefreshGlobalGraphWithFiltersAsync()
    {
        if (!HasOpenVault)
        {
            return;
        }

        try
        {
            await RefreshGlobalGraphAsync();
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "套用圖譜篩選失敗");
            ErrorMessage = $"套用圖譜篩選失敗：{ex.Message}";
        }
    }

    private async Task RefreshGlobalGraphTabAsync()
    {
        try
        {
            await RefreshGlobalGraphAsync();
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "延遲重建全域圖譜失敗");
        }
    }

    private async Task DetectExternalChangesAsync(CancellationToken cancellationToken)
    {
        foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(_vaultService.GetFullPath(tab.RelativePath!)))
            {
                continue;
            }

            var lastWrite = GetLastWriteTimeUtc(tab.RelativePath!);
            if (lastWrite <= tab.LastSyncedWriteTimeUtc.AddMilliseconds(200))
            {
                continue;
            }

            var diskContent = await _vaultService.ReadNoteAsync(tab.RelativePath!);
            if (string.Equals(diskContent, tab.Content, StringComparison.Ordinal))
            {
                tab.LastSyncedWriteTimeUtc = lastWrite;
                _externalConflictTabs.Remove(tab.RelativePath!);
                continue;
            }

            if (!tab.IsDirty)
            {
                tab.Content = diskContent;
                tab.LastSyncedWriteTimeUtc = lastWrite;
                var meta = _parserService.Parse(diskContent, tab.Title);
                tab.WordCount = meta.WordCount;
                tab.LineCount = meta.LineCount;
                _externalConflictTabs.Remove(tab.RelativePath!);

                if (tab == ActiveTab)
                {
                    ActiveNoteContentLoaded?.Invoke(this, tab);
                    UpdateStatusBar(tab);
                }

                if (tab == SecondaryTab)
                {
                    SecondaryNoteContentLoaded?.Invoke(this, tab);
                }
            }
            else if (_externalConflictTabs.Add(tab.RelativePath!))
            {
                ExternalContentConflictDetected?.Invoke(this, new ExternalContentConflictEventArgs(tab, diskContent));
            }
        }
    }

    private DateTime GetLastWriteTimeUtc(string relativePath)
    {
        try
        {
            var fullPath = _vaultService.GetFullPath(relativePath);
            return File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath) : DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    public void ReloadTabFromDisk(WorkspaceTabViewModel tab, string diskContent)
    {
        tab.Content = diskContent;
        tab.IsDirty = false;
        if (tab.RelativePath is not null)
        {
            _externalConflictTabs.Remove(tab.RelativePath);
            tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath);
        }

        var meta = _parserService.Parse(diskContent, tab.Title);
        tab.WordCount = meta.WordCount;
        tab.LineCount = meta.LineCount;

        if (tab == ActiveTab)
        {
            ActiveNoteContentLoaded?.Invoke(this, tab);
            UpdateStatusBar(tab);
        }

        if (tab == SecondaryTab)
        {
            SecondaryNoteContentLoaded?.Invoke(this, tab);
        }
    }

    public void KeepLocalTabContent(WorkspaceTabViewModel tab)
    {
        if (tab.RelativePath is not null)
        {
            _externalConflictTabs.Remove(tab.RelativePath);
        }
    }

    public void UpdateCursorStatus(EditorCursorStats? stats)
    {
        if (stats is null || ActiveTab is not { Kind: TabKind.Note })
        {
            StatusCursorText = string.Empty;
            return;
        }

        var cursor = ResourceHelper.Format("Status_CursorFormat", stats.Value.Line, stats.Value.Column);
        StatusCursorText = stats.Value.SelectedCharacters > 0
            ? cursor + " · " + ResourceHelper.Format("Status_SelectedFormat", stats.Value.SelectedCharacters)
            : cursor;
    }

    public void SaveSessionState()
    {
        var s = _settingsService.Current;
        s.SessionVaultPath = HasOpenVault ? CurrentVaultPath : null;
        s.OpenNotePaths = Tabs
            .Where(t => t.Kind == TabKind.Note && !string.IsNullOrWhiteSpace(t.RelativePath))
            .Select(t => t.RelativePath!)
            .ToList();
        s.ActiveNotePath = ActiveTab is { Kind: TabKind.Note } active ? active.RelativePath : null;
        s.SecondaryNotePath = SecondaryTab is { Kind: TabKind.Note } secondary ? secondary.RelativePath : null;
        s.IsSplitViewOpen = IsSplitViewOpen;
    }

    private async Task<bool> RestoreSessionAsync()
    {
        var s = _settingsService.Current;
        if (string.IsNullOrWhiteSpace(s.SessionVaultPath) ||
            !string.Equals(s.SessionVaultPath, CurrentVaultPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var paths = s.OpenNotePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(_vaultService.GetFullPath(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (paths.Count == 0)
        {
            return false;
        }

        _suppressHistory = true;
        try
        {
            foreach (var path in paths)
            {
                TouchRecentNote(path);
                await OpenNoteTabAsync(path, activate: false, recordHistory: false);
            }
        }
        finally
        {
            _suppressHistory = false;
        }

        var active = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            !string.IsNullOrWhiteSpace(s.ActiveNotePath) &&
            string.Equals(t.RelativePath, s.ActiveNotePath, StringComparison.OrdinalIgnoreCase));
        ActiveTab = active ?? Tabs.FirstOrDefault(t => t.Kind == TabKind.Note);
        if (ActiveTab is { RelativePath: not null } restoredActive)
        {
            TouchRecentNote(restoredActive.RelativePath);
        }

        if (s.IsSplitViewOpen &&
            !string.IsNullOrWhiteSpace(s.SecondaryNotePath) &&
            File.Exists(_vaultService.GetFullPath(s.SecondaryNotePath)))
        {
            await OpenInSplitViewAsync(s.SecondaryNotePath);
        }

        return true;
    }

    public void RememberClosedTab(WorkspaceTabViewModel tab)
    {
        if (tab.Kind != TabKind.Note || string.IsNullOrWhiteSpace(tab.RelativePath))
        {
            return;
        }

        _closedTabs.RemoveAll(p => string.Equals(p, tab.RelativePath, StringComparison.OrdinalIgnoreCase));
        _closedTabs.Add(tab.RelativePath);
        if (_closedTabs.Count > 20)
        {
            _closedTabs.RemoveAt(0);
        }
    }

    public async Task<bool> ReopenLastClosedTabAsync()
    {
        while (_closedTabs.Count > 0)
        {
            var path = _closedTabs[^1];
            _closedTabs.RemoveAt(_closedTabs.Count - 1);
            if (File.Exists(_vaultService.GetFullPath(path)))
            {
                await OpenNoteTabAsync(path);
                return true;
            }
        }

        return false;
    }

    public async Task DeleteItemsAsync(IReadOnlyList<string> relativePaths)
    {
        if (!HasOpenVault || relativePaths.Count == 0)
        {
            return;
        }

        foreach (var relativePath in relativePaths)
        {
            _vaultService.DeleteItem(relativePath);

            var affected = Tabs.Where(t =>
                t.Kind == TabKind.Note &&
                t.RelativePath is not null &&
                (string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase) ||
                 t.RelativePath.StartsWith(relativePath + "/", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            foreach (var tab in affected)
            {
                NotifyTabClosed(tab);
                Tabs.Remove(tab);
            }

            _settingsService.UpdateBookmarkPaths(CurrentVaultPath, relativePath, null);
        }

        if (ActiveTab is not null && !Tabs.Contains(ActiveTab))
        {
            ActiveTab = Tabs.LastOrDefault();
        }

        if (SecondaryTab is not null && !Tabs.Contains(SecondaryTab))
        {
            SecondaryTab = null;
        }

        await _settingsService.SaveAsync();
        RefreshBookmarks();
        await RefreshVaultAsync();
    }

    public async Task OpenNoteTabAsync(string relativePath, int? targetLine = null, bool activate = true, bool recordHistory = true)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        if (activate)
        {
            TouchRecentNote(relativePath);
        }

        if (recordHistory && !_suppressHistory &&
            ActiveTab is { Kind: TabKind.Note, RelativePath: not null } current &&
            !string.Equals(current.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase))
        {
            _navigationBack.Add((current.RelativePath, null));
            _navigationForward.Clear();
            NotifyHistoryStateChanged();
        }

        var existing = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            if (activate)
            {
                ActiveTab = existing;
            }

            if (targetLine.HasValue)
            {
                ScrollToLineRequested?.Invoke(this, targetLine.Value);
            }

            return;
        }

        var content = await _vaultService.ReadNoteAsync(relativePath);
        var meta = _parserService.Parse(content, Path.GetFileNameWithoutExtension(relativePath));

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.Note,
            Title = Path.GetFileNameWithoutExtension(relativePath),
            RelativePath = relativePath,
            Content = content,
            IsDirty = false,
            ViewMode = _settingsService.Current.DefaultEditorMode,
            WordCount = meta.WordCount,
            LineCount = meta.LineCount,
            LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(relativePath),
        };

        Tabs.Add(tab);
        if (activate)
        {
            ActiveTab = tab;
        }

        if (targetLine.HasValue && activate)
        {
            ScrollToLineRequested?.Invoke(this, targetLine.Value);
        }
    }

    public async Task NavigateBackAsync()
    {
        if (_navigationBack.Count == 0)
        {
            return;
        }

        var current = ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active
            ? (active.RelativePath, (int?)null)
            : ((string, int?)?)null;
        var target = _navigationBack[^1];
        _navigationBack.RemoveAt(_navigationBack.Count - 1);
        if (current is not null)
        {
            _navigationForward.Add(current.Value);
        }

        _suppressHistory = true;
        try
        {
            await OpenNoteTabAsync(target.RelativePath, target.Line, recordHistory: false);
        }
        finally
        {
            _suppressHistory = false;
        }

        NotifyHistoryStateChanged();
    }

    public async Task NavigateForwardAsync()
    {
        if (_navigationForward.Count == 0)
        {
            return;
        }

        var current = ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active
            ? (active.RelativePath, (int?)null)
            : ((string, int?)?)null;
        var target = _navigationForward[^1];
        _navigationForward.RemoveAt(_navigationForward.Count - 1);
        if (current is not null)
        {
            _navigationBack.Add(current.Value);
        }

        _suppressHistory = true;
        try
        {
            await OpenNoteTabAsync(target.RelativePath, target.Line, recordHistory: false);
        }
        finally
        {
            _suppressHistory = false;
        }

        NotifyHistoryStateChanged();
    }

    private void NotifyHistoryStateChanged()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    private void TouchRecentNote(string relativePath)
    {
        _recentNotes.RemoveAll(p => string.Equals(p, relativePath, StringComparison.OrdinalIgnoreCase));
        _recentNotes.Insert(0, relativePath);
        if (_recentNotes.Count > 30)
        {
            _recentNotes.RemoveAt(_recentNotes.Count - 1);
        }
    }

    public async Task OpenWikiLinkAsync(string targetName, string? headingAnchor = null)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(targetName))
        {
            return;
        }

        var resolved = _vaultService.ResolveNoteByName(targetName);
        if (resolved is null)
        {
            resolved = await _vaultService.CreateNoteAsync(targetName);
            await RefreshVaultAsync();
        }

        int? targetLine = null;
        if (!string.IsNullOrWhiteSpace(headingAnchor))
        {
            var content = await _vaultService.ReadNoteAsync(resolved);
            var parsed = _parserService.Parse(content, Path.GetFileNameWithoutExtension(resolved));
            var heading = parsed.Headings.FirstOrDefault(h =>
                h.Text.Equals(headingAnchor, StringComparison.OrdinalIgnoreCase));
            targetLine = heading?.LineNumber;
        }

        await OpenNoteTabAsync(resolved, targetLine);
    }

    public void OpenOrFocusGlobalGraphTab()
    {
        if (_globalGraphDirty)
        {
            _ = RefreshGlobalGraphTabAsync();
        }

        var existing = Tabs.FirstOrDefault(t => t.Kind == TabKind.GlobalGraph);
        if (existing is not null)
        {
            ActiveTab = existing;
            return;
        }

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.GlobalGraph,
            Title = ResourceHelper.GetString("Nav_GraphView", "關聯圖譜"),
        };
        Tabs.Add(tab);
        ActiveTab = tab;
    }

    public void OpenOrFocusSettingsTab()
    {
        var existing = Tabs.FirstOrDefault(t => t.Kind == TabKind.Settings);
        if (existing is not null)
        {
            ActiveTab = existing;
            return;
        }

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.Settings,
            Title = ResourceHelper.GetString("Nav_Settings", "設定"),
        };
        Tabs.Add(tab);
        ActiveTab = tab;
    }

    public void OpenOrFocusTemplatesTab()
    {
        var existing = Tabs.FirstOrDefault(t => t.Kind == TabKind.Templates);
        if (existing is not null)
        {
            ActiveTab = existing;
            return;
        }

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.Templates,
            Title = ResourceHelper.GetString("Nav_TemplatesManage", "範本管理"),
        };
        Tabs.Add(tab);
        ActiveTab = tab;
    }

    [RelayCommand]
    public async Task OpenDailyNoteAsync()
    {
        if (!HasOpenVault)
        {
            return;
        }

        var relPath = await _dailyNoteService.OpenOrCreateDailyNoteAsync(_settingsService.Current);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(relPath);
    }

    [RelayCommand]
    public async Task SaveActiveNoteAsync()
    {
        if (ActiveTab is not { Kind: TabKind.Note, RelativePath: not null } tab)
        {
            return;
        }

        await SaveTabAsync(tab);
    }

    public async Task SaveTabAsync(WorkspaceTabViewModel tab)
    {
        if (tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        CancelAutoSave(tab);
        await _vaultService.SaveNoteAsync(tab.RelativePath, tab.Content);
        tab.IsDirty = false;
        tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath);
        UpdateStatusBar(tab);

        await _indexService.IndexSingleNoteAsync(tab.RelativePath, tab.Content);

        // Only refresh data that depends on the saved note. The global graph is
        // rebuilt lazily when the graph tab is next shown, avoiding a full
        // graph rebuild on every autosave.
        await RefreshSummaryForNoteAsync(tab);
        if (ActiveTab == tab)
        {
            // Keep autosave cheap: skip the full-text unlinked-mention scan and
            // the local-graph rebuild here. Those are refreshed when the user
            // opens the corresponding right-side panel or switches notes.
            await RefreshActiveNoteInspectorsAsync(
                tab,
                includeUnlinkedMentions: false,
                includeLocalGraph: false);
        }

        _globalGraphDirty = true;
        NotifyAutocompleteIfChanged();
    }

    private async Task RefreshSummaryForNoteAsync(WorkspaceTabViewModel tab)
    {
        if (string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        var summary = await _indexService.GetNoteSummaryAsync(tab.RelativePath);
        if (summary is null)
        {
            return;
        }

        for (var i = 0; i < AllNotes.Count; i++)
        {
            if (string.Equals(AllNotes[i].RelativePath, summary.RelativePath, StringComparison.OrdinalIgnoreCase))
            {
                AllNotes[i] = summary;
                return;
            }
        }

        AllNotes.Add(summary);
    }

    private void NotifyAutocompleteIfChanged()
    {
        var builder = new StringBuilder();
        foreach (var note in AllNotes)
        {
            builder.Append(note.RelativePath).Append('\u001f')
                .Append(note.NoteName).Append('\u001f')
                .AppendJoin('\u001e', note.Aliases)
                .Append('\u001d');
        }

        foreach (var tag in GetAllTagStrings())
        {
            builder.Append(tag).Append('\u001d');
        }

        var signature = builder.ToString();
        if (string.Equals(signature, _autocompleteSignature, StringComparison.Ordinal))
        {
            return;
        }

        _autocompleteSignature = signature;
        AutocompleteDataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyTabClosed(WorkspaceTabViewModel tab)
    {
        CancelAutoSave(tab);
        CancelPendingParse(tab);
        if (tab.Kind == TabKind.Note && !string.IsNullOrEmpty(tab.RelativePath))
        {
            NoteTabClosed?.Invoke(this, tab.RelativePath);
        }
    }

    public void HandleEditorContentChanged(WorkspaceTabViewModel tab, string newContent)
    {
        if (string.Equals(tab.Content, newContent, StringComparison.Ordinal))
        {
            return;
        }

        tab.Content = newContent;
        tab.IsDirty = true;

        if (ActiveTab == tab)
        {
            UpdateStatusBar(tab);
        }

        ScheduleBackgroundParse(tab, newContent);

        if (_settingsService.Current.AutoSaveEnabled)
        {
            ScheduleAutoSave(tab);
        }
    }

    public void SetActiveTabViewMode(EditorViewMode mode)
    {
        if (ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return;
        }

        tab.ViewMode = mode;
        UpdateStatusBar(tab);
    }

    public async Task<string> CreateNoteAsync(string noteName, string? folderRelativePath = null)
    {
        var rel = await _vaultService.CreateNoteAsync(noteName, folderRelativePath);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(rel);
        return rel;
    }

    public async Task CreateFolderAsync(string folderName, string? parentRelativePath = null)
    {
        _vaultService.CreateFolder(folderName, parentRelativePath);
        await RefreshVaultAsync();
    }

    public async Task RenameItemAsync(string oldRelativePath, string newName)
    {
        List<string>? referencingPaths = null;
        if (File.Exists(_vaultService.GetFullPath(oldRelativePath)))
        {
            referencingPaths = await _indexService.GetNotesReferencingNameAsync(
                Path.GetFileNameWithoutExtension(oldRelativePath));
        }

        var newRelativePath = await _vaultService.RenameItemAsync(oldRelativePath, newName, referencingPaths);

        foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
        {
            if (string.Equals(tab.RelativePath, oldRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath;
                tab.Title = Path.GetFileNameWithoutExtension(newRelativePath);
            }
            else if (tab.RelativePath!.StartsWith(oldRelativePath + "/", StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath + tab.RelativePath[oldRelativePath.Length..];
            }
            else
            {
                // Reload content if WikiLinks were rewritten by rename
                var freshContent = await _vaultService.ReadNoteAsync(tab.RelativePath);
                if (!tab.IsDirty && !string.Equals(tab.Content, freshContent, StringComparison.Ordinal))
                {
                    tab.Content = freshContent;
                    if (tab == ActiveTab)
                    {
                        ActiveNoteContentLoaded?.Invoke(this, tab);
                    }

                    if (tab == SecondaryTab)
                    {
                        SecondaryNoteContentLoaded?.Invoke(this, tab);
                    }
                }
            }

            tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, oldRelativePath, newRelativePath);
        await _settingsService.SaveAsync();
        RefreshBookmarks();

        await RefreshVaultAsync();
    }

    public async Task MoveItemAsync(string sourceRelativePath, string? targetFolderRelativePath)
    {
        var newRelativePath = _vaultService.MoveItem(sourceRelativePath, targetFolderRelativePath);
        if (string.Equals(sourceRelativePath, newRelativePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
        {
            if (string.Equals(tab.RelativePath, sourceRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath;
                tab.Title = Path.GetFileNameWithoutExtension(newRelativePath);
            }
            else if (tab.RelativePath!.StartsWith(sourceRelativePath + "/", StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath + tab.RelativePath[sourceRelativePath.Length..];
            }

            tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, sourceRelativePath, newRelativePath);
        await _settingsService.SaveAsync();
        RefreshBookmarks();

        await RefreshVaultAsync();
    }

    public async Task MoveItemsAsync(IReadOnlyList<string> sourceRelativePaths, string? targetFolderRelativePath)
    {
        if (!HasOpenVault || sourceRelativePaths.Count == 0)
        {
            return;
        }

        foreach (var sourceRelativePath in sourceRelativePaths)
        {
            var newRelativePath = _vaultService.MoveItem(sourceRelativePath, targetFolderRelativePath);
            if (string.Equals(sourceRelativePath, newRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
            {
                if (string.Equals(tab.RelativePath, sourceRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    tab.RelativePath = newRelativePath;
                    tab.Title = Path.GetFileNameWithoutExtension(newRelativePath);
                }
                else if (tab.RelativePath!.StartsWith(sourceRelativePath + "/", StringComparison.OrdinalIgnoreCase))
                {
                    tab.RelativePath = newRelativePath + tab.RelativePath[sourceRelativePath.Length..];
                }

                tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
            }

            _settingsService.UpdateBookmarkPaths(CurrentVaultPath, sourceRelativePath, newRelativePath);
        }

        await _settingsService.SaveAsync();
        RefreshBookmarks();
        await RefreshVaultAsync();
    }

    public async Task DeleteItemAsync(string relativePath)
    {
        _vaultService.DeleteItem(relativePath);

        var affected = Tabs.Where(t =>
            t.Kind == TabKind.Note &&
            t.RelativePath is not null &&
            (string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase) ||
             t.RelativePath.StartsWith(relativePath + "/", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var tab in affected)
        {
            NotifyTabClosed(tab);
            Tabs.Remove(tab);
        }

        if (ActiveTab is not null && !Tabs.Contains(ActiveTab))
        {
            ActiveTab = Tabs.LastOrDefault();
        }

        if (SecondaryTab is not null && !Tabs.Contains(SecondaryTab))
        {
            SecondaryTab = null;
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, relativePath, null);
        await _settingsService.SaveAsync();
        RefreshBookmarks();

        await RefreshVaultAsync();
    }

    public async Task LinkUnlinkedMentionAsync(BacklinkItem mention)
    {
        if (ActiveTab is not { Kind: TabKind.Note, RelativePath: not null } active)
        {
            return;
        }

        var targetName = active.Title;
        var sourceContent = await _vaultService.ReadNoteAsync(mention.SourceRelativePath);
        var lines = sourceContent.Replace("\r\n", "\n").Split('\n');
        var idx = mention.LineNumber - 1;
        if (idx >= 0 && idx < lines.Length)
        {
            var pos = lines[idx].IndexOf(targetName, StringComparison.OrdinalIgnoreCase);
            if (pos >= 0)
            {
                var matched = lines[idx].Substring(pos, targetName.Length);
                lines[idx] = lines[idx].Remove(pos, targetName.Length).Insert(pos, $"[[{matched}]]");
                var updated = string.Join('\n', lines);
                await _vaultService.SaveNoteAsync(mention.SourceRelativePath, updated);
                await _indexService.IndexSingleNoteAsync(mention.SourceRelativePath, updated);

                var openTab = Tabs.FirstOrDefault(t =>
                    string.Equals(t.RelativePath, mention.SourceRelativePath, StringComparison.OrdinalIgnoreCase));
                if (openTab is not null)
                {
                    openTab.Content = updated;
                    openTab.IsDirty = false;
                    openTab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(mention.SourceRelativePath);
                }

                await RefreshIndexDerivedDataAsync();
            }
        }
    }

    [RelayCommand]
    public async Task ExecuteSearchAsync()
    {
        if (!HasOpenVault)
        {
            return;
        }

        try
        {
            ErrorMessage = null;
            var results = await _indexService.SearchAsync(
                SearchQuery,
                SearchUseRegex,
                SearchCaseSensitive,
                string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter,
                string.IsNullOrWhiteSpace(SearchFolderFilter) ? null : SearchFolderFilter);

            SearchResults.Clear();
            foreach (var r in results)
            {
                SearchResults.Add(r);
            }

            var totalMatches = results.Sum(r =>
            {
                var count = r.Matches.Count(m => m.HasMatch);
                return count > 0 ? count : 1;
            });
            SearchResultSummary = results.Count == 0
                ? ResourceHelper.GetString("Search_NoResults", "找不到符合的筆記內容")
                : ResourceHelper.Format("Search_ResultSummary", results.Count, totalMatches);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"搜尋語法錯誤：{ex.Message}";
        }
    }

    public async Task FilterByTagAsync(string fullTag)
    {
        SearchTagFilter = fullTag;
        SearchQuery = string.Empty;
        ActiveLeftPanel = LeftPanelKind.Search;
        IsLeftPaneOpen = true;
        await ExecuteSearchAsync();
    }

    public async Task<TemplateRenderResult?> RenderTemplateForActiveNoteAsync(string templateRelativePath)
    {
        if (ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return null;
        }

        return await _templateService.RenderAsync(templateRelativePath, tab.Title);
    }

    public async Task<string> CreateNoteFromTemplateAsync(
        string noteName,
        string? folderRelativePath,
        string templateRelativePath)
    {
        var relativePath = _vaultService.GetUniqueNotePath(noteName, folderRelativePath);
        var title = Path.GetFileNameWithoutExtension(relativePath);
        var rendered = await _templateService.RenderAsync(templateRelativePath, title);
        var created = await _vaultService.CreateNoteAsync(noteName, folderRelativePath, rendered.Content);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(created);
        return created;
    }

    public Task<string> CreateNoteWithDefaultTemplateAsync(string noteName)
    {
        var templatePath = _settingsService.Current.NewNoteTemplatePath;
        if (!string.IsNullOrWhiteSpace(templatePath) &&
            File.Exists(_vaultService.GetFullPath(templatePath)))
        {
            return CreateNoteFromTemplateAsync(noteName, null, templatePath);
        }

        return CreateNoteAsync(noteName);
    }

    public void RequestScrollToLine(int lineNumber)
    {
        ScrollToLineRequested?.Invoke(this, lineNumber);
    }

    public async Task SetSortOrderAsync(FileSortOrder sortOrder)
    {
        _settingsService.Current.FileSortOrder = sortOrder;
        await _settingsService.SaveAsync();
        await RefreshVaultAsync();
    }

    public IReadOnlyList<string> GetAllTagStrings()
    {
        var list = new List<string>();
        CollectTags(TagTree, list);
        return list;
    }

    public void ApplyFileFilter()
    {
        foreach (var node in FileTree)
        {
            node.ApplyFilter(FileFilterText);
        }
    }

    public FileTreeNodeViewModel? FindTreeNode(string relativePath)
    {
        foreach (var node in FileTree)
        {
            var found = node.FindByRelativePath(relativePath);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    public IReadOnlyList<string> GetAllFolderStrings() => _vaultService.GetAllFolderRelativePaths();

    public bool IsBookmarked(string? relativePath) =>
        _settingsService.IsBookmarked(CurrentVaultPath, relativePath);

    public async Task<bool> ToggleBookmarkAsync(string? relativePath)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var isNowBookmarked = _settingsService.ToggleBookmark(CurrentVaultPath, relativePath);
        await _settingsService.SaveAsync();
        RefreshBookmarks();
        return isNowBookmarked;
    }

    public void RefreshBookmarks()
    {
        Bookmarks.Clear();
        if (!HasOpenVault)
        {
            return;
        }

        foreach (var relPath in _settingsService.GetBookmarks(CurrentVaultPath))
        {
            var fullPath = _vaultService.GetFullPath(relPath);
            if (File.Exists(fullPath))
            {
                Bookmarks.Add(new BookmarkItem(relPath, Path.GetFileNameWithoutExtension(relPath)));
            }
        }
    }

    public void TogglePinTab(WorkspaceTabViewModel tab)
    {
        tab.IsPinned = !tab.IsPinned;
        var currentIndex = Tabs.IndexOf(tab);
        if (currentIndex < 0)
        {
            return;
        }

        if (tab.IsPinned)
        {
            // Move pinned tab right after the last already-pinned tab
            var targetIndex = 0;
            while (targetIndex < Tabs.Count && Tabs[targetIndex].IsPinned && Tabs[targetIndex] != tab)
            {
                targetIndex++;
            }

            if (currentIndex != targetIndex)
            {
                Tabs.Move(currentIndex, targetIndex);
            }
        }
        else
        {
            // Move unpinned tab right after all remaining pinned tabs
            var targetIndex = Tabs.Count(t => t.IsPinned);
            if (currentIndex < targetIndex)
            {
                Tabs.Move(currentIndex, targetIndex);
            }
        }
    }

    public async Task OpenInSplitViewAsync(string relativePath)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        var existing = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            var content = await _vaultService.ReadNoteAsync(relativePath);
            var meta = _parserService.Parse(content, Path.GetFileNameWithoutExtension(relativePath));
            existing = new WorkspaceTabViewModel
            {
                Kind = TabKind.Note,
                Title = Path.GetFileNameWithoutExtension(relativePath),
                RelativePath = relativePath,
                Content = content,
                IsDirty = false,
                ViewMode = _settingsService.Current.DefaultEditorMode,
                WordCount = meta.WordCount,
                LineCount = meta.LineCount,
                LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(relativePath),
            };
            Tabs.Add(existing);
        }

        SecondaryTab = existing;
    }

    public void CloseSplitView()
    {
        SecondaryTab = null;
    }

    public async Task<(int FileCount, int OccurrenceCount)> PreviewBatchReplaceAsync()
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(SearchQuery))
        {
            return (0, 0);
        }

        return await _indexService.CountOccurrencesAsync(
            SearchQuery,
            SearchUseRegex,
            SearchCaseSensitive,
            string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter,
            string.IsNullOrWhiteSpace(SearchFolderFilter) ? null : SearchFolderFilter);
    }

    public async Task<BatchReplaceResult> ExecuteBatchReplaceAsync()
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(SearchQuery))
        {
            return new BatchReplaceResult();
        }

        var result = await _indexService.ReplaceInVaultAsync(
            SearchQuery,
            ReplaceQuery,
            SearchUseRegex,
            SearchCaseSensitive,
            string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter,
            string.IsNullOrWhiteSpace(SearchFolderFilter) ? null : SearchFolderFilter);

        if (result.ModifiedFileCount > 0)
        {
            foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
            {
                if (result.UpdatedContents.TryGetValue(tab.RelativePath!, out var updatedContent))
                {
                    tab.Content = updatedContent;
                    tab.IsDirty = false;
                    tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
                    var meta = _parserService.Parse(updatedContent, tab.Title);
                    tab.WordCount = meta.WordCount;
                    tab.LineCount = meta.LineCount;

                    if (tab == ActiveTab)
                    {
                        ActiveNoteContentLoaded?.Invoke(this, tab);
                        UpdateStatusBar(tab);
                    }

                    if (tab == SecondaryTab)
                    {
                        SecondaryNoteContentLoaded?.Invoke(this, tab);
                    }
                }
            }

            await RefreshIndexDerivedDataAsync();
            await ExecuteSearchAsync();
        }

        return result;
    }

    public Task<List<OrphanAttachmentItem>> FindOrphanAttachmentsAsync()
    {
        if (!HasOpenVault)
        {
            return Task.FromResult(new List<OrphanAttachmentItem>());
        }

        return _vaultService.FindOrphanAttachmentsAsync(_settingsService.Current.AttachmentsFolder);
    }

    public int DeleteOrphanAttachments(IEnumerable<string> relativePaths)
    {
        if (!HasOpenVault)
        {
            return 0;
        }

        return _vaultService.DeleteAttachments(relativePaths);
    }

    private void OnActiveTabChanged(WorkspaceTabViewModel? value)
    {
        StatusCursorText = string.Empty;
        if (value is { Kind: TabKind.Note })
        {
            UpdateStatusBar(value);
            ActiveNoteContentLoaded?.Invoke(this, value);
            _ = RefreshActiveNoteInspectorsAsync(value);
        }
        else
        {
            OutlineHeadings.Clear();
            Backlinks.Clear();
            UnlinkedMentions.Clear();
            OutgoingLinks.Clear();
            LocalGraphData = new GraphData();
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task RefreshActiveNoteInspectorsAsync(
        WorkspaceTabViewModel? tab = null,
        bool includeUnlinkedMentions = true,
        bool includeLocalGraph = true)
    {
        tab ??= ActiveTab;
        if (tab is null || tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        var parsed = _parserService.Parse(tab.Content, tab.Title);
        UpdateOutlineFromParsed(parsed);

        var allBacklinks = await _indexService.GetBacklinksAsync(
            tab.RelativePath,
            includeUnlinkedMentions: includeUnlinkedMentions);
        Backlinks.Clear();
        if (includeUnlinkedMentions)
        {
            UnlinkedMentions.Clear();
        }

        foreach (var b in allBacklinks)
        {
            if (b.IsUnlinkedMention)
            {
                UnlinkedMentions.Add(b);
            }
            else
            {
                Backlinks.Add(b);
            }
        }

        var outgoing = await _indexService.GetOutgoingLinksAsync(tab.RelativePath);
        OutgoingLinks.Clear();
        foreach (var link in outgoing)
        {
            OutgoingLinks.Add(link);
        }

        if (includeLocalGraph)
        {
            LocalGraphData = await _indexService.GetLocalGraphAsync(
                tab.RelativePath,
                _settingsService.Current.LocalGraphDepth);
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateOutlineFromParsed(ParsedNoteMetadata parsed)
    {
        OutlineHeadings.Clear();
        foreach (var heading in parsed.Headings)
        {
            OutlineHeadings.Add(heading);
        }
    }

    private void UpdateStatusBar(WorkspaceTabViewModel tab)
    {
        StatusSaveText = tab.IsDirty
            ? ResourceHelper.GetString("Status_Unsaved", "未儲存")
            : ResourceHelper.GetString("Status_Saved", "已儲存");
        StatusWordCountText = ResourceHelper.Format("Status_WordsFormat", tab.WordCount);
        StatusLineCountText = ResourceHelper.Format("Status_LinesFormat", tab.LineCount);
        StatusModeText = tab.ViewMode switch
        {
            EditorViewMode.Reading => ResourceHelper.GetString("Mode_Reading", "閱讀模式"),
            EditorViewMode.Source => ResourceHelper.GetString("Mode_Source", "原始碼"),
            _ => ResourceHelper.GetString("Mode_LivePreview", "即時預覽"),
        };
    }

    private async void ScheduleBackgroundParse(WorkspaceTabViewModel tab, string contentSnapshot)
    {
        CancelPendingParse(tab);
        var cts = new CancellationTokenSource();
        _parseTokens[tab] = cts;
        var token = cts.Token;

        try
        {
            await Task.Delay(120, token);
            var title = tab.Title;
            var meta = await Task.Run(() => _parserService.Parse(contentSnapshot, title), token);
            if (token.IsCancellationRequested || !string.Equals(tab.Content, contentSnapshot, StringComparison.Ordinal))
            {
                return;
            }

            tab.WordCount = meta.WordCount;
            tab.LineCount = meta.LineCount;
            if (ActiveTab == tab)
            {
                UpdateOutlineFromParsed(meta);
                UpdateStatusBar(tab);
            }
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "背景解析筆記失敗：{Path}", tab.RelativePath);
        }
        finally
        {
            if (_parseTokens.TryGetValue(tab, out var current) && ReferenceEquals(current, cts))
            {
                _parseTokens.Remove(tab);
            }

            cts.Dispose();
        }
    }

    private async void ScheduleAutoSave(WorkspaceTabViewModel tab)
    {
        CancelAutoSave(tab);
        var cts = new CancellationTokenSource();
        _autoSaveTokens[tab] = cts;
        var token = cts.Token;
        var delayMs = Math.Clamp(_settingsService.Current.AutoSaveDelaySeconds, 1, 30) * 1000;

        try
        {
            await Task.Delay(delayMs, token);
            if (!token.IsCancellationRequested && tab.IsDirty && Tabs.Contains(tab))
            {
                await SaveTabAsync(tab);
            }
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "自動儲存失敗：{Path}", tab.RelativePath);
        }
        finally
        {
            if (_autoSaveTokens.TryGetValue(tab, out var current) && ReferenceEquals(current, cts))
            {
                _autoSaveTokens.Remove(tab);
            }

            cts.Dispose();
        }
    }

    private void CancelAutoSave(WorkspaceTabViewModel tab)
    {
        if (_autoSaveTokens.Remove(tab, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelPendingParse(WorkspaceTabViewModel tab)
    {
        if (_parseTokens.Remove(tab, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelAllPendingTimers()
    {
        foreach (var cts in _autoSaveTokens.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _autoSaveTokens.Clear();

        foreach (var cts in _parseTokens.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _parseTokens.Clear();
    }

    private static void SyncFileTreeNodes(
        ObservableCollection<FileTreeNodeViewModel> target,
        IReadOnlyList<VaultItem> source)
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            var existing = target[i];
            var stillPresent = false;
            for (var j = 0; j < source.Count; j++)
            {
                if (IsSameTreeNode(existing, source[j]))
                {
                    stillPresent = true;
                    break;
                }
            }

            if (!stillPresent)
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            var existingIndex = -1;
            for (var j = i; j < target.Count; j++)
            {
                if (IsSameTreeNode(target[j], item))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                if (existingIndex != i)
                {
                    target.Move(existingIndex, i);
                }

                if (target[i].IsFolder)
                {
                    SyncFileTreeNodes(target[i].Children, item.Children);
                }
            }
            else
            {
                target.Insert(i, new FileTreeNodeViewModel(item));
            }
        }
    }

    private static bool IsSameTreeNode(FileTreeNodeViewModel node, VaultItem item) =>
        node.IsFolder == item.IsFolder &&
        string.Equals(node.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(node.RelativePath, item.RelativePath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(node.Name, item.Name, StringComparison.Ordinal);

    private void RefreshRecentVaults()
    {
        RecentVaults.Clear();
        foreach (var path in _settingsService.Current.RecentVaultPaths)
        {
            RecentVaults.Add(path);
        }
    }

    private static void CollectTags(IEnumerable<TagNode> nodes, List<string> target)
    {
        foreach (var node in nodes)
        {
            target.Add(node.FullTag);
            CollectTags(node.Children, target);
        }
    }
}
