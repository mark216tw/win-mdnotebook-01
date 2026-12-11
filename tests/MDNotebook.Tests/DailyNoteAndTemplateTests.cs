using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class DailyNoteAndTemplateTests : IDisposable
{
    private readonly string _vaultDir;

    public DailyNoteAndTemplateTests()
    {
        _vaultDir = Path.Combine(Path.GetTempPath(), $"mdnotebook-daily-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_vaultDir);
    }

    [Fact]
    public async Task OpenOrCreateDailyNote_UsesTemplateAndReplacesVariables()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        await vault.SaveNoteAsync("Templates/Daily.md", "# {{title}}\n日期：{{date}} 時間：{{time}}");

        var templates = new TemplateService(vault);
        var daily = new DailyNoteService(vault, templates);
        var settings = new AppSettings
        {
            DailyNotesFolder = "Daily",
            DailyNoteDateFormat = "yyyy-MM-dd",
            DailyNoteTemplatePath = "Templates/Daily.md",
        };

        var targetDate = new DateTimeOffset(2026, 12, 10, 9, 30, 0, TimeSpan.FromHours(8));
        var relPath = await daily.OpenOrCreateDailyNoteAsync(settings, targetDate);
        var content = await vault.ReadNoteAsync(relPath);

        Assert.Equal("Daily/2026-12-10.md", relPath);
        Assert.Contains("# 2026-12-10", content);
        Assert.Contains("日期：2026-12-10 時間：09:30", content);
    }

    [Fact]
    public void Render_SupportsCustomFormatsVaultNameAndCursor()
    {
        var timestamp = new DateTimeOffset(2026, 12, 10, 9, 30, 0, TimeSpan.FromHours(8));

        var result = TemplateService.Render(
            "{{title}}|{{date:yyyy年MM月dd日}}|{{time:HH-mm}}|{{vault}}|{{cursor}}尾",
            "測試筆記",
            timestamp,
            "我的知識庫");

        Assert.Equal("測試筆記|2026年12月10日|09-30|我的知識庫|尾", result.Content);
        Assert.Equal(result.Content.IndexOf("尾", StringComparison.Ordinal), result.CursorOffset);
    }

    [Fact]
    public async Task Templates_CanBeCreatedListedRenamedAndDeleted()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        var templates = new TemplateService(vault);
        var settings = new AppSettings();

        var created = await templates.CreateTemplateAsync("會議", "# {{title}}", settings);
        Assert.Equal("Templates/會議.md", created);
        Assert.Contains(templates.GetTemplates(settings), t => t.RelativePath == created);

        var renamed = await templates.RenameTemplateAsync(created, "會議紀錄");
        Assert.Equal("Templates/會議紀錄.md", renamed);
        Assert.DoesNotContain(templates.GetTemplatePaths(settings), p => p == created);

        templates.DeleteTemplate(renamed);
        Assert.Empty(templates.GetTemplatePaths(settings));
    }

    [Fact]
    public async Task CreateNoteAsync_UsesProvidedContentAndUniquePath()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        var first = await vault.CreateNoteAsync("新筆記", null, "# 自訂內容");
        var second = await vault.CreateNoteAsync("新筆記", null, "# 自訂內容");

        Assert.Equal("新筆記.md", first);
        Assert.Equal("新筆記 1.md", second);
        Assert.Equal("# 自訂內容", await vault.ReadNoteAsync(first));
    }

    [Fact]
    public void BuiltInTemplates_HaveNameAndContent()
    {
        var templates = BuiltInTemplateCatalog.All;

        Assert.True(templates.Count >= 12);
        Assert.Equal(templates.Count, templates.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(templates, template =>
        {
            Assert.False(string.IsNullOrWhiteSpace(template.Id));
            Assert.False(string.IsNullOrWhiteSpace(template.Name));
            Assert.False(string.IsNullOrWhiteSpace(template.Description));
            Assert.False(string.IsNullOrWhiteSpace(template.Content));
        });
    }

    [Fact]
    public async Task AddBuiltInTemplate_CopiesContentIntoTemplatesFolder()
    {
        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, NullLogger<VaultService>.Instance);
        vault.OpenVault(_vaultDir);

        var templates = new TemplateService(vault);
        var settings = new AppSettings();
        var builtIn = BuiltInTemplateCatalog.All[0];

        var created = await templates.AddBuiltInTemplateAsync(builtIn, settings);

        Assert.Equal($"Templates/{builtIn.Name}.md", created);
        Assert.Contains(templates.GetTemplates(settings), t => t.RelativePath == created);
        Assert.Equal(builtIn.Content, await templates.ReadTemplateAsync(created));
    }

    public void Dispose()
    {
        if (Directory.Exists(_vaultDir))
        {
            Directory.Delete(_vaultDir, recursive: true);
        }
    }
}
