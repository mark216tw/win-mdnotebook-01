using Com.MdNotebook.Core.Helpers;
using Com.MdNotebook.Core.Models;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class FuzzyMatcherAndSearchSegmentTests
{
    [Theory]
    [InlineData("", "任何文字", true)]
    [InlineData("專案", "專案規劃", true)]
    [InlineData("規劃", "專案規劃", true)]
    [InlineData("zy", "專案規劃", false)]
    [InlineData("p", "Project Plan", true)]
    public void FuzzyMatcher_MatchesSubsequence(string query, string text, bool expected)
    {
        Assert.Equal(expected, FuzzyMatcher.IsMatch(query, text));
    }

    [Fact]
    public void FuzzyMatcher_PrefersContiguousPrefix()
    {
        var prefix = FuzzyMatcher.Score("plan", "planning");
        var scattered = FuzzyMatcher.Score("plan", "personal language notes");
        Assert.True(prefix > scattered);
    }

    [Fact]
    public void SearchMatchLine_SplitsTextAroundMatch()
    {
        var line = new SearchMatchLine(3, "hello world", 6, 5);

        Assert.Equal("hello ", line.BeforeText);
        Assert.Equal("world", line.MatchText);
        Assert.Equal(string.Empty, line.AfterText);
        Assert.True(line.HasMatch);
    }

    [Fact]
    public void SearchMatchLine_ClampsOutOfRangeValues()
    {
        var line = new SearchMatchLine(1, "abc", 10, 5);

        Assert.Equal("abc", line.BeforeText);
        Assert.Equal(string.Empty, line.MatchText);
        Assert.False(line.HasMatch);
    }
}
