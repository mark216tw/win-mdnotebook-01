using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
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
            _viewModel.SettingsService.Current.WindowState.IsLeftPaneOpen = _viewModel.IsLeftPaneOpen || _leftPaneAutoCollapsed;
            _viewModel.SettingsService.Current.WindowState.IsRightPaneOpen = _viewModel.IsRightPaneOpen || _rightPaneAutoCollapsed;
            if (!_isNarrow && _viewModel.IsLeftPaneOpen && LeftPaneColumn.ActualWidth > MinSidePaneWidth)
            {
                _viewModel.SettingsService.Current.WindowState.LeftPaneWidth = LeftPaneColumn.ActualWidth;
            }

            if (!_isNarrow && _viewModel.IsRightPaneOpen && RightPaneColumn.ActualWidth > MinSidePaneWidth)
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
            _viewModel.ReportError("關閉前儲存", ex);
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
        Inspector.LocalGraph.Cleanup();
    }

    private async Task ShowCrashRecoveryNoticeAsync()
    {
        try
        {
            var reports = _recoveryService.GetPending();
            if (reports.Count == 0)
            {
                return;
            }

            var latest = reports[^1];
            var paths = reports.SelectMany(r => r.RelativePaths).ToList();
            var message = paths.Count == 0
                ? "MD筆記上次非預期關閉。當時沒有尚未儲存的筆記。"
                : $"MD筆記上次非預期關閉。已為 {paths.Count} 篇尚未儲存的筆記另存副本，原筆記沒有被覆蓋：\n\n"
                    + string.Join('\n', paths.Take(6).Select(p => $"• {p}"));
            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_RecoveryTitle", "上次非預期關閉"),
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = paths.Count == 0
                    ? ResourceHelper.GetString("MW_OpenLog.Content", "開啟記錄檔")
                    : ResourceHelper.GetString("Dialog_RecoveryOpen", "開啟副本資料夾"),
                CloseButtonText = ResourceHelper.GetString("Action_Close", "關閉"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            var result = await dialog.ShowAsync();
            foreach (var report in reports)
            {
                _recoveryService.MarkReported(report);
            }

            if (result == ContentDialogResult.Primary)
            {
                // 多次當機時開上一層，才看得到全部副本。
                var folder = paths.Count == 0 ? AppPaths.LogDirectory
                    : reports.Count > 1 ? AppPaths.RecoveryDirectory
                    : latest.FolderPath;
                OpenFolder(folder);
            }
        }
        catch (Exception ex)
        {
            _viewModel.ReportError("讀取當機復原資料", ex);
        }
    }
}
