# WloEngine 本機測試服一鍵啟動（Windows PowerShell）
# 建置 → 啟動遊戲伺服器與管理後台 → 建立示範帳號 → 印出連線資訊。
# 按 Ctrl+C 同時停止兩個服務。資料保存在 .local\wlo-local.db，重啟不遺失。
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Error "找不到 dotnet，請先安裝 .NET 10 SDK：https://dotnet.microsoft.com/download"
}

New-Item -ItemType Directory -Force .local | Out-Null
$env:ConnectionStrings__Game = "Data Source=$PWD\.local\wlo-local.db"
# 本機測試用管理員，僅供本機；對外開放前務必改密碼並移除示範帳號。
if (-not $env:Admin__Username) { $env:Admin__Username = "admin" }
if (-not $env:Admin__Password) { $env:Admin__Password = "admin-password-123" }
if (-not $env:ASPNETCORE_ENVIRONMENT) { $env:ASPNETCORE_ENVIRONMENT = "Development" }

Write-Host "建置中…"
dotnet build WloEngine.slnx --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Error "建置失敗" }

$server = Start-Process dotnet -PassThru -NoNewWindow `
    -ArgumentList "src/WloEngine.Server/bin/Debug/net10.0/WloEngine.Server.dll", "--urls", "http://127.0.0.1:5081" `
    -RedirectStandardOutput ".local/server.log" -RedirectStandardError ".local/server.err.log"
$admin = Start-Process dotnet -PassThru -NoNewWindow `
    -WorkingDirectory "src/WloEngine.Admin" `
    -ArgumentList "bin/Debug/net10.0/WloEngine.Admin.dll", "--urls", "http://127.0.0.1:5080" `
    -RedirectStandardOutput "$PWD/.local/admin.log" -RedirectStandardError "$PWD/.local/admin.err.log"

try {
    Write-Host "等待伺服器啟動…"
    $ready = $false
    foreach ($i in 1..30) {
        try {
            Invoke-RestMethod "http://127.0.0.1:5081/health" -TimeoutSec 2 | Out-Null
            $ready = $true; break
        } catch { Start-Sleep 1 }
    }
    if (-not $ready) { Write-Error "遊戲伺服器啟動失敗，請看 .local/server.log" }

    # 示範玩家帳號（已存在時忽略錯誤）
    try {
        Invoke-RestMethod -Method Post "http://127.0.0.1:5081/auth/register" `
            -ContentType "application/json" `
            -Body '{"username":"hero","password":"hero-password-123"}' | Out-Null
    } catch { }

    Write-Host @"

WloEngine 本機測試服已啟動
  遊戲伺服器：http://127.0.0.1:5081
  管理後台：  http://127.0.0.1:5080 （帳號 $env:Admin__Username / 密碼 $env:Admin__Password）
  示範玩家：  hero / hero-password-123
  資料庫：    .local\wlo-local.db
  日誌：      .local\server.log、.local\admin.log

下一步：用 Godot 4.8 .NET 版開啟 client/WloEngine.Client.Godot/ 並執行，
以 hero 登入即可移動（WASD）、遇敵（E）、攻擊（空白鍵）。
按 Ctrl+C 停止伺服器。
"@
    Wait-Process -Id $server.Id, $admin.Id
}
finally {
    Write-Host "停止本機測試服…"
    Stop-Process -Id $server.Id, $admin.Id -ErrorAction SilentlyContinue
}
