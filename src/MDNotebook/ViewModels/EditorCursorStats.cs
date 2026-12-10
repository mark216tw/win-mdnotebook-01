namespace Com.MdNotebook.App.ViewModels;

/// <summary>編輯器游標與選取範圍統計。</summary>
public readonly record struct EditorCursorStats(int Line, int Column, int SelectedCharacters);

/// <summary>外部檔案內容與目前分頁不一致時的衝突資訊。</summary>
public sealed class ExternalContentConflictEventArgs(WorkspaceTabViewModel tab, string diskContent) : EventArgs
{
    public WorkspaceTabViewModel Tab { get; } = tab;

    public string DiskContent { get; } = diskContent;
}
