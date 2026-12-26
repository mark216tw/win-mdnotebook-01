using System.ComponentModel;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class SearchPanelView : UserControl
{
    private SearchViewModel _model = null!;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _liveSearchTimer;
    private bool _isSyncingFilters;

    public SearchPanelView()
    {
        InitializeComponent();
    }

    private static string AllFoldersLabel => ResourceHelper.GetString("Filter_AllFolders", "（所有資料夾）");

    public void Initialize(MainViewModel main)
    {
        _model = new SearchViewModel(main);
        SearchResultsList.ItemsSource = main.SearchResults;
        main.PropertyChanged += OnMainPropertyChanged;
        _model.PropertyChanged += OnModelPropertyChanged;
    }

    public void FocusInput()
    {
        RefreshFolderOptions();
        SearchInputBox.Focus(FocusState.Programmatic);
    }

    public void RefreshFolderOptions()
    {
        if (!_model.Main.HasOpenVault)
        {
            return;
        }

        _isSyncingFilters = true;
        try
        {
            var items = new List<string> { AllFoldersLabel };
            items.AddRange(_model.Main.GetAllFolderStrings());
            SearchFolderFilterCombo.ItemsSource = items;
            var index = items.FindIndex(i => string.Equals(i, _model.Main.SearchFolderFilter, StringComparison.OrdinalIgnoreCase));
            SearchFolderFilterCombo.SelectedIndex = Math.Max(0, index);
        }
        finally
        {
            _isSyncingFilters = false;
        }
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SearchResultSummary))
        {
            SearchResultSummaryText.Text = _model.Main.SearchResultSummary;
        }
        else if (e.PropertyName == nameof(MainViewModel.SearchTagFilter))
        {
            var tag = _model.Main.SearchTagFilter;
            ClearTagFilterButton.Content = $"#{tag} ×";
            ClearTagFilterButton.Visibility = string.IsNullOrWhiteSpace(tag) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchViewModel.ReplaceStatus))
        {
            ReplaceStatusText.Text = _model.ReplaceStatus;
            ReplaceStatusText.Visibility = _model.ReplaceStatus.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private Task RunSearchAsync(bool refreshFilters = true)
    {
        if (refreshFilters)
        {
            RefreshFolderOptions();
        }

        return _model.SearchAsync(SearchInputBox.Text, SearchRegexToggle.IsChecked == true, SearchCaseToggle.IsChecked == true);
    }

    private async void OnExecuteSearchClick(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private async void OnSearchBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            _liveSearchTimer?.Stop();
            await RunSearchAsync();
        }
    }

    private void OnSearchInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_liveSearchTimer is null)
        {
            _liveSearchTimer = DispatcherQueue.CreateTimer();
            _liveSearchTimer.Interval = TimeSpan.FromMilliseconds(300);
            _liveSearchTimer.IsRepeating = false;
            _liveSearchTimer.Tick += async (_, _) =>
            {
                if (_model.ShouldSearchWhileTyping(SearchInputBox.Text, SearchRegexToggle.IsChecked == true))
                {
                    await RunSearchAsync(refreshFilters: false);
                }
            };
        }

        _liveSearchTimer.Stop();
        _liveSearchTimer.Start();
    }

    private async void OnSearchFolderFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingFilters)
        {
            return;
        }

        _model.Main.SearchFolderFilter =
            SearchFolderFilterCombo.SelectedItem is string value && !string.Equals(value, AllFoldersLabel, StringComparison.Ordinal)
                ? value
                : string.Empty;
        if (_model.Main.HasOpenVault && !string.IsNullOrWhiteSpace(_model.Main.SearchQuery))
        {
            await RunSearchAsync();
        }
    }

    private async void OnClearTagFilterClick(object sender, RoutedEventArgs e)
    {
        _model.Main.SearchTagFilter = string.Empty;
        await RunSearchAsync();
    }

    private async void OnSearchResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SearchResultItem item)
        {
            var firstLine = item.Matches.FirstOrDefault()?.LineNumber;
            await _model.Main.OpenNoteTabAsync(item.RelativePath, firstLine);
        }
    }

    private async void OnSearchMatchLineClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: SearchMatchLine match } button)
        {
            return;
        }

        DependencyObject? current = button;
        while (current is not null and not ListViewItem)
        {
            current = VisualTreeHelper.GetParent(current);
        }

        if (current is ListViewItem container &&
            SearchResultsList.ItemFromContainer(container) is SearchResultItem item)
        {
            await _model.Main.OpenNoteTabAsync(item.RelativePath, match.LineNumber);
        }
    }

    private async void OnBatchReplaceClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var preview = await _model.PreviewReplaceAsync(
                SearchInputBox.Text,
                ReplaceInputBox.Text,
                SearchRegexToggle.IsChecked == true,
                SearchCaseToggle.IsChecked == true);
            if (preview is not { } scope)
            {
                return;
            }

            var dialog = new ContentDialog
            {
                Title = ResourceHelper.GetString("Dialog_BatchReplaceTitle", "確認全域批次取代"),
                Content = $"將在 {scope.FileCount} 篇筆記中把 {scope.OccurrenceCount} 處「{_model.Main.SearchQuery}」取代為「{_model.Main.ReplaceQuery}」。確定要執行嗎？",
                PrimaryButtonText = ResourceHelper.GetString("Action_ReplaceAll", "全部取代"),
                CloseButtonText = ResourceHelper.GetString("Action_Cancel", "取消"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await _model.ReplaceAllAsync();
            }
        }
        catch (Exception ex)
        {
            _model.Main.ReportError("批次取代", ex);
        }
    }
}
