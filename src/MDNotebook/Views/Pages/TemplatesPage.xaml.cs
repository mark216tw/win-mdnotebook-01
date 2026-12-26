using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.App.Views.Controls;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Com.MdNotebook.App.Views.Pages;

public sealed partial class TemplatesPage : UserControl
{
    private MainViewModel? _viewModel;

    public TemplatesPage()
    {
        InitializeComponent();
    }

    public void Bind(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        Refresh();
    }

    public void Refresh()
    {
        if (_viewModel is null)
        {
            return;
        }

        var settings = _viewModel.SettingsService.Current;
        var templates = _viewModel.TemplateService.GetTemplates(settings);
        TemplatesListView.ItemsSource = templates;
        TemplatesFolderText.Text = ResourceHelper.Format(
            "TP_FolderFormat",
            _viewModel.TemplateService.GetTemplatesFolder(settings));

        var isEmpty = templates.Count == 0;
        EmptyStatePanel.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        TemplatesListView.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Text = string.Empty;
        UpdateActionState();
    }

    private TemplateInfo? SelectedTemplate => TemplatesListView.SelectedItem as TemplateInfo;

    private void UpdateActionState()
    {
        var hasSelection = SelectedTemplate is not null;
        EditTemplateButton.IsEnabled = hasSelection;
        PreviewTemplateButton.IsEnabled = hasSelection;
        RenameTemplateButton.IsEnabled = hasSelection;
        DeleteTemplateButton.IsEnabled = hasSelection;
    }

