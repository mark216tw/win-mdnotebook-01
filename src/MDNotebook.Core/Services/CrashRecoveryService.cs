using System.Text;
using System.Text.Json;
using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.Core.Services;

/// <summary>
/// 當機前把未儲存的內容另存副本。副本不會覆蓋原筆記，由使用者自行比對取回。
/// 全部使用同步 I/O：呼叫端是即將結束的行程。
/// </summary>
public sealed class CrashRecoveryService
{
    private const string MarkerFileName = "pending.json";
    private readonly string _directory;

    public CrashRecoveryService(string directory)
    {
        _directory = directory;
    }

    public void SaveSnapshot(IReadOnlyList<RecoveryNote> notes, DateTime now)
    {
        var folder = Path.Combine(_directory, $"crash-{now:yyyyMMdd-HHmmss-fff}");
        Directory.CreateDirectory(folder);

        var saved = new List<string>();
        for (var i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            try
            {
                var name = $"{i + 1:00}-{Path.GetFileName(note.RelativePath)}";
                File.WriteAllText(Path.Combine(folder, name), note.Content, new UTF8Encoding(false));
                saved.Add(Path.Combine(note.VaultPath, note.RelativePath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 一篇寫不出來時，其餘仍要保留。
            }
        }

        File.WriteAllText(Path.Combine(folder, MarkerFileName), JsonSerializer.Serialize(saved));
    }

    public IReadOnlyList<RecoveryReport> GetPending()
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        var reports = new List<RecoveryReport>();
        foreach (var folder in Directory.EnumerateDirectories(_directory, "crash-*").Order(StringComparer.Ordinal))
        {
            var marker = Path.Combine(folder, MarkerFileName);
            if (!File.Exists(marker))
            {
                continue;
            }

            try
            {
                var paths = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(marker)) ?? [];
                reports.Add(new RecoveryReport(folder, paths));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // 標記檔損毀時仍要讓使用者知道有副本。
                reports.Add(new RecoveryReport(folder, []));
            }
        }

        return reports;
    }

    /// <summary>已告知使用者；副本保留在原處。</summary>
    public void MarkReported(RecoveryReport report) => File.Delete(Path.Combine(report.FolderPath, MarkerFileName));
}
