# 图片转线（AutoCAD，image-trace）

| 功能 | 做什么 | 批处理写法 |
|---|---|---|
| 图片描成线 | 扫描图、手绘、标志、照片变成多段线。线稿选「中心线」，标志、色块选「外轮廓」。预览用缩小的图，实际更细。 | `do=trace` |
| 从图表取数 | 图里插了曲线图、性能曲线的图片时用：先点两个已知坐标的点，再沿曲线点，得到数据表。 | `do=pts` |

## 批处理
`THLRUN image-trace?do=trace;参数=值`。没写的参数用默认值，参数名在 `Plugin.cs` 的 `Define()` 里。要在图上点选对象的功能不能这样跑。

## 参数方案
每个功能都能把参数存成方案，换项目一键换回。文件在 `文档\KaifaTools\参数方案\CAD\image-trace`，可以拷给同事。

## 已知限制
- 试用：计算部分有离线测试（tests/AcadToolTest），窗口在离线环境里截图看过，**选对象、画图还没在真实 AutoCAD 里跑过**。
- 只描形状，不识别文字和尺寸。
- 照片这类灰度渐变的图效果一般。
- 出问题请把 `%AppData%\Tianheluo\AutoCAD\logs\image-trace.log` 发回来。

来源与许可见 [SOURCE.md](SOURCE.md)。
