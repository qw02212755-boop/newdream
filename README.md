# WloEngine

以 C# 與 .NET 10 LTS 建立的 2D 回合制 MMORPG 框架。採用模組化單體架構，目前可啟動 Blazor 管理首頁，尚無可遊玩的內容。

## 開始開發

安裝 .NET 10 SDK，確認可存取 NuGet。在本次雲端工作區，SDK 位於 `/workspace/.dotnet`。若使用此安裝，請先在 Bash 執行以下設定，讓 .NET 使用可寫入的快取目錄。

```bash
export PATH="/workspace/.dotnet:$PATH"
dotnet() { HOME=/workspace/.wlo-home command dotnet "$@"; }
```

在儲存庫根目錄執行以下指令。

```bash
dotnet build
dotnet test
dotnet run --project src/WloEngine.Admin --urls http://127.0.0.1:5080
```

首頁應顯示「WloEngine 管理後台」。以 Ctrl+C 停止。後台尚未加入驗證，僅供本機開發。

## 專案分工

| 專案 | 職責 |
| --- | --- |
| Core | 共用型別，包含資料定義識別碼 DefinitionId |
| Domain | 預留遊戲規則與各模組的領域模型 |
| Application | 預留使用案例與外部服務介面 |
| Infrastructure | EF Core 資料存取與 SQLite |
| Admin | Blazor 伺服器端靜態轉譯及相依性註冊 |
| Tests | xUnit 單元測試與 SQLite 記憶體整合測試 |

資料驅動設計將以識別碼連結各項定義，載入時驗證資料，再交給領域規則使用。詳見 [開發路線圖](ROADMAP.md)。

後台預設使用相對路徑 `wlo.db`，可透過環境變數 `ConnectionStrings__Game` 覆寫。尚未建立資料表或移轉，啟動首頁無須資料庫檔案。
