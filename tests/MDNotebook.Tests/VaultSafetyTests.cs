using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class VaultSafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdnb-safety-" + Guid.NewGuid().ToString("N"));
    private readonly VaultService _vault = new(new MarkdownParserService(), NullLogger<VaultService>.Instance);

    public VaultSafetyTests() => _vault.OpenVault(_root);

    [Fact]
    public async Task SaveNote_ReplacesContentWithoutLeavingTempFiles()
    {
        await _vault.SaveNoteAsync("folder/note.md", "first");
        var created = File.GetCreationTimeUtc(_vault.GetFullPath("folder/note.md"));

        await _vault.SaveNoteAsync("folder/note.md", "second");

        Assert.Equal("second", await _vault.ReadNoteAsync("folder/note.md"));
        Assert.Equal(created, File.GetCreationTimeUtc(_vault.GetFullPath("folder/note.md")));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "folder")));
    }

    [Fact]
    public async Task SaveNote_KeepsOriginalWhenTargetIsLocked()
    {
        await _vault.SaveNoteAsync("note.md", "original");
        using (new FileStream(_vault.GetFullPath("note.md"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => _vault.SaveNoteAsync("note.md", "changed"));
        }

        Assert.Equal("original", await _vault.ReadNoteAsync("note.md"));
        Assert.Single(Directory.GetFiles(_root));
    }

    [Fact]
    public void DeleteItem_RefusesVaultRoot()
    {
        Assert.Throws<InvalidOperationException>(() => _vault.DeleteItem(""));
        Assert.True(Directory.Exists(_root));
    }

    public void Dispose()
    {
        _vault.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}
