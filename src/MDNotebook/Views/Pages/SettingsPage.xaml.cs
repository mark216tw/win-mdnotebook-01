using System.Diagnostics;
using System.Reflection;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Com.MdNotebook.App.Views.Pages;

public sealed partial class SettingsPage : UserControl
{
    private MainViewModel? _viewModel;
    private bool _isBinding;

    public event EventHandler? EditorSettingsChanged;

    public SettingsPage()
    {
        InitializeComponent();
        LoadVersionInfo();
    }

    public void Bind(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        var s = viewModel.SettingsService.Current;

        _isBinding = true;
        try
        {
            SelectComboByTag(DisplayModeCombo, s.DisplayMode.ToString());
            SelectComboByTag(ThemePaletteCombo, s.ThemePalette.ToString());
            SelectComboByTag(DefaultModeCombo, s.DefaultEditorMode.ToString());
            AutoSaveToggle.IsOn = s.AutoSaveEnabled;
            FontSizeSlider.Value = s.EditorFontSize;
            FontSizeValueText.Text = $"{s.EditorFontSize} px";
            AttachmentsFolderBox.Text = s.AttachmentsFolder;
            DailyFolderBox.Text = s.DailyNotesFolder;
            DailyFormatBox.Text = s.DailyNoteDateFormat;
            TemplatesFolderBox.Text = s.TemplatesFolder;
            ShowOrphansToggle.IsOn = s.ShowOrphansInGraph;
            ShowUnresolvedToggle.IsOn = s.ShowUnresolvedInGraph;
        }
        finally
        {
            _isBinding = false;
        }
    }

    private void LoadVersionInfo()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var version = assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        var fileVersion = FileVersionInfo.GetVersionInfo(assembly.Location).FileVersion ?? "1.0.0.0";
        VersionText.Text = $"版本：{version}";
        FileVersionText.Text = $"檔案版本：{fileVersion} ｜ WinUI 3 / .NET 10";
    }

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    private async void OnDisplayModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        if (DisplayModeCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<DisplayModeOption>(item.Tag?.ToString(), out var mode))
        {
            _viewModel.ThemeService.ApplyTheme(mode, _viewModel.SettingsService.Current.ThemePalette);
            await _viewModel.SettingsService.SaveAsync();
        }
    }

    private async void OnThemePaletteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        if (ThemePaletteCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<ThemePaletteOption>(item.Tag?.ToString(), out var palette))
        {
            _viewModel.ThemeService.ApplyTheme(_viewModel.SettingsService.Current.DisplayMode, palette);
            await _viewModel.SettingsService.SaveAsync();
        }
    }

    private async void OnAutoSaveToggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        _viewModel.SettingsService.Current.AutoSaveEnabled = AutoSaveToggle.IsOn;
        await _viewModel.SettingsService.SaveAsync();
    }

    private async void OnDefaultModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        if (DefaultModeCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<EditorViewMode>(item.Tag?.ToString(), out var mode))
        {
            _viewModel.SettingsService.Current.DefaultEditorMode = mode;
            await _viewModel.SettingsService.SaveAsync();
        }
    }

    private async void OnEditorTypographyChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        var size = (int)Math.Round(e.NewValue);
        FontSizeValueText.Text = $"{size} px";
        _viewModel.SettingsService.Current.EditorFontSize = size;
        EditorSettingsChanged?.Invoke(this, EventArgs.Empty);
        await _viewModel.SettingsService.SaveAsync();
    }

    private async void OnTextSettingsLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        var s = _viewModel.SettingsService.Current;
        s.AttachmentsFolder = string.IsNullOrWhiteSpace(AttachmentsFolderBox.Text) ? "attachments" : AttachmentsFolderBox.Text.Trim();
        s.DailyNotesFolder = DailyFolderBox.Text.Trim();
        s.DailyNoteDateFormat = string.IsNullOrWhiteSpace(DailyFormatBox.Text) ? "yyyy-MM-dd" : DailyFormatBox.Text.Trim();
        s.TemplatesFolder = string.IsNullOrWhiteSpace(TemplatesFolderBox.Text) ? "Templates" : TemplatesFolderBox.Text.Trim();
        await _viewModel.SettingsService.SaveAsync();
    }

    private async void OnGraphOptionToggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        _viewModel.SettingsService.Current.ShowOrphansInGraph = ShowOrphansToggle.IsOn;
        _viewModel.SettingsService.Current.ShowUnresolvedInGraph = ShowUnresolvedToggle.IsOn;
        await _viewModel.SettingsService.SaveAsync();
        await _viewModel.RefreshIndexDerivedDataAsync();
    }
}
