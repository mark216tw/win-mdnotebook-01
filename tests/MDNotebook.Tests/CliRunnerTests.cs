using System.Text;
using System.Text.Json;
using Com.MdNotebook.Cli;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class CliRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mdnb-cli-" + Guid.NewGuid().ToString("N"));
    private readonly string _vault;

    public CliRunnerTests()
    {
        _vault = Path.Combine(_root, "vault");
        Write("Home.md", "# Home\n\nsee [[專案/會議]] #work/plan\n");
        Write("專案/會議.md", "# 會議\n\n討論預算\n");
        Write("舊/會議.md", "舊的");
        Write("Templates/週報.md", "# {{title}}\n{{cursor}}本週");
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(_vault, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string Read(string relativePath) => File.ReadAllText(Path.Combine(_vault, relativePath));

    private async Task<(int Code, string Output, string Error)> RunWithInputAsync(string input, params string[] args)
    {
        using var output = new StringWriter { NewLine = "\n" };
        using var error = new StringWriter { NewLine = "\n" };
        using var reader = new StringReader(input);
        var environment = new CliEnvironment(
            output,
            error,
            reader,
            Path.Combine(_root, "settings.json"),
            Path.Combine(_root, "indexes"),
            _vault);
        var code = await new CliRunner(environment).RunAsync(args);
        return (code, output.ToString(), error.ToString());
    }

    private Task<(int Code, string Output, string Error)> RunAsync(params string[] args) => RunWithInputAsync(string.Empty, args);

    [Fact]
    public async Task List_FiltersByFolder()
    {
        var result = await RunAsync("list", "專案");

        Assert.Equal(0, result.Code);
        Assert.Equal("專案/會議.md\n", result.Output);
    }

    [Fact]
    public async Task Show_RejectsAmbiguousNameButAcceptsPath()
    {
        var ambiguous = await RunAsync("show", "會議");
        Assert.Equal(1, ambiguous.Code);
        Assert.Contains("舊/會議.md", ambiguous.Error, StringComparison.Ordinal);

        var exact = await RunAsync("show", "專案/會議");
        Assert.Contains("討論預算", exact.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IndexCommands_ReportSearchTagsAndLinks()
    {
        var search = await RunAsync("search", "預算", "--json");
        Assert.Equal(0, search.Code);
        using var json = JsonDocument.Parse(search.Output);
        Assert.Equal("專案/會議.md", json.RootElement[0].GetProperty("path").GetString());

        Assert.Contains("#work/plan\t1", (await RunAsync("tags")).Output, StringComparison.Ordinal);
        Assert.Contains("專案/會議", (await RunAsync("links", "Home")).Output, StringComparison.Ordinal);
        Assert.StartsWith("Home.md:3:", (await RunAsync("backlinks", "專案/會議")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_NeverOverwritesAndRendersTemplate()
    {
        var copy = await RunAsync("new", "Home", "--content", "second");
        Assert.Equal("Home 1.md\n", copy.Output);
        Assert.StartsWith("# Home", Read("Home.md"), StringComparison.Ordinal);

        await RunAsync("new", "第一週", "--template", "週報");
        Assert.Equal("# 第一週\n本週", Read("第一週.md"));
    }

    [Fact]
    public async Task Append_KeepsLineEndingsAndReadsStdin()
    {
        Write("crlf.md", "a\r\nb");

        var result = await RunWithInputAsync("c\nd\n", "append", "crlf", "--stdin");

        Assert.Equal(0, result.Code);
        Assert.Equal("a\r\nb\r\nc\r\nd\r\n", Read("crlf.md"));
    }

    [Fact]
    public async Task Append_LeavesNonUtf8FileUntouched()
    {
        var path = Path.Combine(_vault, "big5.md");
        byte[] original = [0xA4, 0xA4, 0xA4, 0xE5];
        File.WriteAllBytes(path, original);

        var result = await RunAsync("append", "big5", "x");

        Assert.Equal(1, result.Code);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Daily_CreatesOnceThenAppends()
    {
        await RunAsync("daily", "--date", "2026-01-02");
        var result = await RunAsync("daily", "--date", "2026-01-02", "--append", "- 記一筆");

        Assert.Equal("Daily/2026-01-02.md\n", result.Output);
        var content = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_vault, "Daily", "2026-01-02.md")));
        Assert.EndsWith("- 記一筆\n", content.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2, "nope")]
    [InlineData(2, "list", "--regex")]
    [InlineData(2, "new", "a/b")]
    [InlineData(2, "search")]
    [InlineData(2, "daily", "--date", "yesterday")]
    [InlineData(1, "show", "../secret")]
    [InlineData(1, "new", "x", "--folder", "../outside")]
    [InlineData(1, "search", "(", "--regex")]
    public async Task InvalidInput_FailsWithExitCode(int expected, params string[] args)
    {
        var result = await RunAsync(args);

        Assert.Equal(expected, result.Code);
        Assert.NotEmpty(result.Error);
    }

    [Fact]
    public async Task MissingVault_IsNotCreated()
    {
        var missing = Path.Combine(_root, "typo");

        var result = await RunAsync("list", "--vault", missing);

        Assert.Equal(1, result.Code);
        Assert.False(Directory.Exists(missing));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }
}
