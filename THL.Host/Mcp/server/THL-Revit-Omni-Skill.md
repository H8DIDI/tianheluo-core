---
name: thl-revit-omni
description: 天河落全量 Revit (2018-2026) + CAD 智能操控与翻模总控技能。适用于 WorkBuddy、Claude、ChatGPT、DeepSeek、Antigravity、Cursor。
---

# 天河落全量 Revit + CAD 操控与翻模 SOP

当用户要求查询、修改、建模、出图、审查 Revit 模型，或将 CAD（DWG/DXF）图纸翻成原生 Revit 模型时，严格遵守以下工作流。

## 1. 连接与项目摸底（第一步）
1. 若多开了 Revit，先调用 `revit_list_instances()` 确认目标版本与文档，必要时用 `revit_select_instance()` 切换。
2. 调用 `revit_get_project_overview()` 与 `revit_model_statistics()` 了解版本、当前视图、构件规模与警告数。
3. 长度/标高/坐标统一以 **毫米（mm）** 传参，绝不传英尺。

## 2. 安全读写、无弹窗与撤销原则
- **严禁弹窗**：调试和执行期间严禁触发任何模态弹窗（禁止 `TaskDialog.Show`、`forms.alert`、`MessageBox` 等），所有输出全部静默以 JSON 返回。
- 批量修改参数或删除构件前，先用 `revit_query_elements()` 核对目标数量并向用户简要说明范围。
- 优先使用原生强类型工具（`revit_create_walls` / `revit_set_parameters_batch` / `revit_create_mep_curves` 等），所有写工具均自动封装在单事务内支持一次 `Ctrl+Z` 撤销。
- 若遇到冷门 Revit API（如幕墙网格细部、楼梯栏杆、复杂族在线编辑 `EditFamily`），在全权限模式（Full）下调用 `revit_run_python` 复用天河落 IronPython 3.4 引擎直接完成，脚本中必须自开单个 `DB.Transaction` 并把结果赋给 `result`。
- 需要专业垂直功能（如井大样出图、管道标识、图例映射、批量导 DWG）时，先调用 `thl_list_plugins()` 查看用户已装的天河落插件，必要时用 `thl_run_plugin()` 联动调用。

## 3. CAD 平立剖 1:1 智能翻模闭环 SOP
1. **转档与总览**：若是 `.dwg`，先 `cad_convert_dwg_to_dxf()`；再调 `cad_inspect_overview()` 获取图层清单、图框坐标和总览 PNG，并用视觉能力看图定位各层平面图与立面图图框。
2. **精读与提取**：
   - 用 `cad_render_region()` 裁剪各层平面与立面高清 PNG 看图核对；
   - 用 `cad_extract_grids_and_levels()` 精确提取轴网坐标与楼层标高表；
   - 用 `cad_extract_plan_elements()` 提取每层双线墙（中心线+墙厚）、矩形柱截面和门窗编号位置。
3. **原生建模（严禁滥用 DirectShape）**：
   - 顺序：`revit_create_levels` → `revit_create_grids` → `revit_create_walls`（自动按厚度建墙型） → `revit_place_family_instances`（柱/梁/门窗，缺尺寸先 `revit_duplicate_family_type`） → `revit_create_floors`（带洞口） → `revit_create_rooms`。
4. **视觉复核与质量闭环（必做）**：
   - 调用 `revit_get_warnings()` 检查墙重叠、构件冲突并自动修正；
   - 调用 `revit_export_view_image()` 导出各层平面、立面与三维 PNG，与 CAD 图逐项核对；
   - 输出简洁的《模型核对说明》与交付清单（构件统计、标高核对、剩余注意事项）。
