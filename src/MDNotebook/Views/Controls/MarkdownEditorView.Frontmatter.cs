using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class MarkdownEditorView : UserControl
{
    private void OnTogglePropertiesClick(object sender, RoutedEventArgs e)
    {
        var show = FrontmatterPanel.Visibility != Visibility.Visible;
        if (show && (_frontmatterDirty || _frontmatterRowControls.Count == 0))
        {
            RebuildFrontmatterUi(_currentContent);
            _frontmatterDirty = false;
        }

        FrontmatterPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnAddFrontmatterPropertyClick(object sender, RoutedEventArgs e)
    {
        AddFrontmatterRow(new FrontmatterProperty(string.Empty, string.Empty, IsList: false));
        FrontmatterEmptyText.Visibility = Visibility.Collapsed;
        UpdateFrontmatterCountText();
    }

    private async void OnApplyFrontmatterClick(object sender, RoutedEventArgs e)
    {
        var props = new List<FrontmatterProperty>();
        foreach (var (keyBox, valueBox, isListCheck) in _frontmatterRowControls)
        {
            var key = keyBox.Text.Trim();
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            props.Add(new FrontmatterProperty(key, valueBox.Text.Trim(), isListCheck.IsChecked == true));
        }

        await FlushAsync();
        var updated = _frontmatterParser.UpdateFrontmatter(_currentContent, props);
        _currentContent = updated;
        LoadDocument(updated, _currentMode, _currentDocId);
        ContentChanged?.Invoke(this, (_currentDocId, updated));
    }

    private void RebuildFrontmatterUi(string content)
    {
        FrontmatterRowsPanel.Children.Clear();
        _frontmatterRowControls.Clear();

        var props = _frontmatterParser.ExtractFrontmatterProperties(content);
        foreach (var prop in props)
        {
            AddFrontmatterRow(prop);
        }

        FrontmatterEmptyText.Visibility = props.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateFrontmatterCountText();
    }

    private void AddFrontmatterRow(FrontmatterProperty prop)
    {
        var rowGrid = new Grid { ColumnSpacing = 6 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var keyPlaceholder = ResourceHelper.GetString("Frontmatter_KeyPlaceholder", "屬性名稱");
        var keyBox = new TextBox
        {
            Text = prop.Key,
            PlaceholderText = keyPlaceholder,
            FontSize = 12,
        };
        AutomationProperties.SetName(keyBox, keyPlaceholder);
        Grid.SetColumn(keyBox, 0);

        var valueBox = new TextBox
        {
            Text = prop.Value,
            PlaceholderText = prop.IsList
                ? ResourceHelper.GetString("Frontmatter_ListValuePlaceholder", "以逗號分隔多筆值…")
                : ResourceHelper.GetString("Frontmatter_ValuePlaceholder", "屬性值…"),
            FontSize = 12,
        };
        AutomationProperties.SetName(valueBox, ResourceHelper.GetString("Frontmatter_ValuePlaceholder", "屬性值…"));
        Grid.SetColumn(valueBox, 1);

        var isListCheck = new CheckBox
        {
            Content = ResourceHelper.GetString("Frontmatter_IsList", "清單"),
            IsChecked = prop.IsList,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
        };
        AutomationProperties.SetName(isListCheck, ResourceHelper.GetString("Frontmatter_IsListName", "清單類型"));
        Grid.SetColumn(isListCheck, 2);

        var removeBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 11 },
            Padding = new Thickness(6, 4, 6, 4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(removeBtn, ResourceHelper.GetString("Frontmatter_RemoveName", "移除屬性"));
        ToolTipService.SetToolTip(removeBtn, ResourceHelper.GetString("Frontmatter_RemoveTip", "移除此屬性"));
        Grid.SetColumn(removeBtn, 3);

        var entry = (keyBox, valueBox, isListCheck);
        _frontmatterRowControls.Add(entry);

        removeBtn.Click += (_, _) =>
        {
            _frontmatterRowControls.Remove(entry);
            FrontmatterRowsPanel.Children.Remove(rowGrid);
            FrontmatterEmptyText.Visibility = _frontmatterRowControls.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateFrontmatterCountText();
        };

        rowGrid.Children.Add(keyBox);
        rowGrid.Children.Add(valueBox);
        rowGrid.Children.Add(isListCheck);
        rowGrid.Children.Add(removeBtn);
        FrontmatterRowsPanel.Children.Add(rowGrid);
    }

    private void UpdateFrontmatterCountText()
    {
        FrontmatterCountText.Text = _frontmatterRowControls.Count > 0
            ? $"({_frontmatterRowControls.Count})"
            : string.Empty;
    }
}
