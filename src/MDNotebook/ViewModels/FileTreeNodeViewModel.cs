using System.Collections.ObjectModel;
using Com.MdNotebook.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.MdNotebook.App.ViewModels;

public sealed partial class FileTreeNodeViewModel : ObservableObject
{
    private bool _isExpanded;

    public string Name { get; }
    public string FullPath { get; }
    public string RelativePath { get; }
    public bool IsFolder { get; }
    public string Glyph => IsFolder ? "\uE8B7" : "\uE8A5";
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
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
}
