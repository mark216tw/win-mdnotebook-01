namespace Com.MdNotebook.Core.Models;

public sealed record NoteSummary(
    string RelativePath,
    string NoteName,
    string Title,
    IReadOnlyList<string> Aliases);
