# 天河落 AutoCAD 宿主（THL.Acad）

AutoCAD 版的插件平台，对应 Revit 宿主 `THL.Host`。支持 AutoCAD 2018 及以上（含 Civil 3D 等基于 AutoCAD 的产品）。

## 目录

| 路径 | 内容 |
|---|---|
| `THL.Acad/` | 宿主：功能区（`RibbonPlan.cs` 排版、`RibbonUi.cs` 建按钮）、命令、热加载、随启动、自更新脚本、`PackageContents.xml` |
| `THL.Host/Store.cs` `Update.cs` `LauncherWindow.cs` `Icons.cs` `LogoGeometry.cs` `FuzzySearch.cs` 等 | 和 Revit 宿主**共用**（商店、.thlp 安装与 SHA256 校验、宿主自更新、插件中心窗口）。AutoCAD 的差异写在 `#if THL_ACAD` 里 |
| `plugins-acad/` | AutoCAD 插件；`Directory.Build.props` 统一两套目标，`_shared/AcadUtil.cs` 共用小工具 |
| `plugins-acad/dwg-slim/` | DWG 瘦身（算法直接编译 `dwgslim/Slim.cs`，和 Revit 导出后台的 THLSLIM 同一份） |
| `plugins-acad/dwg-underlay/` | 套图 |
| `plugins-acad/dwg-tidy/` | 出图美化：Revit 导出 DWG 规范化（缺字体→gbenor+gbcbig、线型周期按纸面重排、删重叠重复线、浅色加深、底图/场地淡显、可选随层/文字遮罩、PURGE）。规则表 `%AppData%\Tianheluo\AutoCAD\settings\dwg-tidy.txt`；`diag=<txt>` 只体检。参数 `current=1` / `files=a|b;outdir=` |
| `plugins-acad/acad-sheets/` | 图集管理（id `acad-sheets`；Revit 商店已有 `sheet-manager`，所以不用这个 id）：图框学习 → 外部参照图框 + 图签属性块、框选/命名视图建图纸、列表排序/编号/目录、批量 PDF。见下文 |
| `tools/pack_acad.py` | 编译 + 打包到 `dist-acad/`；`--host-only` 只打宿主，`--install` 装到本机 |
| `tools/release_acad_host.py` | 把发布好的宿主写进网站目录 |
| `setup/install-acad.ps1` | 安装 / 退回上一版 / 卸载脚本 |
| `tests/AcadHostTest/` `tests/acad_update_test.ps1` | 不用装 AutoCAD 的自动测试，见「测试」 |

## 版本跨度

| AutoCAD | R 号 | .NET | 用的程序集 |
|---|---|---|---|
| 2018 | R22.0 | Framework 4.8（2018 原生 4.6，4.8 向下兼容装了 4.8 的机器） | `Contents/net48/` |
| 2019 / 2020 | R23.0 / R23.1 | Framework 4.7–4.8 | `Contents/net48/` |
| 2021–2024 | R24.0–R24.3 | Framework 4.8 | `Contents/net48/` |
| 2025 / 2026 | R25.0 / R25.1 | .NET 8 | `Contents/net8/` |

net48 版按 NuGet `AutoCAD.NET 22.0.0`（= 2018 接口）编译，只编译不分发，往上兼容；net8 版按 NuGet `AutoCAD.NET 25.0.1`（= 2025 接口）编译。两套都不需要本机装 AutoCAD。
`PackageContents.xml` 用 `SeriesMin/SeriesMax` 让 AutoCAD 自己挑对应的 DLL。

> **0.1.0 只在 AutoCAD 2026 实机测过；0.2.0 还没在真实 AutoCAD 里跑过**，自动测试覆盖的范围见「测试」。2018–2024 从未实机测过。
> 2018 自带 .NET 4.6/4.7，机器上要装 .NET Framework 4.8（Win10 1903 以后自带）。

## 和 Revit 宿主的对应

