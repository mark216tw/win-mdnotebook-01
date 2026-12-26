namespace Com.MdNotebook.Core.Models;

/// <summary>當機時尚未儲存的筆記內容。</summary>
public sealed record RecoveryNote(string VaultPath, string RelativePath, string Content);
