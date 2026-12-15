# 成長研究中心

本機後台從 `/research` 進入。資料存於後台內容目錄下獨立的 `growth-research.db`，可用 ResearchDirectory 指定既有目錄。資料庫只保存觀測，不引用正式 SQLite 的表。研究頁只讀取設定，模擬使用新實例，不提供發布功能。

## 採集與交換

在 `/research/observations` 選擇人物、寵物、經驗或轉換，再手動新增或匯入。預覽前十筆後才確認整批寫入。每次上傳最多 2 MiB。CSV 使用 UTF-8、逗號與雙引號，JSON 使用平面物件陣列，值為文字、數字或 null。空白表示未知，零必須明填。CSV 錯誤標示行，JSON 資料錯誤標示筆次。資料庫唯一鍵由類別、GameVersion、ObservationType、SampleId 組成。每個時間點用新 SampleId。整批任一筆重複或無效均不寫入。

沿用 [四份樣板](../research/PC_VALIDATION_PLAN.md) 的原欄位，附加欄位可留空。舊 PetId、CharacterId、SubjectId 不自動推定為模板或個體。欄位定義如下。

|欄位|填寫規則|
|---|---|
|GameVersion、Build、Region|版本必填，另記組建與區域，不假設不同版本相容|
|TemplateId、InstanceId|種類或人物模板、匿名持有個體。個體識別在同版本內須穩定且唯一|
|ObservationGroupId、ObservedAt、Sequence|同一追蹤組。優先使用含時區的 ISO 8601，否則同組使用單調遞增整數序號|
|ObservationType|Real 實機、Synthetic 合成、Custom 自訂，缺值或 Unknown 不納入自然成長|
|SourceId、Evidence、VerificationStatus|研究來源、公開證據索引、人工驗證狀態。匯入不代表審核通過|
|Initial…、Current…|初始與當前裸裝能力分列。人物沿用未加前綴的當前值|
|Loadout、BonusSources|Bare 裸裝，Equipped 穿戴中。裝備、被動、狀態等額外來源須註明|
|GrowthCause|本次區間 Natural 自然、Manual 人工、Reset 洗點、Item 道具、Transition 轉換。區間內有干擾即不得填自然|
|RebirthCount、Class|當前轉生次數與職業，轉換另記在轉換樣板的前後欄位|

禁止填寫私人憑證、玩家帳號與存檔。只接受樣板欄位，阻擋常見敏感字樣，CSV 匯出對試算表公式前綴加單引號。自由文字仍需人工去識別化。

## 分析

- [寵物成長](../research/PET_GROWTH_ANALYSIS.md)與[經驗曲線](../research/EXPERIENCE_CURVE_ANALYSIS.md)可下載包含篩選資料及統計的 JSON 報告。
- `/research/comparison` 選人物或寵物。使用地、水、火、風及實際能力輸入。社群採 TW01，HP 單列 TW03（2023 年，須提供 SpringHP）。PC_RHODESTORY_SAMPLE_001 僅比對五項假說。SP 保留未知。現有自訂公式逐條預覽，啟用欄由正式引擎只讀求值。模型按裸裝計算，含加成的觀測不可直接用作驗證。
- 合成測試資料由 GrowthResearchTests 在測試時建立，使用 Phase 1.4 模板、種子 42 與自訂經驗曲線，不預載到後台。
