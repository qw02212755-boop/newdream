# 持久化與帳號驗證

## 資料表

| 資料表 | 用途 |
| --- | --- |
| `Accounts` | 帳號、PBKDF2 密碼雜湊、角色（Player / Admin） |
| `Sessions` | 工作階段權杖的 SHA-256 雜湊與到期時間，不保存明文權杖 |
| `CharacterProfiles` | 角色歸屬帳號與名稱 |
| `Inventories` | 背包快照 JSON 與版本（樂觀並行） |
| `Quests` | 任務狀態、進度與版本 |
| `Battles` | 戰鬥完整快照、擁有帳號與版本 |
| `IdempotencyRecords` | 冪等請求紀錄，防重送重複寫入 |

遷移：`20261216030000_PersistenceAuth`。Admin 與 Server 啟動時都會執行遷移。

## 帳號與工作階段

- 註冊：`POST /auth/register`，帳號 3 至 32 個英文字母、數字、底線或連字號，密碼至少 8 個字元。
- 登入：`POST /auth/login`，回傳工作階段權杖，效期 7 天。
- 驗證：REST 使用 `Authorization: Bearer <token>`；SignalR 連線使用 `access_token` 查詢參數。
- 登出：`POST /auth/logout`，刪除工作階段。
- 密碼以 PBKDF2-HMAC-SHA256（210,000 次迭代、隨機鹽）雜湊；帳號不存在與密碼錯誤回傳相同訊息。

## 權限邊界

- GameHub 與角色、背包、戰鬥端點都要求登入。
- 角色與戰鬥操作檢查所有權，不屬於該帳號時回傳不存在或拒絕。
- 管理後台要求 Admin 角色登入（Cookie），並保留本機 loopback 限制作為第二層防護。
- 管理員帳號由環境設定建立，不寫死密碼：

```bash
Admin__Username=admin Admin__Password='請換成強密碼' \
  dotnet run --project src/WloEngine.Admin --urls http://127.0.0.1:5080
```

帳號已存在時保留原密碼與角色，不覆寫。

## 並行與冪等

- 背包與戰鬥保存時檢查預期版本，衝突擲出並行例外，呼叫端重新同步後再試。
- 背包與任務保存接受冪等鍵；相同請求重送不重複寫入。
- 戰鬥快照含隨機子串流與待結算指令，伺服器重啟後可還原同一場戰鬥。

## 尚未包含

- 電子郵件驗證、密碼重設與雙因素驗證
- 登入速率限制與帳號鎖定（對外開放前必須補上）
- 角色成長實例與 CharacterProfiles 的正式銜接
- 地圖位置持久化與興趣範圍同步