| Revit 宿主 | AutoCAD 宿主 |
|---|---|
| `THL.addin` | `%AppData%\Autodesk\ApplicationPlugins\THL.bundle\PackageContents.xml`（自动加载，不用 NETLOAD，不改 SECURELOAD） |
| 功能区 12 个槽位类 | AdWindows 动态按钮，个数不限；切换工作空间（WSCURRENT）后自动补回。每个分类一个面板；启用的插件超过 10 个后每类直接显示 3 个，其余进「更多」 |
| 按钮 → IExternalCommand | 按钮 → `SendStringToExecute("_THLRUN <id>")`，在文档上下文里运行；没开图时直接在应用上下文跑 |
| 数据目录 `%AppData%\Tianheluo` | `%AppData%\Tianheluo\AutoCAD`（独立，和 Revit 的已装插件/配置互不相通） |
| 商店 `plugins.json` / `host.json` | `pluginsacad.json` / `hostacad.json` |
| plugin.json `revit` 字段 | `acad` 字段（如 `"2018+"`）；没有 `acad` 字段的包（Revit 插件）拒绝安装 |
| 包内 DLL 在根目录 | 包内分 `net48\` 和 `net8\` 两份，宿主按当前 AutoCAD 选 |
| 热加载 | 同样每次从磁盘读字节到内存加载：net8 用可回收的 AssemblyLoadContext，net48 按内容缓存 |
| 自更新 apply-update.ps1 | `apply-update-acad.ps1`：AutoCAD 退出后先在旁边复制好并核对版本，再改名换上，失败回滚；旧版留 2 份在 `THL.bundle.old-<时间>` |
| IronPython | 不带 |

## 插件约定

plugin.json：

```json
{ "id": "dwg-slim", "name": "DWG 瘦身", "version": "0.1.0", "acad": "2018+", "hostApi": 1,
  "dll": "ThlDwgSlimAcad.dll", "entry": "Thl.Acad.DwgSlim.Plugin", "category": "出图", "glyph": "瘦", "color": "#2F8CFF" }
