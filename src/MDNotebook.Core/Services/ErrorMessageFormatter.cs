namespace Com.MdNotebook.Core.Services;

/// <summary>把例外轉成「發生什麼事、下一步怎麼做」的訊息。</summary>
public static class ErrorMessageFormatter
{
    public static string Describe(string action, Exception exception) => $"{action}失敗：{Reason(exception)}";

    public static string Reason(Exception exception) => exception switch
    {
        UnauthorizedAccessException => "沒有存取權限。請確認檔案不是唯讀，而且你可以寫入這個資料夾。",
        DirectoryNotFoundException or FileNotFoundException =>
            "找不到檔案或資料夾，可能已在外部被移動或刪除。請重新整理知識庫後再試。",
        PathTooLongException => "路徑太長。請縮短檔名或減少資料夾層級。",
        IOException io when Win32Code(io) is 32 or 33 =>
            "檔案正被其他程式使用。請關閉該程式，或等雲端同步完成後再試。",
        IOException io when Win32Code(io) is 39 or 112 => "磁碟空間不足。請清出空間後再試。",
        IOException io when Win32Code(io) is 80 or 183 => "已有同名的檔案或資料夾。請換一個名稱。",
        // 程式自己拋出的訊息已經寫明原因（IOException 預設的 HResult 代表不是系統回報的錯誤）。
        InvalidOperationException or ArgumentException => exception.Message,
        IOException { HResult: unchecked((int)0x80131620) } => exception.Message,
        IOException => $"{exception.Message} 請確認磁碟或網路位置可以存取後再試。",
        _ => $"{exception.Message} 詳細資訊請查看記錄檔。",
    };

    private static int Win32Code(IOException exception) => exception.HResult & 0xFFFF;
}
