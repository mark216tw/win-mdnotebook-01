using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class DuplicateAndEmbedTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdnb-dup-" + Guid.NewGuid().ToString("N"));
    private readonly VaultService _vault = new(new MarkdownParserService(), NullLogger<VaultService>.Instance);

    public DuplicateAndEmbedTests() => _vault.OpenVault(_root);

    [Fact]
    public async Task DuplicateNote_StaysInFolderAndNeverOverwrites()
    {
        await _vault.SaveNoteAsync("folder/note.md", "body");

        var first = await _vault.DuplicateNoteAsync("folder/note.md", "body");
        var second = await _vault.DuplicateNoteAsync("folder/note.md", "body");

        Assert.Equal("folder/note 副本.md", first);
        Assert.Equal("folder/note 副本 1.md", second);
        Assert.Equal("body", await _vault.ReadNoteAsync(first));
    }

    [Fact]
    public async Task WikiLink_IncludesFolderOnlyWhenNameIsAmbiguous()
    {
        await _vault.SaveNoteAsync("a/same.md", "a");
        await _vault.SaveNoteAsync("a/only.md", "only");
        await _vault.SaveNoteAsync("b/same.md", "b");

        Assert.Equal("[[only]]", _vault.GetWikiLinkTo("a/only.md"));
        Assert.Equal("[[b/same]]", _vault.GetWikiLinkTo("b/same.md"));
        Assert.Equal("b/same.md", _vault.ResolveNoteByName("b/same"));
    }

    [Fact]
    public async Task ImagePaths_ListOnlyImagesAndRefreshAfterSaving()
    {
        await _vault.SaveNoteAsync("note.md", "text");
        Assert.Empty(await _vault.GetImagePathsAsync());

        var saved = await _vault.SaveAttachmentAsync([1, 2, 3], ".png", "attachments");

        Assert.Equal([saved], await _vault.GetImagePathsAsync());
    }

    [Fact]
    public void Parser_DoesNotTreatImageEmbedsAsLinks()
    {
        var parsed = new MarkdownParserService().Parse("![[cat.png|300]] ![[Other note]] [[dog.png]]", "note");

        Assert.Equal(["Other note", "dog.png"], parsed.OutgoingLinks.Select(l => l.TargetName));
    }

    public void Dispose()
    {
        _vault.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}
