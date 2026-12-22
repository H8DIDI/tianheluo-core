# 天河落 THL · AutoCAD 宿主安装脚本（AutoCAD 2018 及以上；一份 THL.bundle 同时含 2018~2024 用的 net48 和 2025+ 用的 net8）。
# 用法：powershell -ExecutionPolicy Bypass -File install-acad.ps1 [-Bundle <THL.bundle 目录>] [-Plugins <放 .thlp 的目录>] [-Uninstall] [-Rollback]
# 装到当前用户：%AppData%\Autodesk\ApplicationPlugins\THL.bundle（AutoCAD 启动时自动加载，不用 NETLOAD，不改 AutoCAD 的任何设置）。
# 插件装到 %AppData%\Tianheluo\AutoCAD\plugins\<id>。AutoCAD 开着时宿主 DLL 被占用：先关掉 AutoCAD。
param(
    [string]$Bundle = (Join-Path $PSScriptRoot "THL.bundle"),
    [string]$Plugins = "",
    [switch]$Uninstall,
    [switch]$Rollback,      # 换回上一次更新 / 安装之前的宿主
    [switch]$Force          # AutoCAD 开着也装（宿主还没被加载时文件没被占用；已加载的话复制会失败）
)
$ErrorActionPreference = "Stop"
$apps = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins"
$target = Join-Path $apps "THL.bundle"
$data = Join-Path $env:APPDATA "Tianheluo\AutoCAD"
if (-not $Force -and (Get-Process -Name acad -ErrorAction SilentlyContinue)) { Write-Host "AutoCAD 正在运行，请先关闭再安装。" -ForegroundColor Yellow; exit 2 }
if ($Uninstall) {
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    Write-Host "已卸载天河落 AutoCAD 宿主（已装插件和设置保留在 $data）。"
    exit 0
}
$ts = Get-Date -Format "yyyyMMdd-HHmmss"
if ($Rollback) {
    $bak = Get-ChildItem -LiteralPath $apps -Directory -Filter "THL.bundle.old-*" -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName "PackageContents.xml") } | Sort-Object Name -Descending | Select-Object -First 1
    if (-not $bak) { Write-Host "没有可以恢复的旧版本。" -ForegroundColor Yellow; exit 3 }
    $away = Join-Path $apps ("THL.bundle.undo-" + $ts)
    if (Test-Path -LiteralPath $target) { [System.IO.Directory]::Move($target, $away) }
    try { [System.IO.Directory]::Move($bak.FullName, $target) }
    catch { if (Test-Path -LiteralPath $away) { [System.IO.Directory]::Move($away, $target) }; throw }
    if (Test-Path -LiteralPath $away) { Remove-Item -LiteralPath $away -Recurse -Force }
    # 已下载、还没装的更新不要在下次关闭 AutoCAD 时又装上
    Remove-Item -LiteralPath (Join-Path $data "updates\pending.json") -Force -ErrorAction SilentlyContinue
    Write-Host "已换回上一版宿主，已装插件和设置不变。"
    exit 0
}
if (-not (Test-Path -LiteralPath (Join-Path $Bundle "PackageContents.xml"))) { throw "找不到 $Bundle\PackageContents.xml" }
New-Item -ItemType Directory -Force -Path $apps | Out-Null
# 先复制到旁边，再改名换上；旧版改名留作备份，换不上就放回去
$new = $target + ".new-" + $ts
$old = $target + ".old-" + $ts
Copy-Item -LiteralPath $Bundle -Destination $new -Recurse -Force
# 从网上下载的 zip 解压出来的 DLL 带「来自网络」标记，AutoCAD 2018~2024 会拒绝加载：去掉标记
Get-ChildItem -LiteralPath $new -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
$had = Test-Path -LiteralPath $target
try {
    if ($had) { [System.IO.Directory]::Move($target, $old) }
    [System.IO.Directory]::Move($new, $target)
} catch {
    if ($had -and -not (Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $old)) { [System.IO.Directory]::Move($old, $target) }
    Remove-Item -LiteralPath $new -Recurse -Force -ErrorAction SilentlyContinue
    throw "没有装上，原来的版本没有动。请确认 AutoCAD 已全部关闭：$($_.Exception.Message)"
}
Get-ChildItem -LiteralPath $apps -Directory -Filter "THL.bundle.old-*" | Sort-Object Name -Descending | Select-Object -Skip 2 |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host "宿主已装到 $target"
if ($Plugins -and (Test-Path -LiteralPath $Plugins)) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($p in Get-ChildItem -LiteralPath $Plugins -Filter *.thlp | Sort-Object Name) {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($p.FullName)
        try {
            $mf = $zip.GetEntry("plugin.json")
            $sr = New-Object System.IO.StreamReader($mf.Open(), [System.Text.Encoding]::UTF8)
            $m = $sr.ReadToEnd() | ConvertFrom-Json; $sr.Close()
        } finally { $zip.Dispose() }
        if (-not $m.acad) { continue }   # 不是 AutoCAD 插件
        $dir = Join-Path $data ("plugins\" + $m.id)
        if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
        [System.IO.Compression.ZipFile]::ExtractToDirectory($p.FullName, $dir)
        Get-ChildItem -LiteralPath $dir -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
        Write-Host ("插件 {0} v{1} 已装到 {2}" -f $m.id, $m.version, $dir)
    }
}
# AutoCAD 年份检测（只是提示）
$found = @()
foreach ($k in Get-ChildItem "HKLM:\SOFTWARE\Autodesk\AutoCAD" -ErrorAction SilentlyContinue) { $found += $k.PSChildName }
Write-Host ("本机 AutoCAD 版本（R 号）：" + ($found -join ", ") + "。下次启动 AutoCAD 会出现「天河落」选项卡（命令 THL 打开插件中心）。")
