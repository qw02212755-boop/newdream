# 開發協作規範

- 所有文件使用繁體中文。先檢查工作目錄，保留既有變更及提交紀錄。
- 每項工作建立獨立分支，透過 Pull Request 提交。未經使用者確認不得合併至 main，禁止強制推送改寫歷史。
- 依遊戲模組組織各層。Domain 僅依賴 Core，Application 依賴 Domain，EF Core 與 SQLite 留在 Infrastructure。Admin 負責組裝與呈現。
- 遊戲設定採資料驅動方式。新增規則時補上正常與邊界案例，測試不得依賴玩家資料。
- 在根目錄執行 dotnet build 和 dotnet test。變更後台時另依 README 驗證首頁。
- 提交前檢查 git diff --cached 和 git status。不得提交密碼、金鑰、玩家存檔、資料庫實例、編譯產物或大型遊戲素材。
- 變更進度及功能時同步更新 PROGRESS.md 與 CHANGELOG.md。

## 跨版本研究與自訂規則

- 底層計算公式優先研究早期台灣 PC 原版（`PC_TW_ORIGINAL`）。依[公式規範](docs/research/PC_FORMULAS.md)分開管理 PC 與手機版，禁止將手機版公式直接套用至核心。
- 擴充內容涵蓋所有已知版本，包含已停運的歷史版本。依[版本清單](docs/research/VERSION_REGISTRY.md)使用可擴充的字串代碼，不得限制為固定 Enum。
- 每個版本獨立保留來源、網址、驗證日期與素材及程式碼授權狀態。按[來源分類](docs/research/DATA_SOURCES.md)區分官方資訊、程式實作、玩家實測、社群整理、推測、自訂及未確認。同名不代表相容，不得捏造缺失公式或數值。
- 只用公開資訊研究玩法與機制，不複製受保護的遊戲素材。研究紀錄留在 `docs/research/`，與正式內容分離。依[驗證流程](docs/research/VERIFICATION_STATUS.md)另案審查採用決定。
- 保留 WloEngine 自訂規則。主角未轉職每級 5 點、轉職後每級 5 點，轉職本身不加點。寵物每級 1 點。五項基礎能力 STR、CON、INT、WIS、AGI 各自上限為 1000 點，後續須支援逐項自訂調整。研究結果不得自行覆寫這些規則。

## PC 客戶端與玩法適配

- 主要遊玩平台固定為 PC，優先支援 Windows。客戶端以 Godot .NET 為開發方向，現階段不開發 Android 或 iOS 客戶端。
- 以鍵盤及滑鼠為主要操作方式，採用傳統 PC MMORPG 介面設計。
- 客戶端架構須預留多開、視窗化、解析度調整及低資源模式。
- 全版本資料僅供內容及玩法研究。運算公式優先以早期台灣 PC 原版為研究基準。引入手機版新增內容時，須重新適配 PC 的鍵盤與滑鼠操作、介面及計算規則。
