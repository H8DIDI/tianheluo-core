# 填充图案和线型（AutoCAD，hatch-art）

| 功能 | 做什么 | 批处理写法 |
|---|---|---|
| 做填充图案 | 砖、人字拼、六边形这些按真实尺寸做成 CAD 填充图案，直接填。 | `do=pat` |
| 用图上的线做图案 | 选一个重复单元里的直线，点单元左下角和右上角，做成填充图案。 | `do=take` |
| 带字的线型 | 做 ──GAS──GAS── 这种线型，还能把选中的线直接换过去。 | `do=lt` |
| 分形图案 | 雪花、龙形、分形树这类，也能自己写规则。 | `do=fr` |
| 冰裂纹 | 随机碎拼石、冰裂纹窗花。 | `do=ice` |
| 函数曲线 | 写算式画曲线，能用 sin cos tan sqrt abs ln exp pi。 | `do=fx` |

## 批处理
`THLRUN hatch-art?do=pat;参数=值`。没写的参数用默认值，参数名在 `Plugin.cs` 的 `Define()` 里。要在图上点选对象的功能不能这样跑。

## 参数方案
每个功能都能把参数存成方案，换项目一键换回。文件在 `文档\KaifaTools\参数方案\CAD\hatch-art`，可以拷给同事。

## 已知限制
- 试用：计算部分有离线测试（tests/AcadToolTest），窗口在离线环境里截图看过，**选对象、画图还没在真实 AutoCAD 里跑过**。
- 图案存在本机的 CAD 支持文件夹，换电脑要重新做一次；已经画好的填充不受影响。
- 出问题请把 `%AppData%\Tianheluo\AutoCAD\logs\hatch-art.log` 发回来。

来源与许可见 [SOURCE.md](SOURCE.md)。
