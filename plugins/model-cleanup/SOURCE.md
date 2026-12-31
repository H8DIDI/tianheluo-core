# 来源说明 · 模型清理瘦身

- 原作者：yz（天河落社区插件 0.2.0，MIT）。0.4.0 起由天河落用 C# 重写，功能范围沿用并扩展。
- 删除流程（只存 ID、整组一步撤销、提交失败就回滚、删前先判断能不能删）对照了 [Rhino.Inside.Revit](https://github.com/mcneel/rhino.inside-revit) 和 [pyRevit](https://github.com/pyrevitlabs/pyRevit) 的公开源码，只参考思路，没有复制代码。
- 本插件代码：MIT。
