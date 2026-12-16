# 原版 PC Client 與伺服器架構

[WLRO 實證](../research/WLRO.md)已核對原版候選檔案與 PC16，取得 44,302 個可逆文字欄位及 1,119 個事件區段。版號與原版登入仍待驗證。以下缺少執行檔的描述屬 #22 當時狀態。

主線沿用《飄流幻境》原版 Windows PC Client。保留 [Godot 骨架與歷史評估](GODOT_ARCHIVE.md)，停止擴充。既有 REST、SignalR、ProtocolInfo 及 GameHub 僅供管理或自訂測試。

| 驗收層次 | 本次結果 |
| --- | --- |
| 既有遊戲模組 | 保留能力、公式、成長、角色快照、背包、裝備與技能試算。主角入職前後每級 5 點，寵物 1 點，五項各 1000 點。正式入職與人寵轉生仍阻擋 |
| 原版封包 | 只建立版本轉接接口，尚無已確認的原版編解碼器或可用監聽設定 |
| 合成輸入 | Synthetic/WT1 經回環 TCP 驗證登入失敗、成功、角色列表及歸屬檢查。選角後明確停止於地圖未支援 |
| 原版實機 | 未啟動、未連線，沒有任何實機通過階段。第一個阻擋是缺少執行檔，尚無可定位的失敗封包 |

## 目標身分與缺件

任務附件、共享掛載及輸入目錄僅找到 PC16 資料集。附件 WloEngine_PC_Source_Files.zip 共 9,439,380 bytes，SHA-256 為 `bc1e5177c2dbd6366181c423310bd5d9bb171c20e29b18acb5a7f886849e6a2b`。內有 [16 份資料檔](../research/PC16_SOURCES.csv) 及 manifest.json。此雜湊限於壓縮檔。

| 項目 | 證據狀態 |
| --- | --- |
| 遊戲主程式與啟動器 | 均未提供。檔名、大小、SHA-256、版本資訊逐項 Unknown |
| 地區、語系、版號、發布來源 | Unknown。沒有證據指定 1183、WLRI 或港澳 M |
| PC16 與目標安裝關係 | Unknown。需要同一安裝清單比對，不依檔名、字串或大小認定 |
| 目標協定 | Unknown。傳輸方式、連接埠、交握、分段、長度計算、位元組序、文字編碼、加解密或混淆、欄位、命令順序、錯誤碼與斷線語意都沒有實機證據 |

下一輪需取得有權使用的同套完整安裝（主程式、啟動器、必要 DLL、資料檔、版本與更新清單）、地區和語系、可合法指定本機服務的設定、可運行該版本的 Windows 測試機。原始安裝請放在 Git 以外，例如 `/workspace/shared/wlo-input/client/`。不要提供真實帳密、權杖或含私人資訊的設定。

在隔離本機環境記錄各檔名、大小、完整 SHA-256、來源與服務端提交。使用拋棄式測試帳號，依序記錄啟動、建立連線、登入拒絕與成功、空與非空列表、選角及載圖。每階段保留經遮蔽的方向、順序、長度、畫面結果、最後成功與首個失敗位置。未遮蔽封包、執行檔及素材不得提交。實機紀錄另標 RuntimeCaptured，只有畫面與服務端紀錄能相互核對時才標 RuntimeVerified。

## 轉接界線

`IPcCodec` 負責單一版本的分段、解碼及回應。每條連線獨立使用 `PcGateway` 與 `PcLogin`。登入沿用 AuthService，列表與選角沿用 ICharacterProfileStore。選角再次檢查工作階段、列表及帳號歸屬。工作階段憑證只在服務端使用，正常斷線、截斷、逾時與錯誤都走登出清理。沒有另建玩家資料表，未寫入地圖狀態。

以下狀態和錯誤名稱是 WloEngine 內部定義。未取得目標版本證據前，不自動猜測格式或切換到合成協定。

| 當前階段 | 輸入及結果 |
| --- | --- |
| Connected | 登入成功回 SignedIn，進入 Authenticated。失敗回 LoginFailed 並關閉。未登入列表或選角回 LoginRequired |
| Authenticated | 要求列表回 Characters，進入 Roster。跳過列表選角回 InvalidOrder |
| Roster | 可重取列表。未列出或非本人角色回 NotOwned。有效選角進入 MapPending |
| MapPending | 回 MapUnsupported 並關閉，尚無原版載圖封包 |
| 任意階段 | 未知合成命令回 Unknown 並關閉。錯誤格式、長度越界、非法 UTF-8、截斷直接關閉。每一輪讀寫及處理限 30 秒 |

