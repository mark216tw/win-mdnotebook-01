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

    public void Dispose()
    {
        if (Directory.Exists(_vaultDir))
        {
            Directory.Delete(_vaultDir, recursive: true);
        }
    }
}
