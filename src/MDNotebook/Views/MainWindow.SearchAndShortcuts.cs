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
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation.Collections;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _liveSearchTimer;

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
            _liveSearchTimer?.Stop();
            await RunSearchFromUiAsync();
        }
    }

    private void OnSearchInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_liveSearchTimer is null)
        {
            _liveSearchTimer = DispatcherQueue.CreateTimer();
            _liveSearchTimer.Interval = TimeSpan.FromMilliseconds(300);
            _liveSearchTimer.IsRepeating = false;
            _liveSearchTimer.Tick += async (_, _) => await RunLiveSearchAsync();
        }

        _liveSearchTimer.Stop();
        _liveSearchTimer.Start();
    }

    private async Task RunLiveSearchAsync()
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var query = SearchInputBox.Text;
        if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(_viewModel.SearchTagFilter))
        {
            _viewModel.ClearSearchResults();
            return;
        }

        // 打到一半的正規表示式不必跳錯誤，等能解析了再搜尋。
        if (SearchRegexToggle.IsChecked == true && !IsValidRegex(query))
        {
            return;
        }

        await RunSearchFromUiAsync(refreshFilters: false);
    }

    private static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new System.Text.RegularExpressions.Regex(pattern);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private async void OnSearchMatchLineClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SearchMatchLine match } button)
        {
            return;
        }

        DependencyObject? current = button;
        while (current is not null and not ListViewItem)
        {
            current = VisualTreeHelper.GetParent(current);
        }

        if (current is ListViewItem container &&
            SearchResultsList.ItemFromContainer(container) is SearchResultItem item)
        {
            await _viewModel.OpenNoteTabAsync(item.RelativePath, match.LineNumber);
        }
    }

    private async void OnExecuteSearchClick(object sender, RoutedEventArgs e) => await RunSearchFromUiAsync();

    private async Task RunSearchFromUiAsync(bool refreshFilters = true)
    {
        if (refreshFilters)
        {
            RefreshFolderFilterOptions();
        }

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
