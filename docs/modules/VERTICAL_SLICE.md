# 可玩垂直切片

> 此處保留舊版自訂測試流程。Godot 開發已暫停，SignalR 測試結果不可用作原版 PC Client 相容證據。

第一條完整可玩流程：登入 → 選角 → 測試地圖移動 → 遇敵 → 回合戰鬥 → 獎勵入包 → 斷線重連恢復。

## 流程

1. 註冊帳號：`POST /auth/register`；登入：`POST /auth/login` 取得工作階段權杖。
2. 角色：`GET /characters` 列出角色，`POST /characters` 建立（自動建立 40 格背包）。
3. 進入世界：Hub `EnterWorld` 回傳權威座標、等級、經驗、貨幣與進行中戰鬥。
4. 移動：Hub `Move` 只接受方向，伺服器依速度上限（每秒 5 單位）與地圖邊界（±50）結算座標並持久化，同地圖其他玩家收到 `PlayerMoved`。客戶端座標不被信任。
5. 遇敵：Hub `StartEncounter` 建立主角對測試史萊姆的戰鬥；已有進行中戰鬥時回傳原戰鬥（`Resumed=true`），不重複建立。
6. 戰鬥：Hub `SubmitBattleCommand` 結算一回合並保存；獲勝獎勵經驗 50、貨幣 30、藥水 1 個，以戰鬥識別碼做冪等鍵，只發放一次。
7. 重連：重新登入後 `EnterWorld` 恢復座標與進行中戰鬥；已領獎勵不會重複入包。

## Godot 客戶端操作

先啟動伺服器：

```bash
dotnet run --project src/WloEngine.Server --urls http://127.0.0.1:5081
```

以 Godot 4.8 .NET 版開啟 `client/WloEngine.Client.Godot/` 執行：

- 輸入帳號密碼登入（帳號需先以 REST 註冊）
- WASD 移動、E 遇敵、空白鍵攻擊、Esc 離開

## 邊界

- 測試地圖與測試史萊姆是切片用內容，不是正式遊戲資料；正式內容走資料定義。
- 移動目前以請求結算，尚未做固定 tick、碰撞與興趣範圍；量測後再決定是否導入 UDP。
- 主角戰鬥數值暫以等級推算，正式銜接成長系統後改由角色能力快照產生。
