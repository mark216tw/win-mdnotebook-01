using Com.MdNotebook.Core.Data;
using Com.MdNotebook.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultIndexService
{
    public Task<GraphData> GetGlobalGraphAsync(
        bool includeOrphans = true,
        bool includeUnresolved = true,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetGlobalGraphCoreAsync(includeOrphans, includeUnresolved, tagFilter, folderFilter, cancellationToken), cancellationToken);

    private async Task<GraphData> GetGlobalGraphCoreAsync(
        bool includeOrphans = true,
        bool includeUnresolved = true,
        string? tagFilter = null,
        string? folderFilter = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady)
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
    public Task<List<string>?> GetNotesReferencingNameAsync(
        string noteName,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetNotesReferencingNameCoreAsync(noteName, cancellationToken), cancellationToken);

    private async Task<List<string>?> GetNotesReferencingNameCoreAsync(
        string noteName,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady || string.IsNullOrWhiteSpace(noteName))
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

    public Task<GraphData> GetLocalGraphAsync(
        string centerRelativePath,
        int depth = 1,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetLocalGraphCoreAsync(centerRelativePath, depth, cancellationToken), cancellationToken);

    private async Task<GraphData> GetLocalGraphCoreAsync(
        string centerRelativePath,
        int depth = 1,
        CancellationToken cancellationToken = default)
    {
        if (!IsIndexReady || string.IsNullOrWhiteSpace(centerRelativePath))
        {
            return new GraphData();
        }

        await using var db = new VaultIndexDbContext(_currentDbPath);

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
}
