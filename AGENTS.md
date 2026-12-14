# 開發協作規範

- 所有文件使用繁體中文。先檢查工作目錄，保留既有變更及提交紀錄。
- 每項工作建立獨立分支，透過 Pull Request 提交。未經使用者確認不得合併至 main，禁止強制推送改寫歷史。
- 依遊戲模組組織各層。Domain 僅依賴 Core，Application 依賴 Domain，EF Core 與 SQLite 留在 Infrastructure。Admin 負責組裝與呈現。
- 遊戲設定採資料驅動方式。新增規則時補上正常與邊界案例，測試不得依賴玩家資料。
- 在根目錄執行 dotnet build 和 dotnet test。變更後台時另依 README 驗證首頁。
- 提交前檢查 git diff --cached 和 git status。不得提交密碼、金鑰、玩家存檔、資料庫實例、編譯產物或大型遊戲素材。
- 變更進度及功能時同步更新 PROGRESS.md 與 CHANGELOG.md。
