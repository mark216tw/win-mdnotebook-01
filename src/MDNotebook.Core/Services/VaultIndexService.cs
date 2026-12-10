using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Com.MdNotebook.Core.Data;
using Com.MdNotebook.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Core.Services;

public sealed class VaultIndexService
{
    // Bump this whenever the index schema changes. A mismatch safely rebuilds the
    // index from the vault files, so no migration logic is required.
    private const int SchemaVersion = 2;

    private readonly VaultService _vaultService;
    private readonly MarkdownParserService _parser;
    private readonly ILogger<VaultIndexService> _logger;
    private readonly string? _customDbDirectory;
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private string? _currentDbPath;
    private string? _initializedDbPath;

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

    public async Task InitializeAndIndexVaultAsync(CancellationToken cancellationToken = default)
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
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Only load the lightweight columns needed for change detection; the
            // full content of every note must not be materialised just to compare
            // timestamps.
            var existingIndex = await db.Notes.AsNoTracking()
                .Select(n => new { n.RelativePath, n.LastWriteTicksUtc })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var existingMap = existingIndex.ToDictionary(n => n.RelativePath, StringComparer.OrdinalIgnoreCase);

            // Remove deleted notes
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

            // Load full entities only for the notes that actually changed.
            var changedPaths = new List<string>();
            foreach (var relPath in diskPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullPath = _vaultService.GetFullPath(relPath);
                var writeTicks = File.GetLastWriteTimeUtc(fullPath).Ticks;

                if (existingMap.TryGetValue(relPath, out var existing) && existing.LastWriteTicksUtc == writeTicks)
                {
                    continue;
                }

                changedPaths.Add(relPath);
            }

            var changedEntities = changedPaths.Count == 0
                ? new Dictionary<string, IndexedNoteEntity>(StringComparer.OrdinalIgnoreCase)
                : (await db.Notes
                    .Where(n => changedPaths.Contains(n.RelativePath))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                    .ToDictionary(n => n.RelativePath, StringComparer.OrdinalIgnoreCase);

            foreach (var relPath in changedPaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fullPath = _vaultService.GetFullPath(relPath);
                var writeTicks = File.GetLastWriteTimeUtc(fullPath).Ticks;
                var content = await _vaultService.ReadNoteAsync(relPath, cancellationToken).ConfigureAwait(false);
                changedEntities.TryGetValue(relPath, out var existing);
                UpsertNoteInContext(db, relPath, content, writeTicks, existing);
            }

            // Triggers keep NotesFts in sync with Notes, so no manual FTS writes
            // are required here.
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            await EnsureFtsBackfilledAsync(db, cancellationToken).ConfigureAwait(false);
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

    public async Task IndexSingleNoteAsync(string relativePath, string content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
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

    public async Task<List<NoteSummary>> GetAllNoteSummariesAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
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

    public async Task<NoteSummary?> GetNoteSummaryAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath) || string.IsNullOrWhiteSpace(relativePath))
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

    public async Task<List<BacklinkItem>> GetBacklinksAsync(
        string targetRelativePath,
        bool includeUnlinkedMentions = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
        {
            return [];
        }

        var targetName = Path.GetFileNameWithoutExtension(targetRelativePath);
        var targetPathNoExt = targetRelativePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            ? targetRelativePath[..^3]
            : targetRelativePath;

        await using var db = new VaultIndexDbContext(_currentDbPath);
        var matchedLinks = await db.Links.AsNoTracking()
            .Where(l => l.SourceRelativePath != targetRelativePath &&
                        (l.TargetName == targetName ||
                         l.TargetName == targetPathNoExt))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var results = new List<BacklinkItem>(matchedLinks.Count);
        var linkedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var link in matchedLinks)
        {
            results.Add(new BacklinkItem(
                link.SourceRelativePath,
                link.SourceNoteName,
                link.LineNumber,
                link.ContextSnippet,
                IsUnlinkedMention: false));
            linkedSources.Add($"{link.SourceRelativePath}:{link.LineNumber}");
        }

