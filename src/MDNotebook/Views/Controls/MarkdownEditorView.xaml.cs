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

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            using var doc = JsonDocument.Parse(args.WebMessageAsJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp))
            {
                return;
            }

            switch (typeProp.GetString())
            {
                case "editorReady":
                    _isReady = true;
                    if (_pendingTokens is not null && _pendingSettings is not null)
                    {
                        ApplyTheme(_pendingTokens, _pendingIsDark, _pendingSettings);
                    }

                    if (_pendingAutocompleteNotes is not null && _pendingAutocompleteTags is not null)
                    {
                        UpdateAutocomplete(_pendingAutocompleteNotes, _pendingAutocompleteTags);
                    }

                    if (_pendingImagePaths is not null)
                    {
                        UpdateImageIndex(_pendingImagePaths);
                    }

                    if (_pendingContent is not null)
                    {
                        LoadDocument(_pendingContent, _currentMode, _pendingDocId);
                    }

                    EditorLoadingOverlay.Visibility = Visibility.Collapsed;
                    break;

                case "contentChanged":
                    if (root.TryGetProperty("content", out var contentProp))
                    {
                        var content = contentProp.GetString() ?? string.Empty;
                        var docId = root.TryGetProperty("docId", out var docProp) ? docProp.GetString() : null;

                        // A flush for the outgoing document can arrive after the next
                        // one was loaded; it must not overwrite the current content.
                        if (docId == _currentDocId)
                        {
                            _currentContent = content;
                            _pendingContent = content;
                            _frontmatterDirty = true;
                        }

                        ContentChanged?.Invoke(this, (docId, content));
                    }

                    break;

                case "cursorStats":
                    {
                        var line = root.TryGetProperty("line", out var lineProp) && lineProp.TryGetInt32(out var l) ? l : 1;
                        var column = root.TryGetProperty("column", out var colProp) && colProp.TryGetInt32(out var c) ? c : 1;
                        var selected = root.TryGetProperty("selectedCharacters", out var selProp) && selProp.TryGetInt32(out var s) ? s : 0;
                        CursorStatsChanged?.Invoke(this, new EditorCursorStats(line, column, selected));
                        break;
                    }

                case "openWikiLink":
                    var target = root.TryGetProperty("target", out var tProp) ? tProp.GetString() ?? string.Empty : string.Empty;
                    var anchor = root.TryGetProperty("anchor", out var aProp) ? aProp.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        WikiLinkClicked?.Invoke(this, (target, anchor));
                    }

                    break;

                case "openExternalLink":
                    {
                        var url = root.TryGetProperty("url", out var urlProp) ? urlProp.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(url) &&
                            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                        {
                            _ = Launcher.LaunchUriAsync(uri);
                        }

                        break;
                    }

                case "saveRequested":
                    SaveRequested?.Invoke(this, EventArgs.Empty);
                    break;

                case "requestImageSave":
                    var base64 = root.TryGetProperty("base64", out var bProp) ? bProp.GetString() ?? string.Empty : string.Empty;
                    var ext = root.TryGetProperty("extension", out var eProp) ? eProp.GetString() ?? "png" : "png";
                    if (!string.IsNullOrEmpty(base64))
                    {
                        ImageSaveRequested?.Invoke(this, (base64, ext));
                    }

                    break;

                case "exportHtmlReady":
                    {
                        var reqId = root.TryGetProperty("requestId", out var idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
                        var html = root.TryGetProperty("html", out var htmlProp) ? htmlProp.GetString() ?? string.Empty : string.Empty;
                        if (_exportHtmlWaiters.TryGetValue(reqId, out var tcs))
                        {
                            tcs.TrySetResult(html);
                        }

                        break;
                    }

                case "flushed":
                    {
                        var reqId = root.TryGetProperty("requestId", out var idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
                        if (_flushWaiters.TryGetValue(reqId, out var tcs))
                        {
                            tcs.TrySetResult(true);
                        }

                        break;
                    }

                case "printReady":
                    {
                        var reqId = root.TryGetProperty("requestId", out var idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
                        if (_printReadyWaiters.TryGetValue(reqId, out var tcs))
                        {
                            tcs.TrySetResult(true);
                        }

                        break;
                    }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "處理編輯器 WebMessage 失敗");
        }
    }

    private void PostMessage(object payload)
    {
        if (EditorWebView.CoreWebView2 is null)
        {
            return;
        }

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        EditorWebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private void SendFormatAction(string action)
    {
        if (!_isReady)
        {
            return;
        }

        if (_currentMode == EditorViewMode.Reading)
        {
            SetMode(EditorViewMode.LivePreview);
            ViewModeChanged?.Invoke(this, EditorViewMode.LivePreview);
        }

        PostMessage(new { type = "formatAction", action });
        FocusEditor();
    }

    private void FocusEditor()
    {
        DispatcherQueue.TryEnqueue(() => EditorWebView.Focus(FocusState.Programmatic));
    }

    private void UpdateModeButtonVisuals()
    {
        var activeStyle = Application.Current.Resources["ActiveModeSegmentButtonStyle"] as Style;
        var normalStyle = Application.Current.Resources["ModeSegmentButtonStyle"] as Style;

        ModeLiveButton.Style = _currentMode == EditorViewMode.LivePreview ? activeStyle : normalStyle;
        ModeSourceButton.Style = _currentMode == EditorViewMode.Source ? activeStyle : normalStyle;
        ModeReadingButton.Style = _currentMode == EditorViewMode.Reading ? activeStyle : normalStyle;

        FormatToolbarPanel.Visibility = _currentMode == EditorViewMode.Reading
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void SelectViewMode(EditorViewMode mode)
    {
        if (_currentMode == mode)
        {
            return;
        }

        SetMode(mode);
        ViewModeChanged?.Invoke(this, mode);
    }

    private static string ModeToString(EditorViewMode mode) =>
        mode switch
        {
            EditorViewMode.Reading => "reading",
            EditorViewMode.Source => "source",
            _ => "live",
        };

    private void OnFormatUndoClick(object sender, RoutedEventArgs e) => SendFormatAction("undo");
    private void OnFormatRedoClick(object sender, RoutedEventArgs e) => SendFormatAction("redo");
    private void OnFormatH1Click(object sender, RoutedEventArgs e) => SendFormatAction("h1");
    private void OnFormatH2Click(object sender, RoutedEventArgs e) => SendFormatAction("h2");
    private void OnFormatH3Click(object sender, RoutedEventArgs e) => SendFormatAction("h3");
    private void OnFormatH4Click(object sender, RoutedEventArgs e) => SendFormatAction("h4");
    private void OnFormatH5Click(object sender, RoutedEventArgs e) => SendFormatAction("h5");
    private void OnFormatH6Click(object sender, RoutedEventArgs e) => SendFormatAction("h6");
    private void OnFormatBoldClick(object sender, RoutedEventArgs e) => SendFormatAction("bold");
    private void OnFormatItalicClick(object sender, RoutedEventArgs e) => SendFormatAction("italic");
    private void OnFormatStrikethroughClick(object sender, RoutedEventArgs e) => SendFormatAction("strikethrough");
    private void OnFormatHighlightClick(object sender, RoutedEventArgs e) => SendFormatAction("highlight");
    private void OnFormatCodeClick(object sender, RoutedEventArgs e) => SendFormatAction("code");
    private void OnFormatBulletListClick(object sender, RoutedEventArgs e) => SendFormatAction("bulletList");
    private void OnFormatOrderedListClick(object sender, RoutedEventArgs e) => SendFormatAction("orderedList");
    private void OnFormatTaskClick(object sender, RoutedEventArgs e) => SendFormatAction("task");
    private void OnFormatQuoteClick(object sender, RoutedEventArgs e) => SendFormatAction("quote");
    private void OnFormatWikiLinkClick(object sender, RoutedEventArgs e) => SendFormatAction("wikilink");
    private void OnFormatLinkClick(object sender, RoutedEventArgs e) => SendFormatAction("link");
    private void OnFormatImageClick(object sender, RoutedEventArgs e) => ImageInsertRequested?.Invoke(this, EventArgs.Empty);
    private void OnFormatCodeBlockClick(object sender, RoutedEventArgs e) => SendFormatAction("codeBlock");
    private void OnFormatTableClick(object sender, RoutedEventArgs e) => SendFormatAction("table");
    private void OnFormatHrClick(object sender, RoutedEventArgs e) => SendFormatAction("hr");
    private void OnFormatMathInlineClick(object sender, RoutedEventArgs e) => SendFormatAction("mathInline");
    private void OnFormatMathBlockClick(object sender, RoutedEventArgs e) => SendFormatAction("mathBlock");
    private void OnFormatMermaidClick(object sender, RoutedEventArgs e) => SendFormatAction("mermaid");
    private void OnFormatCalloutClick(object sender, RoutedEventArgs e) => SendFormatAction("callout");
    private void OnFormatFindClick(object sender, RoutedEventArgs e) => SendFormatAction("find");

    private void OnSelectLiveModeClick(object sender, RoutedEventArgs e) => SelectViewMode(EditorViewMode.LivePreview);
    private void OnSelectSourceModeClick(object sender, RoutedEventArgs e) => SelectViewMode(EditorViewMode.Source);
    private void OnSelectReadingModeClick(object sender, RoutedEventArgs e) => SelectViewMode(EditorViewMode.Reading);

    private void OnBookmarkToggleClick(object sender, RoutedEventArgs e) => BookmarkToggled?.Invoke(this, EventArgs.Empty);
    private void OnExportPdfClick(object sender, RoutedEventArgs e) => ExportPdfRequested?.Invoke(this, EventArgs.Empty);
    private void OnExportHtmlClick(object sender, RoutedEventArgs e) => ExportHtmlRequested?.Invoke(this, EventArgs.Empty);
    private void OnPrintClick(object sender, RoutedEventArgs e) => PrintRequested?.Invoke(this, EventArgs.Empty);

    private void OnTogglePropertiesClick(object sender, RoutedEventArgs e)
    {
        var show = FrontmatterPanel.Visibility != Visibility.Visible;
        if (show && (_frontmatterDirty || _frontmatterRowControls.Count == 0))
        {
            RebuildFrontmatterUi(_currentContent);
            _frontmatterDirty = false;
        }

        FrontmatterPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAddFrontmatterPropertyClick(object sender, RoutedEventArgs e)
    {
        AddFrontmatterRow(new FrontmatterProperty(string.Empty, string.Empty, IsList: false));
        FrontmatterEmptyText.Visibility = Visibility.Collapsed;
        UpdateFrontmatterCountText();
    }

    private async void OnApplyFrontmatterClick(object sender, RoutedEventArgs e)
    {
        var props = new List<FrontmatterProperty>();
        foreach (var (keyBox, valueBox, isListCheck) in _frontmatterRowControls)
        {
            var key = keyBox.Text.Trim();
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            props.Add(new FrontmatterProperty(key, valueBox.Text.Trim(), isListCheck.IsChecked == true));
        }

        await FlushAsync();
        var updated = _frontmatterParser.UpdateFrontmatter(_currentContent, props);
        _currentContent = updated;
        LoadDocument(updated, _currentMode, _currentDocId);
        ContentChanged?.Invoke(this, (_currentDocId, updated));
    }

    private void RebuildFrontmatterUi(string content)
    {
        FrontmatterRowsPanel.Children.Clear();
        _frontmatterRowControls.Clear();

        var props = _frontmatterParser.ExtractFrontmatterProperties(content);
        foreach (var prop in props)
        {
            AddFrontmatterRow(prop);
        }

        FrontmatterEmptyText.Visibility = props.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateFrontmatterCountText();
    }

    private void AddFrontmatterRow(FrontmatterProperty prop)
    {
        var rowGrid = new Grid { ColumnSpacing = 6 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var keyPlaceholder = ResourceHelper.GetString("Frontmatter_KeyPlaceholder", "屬性名稱");
        var keyBox = new TextBox
        {
            Text = prop.Key,
            PlaceholderText = keyPlaceholder,
            FontSize = 12,
        };
        AutomationProperties.SetName(keyBox, keyPlaceholder);
        Grid.SetColumn(keyBox, 0);

        var valueBox = new TextBox
        {
            Text = prop.Value,
            PlaceholderText = prop.IsList
                ? ResourceHelper.GetString("Frontmatter_ListValuePlaceholder", "以逗號分隔多筆值…")
                : ResourceHelper.GetString("Frontmatter_ValuePlaceholder", "屬性值…"),
            FontSize = 12,
        };
        AutomationProperties.SetName(valueBox, ResourceHelper.GetString("Frontmatter_ValuePlaceholder", "屬性值…"));
        Grid.SetColumn(valueBox, 1);

        var isListCheck = new CheckBox
        {
            Content = ResourceHelper.GetString("Frontmatter_IsList", "清單"),
            IsChecked = prop.IsList,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
        };
        AutomationProperties.SetName(isListCheck, ResourceHelper.GetString("Frontmatter_IsListName", "清單類型"));
        Grid.SetColumn(isListCheck, 2);

        var removeBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 11 },
            Padding = new Thickness(6, 4, 6, 4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(removeBtn, ResourceHelper.GetString("Frontmatter_RemoveName", "移除屬性"));
        ToolTipService.SetToolTip(removeBtn, ResourceHelper.GetString("Frontmatter_RemoveTip", "移除此屬性"));
        Grid.SetColumn(removeBtn, 3);

        var entry = (keyBox, valueBox, isListCheck);
        _frontmatterRowControls.Add(entry);

        removeBtn.Click += (_, _) =>
        {
            _frontmatterRowControls.Remove(entry);
            FrontmatterRowsPanel.Children.Remove(rowGrid);
            FrontmatterEmptyText.Visibility = _frontmatterRowControls.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateFrontmatterCountText();
        };

        rowGrid.Children.Add(keyBox);
        rowGrid.Children.Add(valueBox);
        rowGrid.Children.Add(isListCheck);
        rowGrid.Children.Add(removeBtn);
        FrontmatterRowsPanel.Children.Add(rowGrid);
    }

    private void UpdateFrontmatterCountText()
    {
        FrontmatterCountText.Text = _frontmatterRowControls.Count > 0
            ? $"({_frontmatterRowControls.Count})"
            : string.Empty;
    }
}
