# WLRO Windows 客戶端實證（2026-12-16）

main 1ffaf81 已合併 #21（技能）。本研究疊在仍開放的 #22 cbe19d0 上，沿用 PcEvidence、PcGateway 與 PcLogin。路線圖的 Phase 1.8 是開發階段，並非客戶端版號。

## 來源

[摘要](WLRO_FILES.csv)列目標二進位與設定雜湊。[版本對照](WLRO_COMPARE.csv)以 PC16_SOURCES.csv 為準。本機七份來源 ZIP 均符合 [PC16](PC16_REPORT.md) 的完整 SHA-256，其中一份重算 16 個項目，與內附 manifest 和庫內清單全符。這是資料包，未建立與安裝程式的關係。目標共 3,748 檔、3,500,120,582 B。只有 Formula 相同，7 份另列配置，8 份備份未見。147 筆更新 ZIP 摘要不能替代解壓檔雜湊。

「1183」只作使用者標籤，版本 UNKNOWN。aLogin 和 Main 的 PE 資源根位於 5259264、922112，類型表都沒有 RT_VERSION (16)，ASCII 與 UTF-16LE 搜尋 1183 均無命中。CP950 文字與香港、台灣更新選項支持繁中環境，未確認發行地或官方原始性。未啟動 EXE 或載入遊戲 DLL。

## 重跑方式

用 PowerShell 7.4+ 和 .NET 10，在庫根設定 $client 為安裝目錄，$out 為庫外且不存在的新目錄。只對清潔安裝操作。清單限定安裝資源目錄及根目錄已知名稱，排除使用者目錄，檔案類型 ext 表示僅依副檔名。

~~~powershell
dotnet build
dotnet test --no-build
./scripts/pc-inventory.ps1 $client $out
./scripts/pc-wlro.ps1 $client $out
~~~

inventory 為相對路徑、長度、SHA-256、類型，compare 為逐份版本對照。summary 是欄位統計。逐檔 JSON 含舊版解析器的原文與定位，CSV 只留位置、狀態與來源。evidence 研究庫保留完整未知位元組，以上均不提交。新配置由完整檔名、長度、SHA-256 和非合成條件限制，版本以本 PR 提交及來源雜湊共同識別。沒有寫入正式資料或推導執行規則。

## 檔案實證

以下十進位偏移從零起算。每段從 i × W 開始，首段只有一個非零 u8，不能當成遊戲記錄。L/E 為相對偏移。u8 n = [L]，檢查零填充 [L+1,E−n)，反序 [E−n,E) 後嚴格 CP950 解碼及回編。ASCII 不單獨證明編碼。實體索引、名稱均不當作 ID。

|檔案|W × 段數含首段|標記位置和值|文字 L/E|可逆欄位|衝突|
|---|---|---|---|---:|---:|
|Item.Dat|451 × 7281|114=9|0/15、146/401|14558|2|
|Npc.Dat|138 × 4930|38=12|0/11|4860|69|
|Skill.dat|148 × 953|21=11|0/21、66/97|1904|0|
|Talk.dat|292 × 17494|0=3|2/257|17493|0|
|Mark.dat|553 × 2159|258=4|0/255、261/516|4316|0|
|SceneData.Dat|131 × 1172|0=4|2/23|1171|0|

例：Item 段 5233 名稱位置 2360084、Npc 段 740 位置 102121 均衝突，未補字。SceneData 用 E=21 時全部衝突，E=23 全數可逆。Pc16Tests 涵蓋填充、截斷、長度溢出與識別失配。

eve.Emg 前 8 B 未定義。偏移 8 的 i32LE 為 1119。索引從 12 起每筆 10 B，+0/+2 為 u16LE，+4 為 i32LE 區段位置，+8 為 u16LE 長度。首區段 11202，逐段連續，段首 u16LE 等於 +2。尾表 5097535 起，總長符合 2 + 24 × u16LE(尾表起點)。candidates 依 +0 與 sty 數字檔名比對，有 231 筆相同，例如實體 130 在 1312 讀到 11002。雙方雜湊隨表輸出，尚無執行引用證明。Formula 全 407 B 延用 Unknown。其他數值、遊戲 ID、事件目標、公式仍未知。

## 協定證據與適配範圍

