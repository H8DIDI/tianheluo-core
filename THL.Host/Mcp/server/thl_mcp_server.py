# -*- coding: utf-8 -*-
"""天河落全量 Revit + CAD 通用 MCP Server（支持 WorkBuddy / Claude / ChatGPT / DeepSeek / Antigravity / Cursor）。

支持 3 种标准 MCP 传输方式：
  - 默认 stdio：           python thl_mcp_server.py
  - Streamable HTTP：     python thl_mcp_server.py --http --port 18080
  - SSE：                 python thl_mcp_server.py --sse --port 18080
"""
import argparse
import json
import sys
from typing import Any, Dict, List, Optional

try:
    from mcp.server.mcpserver import MCPServer as _BaseMcpServer
except ImportError:
    from mcp.server.fastmcp import FastMCP as _BaseMcpServer

from revit_client import RevitBridgeClient
import cad_engine

mcp = _BaseMcpServer(
    name="thl-revit-omni",
    instructions=(
        "天河落 AI 端口（全量 Revit + CAD MCP，支持 Revit 2018-2026）。"
        "所有坐标、标高、长度参数默认单位为毫米（mm）。"
        "严禁在 revit_run_python 或任何操作中弹出模态对话框（禁止 TaskDialog.Show / forms.alert / MessageBox），"
        "所有结果必须通过 JSON 返回值输出，避免阻塞 Revit 主线程。"
        "查图纸时默认保持 include_viewport_centers=False；"
        "对于任何未单独封装的 Revit API，可调用 revit_run_python 在 Revit 主线程执行 IronPython 3.4 代码并将返回值赋给 result。"
    ),
)

revit = RevitBridgeClient()

# 工具出错时把原因原文交给 AI：mcp 2.x 对普通异常只返回「Error executing tool xxx」，原因被藏在服务端日志里
try:
    from mcp.server.mcpserver.exceptions import ToolError as _ToolError
except ImportError:
    try:
        from mcp.server.fastmcp.exceptions import ToolError as _ToolError
    except ImportError:
        _ToolError = RuntimeError

import functools as _functools

_orig_tool = mcp.tool


def _safe_tool(*dargs, **dkw):
    deco = _orig_tool(*dargs, **dkw)

    def wrap(fn):
        @_functools.wraps(fn)
        def inner(*a, **k):
            try:
                return fn(*a, **k)
            except _ToolError:
                raise
            except Exception as e:  # noqa: BLE001
                raise _ToolError(str(e)) from e
        return deco(inner)
    return wrap


mcp.tool = _safe_tool


def _j(obj: Any) -> str:
    return json.dumps(obj, ensure_ascii=False, indent=2)


# ===========================================================================
# 0. 多开 Revit 实例发现与切换
# ===========================================================================

@mcp.tool()
def revit_list_instances() -> str:
    """列出本机所有正在运行且开启「天河落 AI 助手 MCP」的 Revit 2018-2026 实例（端口、年份、活动文档名、权限级别）。"""
    return _j({"instances": revit.discover_instances()})


@mcp.tool()
def revit_select_instance(
    port: Optional[int] = None,
    revit_year: Optional[str] = None,
    doc_contains: Optional[str] = None,
) -> str:
    """切换当前要操控的 Revit 实例（多开 Revit 时按端口号、年份或文档名关键词选择）。"""
    return _j(revit.select_instance(port=port, revit_year=revit_year, doc_contains=doc_contains))


# ===========================================================================
# 1. 文档与项目全景
# ===========================================================================

@mcp.tool()
def revit_get_project_overview() -> str:
    """获取当前活动 Revit 文档全景：版本号、标题、路径、工作共享状态、项目信息、当前活动视图及所有已打开文档。"""
    return _j(revit.call("get_project_overview"))


@mcp.tool()
def revit_list_levels() -> str:
    """列出当前项目所有标高（ID、名称、标高 mm）。"""
    return _j(revit.call("list_levels"))


@mcp.tool()
def revit_list_grids() -> str:
    """列出当前项目所有轴网（ID、轴号、起终点坐标 mm）。"""
    return _j(revit.call("list_grids"))


