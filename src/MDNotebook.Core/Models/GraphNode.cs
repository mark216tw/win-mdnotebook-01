namespace Com.MdNotebook.Core.Models;

public sealed record GraphNode(
    string Id,
    string Label,
    string? RelativePath,
    bool IsResolved,
    int Degree,
    IReadOnlyList<string> Tags);
