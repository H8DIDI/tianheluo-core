# 宿主多版本冒烟测试：用 THL-Setup.exe 静默安装到 2018~2026，然后逐个打开 Revit，等 startup.log 出现本次的「启动成功 / 启动失败」，再关掉。
# 用法（在普通 PowerShell 里跑，不要在 Revit 开着的时候跑）：
#   & C:\KAIFA\thl\host\tests\revit\host_years_smoke.ps1 [-Years 2018,2019] [-NoInstall] [-TimeoutSec 300]
# 首次加载未签名的加载项，Revit 会弹「安全 - 未签名的加载项」：请手动点「总是载入」，脚本会一直等。
param([string[]]$Years = @("2018","2019","2020","2021","2022","2023","2024","2025","2026"), [switch]$NoInstall, [int]$TimeoutSec = 420)
$ErrorActionPreference = "Stop"
$setup = Join-Path $PSScriptRoot "..\..\..\dist\THL-Setup.exe"
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { Write-Host "Revit 正在运行，请先关闭。" -ForegroundColor Yellow; exit 2 }
if (-not $NoInstall) {
    Write-Host "安装到 Revit $($Years -join ', ') ..."
    $p = Start-Process -FilePath $setup -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NOCLOSEAPPLICATIONS", ("/YEARS=" + ($Years -join ",")) -Wait -PassThru
    if ($p.ExitCode -ne 0) { Write-Host "安装失败，见 $env:TEMP\thl-install.log" -ForegroundColor Red; exit 1 }
    Get-Content (Join-Path $env:TEMP "thl-install.log") -Tail 20
}
$results = @()
foreach ($y in $Years) {
    $exe = "C:\Program Files\Autodesk\Revit $y\Revit.exe"
    if (-not (Test-Path $exe)) { $results += [pscustomobject]@{Year=$y; Result="未安装 Revit"; Detail=""}; continue }
    $root = if ($y -eq "2026") { Join-Path $env:APPDATA "Tianheluo" } else { Join-Path $env:APPDATA "Tianheluo\Revit$y" }
    $log = Join-Path $root "logs\startup.log"
    $before = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
    Write-Host ""
    Write-Host "=== Revit $y：启动中（弹出加载项安全提示请点「总是载入」）..." -ForegroundColor Cyan
    $proc = Start-Process -FilePath $exe -PassThru
    $t0 = Get-Date; $res = "超时"; $detail = ""
    while (((Get-Date) - $t0).TotalSeconds -lt $TimeoutSec) {
        Start-Sleep -Seconds 3
        if ($proc.HasExited) { $res = "Revit 自己退出了"; break }
        if (Test-Path $log) {
            $fs = [IO.File]::Open($log, "Open", "Read", "ReadWrite")
            try { $fs.Seek($before, "Begin") | Out-Null; $new = (New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)).ReadToEnd() } finally { $fs.Dispose() }
            if ($new -match "启动成功[^\r\n]*") { $res = "成功"; $detail = $Matches[0]; break }
            if ($new -match "启动失败") { $res = "失败"; $detail = $new.Trim(); break }
        }
    }
    $secs = [int]((Get-Date) - $t0).TotalSeconds
    Write-Host ("  {0}（{1} 秒） {2}" -f $res, $secs, $detail) -ForegroundColor ($(if ($res -eq "成功") { "Green" } else { "Red" }))
    $results += [pscustomobject]@{Year=$y; Result=$res; Detail=$detail}
    if (-not $proc.HasExited) { Start-Sleep -Seconds 5; Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 5 }
}
Write-Host ""
Write-Host "==== 汇总 ====" -ForegroundColor Cyan
$results | Format-Table -AutoSize | Out-String -Width 300 | Write-Host
$out = Join-Path $PSScriptRoot "host_years_smoke_result.txt"
$results | Format-Table -AutoSize | Out-String -Width 300 | Set-Content -LiteralPath $out -Encoding UTF8
Write-Host "结果已写到 $out"
