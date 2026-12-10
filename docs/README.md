# MD筆記 文件索引

本目錄收錄 MD筆記（MDNotebook）的使用、架構、設計與開發文件。

| 文件 | 對象 | 內容 |
| --- | --- | --- |
| [USAGE.md](USAGE.md) | 使用者 | 安裝、知識庫、編輯、連結、搜尋、主題、快捷鍵、疑難排解 |
| [ARCHITECTURE.md](ARCHITECTURE.md) | 開發者 | 技術棧、分層、啟動流程、服務、資料流、WebView2 橋接、索引、安全 |
| [DESIGN.md](DESIGN.md) | 開發者 | 需求、模組、資料模型、關鍵流程、設計取捨、測試策略 |
| [DEVELOPMENT.md](DEVELOPMENT.md) | 貢獻者 | 環境、建置、測試、前端打包、版本、發佈與文件維護 |
| [DEV_LOG.md](DEV_LOG.md) | 維護者 | 逐次開發紀錄、問題與解法、待辦 |
| [implementation_plan.md](implementation_plan.md) | 維護者 | 初始功能規劃與技術藍圖 |

## 其他文件

- 專案首頁與功能簡介：[../README.md](../README.md)
- 版本變更：[../CHANGELOG.md](../CHANGELOG.md)
- 使用者版本說明：[../RELEASE_NOTES.md](../RELEASE_NOTES.md)
- 授權：[../LICENSE](../LICENSE)

## 文件維護原則

1. 功能或行為變更時，同步更新對應文件。
2. 使用者可見的操作變更優先更新 `USAGE.md`。
3. 架構或橋接協定變更需更新 `ARCHITECTURE.md`。
4. 建置、測試、發佈流程變更需更新 `DEVELOPMENT.md`。
5. 每次開發工作都要更新 `DEV_LOG.md`。
