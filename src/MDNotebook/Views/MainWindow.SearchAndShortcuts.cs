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

    private async void OnTagTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is TagNode node)
        {
            SearchPanel.RefreshFolderOptions();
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
        SearchPanel.FocusInput();
    }

    private async void OnSaveShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await _viewModel.SaveActiveNoteAsync();
    }

    private async void OnNewNoteShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await FileExplorer.CreateNoteAsync();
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
        await FileExplorer.RenameActiveNoteAsync();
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
