# 天河落 THL · Tianheluo — Revit 2018~2026 Plugin Host & Open Plugin Store

**Revit 插件宿主 + 开源共享插件商店。** 装一次宿主，之后在 Revit 里一键下载、热加载、更新各种插件，**不用重启 Revit**。免费、公开、非商业。

> **EN:** An open-source **Revit 2018–2026 add-in host** (plugin manager) with hot reload — like pyRevit's reload, but for a shared plugin store. Install once, then download, update and hot-reload small plugins from inside Revit, no restart. Runs **IronPython 3.4** scripts (pyRevit-compatible subset) and **C#** plugins. Ships an **AI-readable plugin spec** so ChatGPT / Claude / Revit-MCP-style agent workflows can generate plugins that run on it. Non-commercial, MIT.

🌐 官网 / Website：<https://tianheluo.com> · 插件商店 Store：<https://tianheluo.com/store>
📦 网站源码 Site source：<https://github.com/H8DIDI/tianheluo-web>
🤖 给 AI 的开发说明书 AI plugin spec：<https://tianheluo.com/tianheluo-ai-spec.txt> · [llms.txt](https://tianheluo.com/llms.txt)
💬 交流群：微信 didi（<https://tianheluo.com/contact>）· 邮箱 jiajiabimer@gmail.com

---

## 它能做什么 / Features

