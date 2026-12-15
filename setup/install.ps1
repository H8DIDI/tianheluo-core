# 天河落 THL 安装脚本（Windows PowerShell 5.1 / 7 都可运行）。文件必须是 UTF-8 带 BOM。
# 支持 Revit 2018 ~ 2026：2018~2024 用 .NET Framework 版（net472）；2025 / 2026 按 Revit 实际用的 .NET 选 net8 或 net10
# （两个年份都是 .0~.4 = .NET 8，.5 起 = .NET 10）。
# 机器上装了哪几个就装哪几个；都没检测到就问用户。
param(
    [int]$RevitMinor = -1,          # 测试用：强制指定 Revit 2025 / 2026 的小版本号
    [string]$AppData = $env:APPDATA, # 测试用：改变安装目标
    [string]$Years = "",            # 测试用：强制指定要装的版本，如 "2018,2020,2026"
    [switch]$SkipRevitCheck          # 测试用：跳过「Revit 正在运行」检查
)
$ErrorActionPreference = "Stop"
$log = Join-Path $env:TEMP "thl-install.log"
function Log($m) { try { Add-Content -LiteralPath $log -Value ("[{0}] {1}" -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $m) -Encoding UTF8 } catch {} }
function Say($m, $c = "White") { Write-Host $m -ForegroundColor $c; Log $m }

function Find-Revit([string]$year) {
    # 1) 注册表（跟装在哪个盘无关，最准）：卸载项里找 "Revit <year>" 的安装路径
    foreach ($root in @(
            "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")) {
        if (-not (Test-Path -LiteralPath $root)) { continue }
        foreach ($k in (Get-ChildItem -LiteralPath $root -ErrorAction SilentlyContinue)) {
            $name = $k.GetValue("DisplayName")
            if ($name -and $name -match "Revit.*\b$year\b") {
                $loc = $k.GetValue("InstallLocation")
                if ($loc) {
                    $exe = Join-Path $loc "Revit.exe"
                    if (Test-Path -LiteralPath $exe) { return $exe }
                }
            }
        }
    }
    # 2) Autodesk 自己的注册表键（有的版本把安装路径写在这里）
    foreach ($base in @("HKLM:\SOFTWARE\Autodesk\Revit", "HKLM:\SOFTWARE\WOW6432Node\Autodesk\Revit")) {
        if (-not (Test-Path -LiteralPath $base)) { continue }
        foreach ($k in (Get-ChildItem -LiteralPath $base -Recurse -ErrorAction SilentlyContinue)) {
            $loc = $k.GetValue("InstallationLocation")
            if ($loc -and (Test-Path -LiteralPath (Join-Path $loc "Revit.exe")) -and ($k.Name -match $year -or $loc -match "Revit $year")) {
                return (Join-Path $loc "Revit.exe")
            }
        }
    }
    # 3) 扫所有固定磁盘（C/D/E/… 都扫）的常见安装位置
    foreach ($d in [System.IO.DriveInfo]::GetDrives()) {
        if ($d.DriveType -ne [System.IO.DriveType]::Fixed -or -not $d.IsReady) { continue }
        foreach ($sub in @("Program Files\Autodesk\Revit $year\Revit.exe",
                "Program Files (x86)\Autodesk\Revit $year\Revit.exe",
                "Autodesk\Revit $year\Revit.exe")) {
            $exe = Join-Path $d.RootDirectory.FullName $sub
            if (Test-Path -LiteralPath $exe) { return $exe }
        }
    }
    return $null
}

$AllYears = @("2026", "2025", "2024", "2023", "2022", "2021", "2020", "2019", "2018")

# Revit 目录里的 *.runtimeconfig.json 写着它实际用的 .NET。返回 "net10" / "net8" / $null
function Get-RevitDotnet([string]$exe) {
    $dir = Split-Path -Parent $exe
    foreach ($n in @("AddInJournalEngine.runtimeconfig.json", "APIUIAPI.runtimeconfig.json", "AdApplicationFrame.runtimeconfig.json")) {
        $f = Join-Path $dir $n
        if (Test-Path -LiteralPath $f) {
            $t = Get-Content -LiteralPath $f -Raw
            if ($t -match '"net10') { return "net10" }
            if ($t -match '"net8') { return "net8" }
        }
    }
    return $null
}

