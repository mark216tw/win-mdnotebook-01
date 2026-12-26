# MD筆記 系統設計文件

本文件從需求、模組、資料模型、關鍵流程與設計取捨的角度說明 MD筆記（MDNotebook）的系統設計。

- 對應版本：1.3.0
- 最後更新：2026-12-10

---

## 1. 設計目標與範圍

### 1.1 目標

| 編號 | 目標 | 說明 |
| --- | --- | --- |
| G1 | 本地優先 | 筆記為純 `.md`，不依賴專有格式或雲端 |
| G2 | 類 Obsidian 體驗 | 雙向連結、標籤、圖譜、每日筆記、範本 |
| G3 | 現代編輯器 | Live Preview、KaTeX、Mermaid、即時渲染 |
| G4 | 原生 Windows | WinUI 3、Fluent 視覺、視窗狀態與單一實例 |
| G5 | 可維護 | UI 與核心分離、集中套件版本、單元測試 |
| G6 | 離線與隱私 | 前端資源內嵌、不上傳資料 |

### 1.2 範圍外

- 雲端同步、多人協作
- 行動版或 macOS／Linux 版
- 外掛市集
- MSIX／安裝程式發佈
- ARM64 支援

---

## 2. 使用者角色與使用情境

### 2.1 角色

- **一般使用者**：以本機資料夾管理個人知識庫。
- **進階使用者**：搭配 Git／同步工具備份知識庫，使用自訂範本與每日筆記。

### 2.2 主要使用情境

```mermaid
flowchart LR
    A["開啟／建立知識庫"] --> B["瀏覽檔案樹"]
    B --> C["開啟或新增筆記"]
    C --> D["以 Live Preview 編輯"]
    D --> E["建立 WikiLink 與標籤"]
    E --> F["透過反向連結與圖譜探索"]
    D --> G["搜尋／批次取代"]
    D --> H["套用範本或建立每日筆記"]
    D --> I["匯出 PDF／HTML"]
```

| 情境 | 前置條件 | 主要流程 | 成功條件 |
| --- | --- | --- | --- |
| 首次使用 | 已安裝執行環境 | 啟動 → 選擇資料夾 → 建立首篇筆記 | 知識庫開啟且可編輯 |
| 日常撰寫 | 已開啟知識庫 | 開啟筆記 → 編輯 → 自動儲存 | 內容寫入 `.md` |
| 知識連結 | 知識庫有多篇筆記 | 輸入 `[[` → 選擇筆記 → 點擊連結 | 可雙向跳轉 |
| 知識探索 | 已完成索引 | 開啟圖譜 → 點擊節點 | 開啟對應筆記 |
| 整理知識庫 | 有筆記與附件 | 重新命名筆記 → 自動更新連結 | 連結不失效 |
| 清理附件 | 有未被引用附件 | 設定頁或指令面板開啟孤立附件工具 → 勾選 → 刪除 | 僅刪除未引用附件 |
| 備份 | 知識庫可存取 | 複製資料夾或使用 Git | 筆記可還原 |

---

## 3. 系統分解

```mermaid
flowchart TB
    subgraph UI["呈現層"]
        MW["MainWindow<br/>版面、指令、對話框"]
        TV["TabView + WorkspaceTabViewModel"]
        FV["FileTreeNodeViewModel"]
        ED["MarkdownEditorView<br/>WebView2 編輯器"]
        GV["GraphViewControl<br/>WebView2 圖譜"]
        SP["SettingsPage"]
    end

    subgraph APP["應用服務層"]
        TH["ThemeService"]
        WS["WindowStateService"]
        SI["SingleInstanceService"]
        RH["ResourceHelper"]
    end

    subgraph CORE["核心層"]
        SVM["MainViewModel"]
        VS["VaultService"]
        IX["VaultIndexService"]
        MP["MarkdownParserService"]
        DN["DailyNoteService"]
        TP["TemplateService"]
        SS["SettingsService"]
        TR["ThemePaletteRegistry"]
        WB["WindowBoundsHelper"]
    end

    subgraph DATA["資料層"]
        DB[("SQLite 索引")]
        FS[("知識庫檔案")]
        CFG[("settings.json")]
    end

    MW --> TV
    MW --> ED
    MW --> GV
    MW --> SP
    TV --> SVM
    FV --> SVM
    ED --> SVM
    GV --> SVM
    SVM --> VS
    SVM --> IX
    SVM --> MP
    SVM --> DN
    SVM --> TP
    SVM --> SS
    TH --> TR
    WS --> WB
    VS --> FS
    IX --> DB
    IX --> MP
    SS --> CFG
```

