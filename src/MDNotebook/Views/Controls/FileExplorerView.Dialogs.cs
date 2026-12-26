using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views.Controls;

/// <summary>新增、重新命名與刪除的對話框。</summary>
public sealed partial class FileExplorerView
{
    private async Task PromptCreateNoteAsync(string? folderRelativePath)
    {
        if (!_model.Main.HasOpenVault)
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
            await _model.Main.CreateNoteFromTemplateAsync(
                request.Value.Name,
                request.Value.FolderPath,
                request.Value.TemplatePath);
        }
        else
        {
            await _model.Main.CreateNoteAsync(request.Value.Name, request.Value.FolderPath);
        }
    }

    private async Task PromptCreateFolderAsync(string? parentRelativePath)
    {
        if (!_model.Main.HasOpenVault)
        {
            return;
        }

        var title = ResourceHelper.GetString("Dialog_NewFolderTitle", "新增資料夾");
        var name = await ShowNamePromptDialogAsync(
            string.IsNullOrEmpty(parentRelativePath) ? title : $"{title}（位於 {parentRelativePath}）",
            "新資料夾");
        if (!string.IsNullOrWhiteSpace(name))
        {
            await _model.Main.CreateFolderAsync(name, parentRelativePath);
        }
    }

    private async Task PromptRenameItemAsync(FileTreeNodeViewModel node)
    {
        var newName = await ShowNamePromptDialogAsync(
            ResourceHelper.GetString("Dialog_RenameTitle", "重新命名"),
            node.Name);
        if (!string.IsNullOrWhiteSpace(newName) && !string.Equals(newName, node.Name, StringComparison.Ordinal))
        {
            await _model.Main.RenameItemAsync(node.RelativePath, newName);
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
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _model.Main.DeleteItemAsync(node.RelativePath);
        }
    }

    private async Task PromptDeleteItemsAsync(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var preview = FileExplorerViewModel.DescribeSelection(nodes);

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
            Content = ResourceHelper.Format("Dialog_MultiDeleteMessage", nodes.Count) + "\n\n" + preview,
            PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await _model.Main.DeleteItemsAsync(nodes.Select(n => n.RelativePath).ToList());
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
            XamlRoot = XamlRoot,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    private async Task<(string Name, string? TemplatePath, string? FolderPath)?> ShowCreateNoteDialogAsync(string? defaultFolderRelativePath)
    {
        var templates = _model.Main.TemplateService.GetTemplates(_model.Main.SettingsService.Current);
        var options = new List<TemplateOptionViewModel>
        {
            new(ResourceHelper.GetString("Dialog_NewNoteBlank", "空白筆記"), null),
        };
        options.AddRange(templates.Select(t => new TemplateOptionViewModel(t.Name, t.RelativePath)));

        var folders = _model.Main.VaultService.GetAllFolderRelativePaths();
        var folderOptions = new List<TemplateOptionViewModel>
        {
            new(ResourceHelper.GetString("Dialog_VaultRoot", "（知識庫根目錄）"), null),
        };
        folderOptions.AddRange(folders.Select(f => new TemplateOptionViewModel(f, f)));

        var input = new TextBox
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteDefaultName", "未命名筆記"),
            PlaceholderText = ResourceHelper.GetString("Dialog_NamePlaceholder", "請輸入名稱"),
        };
        input.SelectAll();

        var folderCombo = new ComboBox
        {
            ItemsSource = folderOptions,
            DisplayMemberPath = nameof(TemplateOptionViewModel.DisplayName),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var defaultFolderIndex = folderOptions.FindIndex(o =>
            !string.IsNullOrWhiteSpace(defaultFolderRelativePath) &&
            string.Equals(o.RelativePath, defaultFolderRelativePath, StringComparison.OrdinalIgnoreCase));
        folderCombo.SelectedIndex = defaultFolderIndex >= 0 ? defaultFolderIndex : 0;

        var templateCombo = new ComboBox
        {
            ItemsSource = options,
            DisplayMemberPath = nameof(TemplateOptionViewModel.DisplayName),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var defaultTemplate = _model.Main.SettingsService.Current.NewNoteTemplatePath;
        var defaultIndex = options.FindIndex(o =>
            !string.IsNullOrWhiteSpace(defaultTemplate) &&
            string.Equals(o.RelativePath, defaultTemplate, StringComparison.OrdinalIgnoreCase));
        templateCombo.SelectedIndex = defaultIndex >= 0 ? defaultIndex : 0;

        var container = new StackPanel { Spacing = 10, Width = 400 };
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteNameLabel", "筆記名稱"),
        });
        container.Children.Add(input);
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteFolderLabel", "儲存位置"),
        });
        container.Children.Add(folderCombo);
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString("Dialog_NewNoteTemplateLabel", "套用範本"),
        });
        container.Children.Add(templateCombo);

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_NewNoteTitle", "新增筆記"),
            Content = container,
            PrimaryButtonText = ResourceHelper.GetString("Action_Confirm", "確定"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        var name = input.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var templatePath = (templateCombo.SelectedItem as TemplateOptionViewModel)?.RelativePath;
        var folderPath = (folderCombo.SelectedItem as TemplateOptionViewModel)?.RelativePath;
        return (name, templatePath, folderPath);
    }
}
