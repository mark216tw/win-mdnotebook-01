namespace Com.MdNotebook.Core.Models;

public sealed class BatchReplaceResult
{
    public int ModifiedFileCount { get; set; }
    public int TotalReplacementCount { get; set; }
    public Dictionary<string, string> UpdatedContents { get; } = new(StringComparer.OrdinalIgnoreCase);
}
