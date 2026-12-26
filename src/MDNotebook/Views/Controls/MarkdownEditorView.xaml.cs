using System.Text.Json;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.System;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class MarkdownEditorView : UserControl
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private readonly MarkdownParserService _frontmatterParser;
    private readonly ILogger<MarkdownEditorView>? _logger;
    private readonly List<(TextBox KeyBox, TextBox ValueBox, CheckBox IsListCheck)> _frontmatterRowControls = [];
    private readonly Dictionary<string, TaskCompletionSource<string>> _exportHtmlWaiters = [];
    private readonly Dictionary<string, TaskCompletionSource<bool>> _printReadyWaiters = [];
    private readonly Dictionary<string, TaskCompletionSource<bool>> _flushWaiters = [];
    private bool _isReady;
    private bool _isInitializing;
    private Task? _initTask;
    private bool _frontmatterDirty;
    private string? _pendingContent;
    private string? _pendingDocId;
    private string _currentContent = string.Empty;
    private string? _currentDocId;
    private EditorViewMode _currentMode = EditorViewMode.LivePreview;
    private string? _mappedVaultPath;
    private ThemeColorTokens? _pendingTokens;
    private bool _pendingIsDark;
    private AppSettings? _pendingSettings;
    private IReadOnlyList<NoteSummary>? _pendingAutocompleteNotes;
    private IReadOnlyList<string>? _pendingAutocompleteTags;
    private IReadOnlyList<string>? _pendingImagePaths;

    public bool DeferInitialization { get; set; }

    public event EventHandler<(string? DocId, string Content)>? ContentChanged;

    public event EventHandler<(string Target, string? Anchor)>? WikiLinkClicked;

    public event EventHandler? SaveRequested;

    public event EventHandler<(string Base64, string Extension)>? ImageSaveRequested;

    public event EventHandler? ImageInsertRequested;

    public event EventHandler<EditorViewMode>? ViewModeChanged;

    public event EventHandler? BookmarkToggled;

    public event EventHandler? ExportPdfRequested;

    public event EventHandler? ExportHtmlRequested;

    public event EventHandler? PrintRequested;

    public event EventHandler<EditorCursorStats>? CursorStatsChanged;

    public event EventHandler<string?>? FolderSegmentClicked;

    public event EventHandler? RevealInExplorerRequested;

    public event EventHandler? CopyPathRequested;

    public MarkdownEditorView()
    {
        _frontmatterParser = App.Services.GetRequiredService<MarkdownParserService>();
        _logger = App.Services.GetService<ILogger<MarkdownEditorView>>();
        InitializeComponent();
        UpdateModeButtonVisuals();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!DeferInitialization)
        {
            _ = EnsureInitializedAsync();
        }
    }

    public Task EnsureInitializedAsync()
    {
        if (EditorWebView.CoreWebView2 is not null)
        {
            return Task.CompletedTask;
        }

        if (_isInitializing && _initTask is not null)
        {
            return _initTask;
        }

        _initTask = InitializeCoreAsync();
        return _initTask;
    }

    private async Task InitializeCoreAsync()
    {
        _isInitializing = true;
        try
        {
            var environment = await WebViewEnvironmentProvider.GetSharedAsync();
            await EditorWebView.EnsureCoreWebView2Async(environment);
            var core = EditorWebView.CoreWebView2;
            if (core is null)
            {
                _isInitializing = false;
                EditorLoadingOverlay.Visibility = Visibility.Collapsed;
                return;
            }

            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            var webAssetsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Web");
            core.SetVirtualHostNameToFolderMapping(
                "appassets.mdnotebook",
                webAssetsDir,
                CoreWebView2HostResourceAccessKind.Allow);

            if (!string.IsNullOrEmpty(_mappedVaultPath) && Directory.Exists(_mappedVaultPath))
            {
                core.SetVirtualHostNameToFolderMapping(
                    "vault.mdnotebook",
                    _mappedVaultPath,
                    CoreWebView2HostResourceAccessKind.Allow);
            }

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.ProcessFailed += OnProcessFailed;
            EditorWebView.Source = new Uri("https://appassets.mdnotebook/editor.html");
        }
        catch (Exception ex)
        {
            _isInitializing = false;
            _initTask = null;
            EditorLoadingOverlay.Visibility = Visibility.Collapsed;
            _logger?.LogError(ex, "初始化編輯器 WebView2 失敗");
        }
    }

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) &&
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(uri.Host, "appassets.mdnotebook", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _logger?.LogWarning("已阻擋非預期的編輯器導航：{Uri}", args.Uri);
        args.Cancel = true;
    }

    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        _logger?.LogError("編輯器 WebView2 行程異常：{Kind}（原因：{Reason}）", args.ProcessFailedKind, args.Reason);
        _isReady = false;
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    EditorLoadingOverlay.Visibility = Visibility.Collapsed;
                    _isInitializing = false;
                    _initTask = null;
                }
                else
                {
                    EditorLoadingOverlay.Visibility = Visibility.Visible;
                    sender.Reload();
                }
            }
            catch (Exception ex)
            {
                EditorLoadingOverlay.Visibility = Visibility.Collapsed;
                _logger?.LogError(ex, "嘗試復原編輯器 WebView2 失敗");
            }
        });
    }

    public void Cleanup()
    {
        Loaded -= OnLoaded;
        var core = EditorWebView.CoreWebView2;
        if (core is not null)
        {
            core.WebMessageReceived -= OnWebMessageReceived;
            core.NavigationStarting -= OnNavigationStarting;
            core.ProcessFailed -= OnProcessFailed;
        }
    }

    public void SetVaultPath(string? vaultPath)
    {
        _mappedVaultPath = vaultPath;
        if (EditorWebView.CoreWebView2 is not null &&
            !string.IsNullOrEmpty(vaultPath) &&
            Directory.Exists(vaultPath))
        {
            EditorWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "vault.mdnotebook",
                vaultPath,
                CoreWebView2HostResourceAccessKind.Allow);
        }
    }

    public void LoadDocument(string content, EditorViewMode mode, string? docId = null)
    {
        _ = EnsureInitializedAsync();
        _currentMode = mode;
        _pendingContent = content;
        _pendingDocId = docId;
        _currentContent = content;
        _currentDocId = docId;
        UpdateModeButtonVisuals();
        if (FrontmatterPanel.Visibility == Visibility.Visible)
        {
            RebuildFrontmatterUi(content);
            _frontmatterDirty = false;
        }
        else
        {
            _frontmatterDirty = true;
        }

        if (_isReady)
        {
            PostMessage(new
            {
                type = "loadDocument",
                docId,
                content,
                mode = ModeToString(mode),
            });
        }
    }

    public void CloseDocument(string docId)
    {
        if (_isReady && !string.IsNullOrEmpty(docId))
        {
            PostMessage(new { type = "closeDocument", docId });
        }
    }

    /// <summary>
    /// Makes the web editor deliver any debounced edits. Messages are ordered, so
    /// <see cref="ContentChanged"/> has already been raised when this completes.
    /// </summary>
    public async Task FlushAsync()
    {
        if (!_isReady || EditorWebView.CoreWebView2 is null)
        {
            return;
        }

        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _flushWaiters[requestId] = tcs;
        PostMessage(new { type = "flush", requestId });
        try
        {
            if (await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(1))) != tcs.Task)
            {
                _logger?.LogWarning("等待編輯器送出內容逾時");
            }
        }
        finally
        {
            _flushWaiters.Remove(requestId);
        }
    }

    /// <summary>Mirrors edits made to the same document in the other split pane.</summary>
    public void SyncContent(string docId, string content)
    {
        if (_currentDocId != docId || string.Equals(_currentContent, content, StringComparison.Ordinal))
        {
            return;
        }

        _currentContent = content;
        _pendingContent = content;
        _frontmatterDirty = true;
        if (_isReady)
        {
            PostMessage(new { type = "syncContent", docId, content });
        }
    }

    public void SetBookmarked(bool isBookmarked)
    {
        BookmarkIcon.Glyph = isBookmarked ? "\uE735" : "\uE734";
        var tip = isBookmarked
            ? ResourceHelper.GetString("Action_RemoveBookmark", "移除書籤")
            : ResourceHelper.GetString("Action_AddBookmark", "加入書籤");
        ToolTipService.SetToolTip(BookmarkButton, tip);
        AutomationProperties.SetName(BookmarkButton, tip);
    }

    public void SetFilePath(string? vaultName, string? relativePath, string? fullPath)
    {
        BreadcrumbPanel.Children.Clear();
        if (string.IsNullOrEmpty(relativePath))
        {
            BreadcrumbBar.Visibility = Visibility.Collapsed;
            return;
        }

        BreadcrumbBar.Visibility = Visibility.Visible;
        var segmentStyle = Application.Current.Resources["BreadcrumbSegmentButtonStyle"] as Style;
        var mutedStyle = Application.Current.Resources["MutedCaptionTextStyle"] as Style;
        var bodyStyle = Application.Current.Resources["BodyTextStyle"] as Style;

        if (!string.IsNullOrEmpty(vaultName))
        {
            var rootContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            rootContent.Children.Add(new FontIcon { Glyph = "\uE8B7", FontSize = 11 });
            rootContent.Children.Add(new TextBlock { Text = vaultName, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });

            var rootBtn = new Button
            {
                Content = rootContent,
                Style = segmentStyle,
            };
            ToolTipService.SetToolTip(rootBtn, fullPath is not null ? Path.GetDirectoryName(fullPath) ?? vaultName : vaultName);
            AutomationProperties.SetName(rootBtn, vaultName);
            rootBtn.Click += (_, _) => FolderSegmentClicked?.Invoke(this, null);
            BreadcrumbPanel.Children.Add(rootBtn);
        }

        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var prefix = string.Empty;
        for (var i = 0; i < segments.Length; i++)
        {
            if (BreadcrumbPanel.Children.Count > 0)
            {
                BreadcrumbPanel.Children.Add(new TextBlock
                {
                    Text = "/",
                    Style = mutedStyle,
                    Margin = new Thickness(2, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            var segment = segments[i];
            var isLast = i == segments.Length - 1;
            if (isLast)
            {
                var fileText = new TextBlock
                {
                    Text = segment,
                    Style = bodyStyle,
                    FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 0, 4, 0),
                };
                ToolTipService.SetToolTip(fileText, fullPath ?? relativePath);
                BreadcrumbPanel.Children.Add(fileText);
            }
            else
            {
                prefix = prefix.Length == 0 ? segment : prefix + "/" + segment;
                var folderPath = prefix;
                var folderBtn = new Button
                {
                    Content = segment,
                    Style = segmentStyle,
                };
                ToolTipService.SetToolTip(folderBtn, folderPath);
                AutomationProperties.SetName(folderBtn, folderPath);
                folderBtn.Click += (_, _) => FolderSegmentClicked?.Invoke(this, folderPath);
                BreadcrumbPanel.Children.Add(folderBtn);
            }
        }

        var copyTip = ResourceHelper.GetString("Action_CopyFullPath", "複製完整路徑");
        ToolTipService.SetToolTip(CopyPathButton, fullPath is not null ? $"{copyTip}\n{fullPath}" : copyTip);
        AutomationProperties.SetName(CopyPathButton, copyTip);

        var revealTip = ResourceHelper.GetString("Action_RevealInExplorer", "在檔案總管中顯示");
        ToolTipService.SetToolTip(RevealInExplorerButton, revealTip);
        AutomationProperties.SetName(RevealInExplorerButton, revealTip);
    }

    private async void OnCopyPathClick(object sender, RoutedEventArgs e)
    {
        CopyPathRequested?.Invoke(this, EventArgs.Empty);
        CopyPathIcon.Glyph = "\uE73E";
        await Task.Delay(1500);
        CopyPathIcon.Glyph = "\uE8C8";
    }

    private void OnRevealInExplorerClick(object sender, RoutedEventArgs e) =>
        RevealInExplorerRequested?.Invoke(this, EventArgs.Empty);

    public async Task<string?> GetStandaloneHtmlAsync(string title)
    {
        if (!_isReady || EditorWebView.CoreWebView2 is null)
        {
            return null;
        }

        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _exportHtmlWaiters[requestId] = tcs;

        PostMessage(new { type = "prepareExportHtml", requestId, title });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var reg = cts.Token.Register(() => tcs.TrySetCanceled());
        try
        {
            return await tcs.Task;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
        finally
        {
            _exportHtmlWaiters.Remove(requestId);
        }
    }

    public async Task<bool> ExportToPdfAsync(string outputPdfPath)
    {
        if (!_isReady || EditorWebView.CoreWebView2 is null)
        {
            return false;
        }

        await PrepareForPrintAsync();
        var printSettings = EditorWebView.CoreWebView2.Environment.CreatePrintSettings();
        printSettings.ShouldPrintBackgrounds = true;
        return await EditorWebView.CoreWebView2.PrintToPdfAsync(outputPdfPath, printSettings);
    }

    public async Task PrintAsync()
    {
        if (!_isReady || EditorWebView.CoreWebView2 is null)
        {
            return;
        }

        await PrepareForPrintAsync();
        EditorWebView.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
    }

    private async Task PrepareForPrintAsync()
    {
        var requestId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _printReadyWaiters[requestId] = tcs;

        PostMessage(new { type = "preparePrint", requestId });

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var reg = cts.Token.Register(() => tcs.TrySetResult(false));
        try
        {
            await tcs.Task;
        }
        finally
        {
            _printReadyWaiters.Remove(requestId);
        }
    }

    public void SetMode(EditorViewMode mode)
    {
        _currentMode = mode;
        UpdateModeButtonVisuals();
        if (_isReady)
        {
            PostMessage(new { type = "setMode", mode = ModeToString(mode) });
        }
    }

    public void ApplyTheme(ThemeColorTokens tokens, bool isDark, AppSettings settings)
    {
        _pendingTokens = tokens;
        _pendingIsDark = isDark;
        _pendingSettings = settings;

        if (_isReady)
        {
            PostMessage(new
            {
                type = "applyTheme",
                tokens,
                isDark,
                fontFamily = settings.EditorFontFamily,
                fontSize = settings.EditorFontSize,
                lineHeight = settings.EditorLineHeight,
                readableLineLength = settings.ReadableLineLength,
            });
        }
    }

    public void UpdateAutocomplete(IEnumerable<NoteSummary> notes, IEnumerable<string> tags)
    {
        var noteList = notes as IReadOnlyList<NoteSummary> ?? notes.ToList();
        var tagList = tags as IReadOnlyList<string> ?? tags.ToList();
        _pendingAutocompleteNotes = noteList;
        _pendingAutocompleteTags = tagList;

        if (!_isReady)
        {
            return;
        }

        PostMessage(new
        {
            type = "updateAutocomplete",
            notes = noteList.Select(n => new { name = n.NoteName, path = n.RelativePath, aliases = n.Aliases }),
            tags = tagList,
        });
    }

    /// <summary>知識庫內的圖片清單，供 <c>![[圖片]]</c> 依檔名尋找。</summary>
    public void UpdateImageIndex(IReadOnlyList<string> paths)
    {
        _pendingImagePaths = paths;
        if (_isReady)
        {
            PostMessage(new { type = "updateImages", paths });
        }
    }

    public void ScrollToLine(int lineNumber)
    {
        if (_isReady)
        {
            PostMessage(new { type = "scrollToLine", line = lineNumber });
        }
    }

    public bool TryInsertText(string text, int? cursorOffset = null)
    {
        if (!_isReady)
        {
            return false;
        }

        PostMessage(new { type = "insertText", text, cursorOffset });
        FocusEditor();
        return true;
    }

    public bool TryReplaceDocument(string text, int? cursorOffset = null)
    {
        if (!_isReady)
        {
            return false;
        }

        PostMessage(new { type = "replaceContent", text, cursorOffset });
        FocusEditor();
        return true;
    }

    private void FocusEditor()
    {
        DispatcherQueue.TryEnqueue(() => EditorWebView.Focus(FocusState.Programmatic));
    }

    private static string ModeToString(EditorViewMode mode) =>
        mode switch
        {
            EditorViewMode.Reading => "reading",
            EditorViewMode.Source => "source",
            _ => "live",
        };
}
