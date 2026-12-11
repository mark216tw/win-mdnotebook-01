using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.Core.Services;

public sealed class TemplateService
{
    private static readonly Regex TokenPattern = new(
        @"\{\{\s*(?<token>title|filename|vault|date|time|datetime|cursor)\s*(?::(?<format>[^{}]+))?\s*\}\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly VaultService _vaultService;

    public TemplateService(VaultService vaultService)
    {
        _vaultService = vaultService;
    }

    public IReadOnlyList<string> GetTemplatePaths(AppSettings settings)
    {
        return GetTemplates(settings).Select(t => t.RelativePath).ToList();
    }

    public IReadOnlyList<TemplateInfo> GetTemplates(AppSettings settings)
    {
        if (string.IsNullOrEmpty(_vaultService.CurrentVaultPath))
        {
            return [];
        }

        try
        {
            var fullFolder = _vaultService.GetFullPath(GetTemplatesFolder(settings));
            if (!Directory.Exists(fullFolder))
            {
                return [];
            }

            return Directory.GetFiles(fullFolder, "*.md", SearchOption.AllDirectories)
                .Select(f => _vaultService.GetRelativePath(f))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => new TemplateInfo(Path.GetFileNameWithoutExtension(p), p))
                .ToList();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
        catch (InvalidOperationException)
        {
            return [];
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    public async Task<string> RenderTemplateAsync(
        string templateRelativePath,
        string noteTitle,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var result = await RenderAsync(templateRelativePath, noteTitle, now, cancellationToken).ConfigureAwait(false);
        return result.Content;
    }

    public Task<string> ReadTemplateAsync(string templateRelativePath, CancellationToken cancellationToken = default)
    {
        return _vaultService.ReadNoteAsync(templateRelativePath, cancellationToken);
    }

    public async Task<TemplateRenderResult> RenderAsync(
        string templateRelativePath,
        string noteTitle,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var raw = await _vaultService.ReadNoteAsync(templateRelativePath, cancellationToken).ConfigureAwait(false);
        return Render(raw, noteTitle, now ?? DateTimeOffset.Now, GetVaultName());
    }

    public static string ApplyVariables(string templateContent, string noteTitle, DateTimeOffset timestamp)
    {
        return Render(templateContent, noteTitle, timestamp, null).Content;
    }

    public static TemplateRenderResult Render(
        string templateContent,
        string noteTitle,
        DateTimeOffset timestamp,
        string? vaultName)
    {
        if (string.IsNullOrEmpty(templateContent))
        {
            return new TemplateRenderResult(string.Empty, null);
        }

        int? cursorOffset = null;
        var builder = new StringBuilder(templateContent.Length);
        var position = 0;

        foreach (Match match in TokenPattern.Matches(templateContent))
        {
            builder.Append(templateContent, position, match.Index - position);
            position = match.Index + match.Length;

            var token = match.Groups["token"].Value;
            if (token.Equals("cursor", StringComparison.OrdinalIgnoreCase))
            {
                cursorOffset ??= builder.Length;
                continue;
            }

            builder.Append(ResolveToken(
                token,
                match.Groups["format"].Value,
                noteTitle,
                timestamp,
                vaultName));
        }

        builder.Append(templateContent, position, templateContent.Length - position);
        return new TemplateRenderResult(builder.ToString(), cursorOffset);
    }

    public async Task<string> CreateTemplateAsync(
        string name,
        string content,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        var folder = GetTemplatesFolder(settings);
        var relativePath = await _vaultService.CreateNoteAsync(name, folder, content, cancellationToken).ConfigureAwait(false);
        return relativePath;
    }

    public IReadOnlyList<BuiltInTemplate> GetBuiltInTemplates() => BuiltInTemplateCatalog.All;

    public Task<string> AddBuiltInTemplateAsync(
        BuiltInTemplate template,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        return CreateTemplateAsync(template.Name, template.Content, settings, cancellationToken);
    }

    public async Task<string> RenameTemplateAsync(
        string templateRelativePath,
        string newName,
        CancellationToken cancellationToken = default)
    {
        return await _vaultService.RenameItemAsync(templateRelativePath, newName, null, cancellationToken).ConfigureAwait(false);
    }

    public void DeleteTemplate(string templateRelativePath)
    {
        _vaultService.DeleteItem(templateRelativePath);
    }

    public string GetTemplatesFolder(AppSettings settings)
    {
        return string.IsNullOrWhiteSpace(settings.TemplatesFolder) ? "Templates" : settings.TemplatesFolder.Trim();
    }

    private string? GetVaultName()
    {
        var path = _vaultService.CurrentVaultPath;
        return string.IsNullOrEmpty(path)
            ? null
            : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    }

    private static string ResolveToken(
        string token,
        string format,
        string noteTitle,
        DateTimeOffset timestamp,
        string? vaultName)
    {
        if (token.Equals("title", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("filename", StringComparison.OrdinalIgnoreCase))
        {
            return noteTitle;
        }

        if (token.Equals("vault", StringComparison.OrdinalIgnoreCase))
        {
            return vaultName ?? string.Empty;
        }

        var effectiveFormat = string.IsNullOrWhiteSpace(format)
            ? token.ToLowerInvariant() switch
            {
                "date" => "yyyy-MM-dd",
                "time" => "HH:mm",
                _ => "yyyy-MM-dd HH:mm",
            }
            : format;

        return timestamp.ToString(effectiveFormat, CultureInfo.InvariantCulture);
    }
}
