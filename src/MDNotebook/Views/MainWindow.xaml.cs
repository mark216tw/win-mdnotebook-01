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
    private Views.Pages.SettingsPage? _settingsView;
    private Views.Pages.TemplatesPage? _templatesView;
    private bool _isSyncingTabs;
    private bool _allowCloseWithoutPrompt;
    private bool _isClosing;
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
    private double _filesHeaderTitleWidth;
    private List<PaletteItemViewModel> _paletteItems = [];
    private const double MinSidePaneWidth = 180;
    private int _cursorLine;
    private const double MaxSidePaneWidth = 560;
    private static string AllFoldersLabel => ResourceHelper.GetString("Filter_AllFolders", "（所有資料夾）");
    private static string AllTagsLabel => ResourceHelper.GetString("Filter_AllTags", "（所有標籤）");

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

        // 側欄要在第一次繪製前就定位；等知識庫載入完才套用，畫面會跳動一次。
        var windowState = _viewModel.SettingsService.Current.WindowState;
        _viewModel.IsLeftPaneOpen = windowState.IsLeftPaneOpen;
        _viewModel.IsRightPaneOpen = windowState.IsRightPaneOpen;
        SyncPaneVisibility();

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

        // 主題與閱讀行寬要在第一篇文件顯示前送進編輯器，否則顯示後會重新排版。
        SyncThemeToWebViews();

        await _viewModel.InitializeAsync();

        SyncPaneVisibility();
        SyncVaultVisibility();
        SyncInspectorEmptyStates();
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
        _viewModel.OutlineHeadings.CollectionChanged += (_, _) =>
        {
            SyncInspectorEmptyStates();
            SyncOutlineHighlight();
        };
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
        _viewModel.NoteTabClosed += (_, docId) =>
        {
            EditorView.CloseDocument(docId);
            SecondaryEditorView.CloseDocument(docId);
        };
        _viewModel.TabContentReplaced += (_, tab) =>
        {
            EditorView.SyncContent(tab.Id, tab.Content);
            SecondaryEditorView.SyncContent(tab.Id, tab.Content);
        };
        _viewModel.FlushEditorsAsync = () => Task.WhenAll(EditorView.FlushAsync(), SecondaryEditorView.FlushAsync());
        _viewModel.ScrollToLineRequested += (_, line) => EditorView.ScrollToLine(line);
        _viewModel.GraphDataUpdated += (_, _) => SyncGraphs();
        _viewModel.AutocompleteDataUpdated += (_, _) =>
        {
            var tags = _viewModel.GetAllTagStrings();
            EditorView.UpdateAutocomplete(_viewModel.AllNotes, tags);
            SecondaryEditorView.UpdateAutocomplete(_viewModel.AllNotes, tags);
        };

        _viewModel.VaultService.VaultFilesChanged += (_, changes) =>
        {
            DispatcherQueue.TryEnqueue(async () => await _viewModel.ApplyVaultChangesAsync(changes));
        };

        _themeService.ThemeChanged += (_, _) => SyncThemeToWebViews();

        EditorView.ContentChanged += (_, e) => OnEditorContentChanged(EditorView, e.DocId, e.Content);
        EditorView.WikiLinkClicked += async (_, link) => await _viewModel.OpenWikiLinkAsync(link.Target, link.Anchor);
        EditorView.SaveRequested += async (_, _) => await _viewModel.SaveActiveNoteAsync();
        EditorView.ViewModeChanged += (_, mode) => _viewModel.SetActiveTabViewMode(mode);
        EditorView.ImageSaveRequested += async (_, img) => await HandleImagePasteAsync(EditorView, img.Base64, img.Extension);
        EditorView.ImageInsertRequested += async (_, _) => await PickAndInsertImageAsync(EditorView);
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
        EditorView.CursorStatsChanged += (_, stats) =>
        {
            _viewModel.UpdateCursorStatus(stats);
            _cursorLine = stats.Line;
            SyncOutlineHighlight();
        };
        EditorView.FolderSegmentClicked += async (_, folderPath) => await NavigateToFolderInTreeAsync(folderPath);
        EditorView.RevealInExplorerRequested += (_, _) => RevealPathInExplorer(_viewModel.ActiveTab?.RelativePath);
        EditorView.CopyPathRequested += (_, _) => CopyNotePath(_viewModel.ActiveTab?.RelativePath, fullPath: true);
        _viewModel.ExternalContentConflictDetected += OnExternalContentConflictDetected;

        SecondaryEditorView.ContentChanged += (_, e) => OnEditorContentChanged(SecondaryEditorView, e.DocId, e.Content);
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
        SecondaryEditorView.ImageInsertRequested += async (_, _) => await PickAndInsertImageAsync(SecondaryEditorView);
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
    }

    private void OnEditorContentChanged(MarkdownEditorView source, string? docId, string content)
    {
        // Resolve by document id: the active tab may already have changed.
        var tab = _viewModel.Tabs.FirstOrDefault(t => t.Kind == TabKind.Note && t.Id == docId);
        if (tab is null)
        {
            return;
        }

        _viewModel.HandleEditorContentChanged(tab, content);
        var other = ReferenceEquals(source, EditorView) ? SecondaryEditorView : EditorView;
        other.SyncContent(tab.Id, content);
        if (ReferenceEquals(tab, _viewModel.SecondaryTab))
        {
            SecondaryTabTitleText.Text = tab.DisplayHeader;
        }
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
                SyncOutlineHighlight();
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
        GraphToolbar.Visibility = active?.Kind == TabKind.GlobalGraph ? Visibility.Visible : Visibility.Collapsed;

        if (active?.Kind == TabKind.Settings)
        {
            if (_settingsView is null)
            {
                _settingsView = new Views.Pages.SettingsPage();
                _settingsView.EditorSettingsChanged += (_, _) => SyncThemeToWebViews();
                TabContentGrid.Children.Add(_settingsView);
            }

            _settingsView.Visibility = Visibility.Visible;
            _settingsView.Bind(_viewModel);
        }
        else if (_settingsView is not null)
        {
            _settingsView.Visibility = Visibility.Collapsed;
        }

        if (active?.Kind == TabKind.Templates)
        {
            if (_templatesView is null)
            {
                _templatesView = new Views.Pages.TemplatesPage();
                TabContentGrid.Children.Add(_templatesView);
            }

            _templatesView.Visibility = Visibility.Visible;
            _templatesView.Bind(_viewModel);
        }
        else if (_templatesView is not null)
        {
            _templatesView.Visibility = Visibility.Collapsed;
        }

        if (active?.Kind == TabKind.GlobalGraph)
        {
            _ = GlobalGraphView.EnsureInitializedAsync();
            RefreshFolderFilterOptions();
            SyncGraphs();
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
        EditorView.LoadDocument(tab.Content, tab.ViewMode, tab.Id);
        EditorView.UpdateAutocomplete(_viewModel.AllNotes, _viewModel.GetAllTagStrings());
        _ = RefreshImageIndexAsync(EditorView);
        SyncEditorFilePath(EditorView, tab.RelativePath);
        SyncActiveFilePathStatus();
        SyncBookmarkIcons();
    }

    private void OnSecondaryNoteContentLoaded(object? sender, WorkspaceTabViewModel tab)
    {
        SecondaryEditorView.SetVaultPath(_viewModel.CurrentVaultPath);
        SecondaryEditorView.LoadDocument(tab.Content, tab.ViewMode, tab.Id);
        SecondaryEditorView.UpdateAutocomplete(_viewModel.AllNotes, _viewModel.GetAllTagStrings());
        _ = RefreshImageIndexAsync(SecondaryEditorView);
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
            _ = LocalGraphView.EnsureInitializedAsync();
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
            await RefreshImageIndexAsync(targetEditor);
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"儲存貼上圖片失敗：{ex.Message}";
        }
    }

    private async Task PickAndInsertImageAsync(MarkdownEditorView targetEditor)
    {
        var tab = ReferenceEquals(targetEditor, EditorView) ? _viewModel.ActiveTab : _viewModel.SecondaryTab;
        if (!_viewModel.HasOpenVault || tab is not { Kind: TabKind.Note })
        {
            return;
        }

        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".avif", ".svg" })
            {
                picker.FileTypeFilter.Add(extension);
            }

            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();

            // 選檔期間可能已切換分頁，不要插到別篇筆記。
            var current = ReferenceEquals(targetEditor, EditorView) ? _viewModel.ActiveTab : _viewModel.SecondaryTab;
            if (file is null || !ReferenceEquals(current, tab))
            {
                return;
            }

            var bytes = await File.ReadAllBytesAsync(file.Path);
            var relPath = await _viewModel.VaultService.SaveAttachmentAsync(
                bytes,
                Path.GetExtension(file.Path),
                _viewModel.SettingsService.Current.AttachmentsFolder);

            if (tab.ViewMode == EditorViewMode.Reading)
            {
                targetEditor.SetMode(EditorViewMode.LivePreview);
                tab.ViewMode = EditorViewMode.LivePreview;
                if (ReferenceEquals(targetEditor, EditorView))
                {
                    _viewModel.SetActiveTabViewMode(EditorViewMode.LivePreview);
                }
            }

            targetEditor.TryInsertText($"![]({relPath.Replace(" ", "%20", StringComparison.Ordinal)})");
            await RefreshImageIndexAsync(targetEditor);
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"插入圖片失敗：{ex.Message}";
        }
    }

    private async Task RefreshImageIndexAsync(MarkdownEditorView editor)
    {
        try
        {
            editor.UpdateImageIndex(await _viewModel.VaultService.GetImagePathsAsync());
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"讀取圖片清單失敗：{ex.Message}";
        }
    }

    private void SyncOutlineHighlight()
    {
        var index = -1;
        if (_viewModel.ActiveTab is { Kind: TabKind.Note, ViewMode: not EditorViewMode.Reading })
        {
            for (var i = 0; i < _viewModel.OutlineHeadings.Count; i++)
            {
                if (_viewModel.OutlineHeadings[i].LineNumber <= _cursorLine)
                {
                    index = i;
                }
            }
        }

        if (OutlineListView.SelectedIndex != index && index < OutlineListView.Items.Count)
        {
            OutlineListView.SelectedIndex = index;
            if (index >= 0)
            {
                OutlineListView.ScrollIntoView(OutlineListView.SelectedItem);
            }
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
            CleanupWebViews();
            return;
        }

        // Always cancel first: the editors have to be flushed asynchronously
        // before we know whether there are unsaved changes.
        args.Cancel = true;
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            await Task.Yield();
            await _viewModel.FlushPendingEditsAsync();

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
            if (dirtyTabs.Count > 0)
            {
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
                if (result == ContentDialogResult.None)
                {
                    return;
                }

                if (result == ContentDialogResult.Primary)
                {
                    foreach (var tab in dirtyTabs)
                    {
                        await _viewModel.SaveTabAsync(tab);
                    }
                }
            }

            await _viewModel.SettingsService.SaveAsync();

            // Window.Close() does not raise AppWindow.Closing, so clean up here.
            _allowCloseWithoutPrompt = true;
            CleanupWebViews();
            Close();
        }
        catch (Exception ex)
        {
            // Keep the window open so unsaved text is not lost.
            _viewModel.ErrorMessage = $"關閉前儲存失敗：{ex.Message}";
        }
        finally
        {
            _isClosing = false;
        }
    }

    private void CleanupWebViews()
    {
        if (_appWindow is not null)
        {
            _appWindow.Closing -= OnAppWindowClosing;
        }

        EditorView.Cleanup();
        SecondaryEditorView.Cleanup();
        GlobalGraphView.Cleanup();
        LocalGraphView.Cleanup();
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

    private void OnFilesHeaderGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateFilesHeaderTitleVisibility();
    }

    private void UpdateFilesHeaderTitleVisibility()
    {
        const double minSpacing = 8;
        var availableWidth = FilesHeaderGrid.ActualWidth;
        if (availableWidth <= 0)
        {
            return;
        }

        if (FilesHeaderTitle.Visibility == Visibility.Visible && FilesHeaderTitle.DesiredSize.Width > 0)
        {
            _filesHeaderTitleWidth = FilesHeaderTitle.DesiredSize.Width;
        }
        else if (_filesHeaderTitleWidth <= 0)
        {
            FilesHeaderTitle.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (FilesHeaderTitle.DesiredSize.Width > 0)
            {
                _filesHeaderTitleWidth = FilesHeaderTitle.DesiredSize.Width;
            }
        }

        var actionsWidth = FilesHeaderActions.ActualWidth > 0
            ? FilesHeaderActions.ActualWidth
            : FilesHeaderActions.DesiredSize.Width;

        var shouldHide = _filesHeaderTitleWidth > 0
            && availableWidth < _filesHeaderTitleWidth + minSpacing + actionsWidth;
        FilesHeaderTitle.Visibility = shouldHide ? Visibility.Collapsed : Visibility.Visible;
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

}
