namespace Com.MdNotebook.Core.Models;

public sealed class WindowStateSettings
{
    public int X { get; set; } = 100;
    public int Y { get; set; } = 100;
    public int Width { get; set; } = 1400;
    public int Height { get; set; } = 860;
    public bool IsMaximized { get; set; }
    public bool HasSavedPosition { get; set; }
    public double LeftPaneWidth { get; set; } = 260;
    public double RightPaneWidth { get; set; } = 280;
    public bool IsLeftPaneOpen { get; set; } = true;
    public bool IsRightPaneOpen { get; set; } = true;
}
