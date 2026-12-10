namespace Com.MdNotebook.Core.Models;

public sealed class VaultItem
{
    public required string Name { get; set; }
    public required string FullPath { get; set; }
    public required string RelativePath { get; set; }
    public bool IsFolder { get; set; }
    public DateTimeOffset LastModified { get; set; }
    public List<VaultItem> Children { get; set; } = [];
}