@mcp.tool()
def revit_list_links() -> str:
    """列出当前项目所有 Revit 链接模型与导入/链接的 CAD 图纸。"""
    return _j(revit.call("list_links"))


@mcp.tool()
def revit_list_worksets_phases_options() -> str:
    """列出项目所有阶段（Phases）、工作集（Worksets）和设计选项（Design Options）。"""
    return _j(revit.call("list_worksets_phases_options"))


@mcp.tool()
def revit_save_document(save_as_path: Optional[str] = None, overwrite: bool = True) -> str:
    """保存当前 Revit 文档；传入 save_as_path（.rvt 完整路径）则另存为。"""
    return _j(revit.call("save_document", {"saveAsPath": save_as_path, "overwrite": overwrite}))


@mcp.tool()
def revit_set_active_view(view_id: Optional[int] = None, view_name: Optional[str] = None) -> str:
    """将 Revit 当前活动视图切换到指定 view_id 或 view_name。"""
    return _j(revit.call("set_active_view", {"viewId": view_id, "viewName": view_name}))


# ===========================================================================
# 2. 全要素深度查询、选择集与管网拓扑
# ===========================================================================

@mcp.tool()
def revit_query_elements(
    category: Optional[str] = None,
    family_contains: Optional[str] = None,
    type_contains: Optional[str] = None,
    level_name: Optional[str] = None,
    active_view_only: bool = False,
    view_id: Optional[int] = None,
    parameter_filter: Optional[Dict[str, str]] = None,
    include_parameters: bool = False,
    include_geometry: bool = True,
    limit: int = 200,
) -> str:
    """全量构件检索：支持按中英文类别（如 墙/管道/OST_Walls）、族名、类型名、标高、视图、参数值过滤，返回 ID、位置、包围盒及参数。"""
    return _j(revit.call("query_elements", {
        "category": category,
        "familyContains": family_contains,
        "typeContains": type_contains,
        "levelName": level_name,
        "activeViewOnly": active_view_only,
        "viewId": view_id,
        "parameterFilter": parameter_filter,
        "includeParameters": include_parameters,
        "includeGeometry": include_geometry,
        "limit": limit,
    }))


@mcp.tool()
def revit_get_element_details(element_ids: List[int]) -> str:
    """获取指定构件列表的完整信息：全部实例参数、全部类型参数、材质与面积体积、宿主、朝向、包围盒及 MEP 接口列表。"""
    return _j(revit.call("get_element_details", {"elementIds": element_ids}))


@mcp.tool()
def revit_get_selection() -> str:
    """获取用户在 Revit 界面中当前选中的全部构件。"""
    return _j(revit.call("get_selection"))


@mcp.tool()
def revit_set_selection(element_ids: List[int], zoom_to_fit: bool = True) -> str:
    """在 Revit 中高亮选中指定构件列表，并可自动缩放到构件位置。"""
    return _j(revit.call("set_selection", {"elementIds": element_ids, "zoomToFit": zoom_to_fit}))


@mcp.tool()
def revit_list_categories() -> str:
    """统计当前项目所有构件类别及数量分布。"""
    return _j(revit.call("list_categories"))


@mcp.tool()
def revit_list_family_types(category: Optional[str] = None, name_contains: Optional[str] = None, limit: int = 200) -> str:
    """列出项目中可用的族类型（墙/楼板/门窗/柱梁/管件/设备等），返回 typeId、familyName 和 typeName。"""
    return _j(revit.call("list_family_types", {"category": category, "nameContains": name_contains, "limit": limit}))


@mcp.tool()
def revit_trace_mep_network(element_id: int, max_nodes: int = 150) -> str:
    """从指定管道/风管/设备出发，沿 MEP 连接器自动追踪相连管网拓扑节点。"""
    return _j(revit.call("trace_mep_network", {"elementId": element_id, "maxNodes": max_nodes}))


@mcp.tool()
def revit_model_statistics() -> str:
    """获取项目宏观统计：实例数、类型数、族数、视图数、图纸数、明细表数、警告数。"""
    return _j(revit.call("model_statistics"))


# ===========================================================================
# 3. 参数批量读写与材质管理
# ===========================================================================

