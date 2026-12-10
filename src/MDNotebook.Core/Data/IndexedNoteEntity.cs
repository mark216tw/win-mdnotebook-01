namespace Com.MdNotebook.Core.Data;

public sealed class IndexedNoteEntity
{
    public int Id { get; set; }
    public required string RelativePath { get; set; }
    public required string NoteName { get; set; }
    public string Title { get; set; } = string.Empty;
    public string AliasesCsv { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public long LastWriteTicksUtc { get; set; }
    public int WordCount { get; set; }
    public int LineCount { get; set; }
}
