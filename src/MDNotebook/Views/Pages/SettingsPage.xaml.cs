using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Com.MdNotebook.App.Views.Pages;

public sealed partial class SettingsPage : UserControl
{
    private readonly Dictionary<ThemePaletteOption, Button> _themeSwatches = [];
    private MainViewModel? _viewModel;
    private bool _isBinding;
    private bool _isRefreshingTemplateCombos;

    public event EventHandler? EditorSettingsChanged;
    public event EventHandler? OrphanCleanupRequested;

    public SettingsPage()
    {
        InitializeComponent();
        LoadVersionInfo();
        LoadLicense();
        BuildThemeSwatches();
    }

    public void Bind(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        var s = viewModel.SettingsService.Current;

        _isBinding = true;
        try
        {
            SelectComboByTag(DisplayModeCombo, s.DisplayMode.ToString());
            SelectComboByTag(DefaultModeCombo, s.DefaultEditorMode.ToString());
            UpdateThemeSwatchSelection(s.ThemePalette);
            AutoSaveToggle.IsOn = s.AutoSaveEnabled;
            ReadableLineLengthToggle.IsOn = s.ReadableLineLength;
            SelectComboByTag(FontFamilyCombo, s.EditorFontFamily);
            if (FontFamilyCombo.SelectedIndex < 0)
            {
                FontFamilyCombo.SelectedIndex = 0;
            }

            FontSizeSlider.Value = s.EditorFontSize;
            FontSizeValueText.Text = $"{s.EditorFontSize} px";
            LineHeightSlider.Value = Math.Clamp(s.EditorLineHeight, 1.3, 2.2);
            LineHeightValueText.Text = $"{s.EditorLineHeight:0.0}";
            AttachmentsFolderBox.Text = s.AttachmentsFolder;
            DailyFolderBox.Text = s.DailyNotesFolder;
            DailyFormatBox.Text = s.DailyNoteDateFormat;
            TemplatesFolderBox.Text = s.TemplatesFolder;
            RefreshTemplateCombos(s);
            ShowOrphansToggle.IsOn = s.ShowOrphansInGraph;
            ShowUnresolvedToggle.IsOn = s.ShowUnresolvedInGraph;
        }
        finally
        {
            _isBinding = false;
        }
    }

    private void LoadLicense()
    {
        try
        {
            LicenseText.Text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "LICENSE.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LicenseText.Text = "MIT License · Copyright (c) 2026 mark216tw";
        }
    }

    private void OnCleanOrphansClick(object sender, RoutedEventArgs e) =>
        OrphanCleanupRequested?.Invoke(this, EventArgs.Empty);

    private void LoadVersionInfo()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var infoVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = string.IsNullOrWhiteSpace(infoVersion)
            ? assembly.GetName().Version?.ToString(3) ?? "1.0.0"
            : infoVersion.Split('+', 2)[0];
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