function Install-Build([string]$build, [string]$year) {
    $src = Join-Path $PSScriptRoot $build
    if (-not (Test-Path -LiteralPath (Join-Path $src "THL\THL.Host.dll"))) { throw "安装包不完整：找不到 $src\THL\THL.Host.dll。请把整个压缩包完整解压后再运行。" }
    $dest = Join-Path $AppData "Autodesk\Revit\Addins\$year"
    Say "  Revit $year：安装 $build 版本到 $dest"
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    $thl = Join-Path $dest "THL"
    if (Test-Path -LiteralPath $thl) { Remove-Item -LiteralPath $thl -Recurse -Force }
    Copy-Item -LiteralPath (Join-Path $src "THL") -Destination $thl -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $src "THL.addin") -Destination (Join-Path $dest "THL.addin") -Force
    # 解除「来自网络」标记，避免被 Windows 拦截
    try { Get-ChildItem -LiteralPath $thl -Recurse -File | Unblock-File; Unblock-File -LiteralPath (Join-Path $dest "THL.addin") } catch { Log "Unblock 失败（可忽略）: $_" }
    foreach ($f in @("THL.Host.dll", "IronPython.dll", "lib\os.py")) {
        if (-not (Test-Path -LiteralPath (Join-Path $thl $f))) { throw "安装后自检失败（Revit $year）：缺少 $f" }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $dest "THL.addin"))) { throw "安装后自检失败（Revit $year）：缺少 THL.addin" }
}

try {
    Set-Content -LiteralPath $log -Value "" -Encoding UTF8
    Say ""
    Say "  天河落 THL —— Revit 插件宿主（支持 Revit 2018 ~ 2026）" Cyan
    Log "PowerShell $($PSVersionTable.PSVersion) | OS $([Environment]::OSVersion.VersionString) | 脚本目录 $PSScriptRoot"

    # 1) Revit 不能在运行
    if (-not $SkipRevitCheck -and (Get-Process -Name Revit -ErrorAction SilentlyContinue)) {
        Say "  [!] 检测到 Revit 正在运行，请先关闭 Revit，再重新运行安装。" Yellow
        exit 2
    }

    # 2) 要装哪几个版本
    $want = @()
    if ($Years) { $want = $Years.Split(",") | ForEach-Object { $_.Trim() } | Where-Object { $_ } }
    else {
        foreach ($y in $AllYears) { $p = Find-Revit $y; if ($p) { $want += $y; Log "检测到 Revit $y：$p" } }
    }
    if ($want.Count -eq 0) {
        Say "  没有自动检测到 Revit。请输入要安装的年份（2018 ~ 2026，多个用逗号隔开，如 2020,2026）：" Yellow
        $ans = (Read-Host "  年份").Trim()
        $want = $ans.Split(",， ") | ForEach-Object { $_.Trim() } | Where-Object { $_ }
        if ($want.Count -eq 0) { $want = @("2026") }
        Log "手动选择: $($want -join ',')"
    }

    foreach ($y in $want) {
        if ($AllYears -notcontains $y) { Say "  [!] 暂不支持 Revit $y，跳过。" Yellow; continue }
        if ([int]$y -le 2024) { Install-Build "net472" $y; continue }
        # Revit 2025 / 2026：.5 更新起用 .NET 10，.0 ~ .4 用 .NET 8。先看 Revit 自己的 runtimeconfig，再看小版本号
        $build = $null
        $exe = Find-Revit $y
        if ($RevitMinor -ge 0) { $build = if ($RevitMinor -ge 5) { "net10" } else { "net8" } }
        elseif ($exe) {
            $build = Get-RevitDotnet $exe
            if (-not $build) {
                try { $minor = [int]((Get-Item -LiteralPath $exe).VersionInfo.FileVersion.Split(".")[1]); $build = if ($minor -ge 5) { "net10" } else { "net8" } } catch { Log "读取版本失败: $_" }
            }
            Log "Revit $y FileVersion=$((Get-Item -LiteralPath $exe).VersionInfo.FileVersion) → $build"
        }
        if (-not $build) {
            Say "  请选择你的 Revit $y 版本：" Yellow
            Say "    1 = $y.5 及以上"
            Say "    2 = $y.0 ~ $y.4"
            $a2 = Read-Host "  请输入 1 或 2"
            $build = if ($a2.Trim() -eq "2") { "net8" } else { "net10" }
        }
        Install-Build $build $y
    }

    Say ""
    Say "  安装完成！" Green
    Say "  下一步：打开 Revit（$($want -join ' / ')），顶部会出现「天河落」选项卡。"
    Say "  首次打开时 Revit 会弹出加载项安全提示，请选「始终加载」。"
    Say ""
    Say "  如果 Revit 提示「无法运行外部应用程序」，请把这个文件发给供应商："
    Say "    Revit 2026：$env:APPDATA\Tianheluo\logs\startup.log"
    Say "    其它年份：$env:APPDATA\Tianheluo\Revit<年份>\logs\startup.log（如 Revit2020）"
    exit 0
}
catch {
    Say ""
    Say "  [!] 安装失败：$($_.Exception.Message)" Red
    Log ($_ | Out-String)
    Say "  详细记录：$log"
    exit 1
}
