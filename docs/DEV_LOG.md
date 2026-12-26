# 開發紀錄

最新紀錄放最上面。每次開發工作都要更新，不要事後補寫。

---

## 2026-12-26 - v1.10.0

### 目標
新增命令列工具，讓終端機與腳本可操作知識庫。

### 變更
- 新增 `src/MDNotebook.Cli`（主控台專案，組件 `mdnb`），重用 `MDNotebook.Core`，未新增套件。
- 主程式是 `WinExe`，無法正常輸出到終端機，因此另立專案。
- 索引放 `%AppData%/MDNotebook/cli-indexes`，不與主程式寫同一個資料庫；設定檔只讀。
- 新增 `CliRunnerTests`。
- 發佈 GitHub Release `v1.10.0`：Release 建置主程式與 `mdnb` 到同一資料夾，打包 `MDNotebook-v1.10.0-win-x64.zip`，附件只放本版更新說明。

### 問題與解法
- Core 索引失敗只記錄不拋出，查詢會回空結果 → CLI 的 logger 印到 stderr 並以結束代碼 1 結束。
- 非 UTF-8 筆記重寫會損毀原內容 → `append` 偵測到即拒絕寫入。

### 驗證
- `dotnet build` 0 警告；`dotnet test` 80 / 80；`dotnet format` 通過。
- Debug 發佈主程式與 CLI 到同一資料夾，以測試知識庫實跑 `new`、`append`（中文管線）、`search`、`tags`、`backlinks`、`daily`。

### 待辦／已知限制
- 合併發佈資料夾後未重新啟動主程式實測。
- `mdnb` 不提供刪除、改名、批次取代，也不能叫主程式開啟指定筆記。

---

## 2026-12-26 - v1.9.1

### 目標
修正窄視窗下編輯區被兩側欄擠掉。

### 變更
- `PaneLayoutHelper`（Core）：編輯區不足 420 有效像素時判定為窄視窗。
- `MainWindow`：窄視窗只保留一側欄（預設收右側；使用者開哪側就收另一側），拉寬後還原；自動收合與壓縮後的寬度不寫入設定。
- 「全部開關側欄」改為先右後左，窄視窗下保留左側。
- 發佈 GitHub Release `v1.9.1`：依 `docs/DEVELOPMENT.md` 以 win-x64、非 .NET Self-Contained、Windows App SDK 自包含建置 `MDNotebook-v1.9.1-win-x64.zip`，附件只放本版更新說明。

### 驗證
- `dotnet build` 0 警告；`dotnet test` 64 / 64；`dotnet format` 通過。
- 實機（125% 縮放）：縮到下限收起右側欄、手動打開右側欄改收左側、拉寬後兩側恢復、關閉後設定仍為兩側開啟且寬度未變、窄視窗啟動正常。

### 待辦／已知限制
- 編輯區較窄時工具列仍會換成四到五行，占用高度。

---

## 2026-12-26 - v1.9.0 實機驗證

### 目標
補做拆分後尚未實機操作的項目（測試知識庫，未改程式）。

### 驗證
- 通過：大綱跳轉、反向與出向連結開啟、外部新增與修改自動更新、檔案樹右鍵（重新命名、複製、刪除、在資料夾新增筆記）、拖放移動、設定頁範本下拉、授權與第三方元件展開、孤立附件清理、視窗下限（125% 縮放下為 1000×700 像素）。

### 問題與解法
- 視窗縮到下限且左右側欄都開啟時，編輯區過窄：工具列直向堆疊、內文看不到。尚未修正。

### 待辦／已知限制
- 未驗證：插入圖片的檔案選擇器、高對比、啟動畫面跳動（v1.7.1、v1.7.2）。

---

## 2026-12-26 - v1.9.0

### 目標
當機復原改為定期寫副本、拆分大檔案、小版本套件升級。

### 變更
- `CrashRecoveryService`：新增暫存副本（寫入、關閉、啟動時轉為當機副本）；`App.xaml.cs` 每 5 秒寫入。
- 拆分 partial 檔案（程式行未增減，只移動並清除多餘 `using`）：`MainWindow`（TabStrip、Panes、Closing）、`VaultService`（Items、Attachments、SampleVault、Watcher）、`MarkdownEditorView`（Messaging、Toolbar、Frontmatter）。
- 套件升級原因：取得修正版。Windows App SDK 1.7 → 1.8.260921001、EF Core 與 Extensions 10.0.5 → 10.0.16、Mvvm 8.4.2、Test SDK 17.14.2、xunit runner 3.1.5、npm 在既有版本範圍內更新。
- 未升級：大版本（Windows App SDK 2.x、.NET 11 系列、marked、mermaid、xunit runner 4）、esbuild 0.28、Windows SDK BuildTools 10.0.28000。

### 問題與解法
- 實機測試第一次啟動到 `bin/Debug` 的舊版 1.4.0 → 方案建置的輸出在 `bin/x64/Debug`。

### 驗證
- `dotnet build` 0 警告 0 錯誤；`dotnet test` 58 / 58；`dotnet format` 通過；`npm test` 23 / 23；NuGet 與 npm 無已知弱點。
- 實機（測試知識庫）：輸入未存檔文字 → 副本產生、原檔未變 → 強制結束 → 重開出現復原提示；存檔後與「不儲存」關閉後副本移除；模式切換、側欄、分割畫面、屬性面板、粗體按鈕可操作。

### 待辦／已知限制
- 副本最多落後 5 秒；編輯器尚未送到主程式的最後幾個按鍵仍無法取回。
- 拆分後的檔案樹監看與附件功能只由單元測試涵蓋，未實機操作。

---

## 2026-12-26 - v1.8.0

### 目標
提升品質：圖示與入口、最小視窗、當機復原、錯誤訊息、高對比、授權資訊、記錄清理、拆分 `MainWindow`、前端套件弱點。

### 變更
- 圖示：反向連結 `E71B`、出向連結 `E8A7`、快速切換 `E8AB`；孤立附件入口移到設定頁。
- `WindowMinSizeService`：下限 800×560 有效像素。
- `CrashRecoveryService`、`ErrorMessageFormatter`、`LogRetention`（Core）；InfoBar 加「開啟記錄檔」。
- 五款主題加 `HighContrast` 字典；`ThemeService` 高對比時改用系統色。
- 拆出 `FileExplorerView`、`SearchPanelView`、`InspectorView` 與對應 ViewModel，移除 `MainWindow.FileTree.cs`。
- KaTeX `^0.16.21` → `^0.19.2`，以 `overrides` 讓 Mermaid 共用。原因：GHSA-238p-pmpm-9mq7；不升 Mermaid 13 以避免大版本變動。

### 問題與解法
- 拆分後啟動即 `NullReferenceException`：面板在版面同步之後才初始化 → 移到 `SyncPaneVisibility` 之前。編譯與單元測試抓不到這類錯誤。

### 驗證
- `dotnet build`：0 警告 0 錯誤；`dotnet test` 55 / 55；`npm test` 23 / 23；`npm audit` 0。
- 實機：啟動、知識庫載入、公式與 Mermaid 公式節點、新圖示、復原通知、舊記錄清除、搜尋面板、局部圖譜、設定頁維護與關於卡片、孤立附件對話框。
- 實機發現既有問題：設定頁範本下拉顯示類別名稱 → 補 `DisplayMemberPath`（修正後僅確認可編譯）。

### 待辦／已知限制
- 未實機操作：大綱點擊、反向與出向連結清單、授權與第三方元件展開、檔案樹右鍵／拖放／重新命名、視窗縮放下限、高對比、實際當機時的副本寫入。
- 當機副本取自主程式已收到的內容，編輯器尚未送出的最後幾個按鍵可能不在其中；原生層當機無法攔截。
- `ErrorMessageFormatter` 的文字寫在 Core，未進資源檔。

## 2026-12-26 - v1.7.2

### 目標
修正文件顯示後內容跳動一次。

### 變更
- `MainWindow.xaml.cs`：`SyncThemeToWebViews` 移到載入知識庫之前。
- 版本 1.7.2。

### 問題與解法
- 編輯器先用 `editor.css` 預設樣式（無閱讀行寬、預設字型與顏色）顯示文件，知識庫載入完才收到主題設定而重新排版 → 提前送出，編輯器就緒時會先套用主題再載入文件。

### 待辦／已知限制
- 依程式流程與 CSS 判斷，僅確認可編譯，尚未實機確認。

---

## 2026-12-26 - v1.7.1

### 目標
修正啟動載入文件後畫面跳動一次。

### 變更
- `MainWindow.xaml.cs`：建構時就依設定套用左右側欄的開合與寬度。
- 版本 1.7.1。

### 問題與解法
- 側欄先以 XAML 預設寬度（260 / 280）顯示，`SyncPaneVisibility` 要等知識庫與文件載入完才套用儲存的寬度 → 在第一次繪製前先套用一次。

### 待辦／已知限制
- 僅確認可編譯，尚未實機確認跳動消失。

---

## 2026-12-26 - v1.7.0

### 目標
補齊介面與功能缺口（閱讀模式捲動、搜尋跳行、資料夾操作、釘選保存、指令面板、圖片插入與嵌入、大綱高亮、即時搜尋、檔案樹右鍵），並更新使用指南。

### 變更
- `web-editor`：新增 `reading-lines.js`（閱讀畫面標記來源行號）；`utils.js` 解析圖片嵌入；`editor.js` 閱讀模式支援 `scrollToLine`、新增 `updateImages` 訊息。
- `VaultService`：`DuplicateNoteAsync`、`GetWikiLinkTo`、`GetImagePathsAsync`（快取，檔案變動時失效）；`MarkdownParserService` 不把圖片嵌入當成連結。
- `MainWindow*`：搜尋命中行按鈕與延遲搜尋、檔案樹右鍵項目、指令面板主題指令、圖片選擇器、大綱高亮。
- `AppSettings.PinnedNotePaths`：保存釘選。
- 版本 1.7.0；更新 `USAGE.md`、`README.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`。

### 問題與解法
- 閱讀畫面沒有行號可對應 → 逐區塊渲染並加 `data-line`，清單與表格再細分到項目／列。

### 驗證
- `dotnet build`：0 警告 0 錯誤；`dotnet test` 45 / 45；`npm test` 23 / 23。
- 瀏覽器以模擬主程式實測：閱讀模式捲動（標題、清單項目、表格列、長程式碼區塊、Callout）、兩種模式的圖片嵌入。

### 待辦／已知限制
- WinUI 介面變更（右鍵選單、搜尋、指令面板、選圖、大綱高亮、釘選）僅確認可編譯，未在應用程式內實機操作。
- 大綱高亮只在即時預覽與原始碼模式跟隨游標。
- 表格與 Callout 內的圖片嵌入在即時預覽不顯示（閱讀模式正常）。
- 編輯器取得焦點時的視窗快捷鍵是否有效，尚未驗證。
- 升級後，既有索引中的 `![[圖片]]` 要等該筆記重新索引才會從出向連結移除。

## 2026-12-26 - v1.6.16

### 目標
讓文件編輯介面操作更順暢。

