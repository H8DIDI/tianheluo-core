# 彩蛋「像素空战」跨版本 API 测试：每个 Revit 版本打开一个自带示例模型 → 宿主见到 THL_EGG_AUTOTEST 自动进彩蛋 →
# 游戏按脚本打一局（BIT 自检 / 共享内存读模型 / ExternalEvent PING / 导弹击毁 / SELECT 回传选中），写 result.txt 后退出。
# 全程不保存模型（示例模型只读打开，测完直接结束 Revit 进程）。
# 用法（Revit 都关掉后，在普通 PowerShell 里跑）：
#   & C:\KAIFA\thl\host\tests\revit\egg_years_test.ps1 [-Years 2018,2026] [-Install] [-TimeoutSec 600]
param([string[]]$Years = @("2018","2019","2020","2021","2022","2023","2024","2025","2026"), [switch]$Install, [int]$TimeoutSec = 600)
$ErrorActionPreference = "Stop"
if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { Write-Host "Revit 正在运行，请先关闭。" -ForegroundColor Yellow; exit 2 }
if ($Install) {
    $setup = Join-Path $PSScriptRoot "..\..\..\dist\THL-Setup.exe"
    $p = Start-Process -FilePath $setup -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NOCLOSEAPPLICATIONS", ("/YEARS=" + ($Years -join ",")) -Wait -PassThru
    if ($p.ExitCode -ne 0) { Write-Host "安装失败，见 $env:TEMP\thl-install.log" -ForegroundColor Red; exit 1 }
    Write-Host "已安装到 Revit $($Years -join ', ')"
}
$outRoot = Join-Path $PSScriptRoot "_egg"
function Get-Sample([string]$y) {
    $n = [int]$y
    $cands = if ($n -ge 2024) { @("Snowdon Towers Sample Structural.rvt", "rac_basic_sample_project.rvt") } else { @("rac_basic_sample_project.rvt") }
    # 自己的 Samples 没有（2021）就用往前一年的（Revit 会临时升级，不保存）
    for ($k = $n; $k -ge 2018; $k--) {
        foreach ($c in $cands) { $f = "C:\Program Files\Autodesk\Revit $k\Samples\$c"; if (Test-Path -LiteralPath $f) { return $f } }
    }
    return $null
}
$results = @()
foreach ($y in $Years) {
    $exe = "C:\Program Files\Autodesk\Revit $y\Revit.exe"
    if (-not (Test-Path $exe)) { $results += [pscustomobject]@{Year=$y; Result="未安装 Revit"; Detail=""}; continue }
    $model = Get-Sample $y
    $dir = Join-Path $outRoot $y
    if (Test-Path $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    $res = Join-Path $dir "result.txt"
    Write-Host ""
    Write-Host "=== Revit $y：打开 $([IO.Path]::GetFileName($model)) ..." -ForegroundColor Cyan
    $env:THL_EGG_AUTOTEST = $outRoot
    $proc = Start-Process -FilePath $exe -ArgumentList ('"' + $model + '"') -PassThru
    Remove-Item Env:\THL_EGG_AUTOTEST
    $t0 = Get-Date; $state = "超时"; $detail = ""
    while (((Get-Date) - $t0).TotalSeconds -lt $TimeoutSec) {
        Start-Sleep -Seconds 3
        if ($proc.HasExited) { $state = "Revit 自己退出了"; break }
        if (Test-Path -LiteralPath $res) {
            $txt = Get-Content -LiteralPath $res -Encoding UTF8 -Raw
            if ($txt -match "RESULT (PASS|FAIL)") { $state = $Matches[1]; break }
        }
    }
    $secs = [int]((Get-Date) - $t0).TotalSeconds
    if (Test-Path -LiteralPath $res) { Get-Content -LiteralPath $res -Encoding UTF8 | ForEach-Object { Write-Host "  $_" } }
    $line = if (Test-Path -LiteralPath $res) { (Get-Content -LiteralPath $res -Encoding UTF8 | Select-String "^(PASS EXTERNAL|FAIL|WARN|击毁|PASS SELECT)" | ForEach-Object { $_.Line }) -join " / " } else { "" }
    Write-Host ("  => {0}（{1} 秒）" -f $state, $secs) -ForegroundColor ($(if ($state -eq "PASS") { "Green" } else { "Red" }))
    $results += [pscustomobject]@{Year=$y; Result=$state; Secs=$secs; Detail=$line}
    Start-Sleep -Seconds 3
    Get-Process -Name THL.Egg -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 5 }
}
Write-Host ""
Write-Host "==== 汇总 ====" -ForegroundColor Cyan
$tbl = $results | Format-Table -AutoSize -Wrap | Out-String -Width 400
Write-Host $tbl
$tbl | Set-Content -LiteralPath (Join-Path $outRoot "summary.txt") -Encoding UTF8
Write-Host "截图和报告在 $outRoot"
