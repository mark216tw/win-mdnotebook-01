using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using Xunit;

namespace Com.MdNotebook.Tests;

public sealed class WindowBoundsHelperTests
{
    [Fact]
    public void EnsureVisibleBounds_ClampsOffscreenWindowBackIntoPrimaryWorkArea()
    {
        var primary = new RectInt(0, 0, 1920, 1040);
        var offscreen = new RectInt(4000, 2000, 1200, 800);

        var clamped = WindowBoundsHelper.EnsureVisibleBounds(offscreen, [primary], primary);

        Assert.True(clamped.X >= primary.X);
        Assert.True(clamped.Y >= primary.Y);
        Assert.True(clamped.Right <= primary.Right);
        Assert.True(clamped.Bottom <= primary.Bottom);
    }

    [Fact]
    public void EnsureVisibleBounds_EnforcesMinimumSize()
    {
        var primary = new RectInt(0, 0, 1920, 1040);
        var tiny = new RectInt(100, 100, 300, 200);

        var result = WindowBoundsHelper.EnsureVisibleBounds(tiny, [primary], primary);

        Assert.Equal(WindowBoundsHelper.MinWidth, result.Width);
        Assert.Equal(WindowBoundsHelper.MinHeight, result.Height);
    }

    [Theory]
    [InlineData(800, true)]
    [InlineData(979, true)]
    [InlineData(1100, false)]
    public void PaneLayout_DetectsNarrowWindow(double width, bool expected) =>
        Assert.Equal(expected, PaneLayoutHelper.IsNarrow(width, 232, 280));

    [Theory]
    [InlineData(1200, 500, 500)]
    [InlineData(800, 500, 322)]
    [InlineData(500, 280, 180)]
    public void PaneLayout_FitsSinglePane(double width, double pane, double expected) =>
        Assert.Equal(expected, PaneLayoutHelper.FitPaneWidth(width, pane, 180));
}