### 變更
- `web-editor`：新增 `editing.js`（表格儲存格移動、符號包住選取）；`formatting.js` 修正游標位置、粗斜體與清單切換；`editor.js` 加入快捷鍵、括號補齊、中文尋找面板、斜線指令選取範圍。
- `editor.css`：內容區填滿整個面板，空白處可點擊。
- `MarkdownEditorView.xaml`：新增編號清單按鈕與快捷鍵提示。
- 新增 `editing.test.mjs`。

### 問題與解法
- `[[` 自動完成：CodeMirror 以含 `[[` 的文字比對筆記名稱而全數濾掉 → 設 `filter: false`。
- 自動化測試工具整串插入文字時不觸發包住／補齊，需逐鍵驗證。

### 驗證
- `npm test` 17 / 17；`dotnet build` 與 `dotnet test`。
- 在瀏覽器以模擬主程式訊息實測編輯器。

### 待辦／已知限制
- WinUI 工具列變更僅確認可編譯，未在應用程式內實機操作。
- 中文詞沒有分隔，未選取時不會自動套用格式到整個詞。

---

## 2026-12-26 - v1.6.15

### 目標
消除改寫內容被編輯器蓋回的情境、強化外來筆記安全性、改為增量索引，並將打包產物移出版控。

### 變更
- `MainViewModel*.cs`：新增 `TabContentReplaced`，改寫後同步編輯器；`VaultIndexService.Search.cs` 批次取代讀取磁碟內容。
- `web-editor`：新增相依套件 `dompurify`（取代手寫黑名單）；`editor.html`、`graph.html` 加 CSP；`VaultService` 限定附件副檔名。
- `VaultService.cs`、`VaultChangeSet.cs`、`VaultIndexService.ApplyChangesAsync`：watcher 回報變動路徑，只索引受影響項目；監看緩衝區溢位或資料夾移入時完整重掃。
- `MDNotebook.csproj`、`.gitignore`：前端產物改由建置產生。

### 問題與解法
- 首次索引過慢：每篇新筆記都查詢舊連結與標籤 → 只對既有筆記查詢。
- 即時預覽的表格需兩欄以上且分隔列至少三個 `-`（既有限制，未修改）。

### 驗證
- 5,000 篇測試知識庫（Debug）：首次索引 71 → 19 秒；改一篇的索引更新約 0.3–0.9 秒 → 12–73 毫秒。
- 實機：閱讀與即時預覽渲染、圖譜、惡意 HTML、貼圖、外部新增／刪除／移入資料夾。
- 乾淨副本首次 `dotnet build` 可產生並複製前端檔案。

### 待辦／已知限制
- 重新命名、批次取代、連結提及的畫面操作未實機驗證。
- 版本歷史仍保留舊的打包產物。

---

## 2026-12-26 - v1.6.14

### 目標
修正筆記內容可能遺失的情境，並將索引工作移出 UI 執行緒。

### 變更
- `web-editor/src/editor.js`、`utils.js`、`MarkdownEditorView.xaml.cs`、`MainWindow*.cs`：新增 `flush` / `flushed` / `syncContent` 訊息；`contentChanged` 附帶 `docId`（改用頁籤 `Id`，重新命名後仍有效）；存檔、關閉、切換知識庫前先 flush；分割視窗同步。
- `VaultService.cs`：`SaveNoteAsync` 以暫存檔加 `File.Replace` 寫入；`DeleteItem` / `DeleteAttachments` 改送資源回收筒並拒絕刪除根目錄；watcher 抑制自身寫入的所有事件類型（檔案已不存在時不抑制）。
- `VaultIndexService*.cs`：公開方法以 `Task.Run` 執行；索引結構就緒前查詢回傳空結果。
- `MainViewModel*.cs`：忽略過期的查詢結果；`SaveTabAsync` 寫入期間的新輸入仍保持未儲存。
- 新增 `VaultSafetyTests.cs`、`content-sync.test.mjs`。

### 問題與解法
- SQLite 不支援非同步 I/O，`await` 查詢實際在呼叫端執行緒執行 → 改以 `Task.Run`。
- `dotnet build` 的輸出在 `bin/x64/Debug/`，`bin/Debug/` 為舊輸出，實測時勿用錯。

### 驗證
- `dotnet build`：0 警告 0 錯誤；`dotnet test`：35 / 35；`npm test`：8 / 8。
- 以暫時知識庫實機驗證：快速切換分頁、立即關閉視窗、分割視窗雙向同步、外部修改重新載入；另確認刪除項目出現在資源回收筒。

### 待辦／已知限制
- 未量測大型知識庫的效能差異。
- 檔案變動仍會全庫重掃（評估項目第 7 點）。

---

## 2026-12-23 - v1.6.13

### 目標
強化應用程式穩定性與資料安全、移除未使用相依套件、模組化前端編輯器格式指令、減少重複檔案系統呼叫，並改善關聯圖譜互動手感。

### 變更
- `src/MDNotebook.Core/Services/SettingsService.cs`：`SaveAsync` 改為原子寫入（先寫暫存檔再 `File.Move` 覆寫，失敗時清理暫存檔）；`LoadAsync` 讀取失敗時先備份損毀檔（`.corrupt.<timestamp>`）。
- `src/MDNotebook/App.xaml.cs`：`OnLaunched` 補上最外層 `try/catch`；新增 `AppDomain.CurrentDomain.UnhandledException` 與 `TaskScheduler.UnobservedTaskException` 全域監聽並於關閉時退訂。
- `src/MDNotebook/Views/Controls/MarkdownEditorView.xaml.cs`、`src/MDNotebook/Views/Controls/GraphViewControl.xaml.cs`：訂閱 `CoreWebView2.NavigationStarting`（限制僅允許 `https://appassets.mdnotebook/`）與 `CoreWebView2.ProcessFailed`（記錄並嘗試重載復原），新增 `Cleanup()` 退訂事件。
- `src/MDNotebook/Views/MainWindow.xaml.cs`：關閉視窗時呼叫 `CleanupWebViews()` 清理編輯器與圖譜事件訂閱及 `AppWindow.Closing`。
- `src/MDNotebook.Core/Services/VaultIndexService.cs`：`SetExcludedFolders` / `IsExcludedPath` 改用 `Volatile.Write` / `Volatile.Read` 原子交換不可變陣列確保執行緒安全；`InitializeAndIndexVaultAsync` 快取 `(RelativePath, WriteTicksUtc)` 避免重複呼叫 `File.GetLastWriteTimeUtc`。
- `src/MDNotebook/ViewModels/MainViewModel.SearchAndGraph.cs`、`src/MDNotebook/ViewModels/MainViewModel.TabsAndLinks.cs`：`ScheduleBackgroundParse` 與 `ScheduleAutoSave` 由 `async void` 改為回傳 `Task` 的 `ScheduleBackgroundParseAsync` / `ScheduleAutoSaveAsync`。
- `src/MDNotebook/MDNotebook.csproj`、`Directory.Packages.props`：移除未使用的 `Microsoft.Extensions.Hosting`，改為明確宣告 `Microsoft.Extensions.DependencyInjection`。
- `web-editor/src/formatting.js`、`web-editor/src/editor.js`：將純格式指令（`wrapSelection`、`applyHeading`、`toggleLinePrefix`、`toggleOrderedList`、`insertBlockSnippet`、`insertMarkdownLink`、`insertCodeBlock`）抽離至 `formatting.js`，並重建前端資源。
- `src/MDNotebook/Assets/Web/graph.js`：滾輪縮放改以游標位置為錨點、點擊節點新增 5px 拖曳門檻、並於 `hoveredNode` 變更時快取 `cachedNeighbors` 集合。
- `Directory.Build.props`：版本遞增至 `1.6.13`。
- `README.md`、`docs/ARCHITECTURE.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`：同步更新至 `1.6.13`，補齊 `1.6.10`–`1.6.13` 紀錄與本版發行說明。
- 發佈 GitHub Release `v1.6.13`，以 Self-Contained win-x64 建置 `MDNotebook-v1.6.13-win-x64.zip` 並附上本版更新說明。

### 問題與解法
- 移除 `Microsoft.Extensions.Hosting` 後直接明確引用 `Microsoft.Extensions.DependencyInjection`，避免依賴間接傳遞套件。

### 驗證
- `npm run build --prefix web-editor` 與 `npm test --prefix web-editor`：成功（6 / 6 通過）。
- `dotnet build MDNotebook.sln -c Debug`：成功（0 警告、0 錯誤）。
- `dotnet test tests\MDNotebook.Tests\MDNotebook.Tests.csproj -c Debug --no-build`：32 / 32 通過。

---

## 2026-12-23 - v1.6.12

### 目標
改善啟動時編輯器區域因 WebView2 尚未就緒而呈現空白白畫面的問題。

### 變更
- `src/MDNotebook/Views/Controls/MarkdownEditorView.xaml`：在 `EditorWebView` 上方新增 `EditorLoadingOverlay`（`ProgressRing` + 「正在載入編輯器…」），背景跟隨 `AppSurfaceBackgroundBrush`。
- `src/MDNotebook/Views/Controls/MarkdownEditorView.xaml.cs`：於 `editorReady` 完成主題與待載入文件套用後（或初始化失敗/回傳 `null` 時）隱藏 `EditorLoadingOverlay`。
- `Directory.Build.props`：版本遞增至 `1.6.12`。

### 問題與解法
- `v1.6.10` 為了加速首屏顯示，在 `RestoreSessionAsync()` 完成後便立刻隱藏 `LoadingOverlay`；但此時 `EditorWebView` 仍在初始化並載入 `editor.bundle.js`，透明的 WebView2 底層露出空的淺色背景，看起來像「白白一片」→ 在編輯器控制項內加上載入中遮罩直到 `editorReady`。

### 驗證
- `dotnet build MDNotebook.sln -c Debug --no-restore`：成功（0 警告、0 錯誤）。
- `dotnet test tests\MDNotebook.Tests\MDNotebook.Tests.csproj -c Debug --no-build`：32 / 32 通過。

---

## 2026-12-23 - v1.6.11

### 目標
修正 `v1.6.10` 點擊「設定」頁籤時發生 `NullReferenceException` 閃退的問題。

### 變更
- `src/MDNotebook/Views/MainWindow.xaml`：移除 `SettingsView`、`TemplatesView` 的 `x:Load="False"` 宣告，並為頁籤內容區命名 `TabContentGrid`。
- `src/MDNotebook/Views/MainWindow.xaml.cs`：改用 `_settingsView` / `_templatesView` 欄位，於首次開啟「設定」或「範本管理」頁籤時直接 `new` 建立並加入 `TabContentGrid.Children`，保留延遲載入的啟動速度優勢且避免 `FindName` 回傳 `null`。
- `Directory.Build.props`：版本遞增至 `1.6.11`。

### 問題與解法
- 應用程式日誌顯示 `NullReferenceException at MainWindow.SyncActiveTabVisuals() line 468`：在 WinUI 3 中透過 `RootGrid.FindName("SettingsView")` 未能取得 `x:Load="False"` 的延遲載入元素 → 改由程式碼動態延遲建立 `SettingsPage` 與 `TemplatesPage`。

