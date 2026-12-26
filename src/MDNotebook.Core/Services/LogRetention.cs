using System.Globalization;

namespace Com.MdNotebook.Core.Services;

/// <summary>刪除過期的每日記錄檔（app-yyyyMMdd.log）。</summary>
public static class LogRetention
{
    public const int DaysToKeep = 14;

    public static void Purge(string directory, DateTime today, int daysToKeep = DaysToKeep)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        // 保留今天在內的 daysToKeep 天。
        var oldestKept = today.Date.AddDays(1 - daysToKeep);
        foreach (var path in Directory.EnumerateFiles(directory, "app-*.log"))
        {
            var stamp = Path.GetFileNameWithoutExtension(path)["app-".Length..];
            if (!DateTime.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date >= oldestKept)
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 刪不掉就留到下次啟動。
            }
        }
    }
}
