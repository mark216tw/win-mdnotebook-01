using Com.MdNotebook.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Com.MdNotebook.App.Views.Controls;

public sealed partial class MarkdownEditorView : UserControl
{
    private void SendFormatAction(string action)
    {
        if (!_isReady)
        {
            return;
        }

        if (_currentMode == EditorViewMode.Reading)
        {
            SetMode(EditorViewMode.LivePreview);
            ViewModeChanged?.Invoke(this, EditorViewMode.LivePreview);
        }

        PostMessage(new { type = "formatAction", action });
        FocusEditor();
    }

    private void UpdateModeButtonVisuals()
    {
        var activeStyle = Application.Current.Resources["ActiveModeSegmentButtonStyle"] as Style;
        var normalStyle = Application.Current.Resources["ModeSegmentButtonStyle"] as Style;

        ModeLiveButton.Style = _currentMode == EditorViewMode.LivePreview ? activeStyle : normalStyle;
        ModeSourceButton.Style = _currentMode == EditorViewMode.Source ? activeStyle : normalStyle;
        ModeReadingButton.Style = _currentMode == EditorViewMode.Reading ? activeStyle : normalStyle;

        FormatToolbarPanel.Visibility = _currentMode == EditorViewMode.Reading
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void SelectViewMode(EditorViewMode mode)
    {
        if (_currentMode == mode)
        {
            return;
        }

        SetMode(mode);
        ViewModeChanged?.Invoke(this, mode);
    }

    private void OnFormatUndoClick(object sender, RoutedEventArgs e) => SendFormatAction("undo");
    private void OnFormatRedoClick(object sender, RoutedEventArgs e) => SendFormatAction("redo");
    private void OnFormatH1Click(object sender, RoutedEventArgs e) => SendFormatAction("h1");
    private void OnFormatH2Click(object sender, RoutedEventArgs e) => SendFormatAction("h2");
    private void OnFormatH3Click(object sender, RoutedEventArgs e) => SendFormatAction("h3");
    private void OnFormatH4Click(object sender, RoutedEventArgs e) => SendFormatAction("h4");
    private void OnFormatH5Click(object sender, RoutedEventArgs e) => SendFormatAction("h5");
    private void OnFormatH6Click(object sender, RoutedEventArgs e) => SendFormatAction("h6");
    private void OnFormatBoldClick(object sender, RoutedEventArgs e) => SendFormatAction("bold");
    private void OnFormatItalicClick(object sender, RoutedEventArgs e) => SendFormatAction("italic");
    private void OnFormatStrikethroughClick(object sender, RoutedEventArgs e) => SendFormatAction("strikethrough");
    private void OnFormatHighlightClick(object sender, RoutedEventArgs e) => SendFormatAction("highlight");
    private void OnFormatCodeClick(object sender, RoutedEventArgs e) => SendFormatAction("code");
    private void OnFormatBulletListClick(object sender, RoutedEventArgs e) => SendFormatAction("bulletList");
    private void OnFormatOrderedListClick(object sender, RoutedEventArgs e) => SendFormatAction("orderedList");
    private void OnFormatTaskClick(object sender, RoutedEventArgs e) => SendFormatAction("task");
    private void OnFormatQuoteClick(object sender, RoutedEventArgs e) => SendFormatAction("quote");
    private void OnFormatWikiLinkClick(object sender, RoutedEventArgs e) => SendFormatAction("wikilink");
    private void OnFormatLinkClick(object sender, RoutedEventArgs e) => SendFormatAction("link");
    private void OnFormatImageClick(object sender, RoutedEventArgs e) => ImageInsertRequested?.Invoke(this, EventArgs.Empty);
    private void OnFormatCodeBlockClick(object sender, RoutedEventArgs e) => SendFormatAction("codeBlock");
    private void OnFormatTableClick(object sender, RoutedEventArgs e) => SendFormatAction("table");
    private void OnFormatHrClick(object sender, RoutedEventArgs e) => SendFormatAction("hr");
    private void OnFormatMathInlineClick(object sender, RoutedEventArgs e) => SendFormatAction("mathInline");
    private void OnFormatMathBlockClick(object sender, RoutedEventArgs e) => SendFormatAction("mathBlock");
    private void OnFormatMermaidClick(object sender, RoutedEventArgs e) => SendFormatAction("mermaid");
    private void OnFormatCalloutClick(object sender, RoutedEventArgs e) => SendFormatAction("callout");
    private void OnFormatFindClick(object sender, RoutedEventArgs e) => SendFormatAction("find");
    private void OnSelectLiveModeClick(object sender, RoutedEventArgs e) => SelectViewMode(EditorViewMode.LivePreview);
    private void OnSelectSourceModeClick(object sender, RoutedEventArgs e) => SelectViewMode(EditorViewMode.Source);
    private void OnSelectReadingModeClick(object sender, RoutedEventArgs e) => SelectViewMode(EditorViewMode.Reading);
    private void OnBookmarkToggleClick(object sender, RoutedEventArgs e) => BookmarkToggled?.Invoke(this, EventArgs.Empty);
    private void OnExportPdfClick(object sender, RoutedEventArgs e) => ExportPdfRequested?.Invoke(this, EventArgs.Empty);
    private void OnExportHtmlClick(object sender, RoutedEventArgs e) => ExportHtmlRequested?.Invoke(this, EventArgs.Empty);
    private void OnPrintClick(object sender, RoutedEventArgs e) => PrintRequested?.Invoke(this, EventArgs.Empty);
}
