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
    private readonly HashSet<string> _changedPaths = new(StringComparer.OrdinalIgnoreCase);
    private bool _fullRefreshRequested;
    private bool _treeChanged;
    private bool _globalGraphDirty;
    private int _searchVersion;
    private int _globalGraphVersion;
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
    /// <summary>A tab's text was changed by the app; open editors must pick it up.</summary>
    public event EventHandler<WorkspaceTabViewModel>? TabContentReplaced;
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

    /// <summary>Set by the view: delivers edits still debounced inside the web editors.</summary>
    public Func<Task>? FlushEditorsAsync { get; set; }

    /// <summary>記錄例外並顯示含下一步的錯誤訊息。</summary>
    public void ReportError(string action, Exception exception)
    {
        LogError(action, exception);
        ErrorMessage = ErrorMessageFormatter.Describe(action, exception);
    }

    public void LogError(string action, Exception exception) => _logger.LogError(exception, "{Action}失敗", action);

    public Task FlushPendingEditsAsync() => FlushEditorsAsync?.Invoke() ?? Task.CompletedTask;

    private async Task SaveDirtyTabsAsync()
    {
        await FlushPendingEditsAsync();
        foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.IsDirty).ToList())
        {
            await SaveTabAsync(tab);
        }
    }

    private void ReplaceTabContent(WorkspaceTabViewModel tab, string content)
    {
        if (string.Equals(tab.Content, content, StringComparison.Ordinal))
        {
            return;
        }

        tab.Content = content;
        var meta = _parserService.Parse(content, tab.Title);
        tab.WordCount = meta.WordCount;
        tab.LineCount = meta.LineCount;
        if (tab == ActiveTab)
        {
            UpdateOutlineFromParsed(meta);
            UpdateStatusBar(tab);
        }

        TabContentReplaced?.Invoke(this, tab);
    }

    public async Task OpenVaultAsync(string vaultPath)
    {
        // Tabs of the current vault are discarded below, so persist them while
        // their paths still resolve against it. Abort the switch if that fails.
        try
        {
            await SaveDirtyTabsAsync();
        }
        catch (Exception ex)
        {
            ReportError("切換知識庫前儲存", ex);
            return;
        }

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
            _changedPaths.Clear();
            _treeChanged = false;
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

            var restored = await RestoreSessionAsync();
            if (restored)
            {
                IsLoading = false;
            }

            await RefreshVaultAsync();

            if (!restored)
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
            _logger.LogInformation("開啟失敗的知識庫：{Path}", vaultPath);
            ReportError("開啟知識庫", ex);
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

    public Task RefreshVaultAsync()
    {
        _fullRefreshRequested = true;
        return RunRefreshAsync();
    }

    /// <summary>Handles watcher events, touching only what changed where possible.</summary>
    public Task ApplyVaultChangesAsync(VaultChangeSet changes)
    {
        _fullRefreshRequested |= changes.RequiresFullScan;
        _treeChanged |= changes.TreeChanged;
        _changedPaths.UnionWith(changes.Paths);
        return RunRefreshAsync();
    }

    private async Task RunRefreshAsync()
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
                var full = _fullRefreshRequested;
                var treeChanged = _treeChanged;
                var paths = _changedPaths.ToList();
                _fullRefreshRequested = false;
                _treeChanged = false;
                _changedPaths.Clear();
                if (full)
                {
                    await RefreshVaultCoreAsync(cancellationToken);
                }
                else
                {
                    await RefreshChangedAsync(paths, treeChanged, cancellationToken);
                }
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
                _ = RunRefreshAsync();
            }
        }
    }

    private async Task RefreshFileTreeAsync()
    {
        var tree = await Task.Run(() => _vaultService.GetFileTree(_settingsService.Current.FileSortOrder));
        SyncFileTreeNodes(FileTree, tree);
        ApplyFileFilter();
    }

    private async Task RefreshChangedAsync(IReadOnlyList<string> paths, bool treeChanged, CancellationToken cancellationToken)
    {
        try
        {
            // Editing a note only reorders the tree when it is sorted by time.
            if (treeChanged || _settingsService.Current.FileSortOrder is FileSortOrder.ModifiedAsc or FileSortOrder.ModifiedDesc)
            {
                await RefreshFileTreeAsync();
            }

            var indexChanged = await _indexService.ApplyChangesAsync(paths, cancellationToken);
            if (indexChanged is null)
            {
                await RefreshVaultCoreAsync(cancellationToken);
                return;
            }

            await DetectExternalChangesAsync(cancellationToken);
            if (indexChanged.Value)
            {
                await RefreshIndexDerivedDataAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Vault switched while indexing; ignore the abandoned refresh.
        }
        catch (Exception ex)
        {
            ReportError("重新整理知識庫", ex);
        }
    }

    private async Task RefreshVaultCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            await RefreshFileTreeAsync();

            _indexService.SetExcludedFolders(
                _settingsService.Current.ExcludeTemplatesFromIndex && !string.IsNullOrWhiteSpace(_settingsService.Current.TemplatesFolder)
                    ? [_settingsService.Current.TemplatesFolder]
                    : null);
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
            ReportError("重新整理知識庫", ex);
        }
    }

    public async Task RefreshIndexDerivedDataAsync()
    {
        await RefreshSummariesAsync();
        await RefreshTagsAsync();

        var hasGlobalGraphTab = Tabs.Any(t => t.Kind == TabKind.GlobalGraph);
        if (hasGlobalGraphTab)
        {
            await RefreshGlobalGraphAsync();
        }
        else
        {
            _globalGraphDirty = true;
        }

        if (ActiveTab is { Kind: TabKind.Note, RelativePath: not null })
        {
            await RefreshActiveNoteInspectorsAsync(
                ActiveTab,
                includeUnlinkedMentions: IsRightPaneOpen && ActiveRightPanel == RightPanelKind.Backlinks,
                includeLocalGraph: IsRightPaneOpen && ActiveRightPanel == RightPanelKind.LocalGraph);
        }

        NotifyAutocompleteIfChanged();
        if (hasGlobalGraphTab)
        {
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task RefreshSummariesAsync()
    {
        var summaries = await _indexService.GetAllNoteSummariesAsync();
        if (summaries.Count == AllNotes.Count && summaries.Zip(AllNotes).All(p =>
                p.First.RelativePath == p.Second.RelativePath &&
                p.First.Title == p.Second.Title &&
                p.First.Aliases.SequenceEqual(p.Second.Aliases)))
        {
            return;
        }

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
        var version = ++_globalGraphVersion;
        var graph = await _indexService.GetGlobalGraphAsync(
            _settingsService.Current.ShowOrphansInGraph,
            _settingsService.Current.ShowUnresolvedInGraph,
            string.IsNullOrWhiteSpace(GraphTagFilter) ? null : GraphTagFilter,
            string.IsNullOrWhiteSpace(GraphFolderFilter) ? null : GraphFolderFilter);
        if (version != _globalGraphVersion)
        {
            return;
        }

        GlobalGraphData = graph;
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
            ReportError("套用圖譜篩選", ex);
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
        s.PinnedNotePaths = Tabs
            .Where(t => t.Kind == TabKind.Note && t.IsPinned && !string.IsNullOrWhiteSpace(t.RelativePath))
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

        var pinned = s.PinnedNotePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var tab in Tabs.Where(t => t.RelativePath is not null && pinned.Contains(t.RelativePath)))
        {
            tab.IsPinned = true;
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

}