### 驗證
- `dotnet build MDNotebook.sln -c Debug --no-restore`：成功（0 警告、0 錯誤）。
- `dotnet test tests\MDNotebook.Tests\MDNotebook.Tests.csproj -c Debug --no-build`：32 / 32 通過。

---

## 2026-12-23 - v1.6.10

### 目標
提高應用程式啟動速度與首屏筆記顯示速度，減少冷啟動時的非必要初始化、資料庫檢查與視覺樹重繪。

### 變更
- `src/MDNotebook/App.xaml.cs`：
  - 先執行 `SingleInstanceService.TryAcquirePrimaryInstance()` 再建立 DI 容器，避免第二個實例啟動時浪費資源。
  - 以輕量 `ServiceCollection` / `BuildServiceProvider()` 取代 `Host.CreateDefaultBuilder()`，略過未使用的組態與宿主生命週期載入。
- `src/MDNotebook/Helpers/FileLoggerProvider.cs`：將 `Directory.CreateDirectory` 延後至實際寫入日誌時執行。
- `src/MDNotebook/Services/ThemeService.cs`：記錄目前已載入的配色字典（初始為 `App.xaml` 已載入的 `ClassicBlueTheme.xaml`）；初次掛載且配色未變更時，跳過重複載入 XAML 資源字典與雙次 `RequestedTheme` 切換。
- `src/MDNotebook/Views/MainWindow.xaml`、`src/MDNotebook/Views/MainWindow.xaml.cs`：
  - 為預設隱藏的 `SettingsView` 與 `TemplatesView` 加上 `x:Load="False"`，改於開啟對應頁籤時才透過 `RootGrid.FindName` 延遲建立並綁定事件。
  - 移除 `OnRootLoaded` 階段非必要的 `SettingsView.Bind(_viewModel)` 與 `RefreshFolderFilterOptions()`。
- `src/MDNotebook/ViewModels/MainViewModel.cs`、`src/MDNotebook/ViewModels/MainViewModel.SearchAndGraph.cs`：
  - `OpenVaultAsync` 改為先還原上次工作階段（`RestoreSessionAsync`）並立即關閉全螢幕 `LoadingOverlay`，讓使用中筆記優先顯示，再於背景執行 `RefreshVaultAsync`。
  - 啟動或重新整理時，若未開啟全域圖譜頁籤，將 `_globalGraphDirty` 設為 `true` 並略過全域圖譜重建。
  - `OnActiveTabChanged` 與 `RefreshIndexDerivedDataAsync` 僅在對應右側面板實際開啟時才計算未連結提及與局部圖譜。
- `src/MDNotebook.Core/Services/VaultIndexService.cs`：
  - 當 SQLite `user_version` 與 `SchemaVersion` 相符時，跳過 `EnsureCreatedAsync`、FTS/Trigger DDL 腳本與啟動時的雙次 `COUNT(*)` 檢查。
  - 當無檔案新增、刪除或異動時，略過 `SaveChangesAsync` 與 `EnsureFtsBackfilledAsync`。
- `src/MDNotebook/Helpers/WebViewEnvironmentProvider.cs`、`src/MDNotebook/Views/Controls/MarkdownEditorView.xaml.cs`、`src/MDNotebook/Views/Controls/GraphViewControl.xaml.cs`：新增共用的 `CoreWebView2Environment` 提供者，供所有編輯器與圖譜 WebView2 實例共用。
- `Directory.Build.props`：版本遞增至 `1.6.10`。

### 問題與解法
- `Window` 沒有 `FindName` 方法，初次建置報 `CS0103` → 改用 `RootGrid.FindName(...)` 延遲載入 `SettingsView` 與 `TemplatesView`。

### 驗證
- `dotnet build MDNotebook.sln -c Debug --no-restore`：成功（0 警告、0 錯誤）。
- `dotnet test tests\MDNotebook.Tests\MDNotebook.Tests.csproj -c Debug --no-build`：32 / 32 通過。

### 待辦
- 尚未於實機量測冷啟動毫秒數差異。

---

## 2026-12-23 - v1.6.9

### 目標
修正 `v1.6.8` 啟動時因找不到 `MUX_TreeViewItemStyle` 資源而閃退的問題。

### 變更
- `src/MDNotebook/Styles/SharedStyles.xaml`：移除 `VaultTreeViewItemStyle` 上的 `BasedOn="{StaticResource MUX_TreeViewItemStyle}"`，改為直接宣告預設 `Setter`（`Padding`、`Background`、`BorderBrush`、`BorderThickness`、`GlyphBrush`、`MinHeight`、`CornerRadius`、`FocusVisualMargin`、`HorizontalContentAlignment`、`VerticalContentAlignment`）。
- `Directory.Build.props`：版本遞增至 `1.6.9`。
- `README.md`、`docs/ARCHITECTURE.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`：同步更新至 `1.6.9`，並補齊 `1.6.3`–`1.6.9` 的版本紀錄與發行說明。

### 問題與解法
- 啟動日誌顯示 `XamlParseException: Cannot find a Resource with the Name/Key MUX_TreeViewItemStyle`（WinUI 3 內部樣式鍵未對外公開）→ 移除 `BasedOn` 並直接列出對應屬性 `Setter`。

### 待辦
- 無。

---

## 2026-12-23 - v1.6.8

### 目標
縮小檔案總管清單中每個文件與資料夾圖示相對於左側欄邊緣的距離。

### 變更
- `src/MDNotebook/Styles/SharedStyles.xaml`：新增 `VaultTreeViewItemStyle`（基於 `MUX_TreeViewItemStyle`），將 `ExpandCollapseChevron` 的左右內距從 `14,0` 調整為 `6,0,4,0`（多選模式為 `0,0,4,0`），並保留所有視覺狀態、多選、拖曳與無障礙設定。
- `src/MDNotebook/Views/MainWindow.xaml`：`VaultTreeView` 的 `TreeViewItem` 套用 `VaultTreeViewItemStyle`，並將內容 `StackPanel` 的內距從 `2,3` 調整為 `0,3`。
- `Directory.Build.props`：版本遞增至 `1.6.8`。

### 問題與解法
- WinUI 3 預設 `TreeViewItem` 的 `ExpandCollapseChevron` 即使在無子項目的文件節點（箭頭隱藏）上仍保留 `Padding="14,0"`（28 DIP），加上 `TreeViewItemPresenterMargin`（4 DIP）與 `StackPanel` 內距（2 DIP），導致根目錄文件圖示距離邊緣過遠 → 透過自訂 `VaultTreeViewItemStyle` 縮小 `ExpandCollapseChevron` 內距，將根目錄文件圖示距左側欄邊緣縮短 20 DIP（34 → 14 DIP）。

### 待辦
- 無。

---

## 2026-12-23 - v1.6.7

### 目標
修正即時預覽的標題（H1–H6）未顯示粗體的問題，使其與閱讀模式一致。

### 變更
- `src/MDNotebook/Assets/Web/editor.css`：
  - 移除 `#editor-host .cm-line` 上的 `font-weight: 400;`（改由 `#editor-host .cm-content` 繼承）。
  - 將 `.md-h1`–`.md-h6` 提升為 `#editor-host .cm-line.md-h*`，確保字重、字級、顏色與底線完全生效，與閱讀模式一致。
- `Directory.Build.props`：版本遞增至 `1.6.7`。

### 問題與解法
- `#editor-host .cm-line` 的 CSS 特異性（`1,1,0`）高於 `.md-h1`–`.md-h6`（`0,1,0`），導致標題的 `font-weight` 被覆蓋為 `400` → 移除 `.cm-line` 上的 `font-weight: 400` 並提升標題選擇器特異性。

### 待辦
- 無。

---

## 2026-12-23 - v1.6.6

### 目標
1. 為閱讀模式的程式碼區塊加入離線語法上色。
2. 修正即時預覽文字比閱讀模式粗的問題。
3. 修正即時預覽行距與閱讀模式不一致的問題。

### 變更
- `src/MDNotebook/Assets/Web/editor.css`：
  - 將 `.cm-editor`、`.cm-scroller`、`.cm-content`、`.cm-line` 改為 `#editor-host .cm-*` 選擇器以提升特異性，確保覆蓋 CodeMirror 6 動態注入的 `baseTheme`（原本 `.cm-scroller` 的 `font-family: monospace` 與 `line-height: 1.4` 蓋過了 `editor.css`，導致中文字型落回系統等寬字型而顯得較粗，且行距被鎖在 `1.4`）。
  - 明確指定 `#editor-host .cm-editor`、`.cm-scroller`、`.cm-content`、`.cm-line` 與 `#reading-view` 的 `font-weight: 400`。
  - 新增 `.syn-keyword`、`.syn-string`、`.syn-number`、`.syn-comment`、`.syn-function`、`.syn-type`、`.syn-variable`、`.syn-operator` 語法上色樣式（共用 `--syn-*` 主題變數）。
- `web-editor/src/editor.js`：
  - 移除 `mdHighlightStyle` 中 `tags.heading` 的 `fontWeight: '700'` 與 `color` 覆寫，讓 `.md-h1`–`.md-h6` 正確套用各自的字重與顏色（與閱讀模式一致）。
  - 運用既有的 `@codemirror/language`（`LanguageDescription`）、`@codemirror/language-data`（`languages`）與 `@lezer/highlight`（`highlightCode`、`tagHighlighter`）在閱讀模式對 fenced code blocks 進行離線語法上色（無新增依賴，並使用 DOM `createTextNode` / `span.textContent` 建構避免 XSS）。
  - `prepareExportHtml` 一併匯出 `--syn-*` 變數與 `.syn-*` 樣式。
- `Directory.Build.props`：版本遞增至 `1.6.6`。

### 問題與解法
- CodeMirror 6 透過 `style-mod` 在 `<head>` 動態注入 `.ͼ1 .cm-scroller`（特異性 `0,2,0`），覆蓋了 `editor.css` 的 `.cm-scroller`（`0,1,0`）→ 改以 `#editor-host .cm-scroller`（`1,1,0`）確保 `font-family`、`line-height` 與 `.cm-line` 內距一律生效。

### 待辦
- 無。

---

## 2026-12-23 - v1.6.5

### 目標
統一即時預覽（Live Preview）與閱讀模式（Reading View）的排版、標題層級、水平對齊與元件外觀。

### 變更
- `src/MDNotebook/Assets/Web/editor.css`：
  - 移除 `.cm-line` 與 `.md-h1`–`.md-h6` 的 `4px` 左右內距，對齊閱讀模式與區塊元件邊界；統一 `.cm-scroller` 與 `#reading-view` 底部內距為 `120px`。
  - 補齊 `#reading-view` 的 `h1`–`h6` 行高、字級、字重、顏色、字距與底線（與 `.md-h1`–`.md-h6` 完全一致），並修正第一個標題的 `padding-top: 4px`。
  - 調整 `#reading-view` 段落／清單／引言／程式碼區塊／表格／Mermaid 的間距與圓角，並將 `.reading-math-block` 套用與 `.md-math-block` 相同的置中與內距樣式。
  - 閱讀模式無序清單項目符號套用強調色、核取方塊套用與即時預覽一致的樣式。
