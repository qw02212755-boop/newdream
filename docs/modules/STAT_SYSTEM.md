# 能力值系統（Phase 1.2）

## 本機管理

依 [README](../../README.md) 啟動後台，使用本機位址 127.0.0.1 與連接埠 5080。後台只接受回送連線，沒有登入機制，請勿透過反向代理公開。

- 在 `/stats` 依名稱、代碼或 ID 搜尋，依分類、啟用狀態篩選，並依順序、名稱或代碼排序。新增或複製時填入新 ID 和代碼。複製不沿用外部對照與引用。
- 編輯單項能力可調整上限、預設值、顯示順序及格式。停用保留定義，新建的能力容器不載入停用項目。已開啟的試算頁須重新載入以取得最新定義。
- 在 `/stats/preview` 選擇 INT，依序輸入基礎值 1000、裝備 100、被動 50、狀態 30、其他 0，結果為 1180。試算不寫入資料庫。

## 定義與儲存

[初始資料](../../src/WloEngine.Admin/stats.json)只在沒有能力定義時載入。SQLite 沿用 Definitions 表及 Phase 1.1 移轉，透過 JSON 型別識別保存能力欄位，不改寫既有元素。後續以資料庫為準，新增能力不需重新編譯。

| 分類代碼 | 初始能力 | 規則 |
| --- | --- | --- |
| Base | STR、CON、INT、WIS、AGI | 各自可配點，預設上限 1000 |
| Derived | HP、SP、ATK、MATK、DEF、MDEF、SPD | 預設值與公式識別碼均留空 |
| Extension | CRIT_RATE、CRIT_DAMAGE、HIT、DODGE、RESISTANCE、PHYSICAL_PENETRATION、MAGICAL_PENETRATION、HEALING | 來源為 Custom，均可停用 |

類別使用開放字串。新分類可在分類欄直接輸入。初始格式與限制屬專案設定，未經證實的數值不得當作原版規則。每級點數只由 [growth.json](../../data/definitions/growth.json) 管理，本模組不發放點數。

| JSON 欄位 | 意義 |
| --- | --- |
| kind、id、code | kind 固定為 stat。ID 全域唯一，能力代碼不分大小寫且在能力內唯一 |
| name、description、category、sourceType | 名稱、描述、分類及來源 |
| valueType、isPercentage | Integer 整數、Decimal 小數、Percentage 百分點（10 代表 10%）、Multiplier 倍數（1.5 代表 1.5 倍）。只有 Percentage 標記為 true |
| minValue、maxValue、defaultValue | 下限非負，含上下界。可配點項目須有上限，其他項目可用 null 表示不限。衍生預設值必須為 null |
| isAllocatable、enabled、displayOrder | 可配點、啟用狀態與排序。IsEnabled 沿用共用 JSON 欄位 enabled |
| formulaId、version、externalIds、references | 選填公式識別碼、正整數版本、外部版本對照及引用 |

### 匯入與版本

先由「匯出全部 JSON」下載備份，修改後選取檔案即匯入（上限 4 MiB）。以 ID 比對，未列出者保留。更新時保留匯出版本，內容變動由系統加一，內容相同則不增加。版本不同時先重新匯出並比對，不要強制修改版本覆蓋他人變更。整批驗證、寫入在同一交易內完成，任一失敗整批回滾。

## 共用運算

人物、寵物或怪物各自建立 StatContainer。SetBase 驗證單項範圍及格式，配點流程另須檢查 IsAllocatable。Get 回傳 BaseValue、EquipmentBonus、PassiveBonus、StatusBonus、OtherBonus 和 FinalValue。固定加成直接相加，最終值不套用基礎配點上限。

AddBonus 以能力 ID 和來源識別碼去重，重複回傳 false。RemoveBonus 移除單一能力的指定來源，RemoveSource 移除該來源在所有能力的加成。未知或停用代碼拋出 KeyNotFoundException。

IStatFormula 已串接[自訂公式引擎](FORMULA_ENGINE.md)，IStatEffect 預留後續擴充。百分比及倍率目前只作數值單位，不自動乘算。[研究公式](../research/PC_FORMULAS.md)尚未驗證，未接入引擎。衍生值缺少計算依據時回傳 null，畫面顯示「尚未設定公式」，加成也不會使其變成已知結果。
