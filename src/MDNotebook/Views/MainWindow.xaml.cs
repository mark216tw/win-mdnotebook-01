using System.ComponentModel;
using System.Diagnostics;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.App.Views.Controls;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly WindowStateService _windowStateService;
    private readonly ThemeService _themeService;
    private readonly CrashRecoveryService _recoveryService;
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
    private List<PaletteItemViewModel> _paletteItems = [];
    private const double MinSidePaneWidth = 180;
    private bool _isNarrow;
    private bool _leftPaneAutoCollapsed;
    private bool _rightPaneAutoCollapsed;
    private const double MaxSidePaneWidth = 560;
    private static string AllFoldersLabel => ResourceHelper.GetString("Filter_AllFolders", "（所有資料夾）");
    private static string AllTagsLabel => ResourceHelper.GetString("Filter_AllTags", "（所有標籤）");

    public MainWindow(
        MainViewModel viewModel,
        WindowStateService windowStateService,
        ThemeService themeService,
        CrashRecoveryService recoveryService)
    {
        _viewModel = viewModel;
        _windowStateService = windowStateService;
        _themeService = themeService;
        _recoveryService = recoveryService;

        InitializeComponent();
        Title = ResourceHelper.GetString("AppDisplayName", "MD筆記");

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _appWindow = _windowStateService.GetAppWindow(this);
        _appWindow.Closing += OnAppWindowClosing;
        _windowStateService.RestoreWindowState(this);
        _themeService.AttachRoot(RootGrid, _appWindow);

        FileExplorer.Initialize(_viewModel);
        SearchPanel.Initialize(_viewModel);
        Inspector.Initialize(_viewModel);
        Inspector.LocalGraphRequested += (_, _) => SyncGraphs();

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

        if (_appWindow is not null)
        {
            WindowMinSizeService.Attach(RootGrid, _appWindow);
        }

        // 主題與閱讀行寬要在第一篇文件顯示前送進編輯器，否則顯示後會重新排版。
        SyncThemeToWebViews();

        await _viewModel.InitializeAsync();

        SyncPaneVisibility();
        SyncVaultVisibility();
        SyncEmptyStates();

        // 等側欄狀態還原後才開始依寬度收合，否則會被還原值蓋掉。
        RootGrid.SizeChanged += (_, _) => UpdatePaneNarrowState();
        UpdatePaneNarrowState();

        await ShowCrashRecoveryNoticeAsync();
    }

    private void BindCollectionsAndEvents()
    {
        TagsTreeView.ItemsSource = _viewModel.TagTree;
        RecentVaultsList.ItemsSource = _viewModel.RecentVaults;
        BookmarksListView.ItemsSource = _viewModel.Bookmarks;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Tabs.CollectionChanged += OnTabsCollectionChanged;
        _viewModel.Bookmarks.CollectionChanged += (_, _) =>
        {
            SyncEmptyStates();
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
            Inspector.SetCursorLine(stats.Line);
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
        Inspector.LocalGraph.NodeClicked += async (_, node) => await HandleGraphNodeClickAsync(node.RelativePath, node.Label);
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
                    FileExplorer.SyncSelectionToActiveTab();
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

            case nameof(MainViewModel.ErrorMessage):
                ErrorInfoBar.Message = _viewModel.ErrorMessage ?? string.Empty;
                ErrorInfoBar.IsOpen = !string.IsNullOrWhiteSpace(_viewModel.ErrorMessage);
                break;

            case nameof(MainViewModel.IsLeftPaneOpen):
            case nameof(MainViewModel.IsRightPaneOpen):
                KeepSingleSidePane(e.PropertyName);
                SyncPaneVisibility();
                break;

            case nameof(MainViewModel.ActiveLeftPanel):
                SyncPaneVisibility();
                break;

            case nameof(MainViewModel.ActiveRightPanel):
                SyncPaneVisibility();
                Inspector.RefreshPanelAsync();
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
                Inspector.SyncOutlineHighlight();
                break;
        }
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
            await FileExplorer.RevealAsync(relativePath);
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
        Inspector.LocalGraph.ApplyTheme(tokens, isDark);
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
            Inspector.LocalGraph.RenderGraph(_viewModel.LocalGraphData, center);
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

    private void SyncEmptyStates()
    {
        Inspector.SyncEmptyStates();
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
            _viewModel.ReportError("儲存貼上圖片", ex);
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
            _viewModel.ReportError("插入圖片", ex);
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
            _viewModel.ReportError("讀取圖片清單", ex);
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

    // --- Event Handlers: Navigation & Panes ---

    private async void OnNavigateBackClick(object sender, RoutedEventArgs e) => await _viewModel.NavigateBackAsync();
    private async void OnNavigateForwardClick(object sender, RoutedEventArgs e) => await _viewModel.NavigateForwardAsync();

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
    private async void OnDailyNoteClick(object sender, RoutedEventArgs e) => await _viewModel.OpenDailyNoteAsync();
    private void OnGlobalGraphClick(object sender, RoutedEventArgs e) => _viewModel.OpenOrFocusGlobalGraphTab();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenOrFocusSettingsTab();
    private void OnErrorInfoBarClosed(InfoBar sender, InfoBarClosedEventArgs args) => _viewModel.ErrorMessage = null;
    private void OnOpenLogClick(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.LogDirectory);

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _viewModel.ReportError("開啟資料夾", ex);
        }
    }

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

    private async void OnNewNoteClick(object sender, RoutedEventArgs e) => await FileExplorer.CreateNoteAsync();
}