- `web-editor/src/editor.js`：
  - 於 `renderReadingView` 透過 `TreeWalker` 將行內 `#tag` 渲染為 `.md-tag-pill` 標籤膠囊（跳過程式碼、標題、連結、Frontmatter、數學公式與色碼）。
  - 為已完成待辦事項（`input[type="checkbox"]:checked`）的文字加上 `.md-task-done` 刪除線與弱化色（停在巢狀清單之前）。
  - 重新打包 `Assets/Web/editor.bundle.js`。
- `Directory.Build.props`：版本遞增至 `1.6.5`。

### 問題與解法
- 閱讀模式標題未指定 `line-height` 而繼承內文 `1.75`，且 `h4`–`h6` 落回瀏覽器預設字級與顏色 → 改為與即時預覽完全相同的樣式數值與 `::after` 底線定位。
- 閱讀模式 `pre` 內文字雙重縮小風險與行高過高 → 將 `font-size: 0.88em; line-height: 1.6;` 移至 `pre`，`pre > code` 設回 `1em`。

### 待辦
- 若希望單一換行（Enter）在閱讀模式也保留換行（如同 Obsidian 關閉嚴格換行），可再評估是否新增設定開關切換 `marked` 的 `breaks` 選項。

---

## 2026-12-23 - v1.6.4

### 目標
執行高投資報酬率（ROI）的效能、穩定性、架構模組化與測試覆蓋優化。

### 變更
- **UI 與效能**：
  - `Views/Controls/MarkdownEditorView.xaml.cs`：Frontmatter 屬性面板改為展開時才延遲重建 UI（`_frontmatterDirty`）；移除硬編碼字串，改由 `Strings/zh-Hant/Resources.resw` 讀取。
  - `Views/Pages/SettingsPage.xaml.cs`：`LoadVersionInfo()` 改讀 `AssemblyInformationalVersionAttribute`（不再誤顯示 `AssemblyVersion`）。
  - `Views/Controls/MarkdownEditorView.xaml.cs`、`Views/Controls/GraphViewControl.xaml.cs`：對外公開的 `EnsureInitialized` 改為 `Task EnsureInitializedAsync()` 並快取初始化 Task，避免競態與 `async void`。
- **索引與搜尋**：
  - `MDNotebook.Core/Models/AppSettings.cs`：新增 `ExcludeTemplatesFromIndex`（預設 `true`）。
  - `MDNotebook.Core/Services/VaultIndexService*.cs`：拆分為 `VaultIndexService.cs`、`VaultIndexService.Search.cs`、`VaultIndexService.Graph.cs`；新增 `SetExcludedFolders` 排除範本資料夾索引；標籤篩選改用 SQL `EXISTS` 子查詢取代大型 `IN` 清單；行掃描改用 `AsSpan().EnumerateLines()` 降低配置。
  - `tests/MDNotebook.Tests/VaultServiceAndIndexTests.cs`：新增排除資料夾索引單元測試。
- **架構拆分**：
  - `Views/MainWindow.xaml.cs` 拆分為 `MainWindow.xaml.cs`、`MainWindow.FileTree.cs`、`MainWindow.Tabs.cs`、`MainWindow.SearchAndShortcuts.cs`；資料夾／標籤篩選標籤移至 `.resw`。
  - `ViewModels/MainViewModel.cs` 拆分為 `MainViewModel.cs`、`MainViewModel.TabsAndLinks.cs`、`MainViewModel.SearchAndGraph.cs`，並串接 `ExcludeTemplatesFromIndex`。
- **前端編輯器模組化與測試**：
  - `web-editor/src/` 抽出 `utils.js` 與 `block-scanner.js`，並重新打包 `Assets/Web/editor.bundle.js`。
  - 新增 `web-editor/test/editor-utils.test.mjs` 並加入 `npm test`（`node --test`）腳本。
- **文件與版本**：版本提升至 `1.6.4`，同步更新 `README.md` 與 `docs/ARCHITECTURE.md`。

### 問題與解法
- `SettingsPage` 原本讀取 `Assembly.GetName().Version`，顯示 `1.6.0` 而非 `1.6.4` → 改讀 `AssemblyInformationalVersionAttribute` 並去除 `+sha` 後綴。

### 待辦
- 評估是否為 `sanitizeHtml` 補上 DOM-based 測試（例如 jsdom）。

---

## 2026-12-23 - v1.6.3

### 目標
修正 `dotnet build` 因 `YamlDotNet` 16.3.0 已知弱點觸發 `NU1903`（`TreatWarningsAsErrors`）而失敗的問題。

### 變更
- `Directory.Packages.props`：將 `YamlDotNet` 由 `16.3.0` 升級至 `18.1.2`（修補 GHSA-r5w3-c3gf-w53h / CVE-2026-142212）。

### 問題與解法
- `error NU1903`：套件 `YamlDotNet` 16.3.0 具有高嚴重性弱點 GHSA-r5w3-c3gf-w53h → 依安全公告升級至修補版本 `18.1.2`；專案僅使用 `IDeserializer` 與 `DeserializerBuilder`，API 相容無須修改程式碼。

### 待辦
- 無。

---

## 2026-12-22 - v1.6.3

### 目標
修正檔案總管側邊欄縮窄時標題文字與工具列按鈕重疊，以及即時、原始碼、閱讀三種檢視模式頂部出現多餘空白行的問題。

### 變更
- `Views/MainWindow.xaml`、`Views/MainWindow.xaml.cs`：為檔案總管標題列（`FilesHeaderGrid` 與 `FilesHeaderActions`）加入 `SizeChanged` 處理，動態計算標題文字與右側工具列按鈕所需寬度；當可用寬度不足時自動隱藏「檔案總管」標題文字，並快取標題寬度以確保拉寬後正確恢復顯示。
- `Assets/Web/editor.css`：將 `.cm-scroller` 與 `#reading-view` 的上方內距由 `32px` 調整為 `10px`，移除 `.cm-content` 預設上方內距與 `#reading-view > :first-child` 上方外距，並縮減第一行標題的 `padding-top`。
- `Directory.Build.props`：版本提升至 1.6.3。

### 問題與解法
- WinUI 3 中 `Collapsed` 元素呼叫 `Measure` 會回傳 `0` → 快取標題在 `Visible` 狀態量測到的寬度，拉寬時才能正確判斷是否重新顯示。
- `#reading-view` 內部首個元素（如 `h1`、`p`）的 `margin-top` 不會與容器折疊，會疊加在頂部 `padding` 之上 → 加上 `#reading-view > :first-child { margin-top: 0; }`。

### 待辦
- 已於 2026-12-23 將 `YamlDotNet` 升級至 `18.1.2`，`NU1903` 建置錯誤已解除。

---

## 2026-12-11 - v1.6.2

### 目標
修正內建範本選單右側超出對話框，以及在檔案總管點擊目錄後新增筆記會導致目錄收合的問題。

### 變更
- `Views/Pages/TemplatesPage.xaml.cs`、`Views/MainWindow.Dialogs.cs`：移除內建範本與套用範本 `ContentDialog` 容器的固定寬度（`Width = 540`／`520`），改用 `HorizontalAlignment.Stretch` 並明確停用 `ScrollViewer` 水平捲動，避免內容寬度超過 WinUI 3 `ContentDialog` 預設最大內容寬度（500 DIP）。
- `ViewModels/MainViewModel.cs`：`RefreshVaultCoreAsync` 改以 `SyncFileTreeNodes` 就地同步檔案樹節點（不再 `FileTree.Clear()` 全部重建），`OpenVaultAsync` 切換知識庫時先清空 `FileTree`。
- `Views/MainWindow.xaml.cs`：`RevealActiveNoteInTreeAsync` 同步檢查 `TreeViewItem` 容器的 `IsExpanded` 狀態，確保新筆記所屬目錄正確展開。
- 版本提升至 1.6.2；更新 `RELEASE_NOTES.md`，以 Self-Contained win-x64 建置 `MDNotebook-v1.6.2-win-x64.zip` 並發佈 GitHub Release。

### 問題與解法
- WinUI 3 `ContentDialog` 預設 `ContentDialogMaxWidth` 為 548、內距左右各 24（可用內容寬度 500），子容器設 `Width = 540` 會導致右側超出對話框 → 移除固定寬度改為自動延展並關閉水平捲動。
- `RefreshVaultCoreAsync` 原本呼叫 `FileTree.Clear()` 後以新物件重建樹並預先設 `IsExpanded = true`，WinUI 3 `TreeView` 在建立新容器時會將 `IsExpanded` 重設為 `false` 導致目錄收起 → 改採就地比對增刪移動節點，保留原 `FileTreeNodeViewModel` 與 `TreeViewItem` 容器實例。

### 待辦
- 無。

---

## 2026-12-11 - v1.6.1

### 目標
擴充內建範本並改為橫向選單節省空間、修正檔案樹拖曳目錄未實際移動的問題、更換新增筆記按鈕圖示，以及點擊目錄後新增筆記預設建立於該目錄。

### 變更
- `MDNotebook.Core/Services/BuiltInTemplateCatalog.cs`：新增學習筆記、問題排查、決策紀錄、訪談紀錄、任務清單、靈感速記六款內建範本（共 12 款）。
- `Views/Pages/TemplatesPage.xaml.cs`：內建範本對話框改以橫向換行 `WrapPanel` 搭配 `ToggleButton` 排列，大幅減少垂直空間並維持即時預覽。
- `Views/MainWindow.xaml`、`Views/MainWindow.xaml.cs`：
  - 檔案樹 `VaultTreeView` 改採原生 `CanDragItems` / `CanReorderItems` 並實作 `DragItemsStarting` 與 `DragItemsCompleted`，放開後實際呼叫 `MoveItemAsync`／`MoveItemsAsync` 移動檔案或資料夾；失敗或同層重排時重整檔案樹以確保介面與磁碟一致。
  - 檔案總管「新增筆記」按鈕與快速切換器建立新筆記項目圖示由鉛筆（`\uE70F`）改為加號（`\uE710`）。
  - 點擊資料夾後執行新增筆記（工具列按鈕、`Ctrl+N`、頁籤 `+`、指令面板）預設帶入該目錄，並在新增筆記對話框提供「儲存位置」下拉選單。
- `Views/MainWindow.Dialogs.cs`、`Strings/zh-Hant/Resources.resw`：新增筆記對話框加入「儲存位置」欄位與對應資源字串。
- `tests/MDNotebook.Tests/DailyNoteAndTemplateTests.cs`：補強內建範本數量與唯一 ID 驗證。
- 版本提升至 1.6.1。

### 問題與解法
- WinUI 3 `TreeView` 預設啟用內建項目拖放，會直接移動綁定集合中的節點並攔截自訂 `TreeViewItem.Drop`，導致畫面看似移動成功但磁碟未異動 → 改為訂閱 `TreeView.DragItemsStarting` 與 `DragItemsCompleted`，依 `args.NewParentItem` 決定目標資料夾並呼叫 `MoveItemAsync`／`MoveItemsAsync` 實際執行移動。

