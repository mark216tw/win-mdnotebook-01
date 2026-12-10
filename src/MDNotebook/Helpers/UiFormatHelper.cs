using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Windows.UI.Text;

namespace Com.MdNotebook.App.Helpers;

public static class UiFormatHelper
{
    public static Thickness HeadingPadding(int level)
    {
        var indent = Math.Max(0, Math.Min(level, 6) - 1) * 12;
        return new Thickness(4 + indent, 4, 4, 4);
    }

    public static FontWeight HeadingFontWeight(int level) =>
        level <= 1 ? FontWeights.SemiBold : FontWeights.Normal;

    public static double HeadingOpacity(int level) =>
        level >= 4 ? 0.8 : 1.0;
}
