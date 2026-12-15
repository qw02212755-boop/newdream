# WloEngine Godot PC 客戶端

> 此處保留舊版自訂測試流程。Godot 開發已暫停，SignalR 測試結果不可用作原版 PC Client 相容證據。

Godot .NET 客戶端骨架，目標平台為 Windows PC，鍵盤與滑鼠操作。

## 版本鎖定

- Godot：4.8 .NET build（建立時記錄確切版本與匯出模板）
- .NET SDK：10.0
- 協定：`WloEngine.Protocol` 版本 1
- 伺服器：`src/WloEngine.Server`，SignalR Hub 路徑 `/hubs/game`

Godot 4.8 的 .NET build 要求 .NET 10 或更新，與伺服器專案對齊。客戶端專案不加入 `WloEngine.slnx`，避免一般伺服器建置需要 Godot 匯出模板；在 Godot 編輯器開啟 `project.godot` 後再建立 C# 解決方案與 Windows 匯出預設。

## 架構原則

- 客戶端只送意圖（移動、戰鬥指令、領獎），不判定傷害、掉落、物品增減或任務完成。
- 不使用 Godot 高階多人 RPC 連接 ASP.NET Core；改用 SignalR 自訂協定。
- 伺服器事件依序號播放；發現跳號時要求重新同步快照。
- 預留多開、視窗化、解析度調整與低資源模式；設定保存在使用者目錄，不寫入遊戲資料庫。

## 待辦

1. 登入與角色選擇畫面。
2. 測試地圖、鍵鼠移動與其他玩家插值呈現。
3. 背包、任務與戰鬥事件播放 UI。
4. 斷線重連、協定版本提示與錯誤訊息本地化。
