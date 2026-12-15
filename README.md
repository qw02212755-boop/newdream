# WloEngine

以 C# 與 .NET 10 LTS 建立的 2D 回合制 MMORPG 框架。採用模組化單體架構，目前可啟動 Blazor 管理後台（需 Admin 登入），並已建立背包／任務／回合戰鬥、帳號驗證、EF Core 持久化、權威遊戲伺服器與 Godot PC 客戶端骨架；尚無完整可遊玩的內容。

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

遊戲伺服器骨架可另行啟動：

```bash
dotnet run --project src/WloEngine.Server --urls http://127.0.0.1:5081
```

首頁應顯示「WloEngine 管理後台」。以 Ctrl+C 停止。後台尚未加入驗證，僅供本機開發。

## 專案分工

| 專案 | 職責 |
| --- | --- |
| Core | 共用型別，包含資料定義識別碼 DefinitionId |
| Domain | 預留遊戲規則與各模組的領域模型 |
| Application | 資料匯入、驗證、查詢與儲存介面 |
| Infrastructure | EF Core 資料存取與 SQLite |
| Admin | Blazor 伺服器端靜態轉譯及相依性註冊 |
| Protocol | Godot 客戶端與權威伺服器之間的自訂協定 DTO 與版本 |
| Server | ASP.NET Core SignalR 權威遊戲伺服器骨架 |
| Tests | xUnit 單元測試與 SQLite 記憶體整合測試 |

Godot PC 客戶端位於 `client/WloEngine.Client.Godot/`，不加入解決方案，避免一般伺服器建置需要 Godot 匯出模板。架構決策見 [客戶端與伺服器架構](docs/modules/CLIENT_SERVER.md)。

## 本機測試服

一鍵啟動遊戲伺服器與管理後台：Windows 執行 `.\scripts\start-local.ps1`，Linux / macOS 執行 `bash scripts/start-local.sh`。詳見[本機測試服一鍵啟動](docs/LOCAL_SERVER.md)。

## 元素資料與匯入

啟動時自動套用 EF Core 移轉。預設資料庫為後台工作目錄下的 `wlo.db`，可用 `ConnectionStrings__Game` 指定固定絕對路徑。首次沒有元素時載入 [四種初始元素](src/WloEngine.Admin/elements.json)。後續啟動不覆寫既有元素。

在首頁新增元素後可直接搜尋、編輯及切換啟用狀態，無須重新編譯。編輯時 ID 固定，版本自動加一。停用會保留資料與引用。

1. 點選「匯出全部 JSON」，備份所有元素（含停用項目）。
2. 編輯 UTF-8 JSON 陣列。每筆必填 kind（後台限定 element）、全域唯一 id、code、name、description、正整數 version 和布林值 enabled。ID 區分大小寫。
3. 選填 references 為 ID 陣列，可引用同批或既有定義。externalIds 為外部版本 version 和外部識別碼 id 的字串配對陣列，每組配對在同類型內唯一。sample-v1 僅為範例。
4. 選擇檔案後匯入。相同 ID 的整筆資料會被取代，包含版本（允許降版），省略的選填陣列會清空。未列出的 ID 保持原樣。格式、引用、對照或寫入失敗時整批回滾。

管理後台要求 Admin 角色登入並保留本機 loopback 限制；管理員帳號以 `Admin__Username` / `Admin__Password` 環境設定建立，詳見[持久化與帳號驗證](docs/modules/PERSISTENCE_AUTH.md)。資料集會完整載入記憶體進行驗證與查詢，擴展至大型資料集前應先量測並規劃索引。
