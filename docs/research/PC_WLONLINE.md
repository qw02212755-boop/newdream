# WLOnline Windows 樣本 8d9f5ee0 靜態研究

2026-12-16。main 1ffaf815 已合併 #21（技能 Phase 1.7）。Phase 1.8 僅有骨架，原版方向的 #22 cbe19d06 另有 PcGateway、IPcCodec、PcLogin 及 WT1 回環測試。本次依該分支延續。正式數值、帳號、角色、背包及資料庫結構不變。

## 樣本與再現

使用者稱「1183」。兩個 EXE 均未讀得可用 FileVersion。繁中 Big5、台灣與香港更新站、中文分流支持繁中發行環境，無法確定地區限定、官方原始性或安裝包版號。PC16 ZIP SHA-256 與 [PC16 報告](PC16_REPORT.md) 相同，16 個檔案各自符合 ZIP manifest。該 ZIP 僅含資料及清單，不能證明與此安裝同版。以完整雜湊對照 [PC16](PC16_SOURCES.csv)，僅 Formula.dat 相符。另 15 筆含不同版本及備份，獨立記錄於 comparison，勿以覆蓋方式合併。

從庫根目錄使用 Node 24 和 .NET 10。請指定兩個尚不存在、位於客戶端和 Git 以外的輸出目錄。僅對已確認不含私人資料的安裝目錄使用。盤點先排除 info、Photo、mer、Download、Thumbs.db 和非清單根檔。文字結果限本機研究。

~~~powershell
node scripts/pc-snapshot/inventory.cjs $ClientPath $InventoryOut
dotnet run --project scripts/pc-snapshot -- $ClientPath $RecordsOut
dotnet build
dotnet test --no-build
~~~

inventory 為相對路徑、位元組數、完整 SHA-256 和檔頭類型（未知時使用副檔名）。headers 為 data 開頭 32 bytes，comparison 為逐檔對照，traffic、entries、floats 為候選引用、事件索引和係數。均有 CSV 及 JSON。另八份 EvidenceReport JSON 含欄位、解析狀態與位移。原始 bytes 留在來源檔，使用 SHA-256、Offset、Length 重取。所有位置十進位零起算，區間右開。

### 客戶端架構（靜態）

共 4,026 檔、3,485,404,230 bytes，排除 351 個 info 紀錄及 4 個縮圖快取後清單 3,671 筆。四個 PE 都為 x86。CODE、BSS、Delphi 及 VCL 表單字串支持 Delphi 架構。

|檔案|SHA-256|依據|
|---|---|---|
|Main.exe|5fe4578f9bce4e9ce2b00ae26b0b2c054298c0829bc045605e7a81efc460e0ff|WinHTTP、WinExec、unzip、index2.html、alogin.exe 指向更新與啟動|
|aLogin.exe|8d9f5ee0a964d05e90c27dbd0237fa265dd696a9c4578daf57adf56b565098f8|遊戲主體。TFightManage、TTradeManage、地圖資料、DelphiX、DirectDraw、聲音與網路|
|ijl15.dll|334aa12f7dee453d1c6cb1b661a3bb3494d3e4cc9c2ff3f9002064c78404e43a|Intel JPEG 1.5.4.36，aLogin 匯入 ijlInit、ijlRead、ijlFree、ijlErrorStr|
|rodraw2.dll|7546fb1db2ba6a1c135bca8b376144dedf85087247dd447eb04a36359208533a|16 個匯出含透明混合、裁切、TGA，兩 EXE 均未見直接匯入，實際使用未知|

PackagesVersion_z.dat 有 151 行 ZIP 名稱、十進位數及 64 位十六進位字串，未取得 ZIP 核實。web0.DAT 四站中的 21、5000 不能當遊戲埠。index2.html 引用外部腳本，未載入。Sinfo 為 WindowScreen、Complexities、FullMemory，Finfo 為 60、ON，isp1 為 0，MsgSkin 為 1，語意未經動態驗證。

jma 約 1.82 GB，106 對 ja/jx 同名檔及 4 個 JXAN，見 .jmp 名稱。pic 約 1.34 GB，23 BMG、6 JMG 可見內部 BMP/JPG 名稱。menu 含 default、white，Skins.Flst 引用的 greenNet 目錄未見。sty 有 737 個 sty 和一個 AVI。sound 和 voice 共 1,308 WAV，wav0153 的 fmt 區塊位於 622，前有 bext。另有 ANI 游標、TWN/JPC 字型、合約和熱鍵文字。資源內容未移植。

## 資料欄位（靜態與程式驗證）

[逐檔來源](../../scripts/pc-snapshot/snapshot.csv) 限定八個雜湊。工具直接編譯既有 PcEvidence 程式碼。沿用 PC16 的 ReadStrings、ReadBlocks。第零段全零但有一個標記，未作 ID。下表 L/E 為相對位置，n = u8[L]，檢查零填充，將 [E−n,E) 反序後嚴格 CP950 往返。PhysicalIndex 只作定位，GameId 留空。Conflict 保留定位且不補字。

|檔案|段長|標記位置=值|L/E|可逆欄位|衝突|
|---|---:|---|---|---:|---:|
|Item.Dat|451|114=9|0/15、146/401|12986|2|
|Npc.Dat|138|38=12|0/11|4739|71|
|Skill.dat|148|21=11|0/21、66/97|1788|0|
|Talk.dat|292|0=3|2/257|17742|0|
|Mark.dat|553|258=4|0/255、261/516|4356|0|
|SceneData.Dat|131|0=4|2/23|1144|0|

