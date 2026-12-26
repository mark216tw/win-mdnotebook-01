using Com.MdNotebook.Core.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Com.MdNotebook.App.Services;

/// <summary>限制視窗拖拉縮小的下限，避免版面擠壞。</summary>
public static class WindowMinSizeService
{
    public static void Attach(FrameworkElement root, AppWindow appWindow)
    {
        var xamlRoot = root.XamlRoot;
        Apply(appWindow, xamlRoot.RasterizationScale);
        // 移到縮放比例不同的螢幕時要重算。
        xamlRoot.Changed += (sender, _) => Apply(appWindow, sender.RasterizationScale);
    }

    private static void Apply(AppWindow appWindow, double scale)
    {
        if (appWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        var workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        presenter.PreferredMinimumWidth = WindowBoundsHelper.ScaledMinimum(
            WindowBoundsHelper.ResizeMinWidth, scale, workArea.Width);
        presenter.PreferredMinimumHeight = WindowBoundsHelper.ScaledMinimum(
            WindowBoundsHelper.ResizeMinHeight, scale, workArea.Height);
    }
}
