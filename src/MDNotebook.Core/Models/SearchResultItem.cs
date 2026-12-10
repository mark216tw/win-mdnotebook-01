namespace Com.MdNotebook.Core.Models;

public sealed class SearchResultItem
{
    public required string RelativePath { get; init; }
    public required string NoteName { get; init; }
    public List<SearchMatchLine> Matches { get; init; } = [];
}