        if (includeUnlinkedMentions && targetName.Length >= 2)
        {
            var candidateNotes = await QueryNotesContainingTextAsync(db, targetName, excludeRelativePath: targetRelativePath, cancellationToken)
                .ConfigureAwait(false);
            foreach (var note in candidateNotes)
            {
                if (string.Equals(note.RelativePath, targetRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!note.Content.Contains(targetName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var lines = note.Content.Replace("\r\n", "\n").Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (line.Contains(targetName, StringComparison.OrdinalIgnoreCase) &&
                        !line.Contains($"[[{targetName}", StringComparison.OrdinalIgnoreCase) &&
                        !linkedSources.Contains($"{note.RelativePath}:{i + 1}"))
                    {
                        var snippet = line.Trim();
                        if (snippet.Length > 180)
                        {
                            snippet = snippet[..180] + "…";
                        }

                        results.Add(new BacklinkItem(
                            note.RelativePath,
                            note.NoteName,
                            i + 1,
                            snippet,
                            IsUnlinkedMention: true));
                        break;
                    }
                }
            }
        }

        return results;
    }

    public async Task<List<NoteLink>> GetOutgoingLinksAsync(string sourceRelativePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
        {
            return [];
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);
        var links = await db.Links.AsNoTracking()
            .Where(l => l.SourceRelativePath == sourceRelativePath)
            .OrderBy(l => l.LineNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return links.Select(l => new NoteLink(
            $"[[{l.TargetName}]]",
            l.TargetName,
            l.HeadingAnchor,
            l.DisplayAlias,
            l.LineNumber,
            l.ContextSnippet)).ToList();
    }

    public async Task<List<SearchResultItem>> SearchAsync(
        string query,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(tagFilter))
        {
            return [];
        }

        Regex? regex = null;
        if (useRegex && !string.IsNullOrWhiteSpace(query))
        {
            var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
            regex = new Regex(query, options, TimeSpan.FromSeconds(1));
        }

        var notes = await GetFilteredNotesAsync(
            tagFilter,
            folderFilter,
            plainTextQuery: useRegex ? null : query,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var results = new List<SearchResultItem>();

        foreach (var note in notes)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                results.Add(new SearchResultItem
                {
                    RelativePath = note.RelativePath,
                    NoteName = note.NoteName,
                    Matches = [new SearchMatchLine(1, note.Title, 0, 0)],
                });
                continue;
            }

            var matchedLines = new List<SearchMatchLine>();
            var lines = note.Content.Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var display = line.Trim();
                var leadingTrim = line.Length - line.TrimStart().Length;
                var rawIndex = -1;
                var rawLength = 0;
                if (regex is not null)
                {
                    var m = regex.Match(line);
                    if (m.Success)
                    {
                        rawIndex = m.Index;
                        rawLength = m.Length;
                    }
                }
                else
                {
                    rawIndex = line.IndexOf(query, comparison);
                    rawLength = query.Length;
                }

                if (rawIndex >= 0)
                {
                    var displayStart = Math.Clamp(rawIndex - leadingTrim, 0, display.Length);
                    var displayLength = Math.Clamp(rawLength, 0, display.Length - displayStart);
                    matchedLines.Add(new SearchMatchLine(i + 1, display, displayStart, displayLength));
                }

                if (matchedLines.Count >= 10)
                {
                    break;
                }
            }

            if (matchedLines.Count == 0 && note.NoteName.Contains(query, comparison))
            {
                matchedLines.Add(new SearchMatchLine(1, string.IsNullOrEmpty(note.Title) ? note.NoteName : note.Title, 0, 0));
            }

            if (matchedLines.Count > 0)
            {
                results.Add(new SearchResultItem
                {
                    RelativePath = note.RelativePath,
                    NoteName = note.NoteName,
                    Matches = matchedLines,
                });
            }
        }

