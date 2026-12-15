# Phase 1.5.1a 整合核對

2026-12-15 以 main 的 a88558c 為共同基準。#12 與 #13 皆為直接子提交。#13 不含 #12 的職業模組。整合分支先納入 #12，再合入 #13，未變更 main。建議先以保留提交歷史的方式合併 #12，然後將 #13 快轉至已驗證的整合結果，重新核對差異及測試後才合併 #13。不要再另合一次整合分支。若任一端新增提交或採壓縮合併，應以實際新基準重驗。

## 測試集合

由 git archive 匯出三個提交至不同空目錄。在各自的 WloEngine.slnx 根目錄及整合工作樹執行以下命令，名稱依序為 main、pr12、pr13、integrated。

```sh
dotnet test --logger "trx;LogFileName=$name.trx" --results-directory /tmp/int151a
```

四次都執行同一個 WloEngine.Tests 專案、.NET 10、Debug，未設定篩選。整合另執行 dotnet build。依 TRX 的 testId 與 testName 逐項比對，保留參數化案例。InvalidBatchLeavesDatabaseEmpty 有五筆顯示名稱截短後相同，故不能單按名稱去重。

|提交|通過|相對共同基準|
|---|---:|---|
|a88558c|137|基準|
|687e2ac（#12）|163|新增 PlayerClassTests 26 項|
|aefd6d0（#13）|156|新增 PcEvidenceTests 19 項|
|整合|182|交集為基準，聯集無遺漏或增加|

全部零失敗、零略過。兩分支未修改共同測試或測試專案。解決 App.razor、進度、變更及路線文件衝突，保留兩組路由，證據頁在研究通用分派之前。角色服務、遷移及研究庫註冊沒有同名衝突。

## 操作與邊界

- 使用基準程式在暫存 SQLite 建立合成角色，套用 PlayerClasses 遷移後，Characters 列的 SHA-256 摘要一致。正式入職缺必要服務仍阻擋。
- Chromium 驗證首頁、六職沙盒及正式歷史。150 級轉 51 級，自身 100 的職業加成為 10，裝備 20 與速度馬鞍 10 不參與倍率。無正式入職紀錄。
- 研究庫以兩份 18 位元組合成樣本測試。比較、狀態篩選、原始位元組檢視與匯出成功，重啟可讀，重複匯入仍為兩份報告。測試 ID 42 與差異位移 15 僅屬合成格式。
- 測試庫另存一條合成公式，重啟及研究操作前後 Definitions、Characters、PlayerClassCatalog 與 PlayerClassHistory 資料摘要一致。五項基礎上限各 1000，growth.json 主角每級 5、寵物 1 未異動。

## 原檔仍缺

附件與掛載目錄未見[清單](PC_EVIDENCE_REGISTER.md)中的原檔。暫存目錄唯一同名 Talk.dat 為先前的 292 位元組合成檔，SHA-256 為 384a4b1f6c3ef85904a27230d5084b866d0dbb9b3f758d3582f61aa53d2ed903，已排除。無法確認真實紀錄長度、欄位、文字編碼、物品數、對話、事件、技能或玩法。

可將檔案附加到本次雲端任務，或放在儲存庫外的 /workspace/shared/wlo-input。不同來源請分子目錄、使用不同代碼。以下在此環境匯入單一批次，將批次代碼及取得來源改成實際值。未知版本保持 UNKNOWN。工具不修改來源，報告留於獨立研究庫。

```bash
cd /workspace/newdream
export HOME=/workspace/.wlo-home PATH=/workspace/.dotnet:$PATH
export ResearchDirectory=/workspace/shared/wlo-research
mkdir -p "$ResearchDirectory"
dotnet build || exit 1
for file in /workspace/shared/wlo-input/{Item.dat,Item.dat.bak_orig,Npc.dat,Skill.dat,Talk.dat,Mark.dat,Formula.dat,SceneData.Dat,eve.Emg,eve.Emg.*}; do
  [[ -f "$file" ]] || continue
  dotnet src/WloEngine.Admin/bin/Debug/net10.0/WloEngine.Admin.dll --pc-evidence "$ResearchDirectory" "$file" BATCH01 "使用者提供的本機副本" >/dev/null || exit 1
done
dotnet run --no-build --project src/WloEngine.Admin --urls http://127.0.0.1:5154
```

在同一環境開啟 /research/evidence。亦可直接使用頁面選檔，請保持本機存取。未提供經核對的格式配置時，只能得到雜湊、分段假說及候選提示。匯入成功不代表驗證通過。詳見[工具規格](PC_DATA_EVIDENCE.md)。
