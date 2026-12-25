using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class IncrementalIndexTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdnb-incr-" + Guid.NewGuid().ToString("N"));
    private readonly VaultService _vault = new(new MarkdownParserService(), NullLogger<VaultService>.Instance);
    private readonly List<VaultChangeSet> _changes = [];
    private readonly VaultIndexService _index;

    public IncrementalIndexTests()
    {
        _index = new VaultIndexService(_vault, new MarkdownParserService(), NullLogger<VaultIndexService>.Instance, Path.Combine(_root, ".db"));
        Directory.CreateDirectory(Path.Combine(_root, "folder"));
        File.WriteAllText(Path.Combine(_root, "folder", "a.md"), "#old [[b]]");
        File.WriteAllText(Path.Combine(_root, "b.md"), "b");
        _vault.OpenVault(_root);
        _vault.VaultFilesChanged += (_, c) =>
        {
            lock (_changes)
            {
                _changes.Add(c);
            }
        };
    }

    private async Task<List<VaultChangeSet>> WaitForChangesAsync()
    {
        await Task.Delay(1000);
        lock (_changes)
        {
            var copy = _changes.ToList();
            _changes.Clear();
            return copy;
        }
    }

    [Fact]
    public async Task ApplyChanges_UpdatesOnlyWhatChanged()
    {
        await _index.InitializeAndIndexVaultAsync();
        Assert.False(await _index.ApplyChangesAsync(["b.md"]));

        await Task.Delay(30);
        File.WriteAllText(Path.Combine(_root, "folder", "a.md"), "#new");
        Assert.True(await _index.ApplyChangesAsync(["folder/a.md"]));
        Assert.Equal("new", Assert.Single(await _index.GetTagTreeAsync()).Name);
        Assert.Empty(await _index.GetOutgoingLinksAsync("folder/a.md"));

        Directory.Delete(Path.Combine(_root, "folder"), recursive: true);
        Assert.True(await _index.ApplyChangesAsync(["folder"]));
        Assert.Equal("b.md", Assert.Single(await _index.GetAllNoteSummariesAsync()).RelativePath);
        Assert.Empty(await _index.GetTagTreeAsync());
    }

    [Fact]
    public async Task Replace_RewritesWhatIsOnDiskNotTheIndexedCopy()
    {
        await _index.InitializeAndIndexVaultAsync();
        File.WriteAllText(Path.Combine(_root, "b.md"), "b and a newer line");

        await _index.ReplaceInVaultAsync("b", "c");

        Assert.Equal("c and a newer line", await _vault.ReadNoteAsync("b.md"));
    }

    [Fact]
    public async Task SaveAttachment_RejectsNonImageExtensions() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => _vault.SaveAttachmentAsync([1], "exe", "attachments"));

    [Fact]
    public async Task ApplyChanges_AsksForFullPassBeforeFirstIndex() =>
        Assert.Null(await _index.ApplyChangesAsync(["b.md"]));

    [Fact]
    public async Task Watcher_IgnoresOwnSavesAndReportsExternalOnes()
    {
        await _vault.SaveNoteAsync("b.md", "saved by the app");
        Assert.Empty(await WaitForChangesAsync());

        await Task.Delay(500);
        File.AppendAllText(Path.Combine(_root, "folder", "a.md"), " outside");
        var change = Assert.Single(await WaitForChangesAsync());
        Assert.Equal(["folder/a.md"], change.Paths);
        Assert.False(change.TreeChanged);
        Assert.False(change.RequiresFullScan);
    }

    [Fact]
    public async Task Watcher_DistinguishesDeletesFromMovedFolders()
    {
        File.Delete(Path.Combine(_root, "b.md"));
        var deleted = Assert.Single(await WaitForChangesAsync());
        Assert.Equal(["b.md"], deleted.Paths);
        Assert.True(deleted.TreeChanged);

        Directory.Move(Path.Combine(_root, "folder"), Path.Combine(_root, "renamed"));
        Assert.True(Assert.Single(await WaitForChangesAsync()).RequiresFullScan);
    }

    public void Dispose()
    {
        _vault.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }
}
