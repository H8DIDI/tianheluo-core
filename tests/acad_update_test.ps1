# AutoCAD 宿主的安装、更新、退回测试（Windows PowerShell 5.1，不需要 AutoCAD）。
# 用法：powershell -File tests\acad_update_test.ps1 -Site <fetch_site.py 准备的目录>。先跑过 tools/pack_acad.py --host-only 和 dotnet build tests/AcadHostTest。
param([Parameter(Mandatory)][string]$Site, [string]$Work = (Join-Path $env:TEMP "thl-acad-test"))
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$Site = (Resolve-Path $Site).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path $Work) { Remove-Item $Work -Recurse -Force }
New-Item -ItemType Directory -Force $Work | Out-Null
$newVer = (Get-Content "$Site\hostacad.json" -Raw -Encoding UTF8 | ConvertFrom-Json).version
$script:failed = 0
function Check($ok, $what) { if ($ok) { Write-Host "  通过  $what" } else { Write-Host "  失败  $what"; $script:failed++ } }
function VersionOf($bundle) {
    $v = @("net48", "net8") | ForEach-Object { [System.Reflection.AssemblyName]::GetAssemblyName("$bundle\Contents\$_\THL.Acad.dll").Version.ToString(3) } | Select-Object -Unique
    return ($v -join "/")
}
function Extract($ver, $dir) { [System.IO.Compression.ZipFile]::ExtractToDirectory("$Site\dl\acad\THL-Acad-Host_$ver.zip", $dir) }
function WaitFor([scriptblock]$cond, $sec = 60) { for ($i = 0; $i -lt $sec * 2; $i++) { if (& $cond) { return $true }; Start-Sleep -Milliseconds 500 }; return $false }
function Leftover($apps, $kind) { @(Get-ChildItem $apps -Directory -Filter "THL.bundle.$kind-*").Count }

# ---- 1. 线上发布过的真 0.1.0 → 新版 → 再退回 0.1.0，两种 .NET 各走一遍
foreach ($fx in @(@("net48", "net48"), @("net8", "net8.0-windows"))) {
    Write-Host "真实的 0.1.0 更新到 $newVer（$($fx[0])）"
    $exe = "$root\tests\AcadHostTest\bin\Release\$($fx[1])\AcadHostTest.exe"
    $env:THL_HOME = "$Work\$($fx[0])\中文 用户\Tianheluo\AutoCAD"      # 用户名带中文和空格也要能更新
    $apps = "$Work\$($fx[0])\中文 用户\Autodesk\ApplicationPlugins"
    $bundle = "$apps\THL.bundle"
    New-Item -ItemType Directory -Force $apps, "$env:THL_HOME\plugins\keep" | Out-Null
    Set-Content "$env:THL_HOME\plugins\keep\plugin.json" "{}"
    Extract "0.1.0" $bundle
    Check ((VersionOf $bundle) -eq "0.1.0") "装的是 0.1.0"
    & $exe stage $bundle "$Site\hostacad.json"
    Check ($LASTEXITCODE -eq 0) "旧宿主自己下载并启动更新"
    $log = "$env:THL_HOME\logs\update.log"
    Check (WaitFor { (Test-Path $log) -and (Get-Content $log -Raw -Encoding UTF8) -match "已更新到 v$newVer" }) "关闭后自动装好"
    Check ((VersionOf $bundle) -eq $newVer) "现在是 $(VersionOf $bundle)"
    Check (@(Compare-Object (Get-ChildItem "$bundle" -Recurse -File -Name) (Get-ChildItem "$root\dist-acad\THL.bundle" -Recurse -File -Name)).Count -eq 0) "文件和发布包一致，没有旧文件残留"
    Check (Test-Path "$env:THL_HOME\plugins\keep\plugin.json") "已装插件没动"
    & $exe rollback $bundle
    Check ($LASTEXITCODE -eq 0) "新宿主安排退回"
    Check (WaitFor { (Get-Content $log -Raw -Encoding UTF8) -match "已更新到 v0\.1\.0" }) "关闭后自动退回"
    Check ((VersionOf $bundle) -eq "0.1.0") "退回后是 $(VersionOf $bundle)"
    Get-Content $log -Encoding UTF8 | ForEach-Object { Write-Host "        $_" }
}
Remove-Item Env:THL_HOME

