# 歷史架構評估（Phase 1.8 起停止採用）

> 本文件僅保存舊版 Godot 與 SignalR 實驗決策。現行主線請見 [原版 PC Client](CLIENT_SERVER.md)。

## 背景

WloEngine 現有伺服器是 C# / .NET 10 模組化單體，含 Blazor 管理後台、EF Core 與 SQLite；客戶端方向已定為 Godot .NET PC 版，鍵盤滑鼠操作，預留多開、視窗化、解析度調整與低資源模式。

關鍵限制：Godot 高階多人 API 的協定是引擎實作細節，官方文件明言不是給非 Godot 伺服器使用的，且高階多人功能只保證相同 Godot 版本的客戶端與伺服器相容。因此「Godot 客戶端 + ASP.NET Core 伺服器」不能直接使用 Godot RPC / MultiplayerSynchronizer 與後端溝通，必須自訂協定，或改用 Godot headless 作為遊戲伺服器。

## 方案比對

| 方案 | 優點 | 缺點 | 判斷 |
| --- | --- | --- | --- |
| A. ASP.NET Core 權威伺服器 + SignalR/WebSocket 自訂協定 | 沿用現有 Domain、Application、EF Core、後台與測試；回合指令、背包、任務、聊天、通知都適合；SignalR 有群組、重連與 Redis backplane 擴展路徑 | 地圖高頻移動的封包效率與延遲不如 UDP；需自訂協定版本與訊息格式 | **第一版採用** |
| B. Godot headless 專用伺服器 + Godot 高階多人 | 場景複寫、RPC、MultiplayerSpawner/Synchronizer 現成；客戶端與伺服器同場景模型 | 遊戲規則、持久化、後台、交易會被迫搬進 Godot 或與 ASP.NET Core 雙寫；版本必須嚴格一致 | 不作主伺服器；未來可作地圖區域伺服器 |
| C. ASP.NET Core + LiteNetLib UDP | 可靠 UDP、純 C#、MIT 授權；適合移動同步與即時狀態 | 需自建工作階段、加密、重連、封包分片與防作弊；開發與測試成本高 | 量測後再加，專責高頻移動 |
| D. Orleans grain 化玩家／戰鬥／房間 | 虛擬 actor、單執行緒 grain、位置透明、適合大量獨立實體與線上遊戲擴展 | 引入叢集、序列化、持久化 provider 與運維複雜度；目前規模未明 | 保留邊界，達到擴展門檻再導入 |
| E. 混合：ASP.NET Core 管帳號與規則，Godot headless 管地圖 | 各取所長 | 兩套伺服器、兩套部署、狀態一致性最難 | 垂直切片後再評估 |

## 採用決策

第一版採 A，預留 C 與 D 的介面：

- `WloEngine.Server`（新專案或由 Admin 分離）：ASP.NET Core 主機，承載 API、SignalR Hub、驗證與遊戲工作階段。
- `WloEngine.Admin`：只做管理後台，補上 ASP.NET Core Identity 與角色權限後才可對外。
- `WloEngine.Client.Godot`：Godot .NET PC 客戶端，只負責呈現、輸入與播放伺服器事件，不判定傷害、掉落、物品增減或任務完成。
- 協定專案 `WloEngine.Protocol`：訊息 DTO、協定版本、錯誤碼；客戶端與伺服器共用，但不得引用 Domain 內部實體。

## 協定原則

1. 每個請求含 `protocolVersion`、`requestId`（冪等鍵）、`characterId` 與必要的 `expectedVersion`。
2. 伺服器回傳快照或差異事件，並附單調遞增的 `sequence`；客戶端發現跳號時要求重新同步。
3. 客戶端送出的是意圖（移動方向、戰鬥指令、領獎），不是結果（位置定版、傷害、獎勵）。
4. 所有權威操作在 Application 層驗證身分、距離、冷卻、背包、任務與版本；Domain 只做純規則。
5. 斷線重連以工作階段權杖恢復；未完成戰鬥與未領獎勵以伺服器快照為準。
6. 速率限制與訊息大小上限在 Hub 邊界執行；異常請求記錄但不回傳內部例外細節。

## 地圖移動同步

- 第一版：客戶端送移動意圖，伺服器以固定 tick 驗證速度與碰撞，廣播興趣範圍內玩家的位置快照；客戶端插值呈現。
- 量測指標：同地圖人數、每秒訊息數、平均與 p95 延遲、封包大小、伺服器 CPU。
- 若 WebSocket 在目標人數下延遲或成本不合適，再把移動通道抽到 LiteNetLib；戰鬥、背包、任務仍留在可靠通道。

## Orleans 導入門檻

符合任兩項再做技術驗證：

- 單機程序成為瓶頸，且瓶頸來自大量玩家／房間狀態而非資料庫。
- 需要多台伺服器共同承載同一世界。
- 戰鬥房間與地圖房間需要跨程序放置與故障恢復。
- 團隊能承擔叢集、持久化與監控運維。

屆時優先 grain 化 `PlayerSession`、`BattleSession`、`MapRoom`，Domain 規則不改，只換宿主與狀態載入方式。

## 版本鎖定

- Godot 4.8 .NET build 要求 .NET 10.0 或更新，與本專案對齊；建立客戶端時記錄確切 Godot 版本與匯出模板。
- 協定版本與遊戲資料版本分開；舊客戶端連線時由伺服器回傳明確的升級提示。
- CI 至少驗證伺服器建置與測試；客戶端匯出驗證在有 Godot 模板的環境另行執行。