| | |
|---|---|
| **一键安装与热更新** | 插件中心里搜索、安装、更新、停用、卸载；替换插件文件后下次点击即生效，无需重启 Revit（每次运行从内存加载，DLL 不被锁） |
| **宿主自更新** | Revit 内检查新版本 → 下载并 SHA256 校验 → 关闭 Revit 时自动替换，失败自动回滚 |
| **两种插件** | Python 脚本（内置 IronPython 3.4 + 极简 `pyrevit` 兼容层，可直接运行 pyRevit 脚本）；C#（.NET 8）插件 |
| **单文件分发** | 一个插件 = 一个 `.thlp`（zip：`plugin.json` + 脚本/DLL），可单独下载 |
| **功能区同步** | 安装后自动在 Revit 功能区出现按钮：前 18 个直接显示，其余收进「更多 ▾」，「排序」可自定义顺序 |
| **下载榜** | 商店显示下载数、官网热门榜（网站记录下载时的 IP 与城市级地区，仅供站长分析，保留 180 天，不出售不分享；详见 [隐私说明](https://tianheluo.com/privacy)） |
| **安全校验** | 包 SHA256 校验、商店包签名校验（ECDSA，公钥内置于宿主）、防路径穿越、`hostApi` 接口版本、社区插件安装前提示、投稿源码人工审核 |
| **适配 Revit 2018 ~ 2026** | 三套编译：.NET Framework 4.7.2（Revit 2018~2024）、.NET 8（2025.0~2025.4、2026.0~2026.4）、.NET 10（2025.5+、2026.5+），安装程序自动选择 |

## 和 Revit MCP 的关系 / Relation to Revit MCP

天河落**不是** MCP 服务器。它解决的是另一个环节：把 AI（包括通过 Revit MCP 或普通聊天驱动的 AI 工作流）**写出来的 Revit 小工具，变成可分发、可更新的插件**。
Revit MCP 让 AI 直接操作模型；天河落让 AI 写好的脚本沉淀成大家都能一键装的插件。二者互补。给你的 AI 一份 [说明书](https://tianheluo.com/tianheluo-ai-spec.txt)，它就能产出符合规范、能被本宿主运行的插件。

> THL is **not** an MCP server. It complements Revit MCP tooling: MCP lets an AI drive the model live; THL turns the scripts an AI writes into shareable, updatable plugins.

## 快速开始 / Quick start

**用户**：<https://tianheluo.com/install> 下载安装包（`THL-Setup.exe`，或 zip 解压后双击 `install.bat`）→ 重启 Revit → 功能区「天河落」→ 插件中心。

**想做插件**：
1. 下载 AI 说明书 <https://tianheluo.com/tianheluo-ai-spec.txt>，交给你的 AI。
2. 本地自查：`python validate.py 你的插件目录`（[tools/validate.py](https://github.com/H8DIDI/tianheluo-web/blob/main/tools/validate.py)，单文件零依赖）。
3. 压缩成 zip 发邮件到 jiajiabimer@gmail.com（或加微信 didi），审核后上架并署名。

**想看宿主怎么实现**：从这里读起 →
`THL.Host/Launcher.cs`（热加载：可回收 AssemblyLoadContext + 内存加载）· `THL.Host/PyRunner.cs`、`PyBridge.cs`、`pyrevit_shim.py`（IronPython 运行与 pyRevit 兼容层）· `THL.Host/Store.cs`（商店、安装、校验）· `THL.Host/Update.cs` + `apply-update.ps1`（宿主自更新与回滚）· `THL.Host/Slots.cs`、`App.cs`（功能区动态同步）。

## 仓库结构

- `THL.Host/`  宿主（.NET 8 / .NET 10：Revit 2025/2026）· `THL.Host2020/`  宿主（.NET Framework 4.7.2：Revit 2018~2024，共用 `THL.Host` 源码）· `THL.Egg/`  彩蛋小游戏
- `THL.Acad/`  AutoCAD 宿主（2018~2026；net48 + .NET 8 两套），商店、安装与自更新和 Revit 宿主共用源码，差异写在 `#if THL_ACAD` 里，详见 [AutoCAD 宿主说明](docs/ACAD_HOST.md)
- `plugins-acad/`  AutoCAD 插件源码（图集管理、出图美化、套图、瘦身）；`dwgslim/` 是瘦身算法
- `plugins/`   C# 插件源码（井深调整、明细表 Excel 互导）
- `plugin-sources/`  **每个已上架插件发布出去的源码**（Python 脚本等，自动展开自发布包，[索引](plugin-sources/README.md)）
- `setup/`     安装程序（`inno/` 为 THL-Setup.exe 的 Inno Setup 脚本）与 zip 方式用的安装脚本（`install.bat` 纯 ASCII 外壳，真正逻辑在 `install.ps1`）
- `tools/`     打包与发布脚本（可复现构建；`publish.py` 一键发布）
- `tests/`     离线测试（商店逻辑、更新逻辑、应用更新脚本、校验器、Excel 读写、兼容层）
- `docs/`      [运营手册](docs/OPERATIONS.md) · [AI 插件规范源](docs/ai_spec.md)

## 构建
宿主（不需要装 Revit，接口来自 NuGet）：
```
dotnet build THL.Egg/THL.Egg.csproj -c Release            # 先编彩蛋程序
dotnet build THL.Host2020/THL.Host2020.csproj -c Release  # Revit 2018~2024
dotnet build THL.Host/THL.Host.csproj -c Release          # Revit 2025/2026（net8 + net10）
python tools/make_installer.py                            # dist/THL-Host.zip
python tools/stage_inno_payload.py                        # 把三套宿主摆好，供 Inno Setup 打包
iscc /DAppVersion=1.0.0 setup\inno\THL-Setup.iss           # dist/THL-Setup.exe（需要 Inno Setup 6；GitHub Actions 自带）
```
插件与整站：
```
python tools/build_all.py            # 编译 + 打包 + 生成安装包与商店清单
python tools/build_all.py --deploy   # 同时部署到本机 Revit（先关闭 Revit）
python tools/publish.py -m "说明"    # 一键发布：构建→测试→检查→推送→核对线上
```
需要：.NET SDK 8 与 10、Python 3.10+。产物在 `dist/`。用户数据目录：`%APPDATA%\Tianheluo`。
GitHub Actions（`.github/workflows/build-host.yml`）会从源码自动构建宿主与安装程序；打 `host-v*` 标签会生成 Release。

## 代码签名与隐私 / Code signing policy
Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)（申请中，通过前发布的文件未签名）。
- Committers and reviewers: [H8DIDI](https://github.com/H8DIDI)
- Approvers: [H8DIDI](https://github.com/H8DIDI)
- 隐私：宿主只读取商店清单/更新清单、在你点「安装 / 更新」时下载包；只有你主动点「反馈」「申请上架」才会发送你填写的内容。详见 <https://tianheluo.com/privacy>。

AutoCAD 部分单独打包：
```
python tools/pack_acad.py             # 编译 AutoCAD 宿主和插件，打包到 dist-acad/
python tools/pack_acad.py --install   # 同时装到本机（先关闭 AutoCAD）
```
需要：.NET SDK 8、已安装 AutoCAD 2026（.NET 8 版引用它的 DLL，路径不同时加 `-p:AcadDir=…`）；net48 版用 NuGet 的 AutoCAD.NET 22.0。用户数据目录：`%APPDATA%\Tianheluo\AutoCAD`（和 Revit 插件互不相通）。

## 文档
[运营手册](docs/OPERATIONS.md) · [AutoCAD 宿主](docs/ACAD_HOST.md) · [更新记录](CHANGELOG.md) · [参与贡献](CONTRIBUTING.md) · [安全策略](SECURITY.md) · [AI 插件规范](docs/ai_spec.md)

## 许可与署名
- 本仓库代码：MIT（见 [LICENSE](LICENSE)），作者 didi。
- 图纸管理 / 视图管理 / 图纸签发管理 来自 [Sendit](https://github.com/lewismconte/sendit)（MIT，作者 lewismconte），许可文件随插件包分发。
- 兼容层参考 pyRevit（GPL-3.0，<https://github.com/pyrevitlabs/pyRevit>）的使用习惯，未包含其代码。
- Revit 是 Autodesk, Inc. 的商标，本项目与 Autodesk 无关联。

<sub>Keywords: Revit plugin manager · Revit add-in host · Revit 2026 · hot reload · pyRevit alternative · IronPython · Revit API · BIM · Revit MCP · AI-generated Revit plugins · llms.txt · 天河落 · Revit 插件 · Revit 二次开发 · 热加载 · 插件商店</sub>