# ---- 2. 更新脚本遇到问题时，原来的宿主必须原样留着
Write-Host "更新失败的各种情况"
$apps = "$Work\fail\ApplicationPlugins"; $bundle = "$apps\THL.bundle"
Extract "0.1.0" $bundle
function Apply($staging, $version, $more = @()) {
    $a = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$root\THL.Acad\apply-update-acad.ps1`"", "-RevitPid", "999999", "-Staging", "`"$staging`"", "-Target", "`"$bundle`"",
           "-Version", $version, "-Log", "`"$Work\fail\update.log`"", "-Pending", "`"$Work\fail\pending.json`"") + $more
    return (Start-Process powershell.exe -ArgumentList $a -Wait -PassThru -WindowStyle Hidden).ExitCode
}
$st = "$Work\fail\staging"
Extract $newVer $st
Remove-Item "$st\Contents\net8\THL.Acad.dll"
Check ((Apply $st $newVer) -eq 1 -and (VersionOf $bundle) -eq "0.1.0") "更新包缺文件：不更新"
Remove-Item $st -Recurse -Force; Extract $newVer $st
Check ((Apply $st "9.9.9") -eq 1 -and (VersionOf $bundle) -eq "0.1.0") "版本对不上：不更新"
$lock = [System.IO.File]::Open("$bundle\Contents\net8\THL.Acad.dll", "Open", "Read", "Read")
$code = Apply $st $newVer @("-RetrySeconds", "3")
$lock.Dispose()
Check ($code -eq 1 -and (VersionOf $bundle) -eq "0.1.0" -and (Test-Path $st)) "文件被另一个 AutoCAD 占用：不更新，暂存留着下次再装"
Check ((Leftover $apps "new") -eq 0 -and (Leftover $apps "old") -eq 0) "没有留下半成品"
for ($i = 1; $i -le 4; $i++) { if (-not (Test-Path $st)) { Extract $newVer $st }; $code = Apply $st $newVer; Start-Sleep -Milliseconds 1100 }
Check ($code -eq 0 -and (VersionOf $bundle) -eq $newVer -and (Leftover $apps "old") -eq 2) "解除占用后能更新，备份只留 2 份"

# ---- 3. 第一次安装用的压缩包：按用户的做法双击 .bat
Write-Host "安装包"
$setup = "$Work\安装 包"
[System.IO.Compression.ZipFile]::ExtractToDirectory("$root\dist-acad\THL-AutoCAD-Setup.zip", $setup)
$savedAppData = $env:APPDATA
$env:APPDATA = "$Work\setup 数据"
$bundle = "$env:APPDATA\Autodesk\ApplicationPlugins\THL.bundle"; $apps = Split-Path $bundle
function Bat($name) { $p = Start-Process cmd.exe -ArgumentList "/c", "`"`"$setup\$name`" < nul`"" -Wait -PassThru -WindowStyle Hidden; return $p.ExitCode }
try {
    Bat "双击安装.bat" | Out-Null
    Check ((Test-Path $bundle) -and (VersionOf $bundle) -eq $newVer) "全新安装"
    Remove-Item $bundle -Recurse -Force; Extract "0.1.0" $bundle
    Bat "双击安装.bat" | Out-Null
    Check ((VersionOf $bundle) -eq $newVer -and (Leftover $apps "old") -eq 1) "覆盖安装 0.1.0，留了备份"
    Bat "退回上一版.bat" | Out-Null
    Check ((VersionOf $bundle) -eq "0.1.0" -and (Leftover $apps "undo") -eq 0) "退回上一版"
    New-Item -ItemType Directory -Force "$env:APPDATA\Tianheluo\AutoCAD\plugins\keep" | Out-Null
    Bat "卸载.bat" | Out-Null
    Check (-not (Test-Path $bundle) -and (Test-Path "$env:APPDATA\Tianheluo\AutoCAD\plugins\keep")) "卸载，已装插件保留"
} finally { $env:APPDATA = $savedAppData }

if ($script:failed) { Write-Host "$($script:failed) 项失败"; exit 1 }
Write-Host "全部通过"
exit 0
