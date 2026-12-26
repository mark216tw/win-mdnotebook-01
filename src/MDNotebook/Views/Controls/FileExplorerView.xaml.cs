using System.Diagnostics;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class FileExplorerView : UserControl
{
    private FileExplorerViewModel _model = null!;
    private int _treeRevealVersion;
    private double _filesHeaderTitleWidth;

    public FileExplorerView()
    {
        InitializeComponent();
    }

    public void Initialize(MainViewModel main)
    {
        _model = new FileExplorerViewModel(main);
        VaultTreeView.ItemsSource = main.FileTree;
    }

    /// <summary>以目前選取的資料夾為預設位置新增筆記。</summary>
    public Task CreateNoteAsync() => PromptCreateNoteAsync(GetDefaultNewNoteFolder());

    public async Task RenameActiveNoteAsync()
    {
        if (_model.Main.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } tab &&
            _model.Main.FindTreeNode(tab.RelativePath) is { } node)
        {
            await PromptRenameItemAsync(node);
        }
    }

    public void SyncSelectionToActiveTab()
    {
        if (_model.IsMultiSelect)
        {
            return;
        }

        if (_model.Main.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
        {
            _ = RevealAsync(active.RelativePath);
        }
        else
        {
            _treeRevealVersion++;
            VaultTreeView.SelectedItem = null;
        }
    }

    public async Task RevealAsync(string relativePath)
    {
        var version = ++_treeRevealVersion;
        var nodeVm = _model.Main.FindTreeNode(relativePath);
        if (nodeVm is null)
        {
            if (!_model.IsMultiSelect)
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
            var folder = _model.Main.FindTreeNode(prefix);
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

        if (!_model.IsMultiSelect)
        {
            VaultTreeView.SelectedItem = nodeVm;
        }

        if (VaultTreeView.ContainerFromItem(nodeVm) is FrameworkElement container)
        {
            container.StartBringIntoView();
        }
    }

    private void OnToggleFileTreeMultiSelectClick(object sender, RoutedEventArgs e)
    {
        _model.IsMultiSelect = !_model.IsMultiSelect;
        if (_model.IsMultiSelect)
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

        SyncMultiSelectButton();
    }

    private void SyncVaultTreeSelectionToActiveTab()
    {
        if (_model.IsMultiSelect)
        {
            return;
        }

        if (_model.Main.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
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
        if (!_model.IsMultiSelect)
        {
            VaultTreeView.SelectedItem = null;
        }
    }

    private async Task RevealActiveNoteInTreeAsync(string relativePath)
    {
        var version = ++_treeRevealVersion;
        var nodeVm = _model.Main.FindTreeNode(relativePath);
        if (nodeVm is null)
        {
            if (!_model.IsMultiSelect)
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
            var folder = _model.Main.FindTreeNode(prefix);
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

        if (!_model.IsMultiSelect)
        {
            VaultTreeView.SelectedItem = nodeVm;
        }

        if (VaultTreeView.ContainerFromItem(nodeVm) is FrameworkElement container)
        {
            container.StartBringIntoView();
        }
    }

    private async void OnSortNameAscClick(object sender, RoutedEventArgs e) => await _model.Main.SetSortOrderAsync(FileSortOrder.NameAsc);
    private async void OnSortNameDescClick(object sender, RoutedEventArgs e) => await _model.Main.SetSortOrderAsync(FileSortOrder.NameDesc);
    private async void OnSortModifiedDescClick(object sender, RoutedEventArgs e) => await _model.Main.SetSortOrderAsync(FileSortOrder.ModifiedDesc);
    private async void OnSortModifiedAscClick(object sender, RoutedEventArgs e) => await _model.Main.SetSortOrderAsync(FileSortOrder.ModifiedAsc);

    private async void OnVaultTreeItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (!_model.IsMultiSelect && args.InvokedItem is FileTreeNodeViewModel node)
        {
            if (node.IsFolder)
            {
                VaultTreeView.SelectedItem = node;
            }
            else
            {
                await _model.Main.OpenNoteTabAsync(node.RelativePath);
            }
        }
    }

    private void OnTreeItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TreeViewItem tvi || tvi.DataContext is not FileTreeNodeViewModel node)
        {
            return;
        }

        var selectedNodes = _model.IsMultiSelect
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
            splitItem.Click += async (_, _) => await _model.Main.OpenInSplitViewAsync(node.RelativePath);
            flyout.Items.Add(splitItem);

            var isBookmarked = _model.Main.IsBookmarked(node.RelativePath);
            var bookmarkItem = new MenuFlyoutItem
            {
                Text = isBookmarked
                    ? ResourceHelper.GetString("Action_RemoveBookmark", "移除書籤")
                    : ResourceHelper.GetString("Action_AddBookmark", "加入書籤"),
            };
            bookmarkItem.Click += async (_, _) => await _model.Main.ToggleBookmarkAsync(node.RelativePath);
            flyout.Items.Add(bookmarkItem);

            var duplicateItem = new MenuFlyoutItem { Text = "複製筆記" };
            duplicateItem.Click += async (_, _) => await _model.DuplicateAsync(node.RelativePath);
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

    // 項目上的右鍵已標記 Handled，這裡只處理檔案樹的空白處。
    private void OnVaultTreeRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (!_model.Main.HasOpenVault)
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

    private void CopyWikiLink(string relativePath)
    {
        var data = new DataPackage();
        data.SetText(_model.Main.VaultService.GetWikiLinkTo(relativePath));
        Clipboard.SetContent(data);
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
            .OfType<FileTreeNodeViewModel>()
            .ToList();
        if (draggedNodes.Count > 0)
        {
            await _model.MoveDroppedAsync(draggedNodes, ExtractFileTreeNode(args.NewParentItem));
        }
    }

    private static FileTreeNodeViewModel? ExtractFileTreeNode(object? item) => item switch
    {
        FileTreeNodeViewModel node => node,
        TreeViewNode tvn => tvn.Content as FileTreeNodeViewModel,
        _ => null,
    };

    private Task PromptMoveItemAsync(FileTreeNodeViewModel node) =>
        ShowMoveDialogAsync([node], $"移動「{node.Name}」至資料夾");

    private Task PromptMoveItemsAsync(IReadOnlyList<FileTreeNodeViewModel> nodes) =>
        ShowMoveDialogAsync(nodes, $"移動 {nodes.Count} 個項目至資料夾");

    private async Task ShowMoveDialogAsync(IReadOnlyList<FileTreeNodeViewModel> nodes, string title)
    {
        var options = _model.GetMoveTargets(nodes);
        var list = new ListView
        {
            Height = 240,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = options.Select(o => o.Label).ToList(),
            SelectedIndex = 0,
        };

        var dialog = new ContentDialog
        {
            Title = title,
            Content = list,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary &&
            list.SelectedIndex >= 0 &&
            list.SelectedIndex < options.Count)
        {
            await _model.MoveAsync(nodes.Select(n => n.RelativePath).ToList(), options[list.SelectedIndex].FolderPath);
        }
    }

    private string? GetDefaultNewNoteFolder() =>
        !_model.IsMultiSelect && VaultTreeView.SelectedItem is FileTreeNodeViewModel { IsFolder: true } folder
            ? folder.RelativePath
            : null;

    private async void OnNewNoteClick(object sender, RoutedEventArgs e) => await CreateNoteAsync();

    private async void OnNewFolderClick(object sender, RoutedEventArgs e) => await PromptCreateFolderAsync(GetDefaultNewNoteFolder());

    private async void OnRefreshVaultClick(object sender, RoutedEventArgs e) => await _model.Main.RefreshVaultAsync();

    private void OnFileFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        _model.Main.FileFilterText = FileFilterBox.Text;
        _model.Main.ApplyFileFilter();
    }

    private void SyncMultiSelectButton()
    {
        var key = _model.IsMultiSelect ? "ActiveToolbarIconButtonStyle" : "ToolbarIconButtonStyle";
        FileTreeMultiSelectButton.Style = Application.Current.Resources[key] as Style;
    }

    private void OnFilesHeaderGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateFilesHeaderTitleVisibility();
    }

    private void UpdateFilesHeaderTitleVisibility()
    {
        const double minSpacing = 8;
        var availableWidth = FilesHeaderGrid.ActualWidth;
        if (availableWidth <= 0)
        {
            return;
        }

        if (FilesHeaderTitle.Visibility == Visibility.Visible && FilesHeaderTitle.DesiredSize.Width > 0)
        {
            _filesHeaderTitleWidth = FilesHeaderTitle.DesiredSize.Width;
        }
        else if (_filesHeaderTitleWidth <= 0)
        {
            FilesHeaderTitle.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            if (FilesHeaderTitle.DesiredSize.Width > 0)
            {
                _filesHeaderTitleWidth = FilesHeaderTitle.DesiredSize.Width;
            }
        }

        var actionsWidth = FilesHeaderActions.ActualWidth > 0
            ? FilesHeaderActions.ActualWidth
            : FilesHeaderActions.DesiredSize.Width;

        var shouldHide = _filesHeaderTitleWidth > 0
            && availableWidth < _filesHeaderTitleWidth + minSpacing + actionsWidth;
        FilesHeaderTitle.Visibility = shouldHide ? Visibility.Collapsed : Visibility.Visible;
    }
}
