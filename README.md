<p align="center">
  <a href="https://tianheluo.com"><img src="docs/images/banner.jpg" alt="Tianheluo: the open-source plugin store that lives inside Revit" width="100%"></a>
</p>

<p align="center">
  <b>English</b> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="https://github.com/H8DIDI/tianheluo-core/releases/latest"><img src="https://img.shields.io/github/v/release/H8DIDI/tianheluo-core?label=release" alt="Latest release"></a>
  <a href="https://github.com/H8DIDI/tianheluo-core/actions/workflows/build-host.yml"><img src="https://github.com/H8DIDI/tianheluo-core/actions/workflows/build-host.yml/badge.svg?branch=main" alt="Build status"></a>
  <img src="https://img.shields.io/badge/Revit-2018--2026-0B4FC4" alt="Revit 2018 to 2026">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green" alt="MIT license"></a>
  <a href="https://github.com/H8DIDI/tianheluo-core/stargazers"><img src="https://img.shields.io/github/stars/H8DIDI/tianheluo-core?style=flat" alt="GitHub stars"></a>
</p>

**Tianheluo (THL)** is a free, open-source add-in for Autodesk Revit. Install it once, then find, install, update and run plugins from a store inside Revit, **without restarting Revit**. It also has a built-in **MCP server**, so Claude, Cursor and other AI tools can work with your open model.

