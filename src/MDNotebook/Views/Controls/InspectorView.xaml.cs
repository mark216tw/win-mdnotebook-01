using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class InspectorView : UserControl
{
    private InspectorViewModel _model = null!;

    public InspectorView()
    {
        InitializeComponent();
    }

    /// <summary>使用者切到局部圖譜，主視窗要把圖譜資料送進來。</summary>
    public event EventHandler? LocalGraphRequested;

    public GraphViewControl LocalGraph => LocalGraphView;

    public void Initialize(MainViewModel main)
    {
        _model = new InspectorViewModel(main);
        OutlineListView.ItemsSource = main.OutlineHeadings;
        BacklinksListView.ItemsSource = main.Backlinks;
        UnlinkedListView.ItemsSource = main.UnlinkedMentions;
        OutgoingListView.ItemsSource = main.OutgoingLinks;

        main.OutlineHeadings.CollectionChanged += (_, _) =>
        {
            SyncEmptyStates();
            SyncOutlineHighlight();
        };
        main.Backlinks.CollectionChanged += (_, _) => SyncEmptyStates();
        main.OutgoingLinks.CollectionChanged += (_, _) => SyncEmptyStates();
    }

    public void SyncEmptyStates()
    {
        OutlineEmptyText.Visibility = ToVisibility(_model.Main.OutlineHeadings.Count == 0);
        BacklinksEmptyText.Visibility = ToVisibility(_model.Main.Backlinks.Count == 0);
        OutgoingEmptyText.Visibility = ToVisibility(_model.Main.OutgoingLinks.Count == 0);
    }

    /// <summary>依目前選取的面板切換顯示與按鈕標示。</summary>
    public void SyncPanel()
    {
        var panel = _model.Main.ActiveRightPanel;
        var isOpen = _model.Main.IsRightPaneOpen;

        OutlinePanel.Visibility = ToVisibility(panel == RightPanelKind.Outline);
        BacklinksPanel.Visibility = ToVisibility(panel == RightPanelKind.Backlinks);
        OutgoingPanel.Visibility = ToVisibility(panel == RightPanelKind.OutgoingLinks);
        LocalGraphPanel.Visibility = ToVisibility(panel == RightPanelKind.LocalGraph);

        if (isOpen && panel == RightPanelKind.LocalGraph)
        {
            _ = LocalGraphView.EnsureInitializedAsync();
        }

        var normal = Application.Current.Resources["ToolbarIconButtonStyle"] as Style;
        var active = Application.Current.Resources["ActiveToolbarIconButtonStyle"] as Style;
        foreach (var (button, kind) in new[]
        {
            (RightOutlineButton, RightPanelKind.Outline),
            (RightBacklinksButton, RightPanelKind.Backlinks),
            (RightOutgoingButton, RightPanelKind.OutgoingLinks),
            (RightLocalGraphButton, RightPanelKind.LocalGraph),
        })
        {
            button.Style = isOpen && panel == kind ? active : normal;
        }
    }

    public async void RefreshPanelAsync() => await _model.RefreshPanelAsync(_model.Main.ActiveRightPanel);

    public void SetCursorLine(int line)
    {
        _model.CursorLine = line;
        SyncOutlineHighlight();
    }

    public void SyncOutlineHighlight()
    {
        var index = _model.GetActiveHeadingIndex();
        if (OutlineListView.SelectedIndex != index && index < OutlineListView.Items.Count)
        {
            OutlineListView.SelectedIndex = index;
            if (index >= 0)
            {
                OutlineListView.ScrollIntoView(OutlineListView.SelectedItem);
            }
        }
    }

    private static Visibility ToVisibility(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void OnShowOutlineClick(object sender, RoutedEventArgs e) => _model.Main.ActiveRightPanel = RightPanelKind.Outline;

    private void OnShowBacklinksClick(object sender, RoutedEventArgs e) => _model.Main.ActiveRightPanel = RightPanelKind.Backlinks;

    private void OnShowOutgoingClick(object sender, RoutedEventArgs e) => _model.Main.ActiveRightPanel = RightPanelKind.OutgoingLinks;

    private void OnShowLocalGraphClick(object sender, RoutedEventArgs e)
    {
        _model.Main.ActiveRightPanel = RightPanelKind.LocalGraph;
        LocalGraphRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOutlineItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HeadingItem heading)
        {
            _model.Main.RequestScrollToLine(heading.LineNumber);
        }
    }

    private async void OnBacklinkItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BacklinkItem item)
        {
            await _model.Main.OpenNoteTabAsync(item.SourceRelativePath, item.LineNumber);
        }
    }

    private async void OnLinkMentionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BacklinkItem mention })
        {
            await _model.Main.LinkUnlinkedMentionAsync(mention);
        }
    }

    private async void OnOutgoingLinkClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is NoteLink link)
        {
            await _model.Main.OpenWikiLinkAsync(link.TargetName, link.HeadingAnchor);
        }
    }
}
