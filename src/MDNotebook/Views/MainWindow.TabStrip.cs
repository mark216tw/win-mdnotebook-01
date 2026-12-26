using System.Collections.Specialized;
using System.ComponentModel;
using Com.MdNotebook.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow : Window
{
    private void OnTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildTabViewItems();
        SyncActiveTabVisuals();
    }

    private void RebuildTabViewItems()
    {
        _isSyncingTabs = true;
        try
        {
            foreach (var (oldVm, oldHandler) in _tabPropertyHandlers)
            {
                oldVm.PropertyChanged -= oldHandler;
            }

            _tabPropertyHandlers.Clear();
            WorkspaceTabView.TabItems.Clear();

            foreach (var tabVm in _viewModel.Tabs)
            {
                var item = new TabViewItem
                {
                    Header = tabVm.DisplayHeader,
                    Tag = tabVm,
                    IsClosable = !tabVm.IsPinned,
                    IconSource = new FontIconSource { Glyph = tabVm.IconGlyph },
                };

                item.PointerPressed += OnTabItemPointerPressed;
                item.RightTapped += OnTabItemRightTapped;
                UpdateTabItemToolTip(item, tabVm);

                PropertyChangedEventHandler handler = (s, args) =>
                {
                    if (s is not WorkspaceTabViewModel vm)
                    {
                        return;
                    }

                    if (args.PropertyName == nameof(WorkspaceTabViewModel.DisplayHeader))
                    {
                        item.Header = vm.DisplayHeader;
                        if (ReferenceEquals(vm, _viewModel.SecondaryTab))
                        {
                            SecondaryTabTitleText.Text = vm.DisplayHeader;
                        }
                    }
                    else if (args.PropertyName == nameof(WorkspaceTabViewModel.RelativePath))
                    {
                        UpdateTabItemToolTip(item, vm);
                        if (ReferenceEquals(vm, _viewModel.ActiveTab))
                        {
                            SyncEditorFilePath(EditorView, vm.RelativePath);
                            SyncActiveFilePathStatus();
                        }
                        if (ReferenceEquals(vm, _viewModel.SecondaryTab))
                        {
                            SyncEditorFilePath(SecondaryEditorView, vm.RelativePath);
                            ToolTipService.SetToolTip(SecondaryTabTitleText, GetTabToolTip(vm));
                        }
                    }
                    else if (args.PropertyName == nameof(WorkspaceTabViewModel.IsPinned))
                    {
                        item.IsClosable = !vm.IsPinned;
                        item.IconSource = new FontIconSource { Glyph = vm.IconGlyph };
                    }
                };

                tabVm.PropertyChanged += handler;
                _tabPropertyHandlers[tabVm] = handler;
                WorkspaceTabView.TabItems.Add(item);
            }

            SelectActiveTabInTabView();
        }
        finally
        {
            _isSyncingTabs = false;
        }
    }

    private void SelectActiveTabInTabView()
    {
        if (_viewModel.ActiveTab is null)
        {
            WorkspaceTabView.SelectedItem = null;
            return;
        }

        foreach (TabViewItem item in WorkspaceTabView.TabItems)
        {
            if (ReferenceEquals(item.Tag, _viewModel.ActiveTab))
            {
                WorkspaceTabView.SelectedItem = item;
                break;
            }
        }
    }

    private void SyncActiveTabVisuals()
    {
        _isSyncingTabs = true;
        try
        {
            SelectActiveTabInTabView();
        }
        finally
        {
            _isSyncingTabs = false;
        }

        var active = _viewModel.ActiveTab;
        NoTabEmptyState.Visibility = active is null ? Visibility.Visible : Visibility.Collapsed;
        EditorView.Visibility = active?.Kind == TabKind.Note ? Visibility.Visible : Visibility.Collapsed;
        GlobalGraphView.Visibility = active?.Kind == TabKind.GlobalGraph ? Visibility.Visible : Visibility.Collapsed;
        GraphToolbar.Visibility = active?.Kind == TabKind.GlobalGraph ? Visibility.Visible : Visibility.Collapsed;

        if (active?.Kind == TabKind.Settings)
        {
            if (_settingsView is null)
            {
                _settingsView = new Views.Pages.SettingsPage();
                _settingsView.EditorSettingsChanged += (_, _) => SyncThemeToWebViews();
                _settingsView.OrphanCleanupRequested += async (_, _) => await ShowOrphanAttachmentsDialogAsync();
                TabContentGrid.Children.Add(_settingsView);
            }

            _settingsView.Visibility = Visibility.Visible;
            _settingsView.Bind(_viewModel);
        }
        else if (_settingsView is not null)
        {
            _settingsView.Visibility = Visibility.Collapsed;
        }

        if (active?.Kind == TabKind.Templates)
        {
            if (_templatesView is null)
            {
                _templatesView = new Views.Pages.TemplatesPage();
                TabContentGrid.Children.Add(_templatesView);
            }

            _templatesView.Visibility = Visibility.Visible;
            _templatesView.Bind(_viewModel);
        }
        else if (_templatesView is not null)
        {
            _templatesView.Visibility = Visibility.Collapsed;
        }

        if (active?.Kind == TabKind.GlobalGraph)
        {
            _ = GlobalGraphView.EnsureInitializedAsync();
            RefreshFolderFilterOptions();
            SyncGraphs();
        }

        if (active is { Kind: TabKind.Note, RelativePath: not null })
        {
            SyncEditorFilePath(EditorView, active.RelativePath);
        }
        else
        {
            EditorView.SetFilePath(null, null, null);
        }

        FileExplorer.SyncSelectionToActiveTab();
        SyncActiveFilePathStatus();
    }

    private void UpdateTabItemToolTip(TabViewItem item, WorkspaceTabViewModel tab)
    {
        var tip = GetTabToolTip(tab);
        ToolTipService.SetToolTip(item, tip);
    }

    private string? GetTabToolTip(WorkspaceTabViewModel tab)
    {
        if (tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return null;
        }

        var fullPath = TryGetFullPath(tab.RelativePath);
        return string.IsNullOrEmpty(fullPath)
            ? tab.RelativePath
            : $"{tab.RelativePath}\n{fullPath}";
    }
}
