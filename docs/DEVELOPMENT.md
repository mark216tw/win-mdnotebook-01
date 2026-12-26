# MD筆記 開發指南

本文件說明 MD筆記（MDNotebook）的開發環境、建置、測試、發佈與版本規範。

- 對應版本：1.2.1
- 最後更新：2026-12-10

---

## 1. 開發環境需求

| 工具 | 版本／說明 |
| --- | --- |
| Windows | Windows 11（build 22000 以上）x64 |
| .NET SDK | 10.0.x |
| Visual Studio | 2022 17.12 以上（建議，需 Windows App SDK 工作負載）或使用 CLI |
| Node.js | 20 以上（`dotnet build` 會用它產生前端編輯器） |
| Git | 任意近期版本 |

> 專案採 Central Package Management，請勿在 `.csproj` 中直接指定套件版本。

---

## 2. 取得原始碼

```powershell
git clone <repository-url>
cd win-mdnotebook-01
```

---

## 3. 還原與建置

```powershell
# 還原套件
dotnet restore MDNotebook.sln

# 建置 Debug（開發與測試一律使用 Debug）
dotnet build MDNotebook.sln -c Debug
```

建置輸出：

- 主程式：`src/MDNotebook/bin/x64/Debug/net10.0-windows10.0.19041.0/win-x64/`
- 核心函式庫：`src/MDNotebook.Core/bin/Debug/net10.0-windows10.0.19041.0/`
- 測試：`tests/MDNotebook.Tests/bin/Debug/net10.0-windows10.0.19041.0/`

---

## 4. 執行與測試

```powershell
# 啟動應用程式
dotnet run --project src/MDNotebook/MDNotebook.csproj -c Debug

# 執行單元測試
dotnet test MDNotebook.sln -c Debug

# 驗證程式碼格式（需與格式化結果一致）
dotnet format --verify-no-changes
```

測試涵蓋核心解析、索引、搜尋、每日筆記、範本與視窗邊界。新增功能時應同步補充測試。

---

## 5. 前端編輯器開發

編輯器原始碼位於 `web-editor/`，使用 esbuild 打包。`dotnet build` 會在原始碼有變動時自動重建（首次建置會先執行 `npm ci`）。打包產物不納入版控。也可以手動建置：

```powershell
npm install --prefix web-editor
npm run build --prefix web-editor
```

建置結果會輸出到 `src/MDNotebook/Assets/Web/`，由 C# 專案以內容檔複製到輸出目錄。

注意：

- `editor.bundle.js` 為產物，請勿手動編輯。
- 修改後請重新執行 `dotnet build`，確保資源已複製。
- 前端不應載入外部 CDN，所有資源需內嵌或隨應用程式發佈。

---

## 6. 專案結構

```text
src/MDNotebook/
  Views/                 # 視窗、頁面、自訂控制項
    MainWindow.xaml      # 主視窗版面
    MainWindow.*.cs      # 依職責拆分：分頁列、面板、關閉流程、對話框等
    MainWindow.Export.cs # 匯出與列印
    Controls/            # MarkdownEditorView、GraphViewControl
    Pages/               # SettingsPage
  ViewModels/            # MainViewModel、WorkspaceTabViewModel、FileTreeNodeViewModel
  Services/              # ThemeService、WindowStateService、SingleInstanceService
  Helpers/               # ResourceHelper
  Assets/Web/            # 編輯器與圖譜前端資源（含 bundle）
  Styles/                # 共用樣式與主題資源字典
  Strings/zh-Hant/       # 資源字串（.resw）

src/MDNotebook.Cli/      # 命令列工具 mdnb（字串在 Strings/Resources.resx）

src/MDNotebook.Core/
  Models/                # DTO 與設定模型
  Services/              # 核心服務
  Data/                  # EF Core 實體與 DbContext

tests/MDNotebook.Tests/  # xUnit 測試
web-editor/              # 前端原始碼與打包設定
docs/                    # 文件
```

---

## 7. 程式碼規範