@mcp.tool()
def revit_set_parameters_batch(updates: List[Dict[str, Any]]) -> str:
    """单事务批量修改构件实例或类型参数。updates 格式：[{"elementId": 123, "parameters": {"注释": "A1", "高度": 3000}, "isType": false}]。"""
    return _j(revit.call("set_parameters_batch", {"updates": updates}))


@mcp.tool()
def revit_list_materials(name_contains: Optional[str] = None) -> str:
    """列出项目中所有材质及 RGB 颜色和透明度。"""
    return _j(revit.call("list_materials", {"nameContains": name_contains}))


@mcp.tool()
def revit_create_or_update_material(name: str, r: int = 180, g: int = 180, b: int = 180, transparency: int = 0) -> str:
    """新建或更新指定名称的纯色材质（自动设置着色与表面填充色）。"""
    return _j(revit.call("create_or_update_material", {"name": name, "r": r, "g": g, "b": b, "transparency": transparency}))


# ===========================================================================
# 4. 建筑、结构与机电原生建模及构件编辑
# ===========================================================================

@mcp.tool()
def revit_create_levels(levels: List[Dict[str, Any]], create_floor_plans: bool = False) -> str:
    """批量创建标高（可同时自动生成楼层平面视图）。levels 格式：[{"name": "F1", "elevation_mm": 0}, {"name": "F2", "elevation_mm": 4500}]。"""
    return _j(revit.call("create_levels", {"levels": levels, "createFloorPlans": create_floor_plans}))


@mcp.tool()
def revit_create_grids(grids: List[Dict[str, Any]]) -> str:
    """批量创建轴网。grids 格式：[{"name": "1", "start_mm": [0, -2000], "end_mm": [0, 20000]}]。"""
    return _j(revit.call("create_grids", {"grids": grids}))


@mcp.tool()
def revit_create_walls(walls: List[Dict[str, Any]]) -> str:
    """批量创建原生墙体（按 thickness_mm 自动匹配或复制墙类型）。格式：[{"start_mm":[0,0], "end_mm":[6000,0], "levelName":"F1", "height_mm":3600, "thickness_mm":200}]。"""
    return _j(revit.call("create_walls", {"walls": walls}))


@mcp.tool()
def revit_create_floors(floors: List[Dict[str, Any]]) -> str:
    """批量创建原生楼板（支持 openings_mm 开洞）。格式：[{"levelName":"F1", "boundary_mm":[[0,0],[10000,0],[10000,8000],[0,8000]], "openings_mm":[...]}]。"""
    return _j(revit.call("create_floors", {"floors": floors}))


@mcp.tool()
def revit_place_family_instances(instances: List[Dict[str, Any]]) -> str:
    """批量放置原生族实例（门窗/柱/梁/设备/家具）。支持 hostId（门窗插墙）、structuralType(Column/Beam/Footing/NonStructural)、rotation_deg 和 parameters。"""
    return _j(revit.call("place_family_instances", {"instances": instances}))


@mcp.tool()
def revit_create_mep_curves(curves: List[Dict[str, Any]]) -> str:
    """批量创建机电管线（kind: pipe/duct/cabletray/conduit）。格式：[{"kind":"pipe","start_mm":[0,0,3000],"end_mm":[8000,0,3000],"diameter_mm":150,"levelName":"F1"}]。"""
    return _j(revit.call("create_mep_curves", {"curves": curves}))


@mcp.tool()
def revit_create_rooms(rooms: List[Dict[str, Any]]) -> str:
    """批量创建房间。格式：[{"levelName":"F1", "location_mm":[3000,3000], "name":"办公室", "number":"101"}]。"""
    return _j(revit.call("create_rooms", {"rooms": rooms}))


@mcp.tool()
def revit_edit_elements(
    operation: str,
    element_ids: List[int],
    translation_mm: Optional[List[float]] = None,
    axis_origin_mm: Optional[List[float]] = None,
    angle_deg: Optional[float] = None,
) -> str:
    """批量编辑构件（operation: move / copy / rotate / delete / pin / unpin / join / unjoin）。"""
    return _j(revit.call("edit_elements", {
        "operation": operation,
        "elementIds": element_ids,
        "translation_mm": translation_mm,
        "axisOrigin_mm": axis_origin_mm,
        "angle_deg": angle_deg,
    }))