---

## 4. 模組設計

### 4.1 MainWindow 與 ViewModel

- `MainWindow` 負責 XAML 版面、事件轉接、對話框（新增／重新命名／刪除／確認）與檔案選擇器。
- `MainViewModel` 為應用程式的狀態中心，持有：
  - 檔案樹、分頁、搜尋結果、標籤樹
  - 大綱、反向連結、未連結提及、出向連結
  - 全域與局部圖譜資料
  - 書籤、最近知識庫、狀態列文字
- `WorkspaceTabViewModel` 代表單一筆記分頁，保存內容、檢視模式、未儲存狀態與自動儲存權杖。
- `FileTreeNodeViewModel` 代表檔案樹節點，支援展開、選取與拖曳。

### 4.2 分頁與分割檢視

- 主分頁（`ActiveTab`）與次要分頁（`SecondaryTab`）可同時存在。
- `IsSplitViewOpen` 控制是否顯示左右分割。
- 分頁支援釘選、拖曳排序、中鍵關閉與未儲存提示。
- 每個分頁各自維護解析與自動儲存權杖，避免切換時互相取消。

### 4.3 編輯器控制項

`MarkdownEditorView` 是原生與 WebView2 的橋接層：

- 延遲初始化 WebView2，掛載 `appassets.mdnotebook` 與 `vault.mdnotebook`。
- 對外提供 `LoadDocument`、`SetMode`、`ApplyTheme`、`InsertText`、`ScrollToLine`、`ExportToPdfAsync`、`GetStandaloneHtmlAsync`、`PrintAsync`。
- 對內處理前端訊息：內容變更、WikiLink 點擊、儲存要求、圖片儲存、匯出與列印完成。
- 維護待處理狀態（待載入內容、待套用主題、待更新補全），以處理 WebView2 尚未就緒的情況。
- Frontmatter 屬性面板由原生 XAML 呈現，變更後透過 `UpdateFrontmatter` 寫回內容。

### 4.4 圖譜控制項

`GraphViewControl` 以獨立 WebView2 顯示力導向圖：

- 接收 `GraphData`（節點與邊），轉為 JSON 傳給前端。
- 套用目前主題色票。
- 節點點擊事件回傳筆記識別碼，由原生端開啟。

### 4.5 核心服務

| 服務 | 狀態 | 執行緒／並行 |
| --- | --- | --- |
| `SettingsService` | 目前設定 | `SemaphoreSlim` 保護讀寫 |
| `VaultService` | 目前知識庫路徑、監看器 | `Lock`、`ConcurrentDictionary`、去抖動計時器 |
| `VaultIndexService` | 目前資料庫路徑 | `SemaphoreSlim` 序列化索引作業 |
| `MarkdownParserService` | 無狀態 | 可並行呼叫 |
| `DailyNoteService` | 無狀態（依設定） | 非同步 I/O |
| `TemplateService` | 無狀態 | 非同步 I/O |

---

## 5. 資料模型

### 5.1 知識庫項目

```text
VaultItem
├─ Name            顯示名稱
├─ RelativePath    相對於知識庫根目錄
├─ IsFolder        是否為資料夾
├─ Children        子項目
└─ LastModified    最後修改時間
```

### 5.2 解析結果

```text
ParsedNoteMetadata
├─ Title           標題
├─ Tags            標籤集合
├─ Aliases         別名集合
├─ Headings        標題大綱
├─ Links           WikiLink 清單
├─ WordCount       字數
└─ LineCount       行數
```

### 5.3 關聯圖譜

```text
GraphData
├─ Nodes : GraphNode[]
│   ├─ Id
│   ├─ Label
│   ├─ IsUnresolved
│   └─ LinkCount
└─ Edges : GraphEdge[]
    ├─ Source
    └─ Target
```

