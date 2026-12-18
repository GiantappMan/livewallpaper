# 一键构建微软商店上传包：前端 -> MSBuild Client.App（StoreUpload）-> .msixupload
#
# 产出未签名的 .msixupload（商店会自动重签），上传 Partner Center 或交给 publish-store.ps1 提交。
# 与 compile.ps1 共用同一份前端与客户端产物；每步校验退出码与产物完整性，失败立即非零退出。
# 商店规则：包版本四段、第四段必须为 0；csproj <Version> 用正式版 x.y.z，manifest 用 x.y.z.0。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File compile-store.ps1
#   powershell -ExecutionPolicy Bypass -File compile-store.ps1 -SkipFrontend
param([switch]$SkipFrontend)

$ErrorActionPreference = "Stop"

function DeletePath([String]$path) {
    if (Test-Path $path) {
        Remove-Item -path $path -Recurse -Force
        Write-Host ("delete path {0}..." -f $path)
    }
}

$clientRoot = Join-Path $PSScriptRoot "..\giantapp-wallpaper-client"

# ---- 1. 前端（静态导出 -> Client/Assets/UI）----
if (-not $SkipFrontend) {
    Set-Location (Join-Path $PSScriptRoot "..\giantapp-wallpaper-ui-3_0")
    pnpm i
    if ($LASTEXITCODE -ne 0) { Write-Host "前端依赖安装失败，终止打包。"; exit 1 }
    pnpm run build:client
    if ($LASTEXITCODE -ne 0) { Write-Host "前端构建失败，终止打包。"; exit 1 }
}
$uiDir = Join-Path $clientRoot "Client\Assets\UI"
if (-not (Test-Path (Join-Path $uiDir "zh.html")) -or -not (Test-Path (Join-Path $uiDir "_next"))) {
    Write-Host "前端产物不完整（缺 zh.html 或 _next），终止打包。"; exit 1
}

# ---- 2. mpv 播放器（目录被 gitignore，缺失时自动下载）----
& "$PSScriptRoot\download-mpv.ps1"
if ($LASTEXITCODE -ne 0) { Write-Host "mpv 下载失败，商店包将缺少视频播放器，终止打包。"; exit 1 }
if (-not (Test-Path (Join-Path $clientRoot "WallpaperCore\Assets\Players\Mpv\mpv.exe")) -or
    -not (Test-Path (Join-Path $clientRoot "WallpaperCore\Assets\Players\Mpv\vulkan-1.dll"))) {
    Write-Host "缺少 mpv.exe 或 vulkan-1.dll，终止打包。"; exit 1
}

# ---- 3. 版本校验（商店规则：四段版本号、第四段为 0、不接受预发布后缀）----
$csprojPath = Join-Path $clientRoot "Client\Client.csproj"
$semver = (Select-String -Path $csprojPath -Pattern '<Version>([^<]+)</Version>' | Select-Object -First 1).Matches[0].Groups[1].Value
if (-not $semver) { Write-Host "无法从 Client.csproj 读取 <Version>，终止。"; exit 1 }
if ($semver -match "-") {
    Write-Host ("商店包不接受预发布版本号（{0}），提交前请先把 csproj <Version> 定为正式版 x.y.z。" -f $semver)
    exit 1
}
$manifestPath = Join-Path $clientRoot "Client.App\Package.appxmanifest"
[xml]$manifest = Get-Content -Raw -Encoding UTF8 $manifestPath
$identity = $manifest.Package.Identity
$storeVersion = $identity.Version
if ($storeVersion -ne "$semver.0") {
    Write-Host ("版本不一致：Client.csproj={0}，Package.appxmanifest={1}（商店要求 {0}.0）。" -f $semver, $storeVersion); exit 1
}
if ($identity.Name -ne "24765mscoder.3" -or $identity.Publisher -ne "CN=49BC8659-1B4C-4520-B1FB-ED98CFA366C4") {
    Write-Host ("Package.appxmanifest 的 Identity 与商店应用（{0}）不匹配，终止。" -f $identity.Name); exit 1
}

# ---- 4. 清理旧输出，确保前端与 mpv 重新拷入 ----
DeletePath (Join-Path $clientRoot "Client.App\AppPackages")
DeletePath (Join-Path $clientRoot "Client.App\bin\x64\Release")
DeletePath (Join-Path $clientRoot "Client.App\obj\x64\Release")
DeletePath (Join-Path $clientRoot "Client\bin\x64\Release")
DeletePath (Join-Path $clientRoot "WallpaperCore\bin\x64\Release")

# ---- 5. MSBuild（Visual Studio 的 Windows 应用打包工具链）----
$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { Write-Host "找不到 vswhere.exe（需要安装 Visual Studio 2022，含 Windows 应用打包项目）。"; exit 1 }
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if (-not $msbuild -or -not (Test-Path $msbuild)) { Write-Host "找不到 MSBuild.exe，终止。"; exit 1 }

