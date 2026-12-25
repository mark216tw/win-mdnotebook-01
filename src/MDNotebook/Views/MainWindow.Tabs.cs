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
    private async void OnAddTabButtonClick(TabView sender, object args) => await PromptCreateNoteAsync(GetDefaultNewNoteFolder());

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingTabs)
        {
            return;
        }

        if (WorkspaceTabView.SelectedItem is TabViewItem { Tag: WorkspaceTabViewModel tab })
        {
            _viewModel.ActiveTab = tab;
        }
    }

    private async void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.Tag is not WorkspaceTabViewModel tab)
        {
            return;
        }

        await CloseTabAsync(tab);
    }

    private void OnTabItemsChanged(TabView sender, IVectorChangedEventArgs args)
    {
        if (_isSyncingTabs || args.CollectionChange != CollectionChange.ItemInserted)
        {
            return;
        }

        // Sync drag-and-drop reordered tab order back into ViewModel.Tabs
        var reordered = WorkspaceTabView.TabItems
            .OfType<TabViewItem>()
            .Select(i => i.Tag)
            .OfType<WorkspaceTabViewModel>()
            .ToList();

        if (reordered.Count != _viewModel.Tabs.Count)
        {
            return;
        }

        _isSyncingTabs = true;
        try
        {
            for (var i = 0; i < reordered.Count; i++)
            {
                var currentIdx = _viewModel.Tabs.IndexOf(reordered[i]);
                if (currentIdx >= 0 && currentIdx != i)
                {
                    _viewModel.Tabs.Move(currentIdx, i);
                }
            }
        }
        finally
        {
            _isSyncingTabs = false;
        }
    }

    private async void OnTabItemPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (point.Properties.IsMiddleButtonPressed &&
            sender is TabViewItem { Tag: WorkspaceTabViewModel tab } &&
            !tab.IsPinned)
        {
            e.Handled = true;
            await CloseTabAsync(tab);
        }
    }

    private void OnTabItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TabViewItem tvi || tvi.Tag is not WorkspaceTabViewModel tab)
        {
            return;
        }

        var flyout = new MenuFlyout();

        var pinItem = new MenuFlyoutItem
        {
            Text = tab.IsPinned
                ? ResourceHelper.GetString("Action_UnpinTab", "取消釘選")
                : ResourceHelper.GetString("Action_PinTab", "釘選頁籤"),
        };
        pinItem.Click += (_, _) => _viewModel.TogglePinTab(tab);
        flyout.Items.Add(pinItem);

        if (tab.Kind == TabKind.Note && !string.IsNullOrEmpty(tab.RelativePath))
        {
            var splitItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_OpenInSplitView", "在分割視窗開啟") };
            splitItem.Click += async (_, _) => await _viewModel.OpenInSplitViewAsync(tab.RelativePath);
            flyout.Items.Add(splitItem);

            flyout.Items.Add(new MenuFlyoutSeparator());

            var revealTreeItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_RevealInTree", "在檔案樹中定位") };
            revealTreeItem.Click += async (_, _) => await NavigateToFolderInTreeAsync(tab.RelativePath);
            flyout.Items.Add(revealTreeItem);

            var revealExplorerItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_RevealInExplorer", "在檔案總管中顯示") };
            revealExplorerItem.Click += (_, _) => RevealPathInExplorer(tab.RelativePath);
            flyout.Items.Add(revealExplorerItem);

            var copyRelativeItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_CopyRelativePath", "複製相對路徑") };
            copyRelativeItem.Click += (_, _) => CopyNotePath(tab.RelativePath, fullPath: false);
            flyout.Items.Add(copyRelativeItem);

            var copyFullItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_CopyFullPath", "複製完整路徑") };
            copyFullItem.Click += (_, _) => CopyNotePath(tab.RelativePath, fullPath: true);
            flyout.Items.Add(copyFullItem);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        var closeOthersItem = new MenuFlyoutItem { Text = "關閉其他未釘選頁籤" };
        closeOthersItem.Click += async (_, _) =>
        {
            var others = _viewModel.Tabs.Where(t => t != tab && !t.IsPinned).ToList();
            foreach (var other in others)
            {
                await CloseTabAsync(other);
            }
        };
        flyout.Items.Add(closeOthersItem);

        if (!tab.IsPinned)
        {
            var closeItem = new MenuFlyoutItem { Text = "關閉頁籤" };
            closeItem.Click += async (_, _) => await CloseTabAsync(tab);
            flyout.Items.Add(closeItem);
        }

        flyout.ShowAt(tvi, e.GetPosition(tvi));
        e.Handled = true;
    }

    private async Task CloseTabAsync(WorkspaceTabViewModel tab)
    {
        if (tab.IsPinned)
        {
            return;
        }

        await _viewModel.FlushPendingEditsAsync();
        if (tab.Kind == TabKind.Note && tab.IsDirty)
        {
            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_UnsavedTitle", "尚有未儲存的變更"),
                Content = ResourceHelper.Format("Dialog_UnsavedMessage", tab.Title),
                PrimaryButtonText = ResourceHelper.GetString("Dialog_SaveAndClose", "儲存並關閉"),
                SecondaryButtonText = ResourceHelper.GetString("Dialog_DiscardChanges", "不儲存"),
                CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            var res = await dialog.ShowAsync();
            if (res == ContentDialogResult.None)
            {
                return;
            }

            if (res == ContentDialogResult.Primary)
            {
                await _viewModel.SaveTabAsync(tab);
            }
        }

        var idx = _viewModel.Tabs.IndexOf(tab);
        if (idx < 0)
        {
            return;
        }

        var nextActive = _viewModel.ActiveTab == tab
            ? (_viewModel.Tabs.Count > 1
                ? _viewModel.Tabs[idx > 0 ? idx - 1 : 1]
                : null)
            : _viewModel.ActiveTab;

        _viewModel.RememberClosedTab(tab);
        _viewModel.NotifyTabClosed(tab);
        if (_viewModel.ActiveTab == tab)
        {
            _viewModel.ActiveTab = nextActive;
        }

        _viewModel.Tabs.Remove(tab);

        if (_viewModel.SecondaryTab == tab)
        {
            _viewModel.CloseSplitView();
        }
    }

    // --- Search, Tags, Outline, Backlinks, Outgoing Links ---

}
