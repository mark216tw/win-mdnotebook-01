using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.App.ViewModels;

/// <summary>快速切換器／指令面板的單一清單項目。</summary>
public sealed class PaletteItemViewModel
{
    public required string Title { get; init; }

    public string Subtitle { get; init; } = string.Empty;

    public string Glyph { get; init; } = "\uE8A5";

    public NoteSummary? Note { get; init; }

    public string? CommandName { get; init; }

    public string? CreateNoteName { get; init; }

    public int? JumpLineNumber { get; init; }
}
