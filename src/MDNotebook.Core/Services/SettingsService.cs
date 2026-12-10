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
            Current = new AppSettings();
            IsLoaded = true;
            return Current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(Current, SerializerOptions);
            await File.WriteAllTextAsync(_settingsFilePath, json, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "儲存設定檔失敗：{Path}", _settingsFilePath);
        }
        finally
        {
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
