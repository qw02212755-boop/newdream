# 開發路線圖

1. **初始化**（已完成）建立六個專案、管理首頁、資料存取與測試基礎。
2. **Phase 1.1 資料定義**（已完成）通用資料、元素後台、JSON 交換與 SQLite 交易。
   - 後續依類型擴充轉職、轉生、裝備、技能、公式與活動，沿用共用識別碼、引用驗證及外部對照。
3. **Phase 1.2 能力值管理**（已完成）[動態定義、固定加成與試算](docs/modules/STAT_SYSTEM.md)。
4. **Phase 1.3 公式系統**（已完成）[受限解析、版本管理、試算與研究隔離](docs/modules/FORMULA_ENGINE.md)。
5. **Phase 1.4 人物與寵物成長**（已完成）[人物與等級](docs/modules/CHARACTER_GROWTH.md)、[寵物與模擬](docs/modules/PET_GROWTH.md)。
   - **Phase 1.4.1 PC 公式校準**（已完成）[跨來源比對與觀測匯出](docs/research/PC_FORMULA_SAMPLE_001.md)。已校正 MDEF 轉錄，待實測四系 MDEF、HP 運算順序與 SP 欄位。
   - **Phase 1.4.2 研究架構**（已建立）依[版本矩陣](docs/research/PC_VERSION_MATRIX.md)和[驗證計畫](docs/research/PC_VALIDATION_PLAN.md)逐項補證，跨版本相容性待確認。
   - **Phase 1.4.3 成長研究**（已建立）使用[研究中心](docs/modules/GROWTH_RESEARCH.md)分組驗證，下一步採集去識別化實機升級與滿級資料。
6. **Phase 1.5 台灣 PC 規則優先**
   - 1.5.1 主角入職及六大職業。沙盒與交易介面已建立，正式開放待任務與背包服務。
   - 1.5.1a [PC 資料證據](docs/research/PC_DATA_EVIDENCE.md)已建立工具，待取得原始樣本。
   - 1.5.2 人寵死亡、復活及轉生沙盒。正式流程待事件與實機證據。
   - 1.5.3 轉職魔鏡、披風及職技資格整合。
   - 1.5.4 自訂轉職、多次轉生及進化，獨立於 PC 基準。
7. **Phase 1.6 權威服務補齊**（持久化與帳號已接上）[背包、裝備與任務](docs/modules/INVENTORY_QUEST.md) 與[持久化與帳號驗證](docs/modules/PERSISTENCE_AUTH.md) 已完成；已接入版本化道具、背包穿脫與轉生沙盒。正式入職銜接待完成。
8. **Phase 1.7 回合模組**（骨架已建立）[可重現回合結算](docs/modules/BATTLE_TURN.md)、種子隨機、事件序列與快照雜湊已建立；[版本化技能與效果試算](docs/modules/SKILL_EFFECTS.md)已接入管理後台，正式戰鬥與實機規則待驗證。
9. **Phase 1.8 客戶端與連線**（骨架已建立）[Godot PC 客戶端與 ASP.NET Core 權威伺服器](docs/modules/CLIENT_SERVER.md)、自訂協定與 SignalR Hub 已建立；帳號驗證與[可玩垂直切片](docs/modules/VERTICAL_SLICE.md)已完成；正式地圖同步待量測。
10. **Phase 1.9 世界同步量測**（待規劃）量測同地圖人數、延遲與訊息量後，再決定是否加入 UDP 移動通道或 Orleans。
11. **Phase 2.0 可玩原型**（垂直切片已完成）創角、任務、入職、戰鬥與獎勵形成閉環，進度可持久化。

## 長期研究方向

[版本清單](docs/research/VERSION_REGISTRY.md)與紀錄格式已建立。後續按開發需求分批研究，涵蓋所有已知版本及停運版本。

1. 底層公式優先查證早期台灣 PC 原版，手機版另行記錄。保留專案自訂成長規則。
2. 按[內容分類](docs/research/CONTENT_CATEGORIES.md)逐項比對版本來源、適用條件及授權，記錄未解差異。
3. 經驗證後另案評估正式採用，補上邊界測試及相容性檢查。
