# 来源说明 · 道路生成

- 作者：胡进（行动派），2026-12-21 投稿给天河落，源码包「道路生成按钮_源码_v1.3.2_20261221.zip」。
- 原插件是独立的 Revit 外部程序（Loader 壳 + 影子加载 Core，挂在「行动派-工具」选项卡）。这里只收了 Core 的源码，
  由天河落宿主直接调用 `RoadBuilder.RoadBuilderCommand`；Loader 和 `ActionPaiRibbon.cs` 没有收进来。
- 天河落做的改动（只为能在宿主里、在 Revit 2018–2026 各版本上跑，不改功能）：
  - `ThlFloorCompat.cs`（新增）：`Floor.Create` / `Floor.GetDefaultFloorType` 是 2022 才有的接口，2018–2021 用 `NewFloor` + `NewOpening`，net472 包里一律反射调用；
  - `RoadEngine.cs`：上面两处调用改走 `ThlFloorCompat`；
  - `RoadBuilderCommand.cs`：Revit 2018 没有 `UIApplication.MainWindowHandle`，net472 包改用进程主窗口；
  - `RoadStore.cs`：.NET 8（Revit 2025/2026）没有 `JavaScriptSerializer`，改用 System.Text.Json，存档格式不变。
- 2026-12-21 起替换天河落自己写的 Python 版「道路生成」0.1.0（同一个 id road-builder，已装的用户在插件中心直接升级）。旧 Python 版源码见 git 历史 python-src/road-builder。