$wapproj = Join-Path $clientRoot "Client.App\Client.App.wapproj"
& $msbuild $wapproj -restore "-p:Configuration=Release" "-p:Platform=x64" "-p:UapAppxPackageBuildMode=StoreUpload" "-p:AppxBundle=Always" "-p:AppxPackageSigningEnabled=false" -v:minimal
if ($LASTEXITCODE -ne 0) { Write-Host "MSBuild 构建商店包失败，终止。"; exit 1 }

# ---- 6. 定位并校验产物（版本、Identity、前端 _next、mpv）----
$appPackages = Join-Path $clientRoot "Client.App\AppPackages"
$upload = Get-ChildItem $appPackages -Recurse -Filter "*.msixupload" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $upload) { Write-Host "未找到 .msixupload 产物，终止。"; exit 1 }
if ($upload.Name -notlike ("Client.App_{0}_x64*.msixupload" -f $storeVersion)) {
    Write-Host ("产物文件名与版本不符：{0}（期望版本 {1}），终止。" -f $upload.Name, $storeVersion); exit 1
}
if ($upload.Length -lt 30MB) {
    Write-Host ("商店包体积异常（{0:N1} MB），终止。" -f ($upload.Length / 1MB)); exit 1
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("store-pkg-check-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
try {
    $uploadZip = [IO.Compression.ZipFile]::OpenRead($upload.FullName)
    try {
        $bundleEntry = $uploadZip.Entries | Where-Object { $_.Name -like "*.msixbundle" } | Select-Object -First 1
        if (-not $bundleEntry) { throw "上传包内缺少 .msixbundle" }
        $bundlePath = Join-Path $tmp "bundle.zip"
        [IO.Compression.ZipFileExtensions]::ExtractToFile($bundleEntry, $bundlePath, $true)
    } finally { $uploadZip.Dispose() }

    $bundleZip = [IO.Compression.ZipFile]::OpenRead($bundlePath)
    try {
        $innerEntry = $bundleZip.Entries | Where-Object { $_.Name -match "_x64\.msix$" } | Select-Object -First 1
        if (-not $innerEntry) { throw "bundle 内缺少 x64 主包" }
        $innerPath = Join-Path $tmp "inner.zip"
        [IO.Compression.ZipFileExtensions]::ExtractToFile($innerEntry, $innerPath, $true)
    } finally { $bundleZip.Dispose() }

    $innerZip = [IO.Compression.ZipFile]::OpenRead($innerPath)
    try {
        $names = @($innerZip.Entries | ForEach-Object { $_.FullName -replace '\\', '/' })
        foreach ($need in @("AppxManifest.xml", "Client/LiveWallpaper3.exe", "Client/Assets/UI/zh.html", "Client/Assets/Players/Mpv/mpv.exe", "Client/Assets/Players/Mpv/vulkan-1.dll")) {
            if ($names -notcontains $need) { throw "商店包缺少 $need" }
        }
        $nextCount = @($names | Where-Object { $_ -like "Client/Assets/UI/_next/*" }).Count
        if ($nextCount -eq 0) { throw "商店包缺少前端 _next 资源" }

        $manifestEntry = $innerZip.GetEntry("AppxManifest.xml")
        $reader = New-Object IO.StreamReader($manifestEntry.Open())
        try { [xml]$innerManifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $innerIdentity = $innerManifest.Package.Identity
        if ($innerIdentity.Version -ne $storeVersion) { throw "包内版本 $($innerIdentity.Version) 与期望 $storeVersion 不符" }
        if ($innerIdentity.Name -ne $identity.Name -or $innerIdentity.Publisher -ne $identity.Publisher) { throw "包内 Identity 与 manifest 不一致" }
        $deps = @($innerManifest.Package.Dependencies.PackageDependency | ForEach-Object { $_.Name })
        if ($deps -match "\.Debug\.") { throw ("Release 包引用了 Debug 框架依赖: {0}" -f ($deps -join ", ")) }
    } finally { $innerZip.Dispose() }
} catch {
    Write-Host ("商店包校验失败：{0}" -f $_.Exception.Message); exit 1
} finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}

# ---- 7. 归档到 store-dist（gitignore）----
$distDir = Join-Path $PSScriptRoot "store-dist"
DeletePath $distDir
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
$outFile = Join-Path $distDir $upload.Name
Copy-Item $upload.FullName $outFile
$hash = (Get-FileHash $outFile -Algorithm SHA256).Hash.ToLower()

Write-Host ("商店包构建完成: {0}" -f $outFile)
Write-Host ("版本: {0} / 大小: {1:N1} MB / SHA256: {2}" -f $storeVersion, ((Get-Item $outFile).Length / 1MB), $hash)
