using System.Collections.Concurrent;
using System.Text;
using Com.MdNotebook.Core.Models;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultService : IDisposable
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

    /// <summary>指向筆記的 <c>[[連結]]</c>；同名筆記不只一篇時帶上資料夾路徑。</summary>
    public string GetWikiLinkTo(string relativePath)
    {
        var name = Path.GetFileNameWithoutExtension(relativePath);
        var isAmbiguous = GetAllMarkdownRelativePaths()
            .Count(p => string.Equals(Path.GetFileNameWithoutExtension(p), name, StringComparison.OrdinalIgnoreCase)) > 1;
        var target = isAmbiguous ? relativePath[..^Path.GetExtension(relativePath).Length] : name;
        return $"[[{target}]]";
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
