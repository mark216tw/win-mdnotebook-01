using System.Text;
using System.Text.RegularExpressions;
using Com.MdNotebook.Core.Models;
using YamlDotNet.Serialization;

namespace Com.MdNotebook.Core.Services;

public sealed partial class MarkdownParserService
{
    private static readonly IDeserializer YamlDeserializer = new DeserializerBuilder().Build();

    [GeneratedRegex(@"\[\[([^\]\|\#\r\n]+)(?:#([^\]\|\r\n]+))?(?:\|([^\]\r\n]+))?\]\]", RegexOptions.Compiled)]
    private static partial Regex WikiLinkRegex();

    [GeneratedRegex(@"(?<![\w/\\#`])#([\p{L}\p{N}_][\p{L}\p{N}_\-\/]*)", RegexOptions.Compiled)]
    private static partial Regex InlineTagRegex();

    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*$", RegexOptions.Compiled)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"[\u4E00-\u9FFF\u3400-\u4DBF\uF900-\uFAFF]|[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*", RegexOptions.Compiled)]
    private static partial Regex WordTokenRegex();

    [GeneratedRegex(@"`[^`\r\n]*`", RegexOptions.Compiled)]
    private static partial Regex InlineCodeRegex();

    public ParsedNoteMetadata Parse(string content, string fallbackTitle = "")
    {
        var result = new ParsedNoteMetadata
        {
            Title = fallbackTitle,
        };

        if (string.IsNullOrEmpty(content))
        {
            return result;
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        result.LineCount = lines.Length;

        var startLine = ParseFrontmatter(lines, result);
        var tagSet = new HashSet<string>(result.Tags, StringComparer.OrdinalIgnoreCase);

        var inCodeFence = false;
        var fenceChar = '\0';
        var wordCount = 0;

        for (var i = startLine; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (IsCodeFence(trimmed, out var currentFence))
            {
                if (!inCodeFence)
                {
                    inCodeFence = true;
                    fenceChar = currentFence;
                }
                else if (currentFence == fenceChar)
                {
                    inCodeFence = false;
                    fenceChar = '\0';
                }

                continue;
            }

            if (inCodeFence)
            {
                continue;
            }

            wordCount += WordTokenRegex().Matches(line).Count;

            var headingMatch = HeadingRegex().Match(trimmed);
            if (headingMatch.Success)
            {
                var level = headingMatch.Groups[1].Value.Length;
                var headingText = headingMatch.Groups[2].Value.Trim();
                result.Headings.Add(new HeadingItem(level, headingText, i + 1));

                if (level == 1 && string.IsNullOrWhiteSpace(result.Title))
                {
                    result.Title = headingText;
                }
            }

            var lineWithoutInlineCode = InlineCodeRegex().Replace(line, string.Empty);

            foreach (Match match in WikiLinkRegex().Matches(lineWithoutInlineCode))
            {
                var target = match.Groups[1].Value.Trim();
                if (string.IsNullOrEmpty(target))
                {
                    continue;
                }

                // ![[圖片.png]] 是嵌入的附件，不是筆記連結。
                if (match.Index > 0 && lineWithoutInlineCode[match.Index - 1] == '!' &&
                    VaultService.IsImagePath(target.TrimEnd('\\')))
                {
                    continue;
                }

                var anchor = match.Groups[2].Success ? match.Groups[2].Value.Trim() : null;
                var alias = match.Groups[3].Success ? match.Groups[3].Value.Trim() : null;
                var snippet = line.Trim();
                if (snippet.Length > 180)
                {
                    snippet = snippet[..180] + "…";
                }

                result.OutgoingLinks.Add(new NoteLink(
                    match.Value,
                    target,
                    anchor,
                    alias,
                    i + 1,
                    snippet));
            }

            if (!headingMatch.Success)
            {
                foreach (Match tagMatch in InlineTagRegex().Matches(lineWithoutInlineCode))
                {
                    var tag = tagMatch.Groups[1].Value.Trim('/');
                    if (!string.IsNullOrEmpty(tag) && !IsPureHexColor(tag))
                    {
                        tagSet.Add(tag);
                    }
                }
            }
        }

        result.Tags = [.. tagSet.OrderBy(t => t, StringComparer.OrdinalIgnoreCase)];
        result.WordCount = wordCount;
        return result;
    }

    public string RewriteWikiLinks(string content, string oldNoteName, string newNoteName)
    {
        if (string.IsNullOrEmpty(content) ||
            string.Equals(oldNoteName, newNoteName, StringComparison.OrdinalIgnoreCase))
        {
            return content;
        }

        return WikiLinkRegex().Replace(content, match =>
        {
            var target = match.Groups[1].Value.Trim();
            if (!string.Equals(target, oldNoteName, StringComparison.OrdinalIgnoreCase))
            {
                return match.Value;
            }

            var sb = new StringBuilder("[[");
            sb.Append(newNoteName);
            if (match.Groups[2].Success)
            {
                sb.Append('#').Append(match.Groups[2].Value);
            }

            if (match.Groups[3].Success)
            {
                sb.Append('|').Append(match.Groups[3].Value);
            }

            sb.Append("]]");
            return sb.ToString();
        });
    }

    public List<FrontmatterProperty> ExtractFrontmatterProperties(string content)
    {
        var properties = new List<FrontmatterProperty>();
        if (string.IsNullOrEmpty(content))
        {
            return properties;
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != "---")
        {
            return properties;
        }

        var endIndex = -1;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Trim() is "---" or "...")
            {
                endIndex = i;
                break;
            }
        }

        if (endIndex < 1)
        {
            return properties;
        }

        var yamlText = string.Join('\n', lines[1..endIndex]);
        try
        {
            var obj = YamlDeserializer.Deserialize<Dictionary<object, object?>>(yamlText);
            if (obj is null)
            {
                return properties;
            }

            foreach (var (rawKey, rawValue) in obj)
            {
                var key = rawKey?.ToString()?.Trim();
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                if (rawValue is IEnumerable<object> list)
                {
                    var items = list.Select(x => x?.ToString()?.Trim()).Where(x => !string.IsNullOrEmpty(x));
                    properties.Add(new FrontmatterProperty(key, string.Join(", ", items), IsList: true));
                }
                else
                {
                    var isListKey = key.Equals("tags", StringComparison.OrdinalIgnoreCase) ||
                                    key.Equals("aliases", StringComparison.OrdinalIgnoreCase);
                    properties.Add(new FrontmatterProperty(key, rawValue?.ToString()?.Trim() ?? string.Empty, IsList: isListKey));
                }
            }
        }
        catch
        {
            // Ignore malformed YAML
        }

        return properties;
    }

