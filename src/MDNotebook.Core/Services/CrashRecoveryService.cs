using System.Text;
using System.Text.Json;
using Com.MdNotebook.Core.Models;

namespace Com.MdNotebook.Core.Services;

/// <summary>
/// 把未儲存的內容另存副本。副本不會覆蓋原筆記，由使用者自行比對取回。
/// 兩種來源：執行中定期寫入的暫存副本，以及攔到例外當下寫入的副本。
/// 暫存副本在正常結束時刪除；下次啟動若還在，代表上次非預期關閉。
/// 全部使用同步 I/O：例外處理的呼叫端是即將結束的行程。
/// </summary>
public sealed class CrashRecoveryService
{
    private const string MarkerFileName = "pending.json";
    private const string LiveFolderName = "live";
    private const string LiveTempFolderName = "live.tmp";
    private readonly string _directory;
    private readonly Lock _liveLock = new();
    private IReadOnlyList<RecoveryNote> _liveNotes = [];
    private bool _liveClosed;

    public CrashRecoveryService(string directory)
    {
        _directory = directory;
    }

    public void SaveSnapshot(IReadOnlyList<RecoveryNote> notes, DateTime now)
    {
        WriteFolder(Path.Combine(_directory, CrashFolderName(now)), notes);
    }

    /// <summary>以目前尚未儲存的內容取代暫存副本；沒有未儲存內容時刪除。</summary>
    public void UpdateLiveSnapshot(IReadOnlyList<RecoveryNote> notes)
    {
        lock (_liveLock)
        {
            if (_liveClosed || notes.SequenceEqual(_liveNotes))
            {
                return;
            }

            var live = Path.Combine(_directory, LiveFolderName);
            var temp = Path.Combine(_directory, LiveTempFolderName);
            DeleteFolder(temp);
            if (notes.Count > 0)
            {
                // 先寫到暫存資料夾再換名，寫到一半中斷時仍保有上一份完整副本。
                var written = WriteFolder(temp, notes);
                DeleteFolder(live);
                Directory.Move(temp, live);

                // 有任何一篇寫入失敗時不記錄，下次再試。
                _liveNotes = written == notes.Count ? [.. notes] : [];
            }
            else
            {
                DeleteFolder(live);
                _liveNotes = [];
            }
        }
    }

    /// <summary>正常結束或已另存當機副本：刪除暫存副本，之後不再寫入。</summary>
    public void CloseLiveSnapshot()
    {
        lock (_liveLock)
        {
            _liveClosed = true;
            DeleteFolder(Path.Combine(_directory, LiveTempFolderName));
            DeleteFolder(Path.Combine(_directory, LiveFolderName));
        }
    }

    /// <summary>啟動時呼叫：上次留下的暫存副本轉為待告知的當機副本。</summary>
    public void PromoteStaleLiveSnapshot()
    {
        // 換名空檔中斷時只會剩暫存資料夾；標記檔最後寫入，有它才算完整。
        foreach (var name in new[] { LiveFolderName, LiveTempFolderName })
        {
            var folder = Path.Combine(_directory, name);
            var marker = Path.Combine(folder, MarkerFileName);
            if (File.Exists(marker))
            {
                Directory.Move(folder, Path.Combine(_directory, CrashFolderName(File.GetLastWriteTime(marker))));
                break;
            }
        }

        DeleteFolder(Path.Combine(_directory, LiveTempFolderName));
        DeleteFolder(Path.Combine(_directory, LiveFolderName));
    }

    private static string CrashFolderName(DateTime time) => $"crash-{time:yyyyMMdd-HHmmss-fff}";

    private static void DeleteFolder(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static int WriteFolder(string folder, IReadOnlyList<RecoveryNote> notes)
    {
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
        return saved.Count;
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
