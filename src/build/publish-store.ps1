# 通过 Microsoft Store Developer CLI（msstore）提交 .msixupload 到微软商店。
#
# 一次性配置（免费）见 docs/1.开发.md「发布到微软商店」。凭据只从环境变量读取，不入仓库/脚本：
#   MSSTORE_TENANT_ID / MSSTORE_SELLER_ID / MSSTORE_CLIENT_ID / MSSTORE_CLIENT_SECRET
# 本机已用 msstore reconfigure 配置过时可省略环境变量（凭据存 Windows 凭据管理器）。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File publish-store.ps1                 # 提交并 commit 到认证
#   powershell -ExecutionPolicy Bypass -File publish-store.ps1 -NoCommit       # 只上传建草稿，不提交认证
#   powershell -ExecutionPolicy Bypass -File publish-store.ps1 -Package <path>
param(
    [string]$Package,
    [switch]$NoCommit
)
$ErrorActionPreference = "Stop"

$ProductId = "9MWTG433JV6B"

# ---- 1. 定位要上传的包 ----
if (-not $Package) {
    $distDir = Join-Path $PSScriptRoot "store-dist"
    $latest = Get-ChildItem $distDir -Filter "*.msixupload" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $latest) { Write-Host "未找到商店包，请先运行 compile-store.ps1。"; exit 1 }
    $Package = $latest.FullName
}
if (-not (Test-Path $Package)) { Write-Host "商店包不存在: $Package"; exit 1 }
$Package = (Resolve-Path $Package).Path
if ([IO.Path]::GetExtension($Package) -ne ".msixupload") { Write-Host "只接受 .msixupload: $Package"; exit 1 }

# ---- 2. 定位 msstore CLI ----
$cmd = Get-Command msstore -ErrorAction SilentlyContinue
$msstore = if ($cmd) { $cmd.Source } else { Join-Path $env:LOCALAPPDATA "Microsoft\WindowsApps\msstore.exe" }
if (-not (Test-Path $msstore)) {
    Write-Host "未找到 msstore CLI，请先安装：winget install --id 9P53PC5S0PHJ --source msstore"
    exit 1
}

# ---- 3. 凭据：优先环境变量，其次已保存配置 ----
function Get-StoreEnv([string]$name) {
    # 当前进程 → 用户级 → 系统级；用户在本会话之后 setx 的用户环境变量也能读到
    $v = [Environment]::GetEnvironmentVariable($name)
    if (-not $v) { $v = [Environment]::GetEnvironmentVariable($name, "User") }
    if (-not $v) { $v = [Environment]::GetEnvironmentVariable($name, "Machine") }
    return $v
}
$tenant = Get-StoreEnv "MSSTORE_TENANT_ID"
$seller = Get-StoreEnv "MSSTORE_SELLER_ID"
$client = Get-StoreEnv "MSSTORE_CLIENT_ID"
$secret = Get-StoreEnv "MSSTORE_CLIENT_SECRET"
# Store 安装的 msstore 是 MSIX 打包应用，settings.json 会被重定向到 Packages\<family>\LocalCache\Local 下
$settingsCandidates = @((Join-Path $env:LOCALAPPDATA "Microsoft\MSStore.CLI\settings.json"))
$settingsCandidates += Get-ChildItem (Join-Path $env:LOCALAPPDATA "Packages") -Directory -Filter "Microsoft.MicrosoftStoreCLI_*" -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName "LocalCache\Local\Microsoft\MSStore.CLI\settings.json" }
$settings = $settingsCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($settings) {
    $saved = Get-Content -Raw $settings | ConvertFrom-Json
    if (-not ($saved.TenantId -and $saved.ClientId -and $saved.SellerId)) { $settings = $null }
}
if ($tenant -and $seller -and $client -and $secret) {
    & $msstore reconfigure --tenantId $tenant --sellerId $seller --clientId $client --clientSecret $secret
    if ($LASTEXITCODE -ne 0) { Write-Host "msstore 凭据配置/校验失败，终止。"; exit 1 }
} elseif ($settings) {
    Write-Host "使用已保存的 msstore 凭据（$settings）。"
} else {
    Write-Host "未配置商店 API 凭据：请设置环境变量 MSSTORE_TENANT_ID/MSSTORE_SELLER_ID/MSSTORE_CLIENT_ID/MSSTORE_CLIENT_SECRET，或先运行 msstore reconfigure。"
    exit 1
}

# ---- 4. 上传并提交（-rp 清掉旧包，提交里只保留本次这个包）----
$pubArgs = @("publish", $Package, "-id", $ProductId, "-rp")
if ($NoCommit) { $pubArgs += "-nc" }
Write-Host ("提交商店包: {0}（AppId {1}{2}）" -f $Package, $ProductId, $(if ($NoCommit) { "，仅草稿不提交认证" } else { "" }))
& $msstore @pubArgs
if ($LASTEXITCODE -ne 0) { Write-Host ("msstore publish 失败（退出码 {0}）。" -f $LASTEXITCODE); exit 1 }
Write-Host ("完成。Partner Center 提交页: https://partner.microsoft.com/dashboard/products/{0}/submissions" -f $ProductId)