    public string UpdateFrontmatter(string content, IReadOnlyList<FrontmatterProperty> properties)
    {
        var lineEnding = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');

        var bodyStartIndex = 0;
        if (lines.Length >= 3 && lines[0].Trim() == "---")
        {
            for (var i = 1; i < lines.Length; i++)
            {
                if (lines[i].Trim() is "---" or "...")
                {
                    bodyStartIndex = i + 1;
                    break;
                }
            }
        }

        var body = bodyStartIndex < lines.Length
            ? string.Join('\n', lines[bodyStartIndex..])
            : string.Empty;

        var validProps = properties
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .ToList();

        if (validProps.Count == 0)
        {
            return body.TrimStart('\n').Replace("\n", lineEnding);
        }

        var sb = new StringBuilder();
        sb.Append("---\n");
        foreach (var prop in validProps)
        {
            var key = prop.Key.Trim();
            var val = prop.Value?.Trim() ?? string.Empty;
            var writeAsList = prop.IsList ||
                              key.Equals("tags", StringComparison.OrdinalIgnoreCase) ||
                              key.Equals("aliases", StringComparison.OrdinalIgnoreCase);

            if (writeAsList)
            {
                var tokens = val.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (tokens.Length == 0)
                {
                    sb.Append(key).Append(": []\n");
                }
                else
                {
                    sb.Append(key).Append(":\n");
                    foreach (var token in tokens)
                    {
                        sb.Append("  - ").Append(FormatYamlScalar(token)).Append('\n');
                    }
                }
            }
            else
            {
                sb.Append(key).Append(": ").Append(FormatYamlScalar(val)).Append('\n');
            }
        }

        sb.Append("---\n");

        if (!string.IsNullOrEmpty(body))
        {
            if (!body.StartsWith('\n'))
            {
                sb.Append('\n');
            }

            sb.Append(body);
        }

        return sb.ToString().Replace("\n", lineEnding);
    }

