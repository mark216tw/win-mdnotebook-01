using System.Text.RegularExpressions;
using Com.MdNotebook.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.MdNotebook.App.ViewModels;

/// <summary>全文搜尋與批次取代面板的操作。</summary>
public sealed class SearchViewModel(MainViewModel main) : ObservableObject
{
    private string _replaceStatus = string.Empty;

    public MainViewModel Main { get; } = main;

    public string ReplaceStatus { get => _replaceStatus; private set => SetProperty(ref _replaceStatus, value); }

    public Task SearchAsync(string query, bool useRegex, bool caseSensitive)
    {
        Apply(query, useRegex, caseSensitive);
        return Main.ExecuteSearchAsync();
    }

    /// <summary>邊打邊搜。回傳 false 表示這次不必搜尋。</summary>
    public bool ShouldSearchWhileTyping(string query, bool useRegex)
    {
        if (!Main.HasOpenVault)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(Main.SearchTagFilter))
        {
            Main.ClearSearchResults();
            return false;
        }

        // 打到一半的正規表示式不必跳錯誤，等能解析了再搜尋。
        return !useRegex || IsValidRegex(query);
    }

    /// <summary>計算取代範圍；沒有可取代的內容時回傳 null。</summary>
    public async Task<(int FileCount, int OccurrenceCount)?> PreviewReplaceAsync(
        string query,
        string replacement,
        bool useRegex,
        bool caseSensitive)
    {
        Apply(query, useRegex, caseSensitive);
        Main.ReplaceQuery = replacement;
        ReplaceStatus = string.Empty;
        if (!Main.HasOpenVault || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var preview = await Main.PreviewBatchReplaceAsync();
        if (preview.OccurrenceCount == 0)
        {
            ReplaceStatus = "找不到符合的內容可取代。";
            return null;
        }

        return preview;
    }

    public async Task ReplaceAllAsync()
    {
        BatchReplaceResult result = await Main.ExecuteBatchReplaceAsync();
        ReplaceStatus = $"已完成：於 {result.ModifiedFileCount} 篇筆記中取代 {result.TotalReplacementCount} 處。";
    }

    private void Apply(string query, bool useRegex, bool caseSensitive)
    {
        Main.SearchQuery = query;
        Main.SearchUseRegex = useRegex;
        Main.SearchCaseSensitive = caseSensitive;
    }

    private static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
