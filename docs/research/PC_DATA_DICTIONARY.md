# PC 樣本資料字典

樣本 PC_RHODESTORY_SAMPLE_001，來源 RS01、RS02，2026-12-15 登錄。僅轉錄使用者提供的外部觀察，未下載或執行[整合包](PC_SAMPLE_INVENTORY.md)。單位為 Bytes。已列名稱與大小標記 Observed，空白為 Unknown，不能視為不存在。所有格式、欄位、編碼、壓縮方式、筆數、關聯及授權均未確認。

| 檔名（保留大小寫） | 客戶端 | 伺服器 | 可支持的觀察 |
| --- | ---: | ---: | --- |
| Formula.dat | 407 | 407 | 長度相同，另有[外部係數紀錄](PC_FORMULA_SAMPLE_001.md) |
| Item.dat | 3319360 | 3319360 | 長度相同 |
| Npc.dat | 672060 | 647648 | 長度不同 |
| Skill.dat | 138972 | 121656 | 長度不同 |
| Compound.dat | | 10920 | 僅有伺服器紀錄 |
| Compound2.dat | | 49725 | 僅有伺服器紀錄 |
| Mark.dat | | 978257 | 僅有伺服器紀錄 |
| SceneData.Dat | | 141480 | 僅有伺服器紀錄 |
| Talk.dat | | 4706748 | 僅有伺服器紀錄 |
| eve.Emg | | 5121084 | 僅有伺服器紀錄 |
| Ground.MMG | | 20832596 | 僅有伺服器紀錄 |
| SkillData.MBTM | | 970515 | 僅有伺服器紀錄 |

## MariaDB 外部表名紀錄

僅觀察到以下八個名稱，未確認完整資料表清單、欄位、主鍵、外鍵、資料內容或用途。不得憑名稱對應至 WloEngine 的實例表。

| 表名 | 名稱狀態 | 欄位與內容狀態 |
| --- | --- | --- |
| characters | Observed | Unknown |
| charactersextdata | Observed | Unknown |
| charquest | Observed | Unknown |
| chartent | Observed | Unknown |
| charunlocks | Observed | Unknown |
| inventory | Observed | Unknown |
| stats | Observed | Unknown |
| user | Observed | Unknown |

## 後續欄位紀錄格式

取得合法可核對的證據後才填值。保留版本、使用端、來源與日期，不儲存玩家紀錄、憑證或受保護的程式與素材。

| 版本 | 使用端 | 檔名或表名 | 欄位 | 型別與編碼 | 單位及範圍 | 引用對象 | 來源 | 日期 | 狀態 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