```

可选字段：`"session": true` 在应用级运行（要打开、切换或关闭图纸的插件用；改当前图要自己 `LockDocument`），`"startup": true` 插件中心多一个「随 AutoCAD 启动」开关（默认不勾，自动运行时 args 里有 `startup=1`，出错只关掉它自己）。用了 `session` 就写 `"hostApi": 2`，旧宿主会提示先更新。

入口类不用引用宿主 DLL，只要有一个方法（反射调用）：

```csharp
public string Execute(Document doc, IDictionary<string, string> args)   // 推荐
public string Execute(Document doc)
```

- `doc` 可能为 null（开始页没开图）。
- `args` 来自 `THLRUN id?key=value;key=value`，给批处理/自动测试用，平时为空（插件弹对话框）。
- 返回的文字写到命令行。
- 插件里**不要**写 `[assembly: CommandClass]`（热加载的程序集不该注册命令）。

## 命令

- `THL`：插件中心（搜索、运行、安装 .thlp、商店、更新、停用、卸载）。
- `THLRUN <id>[?参数]`：运行插件。功能区按钮就是发这个命令。
- `THLRUNS <id>`：在应用级运行，宿主按 `session` 字段自动选用。插件要启动另一个插件时发 `THLRUN <id>` 就行。
- `THLROLLBACK`：关闭 AutoCAD 后换回上一版宿主。功能区出不来时也能用；AutoCAD 里完全不能用时双击安装包里的「退回上一版.bat」。
- `THLTESTPRESS`：自动测试用，只在环境变量 `THL_TEST=1` 时可用（按 Id 走功能区按钮真正的点击处理）。
- 测试截图：环境变量 `THL_SNAP_DIR=<目录>` 时，插件中心和插件对话框显示后自动截图存 png 并关闭。

## 打包与安装

```
python tools/pack_acad.py              # → dist-acad/
python tools/pack_acad.py --install    # 再装到本机（AutoCAD 要关掉）
powershell -ExecutionPolicy Bypass -File dist-acad\install-acad.ps1 [-Plugins dist-acad] [-Uninstall] [-Force]
```

`THL-Acad-Host_<ver>.zip` 的根就是 THL.bundle 的内容，既是手动安装包也是自更新包（`hostacad.json` 的 assets 键为 `acad`）。
`THL-AutoCAD-Setup.zip` 是第一次安装用的：宿主 + 双击就能用的安装 / 退回 / 卸载 .bat，插件在插件中心里下载。

### 发布宿主

1. 改 `THL.Acad/THL.Acad.csproj` 的三处版本号，在 `docs/acad_host_notes.txt` 最上面加一段说明，合并到 main。
2. 打包：`python tools/pack_acad.py --host-only`（Windows、Linux 都行），再 `python tools/release_acad_host.py <网站目录>`，网站提 PR。
   也可以推标签 `acad-host-v<版本>` 让 `build-acad-host.yml` 建 GitHub Release，再用 Release 里的两个 zip：`python tools/release_acad_host.py <网站目录> <放 zip 的目录>`。云端会话推不了标签，0.2.0 用的是前一种，没有 Release。
3. 合并网站 PR 前，在 Actions 里手动运行 `build-acad-host`，`published` 填网站 PR 的分支：测的就是用户会下载到的那两个文件。通过后合并，插件中心就能看到新版本。
4. 要撤回：把网站的 `hostacad.json` 改回上一版（旧的更新包一直留着）。已经更新的电脑用 `THLROLLBACK` 退回。

插件的上架是另一条线：`tools/ci_publish_acad.py`，只加不改别的插件条目。

### 测试

`build-acad-host.yml` 在每个相关 PR 上跑，不需要 AutoCAD：
- `AcadHostTest ui`：功能区排版和真实的 AdWindows 按钮对象、读线上清单、搜索、安装 / 停用 / 卸载、随启动、插件中心窗口（截图在 artifact 里）；net8 和 net48 各跑一遍。
- `acad_update_test.ps1`：线上发布过的 0.1.0 自己下载并更新到新版、再退回；更新包缺文件、版本不对、文件被占用时原来的宿主不动；双击安装 / 退回 / 卸载。

测不到的：AutoCAD 真正加载 THL.bundle、命令和插件运行、切换工作空间。这些要在真实 AutoCAD 里看。

## 一键出图向导（acad-sheets 默认界面）

功能区按钮「图集管理」默认打开向导：① 准备图纸（瘦身 + 出图美化，都在另存的「原名_出图.dwg」里做，原图不动）→ ② 分区（读图层 THL-分区 / 图上框选 / 网格 / 整张图）→ ③ 图框与方案（记住上次）→ ④ 预览（缩略图、比例、主图占图框比例、拆分，可改图名比例、勾掉）→ ⑤ 生成（进度、可取消；向导建的布局带 THL_ZONE 标记，再次生成先删旧的再建，不会重复）。
左下「设置…」：图例中文名表格（自动列出图里的图层）、出图美化规则表格（开关 + 图层规则 + 恢复默认）、方案导入导出（.thlscheme = 图框模板 + 图例 + 美化规则 + 向导选择）。「图纸列表…」= 原来的列表界面（排序、编号、Excel 改图签）。
界面代码（Wizard/*.cs）不依赖 AutoCAD，可用 `C:\KAIFA\_acadtest\tools\uiharness`（假后端）脱离 AutoCAD 点一遍截图；真实后端用 `THLRUN acad-sheets?wizard=1;...` 无界面测。高 DPI 下按 DeviceDpi 放大排版（AutoCAD 是 DPI 感知的）。

## 图集管理（acad-sheets）

- **图框模板**：从真实图框 DWG 学习（`Template.cs`）。外框 = 最大闭合矩形；视口可用区 = 内框去掉右侧整列图签栏；标签词典（DRAWING NO/图号、TITLE/图名、SCALE/比例、DESIGNED/设计……）找格子，格子里（或右侧相邻格子里）的示例文字 → 字段（位置/字高/对齐/图层/格子宽）；修订表按表头列 × 行展开；外框以外的东西删掉（文字记成「图框说明」）。
  模板存 `%AppData%\Tianheluo\AutoCAD\sheet-frames\<模板名>\`：`template.txt`（可手改）+ 去掉示例值的干净图框 DWG（2013 格式）。
- **建图纸**：新布局；图框复制到「图纸文件夹\图框\」后**覆盖型外部参照**（相对路径 `.\图框\x.dwg`；图纸没保存时用绝对路径），块名 `THL图框_<模板>`；图签 = 块 `THL图签_<模板>`，每字段一个属性，和图框同一变换（外框左下 → 纸面原点，缩放到正好铺满图幅，纸面单位 mm）。值太长自动压扁宽度系数留在格子里。
  视口：图框可用区内居中，比例 1:N（或自动挑放得下的标准比例），锁定、可冻结图层，图层 `THL-视口`（不打印）。打印设置：指定打印机、图幅（优先 full_bleed）、窗口 = 图幅、1:1、居中、打印样式。
- **列表**：图签属性就是数据源；排序 = 布局选项卡顺序；批量编号 `{n:000}` `{i:00}` `{total}` `{字段}`；统一填写；目录 = 新布局「图纸目录」+ 表格（多了分栏）。
- **PDF**：PlotEngine 多页打印，一个 PDF；书签 = 布局名（「写入图纸时按规则改布局名」或参数 `rename={图号} {图名}`）。
- **分区出图**（`Zones.cs`）：大总图按楼栋 / 区域切成多张图。分区来自图层 `THL-分区` 的闭合多段线（名称 = 多段线里面同图层文字）、界面框选（可存回图层）、参数坐标，或按图幅 + 比例自动网格（搭接、空块跳过）。每块：布局 + xref 图框 + 主视口（统一比例或各块自动）+ 非矩形分区裁剪视口；右侧栏 = 图例（只列本块里实际出现的图层；`settings\legend.txt` 写「图层通配|文字」或「|-」隐藏，默认隐藏 A-/S-/C-/L-/Q-/G- 底图图层）+ 分区索引图（总图缩略、当前块粗框、各块名）；相邻分区在视口边写「接 XX」。视口直接看模型空间，不复制几何。避开图框自带的小框（出图章等，模板里记为 keepout）。
- **Excel 批量改图签**（`ExcelSync.cs`）：导出一行一张图的 CSV（UTF-8 BOM，Excel 直接开）：天河落图签属性、布局里画出来的普通文字图签（用学习图框的同一套规则认格子）、模型空间里带 图号/图名/DRAWING_NO/TITLE 属性的图框块。改完导入：按「定位」列匹配，先列「旧 → 新」预览，确认后备份原文件（`原名.THL备份-时间.dwg`）再写入；空格子按学到的位置新建文字；可改布局名。
- 无界面参数（自动测试）：`THLRUN acad-sheets?learn=<图框>;tplname=<名>;new=x0,y0,x1,y1,比例,图名|...;all.<字段>=<值>;number=<规则>;sheetno=<规则>;rename=<规则>;toc=1;pdf=<路径>;ui=1`。
- 分区 / Excel 参数：`zones=名:x0,y0,x1,y1|名:x,y x,y ...`、`zonelayer=THL-分区`、`grid=1;gridscale=500;overlap=20`、`zbase=`、`zscale=`、`perzone=1`、`legend/index/match=0|1`、`savezones=1`；`export=<csv>`、`import=<csv>;apply=1`；`pdfall=1` 打印全部布局。
- 无界面测试：`C:\KAIFA\_acadtest\tools\run_sheets.ps1 -Dwg <副本> -A "<参数>" [-SaveAs <dwg>]`（accoreconsole 隔离配置 + 驱动 `tools\thldrv`，不弹安全提示、不碰界面）。
- 测试收件箱（宿主）：`THL_TEST=1` + `THL_TEST_INBOX=<目录>` 时，空闲时把目录里的 `*.cmd` 发给当前文档执行（不碰屏幕驱动测试实例）。注意：`_.OPEN` 从收件箱发会卡在命令行，换图请重开实例。

## 系统报审 / 批量报审（acad-sheets）

**系统报审**（`SysPack.cs`，图纸列表「系统报审…」）：打开一个系统的报审图框（视口排好、模型空间有「定位」线），一个窗口走完
出图美化（Revit 原图另存「原名_出图.dwg」）→ 套底图（没有就按定位线对位，有就换外参路径）→ 统一比例（视口位置大小不动，`Relayout.Keep`）→ 图例 → 图签和修订表（`ExcelSync.Apply`，修订表满了往上挤，挤掉的记「修订历史.csv」）→ 报审包（`Package.cs`：目录 Excel + 报审表 PDF + 图纸 → 一个 PDF，书签 = 图号 图名）。
无界面：`syspack=1;sys=;legend=;scale=;move=;subno=;ptitle=;trade=;revno=;date=;desc=;by=;listtpl=;form=;out=;hist=;names=;sheettitle=;autonum=1;revs=…|bump`。

**批量报审**（`Batch.cs` + `BatchForm.cs`，图纸列表「批量报审…」）：一份 Excel 台账驱动所有系统，每个系统一个报审 PDF。

- 台账：.xlsx（自己解 zip+xml，不用装 Excel、Excel 开着也能读）或另存的 CSV（`xxx系统.csv` + 把文件名里「系统」换成「图纸」「设置」的两个文件）。表头按名字认，列顺序随意，上面可以有标题行；相对路径按台账所在文件夹算。
  - 「系统」：系统 / 出 / 系统DWG / 图例DWG / 报审图框 / 报审编号 / 标题 / 专业 / Rev No / 比例 / 修订说明 / 输出PDF（可选：出图日期 / 修订人 / 首版说明 / 目录模板 / 报审表PDF / 出图美化 / 浅色加深 / 超时分钟 / 对位参照）。输出PDF 空 = 台账旁边 `报审包\<报审编号>.pdf`，写文件夹 = `文件夹\<报审编号>.pdf`。
  - 「图纸」：系统 / 出 / 布局 / 图号 / 图名 / 新版本 / 视口原中心 / 视口新中心。只出列出来的布局（按选项卡顺序）；新版本写 `+1` = 当前版本加一，空 = 不改版本和修订表。视口新中心 `x,y`（模型坐标）= 原来手写的 `move=`；原中心不填就挪这张图最大的主视口（`move=布局||x,y`）。
  - 「设置」（可选）：项 / 值，所有系统共用；「系统」表填了的优先。
  - 示例（假数据）：`plugins-acad/acad-sheets/samples/批量报审台账-示例.xlsx`；「新建台账…」/ `newledger=<xlsx>` 按当前图预填一份。
- 预检：每个系统后台读一遍报审图框（`SideDb`，不打开），套用台账后跑 `SysPack.Check`，加上台账本身的检查（系统名重复、布局不存在、两个系统写同一个 PDF、输出 DWG 被占用、坐标格式……），全部列出来；界面里确认后才开始，有问题的系统跳过。
- 执行：每个系统把报审图框复制到输出 PDF 旁边（同名 `.临时.dwg`），**起一个后台 accoreconsole** 打开它跑 `SysPack.Run`，成功后另存同名 `.dwg`（这次的报审图纸）。旁边还有同名 `.xlsx`（目录）、`.修订历史.csv`（模板旁边有就带过来）。下次报审把「报审图框」指向这次输出的 `.dwg`，修订表接着记。
  - 为什么一个系统一个进程：accoreconsole 里打不开第二张图（调 `DocumentCollectionExtension.Open` 直接崩溃），打印又要求是当前文档。分进程顺带的好处：某个系统崩溃 / 卡死（超时，默认 45 分钟）只算它失败，接着跑下一个；用户开着的 AutoCAD 和图纸不受影响。
  - 后台进程：`accoreconsole /i <临时dwg> /s run.scr /isolate thlbatch %AppData%\Tianheluo\AutoCAD\batch-profile`；脚本只把插件所在文件夹加进 `TRUSTEDPATHS`（隔离配置里，不改 SECURELOAD），`NETLOAD` 本插件 DLL，跑 `THLBATCHCHILD`（`BatchChildCommand`；插件没有 `[assembly: CommandClass]`，宿主热加载时不会注册它，只有 NETLOAD 时扫描到）。参数走环境变量 `THL_BATCH_JOB` 指向的 job.txt，进度写 log.txt（主进程边跑边转发），结果写 result.txt。模板里相对路径的外参（图框等）在新位置找不到时改指向模板原文件夹。
  - 汇总：成功 / 失败各几个、原因（大白话），存一份 `批量报审结果-<时间>.txt` 在台账旁边；失败系统的后台记录（job / log / result）留在后台进程临时文件夹里的 `thl_batch_*`，汇总前一行会写出路径。
- 对位：报审图框里还没底图时先按「定位」线对位。定位线的两个特征点在建筑底图的边界线上，有的系统视图把那层关掉了（实测 LV 视图导出的 DWG 里没有 ARC-BOUNDARY），就对不上；这时照抄「对位参照」（没填就用台账里另一个已经套好底图的报审图框）里底图的位置——同一个模型、同一套共享坐标导出的系统图位置完全一样。底层是套图插件新加的 `align=like;like=<已套好底图的 dwg>`。
- 无界面：`THLRUN acad-sheets?batch=<台账.xlsx>`；`;check=1` 只预检；`;only=系统A|系统B` 只跑这几个。
- 目录模板的版本列（Revision 右边写着 0 1 2 3 4 的格子）放不下最新版本时整体往后挪：表头改成例如 1 2 3 4 5，最早的版本不进目录（图签修订表 / 修订历史里还有），日志里会说。
- 测试（2 个系统，本机约 2 分钟：10 张 + 4 张图）：`run_sheets.ps1 -Dwg <任一 dwg> -A "batch=<台账.xlsx>" -TimeoutSec 2400`（插件 DLL 要先装到本机，或像 `_acadtest\batch\drv\run.ps1` 那样把 `THL_DRV_DLL` 指向编译输出）。检查：每个 PDF 有目录、报审表、图纸三部分和书签（`tools\pdf_peek.py`）。

## 待办

- 网站：`pluginsacad.json`、`hostacad.json`、`/dl/acad/*`、商店页加「AutoCAD」标签（照 2020 版的做法）。
- `THL-Setup.exe` 加「AutoCAD 2018+」勾选项（现在用 `install-acad.ps1`）。
- 2018–2024 实机验证。
