namespace Com.MdNotebook.Core.Models;

public sealed class AppSettings
{
    public string? CurrentVaultPath { get; set; }
    public List<string> RecentVaultPaths { get; set; } = [];
    public DisplayModeOption DisplayMode { get; set; } = DisplayModeOption.System;
    public ThemePaletteOption ThemePalette { get; set; } = ThemePaletteOption.ClassicBlue;
    public bool AutoSaveEnabled { get; set; } = true;
    public int AutoSaveDelaySeconds { get; set; } = 2;
    public string EditorFontFamily { get; set; } = "Segoe UI, Microsoft JhengHei UI, sans-serif";
    public int EditorFontSize { get; set; } = 16;
    public double EditorLineHeight { get; set; } = 1.7;
    public bool ReadableLineLength { get; set; } = true;
    public EditorViewMode DefaultEditorMode { get; set; } = EditorViewMode.LivePreview;
    public string AttachmentsFolder { get; set; } = "attachments";
    public string DailyNotesFolder { get; set; } = "Daily";
    public string DailyNoteDateFormat { get; set; } = "yyyy-MM-dd";
    public string DailyNoteTemplatePath { get; set; } = string.Empty;
    public string NewNoteTemplatePath { get; set; } = string.Empty;
    public string TemplatesFolder { get; set; } = "Templates";
    public bool ExcludeTemplatesFromIndex { get; set; } = true;
    public FileSortOrder FileSortOrder { get; set; } = FileSortOrder.NameAsc;
    public bool ShowOrphansInGraph { get; set; } = true;
    public bool ShowUnresolvedInGraph { get; set; } = true;
    public int LocalGraphDepth { get; set; } = 1;
    public Dictionary<string, List<string>> BookmarksByVault { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public WindowStateSettings WindowState { get; set; } = new();

    /// <summary>知識庫路徑；工作階段只在同一個知識庫下還原。</summary>
    public string? SessionVaultPath { get; set; }

    /// <summary>上次開啟的筆記分頁（相對路徑，依分頁順序）。</summary>
    public List<string> OpenNotePaths { get; set; } = [];

    /// <summary>上次釘選的筆記分頁（相對路徑）。</summary>
    public List<string> PinnedNotePaths { get; set; } = [];

    public string? ActiveNotePath { get; set; }

    public string? SecondaryNotePath { get; set; }

    public bool IsSplitViewOpen { get; set; }
}
