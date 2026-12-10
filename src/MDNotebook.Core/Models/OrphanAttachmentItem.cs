namespace Com.MdNotebook.Core.Models;

public sealed record OrphanAttachmentItem(
    string RelativePath,
    string FileName,
    string FullPath,
    long SizeBytes,
    DateTime LastModifiedUtc)
{
    public string FormattedSize => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024.0:0.0} KB",
        _ => $"{SizeBytes / (1024.0 * 1024.0):0.00} MB",
    };
}