### 5.4 搜尋與取代

```text
SearchResultItem
├─ RelativePath
├─ NoteName
└─ Matches : SearchMatchLine[]
    ├─ LineNumber
    ├─ Text
    ├─ MatchIndex
    └─ MatchLength

BatchReplaceResult
├─ FileCount
├─ TotalReplacementCount
└─ UpdatedContents : Dictionary<path, content>
```

### 5.5 設定

`AppSettings` 為單一 JSON 根物件，包含知識庫、顯示、編輯器、資料夾、排序、圖譜、書籤與視窗狀態。設計上採「單一檔案、向後相容」策略：缺少欄位時使用預設值，未知欄位忽略。

---

## 6. 關鍵流程設計

### 6.1 Markdown 解析

`MarkdownParserService` 使用正規表達式與逐行掃描：

- **Frontmatter**：僅解析檔案開頭 `---` 區塊，交給 YamlDotNet。
- **標題**：`^#{1,6}\s+...`，忽略程式碼區塊內內容。
- **WikiLink**：支援 `[[目標]]`、`[[目標#錨點]]`、`[[目標|別名]]`。
- **行內標籤**：`#標籤`，支援字母、數字、底線、連字號與 `/` 階層，並排除程式碼與標題語境。
- **字數**：以中文字元與單詞 token 計算，忽略程式碼區塊。

設計取捨：自製解析器比完整 AST 解析器輕量，足以支援索引與大綱；實際渲染仍交由前端 CodeMirror／marked。

### 6.2 檔案監看與去抖動

```mermaid
flowchart LR
    EV["FileSystemWatcher 事件"] --> SUP{"是否為自身寫入?"}
    SUP -- 是 --> IGNORE["忽略"]
    SUP -- 否 --> DEB["重置去抖動計時器"]
    DEB --> TIMEOUT{"靜默達延遲?"}
    TIMEOUT -- 是 --> REFRESH["通知 UI 重新整理"]
```

- 監看 `*.md` 與目錄變更。
- 自身寫入以 `_suppressedWrites` 記錄，避免儲存造成無限循環。
- 事件合併後才通知 UI，降低大知識庫的抖動。

### 6.3 索引更新

1. 取得磁碟上所有 Markdown 相對路徑。
2. 與資料庫既有筆記比對：
   - 磁碟有、資料庫無 → 新增。
   - 兩者皆有但寫入時間不同 → 更新。
   - 資料庫有、磁碟無 → 刪除。
3. 更新 `Notes`、`Links`、`Tags`，並同步 FTS。
4. 若 FTS 為空但筆記存在，執行回填。

### 6.4 反向連結與未連結提及

- **反向連結**：查詢 `Links` 中目標名稱等於目前筆記名稱（或去副檔名路徑）的來源。
- **未連結提及**：在索引內容中搜尋筆記名稱，排除已建立連結的位置，回傳上下文片段。
- **出向連結**：查詢目前筆記作為來源的所有 `Links`。

### 6.5 重新命名／移動

```mermaid
sequenceDiagram
    participant User
    participant VS as VaultService
    participant FS as 檔案系統
    participant IX as VaultIndexService

    User->>VS: RenameItem(old, new)
    VS->>FS: 搬移／重新命名
    VS->>IX: 更新所有指向舊名稱的 WikiLink
    IX->>FS: 寫回變更的筆記
    IX->>IX: 重建索引
    VS-->>User: 完成並重新整理 UI
```

設計重點：先完成檔案搬移，再批次更新連結；若更新連結失敗，至少檔案本身已完成重新命名，並記錄錯誤供使用者重試。

### 6.6 孤立附件清理

1. 掃描知識庫中非 Markdown 的附件檔案。
2. 從索引內容與連結中收集所有被引用的附件路徑。
3. 差集即為孤立附件。
4. 顯示清單與大小，使用者勾選並二次確認後刪除。

### 6.7 視窗狀態還原

