using System.Collections.ObjectModel;
using Com.MdNotebook.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.MdNotebook.App.ViewModels;

public sealed partial class FileTreeNodeViewModel : ObservableObject
{
    private bool _isExpanded;
    private bool _isVisible = true;

    public string Name { get; }
    public string FullPath { get; }
    public string RelativePath { get; }
    public bool IsFolder { get; }
    public string Glyph => IsFolder ? "\uE8B7" : "\uE8A5";
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
    public bool IsVisible { get => _isVisible; set => SetProperty(ref _isVisible, value); }
    public ObservableCollection<FileTreeNodeViewModel> Children { get; } = [];

    public FileTreeNodeViewModel(VaultItem item)
    {
        Name = item.Name;
        FullPath = item.FullPath;
        RelativePath = item.RelativePath;
        IsFolder = item.IsFolder;

        foreach (var child in item.Children)
        {
            Children.Add(new FileTreeNodeViewModel(child));
        }
    }

    /// <summary>套用檔名篩選，回傳節點本身是否可見。父節點符合時會連帶顯示整個子樹。</summary>
    public bool ApplyFilter(string? query, bool ancestorMatched = false)
    {
        var trimmed = query?.Trim();
        var selfMatched = ancestorMatched ||
                          string.IsNullOrEmpty(trimmed) ||
                          Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase);

        var anyChildVisible = false;
        foreach (var child in Children)
        {
            anyChildVisible |= child.ApplyFilter(trimmed, selfMatched);
        }

        IsVisible = selfMatched || anyChildVisible;
        if (!string.IsNullOrEmpty(trimmed) && IsVisible && IsFolder)
        {
            IsExpanded = true;
        }

        return IsVisible;
    }

    public FileTreeNodeViewModel? FindByRelativePath(string relativePath)
    {
        if (string.Equals(RelativePath, relativePath, StringComparison.OrdinalIgnoreCase))
        {
            return this;
        }

        foreach (var child in Children)
        {
            var found = child.FindByRelativePath(relativePath);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
