using Com.MdNotebook.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.MdNotebook.App.ViewModels;

public sealed class WorkspaceTabViewModel : ObservableObject
{
    private string _title = string.Empty;
    private string? _relativePath;
    private string _content = string.Empty;
    private bool _isDirty;
    private bool _isPinned;
    private EditorViewMode _viewMode = EditorViewMode.LivePreview;
    private int _wordCount;
    private int _lineCount;

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public TabKind Kind { get; init; }

    public string Title
    {
        get => _title;
        set
        {
            if (SetProperty(ref _title, value))
            {
                OnPropertyChanged(nameof(DisplayHeader));
            }
        }
    }

    public string? RelativePath
    {
        get => _relativePath;
        set => SetProperty(ref _relativePath, value);
    }

    /// <summary>上次與磁碟同步（讀取或儲存）時的檔案寫入時間，用於偵測外部變更。</summary>
    public DateTime LastSyncedWriteTimeUtc { get; set; }

    public string Content
    {
        get => _content;
        set => SetProperty(ref _content, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        set
        {
            if (SetProperty(ref _isDirty, value))
            {
                OnPropertyChanged(nameof(DisplayHeader));
            }
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                OnPropertyChanged(nameof(DisplayHeader));
                OnPropertyChanged(nameof(IconGlyph));
            }
        }
    }

    public EditorViewMode ViewMode
    {
        get => _viewMode;
        set => SetProperty(ref _viewMode, value);
    }

    public int WordCount
    {
        get => _wordCount;
        set => SetProperty(ref _wordCount, value);
    }

    public int LineCount
    {
        get => _lineCount;
        set => SetProperty(ref _lineCount, value);
    }

    public string DisplayHeader => IsDirty ? $"{Title} ●" : Title;

    public string IconGlyph => IsPinned
        ? "\uE718"
        : Kind switch
        {
            TabKind.GlobalGraph => "\uE9D2",
            TabKind.Settings => "\uE713",
            TabKind.Templates => "\uE8A5",
            _ => "\uE8A5",
        };
}
