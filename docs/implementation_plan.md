# 「MD筆記」功能規劃與技術實作計畫

## 目標概述（Goal Description）

打造一款專為 Windows 11 設計的本地優先（Local-First）Markdown 筆記軟體——**MD筆記（MDNotebook）**，提供類似 **Obsidian** 的知識管理體驗。

- **純文字本地儲存**：所有筆記皆為標準 `.md` 檔案，直接存放在使用者指定的資料夾（Vault／知識庫），不綁定專有格式。
- **現代原生介面**：採用 **WinUI 3（.NET 10）** 搭配 Fluent Design，提供流暢的多頁籤工作區與原生效能。
- **所見即所得編輯**：內嵌離線 **WebView2** 編輯器，實現類似 Obsidian Live Preview 的單一編輯區體驗，並支援 Mermaid 圖表、KaTeX 數學公式、程式碼語法高亮與圖片即時預覽。
- **完整知識連結**：內建 `[[WikiLink]]` 雙向連結、反向連結、標籤系統、全文搜尋、文件大綱、每日筆記、範本與互動式關聯圖譜（Graph View）。
- **個人化外觀**：完整支援「跟隨系統／淺色／深色」3 種顯示模式，與 5 款獨立主題（黃色護眼、經典藍、森林綠、暮色紫、中性灰），並同步套用於原生介面與 WebView2 編輯／圖譜畫面。

---

## 需要使用者確認的項目（User Review Required）

> [!IMPORTANT]
> 請確認以下幾項技術與命名設定，確認後即可開始建立專案與實作：
> 1. **組件與命名空間**：預計使用專案名稱 `MDNotebook`、命名空間 `Com.MdNotebook.App`（依 `AGENTS.md` 反向網域慣例）。若您有偏好的網域前綴請告知。
> 2. **發佈與封裝模式**：開發期採用 WinUI 3 未封裝模式（`WindowsPackageType=None`），可直接透過 `dotnet build` / `dotnet run` 執行與除錯，並透過 `AppWindow.SetIcon` 與 `<ApplicationIcon>` 完整套用應用程式圖示。
> 3. **編輯器前端套件打包**：WebView2 內的 Live Preview 編輯器（CodeMirror 6 + KaTeX + Mermaid）與關聯圖譜（Force-Directed Graph）將預先打包為離線靜態資源放於 `Assets/Web/`，確保軟體**完全離線可用**且啟動迅速。

---

## 一、完整功能規劃藍圖（Feature Specification）

### 1. 知識庫（Vault）與檔案管理
- **多知識庫支援**：啟動時自動開啟上次使用的 Vault；支援建立新知識庫、開啟既有資料夾、快速切換最近開啟的知識庫清單。
- **檔案樹（File Explorer）**：
  - 階層式資料夾與 `.md` 筆記樹狀檢視，支援拖曳移動檔案／資料夾。
  - 支援右鍵選單與快捷操作：新增筆記、新增資料夾、重新命名（**自動更新 Vault 內所有指向該筆記的 `[[WikiLink]]`**）、複製路徑、在檔案總管顯示、刪除（移至資源回收筒並跳出 `ContentDialog` 二次確認）。
  - 排序方式切換（名稱 A–Z / Z–A、修改時間新到舊 / 舊到新）。
- **即時檔案系統監控**：透過 `FileSystemWatcher` 監聽外部編輯器對 Vault 的新增、修改、刪除、改名，即時更新檔案樹與索引。
- **附件與圖片管理**：剪貼簿貼上圖片或拖放圖片進編輯器時，自動存至 Vault 設定的附件資料夾（預設 `attachments/`）並插入 Markdown 圖片語法。

### 2. 多頁籤工作區與視窗體驗
- **多頁籤（`TabView`）**：支援同時開啟多篇筆記、拖曳調整頁籤順序、中鍵關閉、釘選頁籤、顯示未儲存變更圓點標記。
- **自動儲存與變更保護**：預設支援延遲自動儲存（可於設定開啟／關閉與調整秒數）；關閉頁籤或視窗時若有未儲存變更，顯示確認對話框。
- **視窗狀態保存（必做）**：關閉時保存視窗寬高、位置、最大化狀態與側邊欄收合狀態；啟動還原前透過 `DisplayArea` 檢查螢幕有效工作區，避免視窗跑出螢幕外。
- **單一實例與系統整合**：重複啟動時自動喚醒既有視窗；支援完整 App 圖示（執行檔、視窗、工作列）。

