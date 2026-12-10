using System.Collections.ObjectModel;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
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
    private int _isRefreshingVault;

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
    private string _statusSaveText = string.Empty;
    private string _statusWordCountText = string.Empty;
    private string _statusLineCountText = string.Empty;
    private string _statusModeText = string.Empty;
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
    public string StatusSaveText { get => _statusSaveText; set => SetProperty(ref _statusSaveText, value); }
    public string StatusWordCountText { get => _statusWordCountText; set => SetProperty(ref _statusWordCountText, value); }
    public string StatusLineCountText { get => _statusLineCountText; set => SetProperty(ref _statusLineCountText, value); }
    public string StatusModeText { get => _statusModeText; set => SetProperty(ref _statusModeText, value); }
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
    public event EventHandler<string>? InsertTextRequested;
    public event EventHandler? GraphDataUpdated;
    public event EventHandler? AutocompleteDataUpdated;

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
            Tabs.Clear();
            ActiveTab = null;
            SecondaryTab = null;
            RefreshBookmarks();

            await RefreshVaultAsync();

            // Open welcome note or first note automatically if available
            var firstNote = AllNotes.FirstOrDefault(n => n.NoteName.Contains("歡迎", StringComparison.OrdinalIgnoreCase))
                            ?? AllNotes.FirstOrDefault();
            if (firstNote is not null)
            {
                await OpenNoteTabAsync(firstNote.RelativePath);
            }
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

        if (Interlocked.CompareExchange(ref _isRefreshingVault, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var expandedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectExpandedFolders(FileTree, expandedFolders);

            var tree = await Task.Run(() => _vaultService.GetFileTree(_settingsService.Current.FileSortOrder));
            FileTree.Clear();
            foreach (var item in tree)
            {
                var node = new FileTreeNodeViewModel(item);
                RestoreExpandedFolders(node, expandedFolders);
                FileTree.Add(node);
            }

            await _indexService.InitializeAndIndexVaultAsync();
            await RefreshIndexDerivedDataAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "重新整理知識庫失敗");
            ErrorMessage = $"重新整理知識庫失敗：{ex.Message}";
        }
        finally
        {
            Interlocked.Exchange(ref _isRefreshingVault, 0);
        }
    }

    public async Task RefreshIndexDerivedDataAsync()
    {
        var summaries = await _indexService.GetAllNoteSummariesAsync();
        AllNotes.Clear();
        foreach (var note in summaries)
        {
            AllNotes.Add(note);
        }

        var tags = await _indexService.GetTagTreeAsync();
        TagTree.Clear();
        foreach (var t in tags)
        {
            TagTree.Add(t);
        }

        GlobalGraphData = await _indexService.GetGlobalGraphAsync(
            _settingsService.Current.ShowOrphansInGraph,
            _settingsService.Current.ShowUnresolvedInGraph);

        if (ActiveTab is { Kind: TabKind.Note, RelativePath: not null })
        {
            await RefreshActiveNoteInspectorsAsync(ActiveTab);
        }

        AutocompleteDataUpdated?.Invoke(this, EventArgs.Empty);
        GraphDataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public async Task OpenNoteTabAsync(string relativePath, int? targetLine = null)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        var existing = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            ActiveTab = existing;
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
        };

        Tabs.Add(tab);
        ActiveTab = tab;

        if (targetLine.HasValue)
        {
            ScrollToLineRequested?.Invoke(this, targetLine.Value);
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
        UpdateStatusBar(tab);

        await _indexService.IndexSingleNoteAsync(tab.RelativePath, tab.Content);
        await RefreshIndexDerivedDataAsync();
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
        var newRelativePath = await _vaultService.RenameItemAsync(oldRelativePath, newName);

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
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, sourceRelativePath, newRelativePath);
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
                string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter);

            SearchResults.Clear();
            foreach (var r in results)
            {
                SearchResults.Add(r);
            }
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

    public async Task ApplyTemplateToActiveNoteAsync(string templateRelativePath)
    {
        if (ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return;
        }

        var rendered = await _templateService.RenderTemplateAsync(templateRelativePath, tab.Title);
        InsertTextRequested?.Invoke(this, rendered);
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
            string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter);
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
            string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter);

        if (result.ModifiedFileCount > 0)
        {
            foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
            {
                if (result.UpdatedContents.TryGetValue(tab.RelativePath!, out var updatedContent))
                {
                    tab.Content = updatedContent;
                    tab.IsDirty = false;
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

    private async Task RefreshActiveNoteInspectorsAsync(WorkspaceTabViewModel tab)
    {
        if (tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        var parsed = _parserService.Parse(tab.Content, tab.Title);
        UpdateOutlineFromParsed(parsed);

        var allBacklinks = await _indexService.GetBacklinksAsync(tab.RelativePath, includeUnlinkedMentions: true);
        Backlinks.Clear();
        UnlinkedMentions.Clear();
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

        LocalGraphData = await _indexService.GetLocalGraphAsync(
            tab.RelativePath,
            _settingsService.Current.LocalGraphDepth);
        GraphDataUpdated?.Invoke(this, EventArgs.Empty);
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

    private static void CollectExpandedFolders(IEnumerable<FileTreeNodeViewModel> nodes, HashSet<string> target)
    {
        foreach (var node in nodes)
        {
            if (node.IsFolder && node.IsExpanded)
            {
                target.Add(node.RelativePath);
            }

            if (node.Children.Count > 0)
            {
                CollectExpandedFolders(node.Children, target);
            }
        }
    }

    private static void RestoreExpandedFolders(FileTreeNodeViewModel node, HashSet<string> expandedFolders)
    {
        if (node.IsFolder && expandedFolders.Contains(node.RelativePath))
        {
            node.IsExpanded = true;
        }

        foreach (var child in node.Children)
        {
            RestoreExpandedFolders(child, expandedFolders);
        }
    }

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
