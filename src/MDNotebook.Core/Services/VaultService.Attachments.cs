using Com.MdNotebook.Core.Models;
using Microsoft.VisualBasic.FileIO;
using SearchOption = System.IO.SearchOption;

namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultService : IDisposable
{
    public static bool IsImagePath(string path) =>
        ImageExtensions.ContainsKey(Path.GetExtension(path).TrimStart('.'));

    /// <summary>知識庫內所有圖片的相對路徑，供 <c>![[圖片]]</c> 依檔名尋找。</summary>
    public Task<IReadOnlyList<string>> GetImagePathsAsync()
    {
        var root = _vaultRoot;
        var cached = _imagePaths;
        if (cached is not null && cached.Root == root)
        {
            return Task.FromResult(cached.Paths);
        }

        return Task.Run<IReadOnlyList<string>>(() =>
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                return [];
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            };
            IReadOnlyList<string> paths = Directory.EnumerateFiles(root, "*", options)
                .Where(IsImagePath)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Where(p => !p.StartsWith('.') && !p.Contains("/.", StringComparison.Ordinal))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            _imagePaths = new ImageIndex(root, paths);
            return paths;
        });
    }

    public async Task<List<OrphanAttachmentItem>> FindOrphanAttachmentsAsync(
        string attachmentsFolder,
        CancellationToken cancellationToken = default)
    {
        EnsureVaultOpen();
        var folderName = string.IsNullOrWhiteSpace(attachmentsFolder) ? "attachments" : attachmentsFolder.Trim();
        var attachmentsRoot = GetFullPath(folderName);
        if (!Directory.Exists(attachmentsRoot))
        {
            return [];
        }

        var candidateFiles = Directory.GetFiles(attachmentsRoot, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            .Select(f => new FileInfo(f))
            .ToList();

        if (candidateFiles.Count == 0)
        {
            return [];
        }

        // Read all markdown files to check references
        var allNotes = GetAllMarkdownRelativePaths();
        var allContents = new List<string>(allNotes.Count);
        foreach (var noteRel in allNotes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            allContents.Add(await ReadNoteAsync(noteRel, cancellationToken).ConfigureAwait(false));
        }

        var combinedCorpus = string.Join("\n", allContents);
        // Decoding once also covers URL-encoded references (e.g. spaces as %20),
        // so each attachment only needs two substring checks.
        var decodedCorpus = Uri.UnescapeDataString(combinedCorpus);

        var orphans = new List<OrphanAttachmentItem>();
        foreach (var file in candidateFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relPath = GetRelativePath(file.FullName);
            var fileName = file.Name;

            var isReferenced =
                decodedCorpus.Contains(relPath, StringComparison.OrdinalIgnoreCase) ||
                decodedCorpus.Contains(fileName, StringComparison.OrdinalIgnoreCase);

            if (!isReferenced)
            {
                orphans.Add(new OrphanAttachmentItem(
                    relPath,
                    fileName,
                    file.FullName,
                    file.Length,
                    file.LastWriteTimeUtc));
            }
        }

        return orphans.OrderByDescending(o => o.SizeBytes).ThenBy(o => o.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public int DeleteAttachments(IEnumerable<string> relativePaths)
    {
        EnsureVaultOpen();
        var deleted = 0;
        foreach (var relPath in relativePaths)
        {
            var full = GetFullPath(relPath);
            if (File.Exists(full))
            {
                FileSystem.DeleteFile(full, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                deleted++;
            }
        }

        return deleted;
    }

    public async Task<string> SaveAttachmentAsync(
        byte[] data,
        string extension,
        string attachmentsFolder,
        CancellationToken cancellationToken = default)
    {
        EnsureVaultOpen();
        var folderName = string.IsNullOrWhiteSpace(attachmentsFolder) ? "attachments" : attachmentsFolder.Trim();
        var folderFull = GetFullPath(folderName);
        Directory.CreateDirectory(folderFull);

        // The extension comes from the web view, so only known image types are written.
        if (!ImageExtensions.TryGetValue(extension.TrimStart('.'), out var ext))
        {
            throw new InvalidOperationException($"不支援的圖片格式：{extension}");
        }

        var fileName = $"pasted-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{ext}";
        var fullPath = Path.Combine(folderFull, fileName);

        await File.WriteAllBytesAsync(fullPath, data, cancellationToken).ConfigureAwait(false);
        _imagePaths = null;
        return GetRelativePath(fullPath);
    }
}