### 待辦
- 無。

---

## 2026-12-11 - v1.6.0

### 目標
強化範本系統：新增筆記時選範本、插入或取代整篇、變數與游標定位、設定頁範本選項，以及獨立的範本管理頁；並提供可自行加入的內建範本、修正設定頁寬螢幕時排版偏右。

### 變更
- `MDNotebook.Core/Services/TemplateService.cs`：新增 `{{title}}`、`{{filename}}`、`{{vault}}`、`{{date:格式}}`、`{{time:格式}}`、`{{datetime:格式}}` 與 `{{cursor}}`；新增範本清單、建立、改名、刪除 API。
- 新增 `Models/TemplateRenderResult.cs`、`Models/TemplateInfo.cs`，`AppSettings` 增加 `NewNoteTemplatePath`。
- 新增 `Models/BuiltInTemplate.cs`、`Services/BuiltInTemplateCatalog.cs`，內建會議紀錄、每日筆記、閱讀筆記、專案計畫、每週回顧、通用筆記六款範本；`TemplateService` 新增 `GetBuiltInTemplates` 與 `AddBuiltInTemplateAsync`。
- `MDNotebook.Core/Services/VaultService.cs`：抽出 `GetUniqueNotePath`，`CreateNoteAsync` 沿用唯一檔名邏輯。
- `web-editor/src/editor.js`：`insertText` 支援游標位移，新增 `replaceContent`（保留 undo 並觸發內容同步）。
- `MarkdownEditorView`：`TryInsertText` 支援游標位移，新增 `TryReplaceDocument`。
- 新增筆記對話框加入範本下拉；指令面板快速建立筆記沿用預設範本。
- 套用範本對話框新增「插入至游標位置／取代整篇內容」選項與原始碼預覽。
- 新增 `Views/Pages/TemplatesPage` 與 `TabKind.Templates`，整合功能區按鈕與命令面板「管理範本」。
- 範本管理頁新增「內建範本」按鈕，可挑選內建範本加入範本資料夾（同名時自動產生唯一檔名）。
- 設定頁新增「預設新筆記範本」與「每日筆記範本」下拉選單。
- `Views/Pages/SettingsPage.xaml`：ScrollViewer 內容改為 `HorizontalAlignment="Center"`，修正寬視窗時整個排版靠右的問題。
- 版本提升至 1.6.0。

### 問題與解法
- `sender == ComboBox` 觸發 CS0252（參考比較警告視為錯誤）→ 改用 `ReferenceEquals`。
- 範本預覽原想直接讀 `Application.Current.Resources["AppBorderBrush"]`，但 ThemeResource 不一定存在於根資源 → 移除硬取資源，避免例外。
- 新增筆記若先渲染再建立，可能因檔名碰撞造成標題與實際檔名不一致 → 先以 `GetUniqueNotePath` 決定最終檔名，再以該標題渲染。

### 待辦
- 範本檔仍會出現在檔案樹、搜尋與圖譜；評估是否將 `Templates` 資料夾排除於索引。

---

## 2026-12-11 - v1.5.5

### 目標
修正插入／套用範本失敗時沒有任何提示，以及啟動索引覆蓋層文字與背景內容重疊的問題。

### 變更
- `Views/MainWindow.Dialogs.cs`：
  - `ShowTemplatePickerAsync` 在未開啟知識庫、目前頁籤不是筆記時改以 `ContentDialog` 提示原因，不再靜默返回。
  - 範本讀取／渲染／插入流程加上 `try/catch`，失敗時透過錯誤 InfoBar 顯示「套用範本失敗：{原因}」。
  - 新增共用 `ShowMessageDialogAsync` 簡易提示對話框。
- `Views/Controls/MarkdownEditorView.xaml.cs`：
  - `InsertText` 改為 `TryInsertText` 並回傳是否已送出；編輯器尚未就緒時回傳 `false`，由呼叫端提示「請稍後再試」。
- `ViewModels/MainViewModel.cs`、`Views/MainWindow.xaml.cs`：
  - 移除 `InsertTextRequested` 事件，改由 `RenderTemplateForActiveNoteAsync` 回傳渲染後內容，讓 UI 能依插入結果顯示提示。
- `Views/MainWindow.xaml`：
  - 移除 `LoadingOverlay` 的 `Opacity="0.85"`，改為完全不透明遮蔽，避免「正在索引知識庫…」與底下文字重疊。
- `Strings/zh-Hant/Resources.resw`：新增範本提示相關字串。

### 問題與解法
- 覆蓋層使用 `Opacity` 會連同背景與子元素一起半透明，導致底下歡迎畫面／空白頁提示透出；改為移除 `Opacity` 即可完全遮蔽。
- 範本插入僅在 WebView 的 `_isReady` 為真時才會送出訊息，未就緒時沒有任何回饋 → 改為回傳布林值並由呼叫端提示使用者稍後再試。

### 待辦
- 無。

## 2026-12-11 - v1.5.4

### 目標
修正關閉或切換編輯器頁籤時，左側檔案總管的選取／勾選狀態錯亂且未即時同步的問題。

### 變更
- `Views/MainWindow.xaml`、`Views/MainWindow.xaml.cs`：
  - `VaultTreeView` 預設改為 `SelectionMode="Single"`，並於檔案總管標題列新增「批次選取」切換按鈕（`FileTreeMultiSelectButton`）控制是否進入 `Multiple` 多選模式；批次選取模式下點擊不開啟頁籤，右鍵批次移動／刪除改讀 `VaultTreeView.SelectedItems`。
  - `RevealActiveNoteInTreeAsync` 改以 `ItemsSource` 對應的 `VaultTreeView.SelectedItem` 與 `ContainerFromItem` 定位並加上 `_treeRevealVersion` 防競態；當所有頁籤關閉或切換至非筆記頁籤時即時清除選取；知識庫刷新完成後同步回目前筆記。
  - `CloseTabAsync` 改為先更新 `_viewModel.ActiveTab` 再移除頁籤，避免移除過程觸發舊頁籤回寫檔案樹選取。

### 問題與解法
- `VaultTreeView` 以 `ItemsSource` 繫結且常駐 `SelectionMode="Multiple"`，導致每次點擊開檔都會切換核取方塊，且原 `RevealActiveNoteInTreeAsync`／右鍵選單存取的 `RootNodes`／`SelectedNode`／`SelectedNodes` 在 `ItemsSource` 模式下皆為空，無法同步或清除選取 → 改回預設 `Single` 單選並搭配獨立批次選取開關，全面改用 `SelectedItem`／`SelectedItems`／`ContainerFromItem`。

### 待辦
- 無。

## 2026-12-11 - v1.5.3

### 目標
讓使用者在編輯筆記時可一眼辨識檔案所在目錄，並快速定位或開啟實體路徑。

### 變更
- `Views/Controls/MarkdownEditorView.xaml(.cs)`、`Styles/SharedStyles.xaml`：
  - 於編輯器工具列下方新增檔案路徑麵包屑列（顯示 `知識庫 / 子資料夾 / 檔名.md`），點擊資料夾區段可展開並定位至左側檔案樹；右側附上「複製完整路徑」與「在檔案總管中顯示」按鈕。
- `Views/MainWindow.xaml(.cs)`、`Strings/zh-Hant/Resources.resw`：
  - 頁籤（`TabViewItem`）與分割視窗標題加入路徑 ToolTip，並在頁籤右鍵選單新增「在檔案樹中定位」、「在檔案總管中顯示」、「複製相對路徑」、「複製完整路徑」。
  - 底部狀態列顯示目前筆記的相對路徑，點擊即可複製完整路徑；知識庫名稱亦加上完整資料夾路徑 ToolTip；筆記重新命名或移動時即時同步更新所有路徑顯示。

### 問題與解法
- `ThemeService` 切換主題時係透過置換 `ThemeDictionaries` 並切換 `RequestedTheme` 觸發刷新，動態建立的麵包屑文字若直接指派 `Application.Current.Resources` 筆刷實例將無法跟隨主題更新 → 改以具 `{ThemeResource ...}` 的 `Style`（`BreadcrumbSegmentButtonStyle`、`MutedCaptionTextStyle`、`BodyTextStyle`）套用。

### 待辦
- 無。

## 2026-12-11 - v1.5.2

### 目標
修正即時預覽（Live Preview）模式中部分文字點擊位置向上偏移的問題。

### 變更
- `Assets/Web/editor.css`：
  - 移除 `.cm-line` 裝飾樣式（`.md-h1`、`.md-h2`、`.md-codeblock-start`、`.md-codeblock-end`、`.md-frontmatter-end`）上的垂直 `margin-top`／`margin-bottom`，並為 `.cm-line` 明確設為 `margin: 0`。
  - `.md-h1`、`.md-h2` 改以 `padding-bottom` 搭配 `::after` 偽元素繪製底線，保留底線下方留白同時維持 `.cm-line` 的 `getBoundingClientRect().height` 與實際版面一致。

### 問題與解法
- CodeMirror 6 的 `measureVisibleLineHeights()` 只讀取各 `.cm-line` 的 `getBoundingClientRect().height`（不含 CSS `margin`），導致有 `margin-top`／`margin-bottom` 的標題、程式碼區塊、Frontmatter 會讓後續行的實際視覺位置逐段下移，而 `HeightMap` 記錄的 Y 座標偏高，使 `posAtCoords()` 命中偏下、必須點擊文字上方才能選取 → 全面移除 `.cm-line` 的垂直外距，改用 `padding`（與 `::after` 底線）承擔留白。

### 待辦
- 無。

## 2026-12-11 - v1.5.1

### 目標
修正即時預覽（Live Preview）模式點擊有樣式文字時偶發自動選取並彈出浮動選單的問題。

### 變更
- `web-editor/src/editor.js`（並重新打包 `Assets/Web/editor.bundle.js`）：
  - 新增 `isPointerDown` 旗標與 `refreshLiveDecorationsEffect`，透過 `EditorView.domEventObservers` 在左鍵 `mousedown` 時暫停因 `selectionSet` 觸發的 Live Preview 語法展開（`liveInlinePlugin`、`liveBlockField`），並於 `window` 的 `mouseup`／`blur`／`dragend` 才統一刷新裝飾與更新浮動選字工具列。
  - `updateSelectionToolbar` 在 `isPointerDown` 期間保持隱藏，避免拖曳選字中途工具列閃現。

### 問題與解法
- 點擊粗體／斜體／行內程式碼／標題等隱藏語法區段時，CodeMirror 6 在 `mousedown` 立即變更選取，`liveInlinePlugin` 同步展開前導語法符號（如 `**`、`# `）導致文字右移；此時滑鼠只要在 `mouseup` 前微幅晃動 1px，`MouseSelection.move` 以位移後的座標重算游標位置，便會與原始 `start.pos` 產生非空選取並觸發浮動工具列 → 改為在指標按下期間凍結由選取觸發的裝飾切換，待 `mouseup`（CodeMirror `MouseSelection` 結束後）才展開語法並評估是否顯示浮動工具列。

