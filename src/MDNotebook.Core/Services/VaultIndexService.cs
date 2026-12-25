using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Com.MdNotebook.Core.Data;
using Com.MdNotebook.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Core.Services;

/// <remarks>
/// SQLite has no asynchronous I/O, so its "async" calls run on the caller's
/// thread. Every public operation therefore hops to the thread pool.
/// </remarks>
public sealed partial class VaultIndexService
{
    // Bump this whenever the index schema changes. A mismatch safely rebuilds the
    // index from the vault files, so no migration logic is required.
    private const int SchemaVersion = 2;

    private readonly VaultService _vaultService;
    private readonly MarkdownParserService _parser;
    private readonly ILogger<VaultIndexService> _logger;
    private readonly string? _customDbDirectory;
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private string[] _excludedFolderPrefixes = [];
    private volatile string? _currentDbPath;
    private volatile string? _initializedDbPath;

    // Queries can now overlap indexing, so they must wait out a schema (re)build.
    [MemberNotNullWhen(true, nameof(_currentDbPath))]
    private bool IsIndexReady =>
        _currentDbPath is { } current && string.Equals(current, _initializedDbPath, StringComparison.OrdinalIgnoreCase);

    public VaultIndexService(
        VaultService vaultService,
        MarkdownParserService parser,
        ILogger<VaultIndexService> logger,
        string? customDbDirectory = null)
    {
        _vaultService = vaultService;
        _parser = parser;
        _logger = logger;
        _customDbDirectory = customDbDirectory;
    }

    public void SetExcludedFolders(IEnumerable<string>? folders)
    {
        if (folders is null)
        {
            Volatile.Write(ref _excludedFolderPrefixes, []);
            return;
        }

        var updated = new List<string>();
        foreach (var folder in folders)
        {
            var normalized = folder.Replace('\\', '/').Trim().Trim('/');
            if (!string.IsNullOrEmpty(normalized))
            {
                updated.Add(normalized + "/");
            }
        }

        Volatile.Write(ref _excludedFolderPrefixes, [.. updated]);
    }

    private bool IsExcludedPath(string relativePath)
    {
        var prefixes = Volatile.Read(ref _excludedFolderPrefixes);
        if (prefixes.Length == 0)
        {
            return false;
        }

        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        foreach (var prefix in prefixes)
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public Task InitializeAndIndexVaultAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => InitializeAndIndexVaultCoreAsync(cancellationToken), cancellationToken);

