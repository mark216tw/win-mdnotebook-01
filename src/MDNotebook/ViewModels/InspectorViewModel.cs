using Com.MdNotebook.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.MdNotebook.App.ViewModels;

/// <summary>右側檢視欄（大綱、反向連結、出向連結、局部圖譜）的狀態。</summary>
public sealed class InspectorViewModel(MainViewModel main) : ObservableObject
{
    private int _cursorLine;

    public MainViewModel Main { get; } = main;

    public int CursorLine { get => _cursorLine; set => SetProperty(ref _cursorLine, value); }

    /// <summary>游標所在段落的標題索引；閱讀模式沒有游標，回傳 -1。</summary>
    public int GetActiveHeadingIndex()
    {
        var index = -1;
        if (Main.ActiveTab is { Kind: TabKind.Note, ViewMode: not EditorViewMode.Reading })
        {
            for (var i = 0; i < Main.OutlineHeadings.Count; i++)
            {
                if (Main.OutlineHeadings[i].LineNumber <= CursorLine)
                {
                    index = i;
                }
            }
        }

        return index;
    }

    /// <summary>反向連結與局部圖譜較花時間，切到該面板時才更新。</summary>
    public async Task RefreshPanelAsync(RightPanelKind panel)
    {
        if (!Main.IsRightPaneOpen || Main.ActiveTab is not { Kind: TabKind.Note }
            || panel is not (RightPanelKind.Backlinks or RightPanelKind.LocalGraph))
        {
            return;
        }

        try
        {
            await Main.RefreshActiveNoteInspectorsAsync(
                includeUnlinkedMentions: panel == RightPanelKind.Backlinks,
                includeLocalGraph: panel == RightPanelKind.LocalGraph);
        }
        catch (Exception ex)
        {
            Main.ReportError("更新面板", ex);
        }
    }
}