### 待辦
- 無。

## 2026-12-11 - v1.5.0

### 目標
全面優化 Markdown 編輯器視覺質感與寫作體驗（排版、Live Preview 卡片元件、語法高亮、浮動選字工具列與精簡 WinUI 工具列）。

### 變更
- `Assets/Web/editor.css`、`Assets/Web/editor.html`、`web-editor/src/editor.js`：
  - 重整標題階層（H1/H2 底線與呼吸間距）、段落字距、細緻捲軸與亮／暗雙套自適應程式碼語法配色（`--syn-*`），編輯時淡化 Markdown 語法符號（`#`、`**`、`>`、`` ` ``）。
  - 升級 Live Preview 區塊渲染：程式碼區塊補上圓角邊框、語言角標與一鍵複製按鈕；新增 Callout 卡片（`> [!NOTE]` 等 12 種樣式）與 GFM 表格即時渲染 Widget（點擊即可編輯原始碼）；Frontmatter 改為圓角卡片外框。
  - 補齊 Live Preview 行內元素：`*斜體*`、`[文字](URL)` 外部連結點擊開啟、引用區塊隱藏前導 `>`、無序清單項目符號圓點視覺化（`•`／`◦`）。
  - 新增選取文字浮動格式化工具列（Bubble Menu），並將 `Ctrl+F` 搜尋列改為右上角浮動卡片、美化自動補全選單分類圖示。
  - 閱讀模式與匯出 HTML 同步支援 Callout 卡片、程式碼語言角標與圓角斑馬紋表格。
- `Views/Controls/MarkdownEditorView.xaml(.cs)`、`Styles/SharedStyles.xaml`：
  - 精簡頂部工具列並統一 Fluent 圖示，將次要插入項收斂至「插入」下拉選單，右側改為三段膠囊檢視模式切換器（即時／原始碼／閱讀）。
  - 處理 WebView2 `openExternalLink` 訊息，以系統預設瀏覽器安全開啟 `http`/`https` 連結。

### 問題與解法
- `build.mjs` 以相對路徑解析輸出目錄，直接從專案根目錄執行 `node web-editor/build.mjs` 會指向上層路徑 → 改以 `npm --prefix web-editor run build` 執行。

### 待辦
- 後續可視需求加入程式碼區塊行號開關或表格欄位視覺化增刪操作。

## 2026-12-10 - v1.4.0

### 目標
執行介面視覺回饋、閱讀排版、編輯器微交互與快速導覽優化。

### 變更
- `Helpers/UiFormatHelper.cs`、`Views/MainWindow.xaml(.cs)`：大綱面板依 `HeadingItem.Level` 套用階層縮排、字重與層級透明度；狀態列模式文字改為可點擊切換按鈕；新增側欄與專注模式快捷鍵（`Ctrl+\`、`Ctrl+Shift+\`、`Ctrl+Shift+Z`）。
- `App.xaml.cs`：補上 `UnhandledException` 紀錄，未處理例外寫入 `%AppData%/MDNotebook/logs`。
- `Styles/SharedStyles.xaml`、`Views/MainWindow.xaml.cs`：新增 `ActiveRibbonIconButtonStyle` 與 `ActiveToolbarIconButtonStyle`，左右側欄按鈕顯示作用中狀態。
- `Core/Models/AppSettings.cs`、`Views/Pages/SettingsPage.xaml(.cs)`、`Views/Controls/MarkdownEditorView.xaml(.cs)`：新增「可讀行寬限制（780px 置中）」開關，外露編輯器字型與行高設定，修正設定頁窄視窗固定寬度裁切；閱讀模式自動隱藏格式化工具列並移除重複溢出選單。
- `web-editor/src/editor.js`、`Assets/Web/editor.css`：支援可讀行寬樣式、未建立 `[[WikiLink]]` 虛線淡色區分、選取文字貼上 URL 自動包成 `[文字](URL)`、拖放本機圖片儲存至附件、`/` 斜線指令選單，以及閱讀模式程式碼區塊一鍵複製按鈕（匯出 HTML／列印時自動排除）。
- `ViewModels/PaletteItemViewModel.cs`、`Views/MainWindow.Dialogs.cs`：快速切換器（`Ctrl+O`）新增 `#` 跳轉目前筆記標題、`:行號` 跳轉行數；指令面板加入專注模式切換。

### 問題與解法
- `MainWindow.xaml` 的 `KeyboardAccelerator` 寫 `Key="220"` 在執行期觸發 `XamlParseException` (`0x802B000A`) 導致啟動閃退 → 改於 `MainWindow.xaml.cs` 以 `(VirtualKey)220` 程式動態註冊 `Ctrl+\` 與 `Ctrl+Shift+\`。
- 設定頁原本以 `Width="720"` 寫死造成窄視窗裁切 → 改為 `HorizontalAlignment="Stretch"` 搭配 `MaxWidth="760"`。
- 閱讀模式程式碼區塊複製按鈕若直接匯出 HTML 會殘留無效按鈕 → 於 `prepareExportHtml` 複製節點時移除 `.code-copy-btn`，並於 `@media print` 隱藏。

### 待辦
- 後續可再評估 WikiLink Hover 預覽卡片與全庫未完成待辦彙總面板。

## 2026-12-10 - v1.3.2

### 目標
降低長筆記打字延遲與閒置時的背景 IO：編輯器不再每次按鍵序列化全文、Live Preview 區塊掃描只隨文件變動重算，並讓自動儲存不再每 2 秒執行全文未連結提及掃描與局部圖譜重建。

### 變更
- `web-editor/src/editor.js`：`emitPlugin` 將 `doc.toString()` 移到 200ms debounce callback 內，只有真正送出時才序列化全文。
- `web-editor/src/editor.js`：新增 `scanBlockRanges(doc)` 只掃描 frontmatter／圍籬／區塊公式，結果與游標選取無關；`liveBlockField` 在僅選取變動時沿用快取區塊位置，只有 `docChanged` 才重掃，並改用 `doc.iterLines()` 降低逐行取得成本。
- `ViewModels/MainViewModel.cs`：`RefreshActiveNoteInspectorsAsync` 改為可參數化（`includeUnlinkedMentions`、`includeLocalGraph`）；`SaveTabAsync` 只做大綱／已連結反向連結／出向連結的輕量更新，略過全文未連結提及與局部圖譜。
- `Views/MainWindow.xaml.cs`：切換到反向連結或局部圖譜面板時，才觸發對應的昂貴查詢，確保面板資料仍為最新。

### 問題與解法
- 游標移動會在 `StateField.update` 觸發整份文件重掃 → 將「掃描」與「依選取決定隱藏」拆開，選取變動只重建裝飾、不重掃全文。
- 編輯器每次輸入都做 `doc.toString()` 造成大字串配置 → 延後到 debounce 到期才序列化。

### 待辦
- 未連結提及在面板持續開啟、僅編輯同一篇時不會即時更新，需切換面板或筆記才會重算；後續可加入面板可見時的長 debounce 更新。

## 2026-12-10 - v1.3.1

### 目標
修正版面操作體驗：側欄拖曳把手游標、工具列插入後焦點遺失，以及窄視窗工具列被裁切。

### 變更
- `Views/Controls/ResizeCursorBorder.cs`：新增繼承 `Border` 的控制項，以 `ProtectedCursor` 設定水平調整游標。
- `Views/MainWindow.xaml`：左右側欄拖曳把手改用 `ResizeCursorBorder`。
- `Views/Controls/WrapPanel.cs`：新增可換行的自製版面，支援水平／垂直間距。
- `Views/Controls/MarkdownEditorView.xaml`：格式化工具列由水平 `ScrollViewer` 改為 `WrapPanel`，寬度不足時自動換到下一行。
- `Views/Controls/MarkdownEditorView.xaml.cs`：新增 `FocusEditor()`，於 `formatAction`／`insertText` 後把原生焦點還給 WebView2。

### 問題與解法
- 工具列按鈕取得原生鍵盤焦點，導致 Ctrl+Z 需先點內容才生效 → 送出訊息後以 `DispatcherQueue` 延後呼叫 `EditorWebView.Focus(FocusState.Programmatic)`。
- WinUI 3 `ProtectedCursor` 為 `protected`，無法直接設定於一般 `Border` → 以衍生類別在建構子設定。

### 待辦
- 尚未實測高 DPI 與多螢幕下的工具列換行外觀。

## 2026-12-10 - v1.3.0

### 目標
提升高頻操作效率與資料安全：可調整版面、可導覽的編輯流程、搜尋可讀性、工作階段還原，以及外部變更衝突保護。

### 變更
- `MainWindow`：左右側欄寬度拖曳與記憶；上一頁／下一頁按鈕與 `Alt+←/→`；新增 `Ctrl+W`、`Ctrl+Tab`、`Ctrl+Shift+T`、`Ctrl+E`、`F2`；快速切換器／指令面板改為非模態浮層。
- `MainViewModel`：導覽歷史、最近開啟筆記、關閉頁籤重開、工作階段保存／還原、外部變更偵測（以寫入時間比對）、多選批次移動／刪除、游標狀態列。
- `FileTreeNodeViewModel`：檔名篩選可見性與節點定位。
- 搜尋：命中行高亮、結果摘要、資料夾篩選（沿用索引服務既有 `folderFilter`）。
- 圖譜：資料夾／標籤篩選與節點搜尋；`graph.js` 新增 `focusNode`。
- 編輯器：`editor.js` 回傳 `cursorStats`；工具列新增溢出選單。
- 設定頁：5 款主題改為色卡預覽。
- 在地化：主要介面與指令文案集中至 `Resources.resw`；新增 `FuzzyMatcher` 與搜尋片段測試。

### 問題與解法
- 外部變更若只比對內容，會在手動重新整理且分頁未儲存時誤判衝突 → 改為比對 `LastWriteTimeUtc` 與上次同步時間，並在本機儲存／重新載入後更新時間戳。
- WinUI `TreeView` 多重選取模式下程式選取節點可能拋出例外 → 以 try/catch 保護，仍保留展開定位。

### 待辦
- 少數編輯器工具列 tooltip 與舊有對話框文案仍可再逐步遷移至 `.resw`。
- 尚未在多螢幕環境實測側欄寬度還原。

## 2026-12-10 - v1.2.2

### 目標
降低大知識庫的索引與圖譜成本，強化資料完整性與可觀測性。

### 變更
- `VaultIndexService`：變更偵測只投影時間戳欄位；`NotesFts` 改為 external-content + trigger 同步；加入 schema 版本自動重建；欄位改用 `NOCASE` collation；局部圖譜改直接 BFS；新增 `GetNoteSummaryAsync`、`GetNotesReferencingNameAsync`；取消時不再吞例外。
- `VaultIndexDbContext`：`RelativePath`／`NoteName`／`Links`／`Tags` 欄位設定 `NOCASE`。
- `MainViewModel`：索引刷新改合併 pending 事件不丟失；存檔只更新該篇摘要與檢視器、全域圖譜延後重建；自動補全以簽章比對避免重送；開啟新知識庫時取消舊索引。
- `VaultService`：重新命名僅改寫索引標示的引用檔；孤兒附件改為單次解碼語料比對。
- `Assets/Web/graph.js`：節點上限 700 並以空間雜湊降低排斥力計算複雜度。
- `web-editor/src/editor.js`：內容變更去重、提高 debounce，減少跨 WebView2 全文傳輸。
- `MainWindow`：圖譜資料未變更時不重送 WebView。
- 新增 `FileLoggerProvider`，Release 版寫入 `%AppData%/MDNotebook/logs`。
- 新增 4 個 Core 回歸測試（增量索引、刪除同步、引用查詢改名、局部圖譜）。

### 問題與解法
- external-content FTS 需 trigger 同步且 rowid 對齊 `Notes.Id`；以 `INSERT INTO NotesFts(NotesFts) VALUES('rebuild')` 處理首次回填。
- 舊索引 schema 不相容 → 以 `PRAGMA user_version` 偵測後直接重建（索引可由檔案還原）。

### 待辦
- 搜尋候選量極大時的 IN 參數上限仍可再以 SQL join 優化。
- WebView2 橋接尚未全面改為 source-generated DTO。

---

## 2026-12-10 - v1.2.1（文件與發佈）

### 目標
補齊專案文件、建立 MIT 授權，將專案提交至 GitHub 私人儲存庫，並發佈 x64 非 Self-Contained ZIP 版本。

### 變更
- 新增 `LICENSE`（MIT License）。
- 更新 `README.md`：功能總覽、系統需求、下載與建置方式、文件導覽。
- 新增 `docs/USAGE.md`、`docs/ARCHITECTURE.md`、`docs/DESIGN.md`、`docs/DEVELOPMENT.md`、`docs/README.md`。
- 新增 `CONTRIBUTING.md`、`SECURITY.md`。
- 建立 Git 儲存庫並以 `mark216tw <mark216tw@gmail.com>` 提交。
- 發佈 `MDNotebook-v1.2.1-win-x64.zip`（.NET 非 Self-Contained、Windows App SDK 自包含、未封裝）。
- GitHub：`https://github.com/mark216tw/MDNotebook`（Private），Release `v1.2.1` 已上傳 ZIP。

