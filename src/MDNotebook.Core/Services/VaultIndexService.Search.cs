using System.Text.RegularExpressions;
using Com.MdNotebook.Core.Data;
using Com.MdNotebook.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultIndexService
{
    public Task<List<BacklinkItem>> GetBacklinksAsync(
        string targetRelativePath,
        bool includeUnlinkedMentions = true,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetBacklinksCoreAsync(targetRelativePath, includeUnlinkedMentions, cancellationToken), cancellationToken);

    private async Task<List<BacklinkItem>> GetBacklinksCoreAsync(
        string targetRelativePath,
        bool includeUnlinkedMentions = true,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady)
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
            var wikiPrefix = $"[[{targetName}";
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

                var lineNumber = 0;
                foreach (var lineSpan in note.Content.AsSpan().EnumerateLines())
                {
                    lineNumber++;
                    if (lineSpan.Contains(targetName, StringComparison.OrdinalIgnoreCase) &&
                        !lineSpan.Contains(wikiPrefix, StringComparison.OrdinalIgnoreCase) &&
                        !linkedSources.Contains($"{note.RelativePath}:{lineNumber}"))
                    {
                        var trimmed = lineSpan.Trim();
                        var snippet = trimmed.Length > 180
                            ? string.Concat(trimmed[..180], "…")
                            : trimmed.ToString();

                        results.Add(new BacklinkItem(
                            note.RelativePath,
                            note.NoteName,
                            lineNumber,
                            snippet,
                            IsUnlinkedMention: true));
                        break;
                    }
                }
            }
        }

        return results;
    }

    public Task<List<NoteLink>> GetOutgoingLinksAsync(string sourceRelativePath, CancellationToken cancellationToken = default) =>
        Task.Run(() => GetOutgoingLinksCoreAsync(sourceRelativePath, cancellationToken), cancellationToken);

    private async Task<List<NoteLink>> GetOutgoingLinksCoreAsync(string sourceRelativePath, CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady)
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

    public Task<List<SearchResultItem>> SearchAsync(
        string query,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => SearchCoreAsync(query, useRegex, caseSensitive, tagFilter, folderFilter, cancellationToken), cancellationToken);

    private async Task<List<SearchResultItem>> SearchCoreAsync(
        string query,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady)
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
            var lineNumber = 0;
            foreach (var lineSpan in note.Content.AsSpan().EnumerateLines())
            {
                lineNumber++;
                var trimmedStart = lineSpan.TrimStart();
                var leadingTrim = lineSpan.Length - trimmedStart.Length;
                var rawIndex = -1;
                var rawLength = 0;

                if (regex is not null)
                {
                    var lineStr = lineSpan.ToString();
                    var m = regex.Match(lineStr);
                    if (m.Success)
                    {
                        rawIndex = m.Index;
                        rawLength = m.Length;
                    }
                }
                else
                {
                    rawIndex = lineSpan.IndexOf(query, comparison);
                    rawLength = query.Length;
                }

                if (rawIndex >= 0)
                {
                    var display = lineSpan.Trim().ToString();
                    var displayStart = Math.Clamp(rawIndex - leadingTrim, 0, display.Length);
                    var displayLength = Math.Clamp(rawLength, 0, display.Length - displayStart);
                    matchedLines.Add(new SearchMatchLine(lineNumber, display, displayStart, displayLength));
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

    public Task<(int FileCount, int OccurrenceCount)> CountOccurrencesAsync(
        string query,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => CountOccurrencesCoreAsync(query, useRegex, caseSensitive, tagFilter, folderFilter, cancellationToken), cancellationToken);

    private async Task<(int FileCount, int OccurrenceCount)> CountOccurrencesCoreAsync(
        string query,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady || string.IsNullOrEmpty(query))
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

    public Task<BatchReplaceResult> ReplaceInVaultAsync(
        string query,
        string replacement,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => ReplaceInVaultCoreAsync(query, replacement, useRegex, caseSensitive, tagFilter, folderFilter, cancellationToken), cancellationToken);

    private async Task<BatchReplaceResult> ReplaceInVaultCoreAsync(
        string query,
        string replacement,
        bool useRegex = false,
        bool caseSensitive = false,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        var result = new BatchReplaceResult();
        if (!IsIndexReady || string.IsNullOrEmpty(query))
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
            var content = await _vaultService.ReadNoteAsync(note.RelativePath, cancellationToken).ConfigureAwait(false);
            var matches = regex.Matches(content);
            if (matches.Count == 0)
            {
                continue;
            }

            var updated = useRegex
                ? regex.Replace(content, replacement)
                : regex.Replace(content, _ => replacement);

            if (!string.Equals(content, updated, StringComparison.Ordinal))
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
            // Push tag filtering into a correlated SQL EXISTS subquery to avoid
            // materialising large IN (...) parameter lists.
            queryable = queryable.Where(n =>
                db.Tags.Any(t =>
                    t.NoteRelativePath == n.RelativePath &&
                    (t.Tag == normalizedTag || EF.Functions.Like(t.Tag, tagPrefixPattern, "\\"))));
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

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("%", "\\%", StringComparison.Ordinal)
             .Replace("_", "\\_", StringComparison.Ordinal);
}
