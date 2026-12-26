
namespace Com.MdNotebook.Core.Services;

public sealed partial class VaultService : IDisposable
{
    public async Task<string> CreateSampleVaultAsync(string targetFolder, CancellationToken cancellationToken = default)
    {
        OpenVault(targetFolder);

        var welcomePath = Path.Combine(_vaultRoot!, "歡迎使用 MD筆記.md");
        if (!File.Exists(welcomePath))
        {
            var welcomeContent = """
                ---
                title: 歡迎使用 MD筆記
                tags:
                  - 入門指南
                  - MD筆記
                aliases:
                  - Welcome
                  - 首頁
                ---

                # 歡迎使用 MD筆記

                **MD筆記** 是一款本地優先（Local-First）的 Windows Markdown 知識管理軟體，所有檔案皆以標準 `.md` 儲存在您的本機資料夾中。

                ## 核心功能亮點

                - **所見即所得編輯（Live Preview）**：游標離開時自動渲染標題、粗體、核取方塊與公式；移回該行即可直接編輯原始碼。
                - **雙向連結**：試著點擊 [[雙向連結與圖譜]] 或建立新筆記連結 [[我的第一個想法]]。
                - **標籤系統**：使用 #入門指南 或巢狀標籤 #工作/專案 來分類知識。
                - **數學公式（KaTeX）**：行內公式 $E = mc^2$，或區塊公式：

                $$
                \int_{0}^{\infty} e^{-x^2} dx = \frac{\sqrt{\pi}}{2}
                $$

                - **Mermaid 圖表**：

                ```mermaid
                flowchart LR
                    A[靈感筆記] --> B[雙向連結]
                    B --> C[知識圖譜]
                    C --> D[系統化輸出]
                ```

                ## 快速上手清單

                - [x] 開啟預設知識庫
                - [ ] 按 `Ctrl+O` 體驗快速切換筆記
                - [ ] 按 `Ctrl+P` 開啟指令面板
                - [ ] 點擊左側圖譜圖示檢視關聯網路
                - [ ] 到設定頁切換 5 款配色主題與深淺模式
                """;
            await SaveNoteAsync("歡迎使用 MD筆記.md", welcomeContent, cancellationToken).ConfigureAwait(false);
        }

        var guidePath = Path.Combine(_vaultRoot!, "雙向連結與圖譜.md");
        if (!File.Exists(guidePath))
        {
            var guideContent = """
                ---
                tags:
                  - 入門指南
                  - 知識管理/連結
                ---

                # 雙向連結與圖譜

                透過 `[[筆記名稱]]` 語法，您可以將零散的筆記串聯成網狀知識庫。

                - 回到 [[歡迎使用 MD筆記]]
                - 使用別名語法：[[歡迎使用 MD筆記|首頁導覽]]
                - 連結到特定章節：[[歡迎使用 MD筆記#核心功能亮點]]

                查看右側的 **反向連結** 與 **局部圖譜** 面板，即可即時掌握此筆記在知識庫中的關聯脈絡！
                """;
            await SaveNoteAsync("雙向連結與圖譜.md", guideContent, cancellationToken).ConfigureAwait(false);
        }

        var templatePath = Path.Combine(_vaultRoot!, "Templates", "會議紀錄.md");
        if (!File.Exists(templatePath))
        {
            var templateContent = """
                ---
                title: {{title}}
                created: {{datetime}}
                tags:
                  - 工作/會議
                ---

                # {{title}}

                - **日期**：{{date}} {{time}}
                - **與會人員**：

                ## 討論重點

                1. 

                ## 待辦事項

                - [ ] 
                """;
            await SaveNoteAsync("Templates/會議紀錄.md", templateContent, cancellationToken).ConfigureAwait(false);
        }

        Directory.CreateDirectory(Path.Combine(_vaultRoot!, "Daily"));
        return _vaultRoot!;
    }
}
