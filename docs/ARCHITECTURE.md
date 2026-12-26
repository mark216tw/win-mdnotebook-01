# MD筆記 系統架構與技術文件

本文件描述 MD筆記（MDNotebook）的技術架構、模組分層、資料流與關鍵設計，適合開發者與維護者閱讀。

- 文件版本：對應應用程式 1.6.16
- 最後更新：2026-12-23

---

## 1. 系統概觀

MD筆記是本地優先（Local-First）的 Windows 桌面 Markdown 筆記軟體。應用程式本身不提供雲端服務，所有筆記皆為使用者知識庫資料夾中的 `.md` 檔案；應用程式僅在本機建立搜尋索引與保存個人設定。

設計目標：

1. **資料可攜**：筆記是純文字 Markdown，可被任何工具讀取。
2. **接近 Obsidian 的操作體驗**：雙向連結、標籤、關聯圖譜、每日筆記、範本。
3. **現代化編輯體驗**：內嵌 WebView2 的 Live Preview，支援 KaTeX 與 Mermaid。
4. **原生 Windows 體驗**：WinUI 3、Fluent 風格、單一實例與視窗狀態還原。
5. **離線可用**：所有前端資源內嵌，不依賴網路。

---

## 2. 技術棧

| 類別 | 技術 |
| --- | --- |
| 語言／執行環境 | C#、.NET 10（`net10.0-windows10.0.19041.0`） |
| UI 框架 | WinUI 3（Windows App SDK 1.7，未封裝模式） |
| MVVM | CommunityToolkit.Mvvm 8.4 |
| 依賴注入／生命週期 | Microsoft.Extensions.Hosting / DependencyInjection |
| 日誌 | Microsoft.Extensions.Logging（Debug 提供者） |
| 資料庫 | SQLite + EF Core 10（WAL、FTS5 trigram） |
| Markdown 解析 | 自製解析器 + YamlDotNet（Frontmatter） |
| 前端編輯器 | CodeMirror 6、KaTeX、Mermaid、marked（esbuild 打包） |
| 測試 | xUnit 2.9 |

套件版本集中管理於 `Directory.Packages.props`，共用編譯設定與版本位於 `Directory.Build.props`。

---

## 3. 分層架構

```mermaid
flowchart TB
    subgraph Presentation["簡報層（src/MDNotebook）"]
        Views["Views<br/>MainWindow / Pages / Controls"]
        VMs["ViewModels<br/>MainViewModel / WorkspaceTabViewModel"]
        AppServices["App Services<br/>Theme / WindowState / SingleInstance"]
    end

    subgraph Core["核心層（src/MDNotebook.Core）"]
        Services["Services<br/>Vault / Index / Parser / DailyNote / Template / Settings"]
        Models["Models<br/>設定、圖譜、搜尋、連結等 DTO"]
        Data["Data<br/>EF Core Entities / DbContext"]
    end

    subgraph Web["WebView2 前端（Assets/Web + web-editor）"]
        Editor["editor.html + editor.bundle.js<br/>CodeMirror 6 / KaTeX / Mermaid"]
        Graph["graph.html + graph.js<br/>力導向關聯圖譜"]
    end

    subgraph Storage["本機儲存"]
        VaultFiles["知識庫資料夾<br/>*.md / attachments"]
        SettingsFile["%AppData%/MDNotebook/settings.json"]
        IndexDb["%AppData%/MDNotebook/indexes/*.db"]
    end

    Views --> VMs
    VMs --> Services
    AppServices --> Services
    Services --> Models
    Services --> Data
    Data --> IndexDb
    Services --> VaultFiles
    Services --> SettingsFile
    Views -->|PostWebMessageAsJson| Editor
    Views -->|PostWebMessageAsJson| Graph
    Editor -->|WebMessageReceived| Views
    Graph -->|WebMessageReceived| Views
```

### 專案職責

| 專案 | 職責 |
| --- | --- |
| `src/MDNotebook` | WinUI 3 應用程式：視窗、控制項、ViewModel、主題、視窗狀態、單一實例、WebView2 整合 |
| `src/MDNotebook.Core` | 與 UI 無關的核心邏輯：知識庫 I/O、Markdown 解析、SQLite 索引、設定、每日筆記、範本、主題色票 |
| `tests/MDNotebook.Tests` | 針對 Core 的單元測試 |
| `web-editor` | 編輯器前端原始碼與 esbuild 打包設定，輸出至 `src/MDNotebook/Assets/Web/` |

---

## 4. 啟動流程

