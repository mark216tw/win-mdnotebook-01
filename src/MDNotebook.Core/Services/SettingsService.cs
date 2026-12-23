using System.Text.Json;
using Com.MdNotebook.Core.Models;
using Microsoft.Extensions.Logging;

namespace Com.MdNotebook.Core.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _settingsFilePath;
    private readonly ILogger<SettingsService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppSettings Current { get; private set; } = new();
    public bool IsLoaded { get; private set; }

    public SettingsService(ILogger<SettingsService> logger, string? customSettingsPath = null)
    {
        _logger = logger;
        _settingsFilePath = customSettingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MDNotebook",
            "settings.json");
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                Current = new AppSettings();
                IsLoaded = true;
                return Current;
            }

            var json = await File.ReadAllTextAsync(_settingsFilePath, cancellationToken).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            Current = loaded ?? new AppSettings();
            Current.WindowState ??= new WindowStateSettings();
            Current.RecentVaultPaths ??= [];
            Current.BookmarksByVault = Current.BookmarksByVault is null
                ? new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, List<string>>(Current.BookmarksByVault, StringComparer.OrdinalIgnoreCase);
            IsLoaded = true;
            return Current;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "讀取設定檔失敗：{Path}", _settingsFilePath);
            TryBackupCorruptSettingsFile();
            Current = new AppSettings();
            IsLoaded = true;
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void TryBackupCorruptSettingsFile()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return;
            }

            var directory = Path.GetDirectoryName(_settingsFilePath) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(_settingsFilePath);
            var ext = Path.GetExtension(_settingsFilePath);
            var backupPath = Path.Combine(directory, $"{stem}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}{ext}");
            File.Copy(_settingsFilePath, backupPath, overwrite: true);
            _logger.LogWarning("已備份損毀的設定檔至：{BackupPath}", backupPath);
        }
        catch (Exception backupEx)
        {
            _logger.LogWarning(backupEx, "備份損毀設定檔失敗：{Path}", _settingsFilePath);
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? tempPath = null;
        try
        {
            var directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(Current, SerializerOptions);
            tempPath = $"{_settingsFilePath}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, _settingsFilePath, overwrite: true);
            tempPath = null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "儲存設定檔失敗：{Path}", _settingsFilePath);
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception cleanupEx)
                {
                    _logger.LogWarning(cleanupEx, "清理暫存設定檔失敗：{TempPath}", tempPath);
                }
            }

            _gate.Release();
        }
    }

    public void AddRecentVault(string vaultPath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath))
        {
            return;
        }

        var normalized = Path.GetFullPath(vaultPath);
        Current.RecentVaultPaths.RemoveAll(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase));
        Current.RecentVaultPaths.Insert(0, normalized);
        if (Current.RecentVaultPaths.Count > 10)
        {
            Current.RecentVaultPaths.RemoveRange(10, Current.RecentVaultPaths.Count - 10);
        }

        Current.CurrentVaultPath = normalized;
    }

    public IReadOnlyList<string> GetBookmarks(string? vaultPath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath))
        {
            return [];
        }

        var key = Path.GetFullPath(vaultPath);
        return Current.BookmarksByVault.TryGetValue(key, out var list) ? list : [];
    }

    public bool IsBookmarked(string? vaultPath, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath) || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var normalizedRel = relativePath.Replace('\\', '/');
        return GetBookmarks(vaultPath).Any(b => string.Equals(b, normalizedRel, StringComparison.OrdinalIgnoreCase));
    }

    public bool ToggleBookmark(string? vaultPath, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath) || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var key = Path.GetFullPath(vaultPath);
        var normalizedRel = relativePath.Replace('\\', '/');
        if (!Current.BookmarksByVault.TryGetValue(key, out var list))
        {
            list = [];
            Current.BookmarksByVault[key] = list;
        }

        var existingIdx = list.FindIndex(b => string.Equals(b, normalizedRel, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
        {
            list.RemoveAt(existingIdx);
            return false;
        }

        list.Add(normalizedRel);
        return true;
    }

    public void UpdateBookmarkPaths(string? vaultPath, string oldRelativePath, string? newRelativePath)
    {
        if (string.IsNullOrWhiteSpace(vaultPath) || string.IsNullOrWhiteSpace(oldRelativePath))
        {
            return;
        }

        var key = Path.GetFullPath(vaultPath);
        if (!Current.BookmarksByVault.TryGetValue(key, out var list))
        {
            return;
        }

        var oldNorm = oldRelativePath.Replace('\\', '/');
        var newNorm = newRelativePath?.Replace('\\', '/');

        for (var i = list.Count - 1; i >= 0; i--)
        {
            var item = list[i];
            if (string.Equals(item, oldNorm, StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(newNorm))
                {
                    list.RemoveAt(i);
                }
                else
                {
                    list[i] = newNorm;
                }
            }
            else if (item.StartsWith(oldNorm + "/", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(newNorm))
                {
                    list.RemoveAt(i);
                }
                else
                {
                    list[i] = newNorm + item[oldNorm.Length..];
                }
            }
        }
    }
}
