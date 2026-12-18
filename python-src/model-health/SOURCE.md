# 来源说明 · 模型体检报告

- 思路来源（只借功能思路，没有复制任何代码）：
  - https://github.com/Sam-AEC/aec-model-bridge —— Revit 原生插件做模型 QA。
  - https://github.com/opensourceBIM/BIMserver、https://github.com/marwiss/IFC-DB、https://github.com/dimitrovakulenko/simpleIfcAIAgentWithGraphRAG —— 把模型变成可查询的数据；本插件输出 JSON 给外部系统用。
  - https://github.com/Mickey12go/bim-compliance-checker —— 体检分 + 问题清单的仪表盘形态。
- 复用代码：否。打分规则、报告页面由天河落独立编写（纯 HTML/SVG，不依赖外部脚本库）。
- 本插件代码：天河落，MIT。