```mermaid
sequenceDiagram
    participant OS
    participant App
    participant SI as SingleInstanceService
    participant Host as DI Host
    participant Settings as SettingsService
    participant Win as MainWindow

    OS->>App: OnLaunched
    App->>SI: TryAcquirePrimaryInstance()
    alt 已有實例
        SI-->>App: false
        App->>App: Exit()
    else 主要實例
        SI-->>App: true
        App->>Host: 建立 DI 容器與服務
        App->>Settings: LoadAsync()
        Settings-->>App: AppSettings
        App->>Win: 取得 MainWindow 並 Activate()
        Win->>Win: 還原視窗狀態、套用主題、載入上次知識庫
    end
```

重點：

- **單一實例**：`SingleInstanceService` 以具名同步機制避免多開；第二次啟動會喚醒既有視窗。
- **DI 註冊**：所有核心服務與 `MainViewModel`、`MainWindow` 於 `App.xaml.cs` 註冊為 Singleton。
- **設定載入**：啟動時先載入 `settings.json`，再建立主視窗，確保主題與視窗狀態可正確套用。
- **關閉清理**：視窗關閉時解除事件、停止檔案監看、儲存設定並處置 DI 容器。

---

## 5. 核心服務

| 服務 | 職責 |
| --- | --- |
| `SettingsService` | 讀寫 `settings.json`，管理最近知識庫、書籤、編輯器與主題設定 |
| `VaultService` | 知識庫開關、檔案樹掃描、讀寫筆記、重新命名／移動、附件管理、`FileSystemWatcher` 監看與去抖動 |
| `VaultIndexService` | 建立與維護 SQLite 索引、全文搜尋、反向連結、標籤、圖譜資料、批次取代、孤立附件 |
| `MarkdownParserService` | 解析 Frontmatter、標題大綱、WikiLink、行內標籤、字數與行數 |
| `DailyNoteService` | 依設定開啟或建立每日筆記，必要時套用範本 |
| `TemplateService` | 列出範本並置換 `{{title}}`、`{{date}}`、`{{time}}`、`{{datetime}}` |
| `ThemePaletteRegistry` | 依主題與明暗模式提供顏色權杖（ThemeColorTokens） |
| `WindowBoundsHelper` | 校正視窗位置與大小，避免落在螢幕工作區之外 |

---

## 6. 資料流

### 6.1 開啟知識庫與建立索引

```mermaid
sequenceDiagram
    participant VM as MainViewModel
    participant VS as VaultService
    participant IX as VaultIndexService
    participant DB as SQLite

    VM->>VS: OpenVault(path)
    VS->>VS: 正規化路徑、啟動 FileSystemWatcher
    VM->>IX: InitializeAndIndexVaultAsync()
    IX->>DB: 開啟 vault-<hash>.db（WAL）
    IX->>VS: GetAllMarkdownRelativePaths()
    IX->>DB: 比對新增／修改／刪除筆記
    IX->>DB: 更新 Notes / Links / Tags / NotesFts
    IX-->>VM: 索引完成
    VM->>VM: 更新檔案樹、標籤樹、圖譜與搜尋資料
```

索引資料庫檔名由知識庫絕對路徑的 SHA-256 前 16 碼組成，存放於 `%AppData%\MDNotebook\indexes\`，避免不同知識庫互相干擾。

### 6.2 編輯與儲存

```mermaid
sequenceDiagram
    participant User
    participant WV as WebView2 編輯器
    participant View as MarkdownEditorView
    participant VM as WorkspaceTabViewModel
    participant VS as VaultService

    User->>WV: 輸入內容
    WV->>View: contentChanged
    View->>VM: 更新內容與未儲存狀態
    VM->>VM: 啟動自動儲存計時器（可設定延遲）
    VM->>VS: WriteNoteAsync
    VS->>VS: 抑制自身寫入事件，避免重複觸發
    VS-->>VM: 儲存完成
    VM->>VM: 更新狀態列與索引
