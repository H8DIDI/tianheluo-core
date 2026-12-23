# 天正图转普通图（AutoCAD，proxy-explode）

| 功能 | 做什么 | 批处理写法 |
|---|---|---|
| 看看有多少 | 数一数图里的天正对象和代理对象，按种类列出来。 | `do=list` |
| 转当前图 | 天正的墙、门窗、标注、轴号等变成普通的线、文字、图块。能撤销。 | `do=here` |
| 转一批图 | 一次转很多张，默认存到新文件夹，原图不动。发给没装天正的单位很方便。 | `do=many` |

## 批处理
`THLRUN proxy-explode?do=list;参数=值`。没写的参数用默认值，参数名在 `Plugin.cs` 的 `Define()` 里。要在图上点选对象的功能不能这样跑。

## 参数方案
每个功能都能把参数存成方案，换项目一键换回。文件在 `文档\KaifaTools\参数方案\CAD\proxy-explode`，可以拷给同事。

## 已知限制
- 试用：计算部分有离线测试（tests/AcadToolTest），窗口在离线环境里截图看过，**选对象、画图还没在真实 AutoCAD 里跑过**。
- 图里没保存代理图形的，要先装天正插件再转，插件会列出来。
- 转完不能再用天正编辑。
- 出问题请把 `%AppData%\Tianheluo\AutoCAD\logs\proxy-explode.log` 发回来。

来源与许可见 [SOURCE.md](SOURCE.md)。