## 僅供本機的 Synthetic/WT1

測試提交 `5aa72dd2f1e717de668351ddd7a305344f0f663d`。新增 11 項測試，全套 260 項通過。用以下命令在暫存 SQLite 執行包含 TCP 回環的自動測試。

```bash
dotnet test --filter FullyQualifiedName~PcLoginTests
```

另以獨立程序驗證。服務預設關閉，只綁定 IPv4 回環，一次一條連線。僅使用專用測試資料庫與臨時帳號，WT1 沒有加密。測試結束後關閉服務。

```bash
SyntheticLogin__Enabled=true SyntheticLogin__Port=5188 \
ConnectionStrings__Game="Data Source=$(mktemp -d)/local.db" \
dotnet run --project src/WloEngine.Server --urls http://127.0.0.1:5187
```

在 5187 的本機測試 API 註冊臨時帳號、建立角色並登出。再向 5188 發送下表合成封包。實測得到 LoginFailed、LoginRequired、SignedIn、Characters、NotOwned、MapUnsupported，查驗角色名稱及識別碼一致。日誌未出現測試帳號、密碼或 API 權杖。服務不記錄原始封包。

雙向標頭為 ASCII WT 加兩位元組小端有效負載長度，不含標頭，允許 1 至 4096 bytes。請求為二進位，回應負載為 UTF-8 JSON，包含 Result 和 Characters。

| 合成測例 | 十六進位或產生方式 |
| --- | --- |
| 登入 | 01、單位元組帳號長度、帳號及剩餘密碼位元組。嚴格 UTF-8，使用隨機測試密碼 |
| 列表 | 57 54 01 00 02 |
| 選角 | 57 54 11 00 03 接 16 bytes 大端 GUID，取自本機列表 |
| 黏包及逐位元組拆包 | 57 54 01 00 02 57 54 01 00 FF，第二個命令未知 |
| 截斷、超長 | 57 54 02 00 03、57 54 01 10 |

## Wonderland-Gonline 比較

以下僅為第三方程式實作證據，固定於 [d961385](https://github.com/DangoKnight/Wonderland-Gonline/tree/d961385b2636f399501f627ee1c2000c6d9b8ba9)。目標 Client 身分未知，無法判定相容。沒有使用該專案的玩法、原始碼或資產。

- [README](https://github.com/DangoKnight/Wonderland-Gonline/blob/d961385b2636f399501f627ee1c2000c6d9b8ba9/README.md#L29-L39) 說明 Go 移植客戶端依賴 WLRI 安裝資料。[連線文件](https://github.com/DangoKnight/Wonderland-Gonline/blob/d961385b2636f399501f627ee1c2000c6d9b8ba9/docs/CONNECTION_PROTOCOL.md) 另有 GLON 協商，不能直接套用到目標。
- [封包讀寫](https://github.com/DangoKnight/Wonderland-Gonline/blob/d961385b2636f399501f627ee1c2000c6d9b8ba9/internal/protocol/packet.go#L14-L58) 使用 TCP、四位元組頭、小端長度及 XOR 混淆。字串讀取採單位元組長度，不能據此認定目標文字編碼。
- [登入及選角](https://github.com/DangoKnight/Wonderland-Gonline/blob/d961385b2636f399501f627ee1c2000c6d9b8ba9/internal/server/server.go#L326-L445) 依帳號組合角色紀錄，再送選角準備訊息，以槽位選角。[角色紀錄](https://github.com/DangoKnight/Wonderland-Gonline/blob/d961385b2636f399501f627ee1c2000c6d9b8ba9/internal/game/character.go#L140-L157) 包含外觀、生命魔力、轉生、職業及裝備。WT1 僅投影識別碼、名稱及等級。不能從相同編號推斷欄位相容。
- 上游標示 [GPLv3](https://github.com/DangoKnight/Wonderland-Gonline/blob/d961385b2636f399501f627ee1c2000c6d9b8ba9/LICENSE)。本庫未見授權檔，未確認散布安排。任何移植前須先確認相容授權、來源聲明及對應原始碼提供義務，遊戲資產授權另行處理。
