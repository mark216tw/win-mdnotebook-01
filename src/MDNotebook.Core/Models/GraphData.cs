namespace Com.MdNotebook.Core.Models;

public sealed class GraphData
{
    public List<GraphNode> Nodes { get; init; } = [];
    public List<GraphEdge> Edges { get; init; } = [];
}
