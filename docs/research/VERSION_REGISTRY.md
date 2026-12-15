# 版本清單與研究索引

擴充內容涵蓋所有已知版本，包括已停止營運的歷史版本。下列為研究代碼，尚未核實各版本的正式名稱、營運期間或相容性。

| 版本代碼 | 研究用途 |
| --- | --- |
| `PC_TW_ORIGINAL` | 早期台灣 PC 原版，底層計算公式優先基準 |
| `PC_HK_NEW` | 香港新版 PC |
| `PC_RHODE_ISLAND` | Rhode Island PC |
| `PC_RHODESTORY_SAMPLE_001` | [獨立研究樣本](PC_SAMPLE_INVENTORY.md)，版本未確認，不等同 PC_TW_ORIGINAL、PC_RHODE_ISLAND 或 PC_1183 |
| `PC_IGG` | IGG PC |
| `PC_JP` | 日本 PC |
| `PC_CN` | 中國大陸 PC |
| `PC_1183` | 獨立待辨識版本標籤，地區、批次與來源均為 Unknown，不等同 RhodeStory 樣本 |
| `MOBILE_HK` | 香港手機版 |
| `MOBILE_CN` | 中國大陸手機版 |
| `MOBILE_SEA` | 東南亞手機版 |
| `NEW_WORLD_CN` | 中國大陸新世界版本 |
| `CUSTOM` | WloEngine 自訂規則 |
| `UNKNOWN` | 版本未辨識，保留原始線索 |

代碼使用唯一、穩定的字串，不得限定為固定 Enum。新增版本時追加一列，記下平台、地區、時期與來源編號，未知欄位標為未確認。停運後保留既有代碼。辨識出 UNKNOWN 的版本後保留原始紀錄及更正依據。

## 紀錄順序

1. 選擇[內容分類](CONTENT_CATEGORIES.md)，按版本登記[資料來源](DATA_SOURCES.md)。
2. 公式依 [PC 公式規範](PC_FORMULAS.md)分流，跨版本結論列入[版本差異](VERSION_DIFFERENCES.md)。
3. 在[驗證紀錄](VERIFICATION_STATUS.md)追蹤每一項主張及採用決定。

跨版本比對請參閱[相容性原則](PC_DATA_COMPATIBILITY.md)、[版本矩陣](PC_VERSION_MATRIX.md)與[實機驗證計畫](PC_VALIDATION_PLAN.md)。
