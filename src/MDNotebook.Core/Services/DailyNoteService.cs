using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.Core.Services;

public sealed class DailyNoteService
{
    private readonly VaultService _vaultService;
    private readonly TemplateService _templateService;

    public DailyNoteService(VaultService vaultService, TemplateService templateService)
    {
        _vaultService = vaultService;
        _templateService = templateService;
    }

    public async Task<string> OpenOrCreateDailyNoteAsync(
        AppSettings settings,
        DateTimeOffset? targetDate = null,
        CancellationToken cancellationToken = default)
    {
        var date = targetDate ?? DateTimeOffset.Now;
        var format = string.IsNullOrWhiteSpace(settings.DailyNoteDateFormat) ? "yyyy-MM-dd" : settings.DailyNoteDateFormat;
        var noteTitle = date.ToString(format);
        var folder = settings.DailyNotesFolder?.Trim() ?? "Daily";
        var relativePath = string.IsNullOrWhiteSpace(folder)
            ? $"{noteTitle}.md"
            : $"{folder.Trim('/')}/{noteTitle}.md";

        var fullPath = _vaultService.GetFullPath(relativePath);
        if (File.Exists(fullPath))
        {
            return relativePath;
        }

        string initialContent;
        if (!string.IsNullOrWhiteSpace(settings.DailyNoteTemplatePath) &&
            File.Exists(_vaultService.GetFullPath(settings.DailyNoteTemplatePath)))
        {
            initialContent = await _templateService
                .RenderTemplateAsync(settings.DailyNoteTemplatePath, noteTitle, date, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            initialContent = $"""
                ---
                title: {noteTitle}
                created: {date:yyyy-MM-dd HH:mm}
                tags:
                  - 每日筆記
                ---

                # {noteTitle}

                ## 今日重點

                - [ ] 

                ## 隨手紀錄

                """;
        }

        await _vaultService.SaveNoteAsync(relativePath, initialContent, cancellationToken).ConfigureAwait(false);
        return relativePath;
    }
}
