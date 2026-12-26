namespace Com.MdNotebook.Core.Models;

/// <summary>尚未告知使用者的一次非預期關閉。</summary>
public sealed record RecoveryReport(string FolderPath, IReadOnlyList<string> RelativePaths);
