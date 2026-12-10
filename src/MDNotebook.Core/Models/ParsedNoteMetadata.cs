namespace Com.MdNotebook.Core.Models;

public sealed class ParsedNoteMetadata
{
    public string Title { get; set; } = string.Empty;
    public List<string> Aliases { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public Dictionary<string, string> Frontmatter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<HeadingItem> Headings { get; set; } = [];
    public List<NoteLink> OutgoingLinks { get; set; } = [];
    public int WordCount { get; set; }
    public int LineCount { get; set; }
}