[**Download**](https://github.com/H8DIDI/tianheluo-core/releases/latest) · [Plugin store](https://tianheluo.com/store) · [Write a plugin](#write-a-plugin) · [Connect an AI](#connect-an-ai-to-revit-mcp)

> **Language note:** the interface, plugin names and website are in Chinese for now. An English interface would be a very welcome contribution; [open an issue](https://github.com/H8DIDI/tianheluo-core/issues) if you want to help or want it sooner.

## Why Tianheluo

- **No restarts.** Plugins load from memory, so DLLs are never locked. Replace a plugin's files and the next click runs the new version.
- **280+ plugins in one place.** Sheets, tags, MEP, rebar, quantities, model checks and more, all free.
- **Python and C#.** Run IronPython 3.4 scripts, including pyRevit scripts that use the supported part of its API, or compiled C# plugins.
- **AI on both sides.** Let an AI drive Revit over MCP, or hand it the [plugin spec](https://tianheluo.com/tianheluo-ai-spec.txt) and let it write a plugin you can share.
- **One host for nine Revit versions.** The installer detects Revit 2018 to 2026 and picks the right build.
- **Safe updates.** Packages are checked by SHA-256, store packages are also signed, and a failed host update rolls back.

![The Tianheluo tab in Revit, with installed plugins on the ribbon](docs/images/ribbon.jpg)

## Quick start

1. Close Revit. Download `THL-Setup.exe` from the [latest release](https://github.com/H8DIDI/tianheluo-core/releases/latest) and run it. No admin rights are needed. The installer is not code-signed yet, so Windows SmartScreen may warn you.
2. Open Revit and go to the **天河落** tab.
3. Click **插件中心** (Plugin Center), switch to **商店** (Store), and click **安装** (Install) on any plugin. Its button appears on the ribbon right away.

<details>
<summary>What the Plugin Center looks like, with English labels</summary>

![Plugin Center with English callouts](docs/images/plugin-center.jpg)

</details>

## What's in the store

| Area | Examples |
|---|---|
| **Sheets and export** | [Batch export to DWG/PDF](https://tianheluo.com/plugins/export-dwg), [export to NWC](https://tianheluo.com/plugins/export-nwc), [sheet manager](https://tianheluo.com/plugins/sheet-manager), [export the 3D view as a web page](https://tianheluo.com/plugins/web-preview) |
| **Dimensions and tags** | [Auto dimension](https://tianheluo.com/plugins/dim-auto), [auto tag](https://tianheluo.com/plugins/tag-auto), [align tags](https://tianheluo.com/plugins/tag-align), [find untagged elements](https://tianheluo.com/plugins/tag-check) |
| **MEP** | [Route around obstacles](https://tianheluo.com/plugins/mep-detour), [hangers and supports](https://tianheluo.com/plugins/hanger-auto), [MEP from CAD lines](https://tianheluo.com/plugins/cad-to-mep), [slope check](https://tianheluo.com/plugins/pipe-slope) |
| **Structure and rebar** | [Column and footing rebar](https://tianheluo.com/plugins/rebar-cage), [show rebar as solids](https://tianheluo.com/plugins/rebar-3d-view), [batch join and unjoin](https://tianheluo.com/plugins/join-batch) |
| **Quantities** | [Quantity takeoff to Excel](https://tianheluo.com/plugins/quantity-export), [cost estimate](https://tianheluo.com/plugins/cost-estimate), [embodied carbon](https://tianheluo.com/plugins/carbon-calc) |
| **Parameters and families** | [Schedules to Excel and back](https://tianheluo.com/plugins/schedule-excel), [batch shared parameters](https://tianheluo.com/plugins/param-bind), [batch rename families](https://tianheluo.com/plugins/family-rename) |
| **Model checks** | [Model health report](https://tianheluo.com/plugins/model-health), [clash check](https://tianheluo.com/plugins/clash-any), [compare model versions](https://tianheluo.com/plugins/model-diff) |
| **Coordination** | [CAD to Revit model](https://tianheluo.com/plugins/cad-to-model), [Navisworks clashes back into Revit](https://tianheluo.com/plugins/clash-back), [Power BI feed](https://tianheluo.com/plugins/bi-feed) |
| **Just for fun** | [A desk cat that types along with you](https://tianheluo.com/plugins/desk-cat) |

There are also tools for underground utilities, site and roads, masonry and finishes, and views. See the [full store](https://tianheluo.com/store).

**How mature is it?** The host has been tested in Revit 2020 and 2025; the other versions are built and checked automatically but not yet tested by hand. Each plugin is labelled in the store: a few dozen have been used on real projects or tested in Revit, and most are still marked as trial. Try those on a copy of your model first.

## Connect an AI to Revit (MCP)

The host includes an [MCP](https://modelcontextprotocol.io) server with 51 tools. An AI can query elements, edit parameters, create walls, floors and pipes, make views and sheets, export drawings, read DXF plans, and run your installed plugins.

1. Install Python 3.10 or later.
2. In Revit, open the 天河落 plugin center (the logo button) and switch on **AI 端口** (AI Port) in its top right corner.
3. Install the Python requirements with the `pip` command that the window gives you.
4. Copy the JSON from the window into Claude Desktop, Cursor, or any other MCP client.

Then ask something like *"List every door on Level 2 narrower than 900 mm, with IDs."*

The port is off until you start it, listens only on your own computer, and uses a new random token each time. It has three permission levels: read-only, read/write and full access. **Full access is the default and lets the AI run Python in Revit**, so switch to read-only for your first try and work on a copy of the model. Whatever the AI reads is sent to the AI provider you use.

[Step-by-step guide (Chinese)](https://tianheluo.com/ai-port)

## Write a plugin

A plugin is a folder with a `plugin.json` and a script, zipped as a single `.thlp` file. This is a complete script:

```python
from pyrevit import revit, DB, forms

walls = (DB.FilteredElementCollector(revit.doc)
         .OfClass(DB.Wall)
         .WhereElementIsNotElementType()
         .ToElements())

forms.alert("This model has {} walls.".format(len(walls)), title="Wall count")
```

You don't have to write it by hand:

1. Give your AI the [plugin spec](https://tianheluo.com/tianheluo-ai-spec.txt). It is written in Chinese, but you can prompt in English.
2. Check the result with the single-file validator: `python validate.py your-plugin-folder` ([validate.py](https://github.com/H8DIDI/tianheluo-web/blob/main/tools/validate.py)).
3. Install it from the Plugin Center to try it, then submit it to the store. Every submission is reviewed by a person, and you are credited as the author.

Start from the [example plugins](https://github.com/H8DIDI/tianheluo-web/tree/main/examples), or read the source of the ones that are still open: C# in [`plugins/`](plugins), Python in [`python-src/`](python-src) and [`plugin-sources/`](plugin-sources).

## How it works

| Part | Where to look |
|---|---|
| Hot reload of C# plugins | [`THL.Host/Launcher.cs`](THL.Host/Launcher.cs) |
| Python engine and pyRevit compatibility | [`PyRunner.cs`](THL.Host/PyRunner.cs), [`PyBridge.cs`](THL.Host/PyBridge.cs), [`pyrevit_shim.py`](THL.Host/pyrevit_shim.py) |
| Store, install and package checks | [`Store.cs`](THL.Host/Store.cs), [`PkgSig.cs`](THL.Host/PkgSig.cs) |
| Self-update and rollback | [`Update.cs`](THL.Host/Update.cs), [`apply-update.ps1`](THL.Host/apply-update.ps1) |
| MCP server | [`THL.Host/Mcp/`](THL.Host/Mcp) |
| Revit 2018 to 2024 build (.NET Framework 4.7.2) | [`THL.Host2020/`](THL.Host2020) |
| Website and store front end | [tianheluo-web](https://github.com/H8DIDI/tianheluo-web) |

<details>
<summary>Build from source</summary>

You need the .NET 8 and .NET 10 SDKs and Python 3.10 or later. Revit is not required, because the API comes from NuGet.

```
dotnet build THL.Egg/THL.Egg.csproj -c Release
dotnet build THL.Host2020/THL.Host2020.csproj -c Release   # Revit 2018-2024
dotnet build THL.Host/THL.Host.csproj -c Release           # Revit 2025-2026
python tools/make_installer.py                             # dist/THL-Host.zip
```

The [Chinese README](README.zh-CN.md) covers the setup program and the full plugin build.

</details>

## Contributing

Bug reports, plugins and translations are welcome, in English or Chinese. [Open an issue](https://github.com/H8DIDI/tianheluo-core/issues), or email jiajiabimer@gmail.com. Please report security problems privately, as described in [SECURITY.md](SECURITY.md).

If Tianheluo saves you time, **a star helps other Revit users find it.** ⭐

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/). The application is pending, and files released before approval are unsigned.

- Committers and reviewers: [H8DIDI](https://github.com/H8DIDI)
- Approvers: [H8DIDI](https://github.com/H8DIDI)
- Privacy: the host reads the store and update lists, and downloads packages when you click install or update; on first run it also installs a set of common plugins. It sends what you type only when you submit feedback or a plugin. The website keeps the IP address and approximate city of visits and downloads for 180 days. See the [privacy page](https://tianheluo.com/privacy).

## License and credits

[MIT](LICENSE) for everything in this repository: the hosts and the plugins kept here. The preinstalled plugins and newer official plugins are free to install from the store, but their source is no longer published here. The sheet, view and issue manager plugins come from [Sendit](https://github.com/lewismconte/sendit) (MIT) by lewismconte. The compatibility layer follows the conventions of [pyRevit](https://github.com/pyrevitlabs/pyRevit) and contains none of its code. See [NOTICE](NOTICE).

Revit and AutoCAD are trademarks of Autodesk, Inc. This project is not affiliated with Autodesk.