### 3. 單一編輯區所見即所得（Live Preview Editor）
- **三種檢視模式一鍵切換**：
  - **即時預覽（Live Preview，預設）**：單一編輯區直接渲染標題字級、粗體／斜體／刪除線、引用區塊、清單與可勾選核取方塊（`- [ ]`）、表格、程式碼區塊、內嵌圖片、分隔線、行內連結與 `[[WikiLink]]`；游標移至該行或選取時展開原始 Markdown 語法以便精準編輯。
  - **純閱讀模式（Reading View）**：唯讀排版呈現，適合專心閱讀與點擊連結。
  - **原始碼模式（Source Mode）**：純 Markdown 語法高亮編輯。
- **進階語法渲染**：
  - **Mermaid 圖表**：支援 ` ```mermaid ` 區塊即時渲染流程圖、循序圖、心智圖等，並跟隨目前明暗主題。
  - **KaTeX 數學公式**：支援行內 `$...$` 與區塊 `$$...$$` LaTeX 公式即時渲染。
  - **程式碼高亮**：支援常見程式語言（C#、Python、JS/TS、SQL、JSON、HTML/CSS、Bash 等）語法著色與一鍵複製按鈕。
  - **YAML Frontmatter（屬性區）**：解析檔頭 `---` YAML 區塊（`tags`、`aliases`、`created`、`updated` 等），並於編輯器頂部提供簡潔的屬性折疊檢視。
- **編輯輔助**：
  - 輸入 `[[` 自動跳出筆記與標題補全清單；輸入 `#` 自動跳出既有標籤補全。
  - 支援常用 Markdown 快捷鍵（`Ctrl+B` 粗體、`Ctrl+I` 斜體、`Ctrl+K` 連結、`Ctrl+S` 儲存、`Ctrl+F` 頁內搜尋／取代）與浮動／頂部格式化工具列。
  - 底部狀態列即時顯示字數、行數、目前模式與儲存狀態。

### 4. 雙向連結（Bidirectional Links）與關聯圖譜（Graph View）
- **WikiLink 語法**：支援 `[[筆記名稱]]`、`[[筆記名稱|顯示別名]]`、`[[筆記名稱#標題]]`，點擊（或 `Ctrl+點擊`）直接跳轉；若目標筆記不存在，點擊後自動建立並開啟。
- **反向連結面板（Backlinks）**：顯示所有連結至目前筆記的來源筆記、連結次數與上下文預覽片段，並列出**未連結提及（Unlinked Mentions）**，支援一鍵轉為 `[[WikiLink]]`。
- **出向連結面板（Outgoing Links）**：列出目前筆記指向的所有已存在與尚未建立的連結。
- **關聯圖譜（Graph View）**：
  - **全域圖譜**：以獨立頁籤顯示整個 Vault 的筆記關聯網路（節點大小對應連結數，支援縮放、平移、拖曳節點、懸停高亮鄰居、點擊節點開啟筆記）。
  - **局部圖譜（Local Graph）**：於右側面板即時顯示目前筆記周圍 1～2 層的關聯節點。
  - **篩選與顯示控制**：依標籤／資料夾篩選、顯示或隱藏孤立筆記（Orphans）、顯示或隱藏尚未建立的虛擬連結節點。

### 5. 搜尋、大綱、標籤、每日筆記與範本
- **快速切換器（Quick Switcher，`Ctrl+O`）**：模糊搜尋檔名與別名（`aliases`），鍵盤上下選取即時開啟或建立新筆記。
- **指令面板（Command Palette，`Ctrl+P`）**：集中搜尋並執行所有功能指令（切換主題、開啟今日筆記、套用範本、開啟全域圖譜、切換閱讀模式等）。
- **全域全文搜尋（`Ctrl+Shift+F`）**：跨整個 Vault 快速檢索內文，支援區分大小寫、正規表示式（Regex）、依資料夾／標籤篩選，結果以筆記分組並高亮命中行。
- **文件大綱（Outline / TOC）**：右側面板即時解析 H1–H6 標題樹狀結構，點擊平滑捲動至對應章節。
- **標籤面板（Tags）**：彙整內文 `#tag`、`#父標籤/子標籤` 與 YAML `tags`，顯示階層與筆記數量，點擊即可篩選相關筆記。
- **每日筆記（Daily Notes）**：側邊欄一鍵開啟或建立今日筆記，可自訂存放資料夾（如 `Daily/`）、日期檔名格式（如 `yyyy-MM-dd`）與預設範本。
- **範本系統（Templates）**：指定 Vault 內的範本資料夾（如 `Templates/`），支援變數替換（`{{date}}`、`{{time}}`、`{{title}}`），可快速插入至目前游標處或以範本建立新筆記。

### 6. 外觀主題、設定與關於
- **顯示模式（3 種）**：跟隨系統、淺色、深色；跟隨系統時即時監聽 Windows 系統深淺色切換。
- **配色主題（5 款，與顯示模式完全獨立）**：
  1. **黃色護眼（Eye-Care Amber / Warm Paper）**
  2. **經典藍（Classic Blue）**
  3. **森林綠（Forest Green）**
  4. **暮色紫（Twilight Purple）**
  5. **中性灰（Neutral Gray）**
  - 每款主題皆定義完整的淺色與深色色票（背景層級、卡片底色、強調色、文字層級、邊框色），並同時透過 CSS 變數即時同步至 WebView2 編輯器與關聯圖譜。
- **設定頁（Settings）**：分區管理一般設定（知識庫、自動儲存）、編輯器設定（字型、字體大小、行高、自動配對括號、附件資料夾）、每日筆記與範本設定、外觀與主題設定。
- **關於頁（About）**：讀取組件 `Version` / `FileVersion`，顯示授權與本機資料隱私說明。

---

## 二、介面佈局與系統架構設計

### 視窗佈局（類 Obsidian 三欄式結構）

```
┌────────────────────────────────────────────────────────────────────────────┐
│ [App 圖示] MD筆記  │  [頁籤1] [頁籤2 ●] [全域圖譜] [+]           ─  □  × │
├──┬─────────────────┬──────────────────────────────────┬────────────────────┤
│📁│ 檔案樹 / 搜尋 / │  筆記標題 / 麵包屑  [編輯/閱讀]  │ 大綱 / 反向連結 /  │
│🔍│ 標籤            │ ──────────────────────────────── │ 出向連結 / 局部圖譜│
│🏷️│                 │                                  │                    │
│📅│ ▸ Daily/        │  # 筆記標題                      │ ▸ H2 系統架構      │
│🕸️│ ▸ Projects/     │  支援 **所見即所得** 編輯與      │   ▸ H3 資料層      │
│📄│   - 架構設計.md │  [[雙向連結]]、#標籤、           │ ────────────────── │
│  │   - 會議紀錄.md │  Mermaid 圖表與 KaTeX 公式       │ 反向連結 (3)       │
│  │                 │                                  │ • 專案總覽.md      │
│⚙️│                 │                                  │ • 2026-12-10.md    │
├──┴─────────────────┴──────────────────────────────────┴────────────────────┤
│ 知識庫: MyNotes  │  字數: 1,248  │  行: 42  │  已儲存  │  即時預覽         │
└────────────────────────────────────────────────────────────────────────────┘
```

### 系統分層架構

```mermaid
flowchart TB
    subgraph UI["UI 層（WinUI 3 / XAML + MVVM）"]
        MainWindow["MainWindow + TabView + 自訂標題列"]
        LeftPane["左側欄：檔案樹 / 全文搜尋 / 標籤"]
        CenterPane["主工作區：WebView2 編輯器 / 全域圖譜 / 設定頁"]
        RightPane["右側欄：大綱 / 反向連結 / 出向連結 / 局部圖譜"]
        Overlays["Quick Switcher / Command Palette / ContentDialog"]
    end

    subgraph VM["ViewModel 層（CommunityToolkit.Mvvm）"]
        MainVM["MainViewModel / TabViewModel"]
        ExplorerVM["FileExplorerViewModel / SearchViewModel / TagViewModel"]
        InspectorVM["OutlineViewModel / BacklinksViewModel / GraphViewModel"]
        SettingsVM["SettingsViewModel / ThemeViewModel"]
    end

    subgraph Core["服務層（Services / DI）"]
        VaultSvc["VaultService（檔案讀寫、重新命名、FileSystemWatcher）"]
        ParserSvc["MarkdownParserService（Markdig、WikiLink、Tag、Frontmatter、Outline）"]
        IndexSvc["VaultIndexService（SQLite + EF Core 索引與全文檢索）"]
        DailySvc["DailyNoteService & TemplateService"]
        ThemeSvc["ThemeService（顯示模式 × 5 款主題 + WebView CSS 同步）"]
        WindowSvc["WindowStateService（DisplayArea 檢查 + JSON 保存）"]
    end

    subgraph Storage["資料層"]
        MdFiles["本地 Vault 資料夾（*.md + attachments/）"]
        SqliteDb["本地索引快取（SQLite DB）"]
        AppSettings["使用者設定（%AppData%/MDNotebook/settings.json）"]
    end

    UI --> VM
    VM --> Core
    VaultSvc --> MdFiles
    IndexSvc --> SqliteDb
    ThemeSvc --> AppSettings
    WindowSvc --> AppSettings
```

### WebView2 編輯器與 C# 雙向橋接設計

為確保效能與完全離線運作：
1. **虛擬主機對應**：
   - `https://appassets.mdnotebook/` → 對應應用程式安裝目錄下的 `Assets/Web/`（存放編譯好的 CodeMirror 6、KaTeX、Mermaid、Graph View 靜態資源）。
   - `https://vault.mdnotebook/` → 動態對應目前開啟的 Vault 根目錄，讓編輯器可直接渲染筆記內的本地相對路徑圖片（如 `![圖](attachments/pic.png)`）。
2. **雙向訊息協定（JSON via `PostWebMessageAsJson` / `WebMessageReceived`）**：
   - **C# → JS**：`loadDocument`、`setMode`（live / source / reading）、`applyTheme`（傳遞 CSS 變數色票）、`scrollToHeading`、`insertText`、`updateAutocompleteList`（筆記清單與標籤清單）、`renderGraph`。
   - **JS → C#**：`contentChanged`（防抖同步回 ViewModel 與自動儲存）、`openWikiLink`（點擊連結或建立新檔）、`requestImageSave`（貼上圖片 Base64 轉存檔案）、`cursorStatsChanged`（更新狀態列字數／行數）、`graphNodeClicked`。

---

## 三、預計建立與修改的專案結構（Proposed Changes）

依據 `AGENTS.md` 規範，建立以下專案結構：

### 根目錄與建置設定

#### [NEW] `MDNotebook.sln`
- 包含 `src/MDNotebook/MDNotebook.csproj` 與 `tests/MDNotebook.Tests/MDNotebook.Tests.csproj`。

#### [NEW] `Directory.Build.props`
- 統一設定 `TargetFramework`（`net10.0-windows10.0.19041.0`）、`TargetPlatformMinVersion`（`10.0.22000.0`）、`Nullable=enable`、`ImplicitUsings=enable`、`TreatWarningsAsErrors=true`、`Version=1.0.0`。

#### [NEW] `Directory.Packages.props`
- 集中管理所有 NuGet 套件版本（Central Package Management）：
  - `Microsoft.WindowsAppSDK`
  - `Microsoft.Windows.SDK.BuildTools`
  - `CommunityToolkit.Mvvm`
  - `Microsoft.Extensions.Hosting`
  - `Microsoft.Extensions.Logging` / `Microsoft.Extensions.Logging.Debug`
  - `Microsoft.EntityFrameworkCore.Sqlite`
  - `Markdig`（Markdown AST、標題大綱、YAML Frontmatter 解析）
  - `YamlDotNet`（解析 Frontmatter 屬性如 `tags`、`aliases`）
  - `xunit`、`xunit.runner.visualstudio`、`Microsoft.NET.Test.Sdk`（測試專案）

#### [MODIFY] `AGENTS.md`
- 補齊文末「專案專屬補充」欄位（專案名稱：`MD筆記 (MDNotebook)`、命名空間：`Com.MdNotebook.App`、UI 框架：`WinUI 3`、最低平台：`Windows 11 build 22000`）。

---

### 應用程式專案：`src/MDNotebook/`

#### [NEW] 應用程式入口與設定
- `MDNotebook.csproj`：WinUI 3 未封裝設定（`WindowsPackageType=None`、`ApplicationIcon`、x64 平台、`Assets/Web/**` 複製至輸出目錄）。
- `App.xaml` / `App.xaml.cs`：透過 `Microsoft.Extensions.Hosting` 建立 DI 容器、設定單一實例 `Mutex` + Named Pipe、初始化主題與日誌。
- `Assets/AppIcon.ico` 及相關 PNG 圖示資產。
- `Strings/zh-Hant/Resources.resw`：所有使用者可見繁體中文文案（側邊欄、選單、設定、對話框、空狀態、錯誤提示）。

#### [NEW] `Styles/` 主題與共用樣式
- `Styles/SharedStyles.xaml`：字型階層、間距（4 的倍數）、圓角 8 卡片樣式、按鈕與列表樣式。
- `Styles/Themes/`：5 款主題資源字典（各自包含 `Light` 與 `Dark` `ThemeDictionaries`）：
  - `WarmYellowTheme.xaml`（黃色護眼）
  - `ClassicBlueTheme.xaml`（經典藍）
  - `ForestGreenTheme.xaml`（森林綠）
  - `TwilightPurpleTheme.xaml`（暮色紫）
  - `NeutralGrayTheme.xaml`（中性灰）

#### [NEW] `Models/` 資料模型
- `VaultItem.cs`（資料夾／筆記樹節點）
- `NoteDocument.cs`（筆記內容、Frontmatter、大綱、連結、標籤、未儲存狀態）
- `NoteLink.cs`（正向／反向連結與上下文片段）
- `GraphData.cs`（關聯圖譜節點與邊）
- `AppSettings.cs`（Vault 清單、視窗狀態、外觀模式、主題名稱、編輯器設定、每日筆記與範本設定）
- `SearchResultItem.cs`、`CommandItem.cs`、`HeadingItem.cs`、`TagNode.cs`

#### [NEW] `Services/` 核心商業邏輯與資料層
- `SettingsService.cs`（讀寫 `%AppData%/MDNotebook/settings.json`）
- `WindowStateService.cs`（`AppWindow` 位置／大小／最大化保存與 `DisplayArea` 邊界驗證）
- `ThemeService.cs`（切換 3 種顯示模式與 5 款主題，並輸出對應 CSS 變數給 WebView2）
- `VaultService.cs`（Vault 開啟、遞迴掃描、檔案 CRUD、重新命名時自動更新全庫 WikiLink、附件存檔、`FileSystemWatcher` 防抖監控）
- `MarkdownParserService.cs`（Markdig + YamlDotNet 解析 Frontmatter、`[[WikiLink]]`、`#tag`、H1–H6 大綱）
- `VaultIndexDbContext.cs` & `VaultIndexService.cs`（SQLite + EF Core 維護筆記、連結、標籤與全文檢索索引，支援增量更新）
- `DailyNoteService.cs` & `TemplateService.cs`（每日筆記與範本變數替換）
- `SingleInstanceService.cs`（Mutex + Named Pipe 避免多開並喚醒既有視窗）

#### [NEW] `ViewModels/` MVVM 層
- `MainViewModel.cs`（主視窗狀態、頁籤管理、左右側邊欄切換、Quick Switcher / Command Palette 協調）
- `EditorTabViewModel.cs`（單一筆記頁籤：內容同步、自動儲存、模式切換、字數統計）
- `FileExplorerViewModel.cs`（檔案樹、排序、新增／改名／刪除確認）
- `SearchViewModel.cs`（全文搜尋與 Regex／篩選）
- `TagViewModel.cs`（階層標籤樹與筆記篩選）
- `OutlineViewModel.cs`（目前筆記大綱）
- `BacklinksViewModel.cs`（反向連結、出向連結、未連結提及）
- `GraphViewModel.cs`（全域圖譜與局部圖譜資料與篩選設定）
- `SettingsViewModel.cs`（所有設定項目與 About 資訊）

#### [NEW] `Views/` XAML 視窗與控制項
- `MainWindow.xaml` / `.cs`（自訂標題列 + `TabView` + 三欄式可調寬度佈局 + 底部狀態列）
- `Controls/MarkdownEditorView.xaml` / `.cs`（封裝 WebView2 Live Preview 編輯器與 C# ↔ JS 橋接）
- `Controls/GraphViewControl.xaml` / `.cs`（封裝 WebView2 互動式力導向關聯圖譜）
- `Controls/FileExplorerPane.xaml`、`SearchPane.xaml`、`TagsPane.xaml`
- `Controls/OutlinePane.xaml`、`BacklinksPane.xaml`
- `Dialogs/QuickSwitcherDialog.xaml`、`CommandPaletteDialog.xaml`、`TemplatePickerDialog.xaml`
- `Pages/SettingsPage.xaml`（含 About 區塊）

#### [NEW] `Assets/Web/` 離線前端編輯器與圖譜資源
- `editor.html`、`editor.css`、`editor.bundle.js`（CodeMirror 6 Live Preview 擴充、WikiLink/Tag 補全、Mermaid、KaTeX、語法高亮）
- `graph.html`、`graph.css`、`graph.bundle.js`（HTML5 Canvas 力導向圖譜，支援縮放、拖曳、高亮、點擊跳轉）

---

### 測試與文件

#### [NEW] `tests/MDNotebook.Tests/`
- `MarkdownParserServiceTests.cs`（測試 WikiLink、別名、標題錨點、巢狀標籤、YAML Frontmatter、大綱解析）
- `VaultServiceTests.cs`（測試建立／改名自動更新連結、附件儲存）
- `VaultIndexServiceTests.cs`（測試 SQLite 索引、反向連結、未連結提及、全文搜尋、圖譜資料產生）
- `DailyNoteAndTemplateTests.cs`（測試日期格式與範本變數替換）
- `WindowStateBoundsTests.cs`（測試多螢幕／超界座標修正邏輯）

#### [NEW / MODIFY] 專案文件
- `README.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`
- `docs/DEV_LOG.md`（每個開發階段即時紀錄）

---

## 四、建議實作順序（Execution Milestones）

為了讓每一步都能編譯、測試並驗證品質，核准後將依序執行以下 6 個里程碑（全數完成即達 v1.0.0 完整首版）：

1. **里程碑 1：專案骨架與基礎建設**
   - 建立 `.sln`、`Directory.Build.props`、`Directory.Packages.props`、WinUI 3 專案、DI 容器、App 圖示、視窗狀態服務、單一實例、繁體中文 `.resw`、5 款主題 × 3 種顯示模式。
2. **里程碑 2：核心資料層與解析引擎**
   - 實作 `MarkdownParserService`、`VaultService`（含改名更新連結與 `FileSystemWatcher`）、`VaultIndexService`（SQLite + EF Core）與單元測試。
3. **里程碑 3：主視窗三欄介面與多頁籤工作區**
   - 實作 `MainWindow`（自訂標題列、`TabView`、檔案樹、狀態列、空狀態／載入／錯誤畫面、未儲存變更提醒）。
4. **里程碑 4：WebView2 所見即所得編輯器**
   - 打包並整合離線 CodeMirror 6 Live Preview 編輯器、Mermaid、KaTeX、圖片貼上與渲染、WikiLink／Tag 自動補全、三種檢視模式切換、主題即時同步。
5. **里程碑 5：知識連結、圖譜與效率工具**
   - 實作反向連結／出向連結／未連結提及、大綱面板、標籤面板、全域全文搜尋、全域與局部關聯圖譜（Graph View）、快速切換器（`Ctrl+O`）、指令面板（`Ctrl+P`）。
6. **里程碑 6：每日筆記、範本、設定頁與最終驗證**
   - 實作每日筆記與範本系統、完整設定頁與 About 頁、更新 `README.md` / `CHANGELOG.md` / `RELEASE_NOTES.md` / `docs/DEV_LOG.md`、執行完整建置與測試驗證。

---

## 五、驗證計畫（Verification Plan）

### 自動化測試（Automated Tests）
每個里程碑及最終完成時執行：
```powershell
dotnet build -c Debug
dotnet test -c Debug
dotnet format --verify-no-changes
```
- 確認 0 Warning、0 Error（`TreatWarningsAsErrors=true`）。
- 確認所有 xUnit 單元測試全數通過（涵蓋解析器、索引、搜尋、改名更新連結、每日筆記、範本、視窗邊界檢查）。

### 手動驗證清單（Manual Verification）
1. **啟動與視窗狀態**：開啟「MD筆記」，移動並調整視窗大小後關閉重開，確認位置與大小正確還原；確認工作列與標題列顯示 App 圖示；再次啟動執行檔確認喚醒既有視窗。
2. **主題與顯示模式**：於設定頁切換 3 種顯示模式 × 5 款主題，確認 WinUI 3 原生控制項、WebView2 編輯器與關聯圖譜皆即時切換且可讀性良好。
3. **Live Preview 編輯與進階渲染**：測試標題、清單、核取方塊、表格、程式碼區塊、貼上圖片、Mermaid 圖表與 KaTeX 公式；切換即時預覽／閱讀／原始碼三種模式。
4. **雙向連結與重命名**：輸入 `[[` 自動補全並點擊跳轉；建立不存在的連結筆記；重新命名被連結的筆記，確認來源筆記的 `[[WikiLink]]` 與反向連結面板同步更新。
5. **搜尋、大綱、標籤、每日筆記與圖譜**：測試 `Ctrl+O` 快速切換、`Ctrl+P` 指令面板、`Ctrl+Shift+F` 全文搜尋、每日筆記建立、範本套用，以及全域／局部關聯圖譜互動點擊跳轉。