# ===========================================================================
# 5. 族管理
# ===========================================================================

@mcp.tool()
def revit_list_loaded_families(category: Optional[str] = None, name_contains: Optional[str] = None, limit: int = 200) -> str:
    """列出项目已载入的所有族及其类型列表。"""
    return _j(revit.call("list_loaded_families", {"category": category, "nameContains": name_contains, "limit": limit}))


@mcp.tool()
def revit_load_family(rfa_path: str, overwrite_parameters: bool = False) -> str:
    """将本地 .rfa 族文件载入当前项目。"""
    return _j(revit.call("load_family", {"rfaPath": rfa_path, "overwriteParameters": overwrite_parameters}))


@mcp.tool()
def revit_duplicate_family_type(source_type_id: int, new_type_name: str, parameters: Optional[Dict[str, Any]] = None) -> str:
    """复制已有族类型并写入新尺寸/参数（如按 CAD 门窗尺寸动态建新门窗类型）。"""
    return _j(revit.call("duplicate_family_type", {
        "sourceTypeId": source_type_id,
        "newTypeName": new_type_name,
        "parameters": parameters,
    }))


# ===========================================================================
# 6. 视图、图纸、明细表与标注出图
# ===========================================================================

@mcp.tool()
def revit_list_views(view_type: Optional[str] = None, name_contains: Optional[str] = None, include_templates: bool = False) -> str:
    """列出项目所有视图（FloorPlan/Section/Elevation/ThreeD/DraftingView/Legend 等）。"""
    return _j(revit.call("list_views", {"viewType": view_type, "nameContains": name_contains, "includeTemplates": include_templates}))


@mcp.tool()
def revit_create_view(
    kind: str = "3d",
    name: Optional[str] = None,
    level_name: Optional[str] = None,
    source_view_id: Optional[int] = None,
    scale: Optional[int] = None,
    section_box_min_mm: Optional[List[float]] = None,
    section_box_max_mm: Optional[List[float]] = None,
) -> str:
    """创建视图（kind: 3d / floorplan / drafting / duplicate），支持三维剖面框与比例设置。"""
    return _j(revit.call("create_view", {
        "kind": kind,
        "name": name,
        "levelName": level_name,
        "sourceViewId": source_view_id,
        "scale": scale,
        "sectionBoxMin_mm": section_box_min_mm,
        "sectionBoxMax_mm": section_box_max_mm,
    }))


@mcp.tool()
def revit_set_view_overrides(
    element_ids: List[int],
    mode: str = "color",
    view_id: Optional[int] = None,
    r: Optional[int] = None,
    g: Optional[int] = None,
    b: Optional[int] = None,
    transparency: int = -1,
) -> str:
    """控制视图中构件的显隐、隔离、上色与透明（mode: color/hide/unhide/isolate/reset_temp/reset_override）。"""
    return _j(revit.call("set_view_overrides", {
        "elementIds": element_ids,
        "mode": mode,
        "viewId": view_id,
        "r": r,
        "g": g,
        "b": b,
        "transparency": transparency,
    }))


@mcp.tool()
def revit_list_sheets(
    name_contains: Optional[str] = None,
    include_viewport_centers: bool = False,
    limit: int = 200,
) -> str:
    """列出项目所有图纸（图号、图名及视口清单）。注意：默认不计算未打开图纸的视口几何中心以保持毫秒级响应。"""
    return _j(revit.call("list_sheets", {
        "nameContains": name_contains,
        "includeViewportCenters": include_viewport_centers,
        "limit": limit,
    }))


@mcp.tool()
def revit_create_sheet_and_place_views(
    sheet_number: str,
    sheet_name: str,
    title_block_contains: Optional[str] = None,
    view_placements: Optional[List[Dict[str, Any]]] = None,
) -> str:
    """新建图纸并自动将视图排布成视口。view_placements 格式：[{"viewId": 123, "center_mm": [300, 250]}]。"""
    return _j(revit.call("create_sheet_and_place_views", {
        "sheetNumber": sheet_number,
        "sheetName": sheet_name,
        "titleBlockContains": title_block_contains,
        "viewPlacements": view_placements or [],
    }))


