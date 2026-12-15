# 經驗需求與觀測誤差

在 `/research/experience` 依 SubjectType 分開人物、HumanPet、BeastPet、SpecialPet 及其他自訂類型，並分版本、模板、觀測性質及轉生階段。LevelBefore 是比較基準。CumulativeExp 記事件後累積經驗，CurrentExpBefore、CurrentExpAfter 分別記事件前後的級內餘額，ExpGained 是單次獲得量。

區間消耗等於事件前餘額加獲得量再減事件後餘額。僅升一級且收支完整時可補算需求。跨多級只保留總消耗，除非有直接觀察的 NextLevelRequired，否則逐級需求未知。MaxLevel 記錄上限。到頂後只有 MaxRule 為 Carry 且餘額完整才可由收支算出總消耗，Discard 表示餘額丟棄。優先記錄 PointsAwarded，僅在自然無干擾升級時可由已配與未配合計差額估算。

選取自訂逐級表或曲線，亦可輸入僅含 LV 的受限候選式。候選式優先，不寫回任何設定。有效樣本須有預測與觀測。絕對誤差為兩者差的絕對值，除以正的實測值即相對誤差。實測為零仍納入平均絕對誤差與最大誤差，相對誤差留空。未知不補零。未取得足夠實機證據前不推導原版公式。