    private async Task InitializeAndIndexVaultCoreAsync(CancellationToken cancellationToken = default)
    {
        var vaultPath = _vaultService.CurrentVaultPath;
        if (string.IsNullOrEmpty(vaultPath))
        {
            return;
        }

        await _indexLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _currentDbPath = ComputeDbPath(vaultPath);
            var dir = Path.GetDirectoryName(_currentDbPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await using var db = new VaultIndexDbContext(_currentDbPath);
            await EnsureDatabaseInitializedAsync(db, cancellationToken).ConfigureAwait(false);

            var diskPaths = _vaultService.GetAllMarkdownRelativePaths()
                .Where(p => !IsExcludedPath(p))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Only load the lightweight columns needed for change detection; the
            // full content of every note must not be materialised just to compare
            // timestamps.
            var existingIndex = await db.Notes.AsNoTracking()
                .Select(n => new { n.RelativePath, n.LastWriteTicksUtc })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var existingMap = existingIndex.ToDictionary(n => n.RelativePath, StringComparer.OrdinalIgnoreCase);

            // Remove deleted or newly excluded notes
            var deletedPaths = existingIndex
                .Where(n => !diskPaths.Contains(n.RelativePath))
                .Select(n => n.RelativePath)
                .ToList();

            if (deletedPaths.Count > 0)
            {
                db.Notes.RemoveRange(db.Notes.Where(n => deletedPaths.Contains(n.RelativePath)));
                db.Links.RemoveRange(db.Links.Where(l => deletedPaths.Contains(l.SourceRelativePath)));
                db.Tags.RemoveRange(db.Tags.Where(t => deletedPaths.Contains(t.NoteRelativePath)));
            }

            // Load full entities only for the notes that actually changed,
            // caching write timestamps so we avoid redundant filesystem syscalls.
            var changedNotes = new List<(string RelativePath, long WriteTicksUtc)>();
            foreach (var relPath in diskPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullPath = _vaultService.GetFullPath(relPath);
                var writeTicks = File.GetLastWriteTimeUtc(fullPath).Ticks;

                if (existingMap.TryGetValue(relPath, out var existing) && existing.LastWriteTicksUtc == writeTicks)
                {
                    continue;
                }

                changedNotes.Add((relPath, writeTicks));
            }

            var changedPaths = changedNotes.Select(n => n.RelativePath).ToList();
            var changedEntities = changedNotes.Count == 0
                ? new Dictionary<string, IndexedNoteEntity>(StringComparer.OrdinalIgnoreCase)
                : (await db.Notes
                    .Where(n => changedPaths.Contains(n.RelativePath))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(n => n.RelativePath, StringComparer.OrdinalIgnoreCase);

            foreach (var (relPath, writeTicks) in changedNotes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var content = await _vaultService.ReadNoteAsync(relPath, cancellationToken).ConfigureAwait(false);
                changedEntities.TryGetValue(relPath, out var existing);
                UpsertNoteInContext(db, relPath, content, writeTicks, existing);
            }

            if (deletedPaths.Count > 0 || changedNotes.Count > 0)
            {
                // Triggers keep NotesFts in sync with Notes, so no manual FTS writes
                // are required here.
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await EnsureFtsBackfilledAsync(db, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "索引知識庫失敗：{VaultPath}", vaultPath);
        }
        finally
        {
            _indexLock.Release();
        }
    }

    /// <summary>
    /// Re-indexes only the given paths; a path that no longer exists also removes
    /// everything below it. Returns whether the index changed, or <c>null</c> when
    /// it is not ready and the caller has to do a full pass instead.
    /// </summary>
    public Task<bool?> ApplyChangesAsync(IReadOnlyCollection<string> relativePaths, CancellationToken cancellationToken = default) =>
        Task.Run(() => ApplyChangesCoreAsync(relativePaths, cancellationToken), cancellationToken);

    private async Task<bool?> ApplyChangesCoreAsync(IReadOnlyCollection<string> relativePaths, CancellationToken cancellationToken)
    {
        await _indexLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsIndexReady)
            {
                return null;
            }

            await using var db = new VaultIndexDbContext(_currentDbPath);
            var changed = false;
            foreach (var path in relativePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullPath = _vaultService.GetFullPath(path);
                if (File.Exists(fullPath) && path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !IsExcludedPath(path))
                {
                    var writeTicks = File.GetLastWriteTimeUtc(fullPath).Ticks;
                    var existing = await db.Notes
                        .FirstOrDefaultAsync(n => n.RelativePath == path, cancellationToken)
                        .ConfigureAwait(false);
                    if (existing?.LastWriteTicksUtc == writeTicks)
                    {
                        continue;
                    }

                    var content = await _vaultService.ReadNoteAsync(path, cancellationToken).ConfigureAwait(false);
                    UpsertNoteInContext(db, path, content, writeTicks, existing);
                    changed = true;
                }
                else if (!Directory.Exists(fullPath))
                {
                    var below = EscapeLikePattern(path) + "/%";
                    var notes = await db.Notes
                        .Where(n => n.RelativePath == path || EF.Functions.Like(n.RelativePath, below, "\\"))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    var removed = notes.Select(n => n.RelativePath).ToList();
                    if (removed.Count == 0)
                    {
                        continue;
                    }

                    db.Notes.RemoveRange(notes);
                    db.Links.RemoveRange(db.Links.Where(l => removed.Contains(l.SourceRelativePath)));
                    db.Tags.RemoveRange(db.Tags.Where(t => removed.Contains(t.NoteRelativePath)));
                    changed = true;
                }
            }

            if (changed)
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return changed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "增量索引失敗，改為完整索引");
            return null;
        }
        finally
        {
            _indexLock.Release();
        }
    }

    public Task IndexSingleNoteAsync(string relativePath, string content, CancellationToken cancellationToken = default) =>
        Task.Run(() => IndexSingleNoteCoreAsync(relativePath, content, cancellationToken), cancellationToken);

    private async Task IndexSingleNoteCoreAsync(string relativePath, string content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath) || IsExcludedPath(relativePath))
        {
            return;
        }

        await _indexLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var fullPath = _vaultService.GetFullPath(relativePath);
            var writeTicks = File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath).Ticks : DateTime.UtcNow.Ticks;

            await using var db = new VaultIndexDbContext(_currentDbPath);
            await EnsureDatabaseInitializedAsync(db, cancellationToken).ConfigureAwait(false);

            var existing = await db.Notes
                .FirstOrDefaultAsync(n => n.RelativePath == relativePath, cancellationToken)
                .ConfigureAwait(false);

            UpsertNoteInContext(db, relativePath, content, writeTicks, existing);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "單篇索引更新失敗：{Path}", relativePath);
        }
        finally
        {
            _indexLock.Release();
        }
    }

    public Task<List<NoteSummary>> GetAllNoteSummariesAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => GetAllNoteSummariesCoreAsync(cancellationToken), cancellationToken);

    private async Task<List<NoteSummary>> GetAllNoteSummariesCoreAsync(CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady)
        {
            return [];
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);
        var notes = await db.Notes.AsNoTracking()
            .OrderBy(n => n.NoteName)
            .Select(n => new { n.RelativePath, n.NoteName, n.Title, n.AliasesCsv })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return notes.Select(n => new NoteSummary(
            n.RelativePath,
            n.NoteName,
            string.IsNullOrEmpty(n.Title) ? n.NoteName : n.Title,
            string.IsNullOrWhiteSpace(n.AliasesCsv)
                ? []
                : n.AliasesCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToList();
    }

    public Task<NoteSummary?> GetNoteSummaryAsync(
        string relativePath,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetNoteSummaryCoreAsync(relativePath, cancellationToken), cancellationToken);

    private async Task<NoteSummary?> GetNoteSummaryCoreAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady || string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);
        var note = await db.Notes.AsNoTracking()
            .Where(n => n.RelativePath == relativePath)
            .Select(n => new { n.RelativePath, n.NoteName, n.Title, n.AliasesCsv })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (note is null)
        {
            return null;
        }

        return new NoteSummary(
            note.RelativePath,
            note.NoteName,
            string.IsNullOrEmpty(note.Title) ? note.NoteName : note.Title,
            string.IsNullOrWhiteSpace(note.AliasesCsv)
                ? []
                : note.AliasesCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    public Task<List<TagNode>> GetTagTreeAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => GetTagTreeCoreAsync(cancellationToken), cancellationToken);

    private async Task<List<TagNode>> GetTagTreeCoreAsync(CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady)
        {
            return [];
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);
        var allTags = await db.Tags.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);

        var roots = new List<TagNode>();

        foreach (var entry in allTags)
        {
            var segments = entry.Tag.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var currentLevel = roots;
            var accumulated = string.Empty;

            foreach (var segment in segments)
            {
                accumulated = string.IsNullOrEmpty(accumulated) ? segment : $"{accumulated}/{segment}";
                var existing = currentLevel.FirstOrDefault(n => n.Name.Equals(segment, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                {
                    existing = new TagNode
                    {
                        Name = segment,
                        FullTag = accumulated,
                    };
                    currentLevel.Add(existing);
                }

                if (!existing.NotePaths.Contains(entry.NoteRelativePath, StringComparer.OrdinalIgnoreCase))
                {
                    existing.NotePaths.Add(entry.NoteRelativePath);
                    existing.Count = existing.NotePaths.Count;
                }

                currentLevel = existing.Children;
            }
        }

        SortTagNodes(roots);
        return roots;
    }

    private async Task IndexBatchNotesAsync(
        IReadOnlyList<(string RelativePath, string UpdatedContent)> updates,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_currentDbPath) || updates.Count == 0)
        {
            return;
        }

        await _indexLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = new VaultIndexDbContext(_currentDbPath);
            await EnsureDatabaseInitializedAsync(db, cancellationToken).ConfigureAwait(false);

            var relPaths = updates.Select(u => u.RelativePath).ToList();
            var existingMap = (await db.Notes
                .Where(n => relPaths.Contains(n.RelativePath))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(n => n.RelativePath, StringComparer.OrdinalIgnoreCase);

            foreach (var (relPath, updatedContent) in updates)
            {
                var fullPath = _vaultService.GetFullPath(relPath);
                var writeTicks = File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath).Ticks : DateTime.UtcNow.Ticks;
                existingMap.TryGetValue(relPath, out var existing);
                UpsertNoteInContext(db, relPath, updatedContent, writeTicks, existing);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "批次更新索引失敗");
        }
        finally
        {
            _indexLock.Release();
        }
    }

    private async Task EnsureDatabaseInitializedAsync(VaultIndexDbContext db, CancellationToken cancellationToken)
    {
        if (string.Equals(_initializedDbPath, _currentDbPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var schemaVersion = await db.Database
            .SqlQuery<int>($"SELECT user_version AS Value FROM pragma_user_version")
            .FirstAsync(cancellationToken)
            .ConfigureAwait(false);

        if (schemaVersion == SchemaVersion)
        {
            await db.Database.ExecuteSqlRawAsync(
                "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;",
                cancellationToken).ConfigureAwait(false);
            _initializedDbPath = _currentDbPath;
            return;
        }

        await db.Database.ExecuteSqlRawAsync(
            "DROP TABLE IF EXISTS NotesFts; DROP TABLE IF EXISTS Links; DROP TABLE IF EXISTS Tags; DROP TABLE IF EXISTS Notes;",
            cancellationToken).ConfigureAwait(false);

        await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync(
            "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;",
            cancellationToken).ConfigureAwait(false);

        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE VIRTUAL TABLE IF NOT EXISTS NotesFts USING fts5(
                RelativePath UNINDEXED, NoteName, Title, Content,
                content='Notes', tokenize='trigram');
            CREATE TRIGGER IF NOT EXISTS Notes_fts_ai AFTER INSERT ON Notes BEGIN
                INSERT INTO NotesFts(rowid, RelativePath, NoteName, Title, Content)
                VALUES (new.Id, new.RelativePath, new.NoteName, new.Title, new.Content);
            END;
            CREATE TRIGGER IF NOT EXISTS Notes_fts_ad AFTER DELETE ON Notes BEGIN
                INSERT INTO NotesFts(NotesFts, rowid, RelativePath, NoteName, Title, Content)
                VALUES ('delete', old.Id, old.RelativePath, old.NoteName, old.Title, old.Content);
            END;
            CREATE TRIGGER IF NOT EXISTS Notes_fts_au AFTER UPDATE ON Notes BEGIN
                INSERT INTO NotesFts(NotesFts, rowid, RelativePath, NoteName, Title, Content)
                VALUES ('delete', old.Id, old.RelativePath, old.NoteName, old.Title, old.Content);
                INSERT INTO NotesFts(rowid, RelativePath, NoteName, Title, Content)
                VALUES (new.Id, new.RelativePath, new.NoteName, new.Title, new.Content);
            END;
            """,
            cancellationToken).ConfigureAwait(false);

        await db.Database.ExecuteSqlRawAsync(
            $"PRAGMA user_version={SchemaVersion};",
            cancellationToken).ConfigureAwait(false);

        await EnsureFtsBackfilledAsync(db, cancellationToken).ConfigureAwait(false);
        _initializedDbPath = _currentDbPath;
    }

    private static async Task EnsureFtsBackfilledAsync(VaultIndexDbContext db, CancellationToken cancellationToken)
    {
        var noteCount = await db.Notes.CountAsync(cancellationToken).ConfigureAwait(false);
        if (noteCount == 0)
        {
            return;
        }

        var ftsCount = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS Value FROM NotesFts")
            .FirstAsync(cancellationToken)
            .ConfigureAwait(false);

        if (ftsCount == 0)
        {
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO NotesFts(NotesFts) VALUES('rebuild');",
                cancellationToken).ConfigureAwait(false);
        }
    }

    private IndexedNoteEntity UpsertNoteInContext(
        VaultIndexDbContext db,
        string relativePath,
        string content,
        long writeTicks,
        IndexedNoteEntity? existing)
    {
        var noteName = Path.GetFileNameWithoutExtension(relativePath);
        var parsed = _parser.Parse(content, noteName);

        if (existing is null)
        {
            existing = new IndexedNoteEntity
            {
                RelativePath = relativePath,
                NoteName = noteName,
            };
            db.Notes.Add(existing);
        }
        else
        {
            // Only a known note can have old rows; looking them up for every new
            // note made the first index of a large vault quadratic.
            db.Links.RemoveRange(db.Links.Where(l => l.SourceRelativePath == relativePath));
            db.Tags.RemoveRange(db.Tags.Where(t => t.NoteRelativePath == relativePath));
        }

        existing.NoteName = noteName;
        existing.Title = parsed.Title;
        existing.AliasesCsv = string.Join('|', parsed.Aliases);
        existing.Content = content;
        existing.LastWriteTicksUtc = writeTicks;
        existing.WordCount = parsed.WordCount;
        existing.LineCount = parsed.LineCount;

        foreach (var link in parsed.OutgoingLinks)
        {
            db.Links.Add(new IndexedLinkEntity
            {
                SourceRelativePath = relativePath,
                SourceNoteName = noteName,
                TargetName = link.TargetName,
                HeadingAnchor = link.HeadingAnchor,
                DisplayAlias = link.DisplayAlias,
                LineNumber = link.LineNumber,
                ContextSnippet = link.ContextSnippet,
            });
        }

        foreach (var tag in parsed.Tags)
        {
            db.Tags.Add(new IndexedTagEntity
            {
                NoteRelativePath = relativePath,
                Tag = tag,
            });
        }

        return existing;
    }

    private static void SortTagNodes(List<TagNode> nodes)
    {
        nodes.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var node in nodes)
        {
            SortTagNodes(node.Children);
        }
    }

    private string ComputeDbPath(string vaultPath)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(vaultPath.ToLowerInvariant()));
        var hash = Convert.ToHexString(hashBytes)[..16];
        var baseDir = _customDbDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MDNotebook",
            "indexes");
        return Path.Combine(baseDir, $"vault-{hash}.db");
    }
}
