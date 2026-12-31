# 来源说明 · 模型清理瘦身

- 原作者：yz（天河落社区插件 0.2.0，MIT），本版由天河落在其基础上扩展。
- 「处理其它警告」的思路参考了常见的 Revit 警告批处理做法（按警告种类分组、能自动修的自动修、其余可选删除较新的构件），代码由天河落独立编写，没有复制第三方代码。
- 0.3.1 的删除流程（只保存 ID、整组一步撤销、提交失败就回滚、删前先判断能不能删）对照了 [Rhino.Inside.Revit](https://github.com/mcneel/rhino.inside-revit) 和 [pyRevit](https://github.com/pyrevitlabs/pyRevit) 的公开源码，只参考思路，没有复制代码。
- 本插件代码：MIT。
