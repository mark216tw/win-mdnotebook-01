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
    public async Task OpenNoteTabAsync(string relativePath, int? targetLine = null, bool activate = true, bool recordHistory = true)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        if (activate)
        {
            TouchRecentNote(relativePath);
        }

        if (recordHistory && !_suppressHistory &&
            ActiveTab is { Kind: TabKind.Note, RelativePath: not null } current &&
            !string.Equals(current.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase))
        {
            _navigationBack.Add((current.RelativePath, null));
            _navigationForward.Clear();
            NotifyHistoryStateChanged();
        }

        var existing = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            if (activate)
            {
                ActiveTab = existing;
            }

            if (targetLine.HasValue)
            {
                ScrollToLineRequested?.Invoke(this, targetLine.Value);
            }

            return;
        }

        var content = await _vaultService.ReadNoteAsync(relativePath);
        var meta = _parserService.Parse(content, Path.GetFileNameWithoutExtension(relativePath));

        var tab = new WorkspaceTabViewModel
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

        Tabs.Add(tab);
        if (activate)
        {
            ActiveTab = tab;
        }

        if (targetLine.HasValue && activate)
        {
            ScrollToLineRequested?.Invoke(this, targetLine.Value);
        }
    }

    public async Task NavigateBackAsync()
    {
        if (_navigationBack.Count == 0)
        {
            return;
        }

        var current = ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active
            ? (active.RelativePath, (int?)null)
            : ((string, int?)?)null;
        var target = _navigationBack[^1];
        _navigationBack.RemoveAt(_navigationBack.Count - 1);
        if (current is not null)
        {
            _navigationForward.Add(current.Value);
        }

        _suppressHistory = true;
        try
        {
            await OpenNoteTabAsync(target.RelativePath, target.Line, recordHistory: false);
        }
        finally
        {
            _suppressHistory = false;
        }

        NotifyHistoryStateChanged();
    }

    public async Task NavigateForwardAsync()
    {
        if (_navigationForward.Count == 0)
        {
            return;
        }

        var current = ActiveTab is { Kind: TabKind.Note, RelativePath: not null } active
            ? (active.RelativePath, (int?)null)
            : ((string, int?)?)null;
        var target = _navigationForward[^1];
        _navigationForward.RemoveAt(_navigationForward.Count - 1);
        if (current is not null)
        {
            _navigationBack.Add(current.Value);
        }

        _suppressHistory = true;
        try
        {
            await OpenNoteTabAsync(target.RelativePath, target.Line, recordHistory: false);
        }
        finally
        {
            _suppressHistory = false;
        }

        NotifyHistoryStateChanged();
    }

    private void NotifyHistoryStateChanged()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    private void TouchRecentNote(string relativePath)
    {
        _recentNotes.RemoveAll(p => string.Equals(p, relativePath, StringComparison.OrdinalIgnoreCase));
        _recentNotes.Insert(0, relativePath);
        if (_recentNotes.Count > 30)
        {
            _recentNotes.RemoveAt(_recentNotes.Count - 1);
        }
    }

    public async Task OpenWikiLinkAsync(string targetName, string? headingAnchor = null)
    {
        if (!HasOpenVault || string.IsNullOrWhiteSpace(targetName))
        {
            return;
        }

        var resolved = _vaultService.ResolveNoteByName(targetName);
        if (resolved is null)
        {
            resolved = await _vaultService.CreateNoteAsync(targetName);
            await RefreshVaultAsync();
        }

        int? targetLine = null;
        if (!string.IsNullOrWhiteSpace(headingAnchor))
        {
            var content = await _vaultService.ReadNoteAsync(resolved);
            var parsed = _parserService.Parse(content, Path.GetFileNameWithoutExtension(resolved));
            var heading = parsed.Headings.FirstOrDefault(h =>
                h.Text.Equals(headingAnchor, StringComparison.OrdinalIgnoreCase));
            targetLine = heading?.LineNumber;
        }

        await OpenNoteTabAsync(resolved, targetLine);
    }

    public void OpenOrFocusGlobalGraphTab()
    {
        if (_globalGraphDirty)
        {
            _ = RefreshGlobalGraphTabAsync();
        }

        var existing = Tabs.FirstOrDefault(t => t.Kind == TabKind.GlobalGraph);
        if (existing is not null)
        {
            ActiveTab = existing;
            return;
        }

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.GlobalGraph,
            Title = ResourceHelper.GetString("Nav_GraphView", "關聯圖譜"),
        };
        Tabs.Add(tab);
        ActiveTab = tab;
    }

    public void OpenOrFocusSettingsTab()
    {
        var existing = Tabs.FirstOrDefault(t => t.Kind == TabKind.Settings);
        if (existing is not null)
        {
            ActiveTab = existing;
            return;
        }

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.Settings,
            Title = ResourceHelper.GetString("Nav_Settings", "設定"),
        };
        Tabs.Add(tab);
        ActiveTab = tab;
    }

    public void OpenOrFocusTemplatesTab()
    {
        var existing = Tabs.FirstOrDefault(t => t.Kind == TabKind.Templates);
        if (existing is not null)
        {
            ActiveTab = existing;
            return;
        }

        var tab = new WorkspaceTabViewModel
        {
            Kind = TabKind.Templates,
            Title = ResourceHelper.GetString("Nav_TemplatesManage", "範本管理"),
        };
        Tabs.Add(tab);
        ActiveTab = tab;
    }

    [RelayCommand]
    public async Task OpenDailyNoteAsync()
    {
        if (!HasOpenVault)
        {
            return;
        }

        var relPath = await _dailyNoteService.OpenOrCreateDailyNoteAsync(_settingsService.Current);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(relPath);
    }

    [RelayCommand]
    public async Task SaveActiveNoteAsync()
    {
        if (ActiveTab is not { Kind: TabKind.Note, RelativePath: not null } tab)
        {
            return;
        }

        await SaveTabAsync(tab);
    }

    public async Task SaveTabAsync(WorkspaceTabViewModel tab)
    {
        if (tab.Kind != TabKind.Note || string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        await FlushPendingEditsAsync();
        CancelAutoSave(tab);
        var content = tab.Content;
        await _vaultService.SaveNoteAsync(tab.RelativePath, content);
        // Anything typed while the write was in flight is still unsaved.
        tab.IsDirty = !string.Equals(tab.Content, content, StringComparison.Ordinal);
        tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath);
        UpdateStatusBar(tab);

        await _indexService.IndexSingleNoteAsync(tab.RelativePath, content);

        // Only refresh data that depends on the saved note. The global graph is
        // rebuilt lazily when the graph tab is next shown, avoiding a full
        // graph rebuild on every autosave.
        await RefreshSummaryForNoteAsync(tab);
        if (ActiveTab == tab)
        {
            // Keep autosave cheap: skip the full-text unlinked-mention scan and
            // the local-graph rebuild here. Those are refreshed when the user
            // opens the corresponding right-side panel or switches notes.
            await RefreshActiveNoteInspectorsAsync(
                tab,
                includeUnlinkedMentions: false,
                includeLocalGraph: false);
        }

        _globalGraphDirty = true;
        NotifyAutocompleteIfChanged();
    }

    private async Task RefreshSummaryForNoteAsync(WorkspaceTabViewModel tab)
    {
        if (string.IsNullOrEmpty(tab.RelativePath))
        {
            return;
        }

        var summary = await _indexService.GetNoteSummaryAsync(tab.RelativePath);
        if (summary is null)
        {
            return;
        }

        for (var i = 0; i < AllNotes.Count; i++)
        {
            if (string.Equals(AllNotes[i].RelativePath, summary.RelativePath, StringComparison.OrdinalIgnoreCase))
            {
                AllNotes[i] = summary;
                return;
            }
        }

        AllNotes.Add(summary);
    }

    private void NotifyAutocompleteIfChanged()
    {
        var builder = new StringBuilder();
        foreach (var note in AllNotes)
        {
            builder.Append(note.RelativePath).Append('\u001f')
                .Append(note.NoteName).Append('\u001f')
                .AppendJoin('\u001e', note.Aliases)
                .Append('\u001d');
        }

        foreach (var tag in GetAllTagStrings())
        {
            builder.Append(tag).Append('\u001d');
        }

        var signature = builder.ToString();
        if (string.Equals(signature, _autocompleteSignature, StringComparison.Ordinal))
        {
            return;
        }

        _autocompleteSignature = signature;
        AutocompleteDataUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyTabClosed(WorkspaceTabViewModel tab)
    {
        CancelAutoSave(tab);
        CancelPendingParse(tab);
        if (tab.Kind == TabKind.Note && !string.IsNullOrEmpty(tab.RelativePath))
        {
            NoteTabClosed?.Invoke(this, tab.Id);
        }
    }

    public void HandleEditorContentChanged(WorkspaceTabViewModel tab, string newContent)
    {
        if (string.Equals(tab.Content, newContent, StringComparison.Ordinal))
        {
            return;
        }

        tab.Content = newContent;
        tab.IsDirty = true;

        if (ActiveTab == tab)
        {
            UpdateStatusBar(tab);
        }

        _ = ScheduleBackgroundParseAsync(tab, newContent);

        if (_settingsService.Current.AutoSaveEnabled)
        {
            _ = ScheduleAutoSaveAsync(tab);
        }
    }

    public void SetActiveTabViewMode(EditorViewMode mode)
    {
        if (ActiveTab is not { Kind: TabKind.Note } tab)
        {
            return;
        }

        tab.ViewMode = mode;
        UpdateStatusBar(tab);
    }

    public async Task<string> CreateNoteAsync(string noteName, string? folderRelativePath = null)
    {
        var rel = await _vaultService.CreateNoteAsync(noteName, folderRelativePath);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(rel);
        return rel;
    }

    public async Task DuplicateNoteAsync(string relativePath)
    {
        await FlushPendingEditsAsync();
        var open = Tabs.FirstOrDefault(t =>
            t.Kind == TabKind.Note &&
            string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase));
        var content = open?.Content ?? await _vaultService.ReadNoteAsync(relativePath);
        var created = await _vaultService.DuplicateNoteAsync(relativePath, content);
        await RefreshVaultAsync();
        await OpenNoteTabAsync(created);
    }

    public async Task CreateFolderAsync(string folderName, string? parentRelativePath = null)
    {
        _vaultService.CreateFolder(folderName, parentRelativePath);
        await RefreshVaultAsync();
    }

    public async Task RenameItemAsync(string oldRelativePath, string newName)
    {
        await FlushPendingEditsAsync();
        // A pending autosave would write the old links back over the rewritten file.
        var unsaved = Tabs.Where(t => t.Kind == TabKind.Note && t.IsDirty).ToList();
        unsaved.ForEach(CancelAutoSave);

        var isFile = File.Exists(_vaultService.GetFullPath(oldRelativePath));
        List<string>? referencingPaths = null;
        if (isFile)
        {
            referencingPaths = await _indexService.GetNotesReferencingNameAsync(
                Path.GetFileNameWithoutExtension(oldRelativePath));
        }

        var newRelativePath = await _vaultService.RenameItemAsync(oldRelativePath, newName, referencingPaths);

        foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
        {
            if (string.Equals(tab.RelativePath, oldRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath;
                tab.Title = Path.GetFileNameWithoutExtension(newRelativePath);
            }
            else if (tab.RelativePath!.StartsWith(oldRelativePath + "/", StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath + tab.RelativePath[oldRelativePath.Length..];
            }
            else if (!tab.IsDirty)
            {
                ReplaceTabContent(tab, await _vaultService.ReadNoteAsync(tab.RelativePath));
            }
            else if (isFile)
            {
                ReplaceTabContent(tab, _parserService.RewriteWikiLinks(
                    tab.Content,
                    Path.GetFileNameWithoutExtension(oldRelativePath),
                    Path.GetFileNameWithoutExtension(newRelativePath)));
            }

            tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, oldRelativePath, newRelativePath);
        await _settingsService.SaveAsync();
        RefreshBookmarks();

        if (_settingsService.Current.AutoSaveEnabled)
        {
            foreach (var tab in unsaved.Where(t => t.IsDirty))
            {
                _ = ScheduleAutoSaveAsync(tab);
            }
        }

        await RefreshVaultAsync();
    }

    public async Task MoveItemAsync(string sourceRelativePath, string? targetFolderRelativePath)
    {
        var newRelativePath = _vaultService.MoveItem(sourceRelativePath, targetFolderRelativePath);
        if (string.Equals(sourceRelativePath, newRelativePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
        {
            if (string.Equals(tab.RelativePath, sourceRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath;
                tab.Title = Path.GetFileNameWithoutExtension(newRelativePath);
            }
            else if (tab.RelativePath!.StartsWith(sourceRelativePath + "/", StringComparison.OrdinalIgnoreCase))
            {
                tab.RelativePath = newRelativePath + tab.RelativePath[sourceRelativePath.Length..];
            }

            tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, sourceRelativePath, newRelativePath);
        await _settingsService.SaveAsync();
        RefreshBookmarks();

        await RefreshVaultAsync();
    }

    public async Task MoveItemsAsync(IReadOnlyList<string> sourceRelativePaths, string? targetFolderRelativePath)
    {
        if (!HasOpenVault || sourceRelativePaths.Count == 0)
        {
            return;
        }

        foreach (var sourceRelativePath in sourceRelativePaths)
        {
            var newRelativePath = _vaultService.MoveItem(sourceRelativePath, targetFolderRelativePath);
            if (string.Equals(sourceRelativePath, newRelativePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var tab in Tabs.Where(t => t.Kind == TabKind.Note && t.RelativePath is not null))
            {
                if (string.Equals(tab.RelativePath, sourceRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    tab.RelativePath = newRelativePath;
                    tab.Title = Path.GetFileNameWithoutExtension(newRelativePath);
                }
                else if (tab.RelativePath!.StartsWith(sourceRelativePath + "/", StringComparison.OrdinalIgnoreCase))
                {
                    tab.RelativePath = newRelativePath + tab.RelativePath[sourceRelativePath.Length..];
                }

                tab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(tab.RelativePath!);
            }

            _settingsService.UpdateBookmarkPaths(CurrentVaultPath, sourceRelativePath, newRelativePath);
        }

        await _settingsService.SaveAsync();
        RefreshBookmarks();
        await RefreshVaultAsync();
    }

    public async Task DeleteItemAsync(string relativePath)
    {
        _vaultService.DeleteItem(relativePath);

        var affected = Tabs.Where(t =>
            t.Kind == TabKind.Note &&
            t.RelativePath is not null &&
            (string.Equals(t.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase) ||
             t.RelativePath.StartsWith(relativePath + "/", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var tab in affected)
        {
            NotifyTabClosed(tab);
            Tabs.Remove(tab);
        }

        if (ActiveTab is not null && !Tabs.Contains(ActiveTab))
        {
            ActiveTab = Tabs.LastOrDefault();
        }

        if (SecondaryTab is not null && !Tabs.Contains(SecondaryTab))
        {
            SecondaryTab = null;
        }

        _settingsService.UpdateBookmarkPaths(CurrentVaultPath, relativePath, null);
        await _settingsService.SaveAsync();
        RefreshBookmarks();

        await RefreshVaultAsync();
    }

    public async Task LinkUnlinkedMentionAsync(BacklinkItem mention)
    {
        if (ActiveTab is not { Kind: TabKind.Note, RelativePath: not null } active)
        {
            return;
        }

        var targetName = active.Title;
        await SaveDirtyTabsAsync();
        var sourceContent = await _vaultService.ReadNoteAsync(mention.SourceRelativePath);
        var lines = sourceContent.Replace("\r\n", "\n").Split('\n');
        var idx = mention.LineNumber - 1;
        if (idx >= 0 && idx < lines.Length)
        {
            var pos = lines[idx].IndexOf(targetName, StringComparison.OrdinalIgnoreCase);
            if (pos >= 0)
            {
                var matched = lines[idx].Substring(pos, targetName.Length);
                lines[idx] = lines[idx].Remove(pos, targetName.Length).Insert(pos, $"[[{matched}]]");
                var updated = string.Join('\n', lines);
                await _vaultService.SaveNoteAsync(mention.SourceRelativePath, updated);
                await _indexService.IndexSingleNoteAsync(mention.SourceRelativePath, updated);

                var openTab = Tabs.FirstOrDefault(t =>
                    string.Equals(t.RelativePath, mention.SourceRelativePath, StringComparison.OrdinalIgnoreCase));
                if (openTab is not null)
                {
                    ReplaceTabContent(openTab, updated);
                    openTab.IsDirty = false;
                    openTab.LastSyncedWriteTimeUtc = GetLastWriteTimeUtc(mention.SourceRelativePath);
                }

                await RefreshIndexDerivedDataAsync();
            }
        }
    }
}
