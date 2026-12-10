using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow
{
    private async Task ShowOrphanAttachmentsDialogAsync()
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var orphans = await _viewModel.FindOrphanAttachmentsAsync();
        if (orphans.Count == 0)
        {
            var emptyDialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_OrphanAttachmentsTitle", "孤立附件清理工具"),
                Content = $"在附件資料夾「{_viewModel.SettingsService.Current.AttachmentsFolder}」中沒有發現未被引用的孤立附件。",
                CloseButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
                XamlRoot = RootGrid.XamlRoot,
            };
            await emptyDialog.ShowAsync();
            return;
        }

        var checkBoxes = new List<(CheckBox Box, OrphanAttachmentItem Item)>();
        var listPanel = new StackPanel { Spacing = 6 };
        foreach (var item in orphans)
        {
            var cb = new CheckBox
            {
                IsChecked = true,
                Content = $"{item.RelativePath}  ({item.FormattedSize})",
            };
            checkBoxes.Add((cb, item));
            listPanel.Children.Add(cb);
        }

        var totalBytes = orphans.Sum(o => o.SizeBytes);
        var summaryText = new TextBlock
        {
            Text = $"共掃描到 {orphans.Count} 個未被引用的附件（總計 {totalBytes / 1024.0:0.0} KB），勾選後點擊刪除：",
            TextWrapping = TextWrapping.Wrap,
        };

        var selectAllBtn = new Button { Content = "全選", FontSize = 12, Padding = new Thickness(8, 2, 8, 2) };
        selectAllBtn.Click += (_, _) =>
        {
            foreach (var (box, _) in checkBoxes)
            {
                box.IsChecked = true;
            }
        };

        var deselectAllBtn = new Button { Content = "取消全選", FontSize = 12, Padding = new Thickness(8, 2, 8, 2) };
        deselectAllBtn.Click += (_, _) =>
        {
            foreach (var (box, _) in checkBoxes)
            {
                box.IsChecked = false;
            }
        };

        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actionRow.Children.Add(selectAllBtn);
        actionRow.Children.Add(deselectAllBtn);

        var scroll = new ScrollViewer { MaxHeight = 280, Content = listPanel };
        var container = new StackPanel { Spacing = 10, Width = 460 };
        container.Children.Add(summaryText);
        container.Children.Add(actionRow);
        container.Children.Add(scroll);

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_OrphanAttachmentsTitle", "孤立附件清理工具"),
            Content = container,
            PrimaryButtonText = "刪除所選附件",
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var selectedPaths = checkBoxes
                .Where(x => x.Box.IsChecked == true)
                .Select(x => x.Item.RelativePath)
                .ToList();

            if (selectedPaths.Count > 0)
            {
                var confirmDialog = new ContentDialog
                {
                    Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
                    Content = $"確定要永久刪除這 {selectedPaths.Count} 個未引用附件嗎？此操作無法復原。",
                    PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
                    CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = RootGrid.XamlRoot,
                };

                if (await confirmDialog.ShowAsync() == ContentDialogResult.Primary)
                {
                    _viewModel.DeleteOrphanAttachments(selectedPaths);
                }
            }
        }
    }

    private async Task ShowQuickSwitcherAsync()
    {
        if (!_viewModel.HasOpenVault)
        {
            return;
        }

        var searchBox = new TextBox { PlaceholderText = "輸入筆記名稱或別名以快速切換或建立…" };
        var list = new ListView
        {
            Height = 280,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = _viewModel.AllNotes.ToList(),
        };

        void RefreshList()
        {
            var q = searchBox.Text.Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? _viewModel.AllNotes.ToList()
                : _viewModel.AllNotes
                    .Where(n => n.NoteName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                n.Aliases.Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
            list.ItemsSource = filtered;
            if (filtered.Count > 0)
            {
                list.SelectedIndex = 0;
            }
        }

        searchBox.TextChanged += (_, _) => RefreshList();
        RefreshList();

        var panel = new StackPanel { Spacing = 8, Width = 460 };
        panel.Children.Add(searchBox);
        panel.Children.Add(list);

        var dialog = new ContentDialog
        {
            Title = "快速切換筆記",
            Content = panel,
            PrimaryButtonText = "開啟 / 建立",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            if (list.SelectedItem is NoteSummary selected)
            {
                await _viewModel.OpenNoteTabAsync(selected.RelativePath);
            }
            else if (!string.IsNullOrWhiteSpace(searchBox.Text))
            {
                await _viewModel.CreateNoteAsync(searchBox.Text.Trim());
            }
        }
    }

    private async Task ShowCommandPaletteAsync()
    {
        var commands = new List<(string Name, Func<Task> Action)>
        {
            ("新增筆記", () => PromptCreateNoteAsync(null)),
            ("開啟或建立今日筆記", () => _viewModel.OpenDailyNoteAsync()),
            ("開啟全域關聯圖譜", () => { _viewModel.OpenOrFocusGlobalGraphTab(); return Task.CompletedTask; }),
            ("套用範本至目前筆記", ShowTemplatePickerAsync),
            ("切換至即時預覽模式", () => { EditorView.SetMode(EditorViewMode.LivePreview); _viewModel.SetActiveTabViewMode(EditorViewMode.LivePreview); return Task.CompletedTask; }),
            ("切換至閱讀模式", () => { EditorView.SetMode(EditorViewMode.Reading); _viewModel.SetActiveTabViewMode(EditorViewMode.Reading); return Task.CompletedTask; }),
            ("切換至原始碼模式", () => { EditorView.SetMode(EditorViewMode.Source); _viewModel.SetActiveTabViewMode(EditorViewMode.Source); return Task.CompletedTask; }),
            ("開啟設定", () => { _viewModel.OpenOrFocusSettingsTab(); return Task.CompletedTask; }),
            ("切換左右分割畫面", async () =>
            {
                if (_viewModel.IsSplitViewOpen)
                {
                    _viewModel.CloseSplitView();
                }
                else if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
                {
                    await _viewModel.OpenInSplitViewAsync(active.RelativePath);
                }
            }),
            ("加入或移除目前筆記書籤", async () =>
            {
                if (_viewModel.ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active)
                {
                    await _viewModel.ToggleBookmarkAsync(active.RelativePath);
                }
            }),
            ("匯出目前筆記為 PDF", () => ExportTabToPdfAsync(EditorView, _viewModel.ActiveTab)),
            ("匯出目前筆記為獨立 HTML", () => ExportTabToHtmlAsync(EditorView, _viewModel.ActiveTab)),
            ("列印目前筆記", () => EditorView.PrintAsync()),
            ("清理孤立附件", ShowOrphanAttachmentsDialogAsync),
            ("重新整理知識庫與索引", () => _viewModel.RefreshVaultAsync()),
        };

        var searchBox = new TextBox { PlaceholderText = "輸入指令名稱…" };
        var list = new ListView
        {
            Height = 280,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = commands.Select(c => c.Name).ToList(),
            SelectedIndex = 0,
        };

        searchBox.TextChanged += (_, _) =>
        {
            var q = searchBox.Text.Trim();
            var filtered = commands
                .Where(c => string.IsNullOrEmpty(q) || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Name)
                .ToList();
            list.ItemsSource = filtered;
            if (filtered.Count > 0)
            {
                list.SelectedIndex = 0;
            }
        };

        var panel = new StackPanel { Spacing = 8, Width = 460 };
        panel.Children.Add(searchBox);
        panel.Children.Add(list);

        var dialog = new ContentDialog
        {
            Title = "指令面板",
            Content = panel,
            PrimaryButtonText = "執行",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && list.SelectedItem is string chosenName)
        {
            var cmd = commands.FirstOrDefault(c => c.Name == chosenName);
            if (cmd.Action is not null)
            {
                await cmd.Action();
            }
        }
    }

    private async Task ShowTemplatePickerAsync()
    {
        if (!_viewModel.HasOpenVault || _viewModel.ActiveTab?.Kind != TabKind.Note)
        {
            return;
        }

        var templates = _viewModel.TemplateService.GetTemplatePaths(_viewModel.SettingsService.Current);
        if (templates.Count == 0)
        {
            var emptyDialog = new ContentDialog
            {
                Title = "套用範本",
                Content = $"在資料夾「{_viewModel.SettingsService.Current.TemplatesFolder}」中找不到任何 .md 範本檔案。",
                CloseButtonText = "確定",
                XamlRoot = RootGrid.XamlRoot,
            };
            await emptyDialog.ShowAsync();
            return;
        }

        var list = new ListView
        {
            Height = 220,
            SelectionMode = ListViewSelectionMode.Single,
            ItemsSource = templates,
            SelectedIndex = 0,
        };

        var dialog = new ContentDialog
        {
            Title = "選擇要插入的範本",
            Content = list,
            PrimaryButtonText = "插入範本",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && list.SelectedItem is string chosenTemplate)
        {
            await _viewModel.ApplyTemplateToActiveNoteAsync(chosenTemplate);
        }
    }
}
