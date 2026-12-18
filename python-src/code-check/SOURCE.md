# 来源说明 · 规范条文校核

- 思路来源（只借功能思路，没有复制任何代码）：
  - https://github.com/buildingSMART/IDS —— 机器可读的交付要求标准；本插件按公开的 IDS 1.0 文件格式读取 entity / property / attribute 条件。
  - https://github.com/opensourceBIM/IfcValidator —— 按规范校验模型数据质量的规则引擎思路。
  - https://github.com/Mickey12go/bim-compliance-checker —— 确定性规则 + 违规构件高亮定位的形态。
  - https://github.com/Batool-Jaber/ifc-compliance-checker —— “AI 读规范、规则做判定”的分工，本插件只做确定性判定部分。
  - https://github.com/2sellyogurt/AI-CAD-Audit-System —— 中国建筑规范审图的条目选择。
  - https://github.com/Sam-AEC/aec-model-bridge —— Revit 原生插件做模型 QA 的宿主形态。
- 复用代码：否。各项目许可证不同（有 GPL/AGPL），因此一律只参考公开说明里的功能思路，实现由天河落独立编写。
- 规范条文与阈值摘自公开的国家标准条文号，仅作默认值，以项目适用的标准版本为准。
- 本插件代码：天河落，MIT。
