using Microsoft.Web.WebView2.Core;

namespace Com.MdNotebook.App.Helpers;

/// <summary>
/// Provides a single shared <see cref="CoreWebView2Environment"/> across all
/// editor and graph WebView2 instances so subsequent controls initialize faster
/// and share browser resources.
/// </summary>
public static class WebViewEnvironmentProvider
{
    private static readonly Lock SyncLock = new();
    private static Task<CoreWebView2Environment>? _environmentTask;

    public static Task<CoreWebView2Environment> GetSharedAsync()
    {
        lock (SyncLock)
        {
            if (_environmentTask is null || _environmentTask.IsFaulted || _environmentTask.IsCanceled)
            {
                _environmentTask = CoreWebView2Environment.CreateAsync().AsTask();
            }

            return _environmentTask;
        }
    }
}
