using System.Collections.Concurrent;
using System.Text;
using Com.MdNotebook.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic.FileIO;
using SearchOption = System.IO.SearchOption;

namespace Com.MdNotebook.Core.Services;

public sealed class VaultService : IDisposable
{
    private static readonly HashSet<string> IgnoredFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".obsidian",
        ".mdnotebook",
        ".trash",
        "node_modules",
    };

    // Keys are MIME subtypes or extensions; values are the extension written to disk.
    private static readonly Dictionary<string, string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["png"] = ".png",
        ["jpg"] = ".jpg",
        ["jpeg"] = ".jpg",
        ["gif"] = ".gif",
        ["webp"] = ".webp",
        ["bmp"] = ".bmp",
        ["avif"] = ".avif",
        ["svg"] = ".svg",
        ["svg+xml"] = ".svg",
    };

    private readonly MarkdownParserService _parser;
    private readonly ILogger<VaultService> _logger;
    private readonly Lock _watcherLock = new();
    // Full path -> whether it was created, deleted or renamed. Guarded by _watcherLock.
    private readonly Dictionary<string, bool> _pendingChanges = new(StringComparer.OrdinalIgnoreCase);
    private bool _pendingFullScan;
    private readonly ConcurrentDictionary<string, long> _suppressedWrites = new(StringComparer.OrdinalIgnoreCase);
    private FileSystemWatcher? _watcher;
    private sealed record ImageIndex(string? Root, IReadOnlyList<string> Paths);

    private volatile ImageIndex? _imagePaths;
    private Timer? _debounceTimer;
    private string? _vaultRoot;

    public string? CurrentVaultPath => _vaultRoot;

    public event EventHandler<VaultChangeSet>? VaultFilesChanged;

    public VaultService(MarkdownParserService parser, ILogger<VaultService> logger)
    {
        _parser = parser;
        _logger = logger;
    }

    public void OpenVault(string vaultPath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath))
        {
            throw new ArgumentException("知識庫路徑不可為空。", nameof(vaultPath));
        }

        Directory.CreateDirectory(vaultPath);
        _vaultRoot = Path.GetFullPath(vaultPath);
        StartWatcher(_vaultRoot);
    }

    public List<VaultItem> GetFileTree(FileSortOrder sortOrder = FileSortOrder.NameAsc)
    {
        if (string.IsNullOrEmpty(_vaultRoot) || !Directory.Exists(_vaultRoot))
        {
            return [];
        }

        return ScanDirectory(_vaultRoot, _vaultRoot, sortOrder);
    }

    public IReadOnlyList<string> GetAllMarkdownRelativePaths()
    {
        if (string.IsNullOrEmpty(_vaultRoot) || !Directory.Exists(_vaultRoot))
        {
            return [];
        }

        var results = new List<string>();
        CollectMarkdownFiles(_vaultRoot, _vaultRoot, results);
        return results;
    }

    public string GetFullPath(string relativePath)
    {
        EnsureVaultOpen();
        var cleaned = relativePath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(_vaultRoot!, cleaned));
        var rootTrimmed = _vaultRoot!.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = rootTrimmed + Path.DirectorySeparatorChar;
        if (!string.Equals(full, rootTrimmed, StringComparison.OrdinalIgnoreCase) &&
            !full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("路徑超出知識庫範圍。");
        }

        return full;
    }

    public string GetRelativePath(string fullPath)
    {
        EnsureVaultOpen();
        return Path.GetRelativePath(_vaultRoot!, fullPath).Replace('\\', '/');
    }

    public async Task<string> ReadNoteAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        var fullPath = GetFullPath(relativePath);
        if (!File.Exists(fullPath))
        {
            return string.Empty;
        }

        return await File.ReadAllTextAsync(fullPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveNoteAsync(string relativePath, string content, CancellationToken cancellationToken = default)
    {
        var fullPath = GetFullPath(relativePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Write beside the target and swap, so a crash or power loss never leaves
        // a truncated note. The leading dot keeps the watcher and scans away.
        var tempPath = Path.Combine(dir ?? _vaultRoot!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tempPath, content, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            if (File.Exists(fullPath))
            {
                MarkInternalWrite(fullPath);
                ReplaceFile(tempPath, fullPath);
            }
            else
            {
                // New file: let the watcher report it so the tree picks it up.
                File.Move(tempPath, fullPath, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private void ReplaceFile(string sourcePath, string targetPath)
    {
        try
        {
            // Keeps the target's creation time, attributes and permissions.
            File.Replace(sourcePath, targetPath, destinationBackupFileName: null);
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException && File.Exists(sourcePath))
        {
            // Some network and cloud file systems do not support ReplaceFile.
            _logger.LogDebug(ex, "原子取代失敗，改用搬移覆寫：{Path}", targetPath);
            File.Move(sourcePath, targetPath, overwrite: true);
        }
    }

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

    /// <summary>指向筆記的 <c>[[連結]]</c>；同名筆記不只一篇時帶上資料夾路徑。</summary>
    public string GetWikiLinkTo(string relativePath)
    {
        var name = Path.GetFileNameWithoutExtension(relativePath);
        var isAmbiguous = GetAllMarkdownRelativePaths()
            .Count(p => string.Equals(Path.GetFileNameWithoutExtension(p), name, StringComparison.OrdinalIgnoreCase)) > 1;
        var target = isAmbiguous ? relativePath[..^Path.GetExtension(relativePath).Length] : name;
        return $"[[{target}]]";
    }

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

    public IReadOnlyList<string> GetAllFolderRelativePaths()
    {
        if (string.IsNullOrEmpty(_vaultRoot) || !Directory.Exists(_vaultRoot))
        {
            return [];
        }

        var folders = new List<string>();
        CollectFolders(_vaultRoot, _vaultRoot, folders);
        folders.Sort(StringComparer.OrdinalIgnoreCase);
        return folders;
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

    public string? ResolveNoteByName(string noteName)
    {
        if (string.IsNullOrWhiteSpace(noteName) || string.IsNullOrEmpty(_vaultRoot))
        {
            return null;
        }

        var cleanTarget = noteName.Trim();
        if (cleanTarget.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            cleanTarget = cleanTarget[..^3];
        }

        var allPaths = GetAllMarkdownRelativePaths();

        // Exact relative path match first
        foreach (var rel in allPaths)
        {
            var relNoExt = rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? rel[..^3] : rel;
            if (string.Equals(relNoExt, cleanTarget, StringComparison.OrdinalIgnoreCase))
            {
                return rel;
            }
        }

        // Fallback to filename match
        foreach (var rel in allPaths)
        {
            var name = Path.GetFileNameWithoutExtension(rel);
            if (string.Equals(name, cleanTarget, StringComparison.OrdinalIgnoreCase))
            {
                return rel;
            }
        }

        return null;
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

    public async Task<string> CreateSampleVaultAsync(string targetFolder, CancellationToken cancellationToken = default)
    {
        OpenVault(targetFolder);

        var welcomePath = Path.Combine(_vaultRoot!, "歡迎使用 MD筆記.md");
        if (!File.Exists(welcomePath))
        {
            var welcomeContent = """
                ---
                title: 歡迎使用 MD筆記
                tags:
                  - 入門指南
                  - MD筆記
                aliases:
                  - Welcome
                  - 首頁
                ---

                # 歡迎使用 MD筆記

                **MD筆記** 是一款本地優先（Local-First）的 Windows Markdown 知識管理軟體，所有檔案皆以標準 `.md` 儲存在您的本機資料夾中。

                ## 核心功能亮點

                - **所見即所得編輯（Live Preview）**：游標離開時自動渲染標題、粗體、核取方塊與公式；移回該行即可直接編輯原始碼。
                - **雙向連結**：試著點擊 [[雙向連結與圖譜]] 或建立新筆記連結 [[我的第一個想法]]。
                - **標籤系統**：使用 #入門指南 或巢狀標籤 #工作/專案 來分類知識。
                - **數學公式（KaTeX）**：行內公式 $E = mc^2$，或區塊公式：

                $$
                \int_{0}^{\infty} e^{-x^2} dx = \frac{\sqrt{\pi}}{2}
                $$

                - **Mermaid 圖表**：

                ```mermaid
                flowchart LR
                    A[靈感筆記] --> B[雙向連結]
                    B --> C[知識圖譜]
                    C --> D[系統化輸出]
                ```

                ## 快速上手清單

                - [x] 開啟預設知識庫
                - [ ] 按 `Ctrl+O` 體驗快速切換筆記
                - [ ] 按 `Ctrl+P` 開啟指令面板
                - [ ] 點擊左側圖譜圖示檢視關聯網路
                - [ ] 到設定頁切換 5 款配色主題與深淺模式
                """;
            await SaveNoteAsync("歡迎使用 MD筆記.md", welcomeContent, cancellationToken).ConfigureAwait(false);
        }

        var guidePath = Path.Combine(_vaultRoot!, "雙向連結與圖譜.md");
        if (!File.Exists(guidePath))
        {
            var guideContent = """
                ---
                tags:
                  - 入門指南
                  - 知識管理/連結
                ---

                # 雙向連結與圖譜

                透過 `[[筆記名稱]]` 語法，您可以將零散的筆記串聯成網狀知識庫。

                - 回到 [[歡迎使用 MD筆記]]
                - 使用別名語法：[[歡迎使用 MD筆記|首頁導覽]]
                - 連結到特定章節：[[歡迎使用 MD筆記#核心功能亮點]]

                查看右側的 **反向連結** 與 **局部圖譜** 面板，即可即時掌握此筆記在知識庫中的關聯脈絡！
                """;
            await SaveNoteAsync("雙向連結與圖譜.md", guideContent, cancellationToken).ConfigureAwait(false);
        }

        var templatePath = Path.Combine(_vaultRoot!, "Templates", "會議紀錄.md");
        if (!File.Exists(templatePath))
        {
            var templateContent = """
                ---
                title: {{title}}
                created: {{datetime}}
                tags:
                  - 工作/會議
                ---

                # {{title}}

                - **日期**：{{date}} {{time}}
                - **與會人員**：

                ## 討論重點

                1. 

                ## 待辦事項

                - [ ] 
                """;
            await SaveNoteAsync("Templates/會議紀錄.md", templateContent, cancellationToken).ConfigureAwait(false);
        }

        Directory.CreateDirectory(Path.Combine(_vaultRoot!, "Daily"));
        return _vaultRoot!;
    }

    private List<VaultItem> ScanDirectory(string rootPath, string currentDir, FileSortOrder sortOrder)
    {
        var items = new List<VaultItem>();

        try
        {
            var directories = Directory.GetDirectories(currentDir)
                .Select(d => new DirectoryInfo(d))
                .Where(d => !d.Name.StartsWith('.') && !IgnoredFolders.Contains(d.Name));

            var sortedDirs = SortDirectories(directories, sortOrder);
            foreach (var dir in sortedDirs)
            {
                items.Add(new VaultItem
                {
                    Name = dir.Name,
                    FullPath = dir.FullName,
                    RelativePath = Path.GetRelativePath(rootPath, dir.FullName).Replace('\\', '/'),
                    IsFolder = true,
                    LastModified = dir.LastWriteTimeUtc,
                    Children = ScanDirectory(rootPath, dir.FullName, sortOrder),
                });
            }

            var files = Directory.GetFiles(currentDir, "*.md")
                .Select(f => new FileInfo(f));

            var sortedFiles = SortFiles(files, sortOrder);
            foreach (var file in sortedFiles)
            {
                items.Add(new VaultItem
                {
                    Name = Path.GetFileNameWithoutExtension(file.Name),
                    FullPath = file.FullName,
                    RelativePath = Path.GetRelativePath(rootPath, file.FullName).Replace('\\', '/'),
                    IsFolder = false,
                    LastModified = file.LastWriteTimeUtc,
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "掃描資料夾失敗：{Dir}", currentDir);
        }

        return items;
    }

    private static IEnumerable<DirectoryInfo> SortDirectories(IEnumerable<DirectoryInfo> dirs, FileSortOrder sortOrder) =>
        sortOrder switch
        {
            FileSortOrder.NameDesc => dirs.OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase),
            FileSortOrder.ModifiedDesc => dirs.OrderByDescending(d => d.LastWriteTimeUtc),
            FileSortOrder.ModifiedAsc => dirs.OrderBy(d => d.LastWriteTimeUtc),
            _ => dirs.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase),
        };

    private static IEnumerable<FileInfo> SortFiles(IEnumerable<FileInfo> files, FileSortOrder sortOrder) =>
        sortOrder switch
        {
            FileSortOrder.NameDesc => files.OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase),
            FileSortOrder.ModifiedDesc => files.OrderByDescending(f => f.LastWriteTimeUtc),
            FileSortOrder.ModifiedAsc => files.OrderBy(f => f.LastWriteTimeUtc),
            _ => files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
        };

    private static void CollectMarkdownFiles(string rootPath, string currentDir, List<string> results)
    {
        foreach (var dir in Directory.GetDirectories(currentDir))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.') || IgnoredFolders.Contains(name))
            {
                continue;
            }

            CollectMarkdownFiles(rootPath, dir, results);
        }

        foreach (var file in Directory.GetFiles(currentDir, "*.md"))
        {
            results.Add(Path.GetRelativePath(rootPath, file).Replace('\\', '/'));
        }
    }

    private static void CollectFolders(string rootPath, string currentDir, List<string> results)
    {
        foreach (var dir in Directory.GetDirectories(currentDir))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.') || IgnoredFolders.Contains(name))
            {
                continue;
            }

            results.Add(Path.GetRelativePath(rootPath, dir).Replace('\\', '/'));
            CollectFolders(rootPath, dir, results);
        }
    }

    private void StartWatcher(string vaultPath)
    {
        StopWatcher();
        _watcher = new FileSystemWatcher(vaultPath)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            InternalBufferSize = 64 * 1024,
        };

        _watcher.Error += OnWatcherError;
        _watcher.Created += OnFileSystemEvent;
        _watcher.Deleted += OnFileSystemEvent;
        _watcher.Renamed += OnFileSystemEvent;
        _watcher.Changed += OnFileSystemEvent;
        _watcher.EnableRaisingEvents = true;
    }

    private void MarkInternalWrite(string fullPath)
    {
        var now = Environment.TickCount64;
        _suppressedWrites[Path.GetFullPath(fullPath)] = now + 1200;

        if (_suppressedWrites.Count > 64)
        {
            foreach (var (key, expiresAt) in _suppressedWrites)
            {
                if (expiresAt < now)
                {
                    _suppressedWrites.TryRemove(key, out _);
                }
            }
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        // 圖片等非 Markdown 檔案不會進索引，但會影響嵌入圖片的清單。
        _imagePaths = null;

        lock (_watcherLock)
        {
            if (!ReferenceEquals(sender, _watcher))
            {
                return;
            }

            var recorded = e is RenamedEventArgs renamed && RecordChange(renamed.OldFullPath, e.ChangeType);
            if (RecordChange(e.FullPath, e.ChangeType) || recorded)
            {
                RestartDebounceTimer();
            }
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Typically a buffer overflow: events were lost, so only a rescan is safe.
        _logger.LogWarning(e.GetException(), "檔案監看遺漏事件，改為完整重新整理");
        lock (_watcherLock)
        {
            if (ReferenceEquals(sender, _watcher))
            {
                _pendingFullScan = true;
                RestartDebounceTimer();
            }
        }
    }

    private bool RecordChange(string fullPath, WatcherChangeTypes changeType)
    {
        var segments = Path.GetRelativePath(_vaultRoot!, fullPath)
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s.StartsWith('.') || IgnoredFolders.Contains(s)))
        {
            return false;
        }

        if (Directory.Exists(fullPath))
        {
            // A folder "changes" whenever its files do. A new or renamed folder
            // may carry files that raise no events of their own.
            if (changeType is WatcherChangeTypes.Changed or WatcherChangeTypes.Deleted)
            {
                return false;
            }

            _pendingFullScan = true;
            return true;
        }

        // Temporary files of editors and of File.Replace.
        if (fullPath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var structural = changeType != WatcherChangeTypes.Changed;

        // Other files matter only once gone, because that may have been a folder.
        if (!fullPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && (!structural || File.Exists(fullPath)))
        {
            return false;
        }

        _pendingChanges[fullPath] = structural || _pendingChanges.GetValueOrDefault(fullPath);
        return true;
    }

    private void RestartDebounceTimer()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = new Timer(_ => PublishChanges(), null, dueTime: 350, period: Timeout.Infinite);
    }

    private void PublishChanges()
    {
        VaultChangeSet changes;
        lock (_watcherLock)
        {
            if (_vaultRoot is null)
            {
                return;
            }

            // Drop the echo of our own saves. Checked here rather than per event
            // because replacing a file briefly removes it. A file that is gone is a
            // real change even right after a save.
            var now = Environment.TickCount64;
            var external = _pendingChanges
                .Where(c => !(_suppressedWrites.TryGetValue(c.Key, out var expiresAt) && now <= expiresAt && File.Exists(c.Key)))
                .ToList();
            changes = new VaultChangeSet(
                external.Select(c => GetRelativePath(c.Key)).ToList(),
                external.Any(c => c.Value),
                _pendingFullScan);
            _pendingChanges.Clear();
            _pendingFullScan = false;
        }

        if (changes.Paths.Count > 0 || changes.RequiresFullScan)
        {
            VaultFilesChanged?.Invoke(this, changes);
        }
    }

    private void StopWatcher()
    {
        lock (_watcherLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
            _pendingChanges.Clear();
            _pendingFullScan = false;
            if (_watcher is not null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        _suppressedWrites.Clear();
    }

    private void EnsureVaultOpen()
    {
        if (string.IsNullOrEmpty(_vaultRoot))
        {
            throw new InvalidOperationException("尚未開啟任何知識庫。");
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Where(c => !invalid.Contains(c)).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "未命名筆記" : cleaned;
    }

    public void Dispose()
    {
        StopWatcher();
    }
}
