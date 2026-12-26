using Com.MdNotebook.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
    private void SyncPaneVisibility()
    {
        var state = _viewModel.SettingsService.Current.WindowState;
        LeftPaneColumn.Width = _viewModel.IsLeftPaneOpen
            ? new GridLength(Math.Clamp(state.LeftPaneWidth, MinSidePaneWidth, MaxSidePaneWidth))
            : new GridLength(0);
        LeftSidebarBorder.Visibility = _viewModel.IsLeftPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LeftPaneSplitter.Visibility = _viewModel.IsLeftPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        LeftSplitterColumn.Width = _viewModel.IsLeftPaneOpen ? new GridLength(5) : new GridLength(0);

        RightPaneColumn.Width = _viewModel.IsRightPaneOpen
            ? new GridLength(Math.Clamp(state.RightPaneWidth, MinSidePaneWidth, MaxSidePaneWidth))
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
