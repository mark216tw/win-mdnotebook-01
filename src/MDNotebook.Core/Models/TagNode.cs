namespace Com.MdNotebook.Core.Models;

public sealed class TagNode
{
    public required string Name { get; init; }
    public required string FullTag { get; init; }
    public int Count { get; set; }
    public List<string> NotePaths { get; init; } = [];
    public List<TagNode> Children { get; init; } = [];
}