@mcp.tool()
def revit_list_schedules() -> str:
    """列出项目所有明细表（ID 与名称）。"""
    return _j(revit.call("list_schedules"))


@mcp.tool()
def revit_read_schedule(schedule_id: Optional[int] = None, schedule_name: Optional[str] = None, max_rows: int = 500) -> str:
    """读取明细表的完整行列单元格数据。"""
    return _j(revit.call("read_schedule", {"scheduleId": schedule_id, "scheduleName": schedule_name, "maxRows": max_rows}))


@mcp.tool()
def revit_annotate_elements(
    kind: str,
    view_id: Optional[int] = None,
    element_ids: Optional[List[int]] = None,
    add_leader: bool = False,
    notes: Optional[List[Dict[str, Any]]] = None,
    lines: Optional[List[Dict[str, Any]]] = None,
) -> str:
    """批量创建视图注释：kind=tag（批量标记构件）/ text（文字注释 notes=[{location_mm,text}]）/ detail_lines（详图线 lines=[{start_mm,end_mm}]）。"""
    return _j(revit.call("annotate_elements", {
        "kind": kind,
        "viewId": view_id,
        "elementIds": element_ids or [],
        "addLeader": add_leader,
        "notes": notes or [],
        "lines": lines or [],
    }))


# ===========================================================================
# 7. QA 质量审查、导图视觉复核与成果导出
# ===========================================================================

@mcp.tool()
def revit_get_warnings(limit: int = 100) -> str:
    """读取项目全部模型警告（重叠墙、错位、未连接等），按类型汇总并返回出错构件 ID。"""
    return _j(revit.call("get_warnings", {"limit": limit}))


@mcp.tool()
def revit_audit_purgeable_elements() -> str:
    """审计项目中所有可清除的未使用族/类型（调用 Revit 原生 PerformanceAdviser；超大模型耗时较长，建议仅按需调用）。"""
    return _j(revit.call("audit_purgeable_elements"))


@mcp.tool()
def revit_export_view_image(
    view_id: Optional[int] = None,
    output_dir: Optional[str] = None,
    file_prefix: Optional[str] = None,
    pixel_size: int = 1600,
) -> str:
    """导出指定视图（或当前视图）的高清 PNG 图片，供 AI 进行三维/平面/立面视觉复核。"""
    return _j(revit.call("export_view_image", {
        "viewId": view_id,
        "outputDir": output_dir,
        "filePrefix": file_prefix,
        "pixelSize": pixel_size,
    }))


@mcp.tool()
def revit_export_cad_or_pdf(
    format: str = "dwg",
    view_ids: Optional[List[int]] = None,
    output_dir: Optional[str] = None,
    file_prefix: str = "export",
    combine: bool = True,
) -> str:
    """批量导出视图/图纸为 DWG、PDF（Revit 2022+）或 IFC。"""
    return _j(revit.call("export_cad_or_pdf", {
        "format": format,
        "viewIds": view_ids or [],
        "outputDir": output_dir,
        "filePrefix": file_prefix,
        "combine": combine,
    }))


# ===========================================================================
# 8. 天河落插件生态联动 + 全权限 Revit API 兜底引擎
# ===========================================================================

@mcp.tool()
def thl_list_plugins() -> str:
    """列出当前 Revit 中已安装的所有天河落（THL）插件清单（含名称、功能说明、版本与脚本路径）。"""
    return _j(revit.call("thl_list_plugins"))


@mcp.tool()
def thl_run_plugin(plugin_id: str, args: Optional[Dict[str, Any]] = None) -> str:
    """直接调用执行已安装的指定天河落插件（需要 Revit 控制面板处于全权限模式 Full）。"""
    return _j(revit.call("thl_run_plugin", {"pluginId": plugin_id, "args": args or {}}, timeout=300.0))