    private static string FormatYamlScalar(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        var needsQuotes = value.Contains(':', StringComparison.Ordinal) ||
                          value.Contains('#', StringComparison.Ordinal) ||
                          value.StartsWith('[') ||
                          value.StartsWith('{') ||
                          value.StartsWith('-') ||
                          value.StartsWith('"') ||
                          value.StartsWith('\'');
        if (!needsQuotes)
        {
            return value;
        }

        var escaped = value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static int ParseFrontmatter(string[] lines, ParsedNoteMetadata result)
    {
        if (lines.Length < 3 || lines[0].Trim() != "---")
        {
            return 0;
        }

        var endIndex = -1;
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Trim() is "---" or "...")
            {
                endIndex = i;
                break;
            }
        }

        if (endIndex < 1)
        {
            return 0;
        }

        var yamlText = string.Join('\n', lines[1..endIndex]);
        try
        {
            var obj = YamlDeserializer.Deserialize<Dictionary<object, object?>>(yamlText);
            if (obj is null)
            {
                return endIndex + 1;
            }

            foreach (var (rawKey, rawValue) in obj)
            {
                var key = rawKey?.ToString()?.Trim();
                if (string.IsNullOrEmpty(key) || rawValue is null)
                {
                    continue;
                }

                if (key.Equals("tags", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("tag", StringComparison.OrdinalIgnoreCase))
                {
                    ExtractStringList(rawValue, result.Tags, stripLeadingHash: true);
                    result.Frontmatter[key] = string.Join(", ", result.Tags);
                }
                else if (key.Equals("aliases", StringComparison.OrdinalIgnoreCase) ||
                         key.Equals("alias", StringComparison.OrdinalIgnoreCase))
                {
                    ExtractStringList(rawValue, result.Aliases, stripLeadingHash: false);
                    result.Frontmatter[key] = string.Join(", ", result.Aliases);
                }
                else if (key.Equals("title", StringComparison.OrdinalIgnoreCase))
                {
                    var titleVal = rawValue.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(titleVal))
                    {
                        result.Title = titleVal;
                        result.Frontmatter[key] = titleVal;
                    }
                }
                else
                {
                    result.Frontmatter[key] = rawValue.ToString()?.Trim() ?? string.Empty;
                }
            }
        }
        catch
        {
            // Ignore malformed YAML frontmatter and treat body normally.
        }

        return endIndex + 1;
    }

    private static void ExtractStringList(object rawValue, List<string> target, bool stripLeadingHash)
    {
        if (rawValue is IEnumerable<object> list)
        {
            foreach (var item in list)
            {
                AddToken(item?.ToString(), target, stripLeadingHash);
            }
        }
        else
        {
            var text = rawValue.ToString();
            if (!string.IsNullOrWhiteSpace(text))
            {
                foreach (var part in text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
                {
                    AddToken(part, target, stripLeadingHash);
                }
            }
        }
    }

    private static void AddToken(string? value, List<string> target, bool stripLeadingHash)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var cleaned = value.Trim();
        if (stripLeadingHash)
        {
            cleaned = cleaned.TrimStart('#').Trim('/');
        }

        if (!string.IsNullOrEmpty(cleaned) && !target.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
        {
            target.Add(cleaned);
        }
    }

    private static bool IsCodeFence(string trimmedLine, out char fenceChar)
    {
        if (trimmedLine.StartsWith("```", StringComparison.Ordinal))
        {
            fenceChar = '`';
            return true;
        }

        if (trimmedLine.StartsWith("~~~", StringComparison.Ordinal))
        {
            fenceChar = '~';
            return true;
        }

        fenceChar = '\0';
        return false;
    }

    private static bool IsPureHexColor(string tag)
    {
        if (tag.Length is not (3 or 6 or 8))
        {
            return false;
        }

        foreach (var c in tag)
        {
            var isHex = (c is >= '0' and <= '9') || (c is >= 'a' and <= 'f') || (c is >= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