- C# 使用 file-scoped namespace、nullable reference types。
- 4 空格縮排；型別與方法 PascalCase、區域變數 camelCase、私有欄位 `_camelCase`。
- 非同步方法以 `Async` 結尾；函式庫層使用 `ConfigureAwait(false)`，UI 層不使用。
- 不在 UI 執行緒執行大量 I/O。
- 依賴注入於 `App.xaml.cs` 註冊，不要在 View 直接 `new` 服務。
- 使用者可見文字放 `Strings/zh-Hant/Resources.resw`，預設繁體中文。
- 不要關閉警告；`TreatWarningsAsErrors` 已啟用。
- 不要留下 `TODO`、除錯輸出或測試假資料。

---

## 8. 版本規範

版本集中於 `Directory.Build.props`：

```xml
<Version>1.2.1</Version>
<AssemblyVersion>1.2.0.0</AssemblyVersion>
<FileVersion>1.2.1.0</FileVersion>
```

- `Version` 採 `主.次.修`。
- 每次功能變更遞增修訂版；主／次版變更時同步調整 `AssemblyVersion`。
- 版本異動需更新：
  - `CHANGELOG.md`
  - `RELEASE_NOTES.md`
  - `docs/DEV_LOG.md`

---

## 9. 發佈（x64 非 Self-Contained ZIP）

本專案不提供安裝檔，發佈形式為 ZIP。以下指令產生 **.NET 非 Self-Contained**、**Windows App SDK 自包含**、**未封裝** 的 x64 版本：

```powershell
dotnet publish src/MDNotebook/MDNotebook.csproj `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -p:WindowsAppSDKSelfContained=true `
  -p:WindowsPackageType=None `
  -p:Platform=x64 `
  -o publish/MDNotebook

# 命令列工具放進同一資料夾
dotnet publish src/MDNotebook.Cli/MDNotebook.Cli.csproj `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -o publish/MDNotebook
```

打包：

```powershell
Compress-Archive -Path publish/MDNotebook/* -DestinationPath publish/MDNotebook-v1.2.1-win-x64.zip -Force
```

說明：

- `--self-contained false`：目標機器需安裝 **.NET 10 Desktop Runtime**。
- `-p:WindowsAppSDKSelfContained=true`：Windows App SDK 隨附於輸出，降低額外安裝需求。
- `-p:WindowsPackageType=None`：未封裝模式，直接執行 `MDNotebook.exe`。
- 不要提交 `publish/`、`bin/`、`obj/` 等產物。

### 發佈前檢查清單

1. `dotnet build MDNotebook.sln -c Debug` 成功且 0 警告。
2. `dotnet test MDNotebook.sln -c Debug` 全部通過。
3. `dotnet format --verify-no-changes` 無差異。
4. 版本號已更新。
5. ZIP 內容包含 `MDNotebook.exe`、`mdnb.exe`、`Assets/`、相依 DLL 與 `MDNotebook.Core.dll`。
6. 在乾淨的 Windows 11 x64 環境測試啟動。

---

## 10. 發佈到 GitHub Release

```powershell
gh release create v1.2.1 publish/MDNotebook-v1.2.1-win-x64.zip `
  --title "MD筆記 v1.2.1" `
  --notes-file RELEASE_NOTES.md
```

- Release 僅上傳 ZIP，不上傳安裝檔。
- 發佈前確認儲存庫為 Private（若需求為私人）。
- 確認授權為 MIT（`LICENSE` 已存在）。

---

## 11. 文件維護

| 文件 | 更新時機 |
| --- | --- |
| `README.md` | 功能、需求、建置方式變更 |
| `docs/USAGE.md` | 使用者操作或介面變更 |
| `docs/ARCHITECTURE.md` | 架構、服務、橋接協定變更 |
| `docs/DESIGN.md` | 模組、資料模型、流程變更 |
| `docs/DEVELOPMENT.md` | 建置、測試、發佈流程變更 |
| `docs/DEV_LOG.md` | 每次開發工作 |
| `CHANGELOG.md` | 每個版本 |
| `RELEASE_NOTES.md` | 每個使用者版本 |

---

## 12. 貢獻流程

1. 從最新主分支建立功能分支。
2. 完成變更並補充測試與文件。
3. 執行建置、測試與格式檢查。
4. 更新 `docs/DEV_LOG.md` 與版本相關文件。
5. 提交 Pull Request，說明動機、變更與驗證方式。

請勿提交機密資訊、建置產物或個人設定檔。