        return results.OrderByDescending(r => r.Matches.Count).ThenBy(r => r.NoteName).ToList();
    }

    public async Task<(int FileCount, int OccurrenceCount)> CountOccurrencesAsync(
        string query,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath) || string.IsNullOrEmpty(query))
        {
            return (0, 0);
        }

        var regex = BuildSearchRegex(query, useRegex, caseSensitive);
        var notes = await GetFilteredNotesAsync(
            tagFilter,
            folderFilter,
            plainTextQuery: useRegex ? null : query,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var fileCount = 0;
        var totalOccurrences = 0;
        foreach (var note in notes)
        {
            var count = regex.Matches(note.Content).Count;
            if (count > 0)
            {
                fileCount++;
                totalOccurrences += count;
            }
        }

        return (fileCount, totalOccurrences);
    }

    public async Task<BatchReplaceResult> ReplaceInVaultAsync(
        string query,
        string replacement,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        var result = new BatchReplaceResult();
        if (string.IsNullOrEmpty(_currentDbPath) || string.IsNullOrEmpty(query))
        {
            return result;
        }

        var regex = BuildSearchRegex(query, useRegex, caseSensitive);
        var notes = await GetFilteredNotesAsync(
            tagFilter,
            folderFilter,
            plainTextQuery: useRegex ? null : query,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var modifiedFiles = new List<(string RelativePath, string UpdatedContent)>();
        foreach (var note in notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var matches = regex.Matches(note.Content);
            if (matches.Count == 0)
            {
                continue;
            }

            var updated = useRegex
                ? regex.Replace(note.Content, replacement)
                : regex.Replace(note.Content, _ => replacement);

            if (!string.Equals(note.Content, updated, StringComparison.Ordinal))
            {
                await _vaultService.SaveNoteAsync(note.RelativePath, updated, cancellationToken).ConfigureAwait(false);
                modifiedFiles.Add((note.RelativePath, updated));
                result.ModifiedFileCount++;
                result.TotalReplacementCount += matches.Count;
                result.UpdatedContents[note.RelativePath] = updated;
            }
        }

        if (modifiedFiles.Count > 0)
        {
            await IndexBatchNotesAsync(modifiedFiles, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private static Regex BuildSearchRegex(string query, bool useRegex, bool caseSensitive)
    {
        var pattern = useRegex ? query : Regex.Escape(query);
        var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        return new Regex(pattern, options, TimeSpan.FromSeconds(2));
    }

    private async Task<List<IndexedNoteEntity>> GetFilteredNotesAsync(
        string? tagFilter,
        string? folderFilter,
        string? plainTextQuery = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = new VaultIndexDbContext(_currentDbPath!);
        IQueryable<IndexedNoteEntity> queryable = db.Notes.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(tagFilter))
        {
            var normalizedTag = tagFilter.Trim().TrimStart('#');
            var tagPrefixPattern = EscapeLikePattern(normalizedTag) + "/%";
            var allowedPaths = await db.Tags.AsNoTracking()
                .Where(t => t.Tag == normalizedTag ||
                            EF.Functions.Like(t.Tag, tagPrefixPattern, "\\"))
                .Select(t => t.NoteRelativePath)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (allowedPaths.Count == 0)
            {
                return [];
            }

            queryable = queryable.Where(n => allowedPaths.Contains(n.RelativePath));
        }

        if (!string.IsNullOrWhiteSpace(folderFilter))
        {
            var prefixPattern = EscapeLikePattern(folderFilter.Trim('/')) + "%";
            queryable = queryable.Where(n => EF.Functions.Like(n.RelativePath, prefixPattern, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(plainTextQuery))
        {
            var candidatePaths = await TryQueryFtsRelativePathsAsync(db, plainTextQuery, cancellationToken)
                .ConfigureAwait(false);
            if (candidatePaths is not null)
            {
                if (candidatePaths.Count == 0)
                {
                    return [];
                }

                queryable = queryable.Where(n => candidatePaths.Contains(n.RelativePath));
            }
            else
            {
                var likePattern = "%" + EscapeLikePattern(plainTextQuery) + "%";
                queryable = queryable.Where(n =>
                    EF.Functions.Like(n.Content, likePattern, "\\") ||
                    EF.Functions.Like(n.NoteName, likePattern, "\\"));
            }
        }

        return await queryable.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<IndexedNoteEntity>> QueryNotesContainingTextAsync(
        VaultIndexDbContext db,
        string text,
        string? excludeRelativePath,
        CancellationToken cancellationToken)
    {
        IQueryable<IndexedNoteEntity> queryable = db.Notes.AsNoTracking();
        if (!string.IsNullOrEmpty(excludeRelativePath))
        {
            queryable = queryable.Where(n => n.RelativePath != excludeRelativePath);
        }

        var candidatePaths = await TryQueryFtsRelativePathsAsync(db, text, cancellationToken).ConfigureAwait(false);
        if (candidatePaths is not null)
        {
            if (candidatePaths.Count == 0)
            {
                return [];
            }

            queryable = queryable.Where(n => candidatePaths.Contains(n.RelativePath));
        }
        else
        {
            var likePattern = "%" + EscapeLikePattern(text) + "%";
            queryable = queryable.Where(n => EF.Functions.Like(n.Content, likePattern, "\\"));
        }

        return await queryable.ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<string>?> TryQueryFtsRelativePathsAsync(
        VaultIndexDbContext db,
        string text,
        CancellationToken cancellationToken)
    {
        // SQLite FTS5 trigram tokenizer requires at least 3 characters
        if (text.Length < 3)
        {
            return null;
        }

        try
        {
            var ftsPhrase = "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            return await db.Database
                .SqlQuery<string>($"SELECT RelativePath AS Value FROM NotesFts WHERE NotesFts MATCH {ftsPhrase}")
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "FTS5 查詢回退至 LIKE：{Query}", text);
            return null;
        }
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

        // Detect an incompatible/older index schema. The index is fully derived
        // from vault files, so rebuilding it is safe and cheap relative to the
        // cost of supporting migrations.
        var schemaVersion = await db.Database
            .SqlQuery<int>($"SELECT user_version AS Value FROM pragma_user_version")
            .FirstAsync(cancellationToken)
            .ConfigureAwait(false);

        if (schemaVersion != SchemaVersion)
        {
            await db.Database.ExecuteSqlRawAsync(
                "DROP TABLE IF EXISTS NotesFts; DROP TABLE IF EXISTS Links; DROP TABLE IF EXISTS Tags; DROP TABLE IF EXISTS Notes;",
                cancellationToken).ConfigureAwait(false);
        }

        await db.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync(
            "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;",
            cancellationToken).ConfigureAwait(false);

        // NotesFts mirrors the Notes table (external content) and is maintained by
        // triggers, avoiding a duplicated copy of every note's full content.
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

        if (schemaVersion != SchemaVersion)
        {
            await db.Database.ExecuteSqlRawAsync(
                $"PRAGMA user_version={SchemaVersion};",
                cancellationToken).ConfigureAwait(false);
        }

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

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("%", "\\%", StringComparison.Ordinal)
             .Replace("_", "\\_", StringComparison.Ordinal);

    public async Task<List<TagNode>> GetTagTreeAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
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

    public async Task<GraphData> GetGlobalGraphAsync(
        bool includeOrphans = true,
        bool includeUnresolved = true,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath))
        {
            return new GraphData();
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);
        var notes = await db.Notes.AsNoTracking()
            .Select(n => new { n.RelativePath, n.NoteName })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var links = await db.Links.AsNoTracking()
            .Select(l => new { l.SourceRelativePath, l.TargetName })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var tags = await db.Tags.AsNoTracking()
            .Select(t => new { t.NoteRelativePath, t.Tag })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var tagsByNote = tags.GroupBy(t => t.NoteRelativePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Tag).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(tagFilter))
        {
            var cleaned = tagFilter.Trim().TrimStart('#');
            notes = notes.Where(n =>
                tagsByNote.TryGetValue(n.RelativePath, out var noteTags) &&
                noteTags.Any(t => t.Equals(cleaned, StringComparison.OrdinalIgnoreCase) ||
                                  t.StartsWith(cleaned + "/", StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(folderFilter))
        {
            var prefix = folderFilter.Trim().Trim('/').Replace('\\', '/') + "/";
            notes = notes.Where(n => n.RelativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var notePathSet = notes.Select(n => n.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notePathByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes)
        {
            notePathByName.TryAdd(note.NoteName, note.RelativePath);
        }

        var edgeSet = new HashSet<(string Source, string Target)>();
        var unresolvedNodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var degreeMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var link in links)
        {
            if (!notePathSet.Contains(link.SourceRelativePath))
            {
                continue;
            }

            string targetId;
            if (notePathByName.TryGetValue(link.TargetName, out var targetByName))
            {
                targetId = targetByName;
            }
            else if (notePathSet.TryGetValue(link.TargetName + ".md", out var targetByRel))
            {
                targetId = targetByRel;
            }
            else if (includeUnresolved)
            {
                targetId = $"unresolved:{link.TargetName.ToLowerInvariant()}";
                unresolvedNodes.TryAdd(targetId, link.TargetName);
            }
            else
            {
                continue;
            }

            if (string.Equals(link.SourceRelativePath, targetId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (edgeSet.Add((link.SourceRelativePath, targetId)))
            {
                degreeMap[link.SourceRelativePath] = degreeMap.GetValueOrDefault(link.SourceRelativePath) + 1;
                degreeMap[targetId] = degreeMap.GetValueOrDefault(targetId) + 1;
            }
        }

        var graphNodes = new List<GraphNode>();
        foreach (var note in notes)
        {
            var degree = degreeMap.GetValueOrDefault(note.RelativePath);
            if (!includeOrphans && degree == 0)
            {
                continue;
            }

            var noteTags = tagsByNote.GetValueOrDefault(note.RelativePath) ?? [];
            graphNodes.Add(new GraphNode(note.RelativePath, note.NoteName, note.RelativePath, true, degree, noteTags));
        }

        foreach (var (id, label) in unresolvedNodes)
        {
            var degree = degreeMap.GetValueOrDefault(id);
            graphNodes.Add(new GraphNode(id, label, null, false, degree, []));
        }

        var includedIds = graphNodes.Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var graphEdges = edgeSet
            .Where(e => includedIds.Contains(e.Source) && includedIds.Contains(e.Target))
            .Select(e => new GraphEdge(e.Source, e.Target))
            .ToList();

        return new GraphData { Nodes = graphNodes, Edges = graphEdges };
    }

    /// <summary>
    /// Returns the notes that contain a wiki-link pointing at <paramref name="noteName"/>.
    /// Returns <c>null</c> when the index is unavailable (callers should fall back to a full scan).
    /// </summary>
    public async Task<List<string>?> GetNotesReferencingNameAsync(
        string noteName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath) || string.IsNullOrWhiteSpace(noteName))
        {
            return null;
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);
        return await db.Links.AsNoTracking()
            .Where(l => l.TargetName == noteName)
            .Select(l => l.SourceRelativePath)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<GraphData> GetLocalGraphAsync(
        string centerRelativePath,
        int depth = 1,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_currentDbPath) || string.IsNullOrWhiteSpace(centerRelativePath))
        {
            return new GraphData();
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);

        // A lightweight note name/path map is all that is needed to resolve link
        // targets; the previous implementation materialised every note, link and
        // tag by building the whole global graph first.
        var notePairs = await db.Notes.AsNoTracking()
            .Select(n => new { n.RelativePath, n.NoteName })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var noteNameByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pathByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pathByRelNoExt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in notePairs)
        {
            noteNameByPath[note.RelativePath] = note.NoteName;
            pathByName.TryAdd(note.NoteName, note.RelativePath);
            var relNoExt = note.RelativePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                ? note.RelativePath[..^3]
                : note.RelativePath;
            pathByRelNoExt.TryAdd(relNoExt, note.RelativePath);
        }

        if (!noteNameByPath.ContainsKey(centerRelativePath))
        {
            return new GraphData();
        }

        var edgeSet = new HashSet<(string Source, string Target)>();
        var visitedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { centerRelativePath };
        var frontierPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { centerRelativePath };
        var unresolvedNodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string ResolveTarget(string targetName)
        {
            var bareName = Path.GetFileNameWithoutExtension(targetName);
            if (pathByName.TryGetValue(bareName, out var resolved))
            {
                return resolved;
            }

            if (pathByRelNoExt.TryGetValue(targetName, out resolved))
            {
                return resolved;
            }

            var id = $"unresolved:{targetName.ToLowerInvariant()}";
            unresolvedNodes.TryAdd(id, targetName);
            return id;
        }

        var maxDepth = Math.Clamp(depth, 1, 3);
        for (var step = 0; step < maxDepth && frontierPaths.Count > 0; step++)
        {
            var frontierNames = frontierPaths
                .Select(p => noteNameByPath.GetValueOrDefault(p))
                .Where(n => !string.IsNullOrEmpty(n))
                .Select(n => n!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Link targets may be written either as a bare note name or as a
            // relative path without the .md extension.
            var frontierRelNoExt = frontierPaths
                .Select(p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? p[..^3] : p)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var outgoing = await db.Links.AsNoTracking()
                .Where(l => frontierPaths.Contains(l.SourceRelativePath))
                .Select(l => new { l.SourceRelativePath, l.TargetName })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var incoming = frontierNames.Count == 0 && frontierRelNoExt.Count == 0
                ? []
                : await db.Links.AsNoTracking()
                    .Where(l => frontierNames.Contains(l.TargetName) || frontierRelNoExt.Contains(l.TargetName))
                    .Select(l => new { l.SourceRelativePath, l.TargetName })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

            var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var link in outgoing)
            {
                if (!noteNameByPath.ContainsKey(link.SourceRelativePath))
                {
                    continue;
                }

                var targetId = ResolveTarget(link.TargetName);
                if (string.Equals(link.SourceRelativePath, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (edgeSet.Add((link.SourceRelativePath, targetId)) &&
                    noteNameByPath.ContainsKey(targetId) &&
                    visitedPaths.Add(targetId))
                {
                    next.Add(targetId);
                }
            }

            foreach (var link in incoming)
            {
                var targetId = frontierPaths.FirstOrDefault(p =>
                {
                    var relNoExt = p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? p[..^3] : p;
                    return string.Equals(noteNameByPath.GetValueOrDefault(p), link.TargetName, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(relNoExt, link.TargetName, StringComparison.OrdinalIgnoreCase);
                });
                if (targetId is null || !noteNameByPath.ContainsKey(link.SourceRelativePath))
                {
                    continue;
                }

                if (string.Equals(link.SourceRelativePath, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (edgeSet.Add((link.SourceRelativePath, targetId)) && visitedPaths.Add(link.SourceRelativePath))
                {
                    next.Add(link.SourceRelativePath);
                }
            }

            frontierPaths = next;
        }

        var degreeMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (source, target) in edgeSet)
        {
            degreeMap[source] = degreeMap.GetValueOrDefault(source) + 1;
            degreeMap[target] = degreeMap.GetValueOrDefault(target) + 1;
        }

        var unresolvedInUse = unresolvedNodes.Keys
            .Where(degreeMap.ContainsKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var tagsByNote = (await db.Tags.AsNoTracking()
            .Where(t => visitedPaths.Contains(t.NoteRelativePath))
            .Select(t => new { t.NoteRelativePath, t.Tag })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .GroupBy(t => t.NoteRelativePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g.Select(x => x.Tag).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var nodes = new List<GraphNode>(visitedPaths.Count + unresolvedInUse.Count);
        foreach (var path in visitedPaths)
        {
            nodes.Add(new GraphNode(
                path,
                noteNameByPath[path],
                path,
                true,
                degreeMap.GetValueOrDefault(path),
                tagsByNote.GetValueOrDefault(path) ?? []));
        }

        foreach (var id in unresolvedInUse)
        {
            nodes.Add(new GraphNode(id, unresolvedNodes[id], null, false, degreeMap.GetValueOrDefault(id), []));
        }

        var includedIds = new HashSet<string>(visitedPaths, StringComparer.OrdinalIgnoreCase);
        includedIds.UnionWith(unresolvedInUse);

        var edges = edgeSet
            .Where(e => includedIds.Contains(e.Source) && includedIds.Contains(e.Target))
            .Select(e => new GraphEdge(e.Source, e.Target))
            .ToList();

        return new GraphData { Nodes = nodes, Edges = edges };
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

        existing.NoteName = noteName;
        existing.Title = parsed.Title;
        existing.AliasesCsv = string.Join('|', parsed.Aliases);
        existing.Content = content;
        existing.LastWriteTicksUtc = writeTicks;
        existing.WordCount = parsed.WordCount;
        existing.LineCount = parsed.LineCount;

        // Replace outgoing links and tags for this note
        var oldLinks = db.Links.Where(l => l.SourceRelativePath == relativePath);
        db.Links.RemoveRange(oldLinks);

        var oldTags = db.Tags.Where(t => t.NoteRelativePath == relativePath);
        db.Tags.RemoveRange(oldTags);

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
