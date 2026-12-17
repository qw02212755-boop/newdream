# AI 分工手冊

更新日期：2026-12-17

本手冊記錄使用者確認的 WloEngine 協作分工。所有參與者先讀根目錄 `AGENTS.md`，再依本手冊領取工作。

## 角色與責任

| 參與者 | 負責範圍 | 指定工作資料夾 | 分支前綴 |
|---|---|---|---|
| Codex | 戰鬥模擬器開發、自動化測試、資料匯出及檢查工具、CI | `tools/BattleSimulator/`、`tools/DataTools/`、`tests/`、`.github/workflows/` | `codex/` |
| Claude Duet | 光闇技能效果模組、交叉審查、進度管理 | `src/WloEngine.Domain/Skills/LightDark/`、`docs/coordination/` | `duet/` |
| Claude Code | 資料庫遷移、主程式整合、本機實測及修復 Bug | `src/WloEngine.Infrastructure/`、`src/WloEngine.Server/`、`src/WloEngine.Admin/`、`client/`、`scripts/` | `claude-code/` |
| Muse | 官方資料及情報蒐集 | `docs/research/` | `muse/` |
| 使用者 | 決定方向、驗收及批准合併 | 不適用 | 不適用 |

## 工作規則

1. 每個 AI 使用獨立分支，分支名稱使用上表前綴加任務名，例如 `codex/battle-simulator-phase1`。
2. 每個 AI 只修改指定工作資料夾內的檔案。需要修改範圍外檔案時，先在 GitHub Issue 或 PR 說明提出，取得使用者或協調者確認後再進行。
3. 禁止兩個以上 AI 同時修改相同檔案。開始工作前先確認沒有其他進行中的分支或 PR 正在修改同一檔案。
4. 禁止直接推送 `main`，禁止強制推送改寫歷史。
5. 共用介面須事先協調。共用介面包括但不限於 `src/WloEngine.Protocol/`、`src/WloEngine.Application/GameplayContracts.cs`、`src/WloEngine.Domain/Battle.cs` 及資料庫結構；變更前先開 Issue 說明介面、影響範圍與負責人，確認後才實作。
6. 完成後透過 Pull Request 交叉審查。PR 說明須包含：做了什麼、修改了哪些資料夾、玩家或使用者能看到什麼、測試指令與結果、尚未驗證事項。
7. 合併至 `main` 必須由使用者批准。任何 AI 不得自行合併自己的 PR。
8. 變更進度及功能時，依 `AGENTS.md` 同步更新 `PROGRESS.md` 與 `CHANGELOG.md`；若同時有多個 PR，這兩個檔案由最後合併者或協調者統一處理，避免衝突。
9. 不得提交密碼、金鑰、玩家存檔、資料庫實例、編譯產物或大型遊戲素材。

## 資料與授權界線

- Muse 的「官方資料及情報蒐集」僅限公開資訊研究：記錄來源網址、版本、驗證日期、來源分類與授權狀態，成果放在 `docs/research/`，與正式內容分離。
- 未取得授權前，不複製受保護的遊戲素材、官方資料、協定或他人程式碼到正式內容；研究結論須另案審查後才可採用，見 `docs/research/DATA_SOURCES.md` 與 `docs/research/VERIFICATION_STATUS.md`。
- 光闇技能效果模組以資料驅動、自訂規則先行；未驗證的官方數值不得寫成正式判定。

## 交叉審查安排

- Codex 的 PR：由 Claude Duet 審查邏輯與測試覆蓋，Claude Code 確認本機可建置執行。
- Claude Duet 的 PR：由 Codex 補自動化測試檢查，Claude Code 確認整合方式。
- Claude Code 的 PR：由 Claude Duet 審查，Codex 確認 CI 與測試結果。
- Muse 的研究 PR：由 Claude Duet 檢查來源分類與授權標記是否完整。
- 所有 PR 最終由使用者驗收並批准合併。

## 第一階段任務

- Codex：見 [Codex 第一階段任務](tasks/CODEX_PHASE1.md)。
- 其他參與者的第一階段任務由使用者確認方向後，依本手冊格式另行發布於 `docs/tasks/`。
