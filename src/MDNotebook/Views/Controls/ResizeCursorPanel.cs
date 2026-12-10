using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views.Controls;

public sealed class ResizeCursorPanel : Panel
{
    public ResizeCursorPanel()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
    }
}