    private void OnTemplateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateActionState();
    }

    private async void OnTemplateDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        await OpenSelectedAsync();
    }

    private async void OnEditTemplateClick(object sender, RoutedEventArgs e)
    {
        await OpenSelectedAsync();
    }

    private async Task OpenSelectedAsync()
    {
        if (_viewModel is null || SelectedTemplate is not { } template)
        {
            return;
        }

        await _viewModel.OpenNoteTabAsync(template.RelativePath);
    }

    private async void OnPreviewTemplateClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || SelectedTemplate is not { } template)
        {
            return;
        }

        try
        {
            var content = await _viewModel.TemplateService.ReadTemplateAsync(template.RelativePath);
            var preview = new TextBlock
            {
                Text = content,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
            };
            var scroll = new ScrollViewer
            {
                Content = preview,
                MaxHeight = 420,
                Padding = new Thickness(8),
            };

            var dialog = new ContentDialog
            {
                Title = template.Name,
                Content = scroll,
                CloseButtonText = ResourceHelper.GetString("Action_Close", "關閉"),
                XamlRoot = XamlRoot,
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            _viewModel?.LogError("預覽範本", ex);
            StatusText.Text = ResourceHelper.Format("TP_PreviewFailed", ErrorMessageFormatter.Reason(ex));
        }
    }

    private async void OnCreateTemplateClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var name = await ShowNamePromptAsync(
            ResourceHelper.GetString("TP_NewTitle", "新增範本"),
            ResourceHelper.GetString("TP_DefaultName", "新範本"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var content = """
                ---
                title: {{title}}
                created: {{datetime}}
                ---

                # {{title}}

                """;
            var created = await _viewModel.TemplateService.CreateTemplateAsync(
                name,
                content,
                _viewModel.SettingsService.Current);
            await _viewModel.RefreshVaultAsync();
            Refresh();
            SelectTemplate(created);
            StatusText.Text = ResourceHelper.Format("TP_Created", created);
        }
        catch (Exception ex)
        {
            _viewModel?.LogError("建立範本", ex);
            StatusText.Text = ResourceHelper.Format("TP_CreateFailed", ErrorMessageFormatter.Reason(ex));
        }
    }

    private async void OnAddBuiltInTemplateClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var builtIns = _viewModel.TemplateService.GetBuiltInTemplates();
        if (builtIns.Count == 0)
        {
            return;
        }

        var selectedTemplate = builtIns[0];
        var buttons = new List<(ToggleButton Button, BuiltInTemplate Template)>();
        var wrapPanel = new WrapPanel
        {
            HorizontalSpacing = 8,
            VerticalSpacing = 8,
        };

        var previewDesc = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.8,
        };
        var previewText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
        };
        var previewScroll = new ScrollViewer
        {
            Content = previewText,
            Height = 220,
            Padding = new Thickness(8),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
        };

        void UpdateSelection(BuiltInTemplate target)
        {
            selectedTemplate = target;
            foreach (var (button, item) in buttons)
            {
                button.IsChecked = ReferenceEquals(item, target);
            }

            previewDesc.Text = target.Description;
            previewText.Text = target.Content;
        }

        foreach (var item in builtIns)
        {
            var button = new ToggleButton
            {
                Content = item.Name,
                Padding = new Thickness(12, 6, 12, 6),
                FontSize = 13,
            };
            ToolTipService.SetToolTip(button, item.Description);
            AutomationProperties.SetName(button, item.Name);
            button.Click += (_, _) => UpdateSelection(item);
            buttons.Add((button, item));
            wrapPanel.Children.Add(button);
        }

        UpdateSelection(selectedTemplate);

        var optionsScroll = new ScrollViewer
        {
            Content = wrapPanel,
            MaxHeight = 140,
            Padding = new Thickness(0, 0, 8, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var container = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        container.Children.Add(new TextBlock
        {
            Text = ResourceHelper.GetString(
                "TP_BuiltInDescription",
                "選擇要加入的範本，加入後會複製到範本資料夾，可再自行編輯。"),
            TextWrapping = TextWrapping.Wrap,
        });
        container.Children.Add(optionsScroll);
        container.Children.Add(previewDesc);
        container.Children.Add(previewScroll);

        var dialog = new ContentDialog
        {
            Title = ResourceHelper.GetString("TP_BuiltInTitle", "內建範本"),
            Content = container,
            PrimaryButtonText = ResourceHelper.GetString("TP_Add", "加入"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var chosen = selectedTemplate;

        try
        {
            var created = await _viewModel.TemplateService.AddBuiltInTemplateAsync(
                chosen,
                _viewModel.SettingsService.Current);
            await _viewModel.RefreshVaultAsync();
            Refresh();
            SelectTemplate(created);
            StatusText.Text = ResourceHelper.Format("TP_BuiltInAdded", created);
        }
        catch (Exception ex)
        {
            _viewModel?.LogError("加入內建範本", ex);
            StatusText.Text = ResourceHelper.Format("TP_BuiltInFailed", ErrorMessageFormatter.Reason(ex));
        }
    }

    private async void OnRenameTemplateClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || SelectedTemplate is not { } template)
        {
            return;
        }

        var newName = await ShowNamePromptAsync(
            ResourceHelper.GetString("TP_RenameTitle", "重新命名範本"),
            template.Name);
        if (string.IsNullOrWhiteSpace(newName) ||
            string.Equals(newName, template.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _viewModel.RenameItemAsync(template.RelativePath, newName);
            Refresh();
            StatusText.Text = ResourceHelper.GetString("TP_Renamed", "已重新命名範本。");
        }
        catch (Exception ex)
        {
            _viewModel?.LogError("重新命名範本", ex);
            StatusText.Text = ResourceHelper.Format("TP_RenameFailed", ErrorMessageFormatter.Reason(ex));
        }
    }

    private async void OnDeleteTemplateClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || SelectedTemplate is not { } template)
        {
            return;
        }

        var confirm = new ContentDialog
        {
            Title = ResourceHelper.GetString("Dialog_DeleteTitle", "確認刪除"),
            Content = ResourceHelper.Format("TP_DeleteMessage", template.Name),
            PrimaryButtonText = ResourceHelper.GetString("Action_Delete", "刪除"),
            CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            await _viewModel.DeleteItemAsync(template.RelativePath);
            Refresh();
            StatusText.Text = ResourceHelper.GetString("TP_Deleted", "已刪除範本。");
        }
        catch (Exception ex)
        {
            _viewModel?.LogError("刪除範本", ex);
            StatusText.Text = ResourceHelper.Format("TP_DeleteFailed", ErrorMessageFormatter.Reason(ex));
        }
    }

    private void SelectTemplate(string relativePath)
    {
        if (TemplatesListView.ItemsSource is not IEnumerable<TemplateInfo> templates)
        {
            return;
        }

        var match = templates.FirstOrDefault(t =>
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
        TemplatesListView.SelectedItem = match;
        if (match is not null)
        {
            TemplatesListView.ScrollIntoView(match);
        }
    }

    private async Task<string?> ShowNamePromptAsync(string title, string initialValue)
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
}
