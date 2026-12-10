namespace Com.MdNotebook.Core.Models;

public sealed record NoteLink(
    string RawText,
    string TargetName,
    string? HeadingAnchor,
    string? DisplayAlias,
    int LineNumber,
    string ContextSnippet);
