using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
    /// <summary>視窗變窄時兩側欄只留一側；拉寬後還原。自動收合不寫入使用者設定。</summary>
    private void UpdatePaneNarrowState()
    {
        var narrow = IsWindowNarrow();
        if (narrow != _isNarrow)
        {
            _isNarrow = narrow;
            if (narrow)
            {
                KeepSingleSidePane(nameof(MainViewModel.IsLeftPaneOpen));
            }
            else
            {
                RestoreAutoCollapsedPanes();
            }
        }

        if (_isNarrow)
        {
            SyncPaneVisibility();
        }
    }

    private bool IsWindowNarrow()
    {
        var state = _viewModel.SettingsService.Current.WindowState;
        return RootGrid.ActualWidth > 0 && PaneLayoutHelper.IsNarrow(
            RootGrid.ActualWidth,
            Math.Clamp(state.LeftPaneWidth, MinSidePaneWidth, MaxSidePaneWidth),
            Math.Clamp(state.RightPaneWidth, MinSidePaneWidth, MaxSidePaneWidth));
    }

    /// <param name="keep">要保留的一側（屬性名稱），另一側暫時收起。</param>
    private void KeepSingleSidePane(string keep)
    {
        // 使用者自己開啟或兩側都關閉後，就不再由版面代為還原。
        if (keep == nameof(MainViewModel.IsLeftPaneOpen) ? _viewModel.IsLeftPaneOpen : _viewModel.IsRightPaneOpen)
        {
            if (keep == nameof(MainViewModel.IsLeftPaneOpen))
            {
                _leftPaneAutoCollapsed = false;
            }
            else
            {
                _rightPaneAutoCollapsed = false;
            }
        }
        else if (!_viewModel.IsLeftPaneOpen && !_viewModel.IsRightPaneOpen)
        {
            _leftPaneAutoCollapsed = _rightPaneAutoCollapsed = false;
        }

        if (!_isNarrow || !_viewModel.IsLeftPaneOpen || !_viewModel.IsRightPaneOpen)
        {
            return;
        }

        if (keep == nameof(MainViewModel.IsLeftPaneOpen))
        {
            _rightPaneAutoCollapsed = true;
            _viewModel.IsRightPaneOpen = false;
        }
        else
        {
            _leftPaneAutoCollapsed = true;
            _viewModel.IsLeftPaneOpen = false;
        }
    }

    private void RestoreAutoCollapsedPanes()
    {
        if (_leftPaneAutoCollapsed)
        {
            _viewModel.IsLeftPaneOpen = true;
        }

        if (_rightPaneAutoCollapsed)
        {
            _viewModel.IsRightPaneOpen = true;
        }

        _leftPaneAutoCollapsed = _rightPaneAutoCollapsed = false;
        SyncPaneVisibility();
    }

    private double DisplayPaneWidth(double saved)
    {
        var width = Math.Clamp(saved, MinSidePaneWidth, MaxSidePaneWidth);
        return _isNarrow ? PaneLayoutHelper.FitPaneWidth(RootGrid.ActualWidth, width, MinSidePaneWidth) : width;
    }

    private void SyncPaneVisibility()
    {
        var state = _viewModel.SettingsService.Current.WindowState;
        LeftPaneColumn.Width = _viewModel.IsLeftPaneOpen
            ? new GridLength(DisplayPaneWidth(state.LeftPaneWidth))
            : new GridLength(0);
        LeftSidebarBorder.Visibility = _viewModel.IsLeftPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LeftPaneSplitter.Visibility = _viewModel.IsLeftPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LeftSplitterColumn.Width = _viewModel.IsLeftPaneOpen ? new GridLength(5) : new GridLength(0);

        RightPaneColumn.Width = _viewModel.IsRightPaneOpen
            ? new GridLength(DisplayPaneWidth(state.RightPaneWidth))
            : new GridLength(0);
        RightSidebarBorder.Visibility = _viewModel.IsRightPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        RightPaneSplitter.Visibility = _viewModel.IsRightPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        RightSplitterColumn.Width = _viewModel.IsRightPaneOpen ? new GridLength(5) : new GridLength(0);

        FileExplorer.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Files ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Search ? Visibility.Visible : Visibility.Collapsed;
        TagsPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Tags ? Visibility.Visible : Visibility.Collapsed;
        BookmarksPanel.Visibility = _viewModel.ActiveLeftPanel == LeftPanelKind.Bookmarks ? Visibility.Visible : Visibility.Collapsed;

        Inspector.SyncPanel();
        SyncPanelButtonHighlights();
    }

    private void SyncPanelButtonHighlights()
    {
        var ribbonNormal = Application.Current.Resources["RibbonIconButtonStyle"] as Style;
        var ribbonActive = Application.Current.Resources["ActiveRibbonIconButtonStyle"] as Style;
        var toolbarNormal = Application.Current.Resources["ToolbarIconButtonStyle"] as Style;
        var toolbarActive = Application.Current.Resources["ActiveToolbarIconButtonStyle"] as Style;

        RibbonFilesButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Files ? ribbonActive : ribbonNormal;
        RibbonSearchButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Search ? ribbonActive : ribbonNormal;
        RibbonTagsButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Tags ? ribbonActive : ribbonNormal;
        RibbonBookmarksButton.Style = _viewModel.IsLeftPaneOpen && _viewModel.ActiveLeftPanel == LeftPanelKind.Bookmarks ? ribbonActive : ribbonNormal;

    }

    private void OnLeftPaneSplitterPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_viewModel.IsLeftPaneOpen)
        {
            return;
        }

        _isResizingLeftPane = true;
        _resizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _resizeStartWidth = LeftPaneColumn.ActualWidth;
        LeftPaneSplitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnLeftPaneSplitterPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingLeftPane)
        {
            return;
        }

        var delta = e.GetCurrentPoint(RootGrid).Position.X - _resizeStartX;
        var width = Math.Clamp(_resizeStartWidth + delta, MinSidePaneWidth, MaxSidePaneWidth);
        LeftPaneColumn.Width = new GridLength(width);
        _viewModel.SettingsService.Current.WindowState.LeftPaneWidth = width;
        e.Handled = true;
    }

    private void OnLeftPaneSplitterPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingLeftPane)
        {
            return;
        }

        _isResizingLeftPane = false;
        LeftPaneSplitter.ReleasePointerCapture(e.Pointer);
        _ = _viewModel.SettingsService.SaveAsync();
        e.Handled = true;
    }

    private void OnRightPaneSplitterPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_viewModel.IsRightPaneOpen)
        {
            return;
        }

        _isResizingRightPane = true;
        _resizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _resizeStartWidth = RightPaneColumn.ActualWidth;
        RightPaneSplitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnRightPaneSplitterPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingRightPane)
        {
            return;
        }

        var delta = e.GetCurrentPoint(RootGrid).Position.X - _resizeStartX;
        var width = Math.Clamp(_resizeStartWidth - delta, MinSidePaneWidth, MaxSidePaneWidth);
        RightPaneColumn.Width = new GridLength(width);
        _viewModel.SettingsService.Current.WindowState.RightPaneWidth = width;
        e.Handled = true;
    }

    private void OnRightPaneSplitterPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isResizingRightPane)
        {
            return;
        }

        _isResizingRightPane = false;
        RightPaneSplitter.ReleasePointerCapture(e.Pointer);
        _ = _viewModel.SettingsService.SaveAsync();
        e.Handled = true;
    }

    private void OnToggleLeftPaneClick(object sender, RoutedEventArgs e) =>
        _viewModel.IsLeftPaneOpen = !_viewModel.IsLeftPaneOpen;

    private void OnToggleRightPaneClick(object sender, RoutedEventArgs e) =>
        _viewModel.IsRightPaneOpen = !_viewModel.IsRightPaneOpen;

    private void OnShowFilesPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Files;
        _viewModel.IsLeftPaneOpen = true;
    }

    private void OnShowSearchPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Search;
        _viewModel.IsLeftPaneOpen = true;
        SearchPanel.FocusInput();
    }

    private void OnShowTagsPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Tags;
        _viewModel.IsLeftPaneOpen = true;
    }

    private void OnShowBookmarksPaneClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ActiveLeftPanel = LeftPanelKind.Bookmarks;
        _viewModel.IsLeftPaneOpen = true;
    }
}
