#!/usr/bin/env bash
# WloEngine 本機測試服一鍵啟動（Linux / macOS）
# 建置 → 啟動遊戲伺服器與管理後台 → 建立示範帳號 → 印出連線資訊。
# 按 Ctrl+C 同時停止兩個服務。資料保存在 .local/wlo-local.db，重啟不遺失。
set -euo pipefail
cd "$(dirname "$0")/.."

if ! command -v dotnet >/dev/null 2>&1; then
  echo "找不到 dotnet，請先安裝 .NET 10 SDK：https://dotnet.microsoft.com/download" >&2
  exit 1
fi

mkdir -p .local
export ConnectionStrings__Game="Data Source=$PWD/.local/wlo-local.db"
# 本機測試用管理員，僅供本機；對外開放前務必改密碼並移除示範帳號。
export Admin__Username="${Admin__Username:-admin}"
export Admin__Password="${Admin__Password:-admin-password-123}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"

echo "建置中…"
dotnet build WloEngine.slnx --nologo -v q

dotnet src/WloEngine.Server/bin/Debug/net10.0/WloEngine.Server.dll \
  --urls http://127.0.0.1:5081 > .local/server.log 2>&1 &
SERVER_PID=$!
(cd src/WloEngine.Admin && dotnet bin/Debug/net10.0/WloEngine.Admin.dll \
  --urls http://127.0.0.1:5080 > "$OLDPWD/.local/admin.log" 2>&1) &
ADMIN_PID=$!

cleanup() {
  echo
  echo "停止本機測試服…"
  kill "$SERVER_PID" "$ADMIN_PID" 2>/dev/null || true
}
trap cleanup EXIT INT TERM

echo "等待伺服器啟動…"
for _ in $(seq 1 30); do
  curl -sf -m 2 http://127.0.0.1:5081/health >/dev/null && break
  sleep 1
done
curl -sf -m 2 http://127.0.0.1:5081/health >/dev/null || {
  echo "遊戲伺服器啟動失敗，請看 .local/server.log" >&2; exit 1; }

# 示範玩家帳號（已存在時忽略錯誤）
curl -s -X POST http://127.0.0.1:5081/auth/register \
  -H 'Content-Type: application/json' \
  -d '{"username":"hero","password":"hero-password-123"}' >/dev/null || true

cat <<EOF

WloEngine 本機測試服已啟動
  遊戲伺服器：http://127.0.0.1:5081
  管理後台：  http://127.0.0.1:5080 （帳號 $Admin__Username / 密碼 $Admin__Password）
  示範玩家：  hero / hero-password-123
  資料庫：    .local/wlo-local.db
  日誌：      .local/server.log、.local/admin.log

下一步：用 Godot 4.8 .NET 版開啟 client/WloEngine.Client.Godot/ 並執行，
以 hero 登入即可移動（WASD）、遇敵（E）、攻擊（空白鍵）。
按 Ctrl+C 停止伺服器。
EOF

wait "$SERVER_PID" "$ADMIN_PID"