```

- 自動儲存以「每分頁獨立」的取消權杖（CancellationTokenSource）管理，避免快速切換分頁時互相干擾。
- `VaultService` 會抑制由應用程式自身造成的檔案事件，降低 `FileSystemWatcher` 回授。

### 6.3 重新命名與連結更新

重新命名或移動筆記時，`VaultService` 除了實際搬移檔案，還會呼叫索引服務掃描全庫，將指向舊名稱的 `[[WikiLink]]` 更新為新名稱，並同步重建索引與反向連結。

### 6.4 每日筆記與範本

1. `DailyNoteService` 依 `DailyNotesFolder` 與 `DailyNoteDateFormat` 計算相對路徑。
2. 檔案存在則直接開啟；不存在則以指定範本或預設內容建立。
3. `TemplateService` 置換變數後寫入新檔案。

---

## 7. WebView2 橋接架構

### 7.1 資源掛載

編輯器與圖譜透過 `CoreWebView2.SetVirtualHostNameToFolderMapping` 掛載本機資料夾：

| 虛擬主機 | 實體路徑 | 用途 |
| --- | --- | --- |
| `appassets.mdnotebook` | `Assets/Web` | 編輯器／圖譜 HTML、CSS、JS、KaTeX 字型 |
| `vault.mdnotebook` | 目前知識庫根目錄 | 預覽筆記中的本地圖片與附件 |

前端以 `window.chrome.webview.postMessage` 傳訊息給原生端；原生端以 `PostWebMessageAsJson` 傳回前端。所有訊息皆為 JSON。

### 7.2 原生 → 編輯器

| `type` | 說明 |
| --- | --- |
| `loadDocument` | 載入筆記內容、檢視模式與文件識別碼 |
| `closeDocument` | 關閉目前文件 |
| `setMode` | 切換即時預覽／閱讀／原始碼模式 |
| `applyTheme` | 套用主題顏色權杖與明暗模式 |
| `scrollToLine` | 捲動至指定行 |
| `insertText` | 插入文字（含貼上圖片流程） |
| `formatAction` | 執行格式動作（粗體、標題、清單、表格、公式、Mermaid 等） |
| `updateAutocomplete` | 更新筆記與標籤自動補全清單 |
| `preparePrint` | 準備列印檢視 |
| `prepareExportHtml` | 產生獨立 HTML 內容 |

### 7.3 編輯器 → 原生

| `type` | 說明 |
| --- | --- |
| `editorReady` | 前端初始化完成 |
| `contentChanged` | 內容變更 |
| `openWikiLink` | 點擊 WikiLink，附目標與錨點 |
| `saveRequested` | 要求儲存（`Ctrl+S`） |
| `requestImageSave` | 貼上圖片，附 Base64 與副檔名 |
| `exportHtmlReady` | 回傳獨立 HTML 內容 |
| `printReady` | 列印檢視準備完成 |

### 7.4 原生 → 圖譜

| `type` | 說明 |
| --- | --- |
| `renderGraph` | 傳入節點／邊資料與中心節點 |
| `applyTheme` | 套用主題顏色 |

### 7.5 圖譜 → 原生

| `type` | 說明 |
| --- | --- |
| `graphReady` | 圖譜前端初始化完成 |
| `graphNodeClicked` | 點擊節點，原生端開啟對應筆記 |

---

## 8. 索引與搜尋架構

### 8.1 資料表

| 資料表 | 內容 |
| --- | --- |
| `Notes` | 筆記相對路徑、名稱、標題、別名、內容、最後寫入時間、字數、行數 |
| `Links` | 來源筆記、目標名稱、標題錨點、顯示別名、行號、上下文片段 |
| `Tags` | 筆記相對路徑與標籤 |
| `NotesFts` | FTS5 虛擬表（external-content，`RelativePath` UNINDEXED、`NoteName`、`Title`、`Content`），由 trigger 與 `Notes` 同步 |

### 8.2 效能設計

- SQLite 啟用 `journal_mode=WAL` 與 `synchronous=NORMAL`，提升讀寫並行能力。
- FTS5 使用 `tokenize='trigram'`，支援中英文子字串搜尋。
- 查詢文字少於 3 個字元時，FTS5 trigram 無法有效匹配，會自動回退為 `LIKE` 查詢。
- 索引採增量更新：變更偵測只投影 `RelativePath`／`LastWriteTicksUtc`，僅對變更筆記載入完整實體。
- `NotesFts` 採 external-content 並以 trigger 同步，避免重複儲存每篇全文；schema 版本不符時自動重建索引。
- 常用比對欄位使用 `NOCASE` collation，查詢可直接命中索引。
- 圖譜查詢避免載入全部內容；局部圖譜直接以 BFS 查詢鄰近節點，不再先建全域圖譜。
- 單篇儲存只更新該篇衍生資料，全域圖譜延後至圖譜頁開啟時重建。

### 8.3 搜尋流程

```mermaid
flowchart LR
    Q["使用者輸入查詢"] --> Len{"長度 >= 3?"}
    Len -- 是 --> FTS["FTS5 MATCH 取得候選路徑"]
    Len -- 否 --> LIKE["LIKE 查詢"]
    FTS --> Group["依筆記分組、擷取命中行"]
    LIKE --> Group
    Group --> Result["搜尋結果（最多 10 行/筆記）"]
