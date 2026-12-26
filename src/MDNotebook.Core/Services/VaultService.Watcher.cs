using Com.MdNotebook.Core.Models;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultService : IDisposable
{
    private void StartWatcher(string vaultPath)
    {
        StopWatcher();
        _watcher = new FileSystemWatcher(vaultPath)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            InternalBufferSize = 64 * 1024,
        };

        _watcher.Error += OnWatcherError;
        _watcher.Created += OnFileSystemEvent;
        _watcher.Deleted += OnFileSystemEvent;
        _watcher.Renamed += OnFileSystemEvent;
        _watcher.Changed += OnFileSystemEvent;
        _watcher.EnableRaisingEvents = true;
    }

    private void MarkInternalWrite(string fullPath)
    {
        var now = Environment.TickCount64;
        _suppressedWrites[Path.GetFullPath(fullPath)] = now + 1200;

        if (_suppressedWrites.Count > 64)
        {
            foreach (var (key, expiresAt) in _suppressedWrites)
            {
                if (expiresAt < now)
                {
                    _suppressedWrites.TryRemove(key, out _);
                }
            }
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        // 圖片等非 Markdown 檔案不會進索引，但會影響嵌入圖片的清單。
        _imagePaths = null;

        lock (_watcherLock)
        {
            if (!ReferenceEquals(sender, _watcher))
            {
                return;
            }

            var recorded = e is RenamedEventArgs renamed && RecordChange(renamed.OldFullPath, e.ChangeType);
            if (RecordChange(e.FullPath, e.ChangeType) || recorded)
            {
                RestartDebounceTimer();
            }
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        // Typically a buffer overflow: events were lost, so only a rescan is safe.
        _logger.LogWarning(e.GetException(), "檔案監看遺漏事件，改為完整重新整理");
        lock (_watcherLock)
        {
            if (ReferenceEquals(sender, _watcher))
            {
                _pendingFullScan = true;
                RestartDebounceTimer();
            }
        }
    }

    private bool RecordChange(string fullPath, WatcherChangeTypes changeType)
    {
        var segments = Path.GetRelativePath(_vaultRoot!, fullPath)
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(s => s.StartsWith('.') || IgnoredFolders.Contains(s)))
        {
            return false;
        }

        if (Directory.Exists(fullPath))
        {
            // A folder "changes" whenever its files do. A new or renamed folder
            // may carry files that raise no events of their own.
            if (changeType is WatcherChangeTypes.Changed or WatcherChangeTypes.Deleted)
            {
                return false;
            }

            _pendingFullScan = true;
            return true;
        }

        // Temporary files of editors and of File.Replace.
        if (fullPath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var structural = changeType != WatcherChangeTypes.Changed;

        // Other files matter only once gone, because that may have been a folder.
        if (!fullPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && (!structural || File.Exists(fullPath)))
        {
            return false;
        }

        _pendingChanges[fullPath] = structural || _pendingChanges.GetValueOrDefault(fullPath);
        return true;
    }

    private void RestartDebounceTimer()
    {
        _debounceTimer?.Dispose();
        _debounceTimer = new Timer(_ => PublishChanges(), null, dueTime: 350, period: Timeout.Infinite);
    }

    private void PublishChanges()
    {
        VaultChangeSet changes;
        lock (_watcherLock)
        {
            if (_vaultRoot is null)
            {
                return;
            }

            // Drop the echo of our own saves. Checked here rather than per event
            // because replacing a file briefly removes it. A file that is gone is a
            // real change even right after a save.
            var now = Environment.TickCount64;
            var external = _pendingChanges
                .Where(c => !(_suppressedWrites.TryGetValue(c.Key, out var expiresAt) && now <= expiresAt && File.Exists(c.Key)))
                .ToList();
            changes = new VaultChangeSet(
                external.Select(c => GetRelativePath(c.Key)).ToList(),
                external.Any(c => c.Value),
                _pendingFullScan);
            _pendingChanges.Clear();
            _pendingFullScan = false;
        }

        if (changes.Paths.Count > 0 || changes.RequiresFullScan)
        {
            VaultFilesChanged?.Invoke(this, changes);
        }
    }

    private void StopWatcher()
    {
        lock (_watcherLock)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = null;
            _pendingChanges.Clear();
            _pendingFullScan = false;
            if (_watcher is not null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        _suppressedWrites.Clear();
    }
}