- Formula.dat 偏移 1+8i，i=0…19，IEEE754 float64 LE，前四值 2、1.4、1、0.6。與[外部觀察](PC_FORMULA_SAMPLE_001.md)吻合。其他位元組及執行規則未定。
- eve.Emg 在 +8 讀 i32LE 共 1109 筆，+12 起步幅 10，相對 +0、+2 為 u16LE A/B，+4 i32LE 檔案位置，+8 u16LE 長度。首例 10000、10000、11102、928。A 唯一，B 有 1036 種，73 筆 A≠B。B 重現於區段首，連續邊界及尾表 2+2750×24 通過。場景與 NPC 關聯未知。
- Item +16 u16LE 候選為 ((值 XOR 0xEFC3)−9) mod 65536。6494 個相異值。TrafficSetting.txt（UTF-8）首組 13 個十進位交通 ID 僅 7 個命中且名稱與註解相符。例如文字偏移 212 的 48044 對應 Item 偏移 2623934。六筆未命中，僅標 Hypothesis，未成為正式對照。其餘數值、事件與技能規則未知。

## 網路證據（aLogin.exe 檔案偏移）

SERVER.INI 以 Big5 列五組六筆位址，沒有顯式埠。引用位置 3834960。WSOCK32 匯入名稱 connect 6094192、send 6094084、recv 6094092、htons 6094156。非阻塞元件 ClientSocket1 的 Port 6513477 後為 Delphi int16 0x190E，即 6414，僅設計預設。ClientSocket3 的 Port 6513305 為 0。兩者用途與執行時埠待測。

|方向與位置|判讀|限制|
|---|---|---|
|伺服器至 ClientSocket1，OnRead 6513563、方法表 1312588、程式 1341092|1341151 帶入 AD，1341161 呼叫 1321280 逐 byte XOR，結果累加至接收緩衝|僅此方向有完整框架依據|
|1341206 起，常數 1341568|解碼後 +0 為 F4 44，+2 u16LE 承載長度 N（1024928 第一 byte 加第二 byte 左移 8），+4 為 N bytes|原始線上前兩 byte 推導為 59 E9，尚無封包觀測|
|1341305 至 1341416|比較可用長度減 4，足夠才取出並移除 N+4，交給 1389824|離線解析遇錯即停止，零長度不接受|
|送出候選 1391025、1391032、1391057|參數 AD、逐 byte XOR 函式 1321468、呼叫 525480|未確認完整送出頭、方向對稱性或訊息配置|
|ClientSocket3Read 1407104、1407235|至少三 bytes，前兩 bytes 用 1024928 讀數，另取第三 byte|未將此路徑套用第一條框架|

[第三方對照](../modules/CLIENT_SERVER.md) 固定 DangoKnight/Wonderland-Gonline d961385b2636f399501f627ee1c2000c6d9b8ba9。WLRI 與本版身分未匹配。internal/protocol/packet.go 的 framing 與上述接收路徑相符，connection.go 的 GLON 協商在目標未見同名字串。internal/assets/items_native.go 和 eve.go 僅用於檢查候選。internal/server/server.go 326–445、internal/game/character.go 140–157 的列表和槽位不能直接套用。GPLv3，未移植第三方程式或公式。

## 驗證邊界與本機實測計畫

- 程式已實作 PcClientReceive，僅離線讀取伺服器往客戶端的重組串流。合成測試包含拆分、多框、截斷、取消、錯標頭與空長度。沒有將讀取次數當訊息數。
- 既有 WT1 測試路徑為 Connected → Authenticated → Roster → MapPending，使用 AuthService 和 ICharacterProfileStore。登入拒絕、未授權、錯序及未知訊息依既有合成規則處理。原版的登入、列表、選角、進圖之訊息編號、字串編碼、欄位與先後均未知。未註冊原版 codec 或發送假成功。
- 封包觀測與原版實測均為零。三份本機參考 EXE 均為 e0e4ba70c2c71a903a9fa15650022b31443aa268c9408076668b1900e87d864c，與目標不同。本機 Play-WLO.cmd 轉交 WLO.ps1，未證實目標適用。缺可驗證的相符本機服、隔離設定、拋棄式帳號及雙向樣本。未啟動未知程式或連線到外部站台。
1. 在無外網的 Windows VM 做快照，僅使用乾淨副本、獨立空白測試資料庫及已核實的本機伺服器。記錄雙方雜湊及版本。先確認副本的所有服務與更新目的地限制為 loopback，無法確認即停止。
2. 同步時鐘，服務端僅記錄 UTC、連線代號、方向、長度及狀態。Wireshark 選 Npcap Loopback Adapter，擷取篩選器 tcp and host 127.0.0.1，首次不限定埠。每輪獨立擷取，按 PID 與兩端埠核對。原始檔只存 VM 受限暫存區。
3. 依次進行啟動、登入失敗、登入成功、空列表、有角色列表、選角、進圖、載入完成。每輪回復基線，只變更一項。記錄畫面、時間、方向及服務端結果，第一個不一致處停止。
4. 對每條 tcp.stream 使用 Follow TCP Stream，按方向各自選 Raw 儲存，檢查缺段及重傳。保留 TCP 序號到時間和串流位移的索引，確認無缺口後才用 ReadAsync 逐框讀取已辨認的 Socket1 下行。不要混入其他方向、連線或 Socket3。
5. 對登入及憑證內容整段排除，僅匯出遮蔽後的欄位、順序與證據。未遮蔽資料不出 VM，完成後銷毀暫存。只有畫面與日誌吻合才標實機通過。先確認登入與列表，再考慮選角和地圖。
