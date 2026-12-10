using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class MarkdownParserServiceTests
{
    private readonly MarkdownParserService _parser = new();

    [Fact]
    public void Parse_ExtractsFrontmatterHeadingsLinksTagsAndWordCount()
    {
        var md = """
            ---
            title: 系統架構
            tags:
              - 開發/架構
              - WinUI3
            aliases:
              - Architecture
              - 架構設計
            ---

            # 系統架構

            這是一份關於 [[核心服務|Core]] 與 [[資料庫設計#Schema]] 的筆記 #筆記/重點。

            ```csharp
            // [[忽略程式碼區塊內的連結]] #忽略標籤
            var color = "#FF00AA";
            ```

            ## 子章節
            行內程式碼 `[[忽略行內]]` 不應計入。
            """;

        var meta = _parser.Parse(md, "fallback");

        Assert.Equal("系統架構", meta.Title);
        Assert.Contains("Architecture", meta.Aliases);
        Assert.Contains("架構設計", meta.Aliases);
        Assert.Contains("開發/架構", meta.Tags);
        Assert.Contains("WinUI3", meta.Tags);
        Assert.Contains("筆記/重點", meta.Tags);
        Assert.DoesNotContain("忽略標籤", meta.Tags);
        Assert.DoesNotContain("FF00AA", meta.Tags);

        Assert.Equal(2, meta.Headings.Count);
        Assert.Equal(1, meta.Headings[0].Level);
        Assert.Equal("系統架構", meta.Headings[0].Text);
        Assert.Equal(2, meta.Headings[1].Level);
        Assert.Equal("子章節", meta.Headings[1].Text);

        Assert.Equal(2, meta.OutgoingLinks.Count);
        Assert.Equal("核心服務", meta.OutgoingLinks[0].TargetName);
        Assert.Equal("Core", meta.OutgoingLinks[0].DisplayAlias);
        Assert.Equal("資料庫設計", meta.OutgoingLinks[1].TargetName);
        Assert.Equal("Schema", meta.OutgoingLinks[1].HeadingAnchor);
        Assert.True(meta.WordCount > 10);
    }

    [Fact]
    public void RewriteWikiLinks_UpdatesMatchingLinksPreservingAliasAndAnchor()
    {
        var input = "請參考 [[舊筆記]]、[[舊筆記|別名]]、[[舊筆記#第一章|連結]] 與 [[其他筆記]]。";
        var output = _parser.RewriteWikiLinks(input, "舊筆記", "新筆記");

        Assert.Equal("請參考 [[新筆記]]、[[新筆記|別名]]、[[新筆記#第一章|連結]] 與 [[其他筆記]]。", output);
    }

    [Fact]
    public void ExtractAndUpdateFrontmatter_RoundTripsPropertiesAndPreservesBody()
    {
        var original = """
            ---
            title: 舊標題
            tags:
              - 開發
              - WinUI3
            ---

            # 內文標題

            內文段落。
            """;

        var props = _parser.ExtractFrontmatterProperties(original);
        Assert.Equal(2, props.Count);
        Assert.Equal("title", props[0].Key);
        Assert.Equal("舊標題", props[0].Value);
        Assert.Equal("tags", props[1].Key);
        Assert.True(props[1].IsList);

        var updatedProps = new List<FrontmatterProperty>
        {
            new("title", "新標題"),
            new("tags", "開發, 筆記, v1.2", IsList: true),
            new("author", "MDNotebook"),
        };

        var updated = _parser.UpdateFrontmatter(original, updatedProps);
        var reparsed = _parser.Parse(updated, "fallback");

        Assert.Equal("新標題", reparsed.Title);
        Assert.Contains("v1.2", reparsed.Tags);
        Assert.Equal("MDNotebook", reparsed.Frontmatter["author"]);
        Assert.Contains("# 內文標題", updated);
        Assert.Contains("內文段落。", updated);

        // Clearing all properties removes frontmatter block while keeping body
        var stripped = _parser.UpdateFrontmatter(updated, []);
        Assert.DoesNotContain("---", stripped);
        Assert.Contains("# 內文標題", stripped);
    }
}
