using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;

namespace Com.MdNotebook.Cli;

public sealed class CliRunner
{
    public const int SuccessExitCode = 0;
    public const int FailureExitCode = 1;
    public const int UsageExitCode = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Options each command accepts besides --vault and --json, and its positional count.
    private static readonly Dictionary<string, (int Min, int Max, string[] Options)> Commands = new(StringComparer.Ordinal)
    {
        ["list"] = (0, 1, []),
        ["show"] = (1, 1, []),
        ["search"] = (0, 1, ["regex", "case", "tag", "folder"]),
        ["tags"] = (0, 0, []),
        ["links"] = (1, 1, []),
        ["backlinks"] = (1, 1, ["mentions"]),
        ["new"] = (1, 1, ["folder", "content", "stdin", "template"]),
        ["append"] = (1, 2, ["stdin"]),
        ["daily"] = (0, 0, ["date", "append", "stdin"]),
        ["templates"] = (0, 0, []),
    };

    private readonly CliEnvironment _environment;

    public CliRunner(CliEnvironment environment)
    {
        _environment = environment;
    }

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default)
    {
        try
        {
            var arguments = CliArguments.Parse(args);
            if (arguments.Has("version"))
            {
                await _environment.Output.WriteLineAsync(GetVersion()).ConfigureAwait(false);
                return SuccessExitCode;
            }

            if (arguments.Has("help") || arguments.Command is null or "help")
            {
                await _environment.Output.WriteLineAsync(CliText.Get("Help")).ConfigureAwait(false);
                return SuccessExitCode;
            }

            Validate(arguments);
            await ExecuteAsync(arguments, cancellationToken).ConfigureAwait(false);
            return SuccessExitCode;
        }
        catch (CliException ex)
        {
            await _environment.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return ex.ExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // ArgumentException also covers an invalid --regex pattern.
            await _environment.Error.WriteLineAsync(CliText.Format("ErrorFailed", ex.Message)).ConfigureAwait(false);
            return FailureExitCode;
        }
    }

    private static void Validate(CliArguments arguments)
    {
        var command = arguments.Command!;
        if (!Commands.TryGetValue(command, out var spec))
        {
            throw Usage("ErrorUnknownCommand", command);
        }

        var unsupported = arguments.OptionNames
            .FirstOrDefault(o => o is not ("vault" or "json") && !spec.Options.Contains(o));
        if (unsupported is not null)
        {
            throw Usage("ErrorUnsupportedOption", command, $"--{unsupported}");
        }

        if (arguments.Positionals.Count < spec.Min || arguments.Positionals.Count > spec.Max)
        {
            throw Usage("ErrorArgumentCount", command);
        }
    }

    private async Task ExecuteAsync(CliArguments arguments, CancellationToken cancellationToken)
    {
        var settingsService = new SettingsService(
            new ErrorWriterLogger<SettingsService>(_environment.Error),
            _environment.SettingsPath);
        var settings = await settingsService.LoadAsync(cancellationToken).ConfigureAwait(false);
        var vaultPath = ResolveVaultPath(arguments.Value("vault"), settings);

        var parser = new MarkdownParserService();
        using var vault = new VaultService(parser, new ErrorWriterLogger<VaultService>(_environment.Error));
        vault.OpenVault(vaultPath);

        switch (arguments.Command)
        {
            case "list":
                await ListAsync(vault, arguments).ConfigureAwait(false);
                break;
            case "show":
                await ShowAsync(vault, arguments, cancellationToken).ConfigureAwait(false);
                break;
            case "new":
                await NewAsync(vault, settings, arguments, cancellationToken).ConfigureAwait(false);
                break;
            case "append":
                await AppendAsync(vault, arguments, cancellationToken).ConfigureAwait(false);
                break;
            case "daily":
                await DailyAsync(vault, settings, arguments, cancellationToken).ConfigureAwait(false);
                break;
            case "templates":
                await TemplatesAsync(vault, settings, arguments).ConfigureAwait(false);
                break;
            default:
                await QueryIndexAsync(vault, parser, settings, arguments, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private string ResolveVaultPath(string? option, AppSettings settings)
    {
        var path = new[] { option, _environment.VaultVariable, settings.CurrentVaultPath }
            .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))
            ?? throw new CliException(CliText.Get("ErrorNoVault"));

        // VaultService would create a missing folder, turning a typo into an empty vault.
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return Directory.Exists(fullPath)
            ? fullPath
            : throw new CliException(CliText.Format("ErrorVaultMissing", fullPath));
    }

    private Task ListAsync(VaultService vault, CliArguments arguments)
    {
        var folder = NormalizeFolder(arguments.Positionals.Count > 0 ? arguments.Positionals[0] : null);
        if (folder is not null && !Directory.Exists(vault.GetFullPath(folder)))
        {
            throw new CliException(CliText.Format("ErrorFolderMissing", folder));
        }

        var paths = vault.GetAllMarkdownRelativePaths()
            .Where(p => IsBelow(p, folder))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return WriteAsync(arguments, paths, paths);
    }

    private async Task ShowAsync(VaultService vault, CliArguments arguments, CancellationToken cancellationToken)
    {
        var path = ResolveNote(vault, arguments.Positionals[0]);
        var content = await vault.ReadNoteAsync(path, cancellationToken).ConfigureAwait(false);
        if (arguments.Has("json"))
        {
            await WriteJsonAsync(new { path, content }).ConfigureAwait(false);
        }
        else
        {
            await _environment.Output.WriteAsync(content).ConfigureAwait(false);
        }
    }

    private async Task NewAsync(VaultService vault, AppSettings settings, CliArguments arguments, CancellationToken cancellationToken)
    {
        var name = arguments.Positionals[0].Trim();
        if (name.Length == 0 || name.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw Usage("ErrorInvalidName", name);
        }

        if (new[] { "content", "stdin", "template" }.Count(arguments.Has) > 1)
        {
            throw Usage("ErrorContentConflict");
        }

        var templates = new TemplateService(vault);
        var folder = NormalizeFolder(arguments.Value("folder"));
        var content = arguments.Value("content");
        if (arguments.Has("stdin"))
        {
            content = await _environment.Input.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        var templatePath = arguments.Value("template") is { } requested
            ? ResolveTemplate(templates, settings, requested)
            : null;
        if (templatePath is null && content is null &&
            !string.IsNullOrWhiteSpace(settings.NewNoteTemplatePath) &&
            File.Exists(vault.GetFullPath(settings.NewNoteTemplatePath)))
        {
            // Same default the app applies to new notes.
            templatePath = settings.NewNoteTemplatePath;
        }

        if (templatePath is not null)
        {
            var title = Path.GetFileNameWithoutExtension(vault.GetUniqueNotePath(name, folder));
            content = await templates.RenderTemplateAsync(templatePath, title, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        var path = await vault.CreateNoteAsync(name, folder, content, cancellationToken).ConfigureAwait(false);
        await WriteAsync(arguments, new { path }, [path]).ConfigureAwait(false);
    }

    private async Task AppendAsync(VaultService vault, CliArguments arguments, CancellationToken cancellationToken)
    {
        var hasText = arguments.Positionals.Count > 1;
        if (hasText == arguments.Has("stdin"))
        {
            throw Usage("ErrorAppendSource");
        }

        var path = ResolveNote(vault, arguments.Positionals[0]);
        var text = hasText
            ? arguments.Positionals[1]
            : await _environment.Input.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await AppendTextAsync(vault, path, text, cancellationToken).ConfigureAwait(false);
        await WriteAsync(arguments, new { path }, [path]).ConfigureAwait(false);
    }

    private async Task DailyAsync(VaultService vault, AppSettings settings, CliArguments arguments, CancellationToken cancellationToken)
    {
        if (arguments.Has("append") && arguments.Has("stdin"))
        {
            throw Usage("ErrorContentConflict");
        }

        var now = DateTimeOffset.Now;
        var date = now;
        if (arguments.Value("date") is { } value)
        {
            if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                throw Usage("ErrorInvalidDate", value);
            }

            date = new DateTimeOffset(day.ToDateTime(TimeOnly.FromDateTime(now.DateTime)));
        }

        var text = arguments.Value("append");
        if (arguments.Has("stdin"))
        {
            text = await _environment.Input.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        var daily = new DailyNoteService(vault, new TemplateService(vault));
        var path = await daily.OpenOrCreateDailyNoteAsync(settings, date, cancellationToken).ConfigureAwait(false);
        if (text is not null)
        {
            await AppendTextAsync(vault, path, text, cancellationToken).ConfigureAwait(false);
        }

        await WriteAsync(arguments, new { path }, [path]).ConfigureAwait(false);
    }

    private Task TemplatesAsync(VaultService vault, AppSettings settings, CliArguments arguments)
    {
        var templates = new TemplateService(vault).GetTemplates(settings);
        return WriteAsync(arguments, templates, templates.Select(t => t.RelativePath));
    }

    private async Task QueryIndexAsync(
        VaultService vault,
        MarkdownParserService parser,
        AppSettings settings,
        CliArguments arguments,
        CancellationToken cancellationToken)
    {
        var query = arguments.Command == "search" && arguments.Positionals.Count > 0 ? arguments.Positionals[0] : string.Empty;
        if (arguments.Command == "search" && string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(arguments.Value("tag")))
        {
            throw Usage("ErrorSearchQuery");
        }

        var notePath = arguments.Command is "links" or "backlinks" ? ResolveNote(vault, arguments.Positionals[0]) : string.Empty;

        var logger = new ErrorWriterLogger<VaultIndexService>(_environment.Error);
        var index = new VaultIndexService(vault, parser, logger, _environment.IndexDirectory);
        index.SetExcludedFolders(
            settings.ExcludeTemplatesFromIndex && !string.IsNullOrWhiteSpace(settings.TemplatesFolder)
                ? [settings.TemplatesFolder]
                : null);
        await index.InitializeAndIndexVaultAsync(cancellationToken).ConfigureAwait(false);
        if (logger.HasErrors)
        {
            throw new CliException(CliText.Get("ErrorIndex"));
        }

        switch (arguments.Command)
        {
            case "search":
                var folder = NormalizeFolder(arguments.Value("folder"));
                var found = (await index.SearchAsync(
                        query,
                        arguments.Has("regex"),
                        arguments.Has("case"),
                        arguments.Value("tag"),
                        folder,
                        cancellationToken).ConfigureAwait(false))
                    .Where(r => IsBelow(r.RelativePath, folder))
                    .ToList();
                await WriteAsync(
                    arguments,
                    found.Select(r => new
                    {
                        path = r.RelativePath,
                        matches = r.Matches.Select(m => new { line = m.LineNumber, text = m.LineText }),
                    }),
                    found.SelectMany(r => r.Matches.Select(m => $"{r.RelativePath}:{m.LineNumber}: {m.LineText}")))
                    .ConfigureAwait(false);
                break;
            case "tags":
                var tags = Flatten(await index.GetTagTreeAsync(cancellationToken).ConfigureAwait(false)).ToList();
                await WriteAsync(
                    arguments,
                    tags.Select(t => new { tag = t.FullTag, count = t.Count }),
                    tags.Select(t => $"#{t.FullTag}\t{t.Count}"))
                    .ConfigureAwait(false);
                break;
            case "links":
                var links = await index.GetOutgoingLinksAsync(notePath, cancellationToken).ConfigureAwait(false);
                await WriteAsync(
                    arguments,
                    links.Select(l => new { target = l.TargetName, heading = l.HeadingAnchor, line = l.LineNumber }),
                    links.Select(l => $"{l.LineNumber}: {l.TargetName}{(string.IsNullOrEmpty(l.HeadingAnchor) ? string.Empty : "#" + l.HeadingAnchor)}"))
                    .ConfigureAwait(false);
                break;
            default:
                var backlinks = await index.GetBacklinksAsync(notePath, arguments.Has("mentions"), cancellationToken)
                    .ConfigureAwait(false);
                await WriteAsync(
                    arguments,
                    backlinks.Select(b => new
                    {
                        path = b.SourceRelativePath,
                        line = b.LineNumber,
                        text = b.ContextSnippet,
                        unlinked = b.IsUnlinkedMention,
                    }),
                    backlinks.Select(b => $"{b.SourceRelativePath}:{b.LineNumber}: {b.ContextSnippet}"))
                    .ConfigureAwait(false);
                break;
        }
    }

    private static IEnumerable<TagNode> Flatten(IEnumerable<TagNode> nodes) =>
        nodes.SelectMany(n => Flatten(n.Children).Prepend(n));

    /// <summary>A relative path wins; a bare name must match exactly one note.</summary>
    private static string ResolveNote(VaultService vault, string name)
    {
        var target = name.Trim().Replace('\\', '/');
        if (target.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            target = target[..^3];
        }

        var paths = vault.GetAllMarkdownRelativePaths();
        var exact = paths.FirstOrDefault(p => string.Equals(p[..^3], target, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var matches = paths
            .Where(p => string.Equals(Path.GetFileNameWithoutExtension(p), target, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new CliException(CliText.Format("ErrorNoteMissing", name)),
            _ => throw new CliException(CliText.Format("ErrorNoteAmbiguous", name, string.Join(Environment.NewLine, matches))),
        };
    }

    private static string ResolveTemplate(TemplateService templates, AppSettings settings, string name)
    {
        var target = name.Replace('\\', '/');
        var matches = templates.GetTemplates(settings)
            .Where(t => string.Equals(t.RelativePath, target, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.GetFileNameWithoutExtension(t.RelativePath), target, StringComparison.OrdinalIgnoreCase))
            .Select(t => t.RelativePath)
            .ToList();
        return matches.Count == 1
            ? matches[0]
            : throw new CliException(CliText.Format("ErrorTemplate", name));
    }

    private static async Task AppendTextAsync(VaultService vault, string path, string text, CancellationToken cancellationToken)
    {
        var content = await vault.ReadNoteAsync(path, cancellationToken).ConfigureAwait(false);

        // Rewriting a file that is not UTF-8 would destroy its original bytes.
        if (content.Contains('\uFFFD', StringComparison.Ordinal))
        {
            throw new CliException(CliText.Format("ErrorEncoding", path));
        }

        var newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var addition = text.ReplaceLineEndings("\n").TrimEnd('\n').Replace("\n", newline, StringComparison.Ordinal);
        var separator = content.Length == 0 || content.EndsWith('\n') ? string.Empty : newline;
        await vault.SaveNoteAsync(path, content + separator + addition + newline, cancellationToken).ConfigureAwait(false);
    }

    private static string? NormalizeFolder(string? folder)
    {
        var normalized = folder?.Replace('\\', '/').Trim().Trim('/');
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static bool IsBelow(string relativePath, string? folder) =>
        folder is null || relativePath.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);

    private async Task WriteAsync<T>(CliArguments arguments, T json, IEnumerable<string> lines)
    {
        if (arguments.Has("json"))
        {
            await WriteJsonAsync(json).ConfigureAwait(false);
            return;
        }

        foreach (var line in lines)
        {
            await _environment.Output.WriteLineAsync(line).ConfigureAwait(false);
        }
    }

    private Task WriteJsonAsync<T>(T value) =>
        _environment.Output.WriteLineAsync(JsonSerializer.Serialize(value, JsonOptions));

    private static string GetVersion() =>
        typeof(CliRunner).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(CliRunner).Assembly.GetName().Version!.ToString(3);

    private static CliException Usage(string key, params object?[] values) =>
        new(CliText.Format(key, values), UsageExitCode);
}