|項目|靜態或文件位置|結論|
|---|---|---|
|更新|Main 的 web0.dat 字串 757824，PackagesVersion_z.dat 429144。web0.DAT 的 80 在 38、93，6000 在 42、97|HTTP 更新來源，6000 用途未知|
|遊戲選區|aLogin 的 SERVER.INI 3272668，設定內位址始於 21、44、67、91、127|兩區五筆，無明列遊戲埠，分流與多埠未知|
|傳輸|aLogin 的 wsock32 描述符 4948800，匯入查找表 WSAAsyncSelect 4950888、send 4950912、recv 4950916、ntohs 4950920、htons 4950940、connect 4950952|有收送能力，無法推論訊息邊界與遊戲欄位序|
|登入與選角|aLogin 的 TClientSocket 427025、Login 2230997、SelectRole 4235718|字串不能證明消息編號或順序|
|舊日誌|_ac_dispatch.log 377 行符合 AC 與 Header 欄位，顯示十進位 244,68|無目標程式身分、原始雙向串流及重組依據，不能判定線上標頭|
|目標封包|無受控觀測|標頭、長度是否含頭、位元組序、文字編碼、混淆、登入成功與錯誤碼、列表與選角欄位皆未知|

第三方參照沿用[固定提交及檔案連結](../modules/CLIENT_SERVER.md#wonderland-gonline-比較)。DangoKnight/Wonderland-Gonline d961385b2636f399501f627ee1c2000c6d9b8ba9 的 Go 客戶端依賴 WLRI，另有 GLON 協商。internal/protocol/packet.go 的候選為全幀 XOR AD，解碼後 +0 u16LE 44F4、+2 u16LE 非零內容長度、+4 內容。internal/assets/items_native.go 有 451 B 與 114=9 的結構重合。internal/server/server.go 登入後送選角準備，characters.go:162 進入世界先清除 ready。缺少目標等價證據。GPLv3，未移植程式或採用其遊戲規則。

已實作的是 #22 的合成 WT1，Connected → Authenticated → Roster → MapPending，登入失敗結束，選角核對歸屬後只報 MapUnsupported。共用 AuthService、ICharacterProfileStore。PcGateway 每幀期限 30 秒，SyntheticCodec 精確讀取、長度 1–4096，處理截斷、黏包、未知命令及錯序。未註冊目標 codec，不能把 WT1 回覆送給原版。基準 main 在 Windows 有 9 筆 SQLite 清理失敗，僅兩個測試 fixture 停用連線池。

## 實機驗收缺件與重現

一鍵端批次檔引用 MySQL、Wonderland Private Server.exe（檔案版本 1.1.2.193）和 client。其 aLogin 為 5367808 B，SHA-256 e0e4ba70c2c71a903a9fa15650022b31443aa268c9408076668b1900e87d864c，目標為 5382656 B。其他本機候選亦非同長。尚無證據顯示該服可接目標版本。缺少經確認的隔離啟動方式、測試帳號與乾淨資料庫、回環擷取環境及目標版對照紀錄。未執行一鍵端。以下各階段皆未實測。

1. 在無外網、無共享資料夾的 Windows 測試 VM 建快照，記錄副本雜湊與服務版本。僅在確定來源與啟動方式後，用空白資料庫、拋棄式帳號及預置測試角色。只在副本設定回環位址。確認服務僅監聽回環，停用外部更新，無法隔離即停止。
2. 安裝 Wireshark 與 Npcap 回環支援，在 VM 用 dumpcap -D 找回環介面。先啟動測試服，依服務 PID 用 Get-NetTCPConnection -State Listen 核對監聽埠。用 dumpcap -i <介面編號> -f "tcp and host 127.0.0.1" -w <受限目錄內檔名>.pcapng，涵蓋換埠。先錄無操作基線。
3. 每輪還原同一測試狀態，分別停在啟動、錯誤登入、成功登入、列表、選角、進圖、完成載入。失敗組只改一個輸入。各次記 UTC 時間、操作、方向、埠、TCP 序號、服務日誌事件與畫面結果。
4. Ctrl+C 停止。Wireshark 按 tcp.stream 分組，Follow TCP Stream 分方向以 Raw 保存重組位元組。保留原始時序，排除重傳，遇缺口標示不完整。以串流偏移對應時間，跨讀取累積，長度與多幀邊界須在多輪成立。原始資料僅限隔離環境，剔除登入、工作階段與個資後只輸出摘要。
5. 成功與失敗差分、角色數差分均可重現後，才為該雜湊新增 IPcCodec 與去識別測試，先驗收到列表，選角和地圖分開驗收。
