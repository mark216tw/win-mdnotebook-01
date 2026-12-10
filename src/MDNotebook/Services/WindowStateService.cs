using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace Com.MdNotebook.App.Services;

public sealed class WindowStateService
{
    private readonly SettingsService _settingsService;

    public WindowStateService(SettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public AppWindow GetAppWindow(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    public void ApplyIcon(AppWindow appWindow)
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            appWindow.SetIcon(iconPath);
        }
    }

    public void RestoreWindowState(Window window)
    {
        var appWindow = GetAppWindow(window);
        ApplyIcon(appWindow);

        var state = _settingsService.Current.WindowState;
        var primary = DisplayArea.Primary.WorkArea;
        var primaryRect = new RectInt(primary.X, primary.Y, primary.Width, primary.Height);

        var allAreas = new List<RectInt>();
        var displayAreas = DisplayArea.FindAll();
        for (var i = 0; i < displayAreas.Count; i++)
        {
            var wa = displayAreas[i].WorkArea;
            allAreas.Add(new RectInt(wa.X, wa.Y, wa.Width, wa.Height));
        }

        var desired = state.HasSavedPosition
            ? new RectInt(state.X, state.Y, state.Width, state.Height)
            : new RectInt(
                primaryRect.X + Math.Max(0, (primaryRect.Width - state.Width) / 2),
                primaryRect.Y + Math.Max(0, (primaryRect.Height - state.Height) / 2),
                state.Width,
                state.Height);

        var safeBounds = WindowBoundsHelper.EnsureVisibleBounds(desired, allAreas, primaryRect);
        var targetRect = new RectInt32(safeBounds.X, safeBounds.Y, safeBounds.Width, safeBounds.Height);
        appWindow.MoveAndResize(targetRect);

        // Re-apply once if moving across monitors with different DPI scales adjusted the window size.
        if (appWindow.Position.X != targetRect.X ||
            appWindow.Position.Y != targetRect.Y ||
            appWindow.Size.Width != targetRect.Width ||
            appWindow.Size.Height != targetRect.Height)
        {
            appWindow.MoveAndResize(targetRect);
        }

        if (state.IsMaximized && appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    public void CaptureWindowState(Window window)
    {
        var appWindow = GetAppWindow(window);
        var state = _settingsService.Current.WindowState;

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            state.IsMaximized = presenter.State == OverlappedPresenterState.Maximized;
            if (presenter.State == OverlappedPresenterState.Restored)
            {
                state.X = appWindow.Position.X;
                state.Y = appWindow.Position.Y;
                state.Width = Math.Max(WindowBoundsHelper.MinWidth, appWindow.Size.Width);
                state.Height = Math.Max(WindowBoundsHelper.MinHeight, appWindow.Size.Height);
                state.HasSavedPosition = true;
            }
        }
    }
}
