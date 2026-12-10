namespace Com.MdNotebook.Core.Data;

public sealed class IndexedLinkEntity
{
    public int Id { get; set; }
    public required string SourceRelativePath { get; set; }
    public required string SourceNoteName { get; set; }
    public required string TargetName { get; set; }
    public string? HeadingAnchor { get; set; }
    public string? DisplayAlias { get; set; }
    public int LineNumber { get; set; }
    public string ContextSnippet { get; set; } = string.Empty;
}
