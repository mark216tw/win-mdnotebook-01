# MD筆記（MDNotebook）

專為 Windows 11 打造的**本地優先（Local-First）** Markdown 筆記軟體，提供類似 Obsidian 的知識管理體驗。所有筆記皆以標準 `.md` 檔案儲存於您的本機資料夾，資料完全由您掌控，可自由備份、同步與版本控制。

- 目前版本：**1.10.0**
- 平台：Windows 11（build 22000 以上）x64
- 技術：.NET 10、WinUI 3（Windows App SDK）、WebView2、SQLite

---

## 主要功能

- **知識庫（Vault）與檔案樹**：多知識庫切換、階層式資料夾管理、拖曳移動檔案／資料夾、右鍵選單、排序、即時外部檔案同步（`FileSystemWatcher`）。重新命名筆記時自動更新全庫 `[[WikiLink]]`，並內建孤立附件清理工具。
- **多頁籤與分割工作區**：多篇筆記同時開啟、頁籤釘選、拖曳排序、中鍵關閉、左右分割畫面對照編輯、未儲存圓點提示、自動儲存與關閉前未儲存確認。
- **所見即所得編輯（Live Preview）**：內嵌離線 WebView2（CodeMirror 6 + KaTeX + Mermaid），支援即時預覽／閱讀模式／原始碼三種模式、核取方塊互動、剪貼簿貼上圖片、YAML Frontmatter 視覺化屬性編輯器、`[[` 與 `#` 自動補全，以及匯出 PDF／獨立 HTML 與列印。
- **雙向連結與關聯圖譜**：支援 `[[筆記]]`、`[[筆記|別名]]`、`[[筆記#標題]]`、反向連結與未連結提及一鍵轉連結、出向連結，以及互動式全域／局部力導向關聯圖譜。
- **檢索與效率工具**：書籤／我的最愛、快速切換器（`Ctrl+O`）、指令面板（`Ctrl+P`）、全域全文搜尋與批次取代（支援 Regex、大小寫與標籤篩選）、文件大綱、巢狀標籤樹、每日筆記，以及範本管理頁、新增筆記選範本、變數與游標定位。
- **外觀與主題**：跟隨系統／淺色／深色 3 種顯示模式，搭配 5 款獨立配色主題（黃色護眼、經典藍、森林綠、暮色紫、中性灰），同步套用於原生介面、WebView2 編輯器與圖譜。
- **視窗狀態與單一實例**：自動保存與還原視窗位置、大小、最大化狀態（含多螢幕邊界防呆），重複啟動時喚醒既有視窗。
- **命令列工具 `mdnb`**：在終端機或腳本中列出、搜尋、建立與附加筆記、寫每日筆記、查標籤與反向連結，支援 `--json` 輸出。

---

## 系統需求

| 項目 | 需求 |
| --- | --- |
| 作業系統 | Windows 11（build 22000 以上），僅支援 x64 |
| 執行環境 | .NET 10 Desktop Runtime（非 Self-Contained 版本） |
| 瀏覽器引擎 | Microsoft Edge WebView2 Runtime（Windows 11 通常內建） |
| 建置開發 | .NET 10 SDK、Node.js 20+（建置時產生前端編輯器） |

> 本專案不支援 ARM64，亦不提供安裝程式；發佈形式為 x64 非 Self-Contained ZIP 壓縮檔。

---

## 下載與使用

1. 至 GitHub **Releases** 頁面下載最新版 `MDNotebook-v<版本>-win-x64.zip`。
2. 解壓縮至任意資料夾（例如 `C:\Apps\MDNotebook`）。
3. 確認已安裝 **.NET 10 Desktop Runtime**。
4. 執行 `MDNotebook.exe`。
5. 首次啟動時選擇或建立一個資料夾作為知識庫即可開始使用。

完整操作說明請參閱 **[使用指南](docs/USAGE.md)**。

---

## 建置與執行

```powershell
# 還原並建置（Debug）
dotnet restore MDNotebook.sln
dotnet build MDNotebook.sln -c Debug

# 執行單元測試
dotnet test MDNotebook.sln -c Debug

# 啟動應用程式
dotnet run --project src/MDNotebook/MDNotebook.csproj -c Debug

# 執行命令列工具
dotnet run --project src/MDNotebook.Cli -c Debug -- --help
```

若修改 `web-editor/src/editor.js` 前端編輯器原始碼，請執行：

```powershell
npm install --prefix web-editor
npm run build --prefix web-editor
```

建置與發佈細節請參閱 **[開發指南](docs/DEVELOPMENT.md)**。

---

## 專案結構

```text
MDNotebook.sln
Directory.Build.props          # 共用編譯設定與版本
Directory.Packages.props       # 集中套件版本管理
src/
  MDNotebook/                  # WinUI 3 主程式（Views / ViewModels / Services）
  MDNotebook.Cli/              # 命令列工具 mdnb
  MDNotebook.Core/             # 核心函式庫（解析、索引、知識庫、設定）
tests/
  MDNotebook.Tests/            # xUnit 單元測試
web-editor/                    # CodeMirror 6 編輯器前端原始碼（esbuild 打包）
docs/                          # 使用、架構、設計與開發文件
```

---

## 文件導覽

| 文件 | 說明 |
| --- | --- |
| [docs/USAGE.md](docs/USAGE.md) | 使用者操作指南（安裝、知識庫、編輯、連結、搜尋、主題、快捷鍵） |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | 系統架構與技術文件（分層、資料流、索引、WebView2 橋接、安全） |
| [docs/DESIGN.md](docs/DESIGN.md) | 系統設計文件（模組職責、資料模型、關鍵流程、設計取捨） |
| [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) | 開發、測試、發佈與版本規範 |
| [docs/DEV_LOG.md](docs/DEV_LOG.md) | 開發過程紀錄 |
| [CHANGELOG.md](CHANGELOG.md) | 版本變更紀錄 |
| [RELEASE_NOTES.md](RELEASE_NOTES.md) | 使用者版版本說明 |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 貢獻流程與提交規範 |
| [SECURITY.md](SECURITY.md) | 安全性政策與回報方式 |

---

## 授權

本專案採用 [MIT License](LICENSE)。
