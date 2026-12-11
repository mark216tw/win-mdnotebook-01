using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.App.Views.Controls;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation.Collections;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly WindowStateService _windowStateService;
    private readonly ThemeService _themeService;
    private readonly Dictionary<WorkspaceTabViewModel, PropertyChangedEventHandler> _tabPropertyHandlers = [];
    private readonly Dictionary<string, Func<Task>> _paletteCommands = [];
    private AppWindow? _appWindow;
    private bool _isSyncingTabs;
    private bool _allowCloseWithoutPrompt;
    private GraphData? _renderedGlobalGraph;
    private GraphData? _renderedLocalGraph;
    private string? _renderedGraphCenter;
    private bool _isResizingLeftPane;
    private bool _isResizingRightPane;
    private double _resizeStartX;
    private double _resizeStartWidth;
    private bool _paletteIsNotesMode;
    private bool _isSyncingFilters;
    private bool _isFileTreeMultiSelect;
    private int _treeRevealVersion;
    private List<PaletteItemViewModel> _paletteItems = [];
    private const double MinSidePaneWidth = 180;
    private const double MaxSidePaneWidth = 560;
    private const string AllFoldersLabel = "（所有資料夾）";
    private const string AllTagsLabel = "（所有標籤）";

    public MainWindow(
        MainViewModel viewModel,
        WindowStateService windowStateService,
        ThemeService themeService)
    {
        _viewModel = viewModel;
        _windowStateService = windowStateService;
        _themeService = themeService;

        InitializeComponent();
        Title = ResourceHelper.GetString("AppDisplayName", "MD筆記");

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _appWindow = _windowStateService.GetAppWindow(this);
        _appWindow.Closing += OnAppWindowClosing;
        _windowStateService.RestoreWindowState(this);
        _themeService.AttachRoot(RootGrid, _appWindow);

        BindCollectionsAndEvents();
        RegisterOemKeyboardAccelerators();
        RootGrid.Loaded += OnRootLoaded;
    }

    private void RegisterOemKeyboardAccelerators()
    {
        const VirtualKey oemBackslash = (VirtualKey)220; // VK_OEM_5 ('\')

        var toggleLeft = new KeyboardAccelerator
        {
            Key = oemBackslash,
            Modifiers = VirtualKeyModifiers.Control,
        };
        toggleLeft.Invoked += OnToggleLeftPaneShortcut;
        RootGrid.KeyboardAccelerators.Add(toggleLeft);

        var toggleRight = new KeyboardAccelerator
        {
            Key = oemBackslash,
            Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
        };
        toggleRight.Invoked += OnToggleRightPaneShortcut;
        RootGrid.KeyboardAccelerators.Add(toggleRight);
    }

    public void BringToFront()
    {
        if (_appWindow?.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }
        }

        Activate();
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= OnRootLoaded;

        await _viewModel.InitializeAsync();

        SyncPaneVisibility();
        SyncVaultVisibility();
        SyncInspectorEmptyStates();
        SyncThemeToWebViews();
        SettingsView.Bind(_viewModel);
        RefreshFolderFilterOptions();
    }

    private void BindCollectionsAndEvents()
    {
        VaultTreeView.ItemsSource = _viewModel.FileTree;
        SearchResultsList.ItemsSource = _viewModel.SearchResults;
        TagsTreeView.ItemsSource = _viewModel.TagTree;
        OutlineListView.ItemsSource = _viewModel.OutlineHeadings;
        BacklinksListView.ItemsSource = _viewModel.Backlinks;
        UnlinkedListView.ItemsSource = _viewModel.UnlinkedMentions;
        OutgoingListView.ItemsSource = _viewModel.OutgoingLinks;
        RecentVaultsList.ItemsSource = _viewModel.RecentVaults;
        BookmarksListView.ItemsSource = _viewModel.Bookmarks;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Tabs.CollectionChanged += OnTabsCollectionChanged;
        _viewModel.OutlineHeadings.CollectionChanged += (_, _) => SyncInspectorEmptyStates();
        _viewModel.Backlinks.CollectionChanged += (_, _) => SyncInspectorEmptyStates();
        _viewModel.OutgoingLinks.CollectionChanged += (_, _) => SyncInspectorEmptyStates();
        _viewModel.Bookmarks.CollectionChanged += (_, _) =>
        {
            SyncInspectorEmptyStates();
            SyncBookmarkIcons();
        };
        _viewModel.RecentVaults.CollectionChanged += (_, _) =>
        {
            RecentVaultsSection.Visibility = _viewModel.RecentVaults.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        };

        _viewModel.ActiveNoteContentLoaded += OnActiveNoteContentLoaded;
        _viewModel.SecondaryNoteContentLoaded += OnSecondaryNoteContentLoaded;
        _viewModel.NoteTabClosed += (_, relPath) =>
        {
            EditorView.CloseDocument(relPath);
            SecondaryEditorView.CloseDocument(relPath);
        };
        _viewModel.ScrollToLineRequested += (_, line) => EditorView.ScrollToLine(line);
        _viewModel.GraphDataUpdated += (_, _) => SyncGraphs();
        _viewModel.AutocompleteDataUpdated += (_, _) =>
        {
            var tags = _viewModel.GetAllTagStrings();
            EditorView.UpdateAutocomplete(_viewModel.AllNotes, tags);
            SecondaryEditorView.UpdateAutocomplete(_viewModel.AllNotes, tags);
        };

        _viewModel.VaultService.VaultFilesChanged += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(async () => await _viewModel.RefreshVaultAsync());
        };

        _themeService.ThemeChanged += (_, _) => SyncThemeToWebViews();

        EditorView.ContentChanged += (_, content) =>
        {
            if (_viewModel.ActiveTab is { Kind: TabKind.Note } tab)
            {
                _viewModel.HandleEditorContentChanged(tab, content);
            }
        };
        EditorView.WikiLinkClicked += async (_, link) => await _viewModel.OpenWikiLinkAsync(link.Target, link.Anchor);
        EditorView.SaveRequested += async (_, _) => await _viewModel.SaveActiveNoteAsync();
        EditorView.ViewModeChanged += (_, mode) => _viewModel.SetActiveTabViewMode(mode);
        EditorView.ImageSaveRequested += async (_, img) => await HandleImagePasteAsync(EditorView, img.Base64, img.Extension);
        EditorView.BookmarkToggled += async (_, _) =>
        {
            if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } tab)
            {
                await _viewModel.ToggleBookmarkAsync(tab.RelativePath);
            }
        };
        EditorView.ExportPdfRequested += async (_, _) => await ExportTabToPdfAsync(EditorView, _viewModel.ActiveTab);
        EditorView.ExportHtmlRequested += async (_, _) => await ExportTabToHtmlAsync(EditorView, _viewModel.ActiveTab);
        EditorView.PrintRequested += async (_, _) => await EditorView.PrintAsync();
        EditorView.CursorStatsChanged += (_, stats) => _viewModel.UpdateCursorStatus(stats);
        EditorView.FolderSegmentClicked += async (_, folderPath) => await NavigateToFolderInTreeAsync(folderPath);
        EditorView.RevealInExplorerRequested += (_, _) => RevealPathInExplorer(_viewModel.ActiveTab?.RelativePath);
        EditorView.CopyPathRequested += (_, _) => CopyNotePath(_viewModel.ActiveTab?.RelativePath, fullPath: true);
        _viewModel.ExternalContentConflictDetected += OnExternalContentConflictDetected;

        SecondaryEditorView.ContentChanged += (_, content) =>
        {
            if (_viewModel.SecondaryTab is { Kind: TabKind.Note } tab)
            {
                _viewModel.HandleEditorContentChanged(tab, content);
                SecondaryTabTitleText.Text = tab.DisplayHeader;
            }
        };
        SecondaryEditorView.WikiLinkClicked += async (_, link) => await _viewModel.OpenWikiLinkAsync(link.Target, link.Anchor);
        SecondaryEditorView.SaveRequested += async (_, _) =>
        {
            if (_viewModel.SecondaryTab is { Kind: TabKind.Note } tab)
            {
                await _viewModel.SaveTabAsync(tab);
                SecondaryTabTitleText.Text = tab.DisplayHeader;
            }
        };
        SecondaryEditorView.ViewModeChanged += (_, mode) =>
        {
            if (_viewModel.SecondaryTab is { Kind: TabKind.Note } tab)
            {
                tab.ViewMode = mode;
            }
        };
        SecondaryEditorView.ImageSaveRequested += async (_, img) => await HandleImagePasteAsync(SecondaryEditorView, img.Base64, img.Extension);
        SecondaryEditorView.BookmarkToggled += async (_, _) =>
        {
            if (_viewModel.SecondaryTab is { Kind: TabKind.Note, RelativePath: not null } tab)
            {
                await _viewModel.ToggleBookmarkAsync(tab.RelativePath);
            }
        };
        SecondaryEditorView.ExportPdfRequested += async (_, _) => await ExportTabToPdfAsync(SecondaryEditorView, _viewModel.SecondaryTab);
        SecondaryEditorView.ExportHtmlRequested += async (_, _) => await ExportTabToHtmlAsync(SecondaryEditorView, _viewModel.SecondaryTab);
        SecondaryEditorView.PrintRequested += async (_, _) => await SecondaryEditorView.PrintAsync();
        SecondaryEditorView.FolderSegmentClicked += async (_, folderPath) => await NavigateToFolderInTreeAsync(folderPath);
        SecondaryEditorView.RevealInExplorerRequested += (_, _) => RevealPathInExplorer(_viewModel.SecondaryTab?.RelativePath);
        SecondaryEditorView.CopyPathRequested += (_, _) => CopyNotePath(_viewModel.SecondaryTab?.RelativePath, fullPath: true);

        GlobalGraphView.NodeClicked += async (_, node) => await HandleGraphNodeClickAsync(node.RelativePath, node.Label);
        LocalGraphView.NodeClicked += async (_, node) => await HandleGraphNodeClickAsync(node.RelativePath, node.Label);

        SettingsView.EditorSettingsChanged += (_, _) => SyncThemeToWebViews();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.HasOpenVault):
            case nameof(MainViewModel.CurrentVaultPath):
            case nameof(MainViewModel.CurrentVaultName):
                SyncVaultVisibility();
                EditorView.SetVaultPath(_viewModel.CurrentVaultPath);
                SecondaryEditorView.SetVaultPath(_viewModel.CurrentVaultPath);
                break;

            case nameof(MainViewModel.IsLoading):
                LoadingOverlay.Visibility = _viewModel.IsLoading ? Visibility.Visible : Visibility.Collapsed;
                break;

            case nameof(MainViewModel.IsRefreshing):
                RefreshProgressRing.IsActive = _viewModel.IsRefreshing;
                RefreshProgressRing.Visibility = _viewModel.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
                StatusRefreshText.Visibility = _viewModel.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
                if (!_viewModel.IsRefreshing)
                {
                    SyncVaultTreeSelectionToActiveTab();
                }

                break;

            case nameof(MainViewModel.CanGoBack):
                NavigateBackButton.IsEnabled = _viewModel.CanGoBack;
                break;

            case nameof(MainViewModel.CanGoForward):
                NavigateForwardButton.IsEnabled = _viewModel.CanGoForward;
                break;

            case nameof(MainViewModel.StatusCursorText):
                StatusCursorText.Text = _viewModel.StatusCursorText;
                break;

            case nameof(MainViewModel.SearchResultSummary):
                SearchResultSummaryText.Text = _viewModel.SearchResultSummary;
                break;

            case nameof(MainViewModel.ErrorMessage):
                ErrorInfoBar.Message = _viewModel.ErrorMessage ?? string.Empty;
                ErrorInfoBar.IsOpen = !string.IsNullOrWhiteSpace(_viewModel.ErrorMessage);
                break;

            case nameof(MainViewModel.IsLeftPaneOpen):
            case nameof(MainViewModel.IsRightPaneOpen):
            case nameof(MainViewModel.ActiveLeftPanel):
                SyncPaneVisibility();
                break;

            case nameof(MainViewModel.ActiveRightPanel):
                SyncPaneVisibility();
                RefreshInspectorsForPanelAsync(_viewModel.ActiveRightPanel);
                break;

            case nameof(MainViewModel.ActiveTab):
                SyncActiveTabVisuals();
                SyncBookmarkIcons();
                break;

            case nameof(MainViewModel.SecondaryTab):
            case nameof(MainViewModel.IsSplitViewOpen):
                SyncSplitViewVisuals();
                SyncBookmarkIcons();
                break;

            case nameof(MainViewModel.StatusSaveText):
                StatusSaveText.Text = _viewModel.StatusSaveText;
                break;

            case nameof(MainViewModel.StatusWordCountText):
                StatusWordCountText.Text = _viewModel.StatusWordCountText;
                break;

            case nameof(MainViewModel.StatusLineCountText):
                StatusLineCountText.Text = _viewModel.StatusLineCountText;
                break;

            case nameof(MainViewModel.StatusModeText):
                StatusModeText.Text = _viewModel.StatusModeText;
                break;

            case nameof(MainViewModel.SearchTagFilter):
                if (string.IsNullOrWhiteSpace(_viewModel.SearchTagFilter))
                {
                    ClearTagFilterButton.Visibility = Visibility.Collapsed;
                }
                else
                {
                    ClearTagFilterButton.Content = $"#{_viewModel.SearchTagFilter} ×";
                    ClearTagFilterButton.Visibility = Visibility.Visible;
                }

                break;
        }
    }

    private void OnTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildTabViewItems();
        SyncActiveTabVisuals();
    }

    private void RebuildTabViewItems()
    {
        _isSyncingTabs = true;
        try
        {
            foreach (var (oldVm, oldHandler) in _tabPropertyHandlers)
            {
                oldVm.PropertyChanged -= oldHandler;
            }

            _tabPropertyHandlers.Clear();
            WorkspaceTabView.TabItems.Clear();

            foreach (var tabVm in _viewModel.Tabs)
            {
                var item = new TabViewItem
                {
                    Header = tabVm.DisplayHeader,
                    Tag = tabVm,
                    IsClosable = !tabVm.IsPinned,
                    IconSource = new FontIconSource { Glyph = tabVm.IconGlyph },
                };

                item.PointerPressed += OnTabItemPointerPressed;
                item.RightTapped += OnTabItemRightTapped;
                UpdateTabItemToolTip(item, tabVm);

                PropertyChangedEventHandler handler = (s, args) =>
                {
                    if (s is not WorkspaceTabViewModel vm)
                    {
                        return;
                    }

                    if (args.PropertyName == nameof(WorkspaceTabViewModel.DisplayHeader))
                    {
                        item.Header = vm.DisplayHeader;
                        if (ReferenceEquals(vm, _viewModel.SecondaryTab))
                        {
                            SecondaryTabTitleText.Text = vm.DisplayHeader;
                        }
                    }
                    else if (args.PropertyName == nameof(WorkspaceTabViewModel.RelativePath))
                    {
                        UpdateTabItemToolTip(item, vm);
                        if (ReferenceEquals(vm, _viewModel.ActiveTab))
                        {
                            SyncEditorFilePath(EditorView, vm.RelativePath);
                            SyncActiveFilePathStatus();
                        }
                        if (ReferenceEquals(vm, _viewModel.SecondaryTab))
                        {
                            SyncEditorFilePath(SecondaryEditorView, vm.RelativePath);
                            ToolTipService.SetToolTip(SecondaryTabTitleText, GetTabToolTip(vm));
                        }
                    }
                    else if (args.PropertyName == nameof(WorkspaceTabViewModel.IsPinned))
                    {
                        item.IsClosable = !vm.IsPinned;
                        item.IconSource = new FontIconSource { Glyph = vm.IconGlyph };
                    }
                };

                tabVm.PropertyChanged += handler;
                _tabPropertyHandlers[tabVm] = handler;
                WorkspaceTabView.TabItems.Add(item);
            }

            SelectActiveTabInTabView();
        }
        finally
        {
            _isSyncingTabs = false;
        }
    }

    private void SelectActiveTabInTabView()
    {
        if (_viewModel.ActiveTab is null)
        {
            WorkspaceTabView.SelectedItem = null;
            return;
        }

        foreach (TabViewItem item in WorkspaceTabView.TabItems)
        {
            if (ReferenceEquals(item.Tag, _viewModel.ActiveTab))
            {
                WorkspaceTabView.SelectedItem = item;
                break;
            }
        }
    }

    private void SyncActiveTabVisuals()
    {
        _isSyncingTabs = true;
        try
        {
            SelectActiveTabInTabView();
        }
        finally
        {
            _isSyncingTabs = false;
        }

        var active = _viewModel.ActiveTab;
        NoTabEmptyState.Visibility = active is null ? Visibility.Visible : Visibility.Collapsed;
        EditorView.Visibility = active?.Kind == TabKind.Note ? Visibility.Visible : Visibility.Collapsed;
        GlobalGraphView.Visibility = active?.Kind == TabKind.GlobalGraph ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = active?.Kind == TabKind.Settings ? Visibility.Visible : Visibility.Collapsed;
        TemplatesView.Visibility = active?.Kind == TabKind.Templates ? Visibility.Visible : Visibility.Collapsed;
        GraphToolbar.Visibility = active?.Kind == TabKind.GlobalGraph ? Visibility.Visible : Visibility.Collapsed;

        if (active?.Kind == TabKind.GlobalGraph)
        {
            GlobalGraphView.EnsureInitialized();
            RefreshFolderFilterOptions();
            SyncGraphs();
        }
        else if (active?.Kind == TabKind.Settings)
        {
            SettingsView.Bind(_viewModel);
        }
        else if (active?.Kind == TabKind.Templates)
        {
            TemplatesView.Bind(_viewModel);
        }

        if (active is { Kind: TabKind.Note, RelativePath: not null })
        {
            SyncEditorFilePath(EditorView, active.RelativePath);
        }
        else
        {
            EditorView.SetFilePath(null, null, null);
        }

        SyncVaultTreeSelectionToActiveTab();
        SyncActiveFilePathStatus();
    }

    private void OnActiveNoteContentLoaded(object? sender, WorkspaceTabViewModel tab)
    {
        EditorView.SetVaultPath(_viewModel.CurrentVaultPath);
        EditorView.LoadDocument(tab.Content, tab.ViewMode, tab.RelativePath);
        EditorView.UpdateAutocomplete(_viewModel.AllNotes, _viewModel.GetAllTagStrings());
        SyncEditorFilePath(EditorView, tab.RelativePath);
        SyncActiveFilePathStatus();
        SyncBookmarkIcons();
    }

    private void OnSecondaryNoteContentLoaded(object? sender, WorkspaceTabViewModel tab)
    {
        SecondaryEditorView.SetVaultPath(_viewModel.CurrentVaultPath);
        SecondaryEditorView.LoadDocument(tab.Content, tab.ViewMode, tab.RelativePath);
        SecondaryEditorView.UpdateAutocomplete(_viewModel.AllNotes, _viewModel.GetAllTagStrings());
        SecondaryTabTitleText.Text = tab.DisplayHeader;
        ToolTipService.SetToolTip(SecondaryTabTitleText, GetTabToolTip(tab));
        SyncEditorFilePath(SecondaryEditorView, tab.RelativePath);
        SyncSplitViewVisuals();
        SyncBookmarkIcons();
    }

    private void SyncSplitViewVisuals()
    {
        var open = _viewModel.IsSplitViewOpen && _viewModel.SecondaryTab is { Kind: TabKind.Note };
        SplitDivider.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SecondaryEditorContainer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SplitDividerColumn.Width = open ? GridLength.Auto : new GridLength(0);
        SecondaryEditorColumn.Width = open ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (open && _viewModel.SecondaryTab is not null)
        {
            SecondaryTabTitleText.Text = _viewModel.SecondaryTab.DisplayHeader;
        }
    }

    private void SyncBookmarkIcons()
    {
        EditorView.SetBookmarked(_viewModel.IsBookmarked(_viewModel.ActiveTab?.RelativePath));
        SecondaryEditorView.SetBookmarked(_viewModel.IsBookmarked(_viewModel.SecondaryTab?.RelativePath));
    }

    private void SyncEditorFilePath(MarkdownEditorView editor, string? relativePath)
    {
        var fullPath = TryGetFullPath(relativePath);
        editor.SetFilePath(_viewModel.CurrentVaultName, relativePath, fullPath);
    }

    private void UpdateTabItemToolTip(TabViewItem item, WorkspaceTabViewModel tab)
    {
        var tip = GetTabToolTip(tab);
        ToolTipService.SetToolTip(item, tip);
    }

    private string? GetTabToolTip(WorkspaceTabViewModel tab)
    {
        if (tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return null;
        }

        var fullPath = TryGetFullPath(tab.RelativePath);
        return string.IsNullOrEmpty(fullPath)
            ? tab.RelativePath
            : $"{tab.RelativePath}\n{fullPath}";
    }

    private string? TryGetFullPath(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || !_viewModel.HasOpenVault)
        {
            return null;
        }

        try
        {
            return _viewModel.VaultService.GetFullPath(relativePath);
        }
        catch
        {
            return null;
        }
    }

    private void RevealPathInExplorer(string? relativePath)
    {
        var fullPath = TryGetFullPath(relativePath);
        if (string.IsNullOrEmpty(fullPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fullPath}\"") { UseShellExecute = true });
    }

    private void CopyNotePath(string? relativePath, bool fullPath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return;
        }

        var text = fullPath ? (TryGetFullPath(relativePath) ?? relativePath) : relativePath;
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private async Task NavigateToFolderInTreeAsync(string? relativePath)
    {
        _viewModel.IsLeftPaneOpen = true;
        _viewModel.ActiveLeftPanel = LeftPanelKind.Files;
        SyncPaneVisibility();

        if (!string.IsNullOrEmpty(relativePath))
        {
            await RevealActiveNoteInTreeAsync(relativePath);
        }
    }

    private void SyncActiveFilePathStatus()
    {
        if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } tab)
        {
            var fullPath = TryGetFullPath(tab.RelativePath);
            StatusFilePathText.Text = tab.RelativePath;
            var clickHint = ResourceHelper.GetString("Status_ClickToCopyPath", "點擊複製完整路徑");
            ToolTipService.SetToolTip(
                StatusFilePathButton,
                string.IsNullOrEmpty(fullPath) ? clickHint : $"{fullPath}\n{clickHint}");
            StatusFilePathButton.Visibility = Visibility.Visible;
        }
        else
        {
            StatusFilePathText.Text = string.Empty;
            StatusFilePathButton.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnStatusFilePathClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.ActiveTab is not { Kind: TabKind.Note, RelativePath: not null } tab)
        {
            return;
        }

        CopyNotePath(tab.RelativePath, fullPath: true);
        var originalText = tab.RelativePath;
        StatusFilePathText.Text = ResourceHelper.GetString("Status_PathCopied", "已複製路徑");
        await Task.Delay(1500);
        if (_viewModel.ActiveTab?.RelativePath == originalText)
        {
            StatusFilePathText.Text = originalText;
        }
    }

    private void SyncThemeToWebViews()
    {
        var tokens = _themeService.CurrentTokens;
        var isDark = _themeService.IsEffectiveDark;
        EditorView.ApplyTheme(tokens, isDark, _viewModel.SettingsService.Current);
        SecondaryEditorView.ApplyTheme(tokens, isDark, _viewModel.SettingsService.Current);
        GlobalGraphView.ApplyTheme(tokens, isDark);
        LocalGraphView.ApplyTheme(tokens, isDark);
    }

    private void SyncGraphs()
    {
        // Avoid re-serialising and pushing large graph payloads to the WebViews
        // when the underlying data has not changed.
        var center = _viewModel.ActiveTab?.RelativePath;
        var centerChanged = !string.Equals(_renderedGraphCenter, center, StringComparison.Ordinal);

        if (centerChanged || !ReferenceEquals(_renderedGlobalGraph, _viewModel.GlobalGraphData))
        {
            GlobalGraphView.RenderGraph(_viewModel.GlobalGraphData, center);
            _renderedGlobalGraph = _viewModel.GlobalGraphData;
        }

        if (centerChanged || !ReferenceEquals(_renderedLocalGraph, _viewModel.LocalGraphData))
        {
            LocalGraphView.RenderGraph(_viewModel.LocalGraphData, center);
            _renderedLocalGraph = _viewModel.LocalGraphData;
        }

        _renderedGraphCenter = center;
    }

    private void SyncVaultVisibility()
    {
        WelcomeView.Visibility = _viewModel.HasOpenVault ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceView.Visibility = _viewModel.HasOpenVault ? Visibility.Visible : Visibility.Collapsed;
        RecentVaultsSection.Visibility = _viewModel.RecentVaults.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        TitleVaultText.Text = _viewModel.HasOpenVault ? _viewModel.CurrentVaultName : string.Empty;
        StatusVaultText.Text = _viewModel.HasOpenVault
            ? $"知識庫：{_viewModel.CurrentVaultName}"
            : ResourceHelper.GetString("Status_NoVault", "尚未開啟知識庫");
        ToolTipService.SetToolTip(StatusVaultText, _viewModel.HasOpenVault ? _viewModel.CurrentVaultPath : null);
        SyncActiveFilePathStatus();
    }

    private void SyncPaneVisibility()
    {
        var state = _viewModel.SettingsService.Current.WindowState;
        LeftPaneColumn.Width = _viewModel.IsLeftPaneOpen
            ? new GridLength(Math.Clamp(state.LeftPaneWidth, MinSidePaneWidth, MaxSidePaneWidth))
            : new GridLength(0);
        LeftSidebarBorder.Visibility = _viewModel.IsLeftPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LeftPaneSplitter.Visibility = _viewModel.IsLeftPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LeftSplitterColumn.Width = _viewModel.IsLeftPaneOpen ? new GridLength(5) : new GridLength(0);

        RightPaneColumn.Width = _viewModel.IsRightPaneOpen
            ? new GridLength(Math.Clamp(state.RightPaneWidth, MinSidePaneWidth, MaxSidePaneWidth))
            : new GridLength(0);
        RightSidebarBorder.Visibility = _viewModel.IsRightPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        RightPaneSplitter.Visibility = _viewModel.IsRightPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        RightSplitterColumn.Width = _viewModel.IsRightPaneOpen ? new GridLength(5) : new GridLength(0);

        FilesPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Files ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Search ? Visibility.Visible : Visibility.Collapsed;
        TagsPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Tags ? Visibility.Visible : Visibility.Collapsed;
        BookmarksPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Bookmarks ? Visibility.Visible : Visibility.Collapsed;

        OutlinePanel.Visibility = _viewModel.ActiveRightPanel == RightPanelKind.Outline ? Visibility.Visible : Visibility.Collapsed;
        BacklinksPanel.Visibility = _viewModel.ActiveRightPanel == RightPanelKind.Backlinks ? Visibility.Visible : Visibility.Collapsed;
        OutgoingPanel.Visibility = _viewModel.ActiveRightPanel == RightPanelKind.OutgoingLinks ? Visibility.Visible : Visibility.Collapsed;
        LocalGraphPanel.Visibility = _viewModel.ActiveRightPanel == RightPanelKind.LocalGraph ? Visibility.Visible : Visibility.Collapsed;

        if (_viewModel.IsRightPaneOpen && _viewModel.ActiveRightPanel == RightPanelKind.LocalGraph)
        {
            LocalGraphView.EnsureInitialized();
        }

        SyncPanelButtonHighlights();
    }

    private void SyncPanelButtonHighlights()
    {
        var ribbonNormal = Application.Current.Resources["RibbonIconButtonStyle"] as Style;
        var ribbonActive = Application.Current.Resources["ActiveRibbonIconButtonStyle"] as Style;
        var toolbarNormal = Application.Current.Resources["ToolbarIconButtonStyle"] as Style;
        var toolbarActive = Application.Current.Resources["ActiveToolbarIconButtonStyle"] as Style;

        RibbonFilesButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Files ? ribbonActive : ribbonNormal;
        RibbonSearchButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Search ? ribbonActive : ribbonNormal;
        RibbonTagsButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Tags ? ribbonActive : ribbonNormal;
        RibbonBookmarksButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Bookmarks ? ribbonActive : ribbonNormal;

        RightOutlineButton.Style = _viewModel.IsRightPaneOpen && _viewModel.ActiveRightPanel == RightPanelKind.Outline ? toolbarActive : toolbarNormal;
        RightBacklinksButton.Style = _viewModel.IsRightPaneOpen && _viewModel.ActiveRightPanel == RightPanelKind.Backlinks ? toolbarActive : toolbarNormal;
        RightOutgoingButton.Style = _viewModel.IsRightPaneOpen && _viewModel.ActiveRightPanel == RightPanelKind.OutgoingLinks ? toolbarActive : toolbarNormal;
        RightLocalGraphButton.Style = _viewModel.IsRightPaneOpen && _viewModel.ActiveRightPanel == RightPanelKind.LocalGraph ? toolbarActive : toolbarNormal;
        FileTreeMultiSelectButton.Style = _isFileTreeMultiSelect ? toolbarActive : toolbarNormal;
    }

    private async void RefreshInspectorsForPanelAsync(RightPanelKind panel)
    {
        if (!_viewModel.IsRightPaneOpen || _viewModel.ActiveTab is not { Kind: TabKind.Note })
        {
            return;
        }

        try
        {
            switch (panel)
            {
                case RightPanelKind.Backlinks:
                    await _viewModel.RefreshActiveNoteInspectorsAsync(
                        includeUnlinkedMentions: true,
                        includeLocalGraph: false);
                    break;

                case RightPanelKind.LocalGraph:
                    await _viewModel.RefreshActiveNoteInspectorsAsync(
                        includeUnlinkedMentions: false,
                        includeLocalGraph: true);
                    break;
            }
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"更新面板失敗：{ex.Message}";
        }
    }

    private void SyncInspectorEmptyStates()
    {
        OutlineEmptyText.Visibility = _viewModel.OutlineHeadings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BacklinksEmptyText.Visibility = _viewModel.Backlinks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OutgoingEmptyText.Visibility = _viewModel.OutgoingLinks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BookmarksEmptyText.Visibility = _viewModel.Bookmarks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task HandleImagePasteAsync(MarkdownEditorView targetEditor, string base64, string extension)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64);
            var relPath = await _viewModel.VaultService.SaveAttachmentAsync(
                bytes,
                extension,
                _viewModel.SettingsService.Current.AttachmentsFolder);
            targetEditor.TryInsertText($"![]({relPath})");
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"儲存貼上圖片失敗：{ex.Message}";
        }
    }

    private async Task HandleGraphNodeClickAsync(string? relativePath, string label)
    {
        if (!string.IsNullOrEmpty(relativePath))
        {
            await _viewModel.OpenNoteTabAsync(relativePath);
        }
        else if (!string.IsNullOrEmpty(label))
        {
            await _viewModel.OpenWikiLinkAsync(label);
        }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowCloseWithoutPrompt)
        {
            return;
        }

        _windowStateService.CaptureWindowState(this);
        _viewModel.SettingsService.Current.WindowState.IsLeftPaneOpen = _viewModel.IsLeftPaneOpen;
        _viewModel.SettingsService.Current.WindowState.IsRightPaneOpen = _viewModel.IsRightPaneOpen;
        if (_viewModel.IsLeftPaneOpen && LeftPaneColumn.ActualWidth > MinSidePaneWidth)
        {
            _viewModel.SettingsService.Current.WindowState.LeftPaneWidth = LeftPaneColumn.ActualWidth;
        }

        if (_viewModel.IsRightPaneOpen && RightPaneColumn.ActualWidth > MinSidePaneWidth)
        {
            _viewModel.SettingsService.Current.WindowState.RightPaneWidth = RightPaneColumn.ActualWidth;
        }

        _viewModel.SaveSessionState();

        var dirtyTabs = _viewModel.Tabs.Where(t => t.Kind == TabKind.Note && t.IsDirty).ToList();
        if (dirtyTabs.Count == 0)
        {
            await _viewModel.SettingsService.SaveAsync();
            return;
        }

        args.Cancel = true;

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_UnsavedTitle", "尚有未儲存的變更"),
            Content = $"目前有 {dirtyTabs.Count} 篇筆記尚未儲存，是否要儲存後再關閉？",
            PrimaryButtonText = ResourceHelper.GetString("Dialog_SaveAndClose", "儲存並關閉"),
            SecondaryButtonText = ResourceHelper.GetString("Dialog_DiscardChanges", "不儲存"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            foreach (var tab in dirtyTabs)
            {
                await _viewModel.SaveTabAsync(tab);
            }

            await _viewModel.SettingsService.SaveAsync();
            _allowCloseWithoutPrompt = true;
            Close();
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await _viewModel.SettingsService.SaveAsync();
            _allowCloseWithoutPrompt = true;
            Close();
        }
    }

    // --- Event Handlers: Navigation & Panes ---

    private async void OnNavigateBackClick(object sender, RoutedEventArgs e) => await _viewModel.NavigateBackAsync();

    private async void OnNavigateForwardClick(object sender, RoutedEventArgs e) => await _viewModel.NavigateForwardAsync();

    private void OnLeftPaneSplitterPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_viewModel.IsLeftPaneOpen)
        {
            return;
        }

        _isResizingLeftPane = true;
        _resizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _resizeStartWidth = LeftPaneColumn.ActualWidth;
        LeftPaneSplitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnLeftPaneSplitterPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingLeftPane)
        {
            return;
        }

        var delta = e.GetCurrentPoint(RootGrid).Position.X - _resizeStartX;
        var width = Math.Clamp(_resizeStartWidth + delta, MinSidePaneWidth, MaxSidePaneWidth);
        LeftPaneColumn.Width = new GridLength(width);
        _viewModel.SettingsService.Current.WindowState.LeftPaneWidth = width;
        e.Handled = true;
    }

    private void OnLeftPaneSplitterPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingLeftPane)
        {
            return;
        }

        _isResizingLeftPane = false;
        LeftPaneSplitter.ReleasePointerCapture(e.Pointer);
        _ = _viewModel.SettingsService.SaveAsync();
        e.Handled = true;
    }

    private void OnRightPaneSplitterPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_viewModel.IsRightPaneOpen)
        {
            return;
        }

        _isResizingRightPane = true;
        _resizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _resizeStartWidth = RightPaneColumn.ActualWidth;
        RightPaneSplitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnRightPaneSplitterPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingRightPane)
        {
            return;
        }

        var delta = e.GetCurrentPoint(RootGrid).Position.X - _resizeStartX;
        var width = Math.Clamp(_resizeStartWidth - delta, MinSidePaneWidth, MaxSidePaneWidth);
        RightPaneColumn.Width = new GridLength(width);
        _viewModel.SettingsService.Current.WindowState.RightPaneWidth = width;
        e.Handled = true;
    }

    private void OnRightPaneSplitterPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingRightPane)
        {
            return;
        }

        _isResizingRightPane = false;
        RightPaneSplitter.ReleasePointerCapture(e.Pointer);
        _ = _viewModel.SettingsService.SaveAsync();
        e.Handled = true;
    }

    private void OnToggleLeftPaneClick(object sender, RoutedEventArgs e) =>
        _viewModel.IsLeftPaneOpen = !_viewModel.IsLeftPaneOpen;

    private void OnToggleRightPaneClick(object sender, RoutedEventArgs e) =>
        _viewModel.IsRightPaneOpen = !_viewModel.IsRightPaneOpen;

    private void OnShowFilesPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Files;
        _viewModel.IsLeftPaneOpen = true;
    }

    private void OnShowSearchPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Search;
        _viewModel.IsLeftPaneOpen = true;
        SearchInputBox.Focus(FocusState.Programmatic);
    }

    private void OnShowTagsPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Tags;
        _viewModel.IsLeftPaneOpen = true;
    }

    private void OnShowBookmarksPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Bookmarks;
        _viewModel.IsLeftPaneOpen = true;
    }

    private async void OnToggleSplitViewClick(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        if (_viewModel.IsSplitViewOpen)
        {
            _viewModel.CloseSplitView();
            return;
        }

        if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
        {
            await _viewModel.OpenInSplitViewAsync(active.RelativePath);
        }
        else if (_viewModel.AllNotes.FirstOrDefault() is { } firstNote)
        {
            await _viewModel.OpenInSplitViewAsync(firstNote.RelativePath);
        }
    }

    private void OnCloseSplitViewClick(object sender, RoutedEventArgs e) => _viewModel.CloseSplitView();

    private async void OnOrphanAttachmentsClick(object sender, RoutedEventArgs e) => await ShowOrphanAttachmentsDialogAsync();

    private void OnShowOutlineClick(object sender, RoutedEventArgs e) => _viewModel.ActiveRightPanel = RightPanelKind.Outline;
    private void OnShowBacklinksClick(object sender, RoutedEventArgs e) => _viewModel.ActiveRightPanel = RightPanelKind.Backlinks;
    private void OnShowOutgoingClick(object sender, RoutedEventArgs e) => _viewModel.ActiveRightPanel = RightPanelKind.OutgoingLinks;
    private void OnShowLocalGraphClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveRightPanel = RightPanelKind.LocalGraph;
        SyncGraphs();
    }

    private async void OnDailyNoteClick(object sender, RoutedEventArgs e) => await _viewModel.OpenDailyNoteAsync();
    private void OnGlobalGraphClick(object sender, RoutedEventArgs e) => _viewModel.OpenOrFocusGlobalGraphTab();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenOrFocusSettingsTab();
    private void OnErrorInfoBarClosed(InfoBar sender, InfoBarClosedEventArgs args) => _viewModel.ErrorMessage = null;

    // --- Vault & File Explorer Actions ---

    private async void OnOpenVaultClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        var hwnd = WindowNative.GetWindowHandle(this);
        InitializeWithWindow.Initialize(picker, hwnd);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            await _viewModel.OpenVaultAsync(folder.Path);
        }
    }

    private async void OnCreateSampleVaultClick(object sender, RoutedEventArgs e) =>
        await _viewModel.CreateAndOpenSampleVaultAsync();

    private async void OnRecentVaultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is string path && Directory.Exists(path))
        {
            await _viewModel.OpenVaultAsync(path);
        }
    }

    private async void OnRefreshVaultClick(object sender, RoutedEventArgs e) => await _viewModel.RefreshVaultAsync();

    private void OnFileFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        _viewModel.FileFilterText = FileFilterBox.Text;
        _viewModel.ApplyFileFilter();
    }

    private void OnToggleFileTreeMultiSelectClick(object sender, RoutedEventArgs e)
    {
        _isFileTreeMultiSelect = !_isFileTreeMultiSelect;
        if (_isFileTreeMultiSelect)
        {
            _treeRevealVersion++;
            VaultTreeView.SelectedItem = null;
            VaultTreeView.SelectionMode = TreeViewSelectionMode.Multiple;
            VaultTreeView.SelectedItems.Clear();
        }
        else
        {
            VaultTreeView.SelectedItems.Clear();
            VaultTreeView.SelectionMode = TreeViewSelectionMode.Single;
            SyncVaultTreeSelectionToActiveTab();
        }

        SyncPanelButtonHighlights();
    }

    private void SyncVaultTreeSelectionToActiveTab()
    {
        if (_isFileTreeMultiSelect)
        {
            return;
        }

        if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
        {
            _ = RevealActiveNoteInTreeAsync(active.RelativePath);
        }
        else
        {
            ClearVaultTreeSelection();
        }
    }

    private void ClearVaultTreeSelection()
    {
        _treeRevealVersion++;
        if (!_isFileTreeMultiSelect)
        {
            VaultTreeView.SelectedItem = null;
        }
    }

    private async Task RevealActiveNoteInTreeAsync(string relativePath)
    {
        var version = ++_treeRevealVersion;
        var nodeVm = _viewModel.FindTreeNode(relativePath);
        if (nodeVm is null)
        {
            if (!_isFileTreeMultiSelect)
            {
                VaultTreeView.SelectedItem = null;
            }

            return;
        }

        var anyExpanded = false;
        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var prefix = string.Empty;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            prefix = prefix.Length == 0 ? segments[i] : prefix + "/" + segments[i];
            var folder = _viewModel.FindTreeNode(prefix);
            if (folder is not null)
            {
                var folderContainer = VaultTreeView.ContainerFromItem(folder) as TreeViewItem;
                var isContainerCollapsed = folderContainer is not null && !folderContainer.IsExpanded;
                if (!folder.IsExpanded || isContainerCollapsed)
                {
                    folder.IsExpanded = true;
                    if (folderContainer is not null)
                    {
                        folderContainer.IsExpanded = true;
                    }

                    anyExpanded = true;
                }
            }
        }

        if (anyExpanded)
        {
            await Task.Delay(50);
            if (version != _treeRevealVersion)
            {
                return;
            }
        }

        if (!_isFileTreeMultiSelect)
        {
            VaultTreeView.SelectedItem = nodeVm;
        }

        if (VaultTreeView.ContainerFromItem(nodeVm) is FrameworkElement container)
        {
            container.StartBringIntoView();
        }
    }

    private async void OnSortNameAscClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.NameAsc);
    private async void OnSortNameDescClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.NameDesc);
    private async void OnSortModifiedDescClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.ModifiedDesc);
    private async void OnSortModifiedAscClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.ModifiedAsc);

    private async void OnVaultTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (_isFileTreeMultiSelect)
        {
            return;
        }

        if (args.InvokedItem is FileTreeNodeViewModel node)
        {
            if (node.IsFolder)
            {
                VaultTreeView.SelectedItem = node;
            }
            else
            {
                await _viewModel.OpenNoteTabAsync(node.RelativePath);
            }
        }
    }

    private void OnTreeItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TreeViewItem tvi || tvi.DataContext is not FileTreeNodeViewModel node)
        {
            return;
        }

        var selectedNodes = _isFileTreeMultiSelect
            ? VaultTreeView.SelectedItems.OfType<FileTreeNodeViewModel>().ToList()
            : [node];
        if (!selectedNodes.Contains(node))
        {
            selectedNodes = [node];
        }

        if (selectedNodes.Count > 1)
        {
            var multiFlyout = new MenuFlyout();
            var moveSelected = new MenuFlyoutItem
            {
                Text = $"移動選取的 {selectedNodes.Count} 個項目…",
            };
            moveSelected.Click += async (_, _) => await PromptMoveItemsAsync(selectedNodes);
            multiFlyout.Items.Add(moveSelected);

            var deleteSelected = new MenuFlyoutItem
            {
                Text = ResourceHelper.Format("Menu_DeleteSelectedFormat", selectedNodes.Count),
            };
            deleteSelected.Click += async (_, _) => await PromptDeleteItemsAsync(selectedNodes);
            multiFlyout.Items.Add(new MenuFlyoutSeparator());
            multiFlyout.Items.Add(deleteSelected);
            multiFlyout.ShowAt(tvi, e.GetPosition(tvi));
            e.Handled = true;
            return;
        }

        var flyout = new MenuFlyout();

        if (node.IsFolder)
        {
            var newInFolder = new MenuFlyoutItem { Text = "在此資料夾新增筆記" };
            newInFolder.Click += async (_, _) => await PromptCreateNoteAsync(node.RelativePath);
            flyout.Items.Add(newInFolder);
        }
        else
        {
            var splitItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_OpenInSplitView", "在分割視窗開啟") };
            splitItem.Click += async (_, _) => await _viewModel.OpenInSplitViewAsync(node.RelativePath);
            flyout.Items.Add(splitItem);

            var isBookmarked = _viewModel.IsBookmarked(node.RelativePath);
            var bookmarkItem = new MenuFlyoutItem
            {
                Text = isBookmarked
                    ? ResourceHelper.GetString("Action_RemoveBookmark", "移除書籤")
                    : ResourceHelper.GetString("Action_AddBookmark", "加入書籤"),
            };
            bookmarkItem.Click += async (_, _) => await _viewModel.ToggleBookmarkAsync(node.RelativePath);
            flyout.Items.Add(bookmarkItem);

            flyout.Items.Add(new MenuFlyoutSeparator());
        }

        var moveItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_MoveToFolder", "移動至資料夾…") };
        moveItem.Click += async (_, _) => await PromptMoveItemAsync(node);
        flyout.Items.Add(moveItem);

        var renameItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_Rename", "重新命名") };
        renameItem.Click += async (_, _) => await PromptRenameItemAsync(node);
        flyout.Items.Add(renameItem);

        var revealItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_RevealInExplorer", "在檔案總管中顯示") };
        revealItem.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{node.FullPath}\"") { UseShellExecute = true });
        };
        flyout.Items.Add(revealItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_Delete", "刪除") };
        deleteItem.Click += async (_, _) => await PromptDeleteItemAsync(node);
        flyout.Items.Add(deleteItem);

        flyout.ShowAt(tvi, e.GetPosition(tvi));
        e.Handled = true;
    }

    private void OnVaultTreeDragItemsStarting(TreeView sender, TreeViewDragItemsStartingEventArgs args)
    {
        if (args.Items.Count == 0)
        {
            args.Cancel = true;
            return;
        }

        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private async void OnVaultTreeDragItemsCompleted(TreeView sender, TreeViewDragItemsCompletedEventArgs args)
    {
        if (args.DropResult == DataPackageOperation.None)
        {
            return;
        }

        var draggedNodes = args.Items
            .Select(ExtractFileTreeNode)
            .Where(static n => n is not null)
            .Cast<FileTreeNodeViewModel>()
            .ToList();

        if (draggedNodes.Count == 0)
        {
            return;
        }

        var parentNode = ExtractFileTreeNode(args.NewParentItem);
        string? targetFolder = parentNode switch
        {
            null => null,
            { IsFolder: true } => parentNode.RelativePath,
            _ => NormalizeFolderPath(Path.GetDirectoryName(parentNode.RelativePath)),
        };

        var toMove = draggedNodes
            .Where(n => !string.Equals(
                NormalizeFolderPath(Path.GetDirectoryName(n.RelativePath)),
                targetFolder,
                StringComparison.OrdinalIgnoreCase))
            .Select(n => n.RelativePath)
            .ToList();

        if (toMove.Count == 0)
        {
            await _viewModel.RefreshVaultAsync();
            return;
        }

        try
        {
            if (toMove.Count == 1)
            {
                await _viewModel.MoveItemAsync(toMove[0], targetFolder);
            }
            else
            {
                await _viewModel.MoveItemsAsync(toMove, targetFolder);
            }
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"移動失敗：{ex.Message}";
            await _viewModel.RefreshVaultAsync();
        }
    }

    private static FileTreeNodeViewModel? ExtractFileTreeNode(object? item) => item switch
    {
        FileTreeNodeViewModel node => node,
        TreeViewNode tvn => tvn.Content as FileTreeNodeViewModel,
        _ => null,
    };

    private static string? NormalizeFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/').Trim('/');
        return normalized.Length == 0 ? null : normalized;
    }

    private async Task PromptMoveItemsAsync(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var folders = _viewModel.VaultService.GetAllFolderRelativePaths();
        var options = new List<(string Label, string? FolderPath)> { ("（知識庫根目錄）", null) };
        foreach (var folder in folders)
        {
            var invalid = nodes.Any(n =>
                n.IsFolder &&
                (string.Equals(folder, n.RelativePath, StringComparison.OrdinalIgnoreCase) ||
                 folder.StartsWith(n.RelativePath + "/", StringComparison.OrdinalIgnoreCase)));
            if (!invalid)
            {
                options.Add((folder, folder));
            }
        }

        var list = new ListView
        {
            Height = 240,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = options.Select(o => o.Label).ToList(),
            SelectedIndex = 0,
        };

        var dialog = new ContentDialog
        {
            Title = $"移動 {nodes.Count} 個項目至資料夾",
            Content = list,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary &&
            list.SelectedIndex >= 0 &&
            list.SelectedIndex < options.Count)
        {
            try
            {
                await _viewModel.MoveItemsAsync(
                    nodes.Select(n => n.RelativePath).ToList(),
                    options[list.SelectedIndex].FolderPath);
            }
            catch (Exception ex)
            {
                _viewModel.ErrorMessage = $"移動失敗：{ex.Message}";
            }
        }
    }

    private async Task PromptMoveItemAsync(FileTreeNodeViewModel node)
    {
        var folders = _viewModel.VaultService.GetAllFolderRelativePaths();
        var options = new List<(string Label, string? FolderPath)> { ("（知識庫根目錄）", null) };
        foreach (var f in folders)
        {
            if (node.IsFolder &&
                (string.Equals(f, node.RelativePath, StringComparison.OrdinalIgnoreCase) ||
                 f.StartsWith(node.RelativePath + "/", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            options.Add((f, f));
        }

        var list = new ListView
        {
            Height = 240,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = options.Select(o => o.Label).ToList(),
            SelectedIndex = 0,
        };

        var dialog = new ContentDialog
        {
            Title = $"移動「{node.Name}」至資料夾",
            Content = list,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && list.SelectedIndex >= 0 && list.SelectedIndex < options.Count)
        {
            try
            {
                await _viewModel.MoveItemAsync(node.RelativePath, options[list.SelectedIndex].FolderPath);
            }
            catch (Exception ex)
            {
                _viewModel.ErrorMessage = $"移動失敗：{ex.Message}";
            }
        }
    }

    private string? GetDefaultNewNoteFolder()
    {
        if (!_isFileTreeMultiSelect &&
            VaultTreeView.SelectedItem is FileTreeNodeViewModel { IsFolder: true } folder)
        {
            return folder.RelativePath;
        }

        return null;
    }

    private async void OnNewNoteClick(object sender, RoutedEventArgs e) => await PromptCreateNoteAsync(GetDefaultNewNoteFolder());
    private async void OnNewFolderClick(object sender, RoutedEventArgs e) => await PromptCreateFolderAsync(null);

    private async Task PromptCreateNoteAsync(string? folderRelativePath)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var request = await ShowCreateNoteDialogAsync(folderRelativePath);
        if (request is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(request.Value.TemplatePath))
        {
            await _viewModel.CreateNoteFromTemplateAsync(
                request.Value.Name,
                request.Value.FolderPath,
                request.Value.TemplatePath);
        }
        else
        {
            await _viewModel.CreateNoteAsync(request.Value.Name, request.Value.FolderPath);
        }
    }

    private async Task PromptCreateFolderAsync(string? parentRelativePath)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var name = await ShowNamePromptDialogAsync(
            ResourceHelper.GetString("Dialog_NewFolderTitle", "新增資料夾"),
            "新資料夾");
        if (!string.IsNullOrWhiteSpace(name))
        {
            await _viewModel.CreateFolderAsync(name, parentRelativePath);
        }
    }

    private async Task PromptRenameItemAsync(FileTreeNodeViewModel node)
    {
        var newName = await ShowNamePromptDialogAsync(
            ResourceHelper.GetString("Dialog_RenameTitle", "重新命名"),
            node.Name);
        if (!string.IsNullOrWhiteSpace(newName) && !string.Equals(newName, node.Name, StringComparison.Ordinal))
        {
            await _viewModel.RenameItemAsync(node.RelativePath, newName);
        }
    }

    private async Task PromptDeleteItemAsync(FileTreeNodeViewModel node)
    {
        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
            Content = ResourceHelper.Format("Dialog_DeleteMessage", node.Name),
            PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _viewModel.DeleteItemAsync(node.RelativePath);
        }
    }

    private async Task PromptDeleteItemsAsync(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var preview = string.Join("\n", nodes.Take(6).Select(n => $"• {n.Name}"));
        if (nodes.Count > 6)
        {
            preview += "\n" + ResourceHelper.Format("Dialog_MultiDeleteMore", nodes.Count - 6);
        }

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
            Content = ResourceHelper.Format("Dialog_MultiDeleteMessage", nodes.Count) + "\n\n" + preview,
            PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _viewModel.DeleteItemsAsync(nodes.Select(n => n.RelativePath).ToList());
        }
    }

    private async Task<string?> ShowNamePromptDialogAsync(string title, string initialValue)
    {
        var input = new TextBox
        {
            Text = initialValue,
            PlaceholderText = ResourceHelper.GetString("Dialog_NamePlaceholder", "請輸入名稱"),
        };
        input.SelectAll();

        var dialog = new ContentDialog
        {
            Title = title,
            Content = input,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    // --- TabView Handlers ---

    private async void OnAddTabButtonClick(TabView sender, object args) => await PromptCreateNoteAsync(GetDefaultNewNoteFolder());

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingTabs)
        {
            return;
        }

        if (WorkspaceTabView.SelectedItem is TabViewItem { Tag: WorkspaceTabViewModel tab })
        {
            _viewModel.ActiveTab = tab;
        }
    }

    private async void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.Tag is not WorkspaceTabViewModel tab)
        {
            return;
        }

        await CloseTabAsync(tab);
    }

    private void OnTabItemsChanged(TabView sender, IVectorChangedEventArgs args)
    {
        if (_isSyncingTabs || args.CollectionChange != CollectionChange.ItemInserted)
        {
            return;
        }

        // Sync drag-and-drop reordered tab order back into ViewModel.Tabs
        var reordered = WorkspaceTabView.TabItems
            .OfType<TabViewItem>()
            .Select(i => i.Tag)
            .OfType<WorkspaceTabViewModel>()
            .ToList();

        if (reordered.Count != _viewModel.Tabs.Count)
        {
            return;
        }

        _isSyncingTabs = true;
        try
        {
            for (var i = 0; i < reordered.Count; i++)
            {
                var currentIdx = _viewModel.Tabs.IndexOf(reordered[i]);
                if (currentIdx >= 0 && currentIdx != i)
                {
                    _viewModel.Tabs.Move(currentIdx, i);
                }
            }
        }
        finally
        {
            _isSyncingTabs = false;
        }
    }

    private async void OnTabItemPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (point.Properties.IsMiddleButtonPressed &&
            sender is TabViewItem { Tag: WorkspaceTabViewModel tab } &&
            !tab.IsPinned)
        {
            e.Handled = true;
            await CloseTabAsync(tab);
        }
    }

    private void OnTabItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TabViewItem tvi || tvi.Tag is not WorkspaceTabViewModel tab)
        {
            return;
        }

        var flyout = new MenuFlyout();

        var pinItem = new MenuFlyoutItem
        {
            Text = tab.IsPinned
                ? ResourceHelper.GetString("Action_UnpinTab", "取消釘選")
                : ResourceHelper.GetString("Action_PinTab", "釘選頁籤"),
        };
        pinItem.Click += (_, _) => _viewModel.TogglePinTab(tab);
        flyout.Items.Add(pinItem);

        if (tab.Kind == TabKind.Note && !string.IsNullOrEmpty(tab.RelativePath))
        {
            var splitItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_OpenInSplitView", "在分割視窗開啟") };
            splitItem.Click += async (_, _) => await _viewModel.OpenInSplitViewAsync(tab.RelativePath);
            flyout.Items.Add(splitItem);

            flyout.Items.Add(new MenuFlyoutSeparator());

            var revealTreeItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_RevealInTree", "在檔案樹中定位") };
            revealTreeItem.Click += async (_, _) => await NavigateToFolderInTreeAsync(tab.RelativePath);
            flyout.Items.Add(revealTreeItem);

            var revealExplorerItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_RevealInExplorer", "在檔案總管中顯示") };
            revealExplorerItem.Click += (_, _) => RevealPathInExplorer(tab.RelativePath);
            flyout.Items.Add(revealExplorerItem);

            var copyRelativeItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_CopyRelativePath", "複製相對路徑") };
            copyRelativeItem.Click += (_, _) => CopyNotePath(tab.RelativePath, fullPath: false);
            flyout.Items.Add(copyRelativeItem);

            var copyFullItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_CopyFullPath", "複製完整路徑") };
            copyFullItem.Click += (_, _) => CopyNotePath(tab.RelativePath, fullPath: true);
            flyout.Items.Add(copyFullItem);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var closeOthersItem = new MenuFlyoutItem { Text = "關閉其他未釘選頁籤" };
        closeOthersItem.Click += async (_, _) =>
        {
            var others = _viewModel.Tabs.Where(t => t != tab && !t.IsPinned).ToList();
            foreach (var other in others)
            {
                await CloseTabAsync(other);
            }
        };
        flyout.Items.Add(closeOthersItem);

        if (!tab.IsPinned)
        {
            var closeItem = new MenuFlyoutItem { Text = "關閉頁籤" };
            closeItem.Click += async (_, _) => await CloseTabAsync(tab);
            flyout.Items.Add(closeItem);
        }

        flyout.ShowAt(tvi, e.GetPosition(tvi));
        e.Handled = true;
    }

    private async Task CloseTabAsync(WorkspaceTabViewModel tab)
    {
        if (tab.IsPinned)
        {
            return;
        }

        if (tab.Kind == TabKind.Note && tab.IsDirty)
        {
            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_UnsavedTitle", "尚有未儲存的變更"),
                Content = ResourceHelper.Format("Dialog_UnsavedMessage", tab.Title),
                PrimaryButtonText = ResourceHelper.GetString("Dialog_SaveAndClose", "儲存並關閉"),
                SecondaryButtonText = ResourceHelper.GetString("Dialog_DiscardChanges", "不儲存"),
                CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.None)
            {
                return;
            }

            if (res == ContentDialogResult.Primary)
            {
                await _viewModel.SaveTabAsync(tab);
            }
        }

        var idx = _viewModel.Tabs.IndexOf(tab);
        if (idx < 0)
        {
            return;
        }

        var nextActive = _viewModel.ActiveTab == tab
            ? (_viewModel.Tabs.Count > 1
                ? _viewModel.Tabs[idx > 0 ? idx - 1 : 1]
                : null)
            : _viewModel.ActiveTab;

        _viewModel.RememberClosedTab(tab);
        _viewModel.NotifyTabClosed(tab);
        if (_viewModel.ActiveTab == tab)
        {
            _viewModel.ActiveTab = nextActive;
        }

        _viewModel.Tabs.Remove(tab);

        if (_viewModel.SecondaryTab == tab)
        {
            _viewModel.CloseSplitView();
        }
    }

    // --- Search, Tags, Outline, Backlinks, Outgoing Links ---

    private void RefreshFolderFilterOptions()
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var folders = _viewModel.GetAllFolderStrings();
        var tags = _viewModel.GetAllTagStrings();

        _isSyncingFilters = true;
        try
        {
            var folderItems = new List<string> { AllFoldersLabel };
            folderItems.AddRange(folders);
            SearchFolderFilterCombo.ItemsSource = folderItems;
            SearchFolderFilterCombo.SelectedIndex = FindFilterIndex(folderItems, _viewModel.SearchFolderFilter);

            GraphFolderFilterCombo.ItemsSource = folderItems;
            GraphFolderFilterCombo.SelectedIndex = FindFilterIndex(folderItems, _viewModel.GraphFolderFilter);

            var tagItems = new List<string> { AllTagsLabel };
            tagItems.AddRange(tags);
            GraphTagFilterCombo.ItemsSource = tagItems;
            GraphTagFilterCombo.SelectedIndex = FindFilterIndex(tagItems, _viewModel.GraphTagFilter);
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private static int FindFilterIndex(IReadOnlyList<string> items, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0;
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i], value, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    private static string GetSelectedFilter(ComboBox combo, string allLabel)
    {
        return combo.SelectedItem is string value && !string.Equals(value, allLabel, StringComparison.Ordinal)
            ? value
            : string.Empty;
    }

    private async void OnSearchFolderFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingFilters)
        {
            return;
        }

        _viewModel.SearchFolderFilter = GetSelectedFilter(SearchFolderFilterCombo, AllFoldersLabel);
        if (_viewModel.HasOpenVault && !string.IsNullOrWhiteSpace(_viewModel.SearchQuery))
        {
            await RunSearchFromUiAsync();
        }
    }

    private async void OnGraphFolderFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingFilters)
        {
            return;
        }

        _viewModel.GraphFolderFilter = GetSelectedFilter(GraphFolderFilterCombo, AllFoldersLabel);
        await _viewModel.RefreshGlobalGraphWithFiltersAsync();
        SyncGraphs();
    }

    private async void OnGraphTagFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingFilters)
        {
            return;
        }

        _viewModel.GraphTagFilter = GetSelectedFilter(GraphTagFilterCombo, AllTagsLabel);
        await _viewModel.RefreshGlobalGraphWithFiltersAsync();
        SyncGraphs();
    }

    private async void OnResetGraphFiltersClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GraphFolderFilter = string.Empty;
        _viewModel.GraphTagFilter = string.Empty;
        GraphSearchBox.Text = string.Empty;
        RefreshFolderFilterOptions();
        await _viewModel.RefreshGlobalGraphWithFiltersAsync();
        SyncGraphs();
    }

    private void OnGraphSearchBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            GlobalGraphView.FocusNode(GraphSearchBox.Text);
            e.Handled = true;
        }
    }

    private async void OnSearchBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            await RunSearchFromUiAsync();
        }
    }

    private async void OnExecuteSearchClick(object sender, RoutedEventArgs e) => await RunSearchFromUiAsync();

    private async Task RunSearchFromUiAsync()
    {
        RefreshFolderFilterOptions();
        _viewModel.SearchQuery = SearchInputBox.Text;
        _viewModel.SearchUseRegex = SearchRegexToggle.IsChecked == true;
        _viewModel.SearchCaseSensitive = SearchCaseToggle.IsChecked == true;
        await _viewModel.ExecuteSearchAsync();
    }

    private async void OnClearTagFilterClick(object sender, RoutedEventArgs e)
    {
        _viewModel.SearchTagFilter = string.Empty;
        await RunSearchFromUiAsync();
    }

    private async void OnSearchResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SearchResultItem item)
        {
            var firstLine = item.Matches.FirstOrDefault()?.LineNumber;
            await _viewModel.OpenNoteTabAsync(item.RelativePath, firstLine);
        }
    }

    private async void OnTagTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is TagNode node)
        {
            await _viewModel.FilterByTagAsync(node.FullTag);
        }
    }

    private async void OnBookmarkItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BookmarkItem item)
        {
            await _viewModel.OpenNoteTabAsync(item.RelativePath);
        }
    }

    private async void OnRemoveBookmarkClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string relPath })
        {
            await _viewModel.ToggleBookmarkAsync(relPath);
        }
    }

    private async void OnBatchReplaceClick(object sender, RoutedEventArgs e)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        _viewModel.SearchQuery = SearchInputBox.Text;
        _viewModel.ReplaceQuery = ReplaceInputBox.Text;
        _viewModel.SearchUseRegex = SearchRegexToggle.IsChecked == true;
        _viewModel.SearchCaseSensitive = SearchCaseToggle.IsChecked == true;

        if (string.IsNullOrWhiteSpace(_viewModel.SearchQuery))
        {
            return;
        }

        try
        {
            var (fileCount, occurrenceCount) = await _viewModel.PreviewBatchReplaceAsync();
            if (occurrenceCount == 0)
            {
                ReplaceStatusText.Text = "找不到符合的內容可取代。";
                ReplaceStatusText.Visibility = Visibility.Visible;
                return;
            }

            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_BatchReplaceTitle", "確認全域批次取代"),
                Content = $"將在 {fileCount} 篇筆記中把 {occurrenceCount} 處「{_viewModel.SearchQuery}」取代為「{_viewModel.ReplaceQuery}」。確定要執行嗎？",
                PrimaryButtonText = ResourceHelper.GetString("Action_ReplaceAll", "全部取代"),
                CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var result = await _viewModel.ExecuteBatchReplaceAsync();
                ReplaceStatusText.Text = $"已完成：於 {result.ModifiedFileCount} 篇筆記中取代 {result.TotalReplacementCount} 處。";
                ReplaceStatusText.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"批次取代失敗：{ex.Message}";
        }
    }

    private void OnOutlineItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HeadingItem heading)
        {
            _viewModel.RequestScrollToLine(heading.LineNumber);
        }
    }

    private async void OnBacklinkItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BacklinkItem item)
        {
            await _viewModel.OpenNoteTabAsync(item.SourceRelativePath, item.LineNumber);
        }
    }

    private async void OnLinkMentionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BacklinkItem mention })
        {
            await _viewModel.LinkUnlinkedMentionAsync(mention);
        }
    }

    private async void OnOutgoingLinkClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is NoteLink link)
        {
            await _viewModel.OpenWikiLinkAsync(link.TargetName, link.HeadingAnchor);
        }
    }

    // --- Quick Switcher (Ctrl+O), Command Palette (Ctrl+P), Templates ---

    private async void OnQuickSwitcherClick(object sender, RoutedEventArgs e) => await ShowQuickSwitcherAsync();
    private async void OnCommandPaletteClick(object sender, RoutedEventArgs e) => await ShowCommandPaletteAsync();
    private async void OnTemplatesClick(object sender, RoutedEventArgs e) => await ShowTemplatePickerAsync();
    private void OnManageTemplatesClick(object sender, RoutedEventArgs e) => _viewModel.OpenOrFocusTemplatesTab();

    private async void OnQuickSwitcherShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowQuickSwitcherAsync();
    }

    private async void OnCommandPaletteShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowCommandPaletteAsync();
    }

    private void OnGlobalSearchShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _viewModel.ActiveLeftPanel = LeftPanelKind.Search;
        _viewModel.IsLeftPaneOpen = true;
        SearchInputBox.Focus(FocusState.Programmatic);
    }

    private async void OnSaveShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await _viewModel.SaveActiveNoteAsync();
    }

    private async void OnNewNoteShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await PromptCreateNoteAsync(GetDefaultNewNoteFolder());
    }

    private async void OnCloseTabShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_viewModel.ActiveTab is { } tab)
        {
            await CloseTabAsync(tab);
        }
    }

    private void OnNextTabShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CycleActiveTab(1);
    }

    private void OnPreviousTabShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        CycleActiveTab(-1);
    }

    private void CycleActiveTab(int direction)
    {
        if (_viewModel.Tabs.Count == 0)
        {
            return;
        }

        var index = _viewModel.ActiveTab is { } active ? _viewModel.Tabs.IndexOf(active) : 0;
        if (index < 0)
        {
            index = 0;
        }

        var next = (index + direction + _viewModel.Tabs.Count) % _viewModel.Tabs.Count;
        _viewModel.ActiveTab = _viewModel.Tabs[next];
    }

    private async void OnReopenClosedTabShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await _viewModel.ReopenLastClosedTabAsync();
    }

    private void OnToggleReadingModeShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_viewModel.ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return;
        }

        var next = tab.ViewMode == EditorViewMode.Reading
            ? EditorViewMode.LivePreview
            : EditorViewMode.Reading;
        EditorView.SetMode(next);
        _viewModel.SetActiveTabViewMode(next);
    }

    private async void OnRenameActiveNoteShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_viewModel.ActiveTab is not { Kind: TabKind.Note, RelativePath: not null } tab)
        {
            return;
        }

        var node = _viewModel.FindTreeNode(tab.RelativePath);
        if (node is not null)
        {
            await PromptRenameItemAsync(node);
        }
    }

    private async void OnNavigateBackShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await _viewModel.NavigateBackAsync();
    }

    private async void OnNavigateForwardShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await _viewModel.NavigateForwardAsync();
    }

    private void OnToggleLeftPaneShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _viewModel.IsLeftPaneOpen = !_viewModel.IsLeftPaneOpen;
    }

    private void OnToggleRightPaneShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _viewModel.IsRightPaneOpen = !_viewModel.IsRightPaneOpen;
    }

    private void OnToggleZenModeShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        var anyOpen = _viewModel.IsLeftPaneOpen || _viewModel.IsRightPaneOpen;
        _viewModel.IsLeftPaneOpen = !anyOpen;
        _viewModel.IsRightPaneOpen = !anyOpen;
    }

    private void OnStatusModeClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return;
        }

        var next = tab.ViewMode switch
        {
            EditorViewMode.LivePreview => EditorViewMode.Reading,
            EditorViewMode.Reading => EditorViewMode.Source,
            _ => EditorViewMode.LivePreview,
        };
        EditorView.SetMode(next);
        _viewModel.SetActiveTabViewMode(next);
    }

    private async void OnExternalContentConflictDetected(object? sender, ExternalContentConflictEventArgs e)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_ExternalChangeTitle", "筆記已在外部變更"),
                Content = ResourceHelper.Format(
                    "Dialog_ExternalChangeMessage",
                    e.Tab.Title),
                PrimaryButtonText = ResourceHelper.GetString("Dialog_ReloadFromDisk", "重新載入"),
                SecondaryButtonText = ResourceHelper.GetString("Dialog_KeepLocal", "保留目前編輯"),
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = RootGrid.XamlRoot,
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                _viewModel.ReloadTabFromDisk(e.Tab, e.DiskContent);
            }
            else
            {
                _viewModel.KeepLocalTabContent(e.Tab);
            }
        });
    }
}