@mcp.tool()
def revit_run_python(code: str, args: Optional[Dict[str, Any]] = None) -> str:
    """全权限 Revit API 执行器：复用天河落内置 IronPython 3.4 在 Revit 主线程执行任意 Python 代码。
    预置变量：doc, uidoc, uiapp, DB, UI, params；把返回值赋给变量 `result` 即可 JSON 传回。
    注意：修改模型需自行开启 DB.Transaction；需要 Revit 控制面板处于全权限模式 Full。"""
    return _j(revit.call("revit_run_python", {"code": code, "args": args or {}}, timeout=300.0))


# ===========================================================================
# 9. CAD 图纸直读与智能翻模引擎（DWG/DXF 解析 + 高清渲染）
# ===========================================================================

@mcp.tool()
def cad_convert_dwg_to_dxf(dwg_path: str, output_dir: Optional[str] = None, oda_exe: Optional[str] = None) -> str:
    """调用本地 ODA File Converter 将 .dwg 图纸无损转换为标准 .dxf 文件以供精确解析。"""
    return _j(cad_engine.convert_dwg_to_dxf(dwg_path, output_dir=output_dir, oda_exe=oda_exe))


@mcp.tool()
def cad_inspect_overview(dxf_path: str, output_png: Optional[str] = None) -> str:
    """全景扫描 DXF 图纸：返回所有图层统计、总包围盒、自动识别的图框区域、文字样例，并渲染总览 PNG 供 AI 看图定位。"""
    return _j(cad_engine.inspect_cad_overview(dxf_path, output_png=output_png))


@mcp.tool()
def cad_render_region(
    dxf_path: str,
    bbox: List[float],
    layers: Optional[List[str]] = None,
    output_png: Optional[str] = None,
) -> str:
    """裁剪并高清渲染 DXF 指定图框区域 [min_x, min_y, max_x, max_y] 为 PNG，供多模态 AI 逐层逐面精读。"""
    return _j(cad_engine.render_cad_region(dxf_path, bbox=bbox, layers=layers, output_png=output_png))


@mcp.tool()
def cad_extract_grids_and_levels(
    dxf_path: str,
    bbox: Optional[List[float]] = None,
    grid_layers: Optional[List[str]] = None,
) -> str:
    """从 DXF 精确提取轴网线坐标（水平/竖直轴线）与立面/剖面标高清单（mm）。"""
    return _j(cad_engine.extract_grids_and_levels(dxf_path, bbox=bbox, grid_layers=grid_layers))


@mcp.tool()
def cad_extract_plan_elements(
    dxf_path: str,
    bbox: Optional[List[float]] = None,
    wall_layers: Optional[List[str]] = None,
    column_layers: Optional[List[str]] = None,
    min_wall_thick_mm: float = 80.0,
    max_wall_thick_mm: float = 500.0,
) -> str:
    """从 DXF 平面图框精确提取双线墙中心线与墙厚、矩形柱截面尺寸及门窗编号文字坐标，可直接喂给 revit_create_walls 等工具翻模。"""
    return _j(cad_engine.extract_plan_elements(
        dxf_path,
        bbox=bbox,
        wall_layers=wall_layers,
        column_layers=column_layers,
        min_wall_thick_mm=min_wall_thick_mm,
        max_wall_thick_mm=max_wall_thick_mm,
    ))


def main() -> None:
    parser = argparse.ArgumentParser(description="天河落全量 Revit + CAD 通用 MCP Server")
    parser.add_argument("--http", action="store_true", help="使用 Streamable HTTP 模式启动（供 ChatGPT / 远程 MCP 客户端连接）")
    parser.add_argument("--sse", action="store_true", help="使用 SSE 模式启动")
    parser.add_argument("--host", default="127.0.0.1", help="HTTP/SSE 监听地址（默认 127.0.0.1）")
    parser.add_argument("--port", type=int, default=18080, help="HTTP/SSE 监听端口（默认 18080）")
    args = parser.parse_args()

    if args.http:
        mcp.run(transport="streamable-http", host=args.host, port=args.port)
    elif args.sse:
        mcp.run(transport="sse", host=args.host, port=args.port)
    else:
        mcp.run(transport="stdio")


if __name__ == "__main__":
    main()
