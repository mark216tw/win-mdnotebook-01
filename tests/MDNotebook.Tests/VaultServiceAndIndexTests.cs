using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class VaultServiceAndIndexTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _vaultDir;
    private readonly string _dbDir;

    public VaultServiceAndIndexTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mdnotebook-test-{Guid.NewGuid():N}");
        _vaultDir = Path.Combine(_tempRoot, "vault");
        _dbDir = Path.Combine(_tempRoot, "db");
        Directory.CreateDirectory(_vaultDir);
        Directory.CreateDirectory(_dbDir);
    }

    [Fact]
    public async Task RenameNote_AutomaticallyUpdatesWikiLinksAcrossVault()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("A.md", "# A\n連結到 [[B]] 與 [[B|別名B]]");
        await vault.SaveNoteAsync("B.md", "# B\n這是 B");

        var newRel = await vault.RenameItemAsync("B.md", "BRenamed");
        var updatedA = await vault.ReadNoteAsync("A.md");

        Assert.Equal("BRenamed.md", newRel);
        Assert.Contains("[[BRenamed]]", updatedA);
        Assert.Contains("[[BRenamed|別名B]]", updatedA);
    }

    [Fact]
    public async Task IndexVault_SupportsBacklinksSearchTagsAndGraph()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("Index.md", "# Index\n參考 [[專案計畫]] 與 [[尚未建立]] #工作/計畫");
        await vault.SaveNoteAsync("專案計畫.md", "# 專案計畫\n這裡也有提到 Index 但沒加括號 #工作/執行");
        await vault.SaveNoteAsync("孤立筆記.md", "# 孤立筆記\n無任何連結");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();

        var backlinks = await index.GetBacklinksAsync("專案計畫.md");
        Assert.Single(backlinks);
        Assert.Equal("Index", backlinks[0].SourceNoteName);
        Assert.False(backlinks[0].IsUnlinkedMention);

        var indexBacklinks = await index.GetBacklinksAsync("Index.md", includeUnlinkedMentions: true);
        Assert.Contains(indexBacklinks, b => b.IsUnlinkedMention && b.SourceNoteName == "專案計畫");

        var search = await index.SearchAsync("尚未建立");
        Assert.Single(search);
        Assert.Equal("Index.md", search[0].RelativePath);

        var tagTree = await index.GetTagTreeAsync();
        Assert.Single(tagTree);
        Assert.Equal("工作", tagTree[0].Name);
        Assert.Equal(2, tagTree[0].Count);
        Assert.Equal(2, tagTree[0].Children.Count);

        var graphWithoutOrphans = await index.GetGlobalGraphAsync(includeOrphans: false, includeUnresolved: true);
        Assert.DoesNotContain(graphWithoutOrphans.Nodes, n => n.Label == "孤立筆記");
        Assert.Contains(graphWithoutOrphans.Nodes, n => n.Label == "尚未建立" && !n.IsResolved);
        Assert.Equal(2, graphWithoutOrphans.Edges.Count);
    }

    [Fact]
    public async Task MoveItem_MovesFileAndFolderAndRejectsInvalidTarget()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("note.md", "# Note");
        vault.CreateFolder("Target");
        vault.CreateFolder("Parent");
        vault.CreateFolder("Child", "Parent");

        var movedFile = vault.MoveItem("note.md", "Target");
        Assert.Equal("Target/note.md", movedFile);
        Assert.True(File.Exists(vault.GetFullPath("Target/note.md")));

        // Prevent moving a folder into its own descendant
        Assert.Throws<InvalidOperationException>(() => vault.MoveItem("Parent", "Parent/Child"));
    }

    [Fact]
    public async Task BatchReplace_ReplacesOccurrencesAcrossVaultAndRespectsTagFilter()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("One.md", "# One\n舊名稱 出現兩次：舊名稱 #工作");
        await vault.SaveNoteAsync("Two.md", "# Two\n舊名稱 在其他標籤 #個人");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();

        var (files, count) = await index.CountOccurrencesAsync("舊名稱", tagFilter: "工作");
        Assert.Equal(1, files);
        Assert.Equal(2, count);

        var result = await index.ReplaceInVaultAsync("舊名稱", "新名稱", tagFilter: "工作");
        Assert.Equal(1, result.ModifiedFileCount);
        Assert.Equal(2, result.TotalReplacementCount);

        var oneContent = await vault.ReadNoteAsync("One.md");
        var twoContent = await vault.ReadNoteAsync("Two.md");
        Assert.DoesNotContain("舊名稱", oneContent);
        Assert.Contains("新名稱", oneContent);
        Assert.Contains("舊名稱", twoContent);
    }

    [Fact]
    public async Task FindOrphanAttachments_DetectsUnreferencedFilesAndDeletesThem()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        var usedPath = await vault.SaveAttachmentAsync([1, 2, 3], "png", "attachments");
        var orphanPath = await vault.SaveAttachmentAsync([4, 5, 6, 7], "png", "attachments");
        await vault.SaveNoteAsync("Doc.md", $"# Doc\n![]({usedPath})");

        var orphans = await vault.FindOrphanAttachmentsAsync("attachments");
        Assert.Single(orphans);
        Assert.Equal(orphanPath, orphans[0].RelativePath);

        var deletedCount = vault.DeleteAttachments([orphanPath]);
        Assert.Equal(1, deletedCount);
        Assert.False(File.Exists(vault.GetFullPath(orphanPath)));
        Assert.True(File.Exists(vault.GetFullPath(usedPath)));
    }

    [Fact]
    public void SettingsService_BookmarksToggleAndUpdatePaths()
    {
        var settingsPath = Path.Combine(_tempRoot, "settings.json");
        var settings = new SettingsService(NullLogger<SettingsService>.Instance, settingsPath);

        Assert.False(settings.IsBookmarked(_vaultDir, "Notes/A.md"));
        Assert.True(settings.ToggleBookmark(_vaultDir, "Notes/A.md"));
        Assert.True(settings.IsBookmarked(_vaultDir, "Notes/A.md"));

        settings.UpdateBookmarkPaths(_vaultDir, "Notes/A.md", "Archive/A.md");
        Assert.False(settings.IsBookmarked(_vaultDir, "Notes/A.md"));
        Assert.True(settings.IsBookmarked(_vaultDir, "Archive/A.md"));

        settings.UpdateBookmarkPaths(_vaultDir, "Archive", null);
        Assert.Empty(settings.GetBookmarks(_vaultDir));
    }

    [Fact]
    public void VaultService_GetFullPath_BlocksSiblingPrefixTraversal()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        var vaultFolderName = Path.GetFileName(_vaultDir);
        Assert.Throws<InvalidOperationException>(() => vault.GetFullPath($"../{vaultFolderName}2/secret.md"));
        Assert.Throws<InvalidOperationException>(() => vault.GetFullPath("../outside.md"));

        var valid = vault.GetFullPath("Notes/Inside.md");
        Assert.StartsWith(_vaultDir + Path.DirectorySeparatorChar, valid, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VaultIndexService_Fts5AndShortQuerySearch_MatchesCjkAndAscii()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("FtsNote.md", "# 知識庫效能優化\n\n使用 SQLite FTS5 trigram 支援繁體中文與英文子字串搜尋。");
        await vault.SaveNoteAsync("Other.md", "# 其他筆記\n\n只有短字：AB 與 筆記。");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();

        var cjk3 = await index.SearchAsync("繁體中文");
        Assert.Single(cjk3);
        Assert.Equal("FtsNote.md", cjk3[0].RelativePath);

        var ascii3 = await index.SearchAsync("trigram");
        Assert.Single(ascii3);
        Assert.Equal("FtsNote.md", ascii3[0].RelativePath);

        var shortQuery = await index.SearchAsync("AB");
        Assert.Single(shortQuery);
        Assert.Equal("Other.md", shortQuery[0].RelativePath);
    }

    [Fact]
    public async Task IncrementalIndex_UpdatesFtsWhenNoteContentChanges()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("A.md", "# A\n阿爾法內容");
        await vault.SaveNoteAsync("B.md", "# B\n貝塔內容");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();

        Assert.Single(await index.SearchAsync("阿爾法"));

        // Modify one note and re-index; the FTS trigger must reflect the change.
        await vault.SaveNoteAsync("A.md", "# A\n伽馬內容");
        await index.InitializeAndIndexVaultAsync();

        Assert.Empty(await index.SearchAsync("阿爾法"));
        var updated = await index.SearchAsync("伽馬");
        Assert.Single(updated);
        Assert.Equal("A.md", updated[0].RelativePath);
    }

    [Fact]
    public async Task DeleteNote_RemovesItFromSearchSummariesAndGraph()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("Keep.md", "# Keep\n保留內容");
        await vault.SaveNoteAsync("Remove.md", "# Remove\n刪除內容");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();
        Assert.Single(await index.SearchAsync("刪除"));

        vault.DeleteItem("Remove.md");
        await index.InitializeAndIndexVaultAsync();

        Assert.Empty(await index.SearchAsync("刪除"));
        var summaries = await index.GetAllNoteSummariesAsync();
        Assert.DoesNotContain(summaries, s => s.RelativePath == "Remove.md");
    }

    [Fact]
    public async Task RenameNote_WithReferencingPaths_UpdatesOnlyReferencingNotes()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("Source.md", "# Source\n連到 [[Target]]");
        await vault.SaveNoteAsync("Bystander.md", "# Bystander\n沒有連到目標");
        await vault.SaveNoteAsync("Target.md", "# Target");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();

        var referencing = await index.GetNotesReferencingNameAsync("Target");
        Assert.NotNull(referencing);
        Assert.Contains("Source.md", referencing);

        var newRel = await vault.RenameItemAsync("Target.md", "Renamed", referencing);

        Assert.Equal("Renamed.md", newRel);
        Assert.Contains("[[Renamed]]", await vault.ReadNoteAsync("Source.md"));
        Assert.DoesNotContain("Renamed", await vault.ReadNoteAsync("Bystander.md"));
    }

    [Fact]
    public async Task LocalGraph_ReturnsOnlyNeighbourhoodWithinDepth()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("A.md", "# A\n[[B]]");
        await vault.SaveNoteAsync("B.md", "# B\n[[C]]");
        await vault.SaveNoteAsync("C.md", "# C");
        await vault.SaveNoteAsync("D.md", "# D\n無連結");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();

        var depth1 = await index.GetLocalGraphAsync("A.md", depth: 1);
        Assert.Contains(depth1.Nodes, n => n.Id == "A.md");
        Assert.Contains(depth1.Nodes, n => n.Id == "B.md");
        Assert.DoesNotContain(depth1.Nodes, n => n.Id == "C.md");
        Assert.DoesNotContain(depth1.Nodes, n => n.Id == "D.md");

        var depth2 = await index.GetLocalGraphAsync("A.md", depth: 2);
        Assert.Contains(depth2.Nodes, n => n.Id == "C.md");
        Assert.DoesNotContain(depth2.Nodes, n => n.Id == "D.md");
    }

    [Fact]
    public async Task ExcludedFolders_AreOmittedFromIndexAndRemovedWhenNewlyExcluded()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("Note.md", "# Note\n內文");
        await vault.SaveNoteAsync("Templates/Meeting.md", "# 會議範本\n{{title}}");

        var index = new VaultIndexService(vault, parser, NullLogger<VaultIndexService>.Instance, _dbDir);
        await index.InitializeAndIndexVaultAsync();
        Assert.Equal(2, (await index.GetAllNoteSummariesAsync()).Count);

        index.SetExcludedFolders(["Templates"]);
        await index.InitializeAndIndexVaultAsync();

        var summaries = await index.GetAllNoteSummariesAsync();
        Assert.Single(summaries);
        Assert.Equal("Note.md", summaries[0].RelativePath);

        await index.IndexSingleNoteAsync("Templates/New.md", "# New");
        Assert.Single(await index.GetAllNoteSummariesAsync());
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup lock from SQLite pool on Windows
        }
    }
}
