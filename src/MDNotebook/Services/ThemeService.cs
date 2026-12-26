using System.Globalization;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Com.MdNotebook.App.Services;

public sealed class ThemeService
{
    private readonly SettingsService _settingsService;
    private readonly UISettings _uiSettings = new();
    private readonly AccessibilitySettings _accessibility = new();
    private bool _wasHighContrast;
    private FrameworkElement? _rootElement;
    private AppWindow? _appWindow;
    private ResourceDictionary? _activePaletteDictionary;
    private ThemePaletteOption _loadedPalette = ThemePaletteOption.ClassicBlue;
    private bool _hasAttachedOnce;

    public event EventHandler<ThemeColorTokens>? ThemeChanged;

    public bool IsEffectiveDark { get; private set; }

    /// <summary>Windows 高對比佈景主題開啟時，一律改用系統色。</summary>
    public ThemeColorTokens CurrentTokens => IsHighContrast
        ? BuildHighContrastTokens()
        : ThemePaletteRegistry.GetTokens(_settingsService.Current.ThemePalette, IsEffectiveDark);

    private bool IsHighContrast => _accessibility.HighContrast;

    public ThemeService(SettingsService settingsService)
    {
        _settingsService = settingsService;
        IsEffectiveDark = ResolveIsDark(_settingsService.Current.DisplayMode);
    }

    public void AttachRoot(FrameworkElement rootElement, AppWindow? appWindow = null)
    {
        _rootElement = rootElement;
        if (appWindow is not null)
        {
            _appWindow = appWindow;
        }

        _uiSettings.ColorValuesChanged -= OnSystemColorValuesChanged;
        _uiSettings.ColorValuesChanged += OnSystemColorValuesChanged;
        ApplyTheme(_settingsService.Current.DisplayMode, _settingsService.Current.ThemePalette, isInitialAttach: !_hasAttachedOnce);
        _hasAttachedOnce = true;
    }

    public void ApplyTheme(DisplayModeOption displayMode, ThemePaletteOption palette) =>
        ApplyTheme(displayMode, palette, isInitialAttach: false);

    private void ApplyTheme(DisplayModeOption displayMode, ThemePaletteOption palette, bool isInitialAttach)
    {
        _settingsService.Current.DisplayMode = displayMode;
        _settingsService.Current.ThemePalette = palette;

        var paletteChanged = SwapPaletteDictionary(palette);

        var elementTheme = displayMode switch
        {
            DisplayModeOption.Light => ElementTheme.Light,
            DisplayModeOption.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        IsEffectiveDark = ResolveIsDark(displayMode);
        _wasHighContrast = IsHighContrast;

        if (_rootElement is not null)
        {
            if (!isInitialAttach || paletteChanged)
            {
                // Force ThemeResource refresh when palette changes under the same Light/Dark mode
                _rootElement.RequestedTheme = elementTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
            }

            _rootElement.RequestedTheme = elementTheme;
        }

        if (_appWindow is not null)
        {
            ApplyTitleBarColors(_appWindow);
        }

        ThemeChanged?.Invoke(this, CurrentTokens);
    }

    public void ApplyTitleBarColors(AppWindow appWindow)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        var tokens = CurrentTokens;
        var titleBar = appWindow.TitleBar;
        var fg = ParseHexColor(tokens.TextPrimary);
        var mutedFg = ParseHexColor(tokens.TextMuted);
        var hoverBg = ParseHexColor(tokens.HoverBg);
        var pressedBg = ParseHexColor(tokens.SelectedBg);
        var barBg = ParseHexColor(tokens.SidebarBg);

        titleBar.ForegroundColor = fg;
        titleBar.BackgroundColor = barBg;
        titleBar.InactiveForegroundColor = mutedFg;
        titleBar.InactiveBackgroundColor = barBg;

        titleBar.ButtonForegroundColor = fg;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonHoverForegroundColor = fg;
        titleBar.ButtonHoverBackgroundColor = hoverBg;
        titleBar.ButtonPressedForegroundColor = fg;
        titleBar.ButtonPressedBackgroundColor = pressedBg;
        titleBar.ButtonInactiveForegroundColor = mutedFg;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
    }

    private bool ResolveIsDark(DisplayModeOption displayMode) =>
        IsHighContrast ? IsSystemDark() : displayMode switch
        {
            DisplayModeOption.Light => false,
            DisplayModeOption.Dark => true,
            _ => IsSystemDark(),
        };

    private static Color ParseHexColor(string hex)
    {
        var span = hex.AsSpan().TrimStart('#');
        if (span.Length == 6)
        {
            var r = byte.Parse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var g = byte.Parse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var b = byte.Parse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return Color.FromArgb(255, r, g, b);
        }

        if (span.Length == 8)
        {
            var a = byte.Parse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var r = byte.Parse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var g = byte.Parse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var b = byte.Parse(span[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return Color.FromArgb(a, r, g, b);
        }

        return Colors.Black;
    }

    private bool SwapPaletteDictionary(ThemePaletteOption palette)
    {
        if (_loadedPalette == palette)
        {
            return false;
        }

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_activePaletteDictionary is not null)
        {
            merged.Remove(_activePaletteDictionary);
        }

        var fileName = palette switch
        {
            ThemePaletteOption.WarmYellow => "WarmYellowTheme.xaml",
            ThemePaletteOption.ForestGreen => "ForestGreenTheme.xaml",
            ThemePaletteOption.TwilightPurple => "TwilightPurpleTheme.xaml",
            ThemePaletteOption.NeutralGray => "NeutralGrayTheme.xaml",
            _ => "ClassicBlueTheme.xaml",
        };

        _activePaletteDictionary = new ResourceDictionary
        {
            Source = new Uri($"ms-appx:///Styles/Themes/{fileName}"),
        };

        merged.Add(_activePaletteDictionary);
        _loadedPalette = palette;
        return true;
    }

    private void OnSystemColorValuesChanged(UISettings sender, object args)
    {
        var root = _rootElement;
        if (root is null)
        {
            return;
        }

        root.DispatcherQueue.TryEnqueue(() =>
        {
            // 指定淺色／深色時忽略系統色變化，但高對比開關仍要跟上。
            if (_settingsService.Current.DisplayMode == DisplayModeOption.System || IsHighContrast || _wasHighContrast)
            {
                ApplyTheme(_settingsService.Current.DisplayMode, _settingsService.Current.ThemePalette);
            }
        });
    }

    private ThemeColorTokens BuildHighContrastTokens()
    {
        var window = SystemHex(UIElementType.Window);
        var text = SystemHex(UIElementType.WindowText);
        var highlight = SystemHex(UIElementType.Highlight);
        var link = SystemHex(UIElementType.Hotlight);
        return new ThemeColorTokens(
            WindowBg: window,
            SidebarBg: window,
            SurfaceBg: window,
            CardBg: window,
            HoverBg: window,
            SelectedBg: window,
            Border: text,
            Accent: highlight,
            AccentHover: highlight,
            TextPrimary: text,
            TextSecondary: text,
            TextMuted: text,
            CodeBg: window,
            LinkColor: link,
            TagBg: window,
            TagText: text);
    }

    private string SystemHex(UIElementType element)
    {
        var color = _uiSettings.UIElementColor(element);
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private bool IsSystemDark()
    {
        var bg = _uiSettings.GetColorValue(UIColorType.Background);
        var luminance = (0.299 * bg.R) + (0.587 * bg.G) + (0.114 * bg.B);
        return luminance < 128;
    }
}
