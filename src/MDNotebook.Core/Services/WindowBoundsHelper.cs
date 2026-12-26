using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.Core.Services;

public static class WindowBoundsHelper
{
    public const int MinWidth = 960;
    public const int MinHeight = 640;

    /// <summary>拖拉縮小的下限（有效像素，依螢幕縮放換算）。</summary>
    public const int ResizeMinWidth = 800;
    public const int ResizeMinHeight = 560;

    /// <summary>換算成實體像素，且不超過螢幕工作區。</summary>
    public static int ScaledMinimum(int effective, double scale, int workAreaSize) =>
        Math.Min((int)Math.Round(effective * scale), workAreaSize);

    public static RectInt EnsureVisibleBounds(
        RectInt desired,
        IReadOnlyList<RectInt> workAreas,
        RectInt primaryWorkArea)
    {
        var width = Math.Max(MinWidth, desired.Width);
        var height = Math.Max(MinHeight, desired.Height);

        if (workAreas.Count == 0)
        {
            return CenterIn(primaryWorkArea, width, height);
        }

        var targetArea = FindBestContainingWorkArea(desired, workAreas) ?? primaryWorkArea;

        width = Math.Min(width, targetArea.Width);
        height = Math.Min(height, targetArea.Height);

        var x = desired.X;
        var y = desired.Y;

        if (x + width > targetArea.Right)
        {
            x = targetArea.Right - width;
        }

        if (y + height > targetArea.Bottom)
        {
            y = targetArea.Bottom - height;
        }

        if (x < targetArea.X)
        {
            x = targetArea.X;
        }

        if (y < targetArea.Y)
        {
            y = targetArea.Y;
        }

        return new RectInt(x, y, width, height);
    }

    private static RectInt? FindBestContainingWorkArea(RectInt desired, IReadOnlyList<RectInt> workAreas)
    {
        RectInt? best = null;
        long bestArea = 0;

        foreach (var area in workAreas)
        {
            var intersectLeft = Math.Max(desired.X, area.X);
            var intersectTop = Math.Max(desired.Y, area.Y);
            var intersectRight = Math.Min(desired.Right, area.Right);
            var intersectBottom = Math.Min(desired.Bottom, area.Bottom);

            if (intersectRight > intersectLeft && intersectBottom > intersectTop)
            {
                var overlap = (long)(intersectRight - intersectLeft) * (intersectBottom - intersectTop);
                if (overlap > bestArea)
                {
                    bestArea = overlap;
                    best = area;
                }
            }
        }

        return best;
    }

    private static RectInt CenterIn(RectInt workArea, int width, int height)
    {
        var clampedW = Math.Min(width, workArea.Width);
        var clampedH = Math.Min(height, workArea.Height);
        var x = workArea.X + Math.Max(0, (workArea.Width - clampedW) / 2);
        var y = workArea.Y + Math.Max(0, (workArea.Height - clampedH) / 2);
        return new RectInt(x, y, clampedW, clampedH);
    }
}
