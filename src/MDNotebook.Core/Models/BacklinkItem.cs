namespace Com.MdNotebook.Core.Models;

public sealed record BacklinkItem(
    string SourceRelativePath,
    string SourceNoteName,
    int LineNumber,
    string ContextSnippet,
    bool IsUnlinkedMention);
