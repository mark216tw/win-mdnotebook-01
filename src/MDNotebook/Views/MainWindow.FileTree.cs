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
    private void OnFileFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        _viewModel.FileFilterText = FileFilterBox.Text;
        _viewModel.ApplyFileFilter();
    }

    private void OnToggleFileTreeMultiSelectClick(object sender, RoutedEventArgs e)
    {
        _isFileTreeMultiSelect = !_isFileTreeMultiSelect;
        if (_isFileTreeMultiSelect)
        {
            _treeRevealVersion++;
            VaultTreeView.SelectedItem = null;
            VaultTreeView.SelectionMode = TreeViewSelectionMode.Multiple;
            VaultTreeView.SelectedItems.Clear();
        }
        else
        {
            VaultTreeView.SelectedItems.Clear();
            VaultTreeView.SelectionMode = TreeViewSelectionMode.Single;
            SyncVaultTreeSelectionToActiveTab();
        }

        SyncPanelButtonHighlights();
    }

    private void SyncVaultTreeSelectionToActiveTab()
    {
        if (_isFileTreeMultiSelect)
        {
            return;
        }

        if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
        {
            _ = RevealActiveNoteInTreeAsync(active.RelativePath);
        }
        else
        {
            ClearVaultTreeSelection();
        }
    }

    private void ClearVaultTreeSelection()
    {
        _treeRevealVersion++;
        if (!_isFileTreeMultiSelect)
        {
            VaultTreeView.SelectedItem = null;
        }
    }

    private async Task RevealActiveNoteInTreeAsync(string relativePath)
    {
        var version = ++_treeRevealVersion;
        var nodeVm = _viewModel.FindTreeNode(relativePath);
        if (nodeVm is null)
        {
            if (!_isFileTreeMultiSelect)
            {
                VaultTreeView.SelectedItem = null;
            }

            return;
        }

        var anyExpanded = false;
        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var prefix = string.Empty;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            prefix = prefix.Length == 0 ? segments[i] : prefix + "/" + segments[i];
            var folder = _viewModel.FindTreeNode(prefix);
            if (folder is not null)
            {
                var folderContainer = VaultTreeView.ContainerFromItem(folder) as TreeViewItem;
                var isContainerCollapsed = folderContainer is not null && !folderContainer.IsExpanded;
                if (!folder.IsExpanded || isContainerCollapsed)
                {
                    folder.IsExpanded = true;
                    if (folderContainer is not null)
                    {
                        folderContainer.IsExpanded = true;
                    }

                    anyExpanded = true;
                }
            }
        }

        if (anyExpanded)
        {
            await Task.Delay(50);
            if (version != _treeRevealVersion)
            {
                return;
            }
        }

        if (!_isFileTreeMultiSelect)
        {
            VaultTreeView.SelectedItem = nodeVm;
        }

        if (VaultTreeView.ContainerFromItem(nodeVm) is FrameworkElement container)
        {
            container.StartBringIntoView();
        }
    }

    private async void OnSortNameAscClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.NameAsc);
    private async void OnSortNameDescClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.NameDesc);
    private async void OnSortModifiedDescClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.ModifiedDesc);
    private async void OnSortModifiedAscClick(object sender, RoutedEventArgs e) => await _viewModel.SetSortOrderAsync(FileSortOrder.ModifiedAsc);

    private async void OnVaultTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (_isFileTreeMultiSelect)
        {
            return;
        }

        if (args.InvokedItem is FileTreeNodeViewModel node)
        {
            if (node.IsFolder)
            {
                VaultTreeView.SelectedItem = node;
            }
            else
            {
                await _viewModel.OpenNoteTabAsync(node.RelativePath);
            }
        }
    }

    private void OnTreeItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TreeViewItem tvi || tvi.DataContext is not FileTreeNodeViewModel node)
        {
            return;
        }

        var selectedNodes = _isFileTreeMultiSelect
            ? VaultTreeView.SelectedItems.OfType<FileTreeNodeViewModel>().ToList()
            : [node];
        if (!selectedNodes.Contains(node))
        {
            selectedNodes = [node];
        }

        if (selectedNodes.Count > 1)
        {
            var multiFlyout = new MenuFlyout();
            var moveSelected = new MenuFlyoutItem
            {
                Text = $"移動選取的 {selectedNodes.Count} 個項目…",
            };
            moveSelected.Click += async (_, _) => await PromptMoveItemsAsync(selectedNodes);
            multiFlyout.Items.Add(moveSelected);

            var deleteSelected = new MenuFlyoutItem
            {
                Text = ResourceHelper.Format("Menu_DeleteSelectedFormat", selectedNodes.Count),
            };
            deleteSelected.Click += async (_, _) => await PromptDeleteItemsAsync(selectedNodes);
            multiFlyout.Items.Add(new MenuFlyoutSeparator());
            multiFlyout.Items.Add(deleteSelected);
            multiFlyout.ShowAt(tvi, e.GetPosition(tvi));
            e.Handled = true;
            return;
        }

        var flyout = new MenuFlyout();

        if (node.IsFolder)
        {
            var newInFolder = new MenuFlyoutItem { Text = "在此資料夾新增筆記" };
            newInFolder.Click += async (_, _) => await PromptCreateNoteAsync(node.RelativePath);
            flyout.Items.Add(newInFolder);

            var newSubfolder = new MenuFlyoutItem { Text = "新增子資料夾" };
            newSubfolder.Click += async (_, _) => await PromptCreateFolderAsync(node.RelativePath);
            flyout.Items.Add(newSubfolder);
            flyout.Items.Add(new MenuFlyoutSeparator());
        }
        else
        {
            var splitItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_OpenInSplitView", "在分割視窗開啟") };
            splitItem.Click += async (_, _) => await _viewModel.OpenInSplitViewAsync(node.RelativePath);
            flyout.Items.Add(splitItem);

            var isBookmarked = _viewModel.IsBookmarked(node.RelativePath);
            var bookmarkItem = new MenuFlyoutItem
            {
                Text = isBookmarked
                    ? ResourceHelper.GetString("Action_RemoveBookmark", "移除書籤")
                    : ResourceHelper.GetString("Action_AddBookmark", "加入書籤"),
            };
            bookmarkItem.Click += async (_, _) => await _viewModel.ToggleBookmarkAsync(node.RelativePath);
            flyout.Items.Add(bookmarkItem);

            var duplicateItem = new MenuFlyoutItem { Text = "複製筆記" };
            duplicateItem.Click += async (_, _) => await DuplicateNoteFromTreeAsync(node.RelativePath);
            flyout.Items.Add(duplicateItem);

            var copyLinkItem = new MenuFlyoutItem { Text = "複製 [[連結]]" };
            copyLinkItem.Click += (_, _) => CopyWikiLink(node.RelativePath);
            flyout.Items.Add(copyLinkItem);

            flyout.Items.Add(new MenuFlyoutSeparator());
        }

        var moveItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_MoveToFolder", "移動至資料夾…") };
        moveItem.Click += async (_, _) => await PromptMoveItemAsync(node);
        flyout.Items.Add(moveItem);

        var renameItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_Rename", "重新命名") };
        renameItem.Click += async (_, _) => await PromptRenameItemAsync(node);
        flyout.Items.Add(renameItem);

        var revealItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_RevealInExplorer", "在檔案總管中顯示") };
        revealItem.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{node.FullPath}\"") { UseShellExecute = true });
        };
        flyout.Items.Add(revealItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem { Text = ResourceHelper.GetString("Action_Delete", "刪除") };
        deleteItem.Click += async (_, _) => await PromptDeleteItemAsync(node);
        flyout.Items.Add(deleteItem);

        flyout.ShowAt(tvi, e.GetPosition(tvi));
        e.Handled = true;
    }

    private async Task DuplicateNoteFromTreeAsync(string relativePath)
    {
        try
        {
            await _viewModel.DuplicateNoteAsync(relativePath);
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"複製筆記失敗：{ex.Message}";
        }
    }

    private void CopyWikiLink(string relativePath)
    {
        var data = new DataPackage();
        data.SetText(_viewModel.VaultService.GetWikiLinkTo(relativePath));
        Clipboard.SetContent(data);
    }

    // 項目上的右鍵已標記 Handled，這裡只處理檔案樹的空白處。
    private void OnVaultTreeRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var flyout = new MenuFlyout();
        var newNote = new MenuFlyoutItem { Text = "在根目錄新增筆記" };
        newNote.Click += async (_, _) => await PromptCreateNoteAsync(null);
        flyout.Items.Add(newNote);
        var newFolder = new MenuFlyoutItem { Text = "在根目錄新增資料夾" };
        newFolder.Click += async (_, _) => await PromptCreateFolderAsync(null);
        flyout.Items.Add(newFolder);
        flyout.ShowAt(VaultTreeView, e.GetPosition(VaultTreeView));
        e.Handled = true;
    }

    private void OnVaultTreeDragItemsStarting(TreeView sender, TreeViewDragItemsStartingEventArgs args)
    {
        if (args.Items.Count == 0)
        {
            args.Cancel = true;
            return;
        }

        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private async void OnVaultTreeDragItemsCompleted(TreeView sender, TreeViewDragItemsCompletedEventArgs args)
    {
        if (args.DropResult == DataPackageOperation.None)
        {
            return;
        }

        var draggedNodes = args.Items
            .Select(ExtractFileTreeNode)
            .Where(static n => n is not null)
            .Cast<FileTreeNodeViewModel>()
            .ToList();

        if (draggedNodes.Count == 0)
        {
            return;
        }

        var parentNode = ExtractFileTreeNode(args.NewParentItem);
        string? targetFolder = parentNode switch
        {
            null => null,
            { IsFolder: true } => parentNode.RelativePath,
            _ => NormalizeFolderPath(Path.GetDirectoryName(parentNode.RelativePath)),
        };

        var toMove = draggedNodes
            .Where(n => !string.Equals(
                NormalizeFolderPath(Path.GetDirectoryName(n.RelativePath)),
                targetFolder,
                StringComparison.OrdinalIgnoreCase))
            .Select(n => n.RelativePath)
            .ToList();

        if (toMove.Count == 0)
        {
            await _viewModel.RefreshVaultAsync();
            return;
        }

        try
        {
            if (toMove.Count == 1)
            {
                await _viewModel.MoveItemAsync(toMove[0], targetFolder);
            }
            else
            {
                await _viewModel.MoveItemsAsync(toMove, targetFolder);
            }
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"移動失敗：{ex.Message}";
            await _viewModel.RefreshVaultAsync();
        }
    }

    private static FileTreeNodeViewModel? ExtractFileTreeNode(object? item) => item switch
    {
        FileTreeNodeViewModel node => node,
        TreeViewNode tvn => tvn.Content as FileTreeNodeViewModel,
        _ => null,
    };

    private static string? NormalizeFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/').Trim('/');
        return normalized.Length == 0 ? null : normalized;
    }

    private async Task PromptMoveItemsAsync(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var folders = _viewModel.VaultService.GetAllFolderRelativePaths();
        var options = new List<(string Label, string? FolderPath)> { ("（知識庫根目錄）", null) };
        foreach (var folder in folders)
        {
            var invalid = nodes.Any(n =>
                n.IsFolder &&
                (string.Equals(folder, n.RelativePath, StringComparison.OrdinalIgnoreCase) ||
                 folder.StartsWith(n.RelativePath + "/", StringComparison.OrdinalIgnoreCase)));
            if (!invalid)
            {
                options.Add((folder, folder));
            }
        }

        var list = new ListView
        {
            Height = 240,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = options.Select(o => o.Label).ToList(),
            SelectedIndex = 0,
        };

        var dialog = new ContentDialog
        {
            Title = $"移動 {nodes.Count} 個項目至資料夾",
            Content = list,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary &&
            list.SelectedIndex >= 0 &&
            list.SelectedIndex < options.Count)
        {
            try
            {
                await _viewModel.MoveItemsAsync(
                    nodes.Select(n => n.RelativePath).ToList(),
                    options[list.SelectedIndex].FolderPath);
            }
            catch (Exception ex)
            {
                _viewModel.ErrorMessage = $"移動失敗：{ex.Message}";
            }
        }
    }

    private async Task PromptMoveItemAsync(FileTreeNodeViewModel node)
    {
        var folders = _viewModel.VaultService.GetAllFolderRelativePaths();
        var options = new List<(string Label, string? FolderPath)> { ("（知識庫根目錄）", null) };
        foreach (var f in folders)
        {
            if (node.IsFolder &&
                (string.Equals(f, node.RelativePath, StringComparison.OrdinalIgnoreCase) ||
                 f.StartsWith(node.RelativePath + "/", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            options.Add((f, f));
        }

        var list = new ListView
        {
            Height = 240,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = options.Select(o => o.Label).ToList(),
            SelectedIndex = 0,
        };

        var dialog = new ContentDialog
        {
            Title = $"移動「{node.Name}」至資料夾",
            Content = list,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && list.SelectedIndex >= 0 && list.SelectedIndex < options.Count)
        {
            try
            {
                await _viewModel.MoveItemAsync(node.RelativePath, options[list.SelectedIndex].FolderPath);
            }
            catch (Exception ex)
            {
                _viewModel.ErrorMessage = $"移動失敗：{ex.Message}";
            }
        }
    }

    private string? GetDefaultNewNoteFolder()
    {
        if (!_isFileTreeMultiSelect &&
            VaultTreeView.SelectedItem is FileTreeNodeViewModel { IsFolder: true } folder)
        {
            return folder.RelativePath;
        }

        return null;
    }

    private async void OnNewNoteClick(object sender, RoutedEventArgs e) => await PromptCreateNoteAsync(GetDefaultNewNoteFolder());
    private async void OnNewFolderClick(object sender, RoutedEventArgs e) => await PromptCreateFolderAsync(GetDefaultNewNoteFolder());

    private async Task PromptCreateNoteAsync(string? folderRelativePath)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var request = await ShowCreateNoteDialogAsync(folderRelativePath);
        if (request is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(request.Value.TemplatePath))
        {
            await _viewModel.CreateNoteFromTemplateAsync(
                request.Value.Name,
                request.Value.FolderPath,
                request.Value.TemplatePath);
        }
        else
        {
            await _viewModel.CreateNoteAsync(request.Value.Name, request.Value.FolderPath);
        }
    }

    private async Task PromptCreateFolderAsync(string? parentRelativePath)
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var title = ResourceHelper.GetString("Dialog_NewFolderTitle", "新增資料夾");
        var name = await ShowNamePromptDialogAsync(
            string.IsNullOrEmpty(parentRelativePath) ? title : $"{title}（位於 {parentRelativePath}）",
            "新資料夾");
        if (!string.IsNullOrWhiteSpace(name))
        {
            await _viewModel.CreateFolderAsync(name, parentRelativePath);
        }
    }

    private async Task PromptRenameItemAsync(FileTreeNodeViewModel node)
    {
        var newName = await ShowNamePromptDialogAsync(
            ResourceHelper.GetString("Dialog_RenameTitle", "重新命名"),
            node.Name);
        if (!string.IsNullOrWhiteSpace(newName) && !string.Equals(newName, node.Name, StringComparison.Ordinal))
        {
            await _viewModel.RenameItemAsync(node.RelativePath, newName);
        }
    }

    private async Task PromptDeleteItemAsync(FileTreeNodeViewModel node)
    {
        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
            Content = ResourceHelper.Format("Dialog_DeleteMessage", node.Name),
            PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _viewModel.DeleteItemAsync(node.RelativePath);
        }
    }

    private async Task PromptDeleteItemsAsync(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var preview = string.Join("\n", nodes.Take(6).Select(n => $"• {n.Name}"));
        if (nodes.Count > 6)
        {
            preview += "\n" + ResourceHelper.Format("Dialog_MultiDeleteMore", nodes.Count - 6);
        }

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
            Content = ResourceHelper.Format("Dialog_MultiDeleteMessage", nodes.Count) + "\n\n" + preview,
            PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _viewModel.DeleteItemsAsync(nodes.Select(n => n.RelativePath).ToList());
        }
    }

    private async Task<string?> ShowNamePromptDialogAsync(string title, string initialValue)
    {
        var input = new TextBox
        {
            Text = initialValue,
            PlaceholderText = ResourceHelper.GetString("Dialog_NamePlaceholder", "請輸入名稱"),
        };
        input.SelectAll();

        var dialog = new ContentDialog
        {
            Title = title,
            Content = input,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    // --- TabView Handlers ---

}
