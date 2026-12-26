using System.Text.Json;
using Com.MdNotebook.App.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.System;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class MarkdownEditorView : UserControl
{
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
}
