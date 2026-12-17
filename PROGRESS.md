# 開發進度

## 架構骨架（Phase 1.6–1.8）

已建立背包／裝備、任務、回合戰鬥 Domain 規則與測試，新增 `WloEngine.Protocol` 自訂協定、`WloEngine.Server` ASP.NET Core SignalR 權威伺服器骨架，以及 Godot .NET PC 客戶端骨架。外部來源與授權判斷登錄於 [GitHub 與官方文件參考來源](docs/research/GITHUB_REFERENCES.md)。

尚未完成：正式入職銜接與正式地圖同步（固定 tick、碰撞、興趣範圍）。

## 可玩垂直切片

登入 → 選角 → 測試地圖權威移動 → 遇敵 → 回合戰鬥 → 獎勵入包 → 斷線重連恢復已接通，Godot 客戶端可操作（WASD 移動、E 遇敵、空白鍵攻擊）。詳見 [可玩垂直切片](docs/modules/VERTICAL_SLICE.md)。

## 持久化與帳號驗證

已接上 EF Core / SQLite 持久化：帳號、工作階段、角色、背包、任務、戰鬥與冪等紀錄。密碼以 PBKDF2 雜湊、工作階段權杖只保存雜湊；GameHub 與角色／背包／戰鬥端點要求登入並檢查所有權；管理後台要求 Admin 角色登入。詳見 [持久化與帳號驗證](docs/modules/PERSISTENCE_AUTH.md)。

## Phase 1.5.2 人寵沙盒
已補驗發獎交易回滾與重啟後防重領。


[研究中心沙盒](docs/modules/COMPANION_SANDBOX.md)支援劇情流程、預覽、版本檢查及交易紀錄。正式玩法待逐人驗證。

## Phase 1.5.1b 使用者樣本驗證

已排除既有合成樣本並修正誤匯。已核對並匯入 16 份使用者檔案。詳見 [PC16 文字、事件外層與實測缺口](docs/research/PC16_REPORT.md)。版本、官方原始性與事件執行規則未確認。

## Phase 1.5.1a PC 檔案證據

[整合檢查](docs/research/PC_INTEGRATION_CHECK.md)已核對 182 項測試與後台隔離。原始檔及實機玩法尚未驗證。

新增[唯讀解析與研究檢視](docs/research/PC_DATA_EVIDENCE.md)。僅完成合成測試，[原檔與事件證據](docs/research/PC_EVIDENCE_REGISTER.md)仍缺。

## Phase 1.5.1 主角入職

已建立六大職業、入職交易、規則快照、技能任務資格及四個後台頁面。正式入職等待任務、神官、卸裝與背包服務。[研究紀錄](docs/research/PC_CLASS_CHANGE.md)仍須核對原文、餘額及披風數值。下一階段研究人寵死亡、復活及轉生。

## Phase 1.4.3 成長研究

已建立[獨立研究中心](docs/modules/GROWTH_RESEARCH.md)、觀測交換、寵物分布、經驗誤差及能力模型比較。現階段以合成資料驗證，仍待實機追蹤。

## 成長設定

- `data/definitions/growth.json` 為自訂規則。主角未轉職及轉職後共用 `hero`，每升一級獲得 5 點，寵物每級 1 點。轉職本身不額外給點。
- 已驗證主角轉職前後各升一級共得 10 點。

## 初始化

- 已建立 WloEngine.slnx 與六個專案，完成建置及管理首頁 HTTP 200 驗證。
- 三個識別碼測試案例及一個 SQLite 記憶體查詢案例通過。

## Phase 1.1 遊戲資料定義與載入

- 完成通用定義、外部版本對照、JSON 及 SQLite 移轉。後台可維護元素，首次載入地、水、火、風。
- 建置無警告或錯誤，17 個測試全數通過，包含寫入中斷回滾。另以獨立資料庫實測新增、編輯、停用、搜尋、匯出、匯入與重啟後讀取。
- 後台尚無登入與權限控管。