### 問題與解法
- 發佈需區分 .NET 與 Windows App SDK 的自包含設定；採 `--self-contained false` 搭配 `WindowsAppSDKSelfContained=true`，目標機器僅需安裝 .NET 10 Desktop Runtime。

### 待辦
- 持續補充使用者操作範例與截圖。

---

## 2026-12-10 - v1.2.1

### 目標
執行全系統效能、正確性、安全性與架構優化（涵蓋 WebView2、SQLite 索引、自動儲存、前端程式碼分割與專案規範清理）。

### 變更
- **WebView2 與前端效能／安全**（`src/MDNotebook/Assets/Web/graph.js`、`web-editor/src/editor.js`、`web-editor/build.mjs`、`src/MDNotebook/Assets/Web/editor.html`）：
  - `graph.js` 加入模擬降溫停止條件與 `visibilitychange` 暫停，閒置或隱藏時停止 `requestAnimationFrame` 空轉。
  - `build.mjs` 改用 ESM + `splitting: true` 並將 Mermaid 改為動態按需載入，初始 `editor.bundle.js` 由 5.1 MB 降至 121 KB。
  - `editor.js` 實作依頁籤隔離的 `EditorState` 與捲動位置快取（修正跨頁籤 `Ctrl+Z` 問題）、將行內即時預覽裝飾拆為僅掃描 `view.visibleRanges` 的 `ViewPlugin`、為 `mermaidSvgCache` 加上 LRU 上限（100 筆）、改用 Mermaid `securityLevel: 'strict'` 與閱讀模式 DOM HTML Sanitizer，並於獨立 HTML 匯出內嵌 `katex.min.css` 與本地圖片 Data URI。
- **核心儲存與 SQLite 索引**（`src/MDNotebook.Core/Services/VaultService.cs`、`VaultIndexService.cs`、`MDNotebook.Core.csproj`、`Directory.Packages.props`）：
  - 啟用 SQLite WAL 模式與 FTS5 `trigram` 虛擬表加速中英文全文搜尋與未連結提及查詢；`GetBacklinksAsync` 改為 SQL 條件篩選、`GetGlobalGraphAsync` 投影省略內文欄位、`ReplaceInVaultAsync` 改為單次批次更新索引、`EnsureCreatedAsync` 僅於開庫時執行一次。
  - `VaultService` 修復 `GetFullPath` 兄弟目錄前綴路徑越界檢查漏洞，並加入內部寫入抑制視窗與執行緒安全防抖鎖，避免每次存檔觸發重複全庫重整。
  - 移除未使用的 `Markdig` 套件宣告與引用。
- **ViewModel 與 WinUI 3 介面**（`FileTreeNodeViewModel.cs`、`MainViewModel.cs`、`MarkdownEditorView.xaml.cs`、`GraphViewControl.xaml.cs`、`MainWindow.xaml/.cs`、`MainWindow.Dialogs.cs`、`MainWindow.Export.cs`）：
  - `SecondaryEditorView`、`GlobalGraphView`、`LocalGraphView` 改為首次顯示時延遲初始化 WebView2。
  - `MainViewModel` 改為依頁籤獨立的自動儲存與背景防抖解析排程，並在重新整理檔案樹時保留資料夾展開狀態；`MarkdownEditorView` 補上初始自動補全快取重播、改由 DI 取得 `MarkdownParserService` 與 `ILogger` 記錄例外。
  - `MainWindow` 拆分對話框與匯出邏輯至 `MainWindow.Dialogs.cs` 與 `MainWindow.Export.cs`，並修正 `RebuildTabViewItems` 重複訂閱 `PropertyChanged` 造成的記憶體洩漏。
- **測試與版本**（`tests/MDNotebook.Tests/VaultServiceAndIndexTests.cs`、`Directory.Build.props`、`CHANGELOG.md`、`RELEASE_NOTES.md`）：新增路徑越界防禦與 FTS5 中英文搜尋測試，版本遞增至 `1.2.1`。

### 問題與解法
- SQLite FTS5 預設 `unicode61` 分詞器無法直接命中繁體中文任意子字串 → 改採 `tokenize='trigram'` 處理 3 字元以上查詢，並於 1–2 字元時自動回退至跳脫後的 SQLite `LIKE` 查詢，同時兼顧效能與中文子字串正確性。

### 待辦／已知限制
- 僅支援 Windows 11 x64（未支援 ARM64）。

---

## 2026-12-10 - v1.2.0

### 目標
執行下一階段功能擴充（編輯與工作區體驗強化 + 知識管理進階功能）：
1. 支援左右分割畫面（Split View）同時檢視與編輯兩篇筆記。
2. 支援檔案樹拖曳移動檔案／資料夾（含右鍵「移動至資料夾…」）、頁籤釘選、拖曳排序與中鍵關閉。
3. 新增匯出功能（匯出 PDF、匯出獨立 HTML、列印筆記）。
4. 新增編輯器頂部可折疊 YAML Frontmatter 視覺化屬性編輯器。
5. 新增書籤／我的最愛面板與快速切換書籤功能。
6. 新增全域搜尋與跨筆記批次取代（含二次確認與開著的頁籤同步更新）。
7. 新增孤立附件掃描與清理工具。

### 變更
- `src/MDNotebook.Core/`：
  - 新增 `FrontmatterProperty`、`OrphanAttachmentItem`、`BatchReplaceResult`、`BookmarkItem` 模型。
  - `AppSettings` 與 `SettingsService`：新增依知識庫儲存的書籤清單（`BookmarksByVault`）及新增／切換／路徑連動更新方法。
  - `MarkdownParserService`：新增 `ExtractFrontmatterProperties` 與 `UpdateFrontmatter`，支援視覺化屬性編輯並保留 Markdown 內文。
  - `VaultService`：新增 `MoveItem`（含防止移入自身子資料夾驗證）、`GetAllFolderRelativePaths`、`FindOrphanAttachmentsAsync` 與 `DeleteAttachments`。
  - `VaultIndexService`：新增 `CountOccurrencesAsync` 與 `ReplaceInVaultAsync`（支援大小寫、Regex 與標籤篩選）。
- `web-editor/src/editor.js`、`src/MDNotebook/Assets/Web/editor.css`、`editor.bundle.js`：
  - 新增 `prepareExportHtml`（輸出含主題 CSS 與渲染後 KaTeX／Mermaid 的獨立 HTML）與 `preparePrint` 協定，並補上 `@media print` 列印樣式。
- `src/MDNotebook/`：
  - `Views/Controls/MarkdownEditorView.xaml/.cs`：新增可折疊 YAML Frontmatter 視覺化屬性編輯區、書籤星號按鈕、匯出 PDF／HTML 與列印選單。
  - `ViewModels/WorkspaceTabViewModel.cs`、`LeftPanelKind.cs`、`MainViewModel.cs`：新增頁籤釘選、左右分割畫面（`SecondaryTab`）、書籤清單、檔案移動、全域批次取代與孤立附件清理邏輯。
  - `Views/MainWindow.xaml/.cs`、`Strings/zh-Hant/Resources.resw`：整合左右分割編輯器、頁籤拖曳排序／右鍵選單／中鍵關閉、檔案樹拖曳移動、書籤側邊欄、全域批次取代介面、孤立附件清理對話框與指令面板新指令。
- `tests/MDNotebook.Tests/`：新增 5 項單元測試（Frontmatter 雙向序列化、檔案移動與防呆、全域批次取代、孤立附件偵測與刪除、書籤路徑同步）。
- `Directory.Build.props`、`CHANGELOG.md`、`RELEASE_NOTES.md`、`README.md`：版本遞增至 `1.2.0`。

### 問題與解法
- 匯出 PDF／列印時若使用者處於即時預覽或原始碼模式，直接列印會輸出 CodeMirror 原始碼 → 於 `editor.js` 實作 `preparePrint` 先以閱讀模式引擎渲染（含 KaTeX 與 Mermaid SVG），並於 `editor.css` 加入 `@media print` 隱藏 `#editor-host` 改顯示 `#reading-view`。

### 待辦／已知限制
- 僅支援 Windows 11 x64（未支援 ARM64）。
- 尚未進行 Release 單檔發佈或 MSIX 封裝（待明確要求時執行）。

---

## 2026-12-10 - v1.1.2

### 目標
1. 修復啟動應用程式時視窗先出現在預設位置／大小、之後才跳動到記憶位置與大小的問題。
2. 修復即時預覽模式點擊 Mermaid 圖表與數學公式（行內／區塊）無反應的問題。
3. 修復滑鼠停留在視窗空白處時出現 `Ctrl+O` 工具提示訊息的問題。

