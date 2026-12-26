namespace Com.MdNotebook.Core.Services;

/// <summary>視窗變窄時側欄的寬度計算。單位為有效像素。</summary>
public static class PaneLayoutHelper
{
    /// <summary>低於這個寬度時，編輯器工具列會直向堆疊、內文看不到。</summary>
    public const double MinEditorWidth = 420;

    // 左側功能列與兩條分隔線。
    private const double ChromeWidth = 48 + 5 + 5;

    /// <summary>兩側欄同時開啟時，編輯區是否不夠寬。</summary>
    public static bool IsNarrow(double windowWidth, double leftPaneWidth, double rightPaneWidth) =>
        windowWidth - ChromeWidth - leftPaneWidth - rightPaneWidth < MinEditorWidth;

    /// <summary>只開一側時的顯示寬度：盡量保留編輯區，但不小於側欄下限。</summary>
    public static double FitPaneWidth(double windowWidth, double paneWidth, double minPaneWidth) =>
        Math.Max(minPaneWidth, Math.Min(paneWidth, windowWidth - ChromeWidth - MinEditorWidth));
}
