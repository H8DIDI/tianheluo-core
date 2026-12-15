# 只把新编的 THL.Egg.exe 覆盖到已安装的各年份宿主里（宿主 DLL 不动）。游戏开着会被占用，先关掉彩蛋窗口。
$src = Join-Path $PSScriptRoot "..\..\THL.Egg\bin\Release\net472\THL.Egg.exe"
foreach ($y in 2018..2026) {
    $d = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$y\THL"
    if (Test-Path (Join-Path $d "THL.Host.dll")) {
        try { Copy-Item -LiteralPath $src -Destination $d -Force; Write-Host "Revit $y : 已更新" -ForegroundColor Green }
        catch { Write-Host "Revit $y : 失败 $($_.Exception.Message)" -ForegroundColor Red }
    }
}
