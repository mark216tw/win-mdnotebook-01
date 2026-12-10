using System.Text;
using Com.MdNotebook.App.ViewModels;
using Com.MdNotebook.App.Views.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Com.MdNotebook.App.Views;

public sealed partial class MainWindow
{
    private async Task ExportTabToPdfAsync(MarkdownEditorView editor, WorkspaceTabViewModel? tab)
    {
        if (tab is not { Kind: TabKind.Note })
        {
            return;
        }

        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = tab.Title,
        };
        picker.FileTypeChoices.Add("PDF 文件", [".pdf"]);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        var file = await picker.PickSaveFileAsync();
        if (file is null)
        {
            return;
        }

        try
        {
            var ok = await editor.ExportToPdfAsync(file.Path);
            if (!ok)
            {
                _viewModel.ErrorMessage = "匯出 PDF 失敗，請確認編輯器已載入完成。";
            }
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"匯出 PDF 失敗：{ex.Message}";
        }
    }

    private async Task ExportTabToHtmlAsync(MarkdownEditorView editor, WorkspaceTabViewModel? tab)
    {
        if (tab is not { Kind: TabKind.Note })
        {
            return;
        }

        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = tab.Title,
        };
        picker.FileTypeChoices.Add("HTML 網頁", [".html"]);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        var file = await picker.PickSaveFileAsync();
        if (file is null)
        {
            return;
        }

        try
        {
            var html = await editor.GetStandaloneHtmlAsync(tab.Title);
            if (string.IsNullOrEmpty(html))
            {
                _viewModel.ErrorMessage = "匯出 HTML 失敗，請確認編輯器已載入完成。";
                return;
            }

            await File.WriteAllTextAsync(file.Path, html, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = $"匯出 HTML 失敗：{ex.Message}";
        }
    }
}