### 變更
- `src/MDNotebook/App.xaml.cs`、`src/MDNotebook/Views/MainWindow.xaml.cs`、`src/MDNotebook/Services/WindowStateService.cs`、`src/MDNotebook.Core/Services/SettingsService.cs`、`src/MDNotebook/ViewModels/MainViewModel.cs`：
  - 於 `App.OnLaunched` 建立並呼叫 `MainWindow.Activate()` 之前先非同步載入設定檔（`SettingsService.LoadAsync()`），並於 `MainWindow` 建構函式即完成 `WindowStateService.RestoreWindowState` 與 `ThemeService.AttachRoot`，避免視窗顯示後才位移／縮放；同時於跨 DPI 螢幕還原時檢查並補套一次 `MoveAndResize`。
- `web-editor/src/editor.js`、`src/MDNotebook/Assets/Web/editor.css`、`src/MDNotebook/Assets/Web/editor.bundle.js`：
  - 為 `MermaidWidget`、`MathWidget`（行內與區塊公式）與 `ImageWidget` 補上 `mousedown` 事件處理，點擊時透過 `view.posAtDOM` 將游標定位至對應 Markdown 原始碼區段並展開編輯，並補上滑鼠游標與 hover 提示樣式。
- `src/MDNotebook/Views/MainWindow.xaml`：於 `RootGrid` 設定 `KeyboardAcceleratorPlacementMode="Hidden"`，避免 WinUI 3 將全域快捷鍵第一個項目（`Ctrl+O`）自動顯示為整個視窗的 ToolTip。
- `Directory.Build.props`、`CHANGELOG.md`、`RELEASE_NOTES.md`：版本遞增至 `1.1.2`。

### 問題與解法
- 視窗狀態還原原本放在 `RootGrid.Loaded` 並等待 `MainViewModel.InitializeAsync()` 完成後才執行，導致視窗先以預設位置顯示再跳至記憶位置 → 改於 `OnLaunched` 先載入設定、於 `MainWindow` 建構函式（`Activate()` 前）一次完成視窗位置／大小與主題套用。
- CodeMirror 6 的 `WidgetType.ignoreEvent()` 預設回傳 `true`，導致未自訂事件處理的 `MermaidWidget` 與 `MathWidget` 點擊時被編輯器忽略 → 加入 `mousedown` 處理呼叫 `view.posAtDOM` 並派送選取範圍至區塊內部，即時展開原始碼。
- WinUI 3 的 `UIElement.KeyboardAccelerators` 在 `KeyboardAcceleratorPlacementMode` 預設為 `Auto` 時會自動替該元素產生顯示第一個快捷鍵（`Ctrl+O`）的 ToolTip → 於 `RootGrid` 加上 `KeyboardAcceleratorPlacementMode="Hidden"`。

### 待辦／已知限制
- 僅支援 Windows 11 x64（未支援 ARM64）。

---

## 2026-12-10 - v1.1.1

### 目標
1. 將編輯器工具列右側「即時預覽／閱讀模式／原始碼」三個按鈕整合為單一圖示按鈕，點擊循環切換三種模式。
2. 修復閱讀模式中部分超連結顯示為原始 HTML `<a>` 標籤的問題。
3. 修復在即時預覽模式點擊「歡迎使用 MD筆記.md」的「快速上手清單」時游標位置向下偏移一行的問題。

### 變更
- `src/MDNotebook/Views/Controls/MarkdownEditorView.xaml` / `.xaml.cs`：改用單一 `ViewModeCycleButton` 圖示按鈕（即時預覽 `\uE70F` → 閱讀模式 `\uE736` → 原始碼 `\uE943` 循環切換），並同步更新提示文字與無障礙名稱。
- `web-editor/src/editor.js`、`src/MDNotebook/Assets/Web/editor.css`、`src/MDNotebook/Assets/Web/editor.bundle.js`：
  - 閱讀模式先遮罩圍欄程式碼區塊與行內程式碼再處理雙向連結／數學公式／螢光標記，且雙向連結改採安全佔位符於 `marked.parse` 後替換，避免被轉義成原始 HTML 標籤；即時預覽亦略過行內程式碼中的雙向連結與語法裝飾。
  - `MermaidWidget` 新增 SVG 快取並於非同步渲染完成後呼叫 `view.requestMeasure()`、`ImageWidget` 於載入完成後呼叫 `view.requestMeasure()`、字型載入與模式切換後重測高度，並移除 CodeMirror 區塊 Widget 外層垂直 `margin`（改用容器 `padding`），修正高度映射偏移導致的點擊錯位。
- `Directory.Build.props`、`CHANGELOG.md`、`RELEASE_NOTES.md`：版本遞增至 `1.1.1`。

### 問題與解法
- 閱讀模式在呼叫 `marked.parse` 前直接以 `<a class="md-wikilink"...>` 替換 `[[...]]`，導致行內程式碼 `` `[[筆記名稱]]` `` 內被換成 HTML 標籤再被 `marked` 轉義顯示 → 先保護程式碼區塊與行內程式碼，並將雙向連結改為佔位符於 `marked.parse` 後替換。
- `MermaidWidget` 非同步注入 SVG 後未呼叫 `view.requestMeasure()`，加上 `.md-math-block`／`.md-mermaid-block` 具有垂直 `margin`，導致 CodeMirror 6 高度映射比實際畫面偏短，點擊 Mermaid 下方的「快速上手清單」時游標落到下一行 → 補上 `requestMeasure()`、SVG 快取並改以零 `margin` 外層容器包覆。

### 待辦／已知限制
- 僅支援 Windows 11 x64（未支援 ARM64）。

---

## 2026-12-10 - v1.1.0

### 目標
1. 修復視窗右上角系統標題列按鈕（最小化／最大化／關閉）在淺色標題列呈現白色看不清楚的問題。
2. 擴充 Markdown 編輯器工具列，新增多項常用格式化與插入功能。

### 變更
- `src/MDNotebook/Services/ThemeService.cs`、`src/MDNotebook/Views/MainWindow.xaml.cs`：於 `ThemeService` 加入 `ApplyTitleBarColors(AppWindow)`，啟動與切換顯示模式／主題配色時同步設定 `AppWindow.TitleBar` 按鈕前景、懸停、按下與非作用中色彩。
- `web-editor/src/editor.js`、`src/MDNotebook/Assets/Web/editor.css`、`src/MDNotebook/Assets/Web/editor.bundle.js`：實作智慧型切換格式與多行清單指令，新增復原／重做、H1–H6 標題、刪除線、螢光標記（`==文字==`，含即時預覽與閱讀模式樣式）、項目符號清單、編號清單、引用區塊、超連結、圖片語法、程式碼區塊、表格、分隔線、行內／區塊 KaTeX 公式、Mermaid 流程圖、Callout 提示區塊與筆記內尋找／取代面板樣式。
- `src/MDNotebook/Views/Controls/MarkdownEditorView.xaml` / `.xaml.cs`、`src/MDNotebook/Styles/SharedStyles.xaml`：重整編輯工具列為分組式可水平捲動工具列，並於閱讀模式點擊編輯按鈕時自動切回即時預覽。
- `Directory.Build.props`、`CHANGELOG.md`、`RELEASE_NOTES.md`：版本遞增至 `1.1.0`。

### 問題與解法
- `ExtendsContentIntoTitleBar = true` 啟用後，WinUI 3 的 `AppWindow.TitleBar` 系統控制按鈕不會自動跟隨 `RootGrid.RequestedTheme` 變更，導致深色系統下切換至淺色主題時右上角圖示仍為白色 → 透過 `AppWindowTitleBar` API 依目前 `ThemeColorTokens` 明確套用前景與懸停背景色。

### 待辦／已知限制
- 僅支援 Windows 11 x64（未支援 ARM64）。

---

## 2026-12-10 - v1.0.0

### 目標
完成 Windows 11 類 Obsidian 的本地優先 Markdown 筆記軟體「MD筆記（MDNotebook）」完整首版實作與驗證。

### 變更
- 專案設定：`MDNotebook.sln`、`Directory.Build.props`、`Directory.Packages.props`、`AGENTS.md`（專案專屬補充）、`.gitignore`。
- 核心函式庫 `src/MDNotebook.Core/`：資料模型、`MarkdownParserService`、`VaultService`、`VaultIndexDbContext`、`VaultIndexService`、`DailyNoteService`、`TemplateService`、`SettingsService`、`WindowBoundsHelper`、`ThemePaletteRegistry`。
- WinUI 3 應用程式 `src/MDNotebook/`：`App.xaml/.cs`、`MainWindow.xaml/.cs`、`MainViewModel`、`MarkdownEditorView`、`GraphViewControl`、`SettingsPage`、`ThemeService`、`WindowStateService`、`SingleInstanceService`、App 圖示（`Assets/AppIcon.ico`）、繁體中文 `Resources.resw`、5 款主題資源字典（`Styles/Themes/`）。
- 離線前端編輯器與圖譜：`web-editor/`（CodeMirror 6 Live Preview + KaTeX + Mermaid 打包至 `Assets/Web/`）與 Canvas 力導向關聯圖譜（`graph.html/.css/.js`）。
- 單元測試與文件：`tests/MDNotebook.Tests/`（7 項 xUnit 測試）、`README.md`、`CHANGELOG.md`、`RELEASE_NOTES.md`。

### 問題與解法
- `Microsoft.EntityFrameworkCore.Sqlite` 10.0.0 傳遞相依 `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 觸發 `NU1903`（在 `TreatWarningsAsErrors=true` 下視為錯誤）→ 升級 EF Core 至 10.0.5 並於 `Directory.Packages.props` 啟用 `CentralPackageTransitivePinningEnabled` 釘選 `SQLitePCLRaw.lib.e_sqlite3` 3.50.3。
- `TargetPlatformMinVersion` 設 `10.0.22000.0` 搭配 `net10.0-windows10.0.19041.0` 觸發 `NETSDK1135` → 於 `Directory.Build.props` 明確設定 `SupportedOSPlatformVersion=10.0.19041.0` 以維持 AGENTS.md 指定 TFM 與最低平台宣告。

### 待辦／已知限制
- 僅支援 Windows 11 x64（未支援 ARM64）。
- 尚未進行 MSIX 封裝（目前採未封裝模式，待使用者要求發佈時再進行）。

---

## 2026-11-23 - v1.0.0

### 目標
調整共用開發規範：UI 改為 WinUI 3／WPF 二選一、App 圖示與視窗狀態列為必做、平台提高為 Windows 11 以上。

### 變更
- `AGENTS.md`：技術基線 UI 改為 WinUI 3（建議）／WPF 二選一，平台改 Windows 11（build 22000）以上。
- `AGENTS.md`：專案結構、程式碼規範、共用界面補上 WPF 對照（.resx、DynamicResource、NavigationView 替代、WindowChrome 等）。
- `AGENTS.md`：第 5 章拆為「必要／選用」，App 圖示與視窗狀態改為必做並補兩框架作法。
- `AGENTS.md`：`TargetPlatformMinVersion` 改 `10.0.22000.0`，TFM 維持 `net10.0-windows10.0.19041.0`；發佈指令分 WinUI 3／WPF。
- `AGENTS.md`：專案專屬補充新增 UI 框架與最低平台欄位。

### 問題與解法
- 無。

### 待辦／已知限制
- 尚未建立實際專案驗證兩框架範本。
