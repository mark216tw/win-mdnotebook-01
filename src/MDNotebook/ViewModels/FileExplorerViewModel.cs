using Com.MdNotebook.App.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.MdNotebook.App.ViewModels;

/// <summary>檔案樹面板的狀態與操作。</summary>
public sealed class FileExplorerViewModel(MainViewModel main) : ObservableObject
{
    private bool _isMultiSelect;

    public MainViewModel Main { get; } = main;

    public bool IsMultiSelect { get => _isMultiSelect; set => SetProperty(ref _isMultiSelect, value); }

    /// <summary>可作為移動目的地的資料夾；資料夾不能移到自己或子資料夾內。</summary>
    public IReadOnlyList<(string Label, string? FolderPath)> GetMoveTargets(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var options = new List<(string Label, string? FolderPath)> { ("（知識庫根目錄）", null) };
        foreach (var folder in Main.VaultService.GetAllFolderRelativePaths())
        {
            var invalid = nodes.Any(n =>
                n.IsFolder &&
                (string.Equals(folder, n.RelativePath, StringComparison.OrdinalIgnoreCase) ||
                 folder.StartsWith(n.RelativePath + "/", StringComparison.OrdinalIgnoreCase)));
            if (!invalid)
            {
                options.Add((folder, folder));
            }
        }

        return options;
    }

    public async Task<bool> MoveAsync(IReadOnlyList<string> relativePaths, string? targetFolder)
    {
        try
        {
            if (relativePaths.Count == 1)
            {
                await Main.MoveItemAsync(relativePaths[0], targetFolder);
            }
            else
            {
                await Main.MoveItemsAsync(relativePaths, targetFolder);
            }

            return true;
        }
        catch (Exception ex)
        {
            Main.ReportError("移動", ex);
            return false;
        }
    }

    /// <summary>拖放完成後搬移檔案；樹狀控制項已先移動節點，失敗時要重新整理。</summary>
    public async Task MoveDroppedAsync(IReadOnlyList<FileTreeNodeViewModel> dragged, FileTreeNodeViewModel? newParent)
    {
        var targetFolder = newParent switch
        {
            null => null,
            { IsFolder: true } => newParent.RelativePath,
            _ => NormalizeFolderPath(Path.GetDirectoryName(newParent.RelativePath)),
        };

        var toMove = dragged
            .Where(n => !string.Equals(
                NormalizeFolderPath(Path.GetDirectoryName(n.RelativePath)),
                targetFolder,
                StringComparison.OrdinalIgnoreCase))
            .Select(n => n.RelativePath)
            .ToList();

        if (toMove.Count == 0 || !await MoveAsync(toMove, targetFolder))
        {
            await Main.RefreshVaultAsync();
        }
    }

    public async Task DuplicateAsync(string relativePath)
    {
        try
        {
            await Main.DuplicateNoteAsync(relativePath);
        }
        catch (Exception ex)
        {
            Main.ReportError("複製筆記", ex);
        }
    }

    public static string DescribeSelection(IReadOnlyList<FileTreeNodeViewModel> nodes)
    {
        var preview = string.Join("\n", nodes.Take(6).Select(n => $"• {n.Name}"));
        return nodes.Count > 6
            ? preview + "\n" + ResourceHelper.Format("Dialog_MultiDeleteMore", nodes.Count - 6)
            : preview;
    }

    private static string? NormalizeFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Replace('\\', '/').Trim('/');
        return normalized.Length == 0 ? null : normalized;
    }
}
