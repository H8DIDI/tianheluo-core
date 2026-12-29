# 天河落 AI 端口连接器

单个 exe 的 MCP 服务（stdio），连本机 Revit 里的天河落 AI 端口（127.0.0.1:18500 起，带令牌）。宿主 1.2.0 不用改。

装法：下载 `THL-AI.mcpb`，双击（或拖进 Claude 桌面版「设置 → 扩展」）。装好后：
- 本机的 Claude 桌面版可以直接用；
- 关联了这台电脑的云端对话也能用，经 Claude 桌面版转发，不开任何公网端口；
- Revit 里仍要点「天河落 → AI 端口 → 启动 AI 端口」，没启动时什么都操作不了。

和 `THL.Host/Mcp/server`（Python）相比：不用装 Python；另有整段脚本合成一步撤销、出错回滚、改动清单、
试运行、长任务任务号、弹窗查看与点击、撤销、截图直接返回。

- 试运行（`dry_run`）附当前视图改前、改后两张图，模型不留改动。
- 脚本结果另存在 `%APPDATA%\Tianheluo\bridge-jobs`：调用超时、连接断开、连接器重启后仍能用任务号取回；
  做完但没人取的任务，跟着下一次回复带回。一天后清掉。
- `revit_query_elements` 超过 40 个构件时先给按类型分组的数量和样例 ID，传 `detail=full`、`limit` 等取明细。
CAD 图纸解析（cad_* 工具）仍只在 Python 版里。

编译测试：
```
cargo build --release --manifest-path THL.Bridge/Cargo.toml
python THL.Bridge/tests/fake_host.py THL.Bridge/target/release/thl-bridge
python THL.Bridge/pack.py THL.Bridge/target/release/thl-bridge.exe
```
`src/host_tools.json` 是从 Python 版的工具定义导出的，那边加了工具这里要跟着加。
