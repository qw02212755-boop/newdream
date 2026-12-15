# GitHub 與官方文件參考來源

- 查閱日期：2026-12-16
- 分類依專案資料來源規範：官方資訊、程式實作、社群整理、未確認。
- 公開可讀不代表可再利用；素材與程式碼授權分開記錄。

| 編號 | 類別 | 來源 | 用途 | 程式碼授權 | 採用判斷 |
| --- | --- | --- | --- | --- | --- |
| GH01 | 程式實作 | [gdquest-demos/godot-open-rpg](https://github.com/gdquest-demos/godot-open-rpg) | Godot 回合戰鬥、背包、成長、地圖與對話結構 | MIT | 參考客戶端流程；核心規則自建 |
| GH02 | 程式實作 | [EGCGAP04/godot-rpg-project](https://github.com/EGCGAP04/godot-rpg-project) | Godot C# 與純 C# 戰鬥結算分層 | 目前 PolyForm Noncommercial，舊版曾為 MIT | 只參考分層，不複製現行程式 |
| GH03 | 程式實作 | [aroelke/godot-tbs-framework](https://github.com/aroelke/godot-tbs-framework) | Godot C# 回合框架與行動資源 | 未確認 | 授權確認前只研究架構 |
| GH04 | 程式實作 | [CoreGameIO/SharedMeta](https://github.com/CoreGameIO/SharedMeta) | 確定性規則、Orleans、重播、背包與回合對戰 | MIT | 概念參考；成熟度需另行驗證 |
| GH05 | 程式實作 | [expressobits/inventory-system](https://github.com/expressobits/inventory-system) | Godot 背包邏輯與 UI 分離、多人相容 | MIT | 評估客戶端表現層；權威背包自建 |
| GH06 | 程式實作 | [RevenantX/LiteNetLib](https://github.com/RevenantX/LiteNetLib) | 可靠 UDP 傳輸 | MIT | 地圖同步量測後評估引入 |
| GH07 | 程式實作 | [RevenantX/LiteEntitySystem](https://github.com/RevenantX/LiteEntitySystem) | 純 C# 多人實體同步 | Apache-2.0 | 評估傳輸抽象 |
| GH08 | 程式實作 | [edwinhuish/OpenMU](https://github.com/edwinhuish/OpenMU) | C# 伺服器、EF Core、Blazor 後台分工 | MIT | 參考架構；不取協定與遊戲資料 |
| GH09 | 程式實作 | [tfelix/bestia-behemoth](https://github.com/tfelix/bestia-behemoth) | Godot 客戶端與登入／區域／API 伺服器分離 | GPL-3.0 | 只參考架構 |
| GH10 | 程式實作 | [NoCode-NoLife/Melia](https://github.com/NoCode-NoLife/Melia) | C# MMORPG 伺服器組織 | GPL-3.0 | 只參考架構 |
| OF01 | 官方資訊 | [Godot 高階多人文件](https://docs.godotengine.org/en/stable/tutorials/networking/high_level_multiplayer.html) | 高階多人 API 與低階網路差異 | 文件授權依 Godot 官方 | 架構決策依據 |
| OF02 | 官方資訊 | [Godot 4.8 RC2](https://godotengine.org/article/release-candidate-godot-4-8-rc-2/) | .NET build 要求 .NET 10 | 官方公告 | 版本鎖定依據；正式採用前確認 stable |
| OF03 | 官方資訊 | [Microsoft Orleans 概觀](https://learn.microsoft.com/lt-lt/dotnet/orleans/overview) | 虛擬 actor、grain 與擴展模型 | 官方文件 | 保留導入門檻 |
| OF04 | 官方資訊 | [SignalR Redis backplane](https://learn.microsoft.com/en-us/aspnet/core/signalr/redis-backplane?view=aspnetcore-11.0) | SignalR 擴展與 sticky session | 官方文件 | 傳輸擴展依據 |
| OF05 | 官方資訊 | [EF Core 並行衝突](https://learn.microsoft.com/en-us/ef/core/saving/concurrency) | 樂觀並行與並行權杖 | 官方文件 | 背包版本控制依據 |

## 不採用來源

Wonderland Online 私服、輔助工具與機器人儲存庫不列入正式來源：涉及未授權協定、素材、資料或自動化行為，版本與授權亦不明。早期台灣 PC 公式仍以可追溯實測、社群整理與使用者合法樣本交叉驗證。
