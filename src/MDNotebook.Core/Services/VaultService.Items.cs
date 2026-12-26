using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultService : IDisposable
{
    public string GetUniqueNotePath(string noteName, string? folderRelativePath = null)
    {
        EnsureVaultOpen();
        var safeName = SanitizeFileName(noteName);
        if (!safeName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            safeName += ".md";
        }

        var folder = string.IsNullOrWhiteSpace(folderRelativePath)
            ? _vaultRoot!
            : GetFullPath(folderRelativePath);
        var targetPath = Path.Combine(folder, safeName);
        var baseName = Path.GetFileNameWithoutExtension(safeName);
        var counter = 1;
        while (File.Exists(targetPath))
        {
            targetPath = Path.Combine(folder, $"{baseName} {counter}.md");
            counter++;
        }

        return GetRelativePath(targetPath);
    }

    /// <summary>在原資料夾建立筆記副本，回傳新路徑。</summary>
    public Task<string> DuplicateNoteAsync(string relativePath, string content, CancellationToken cancellationToken = default)
    {
        var folder = Path.GetDirectoryName(relativePath)?.Replace('\\', '/');
        var name = Path.GetFileNameWithoutExtension(relativePath) + " 副本";
        return CreateNoteAsync(name, folder, content, cancellationToken);
    }

    public async Task<string> CreateNoteAsync(
        string noteName,
        string? folderRelativePath = null,
        string? initialContent = null,
        CancellationToken cancellationToken = default)
    {
        EnsureVaultOpen();
        var relativePath = GetUniqueNotePath(noteName, folderRelativePath);
        var targetPath = GetFullPath(relativePath);
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var content = initialContent ?? $"# {Path.GetFileNameWithoutExtension(targetPath)}\n\n";
        await File.WriteAllTextAsync(targetPath, content, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        return relativePath;
    }

    public string CreateFolder(string folderName, string? parentRelativePath = null)
    {
        EnsureVaultOpen();
        var safeName = SanitizeFileName(folderName);
        var parent = string.IsNullOrWhiteSpace(parentRelativePath)
            ? _vaultRoot!
            : GetFullPath(parentRelativePath);
        var target = Path.Combine(parent, safeName);
        Directory.CreateDirectory(target);
        return GetRelativePath(target);
    }

    public async Task<string> RenameItemAsync(
        string oldRelativePath,
        string newName,
        IReadOnlyCollection<string>? referencingPaths = null,
        CancellationToken cancellationToken = default)
    {
        EnsureVaultOpen();
        var oldFullPath = GetFullPath(oldRelativePath);
        var parentDir = Path.GetDirectoryName(oldFullPath) ?? _vaultRoot!;
        var safeName = SanitizeFileName(newName);

        if (Directory.Exists(oldFullPath))
        {
            var newFolderPath = Path.Combine(parentDir, safeName);
            if (!string.Equals(oldFullPath, newFolderPath, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(oldFullPath, newFolderPath);
            }

            return GetRelativePath(newFolderPath);
        }

        if (!File.Exists(oldFullPath))
        {
            throw new FileNotFoundException("找不到指定檔案。", oldFullPath);
        }

        if (!safeName.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
            oldFullPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            safeName += ".md";
        }

        var oldNoteName = Path.GetFileNameWithoutExtension(oldFullPath);
        var newFullPath = Path.Combine(parentDir, safeName);
        var newNoteName = Path.GetFileNameWithoutExtension(newFullPath);

        if (!string.Equals(oldFullPath, newFullPath, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(oldFullPath, newFullPath);

            // Auto-update [[WikiLinks]] pointing to the renamed note. Only files
            // known (via the index) to link to it need to be read; when the index
            // is unavailable (`null`) fall back to scanning the whole vault.
            var candidatePaths = referencingPaths ?? GetAllMarkdownRelativePaths();
            foreach (var relPath in candidatePaths)
            {
                if (string.Equals(relPath, oldRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fullPath = GetFullPath(relPath);
                if (!File.Exists(fullPath))
                {
                    continue;
                }

                var content = await ReadNoteAsync(relPath, cancellationToken).ConfigureAwait(false);
                var updated = _parser.RewriteWikiLinks(content, oldNoteName, newNoteName);
                if (!string.Equals(content, updated, StringComparison.Ordinal))
                {
                    await SaveNoteAsync(relPath, updated, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return GetRelativePath(newFullPath);
    }

    /// <summary>Moves a note or folder to the Recycle Bin.</summary>
    public void DeleteItem(string relativePath)
    {
        EnsureVaultOpen();
        var fullPath = GetFullPath(relativePath);
        if (string.Equals(fullPath, _vaultRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("不可刪除知識庫根目錄。");
        }

        if (Directory.Exists(fullPath))
        {
            FileSystem.DeleteDirectory(fullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
        else if (File.Exists(fullPath))
        {
            FileSystem.DeleteFile(fullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }
    }

    public string MoveItem(string sourceRelativePath, string? targetFolderRelativePath)
    {
        EnsureVaultOpen();
        var sourceFull = GetFullPath(sourceRelativePath);
        var isDir = Directory.Exists(sourceFull);
        var isFile = File.Exists(sourceFull);
        if (!isDir && !isFile)
        {
            throw new FileNotFoundException("找不到要移動的項目。", sourceFull);
        }

        var targetDirFull = string.IsNullOrWhiteSpace(targetFolderRelativePath)
            ? _vaultRoot!
            : GetFullPath(targetFolderRelativePath);
        if (!Directory.Exists(targetDirFull))
        {
            throw new DirectoryNotFoundException($"找不到目標資料夾：{targetFolderRelativePath}");
        }

        var itemName = Path.GetFileName(sourceFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var destFull = Path.Combine(targetDirFull, itemName);

        if (string.Equals(sourceFull, destFull, StringComparison.OrdinalIgnoreCase))
        {
            return GetRelativePath(sourceFull);
        }

        if (isDir)
        {
            var sourcePrefix = sourceFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var targetPrefix = targetDirFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (targetPrefix.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("無法將資料夾移動到自身或其子資料夾中。");
            }

            if (Directory.Exists(destFull))
            {
                throw new IOException($"目標資料夾中已存在同名資料夾「{itemName}」。");
            }

            Directory.Move(sourceFull, destFull);
        }
        else
        {
            if (File.Exists(destFull))
            {
                throw new IOException($"目標資料夾中已存在同名檔案「{itemName}」。");
            }

            File.Move(sourceFull, destFull);
        }

        return GetRelativePath(destFull);
    }
}
