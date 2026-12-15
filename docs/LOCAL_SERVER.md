# 本機測試服一鍵啟動

> 此處保留舊版自訂測試流程。Godot 開發已暫停，SignalR 測試結果不可用作原版 PC Client 相容證據。

在本機同時啟動遊戲伺服器與管理後台，資料保存在 `.local/wlo-local.db`，重啟不遺失。

## 前置需求

- .NET 10 SDK
- Godot 4.8 .NET 版（玩客戶端時需要）

## 啟動

Windows（PowerShell，在儲存庫根目錄）：

```powershell
.\scripts\start-local.ps1
```

Linux / macOS：

```bash
bash scripts/start-local.sh
```

腳本會建置解決方案、啟動兩個服務、建立示範帳號並印出連線資訊。按 Ctrl+C 同時停止。

| 服務 | 位址 | 帳號 |
| --- | --- | --- |
| 遊戲伺服器 | http://127.0.0.1:5081 | 示範玩家 `hero` / `hero-password-123` |
| 管理後台 | http://127.0.0.1:5080 | `admin` / `admin-password-123` |

日誌在 `.local/server.log` 與 `.local/admin.log`。

## 進遊戲

1. 用 Godot 4.8 .NET 版開啟 `client/WloEngine.Client.Godot/` 並執行。
2. 以 `hero` / `hero-password-123` 登入，自動選角進入測試地圖。
3. WASD 移動、E 遇敵、空白鍵攻擊、Esc 離開。

## 安全提醒

- 示範帳號與預設管理員密碼只供本機測試。對外開放（朋友連線或公開營運）前，務必以 `Admin__Password` 環境變數改密碼、移除示範帳號，並補上 HTTPS/WSS、登入限流與備份。
- `.local/` 已列入 `.gitignore`，資料庫與日誌不會被提交。
- 重置測試資料：停止伺服器後刪除 `.local/wlo-local.db`，下次啟動會重新建立。
