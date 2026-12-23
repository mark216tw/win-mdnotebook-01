using System.Text.Json;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class GraphViewControl : UserControl
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ILogger<GraphViewControl>? _logger;
    private bool _isReady;
    private bool _isInitializing;
    private Task? _initTask;
    private GraphData? _pendingGraph;
    private string? _pendingCenterId;
    private ThemeColorTokens? _pendingTokens;
    private bool _pendingIsDark;

    public bool DeferInitialization { get; set; } = true;

    public event EventHandler<(string? RelativePath, string Label, bool IsResolved)>? NodeClicked;

    public GraphViewControl()
    {
        _logger = App.Services.GetService<ILogger<GraphViewControl>>();
        InitializeComponent();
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
        if (GraphWebView.CoreWebView2 is not null)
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
            await GraphWebView.EnsureCoreWebView2Async(environment);
            var core = GraphWebView.CoreWebView2;
            if (core is null)
            {
                _isInitializing = false;
                return;
            }

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            var webAssetsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Web");
            core.SetVirtualHostNameToFolderMapping(
                "appassets.mdnotebook",
                webAssetsDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.ProcessFailed += OnProcessFailed;
            GraphWebView.Source = new Uri("https://appassets.mdnotebook/graph.html");
        }
        catch (Exception ex)
        {
            _isInitializing = false;
            _initTask = null;
            _logger?.LogError(ex, "初始化關聯圖譜 WebView2 失敗");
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

        _logger?.LogWarning("已阻擋非預期的圖譜導航：{Uri}", args.Uri);
        args.Cancel = true;
    }

    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        _logger?.LogError("關聯圖譜 WebView2 行程異常：{Kind}（原因：{Reason}）", args.ProcessFailedKind, args.Reason);
        _isReady = false;
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    _isInitializing = false;
                    _initTask = null;
                }
                else
                {
                    sender.Reload();
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "嘗試復原關聯圖譜 WebView2 失敗");
            }
        });
    }

    public void Cleanup()
    {
        Loaded -= OnLoaded;
        var core = GraphWebView.CoreWebView2;
        if (core is not null)
        {
            core.WebMessageReceived -= OnWebMessageReceived;
            core.NavigationStarting -= OnNavigationStarting;
            core.ProcessFailed -= OnProcessFailed;
        }
    }

    public void RenderGraph(GraphData data, string? centerId = null)
    {
        _pendingGraph = data;
        _pendingCenterId = centerId;

        if (_isReady)
        {
            PostMessage(new { type = "renderGraph", graph = data, centerId });
        }
    }

    public void ApplyTheme(ThemeColorTokens tokens, bool isDark)
    {
        _pendingTokens = tokens;
        _pendingIsDark = isDark;

        if (_isReady)
        {
            PostMessage(new { type = "applyTheme", tokens, isDark });
        }
    }

    public void FocusNode(string query)
    {
        if (!string.IsNullOrWhiteSpace(query))
        {
            PostMessage(new { type = "focusNode", query });
        }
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
                case "graphReady":
                    _isReady = true;
                    if (_pendingTokens is not null)
                    {
                        ApplyTheme(_pendingTokens, _pendingIsDark);
                    }

                    if (_pendingGraph is not null)
                    {
                        RenderGraph(_pendingGraph, _pendingCenterId);
                    }

                    break;

                case "graphNodeClicked":
                    var relPath = root.TryGetProperty("relativePath", out var rProp) ? rProp.GetString() : null;
                    var label = root.TryGetProperty("label", out var lProp) ? lProp.GetString() ?? string.Empty : string.Empty;
                    var isResolved = root.TryGetProperty("isResolved", out var resProp) && resProp.GetBoolean();
                    NodeClicked?.Invoke(this, (relPath, label, isResolved));
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "處理關聯圖譜 WebMessage 失敗");
        }
    }

    private void PostMessage(object payload)
    {
        if (GraphWebView.CoreWebView2 is null)
        {
            return;
        }

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        GraphWebView.CoreWebView2.PostWebMessageAsJson(json);
    }
}
