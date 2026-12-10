using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.Core.Services;

public sealed class TemplateService
{
    private readonly VaultService _vaultService;

    public TemplateService(VaultService vaultService)
    {
        _vaultService = vaultService;
    }

    public IReadOnlyList<string> GetTemplatePaths(AppSettings settings)
    {
        if (string.IsNullOrEmpty(_vaultService.CurrentVaultPath))
        {
            return [];
        }

        var folder = string.IsNullOrWhiteSpace(settings.TemplatesFolder) ? "Templates" : settings.TemplatesFolder.Trim();
        var fullFolder = _vaultService.GetFullPath(folder);
        if (!Directory.Exists(fullFolder))
        {
            return [];
        }

        return Directory.GetFiles(fullFolder, "*.md", SearchOption.AllDirectories)
            .Select(f => _vaultService.GetRelativePath(f))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<string> RenderTemplateAsync(
        string templateRelativePath,
        string noteTitle,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var raw = await _vaultService.ReadNoteAsync(templateRelativePath, cancellationToken).ConfigureAwait(false);
        return ApplyVariables(raw, noteTitle, now ?? DateTimeOffset.Now);
    }

    public static string ApplyVariables(string templateContent, string noteTitle, DateTimeOffset timestamp)
    {
        return templateContent
            .Replace("{{title}}", noteTitle, StringComparison.OrdinalIgnoreCase)
            .Replace("{{date}}", timestamp.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{{time}}", timestamp.ToString("HH:mm"), StringComparison.OrdinalIgnoreCase)
            .Replace("{{datetime}}", timestamp.ToString("yyyy-MM-dd HH:mm"), StringComparison.OrdinalIgnoreCase);
    }
}