    private async void OnThemePaletteSelected(ThemePaletteOption palette)
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.ThemeService.ApplyTheme(_viewModel.SettingsService.Current.DisplayMode, palette);
        UpdateThemeSwatchSelection(palette);
        await _viewModel.SettingsService.SaveAsync();
    }

    private void BuildThemeSwatches()
    {
        foreach (var palette in Enum.GetValues<ThemePaletteOption>())
        {
            var tokens = ThemePaletteRegistry.GetTokens(palette, false);
            var colors = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            colors.Children.Add(CreateSwatchBar(tokens.Accent, 28));
            colors.Children.Add(CreateSwatchBar(tokens.SurfaceBg, 18));
            colors.Children.Add(CreateSwatchBar(tokens.TextPrimary, 18));

            var name = new TextBlock
            {
                Text = GetPaletteName(palette),
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
            };

            var content = new StackPanel { Spacing = 2 };
            content.Children.Add(colors);
            content.Children.Add(name);

            var button = new Button
            {
                Tag = palette,
                Content = content,
                Padding = new Thickness(8),
                Width = 104,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(1),
                BorderBrush = ParseBrush(tokens.Border),
                CornerRadius = new CornerRadius(8),
            };
            AutomationProperties.SetName(button, $"配色主題：{GetPaletteName(palette)}");
            ToolTipService.SetToolTip(button, GetPaletteName(palette));
            button.Click += (_, _) => OnThemePaletteSelected(palette);

            _themeSwatches[palette] = button;
            ThemeSwatchesPanel.Children.Add(button);
        }
    }

    private static Border CreateSwatchBar(string color, double width) => new()
    {
        Width = width,
        Height = 10,
        CornerRadius = new CornerRadius(3),
        Background = ParseBrush(color),
    };

    private static string GetPaletteName(ThemePaletteOption palette) => palette switch
    {
        ThemePaletteOption.WarmYellow => ResourceHelper.GetString("Theme_WarmYellow", "黃色護眼"),
        ThemePaletteOption.ForestGreen => ResourceHelper.GetString("Theme_ForestGreen", "森林綠"),
        ThemePaletteOption.TwilightPurple => ResourceHelper.GetString("Theme_TwilightPurple", "暮色紫"),
        ThemePaletteOption.NeutralGray => ResourceHelper.GetString("Theme_NeutralGray", "中性灰"),
        _ => ResourceHelper.GetString("Theme_ClassicBlue", "經典藍"),
    };

    private void UpdateThemeSwatchSelection(ThemePaletteOption palette)
    {
        foreach (var (option, button) in _themeSwatches)
        {
            var tokens = ThemePaletteRegistry.GetTokens(option, false);
            var selected = option == palette;
            button.BorderThickness = new Thickness(selected ? 2 : 1);
            button.BorderBrush = selected ? ParseBrush(tokens.Accent) : ParseBrush(tokens.Border);
        }
    }

    private static SolidColorBrush ParseBrush(string hex)
    {
        var span = hex.AsSpan().TrimStart('#');
        if (span.Length == 6 &&
            byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return new SolidColorBrush(Color.FromArgb(255, r, g, b));
        }

        return new SolidColorBrush(Microsoft.UI.Colors.Gray);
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

    private async void OnLineHeightChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        var lineHeight = Math.Round(e.NewValue, 1);
        LineHeightValueText.Text = $"{lineHeight:0.0}";
        _viewModel.SettingsService.Current.EditorLineHeight = lineHeight;
        EditorSettingsChanged?.Invoke(this, EventArgs.Empty);
        await _viewModel.SettingsService.SaveAsync();
    }

    private async void OnReadableLineLengthToggled(object sender, RoutedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        _viewModel.SettingsService.Current.ReadableLineLength = ReadableLineLengthToggle.IsOn;
        EditorSettingsChanged?.Invoke(this, EventArgs.Empty);
        await _viewModel.SettingsService.SaveAsync();
    }

    private async void OnFontFamilyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || _viewModel is null)
        {
            return;
        }

        if (FontFamilyCombo.SelectedItem is ComboBoxItem { Tag: string fontFamily } &&
            !string.IsNullOrWhiteSpace(fontFamily))
        {
            _viewModel.SettingsService.Current.EditorFontFamily = fontFamily;
            EditorSettingsChanged?.Invoke(this, EventArgs.Empty);
            await _viewModel.SettingsService.SaveAsync();
        }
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

        var templates = _viewModel.TemplateService.GetTemplates(s);
        if (!string.IsNullOrWhiteSpace(s.NewNoteTemplatePath) &&
            !templates.Any(t => string.Equals(t.RelativePath, s.NewNoteTemplatePath, StringComparison.OrdinalIgnoreCase)))
        {
            s.NewNoteTemplatePath = string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(s.DailyNoteTemplatePath) &&
            !templates.Any(t => string.Equals(t.RelativePath, s.DailyNoteTemplatePath, StringComparison.OrdinalIgnoreCase)))
        {
            s.DailyNoteTemplatePath = string.Empty;
        }

        RefreshTemplateCombos(s);
        await _viewModel.SettingsService.SaveAsync();
    }

    private void RefreshTemplateCombos(AppSettings settings)
    {
        if (_viewModel is null)
        {
            return;
        }

        var templates = _viewModel.TemplateService.GetTemplates(settings);
        var newOptions = new List<TemplateOptionViewModel>
        {
            new(ResourceHelper.GetString("S_NewNoteTemplateBlank", "空白筆記"), null),
        };
        newOptions.AddRange(templates.Select(t => new TemplateOptionViewModel(t.Name, t.RelativePath)));

        var dailyOptions = new List<TemplateOptionViewModel>
        {
            new(ResourceHelper.GetString("S_DailyTemplateNone", "不使用範本"), null),
        };
        dailyOptions.AddRange(templates.Select(t => new TemplateOptionViewModel(t.Name, t.RelativePath)));
        AddMissingOption(dailyOptions, settings.DailyNoteTemplatePath);

        _isRefreshingTemplateCombos = true;
        try
        {
            NewNoteTemplateCombo.ItemsSource = newOptions;
            NewNoteTemplateCombo.SelectedIndex = FindTemplateIndex(newOptions, settings.NewNoteTemplatePath);

            DailyTemplateCombo.ItemsSource = dailyOptions;
            DailyTemplateCombo.SelectedIndex = FindTemplateIndex(dailyOptions, settings.DailyNoteTemplatePath);
        }
        finally
        {
            _isRefreshingTemplateCombos = false;
        }
    }

    private static void AddMissingOption(List<TemplateOptionViewModel> options, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) ||
            options.Any(o => string.Equals(o.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        options.Add(new TemplateOptionViewModel(relativePath, relativePath));
    }

    private static int FindTemplateIndex(List<TemplateOptionViewModel> options, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return 0;
        }

        var index = options.FindIndex(o =>
            string.Equals(o.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : 0;
    }

    private async void OnTemplateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isBinding || _isRefreshingTemplateCombos || _viewModel is null)
        {
            return;
        }

        var s = _viewModel.SettingsService.Current;
        if (ReferenceEquals(sender, NewNoteTemplateCombo))
        {
            s.NewNoteTemplatePath = (NewNoteTemplateCombo.SelectedItem as TemplateOptionViewModel)?.RelativePath ?? string.Empty;
        }
        else if (ReferenceEquals(sender, DailyTemplateCombo))
        {
            s.DailyNoteTemplatePath = (DailyTemplateCombo.SelectedItem as TemplateOptionViewModel)?.RelativePath ?? string.Empty;
        }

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
