# 貢獻指南

感謝您對 MD筆記（MDNotebook）有興趣。本專案為 Windows 11 x64 的本地優先 Markdown 筆記軟體，採用 MIT License。

## 開始之前

1. 請先閱讀 [README.md](README.md) 與 [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)。
2. 確認環境具備 .NET 10 SDK、Windows 11 x64 與（選用）Node.js 20+。
3. 若變更前端編輯器，請先執行 `npm install --prefix web-editor`。

## 開發流程

```powershell
dotnet restore MDNotebook.sln
dotnet build MDNotebook.sln -c Debug
dotnet test MDNotebook.sln -c Debug
dotnet format --verify-no-changes
```

## 提交規範

- 一次提交聚焦單一主題，訊息簡潔描述動機與影響。
- 新增功能需包含測試與文件更新。
- 更新 `docs/DEV_LOG.md`，記錄目標、變更、問題與待辦。
- 版本異動時同步更新 `Directory.Build.props`、`CHANGELOG.md` 與 `RELEASE_NOTES.md`。
- 不要提交 `bin/`、`obj/`、`publish/`、`node_modules/` 或任何機密資訊。

## 程式碼風格

- 遵循現有檔案風格與命名慣例。
- 使用 nullable reference types，不關閉警告。
- 使用者可見文字以繁體中文為主，並放入資源檔。
- 不引入未在 `Directory.Packages.props` 宣告的套件。

## 回報問題

回報時請提供：

- 重現步驟
- 預期與實際結果
- Windows 版本與 .NET Runtime 版本
- 相關錯誤訊息或日誌（請去除敏感資訊）

## 授權

提交貢獻即表示您同意以本專案的 MIT License 授權您的貢獻。