## 全版本研究

- 已建立[研究索引](docs/research/VERSION_REGISTRY.md)、12 個起始代碼與來源、差異、公式、分類、驗證紀錄格式。尚未進行各版本實證或大量蒐集。
- 基礎能力單項上限 1000 屬自訂規範。每級點數留在 `growth.json`，單項上限由能力定義管理。


## 台灣 PC 主角能力研究

五項攻防速度及後期 HP 已記錄候選算法。SP 待查，七項均缺早期實機驗證。詳見 [試算與複驗方法](docs/research/PC_FORMULAS.md)。

## Phase 1.2 能力值定義與管理

- 完成 [20 種能力、共用能力容器與管理後台](docs/modules/STAT_SYSTEM.md)。沿用既有資料表，保留元素及成長設定。
- 建置成功，33 個測試通過。瀏覽器實測增修、複製、停用、篩選、匯入匯出、錯誤提示與即時試算。重啟確認修改及個別上限仍有效。
- 目前只支援固定加成。衍生能力保留未知值，未套用候選公式。

## Phase 1.3 自訂公式引擎

- 完成[公式管理、版本還原、運算層級與研究試算](docs/modules/FORMULA_ENGINE.md)。正式能力預設未綁定候選式，SP 保持未知。
- 建置成功，68 個測試通過（含原有 33 個）。瀏覽器實測編輯、比較、複製、停用、匯入匯出、歷史還原、四屬性試算與重啟持久性。
- 待取得早期 PC 實測資料後再評估候選公式。未修改成長、元素及初始能力設定。

## Phase 1.4 人物、寵物與成長規則

- 已完成[人物實例與等級](docs/modules/CHARACTER_GROWTH.md)、[寵物配點與批次模擬](docs/modules/PET_GROWTH.md)。提供 4 名主角、12 隻寵物、6 種成長設定與 2 條自訂經驗曲線。
- 建置成功，95 個測試通過（含原有 68 個）。瀏覽器驗證五個頁面、資料編輯、複製、停用、匯入匯出、升級、配點、批次取消與重啟持久性。
- 種子 42、物理型寵物從 1 級升至 100 級，10000 次模擬每次分配 99 點，力量占 40.02%。僅代表自訂測試設定。
- 轉職本身不額外發點。

## Phase 1.4.1 PC 公式交叉研究

- 已登錄[研究樣本](docs/research/PC_SAMPLE_INVENTORY.md)，完成[係數交叉表](docs/research/PC_FORMULA_SAMPLE_001.md)、308 組合成輸入、手動誤差及 CSV 匯出。104 項測試通過，含既有 95 項。
- 已更正非地系 MDEF 等級係數誤植。TW01 與候選檔 20 組吻合，TW02 僅比對風系。HP 部分吻合，SP 未知。未接觸整合包、未取得原版實機證據，正式資料與成長快照維持原樣。

## Phase 1.4.2 PC 資料相容性研究

- 建立[相容性原則](docs/research/PC_DATA_COMPATIBILITY.md)、資料字典、13 × 13 版本矩陣、驗證計畫及四份空白觀測樣板。
- RS02 僅登錄外部提供的檔案長度及表名。尚缺可辨識的發布版本、欄位證據與可重現的實機紀錄。未判定跨版本相容。

本機測試服可一鍵啟動（`scripts/start-local.ps1` / `scripts/start-local.sh`），含示範帳號與 Godot 客戶端連線說明。

AI 分工手冊已建立（`docs/AI_COLLABORATION.md`）：Codex 負責戰鬥模擬器、自動化測試、資料工具與 CI；Claude Duet 負責光闇技能效果模組、交叉審查與進度管理；Claude Code 負責資料庫遷移、主程式整合、本機實測與修復 Bug；Muse 負責官方資料及情報蒐集；使用者決定方向、驗收及批准合併。Codex 第一階段任務為戰鬥模擬器最小版（`docs/tasks/CODEX_PHASE1.md`）。