```

---

## 9. 設定與持久化

| 資料 | 位置 | 格式 |
| --- | --- | --- |
| 應用程式設定 | `%AppData%\MDNotebook\settings.json` | JSON（camelCase、縮排） |
| 搜尋索引 | `%AppData%\MDNotebook\indexes\vault-<hash>.db` | SQLite |
| 筆記與附件 | 使用者選擇的知識庫 | Markdown／原始檔 |

`AppSettings` 主要欄位：

- 目前與最近知識庫
- 顯示模式與主題配色
- 自動儲存開關與延遲
- 編輯器字型、字級、行高、預設檢視模式
- 附件／每日筆記／範本資料夾與日期格式
- 檔案排序、圖譜顯示選項與局部圖譜深度
- 各知識庫書籤清單
- 視窗位置、大小與最大化狀態

設定寫入具備非同步鎖（SemaphoreSlim），避免並行寫入損毀檔案；讀取失敗時會回退為預設設定並記錄日誌。

---

## 10. 主題架構

- `DisplayModeOption`：`System`、`Light`、`Dark`。
- `ThemePaletteOption`：`WarmYellow`、`ClassicBlue`、`ForestGreen`、`TwilightPurple`、`NeutralGray`。
- `ThemePaletteRegistry` 針對每種「主題 × 明暗」組合提供 `ThemeColorTokens`。
- `ThemeService` 負責：
  - 將色票轉為 XAML `ResourceDictionary`（原生介面）。
  - 設定 `ElementTheme`。
  - 監聽系統色彩變化（跟隨系統模式）。
  - 將色票傳給 WebView2 編輯器與圖譜（`applyTheme`）。

顯示模式與主題彼此獨立，因此 3 種顯示模式 × 5 款主題可組出 15 種組合。

---

## 11. 安全設計

| 面向 | 措施 |
| --- | --- |
| 路徑穿越 | `VaultService.GetFullPath` 正規化並驗證路徑必須位於知識庫根目錄內 |
| 本機資源 | WebView2 僅掛載應用程式資源與目前知識庫，且停用開發者工具 |
| HTML 注入 | 閱讀模式輸出經 HTML Sanitizer 清理 |
| Mermaid | 使用 `securityLevel: 'strict'` |
| 網路 | 前端資源全部內嵌，不載入外部 CDN |
| 日誌 | 不記錄筆記內容與敏感資訊；Release 不輸出主控台日誌；保留 14 天 |
| 當機復原 | 每 5 秒將未儲存內容寫到 `recovery/live/`，正常結束時刪除，下次啟動若還在即視為非預期關閉；攔到未處理例外時另存一份。皆不覆蓋原筆記 |
| 機密 | 專案不含任何 API Key、密碼或憑證 |

---

## 12. 並行與效能設計

- **檔案監看去抖動**：`FileSystemWatcher` 事件經計時器合併，避免短時間大量事件造成重複索引。
- **非同步 I/O**：檔案與資料庫操作使用 `async`／`await`，UI 執行緒不做大量 I/O。
- **取消權杖**：切換分頁或關閉文件時取消未完成的解析與自動儲存。
- **增量索引**：以最後寫入時間比對，只更新變更的筆記。
- **延遲載入 WebView2**：僅在實際顯示時初始化，降低啟動成本。
- **前端最佳化**：
  - Mermaid 採動態載入，縮小初始 bundle。
  - Mermaid SVG 快取採 LRU（上限 100）。
  - 僅計算可視範圍的編輯器裝飾。
  - 圖譜於視窗隱藏時暫停 `requestAnimationFrame`。

---

## 13. 建置與發佈架構

```mermaid
flowchart LR
    subgraph Build["建置"]
        NPM["web-editor<br/>npm run build"] --> Bundle["editor.bundle.js"]
        Bundle --> Assets["src/MDNotebook/Assets/Web"]
        Assets --> Publish["dotnet publish<br/>win-x64"]
    end
    Publish --> Zip["MDNotebook-v<版本>-win-x64.zip"]
    Zip --> Release["GitHub Release"]
```

- 前端編輯器以 esbuild 打包為 ESM bundle，輸出至 `Assets/Web/`，由 C# 專案以 `Content` 複製到輸出目錄。
- 發佈採 **x64 非 Self-Contained**（需 .NET 10 Desktop Runtime），Windows App SDK 以自包含方式隨附。
- 不提供 MSIX／安裝程式。

詳細指令請參閱 [DEVELOPMENT.md](DEVELOPMENT.md)。

---

## 14. 已知限制

- 僅支援 Windows 11 x64，不支援 ARM64。
- 編輯器需 WebView2 Runtime。
- 全域搜尋索引儲存在使用者設定檔，跨裝置不會同步。
- 關聯圖譜為簡化的力導向視覺化，非完整圖形分析工具。
- 不提供雲端同步、協作或行動版。
