using System.Collections.ObjectModel;
using System.Text;
using Com.MdNotebook.App.Helpers;
using Com.MdNotebook.App.Services;
using Com.MdNotebook.Core.Helpers;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    [RelayCommand]
    public async Task ExecuteSearchAsync()
    {
        if (!HasOpenVault)
        {
            return;
        }

        var version = ++_searchVersion;
        try
        {
            ErrorMessage = null;
            var results = await _indexService.SearchAsync(
                SearchQuery,
                SearchUseRegex,
                SearchCaseSensitive,
                string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter,
                string.IsNullOrWhiteSpace(SearchFolderFilter) ? null : SearchFolderFilter);

            if (version != _searchVersion)
            {
                return;
            }

            SearchResults.Clear();
            foreach (var r in results)
            {
                SearchResults.Add(r);
            }

            var totalMatches = results.Sum(r =>
            {
                var count = r.Matches.Count(m => m.HasMatch);
                return count > 0 ? count : 1;
            });
            SearchResultSummary = results.Count == 0
                ? ResourceHelper.GetString("Search_NoResults", "找不到符合的筆記內容")
                : ResourceHelper.Format("Search_ResultSummary", results.Count, totalMatches);
        }
        catch (Exception ex) when (version == _searchVersion)
        {
            ErrorMessage = $"搜尋語法錯誤：{ex.Message} 請修正正規表示式，或關閉 Regex 再搜尋。";
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "忽略過期的搜尋錯誤");
        }
    }

    public void ClearSearchResults()
    {
        _searchVersion++;
        SearchQuery = string.Empty;
        SearchResults.Clear();
        SearchResultSummary = string.Empty;
    }

    public async Task FilterByTagAsync(string fullTag)
    {
        SearchTagFilter = fullTag;
        SearchQuery = string.Empty;
        ActiveLeftPanel = LeftPanelKind.Search;
        IsLeftPaneOpen = true;
        await ExecuteSearchAsync();
    }

    public async Task<TemplateRenderResult?> RenderTemplateForActiveNoteAsync(string templateRelativePath)
    {
        if (ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return null;
        }

        return await _templateService.RenderAsync(templateRelativePath, tab.Title);
    }

    public async Task<string> CreateNoteFromTemplateAsync(
        string noteName,
        string? folderRelativePath,
        string templateRelativePath)
    {
        var relativePath = _vaultService.GetUniqueNotePath(noteName, folderRelativePath);
        var title = Path.GetFileNameWithoutExtension(relativePath);
        var rendered = await _templateService.RenderAsync(templateRelativePath, title);
        var created = await _vaultService.CreateNoteAsync(noteName, folderRelativePath, rendered.Content);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(created);
        return created;
    }

    public Task<string> CreateNoteWithDefaultTemplateAsync(string noteName)
    {
        var templatePath = _settingsService.Current.NewNoteTemplatePath;
        if (!string.IsNullOrWhiteSpace(templatePath) &&
            File.Exists(_vaultService.GetFullPath(templatePath)))
        {
            return CreateNoteFromTemplateAsync(noteName, null, templatePath);
        }

        return CreateNoteAsync(noteName);
    }

    public void RequestScrollToLine(int lineNumber)
    {
        ScrollToLineRequested?.Invoke(this, lineNumber);
    }

    public async Task SetSortOrderAsync(FileSortOrder sortOrder)
    {
        _settingsService.Current.FileSortOrder = sortOrder;
        await _settingsService.SaveAsync();
        await RefreshVaultAsync();
    }

    public IReadOnlyList<string> GetAllTagStrings()
    {
        var list = new List<string>();
        CollectTags(TagTree, list);
        return list;
    }

    public void ApplyFileFilter()
    {
        foreach (var node in FileTree)
        {
            node.ApplyFilter(FileFilterText);
        }
    }

    public FileTreeNodeViewModel? FindTreeNode(string relativePath)
    {
        foreach (var node in FileTree)
        {
            var found = node.FindByRelativePath(relativePath);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    public IReadOnlyList<string> GetAllFolderStrings() => _vaultService.GetAllFolderRelativePaths();

    public bool IsBookmarked(string? relativePath) =>
        _settingsService.IsBookmarked(CurrentVaultPath, relativePath);

    public async Task<bool> ToggleBookmarkAsync(string? relativePath)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var isNowBookmarked = _settingsService.ToggleBookmark(CurrentVaultPath, relativePath);
        await _settingsService.SaveAsync();
        RefreshBookmarks();
        return isNowBookmarked;
    }

    public void RefreshBookmarks()
    {
        Bookmarks.Clear();
        if (!HasOpenVault)
        {
            return;
        }

        foreach (var relPath in _settingsService.GetBookmarks(CurrentVaultPath))
        {
            var fullPath = _vaultService.GetFullPath(relPath);
            if (File.Exists(fullPath))
            {
                Bookmarks.Add(new BookmarkItem(relPath, Path.GetFileNameWithoutExtension(relPath)));
            }
        }
    }

    public void TogglePinTab(WorkspaceTabViewModel tab)
    {
        tab.IsPinned = !tab.IsPinned;
        var currentIndex = Tabs.IndexOf(tab);
        if (currentIndex < 0)
        {
            return;
        }

        if (tab.IsPinned)
        {
            // Move pinned tab right after the last already-pinned tab
            var targetIndex = 0;
            while (targetIndex < Tabs.Count && Tabs[targetIndex].IsPinned && Tabs[targetIndex] != tab)
            {
                targetIndex++;
            }

            if (currentIndex != targetIndex)
            {
                Tabs.Move(currentIndex, targetIndex);
            }
        }
        else
        {
            // Move unpinned tab right after all remaining pinned tabs
            var targetIndex = Tabs.Count(t => t.IsPinned);
            if (currentIndex < targetIndex)
            {
                Tabs.Move(currentIndex, targetIndex);
            }
        }
    }

    public async Task OpenInSplitViewAsync(string relativePath)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        var existing = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            var content = await _vaultService.ReadNoteAsync(relativePath);
            var meta = _parserService.Parse(content, Path.GetFileNameWithoutExtension(relativePath));
            existing = new WorkspaceTabViewModel
            {
                Kind = TabKind.Note,
                Title = Path.GetFileNameWithoutExtension(relativePath),
                RelativePath = relativePath,
                Content = content,
                IsDirty = false,
                ViewMode = _settingsService.Current.DefaultEditorMode,
                WordCount = meta.WordCount,
                LineCount = meta.LineCount,
                LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(relativePath),
            };
            Tabs.Add(existing);
        }

        SecondaryTab = existing;
    }

    public void CloseSplitView()
    {
        SecondaryTab = null;
    }

    public async Task<(int FileCount, int OccurrenceCount)> PreviewBatchReplaceAsync()
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(SearchQuery))
        {
            return (0, 0);
        }

        await SaveDirtyTabsAsync();
        return await _indexService.CountOccurrencesAsync(
            SearchQuery,
            SearchUseRegex,
            SearchCaseSensitive,
            string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter,
            string.IsNullOrWhiteSpace(SearchFolderFilter) ? null : SearchFolderFilter);
    }

    public async Task<BatchReplaceResult> ExecuteBatchReplaceAsync()
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(SearchQuery))
        {
            return new BatchReplaceResult();
        }

        await SaveDirtyTabsAsync();
        var result = await _indexService.ReplaceInVaultAsync(
            SearchQuery,
            ReplaceQuery,
            SearchUseRegex,
            SearchCaseSensitive,
            string.IsNullOrWhiteSpace(SearchTagFilter) ? null : SearchTagFilter,
            string.IsNullOrWhiteSpace(SearchFolderFilter) ? null : SearchFolderFilter);

        if (result.ModifiedFileCount > 0)
        {
            foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
            {
                if (result.UpdatedContents.TryGetValue(tab.RelativePath!, out var updatedContent))
                {
                    ReplaceTabContent(tab, updatedContent);
                    tab.IsDirty = false;
                    tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
                }
            }

            await RefreshIndexDerivedDataAsync();
            await ExecuteSearchAsync();
        }

        return result;
    }

    public Task<List<OrphanAttachmentItem>> FindOrphanAttachmentsAsync()
    {
        if (!HasOpenVault)
        {
            return Task.FromResult(new List<OrphanAttachmentItem>());
        }

        return _vaultService.FindOrphanAttachmentsAsync(_settingsService.Current.AttachmentsFolder);
    }

    public int DeleteOrphanAttachments(IEnumerable<string> relativePaths)
    {
        if (!HasOpenVault)
        {
            return 0;
        }

        return _vaultService.DeleteAttachments(relativePaths);
    }

    private void OnActiveTabChanged(WorkspaceTabViewModel? value)
    {
        StatusCursorText = string.Empty;
        if (value is { Kind: TabKind.Note })
        {
            UpdateStatusBar(value);
            ActiveNoteContentLoaded?.Invoke(this, value);
            _ = RefreshActiveNoteInspectorsAsync(
                value,
                includeUnlinkedMentions: IsRightPaneOpen && ActiveRightPanel == RightPanelKind.Backlinks,
                includeLocalGraph: IsRightPaneOpen && ActiveRightPanel == RightPanelKind.LocalGraph);
        }
        else
        {
            OutlineHeadings.Clear();
            Backlinks.Clear();
            UnlinkedMentions.Clear();
            OutgoingLinks.Clear();
            LocalGraphData = new GraphData();
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task RefreshActiveNoteInspectorsAsync(
        WorkspaceTabViewModel? tab = null,
        bool includeUnlinkedMentions = true,
        bool includeLocalGraph = true)
    {
        tab ??= ActiveTab;
        if (tab is null || tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        var parsed = _parserService.Parse(tab.Content, tab.Title);
        UpdateOutlineFromParsed(parsed);

        var allBacklinks = await _indexService.GetBacklinksAsync(
            tab.RelativePath,
            includeUnlinkedMentions: includeUnlinkedMentions);
        if (ActiveTab != tab)
        {
            return;
        }

        Backlinks.Clear();
        if (includeUnlinkedMentions)
        {
            UnlinkedMentions.Clear();
        }

        foreach (var b in allBacklinks)
        {
            if (b.IsUnlinkedMention)
            {
                UnlinkedMentions.Add(b);
            }
            else
            {
                Backlinks.Add(b);
            }
        }

        var outgoing = await _indexService.GetOutgoingLinksAsync(tab.RelativePath);
        if (ActiveTab != tab)
        {
            return;
        }

        OutgoingLinks.Clear();
        foreach (var link in outgoing)
        {
            OutgoingLinks.Add(link);
        }

        if (includeLocalGraph)
        {
            var localGraph = await _indexService.GetLocalGraphAsync(
                tab.RelativePath,
                _settingsService.Current.LocalGraphDepth);
            if (ActiveTab != tab)
            {
                return;
            }

            LocalGraphData = localGraph;
            GraphDataUpdated?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateOutlineFromParsed(ParsedNoteMetadata parsed)
    {
        OutlineHeadings.Clear();
        foreach (var heading in parsed.Headings)
        {
            OutlineHeadings.Add(heading);
        }
    }

    private void UpdateStatusBar(WorkspaceTabViewModel tab)
    {
        StatusSaveText = tab.IsDirty
            ? ResourceHelper.GetString("Status_Unsaved", "未儲存")
            : ResourceHelper.GetString("Status_Saved", "已儲存");
        StatusWordCountText = ResourceHelper.Format("Status_WordsFormat", tab.WordCount);
        StatusLineCountText = ResourceHelper.Format("Status_LinesFormat", tab.LineCount);
        StatusModeText = tab.ViewMode switch
        {
            EditorViewMode.Reading => ResourceHelper.GetString("Mode_Reading", "閱讀模式"),
            EditorViewMode.Source => ResourceHelper.GetString("Mode_Source", "原始碼"),
            _ => ResourceHelper.GetString("Mode_LivePreview", "即時預覽"),
        };
    }

    private async Task ScheduleBackgroundParseAsync(WorkspaceTabViewModel tab, string contentSnapshot)
    {
        CancelPendingParse(tab);
        var cts = new CancellationTokenSource();
        _parseTokens[tab] = cts;
        var token = cts.Token;

        try
        {
            await Task.Delay(120, token);
            var title = tab.Title;
            var meta = await Task.Run(() => _parserService.Parse(contentSnapshot, title), token);
            if (token.IsCancellationRequested || !string.Equals(tab.Content, contentSnapshot, StringComparison.Ordinal))
            {
                return;
            }

            tab.WordCount = meta.WordCount;
            tab.LineCount = meta.LineCount;
            if (ActiveTab == tab)
            {
                UpdateOutlineFromParsed(meta);
                UpdateStatusBar(tab);
            }
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "背景解析筆記失敗：{Path}", tab.RelativePath);
        }
        finally
        {
            if (_parseTokens.TryGetValue(tab, out var current) && ReferenceEquals(current, cts))
            {
                _parseTokens.Remove(tab);
            }

            cts.Dispose();
        }
    }

    /// <summary>目前尚未儲存的筆記內容，供當機復原使用。需在 UI 執行緒呼叫。</summary>
    public IReadOnlyList<RecoveryNote> GetUnsavedNotes() =>
        [.. Tabs
            .Where(t => t.Kind == TabKind.Note && t.IsDirty && !string.IsNullOrEmpty(t.RelativePath))
            .Select(t => new RecoveryNote(CurrentVaultPath, t.RelativePath!, t.Content))];

    private async Task ScheduleAutoSaveAsync(WorkspaceTabViewModel tab)
    {
        CancelAutoSave(tab);
        var cts = new CancellationTokenSource();
        _autoSaveTokens[tab] = cts;
        var token = cts.Token;
        var delayMs = Math.Clamp(_settingsService.Current.AutoSaveDelaySeconds, 1, 30) * 1000;

        try
        {
            await Task.Delay(delayMs, token);
            if (!token.IsCancellationRequested && tab.IsDirty && Tabs.Contains(tab))
            {
                await SaveTabAsync(tab);
            }
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "自動儲存失敗：{Path}", tab.RelativePath);
        }
        finally
        {
            if (_autoSaveTokens.TryGetValue(tab, out var current) && ReferenceEquals(current, cts))
            {
                _autoSaveTokens.Remove(tab);
            }

            cts.Dispose();
        }
    }

    private void CancelAutoSave(WorkspaceTabViewModel tab)
    {
        if (_autoSaveTokens.Remove(tab, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelPendingParse(WorkspaceTabViewModel tab)
    {
        if (_parseTokens.Remove(tab, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void CancelAllPendingTimers()
    {
        foreach (var cts in _autoSaveTokens.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _autoSaveTokens.Clear();

        foreach (var cts in _parseTokens.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _parseTokens.Clear();
    }

    private static void SyncFileTreeNodes(
        ObservableCollection<FileTreeNodeViewModel> target,
        IReadOnlyList<VaultItem> source)
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            var existing = target[i];
            var stillPresent = false;
            for (var j = 0; j < source.Count; j++)
            {
                if (IsSameTreeNode(existing, source[j]))
                {
                    stillPresent = true;
                    break;
                }
            }

            if (!stillPresent)
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            var existingIndex = -1;
            for (var j = i; j < target.Count; j++)
            {
                if (IsSameTreeNode(target[j], item))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                if (existingIndex != i)
                {
                    target.Move(existingIndex, i);
                }

                if (target[i].IsFolder)
                {
                    SyncFileTreeNodes(target[i].Children, item.Children);
                }
            }
            else
            {
                target.Insert(i, new FileTreeNodeViewModel(item));
            }
        }
    }

    private static bool IsSameTreeNode(FileTreeNodeViewModel node, VaultItem item) =>
        node.IsFolder == item.IsFolder &&
        string.Equals(node.FullPath, item.FullPath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(node.RelativePath, item.RelativePath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(node.Name, item.Name, StringComparison.Ordinal);

    private void RefreshRecentVaults()
    {
        RecentVaults.Clear();
        foreach (var path in _settingsService.Current.RecentVaultPaths)
        {
            RecentVaults.Add(path);
        }
    }

    private static void CollectTags(IEnumerable<TagNode> nodes, List<string> target)
    {
        foreach (var node in nodes)
        {
            target.Add(node.FullTag);
            CollectTags(node.Children, target);
        }
    }
}
