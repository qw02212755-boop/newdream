# PC 檔案證據工具

## 執行方式

後台「研究中心 → PC 檔案證據」位於 `/research/evidence`。先填來源代碼及取得方式，合成資料必須勾選合成。未核對版本時使用 UNKNOWN，版本佐證留空。請勿填寫私密路徑、帳密或未授權內容。上傳後可依狀態、文字、實體索引查詢，檢視每段的原始位元組，選擇另一份同類檔案比較，再下載 JSON。

命令列可於儲存庫根目錄建置後重跑。研究庫目錄須已存在。以下使用外部測試目錄，合成檔由測試人員另備。

```sh
dotnet build
dotnet src/WloEngine.Admin/bin/Debug/net10.0/WloEngine.Admin.dll --pc-evidence /tmp/research /tmp/input/Talk.dat TEST01 合成測試 --synthetic > /tmp/report.pc-evidence.json
```

參數依序為研究庫目錄、唯讀來源、來源代碼、取得方式、選填配置 JSON 路徑。合成測試最後加 `--synthetic`。命令列版本固定未知，經核對版本需在後台填寫佐證。輸出絕對不可重導回來源檔。命令列不啟動遊戲資料庫，使用唯讀檔案串流，解析後再讀全檔核對 SHA-256 才提交。瀏覽器只傳送副本，無法重新讀取使用者硬碟，需在原機另核雜湊。

後台預設將研究庫放在內容目錄，可設定 ResearchDirectory 指向同一研究目錄。沿用 growth-research.db，在獨立的 PcBytes 表以 SHA-256 保存完整位元組，PcReports 表保存來源及報告，同批交易寫入。同檔、同來源、同配置與解析器版本重跑不增加紀錄。不同來源即使位元組相同，也分開保存證據。研究庫含原始資料，限本機保管，不得提交或散布。報告不包含完整原檔，仍可能含授權受限的文字。無任何正式規則寫入路徑。

## 分段與驗證

- 單檔最多 32 MiB，每段最多 65536 位元組，不超過十萬段。主檔及備份分開檢查。候選長度詳見[證據清單](PC_EVIDENCE_REGISTER.md)。未知格式只記雜湊及原始範圍。候選檔頭預設試 0，不代表已排除檔頭。
- 位移與實體索引均從零起算。紀錄起點為檔頭長度加索引乘段長。未整除標記衝突，尾端另存無索引的原始區段。即使整除也不能證實格式。
- 無配置時，僅提示候選分段中第一個命中的預設關鍵字，採編碼位元組精確比對及可逆還原。可能誤中二進位資料，也可能漏掉大小寫、變換或跨段文字。不能用命中次數推估總筆數。
- 有獨立證據時才使用下列固定長度配置。驗證完整來源雜湊、檔名、已知檔頭、筆數、長度、欄位邊界與重疊，嚴格解碼 UTF-8、Big5（950）或 GBK（936），檢查零填充及回編一致性。無法還原就拒絕整批。不猜測加密、壓縮或字典轉換。
- 欄位位移相對紀錄開頭。選用的 ID 僅支援獨立證據指明的 4 位元組無號小端序，重複即拒絕。未確認時省略 IdOffset 和 IdEvidence。其餘欄位保持原始位元組，不自動賦予語意。

### 可重現的合成配置

以下 Python 只建立合成測試，請在空白測試目錄執行。使用排他建立，既有檔案不會被覆寫。實際原檔不得沿用此配置。

```python
import hashlib, json
raw = bytes.fromhex("FACE2A000000") + "披風".encode() + bytes(6)
with open("Item.dat", "xb") as output:
    output.write(raw)
layout = dict(Sha256=hashlib.sha256(raw).hexdigest(), FileName="Item.dat",
              HeaderHex="FACE", Width=16, Count=1, Encoding="UTF-8",
              TextOffset=4, TextLength=10, FieldEvidence="合成文字規格",
              IdOffset=0, IdEvidence="合成識別規格")
with open("sample.pc-evidence.json", "x", encoding="utf-8") as output:
    json.dump(layout, output, ensure_ascii=False)
```

## 證據與比較

每份報告記載取得來源、版本及佐證、合成標記、檔名、大小、SHA-256、解析器版本、編碼、分段與尾端。每列重列來源雜湊、解析器版本、檔內位移、長度、實體索引、文字與 ID 的檔內位移、遊戲 ID 和狀態。未確認欄位為 null。JSON 匯出套用目前篩選，檔案比較仍以全檔為準。

|狀態|適用範圍|
|---|---|
|Unknown|無法定位或語意未知|
|Hypothesis|推定分段或文字線索|
|Conflict|尾端殘留等矛盾|
|FileTextConfirmed|依指定配置可逆還原文字，不證明遊戲行為|
|FieldConfirmed|配置驗證通過，紀錄 ID 另須有識別證據|
|EventReferenceConfirmed|保留給另經核對的事件引用，工具不自動產生|
|RuntimeVerified|保留給實機觀測，工具不自動產生|

來源和欄位佐證由研究人員審核。程式驗證配置與資料是否一致，無法自行證明佐證真實性。合成證據只適用測試格式。主檔和備份可比較完整 SHA-256 與第一個差異位移。只有同類檔案、相同合成性質、雙方具版本佐證且版本相同、雙方皆有已確認 ID 時，才按 ID 配對。列出的差異位移相對於各筆起點，格式相異時不代表同一欄位。相同文字只做候選提示。

## 1.5.1b 合成來源辨識

[已知合成檔清單](PC_SYNTHETIC.sha256)每行為 64 位十六進位 SHA-256、兩個空格及提示檔名。編譯時嵌入，僅比對完整內容雜湊。命中時須勾選合成測試或加上 `--synthetic`，否則拒絕匯入。舊誤標資料保留在原庫，後台顯示隔離，禁止讀取及比較。未命中仍須人工核對取得方式與版本。參閱[本次核對紀錄](PC_ORIGINAL_VALIDATION.md)。