1. 關閉時保存 `Left`、`Top`、`Width`、`Height`、`IsMaximized`。
2. 啟動時取得所有螢幕工作區。
3. `WindowBoundsHelper.EnsureVisibleBounds` 將視窗限制在有效工作區內，並確保最小尺寸（960×640）。
4. 若儲存位置已不存在於任何螢幕，則置中於主要螢幕。

### 6.8 主題套用

1. `ThemeService.ApplyTheme` 更新設定。
2. 切換對應的 XAML 色票 `ResourceDictionary`。
3. 設定根元素 `ElementTheme`。
4. 將 `ThemeColorTokens` 傳給編輯器與圖譜。
5. 監聽系統色彩變化，於「跟隨系統」時重新計算。

---

## 7. 錯誤處理與復原

| 情境 | 處理方式 |
| --- | --- |
| 設定檔損毀 | 記錄錯誤、回退預設設定 |
| 知識庫無法開啟 | 顯示錯誤訊息，保留目前狀態 |
| 筆記讀寫失敗 | 記錄日誌並於狀態列／對話框提示 |
| 索引建立失敗 | 記錄錯誤，搜尋退回直接掃描 |
| WebView2 初始化失敗 | 記錄錯誤，編輯器顯示未載入狀態 |
| 匯出失敗 | 對話框提示並保留原筆記 |
| 關閉時有未儲存變更 | 二次確認，可選擇儲存／捨棄 |

原則：不吞例外；所有例外至少記錄於 `ILogger`，使用者可見錯誤以繁體中文提示。

---

## 8. 介面與互動設計

- **Fluent 風格**：使用 WinUI 3 原生控制項、圓角 8、4 的倍數間距。
- **空狀態**：未開啟知識庫、無搜尋結果、無反向連結皆有提示。
- **載入狀態**：索引與搜尋期間顯示進度或忙碌狀態。
- **破壞性操作**：刪除筆記、刪除附件、批次取代皆需二次確認。
- **可及性**：可點擊元素提供 `AutomationProperties.Name`，圖示按鈕提供工具提示。
- **鍵盤優先**：常用操作皆有快捷鍵。

---

## 9. 設計取捨

| 決策 | 選擇 | 理由 | 代價 |
| --- | --- | --- | --- |
| UI 框架 | WinUI 3 | 原生 Fluent、現代 Windows 體驗 | 生態與範例較 WPF 少 |
| 編輯器 | WebView2 + CodeMirror 6 | 成熟 Markdown 編輯與擴充生態 | 需 WebView2 Runtime |
| 索引 | SQLite + FTS5 | 單檔、免伺服器、效能佳 | 需處理 FTS 分詞限制 |
| 解析 | 自製輕量解析器 | 可控、無額外依賴、足夠索引需求 | 非完整 CommonMark AST |
| 設定 | 單一 JSON | 簡單、易備份、易除錯 | 無版本化遷移框架 |
| 主題 | 色票註冊表 | 主题 × 明暗組合集中管理 | 新增主題需同步前端 |
| 發佈 | 非 Self-Contained ZIP | 檔案較小、更新 .NET 容易 | 使用者需安裝 Runtime |

---

## 10. 擴充點與後續方向

- 新增主題：擴充 `ThemePaletteOption` 與 `ThemePaletteRegistry`，同步更新前端 CSS 變數。
- 新增 Markdown 擴充：於前端 `editor.js` 增加裝飾與渲染器，後端解析器同步支援索引。
- 新增索引欄位：於 `IndexedNoteEntity` 與資料庫結構加入欄位，並處理舊資料庫升級。
- 外掛系統：目前無設計，若導入需考量沙箱與信任模型。
- 同步：可透過既有純文字結構搭配外部同步工具，不需內建同步服務。

---

## 11. 測試策略

| 層級 | 範圍 | 方式 |
| --- | --- | --- |
| 單元測試 | 解析器、索引、設定、每日筆記、範本、視窗邊界 | xUnit |
| 手動測試 | UI 流程、WebView2、主題、匯出 | 依使用指南操作 |
| 建置驗證 | 全解决方案編譯 | `dotnet build` |
| 靜態檢查 | 格式 | `dotnet format --verify-no-changes` |

目前測試涵蓋：Markdown 解析、連結與標籤、索引與搜尋、每日筆記與範本、視窗邊界校正。
