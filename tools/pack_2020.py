"""把 python-src/<id>/script.py 展开 include 后打成插件包（plugin.json 的 revit 取下面 PLUGINS 表里的适用范围，一般是 2018-2026）。
用法：python tools/pack_2020.py [--install]   输出 dist2020/<id>_<version>.thlp；--install 同时解到本机 %AppData%\Tianheluo\Revit2020\plugins\<id>
"""
import json, os, pathlib, re, sys, ast, hashlib
import detzip

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "dist2020"
INCLUDE_RE = re.compile(r"^# @include (\S+)\s*$", re.M)
# id -> (名称, 分类, 版本, 图标字, 适用 Revit)
# 所有 Python 插件 2018~2026 共用一份脚本：新旧 API 差异都在 _shared/compat.py / compat2020.py 里按「接口在不在」处理，
# 不按年份分版本。同一个包同时上 plugins.json（2025/2026 宿主）和 plugins2020.json（2018~2024 宿主）。
# 「适用 Revit」写宿主认得的范围（如 2018-2026）；只有确实用到某年份才有的接口、又没法降级的才缩小范围（mep-vt-kit：建视图样板要 2020+）。
# 用 tools/check_plugin_years.py（C#）和 tools/api_year_scan.py（Python）核对各年份接口。
PLUGINS = {
    "assembly-sheets": ("装配体一键出图", "图纸与导出", "0.1.2", "装", "2018-2026"),
    "cad-align": ("CAD 链接自动对位", "协同与对接", "0.2.0", "位", "2018-2026"),
    "cad-to-mep": ("CAD 线生成管线", "机电管线", "0.1.2", "线", "2018-2026"),
    "color-by-param": ("按参数值着色", "视图与显示", "0.1.1", "色", "2018-2026"),
    "control-points": ("控制点坐标表", "场地与道路", "0.1.4", "点", "2018-2026"),
    "crop-fit": ("裁剪框贴合构件", "视图与显示", "0.2.0", "裁", "2018-2026"),
    "dim-auto": ("按类别自动标尺寸", "标注与标记", "0.1.1", "尺", "2018-2026"),
    "duct-elev": ("排管标高批量调整", "井与排管", "0.2.4", "标", "2018-2026"),
    "dup-instances": ("重叠重复构件清理", "模型检查与清理", "0.1.1", "叠", "2018-2026"),
    "dup-types": ("重复类型查找合并", "模型检查与清理", "0.1.1", "重", "2018-2026"),
    "export-dwg": ("图纸批量导出", "图纸与导出", "0.8.5", "DWG", "2018-2026"),
    "export-nwc": ("模型导出 NWC", "图纸与导出", "0.3.2", "NWC", "2018-2026"),
    "family-param-dim": ("族尺寸参数化", "参数与族", "0.1.4", "尺", "2018-2026"),
    "family-rename": ("族与类型批量改名", "参数与族", "0.2.0", "名", "2018-2026"),
    "hanger-auto": ("支吊架布置", "机电管线", "0.2.0", "架", "2018-2026"),
    "join-batch": ("批量连接 / 取消连接", "结构与钢筋", "0.2.0", "连", "2018-2026"),
    "legend-maker": ("按类别建图例", "标注与标记", "0.1.1", "例", "2018-2026"),
    "mep-audit": ("机电模型体检", "机电管线", "0.1.1", "检", "2018-2026"),
    "mep-clean": ("管线清理", "机电管线", "0.1.1", "清", "2018-2026"),
    "mep-vt-kit": ("机电过滤器与视图样板", "机电管线", "0.1.1", "板", "2020-2026"),
    "model-diff": ("模型变化对比", "模型检查与清理", "0.1.1", "变", "2018-2026"),
    "model-lint": ("模型规则质检", "模型检查与清理", "0.1.1", "规", "2018-2026"),
    "param-combine": ("参数组合填写", "参数与族", "0.2.0", "组", "2018-2026"),
    "param-lookup": ("对照表填参数", "参数与族", "0.1.1", "对", "2018-2026"),
    "pile-cushion": ("松木桩垫层布置", "井与排管", "0.5.3", "桩", "2018-2026"),
    "pipe-merge": ("直管段合并", "机电管线", "0.1.1", "并", "2018-2026"),
    "pipe-support": ("管道支墩布置", "井与排管", "0.2.0", "墩", "2018-2026"),
    "qty-summary": ("分层分类工程量汇总", "工程量统计", "0.2.0", "汇", "2018-2026"),
    "quantity-export": ("框选提量", "工程量统计", "0.5.3", "量", "2018-2026"),
    "rebar-3d-view": ("钢筋实体显示", "结构与钢筋", "0.2.1", "筋", "2018-2026"),
    "rebar-cage": ("柱基础快速配筋", "结构与钢筋", "0.3.3", "配", "2018-2026"),
    "rfi-pack": ("RFI 取证包", "井与排管", "0.1.1", "证", "2018-2026"),
    "room-tag-place": ("房间标记归位", "标注与标记", "0.2.0", "房", "2018-2026"),
    "section-check": ("剖面一致性校核", "图纸与导出", "0.1.2", "剖", "2018-2026"),
    "select-by-value": ("按参数值筛选选择", "参数与族", "0.2.0", "筛", "2018-2026"),
    "sheet-organize": ("图纸归类编号", "井大样出图", "0.6.11", "归", "2018-2026"),
    "sheet-pack": ("视图自动排版上图", "图纸与导出", "0.1.1", "排", "2018-2026"),
    "sheet-preview": ("图纸快速预览", "图纸与导出", "0.1.3", "览", "2018-2026"),
    "slab-chairs": ("楼板马凳筋布置", "结构与钢筋", "0.2.0", "凳", "2018-2026"),
    "snap-to-face": ("构件贴面落位", "机电管线", "0.2.0", "贴", "2018-2026"),
    "tag-align": ("标记对齐排布", "标注与标记", "0.1.1", "齐", "2018-2026"),
    "tag-auto": ("按类别自动标记", "标注与标记", "0.1.1", "标", "2018-2026"),
    "tag-tidy": ("标记整理", "标注与标记", "0.1.11", "整", "2018-2026"),
    "view-maker": ("批量建视图", "视图与显示", "0.1.1", "建", "2018-2026"),
    "well-annotate": ("井大样标注", "井大样出图", "0.3.43", "标", "2018-2026"),
    "well-audit": ("井大样体检", "井大样出图", "0.2.4", "检", "2018-2026"),
    "well-config": ("井大样项目配置", "井大样出图", "0.1.3", "项", "2018-2026"),
    "well-duct-diff": ("井接入排管高差更新", "井与排管", "0.1.2", "差", "2018-2026"),
    "well-family-guard": ("井族体检", "井与排管", "0.1.4", "族", "2018-2026"),
    "well-gap-dim": ("井间距自动标注", "井与排管", "0.2.5", "距", "2018-2026"),
    "well-number": ("构件编号", "参数与族", "0.3.2", "号", "2018-2026"),
    "well-param-sync": ("井参数同步", "井与排管", "0.1.4", "同", "2018-2026"),
    "well-sheet-fit": ("井图比例排版", "井大样出图", "0.1.6", "比", "2018-2026"),
    "well-sheet-no": ("井图号重编", "井大样出图", "0.1.9", "号", "2018-2026"),
    "well-sheets": ("井展开图生成", "井大样出图", "0.5.19", "展", "2018-2026"),
    "well-spec-table": ("井规格表", "井大样出图", "0.1.7", "规", "2018-2026"),
    "well-sync": ("井大样变动同步", "井大样出图", "0.1.4", "同", "2018-2026"),
    "well-zone": ("井分区标记", "井与排管", "0.1.8", "区", "2018-2026"),
    "zone-sheets": ("分区出图与图纸信息", "图纸与导出", "0.1.2", "分", "2018-2026"),
    "news-nook": ("摸鱼资讯", "工位小工具", "0.1.1", "讯", "2018-2026"),
    "desk-pulse": ("工位操 · 久坐提醒", "工位小工具", "0.1.0", "操", "2018-2026"),
    "desk-cat": ("工位猫", "工位小工具", "0.1.0", "猫", "2018-2026"),
    "task-hud": ("毒舌待办", "工位小工具", "0.1.0", "办", "2018-2026"),
    "word-float": ("摸鱼背单词", "工位小工具", "0.1.0", "词", "2018-2026"),
    "clip-hub": ("剪贴板历史", "工位小工具", "0.1.0", "剪", "2018-2026"),
    "view-snap": ("视图截图标注", "视图与显示", "0.1.0", "截", "2018-2026"),
    "sheet-qr": ("图纸验版二维码", "图纸与导出", "0.1.1", "码", "2018-2026"),
    "web-preview": ("模型网页预览漫游", "图纸与导出", "0.1.0", "网", "2018-2026"),
    "energy-score": ("围护结构能耗粗评", "模型检查与清理", "0.1.1", "能", "2018-2026"),
    "model-patrol": ("模型巡检视点", "模型检查与清理", "0.1.1", "巡", "2018-2026"),
    "bi-feed": ("Power BI 数据源", "协同与对接", "0.1.1", "数", "2018-2026"),
    "clash-back": ("Navisworks 碰撞回传", "协同与对接", "0.1.0", "碰", "2018-2026"),
    "lan-view": ("局域网扫码看模型", "协同与对接", "0.1.1", "扫", "2018-2026"),
    "proj-vault": ("项目文件柜", "协同与对接", "0.1.1", "柜", "2018-2026"),
    "submit-log": ("报审记录台账", "协同与对接", "0.1.1", "审", "2018-2026"),
    "code-check": ("规范条文校核", "模型检查与清理", "0.1.1", "规", "2018-2026"),
    "model-health": ("模型体检报告", "模型检查与清理", "0.1.1", "检", "2018-2026"),
    "clearance-check": ("净高与覆土检查", "机电管线", "0.1.1", "净", "2018-2026"),
    "family-lib": ("常用族库一键载入", "参数与族", "0.2.0", "族", "2018-2026"),
    "param-bind": ("共享参数批量添加", "参数与族", "0.1.1", "参", "2018-2026"),
    "pipe-profile": ("管网纵断面图", "井与排管", "0.1.1", "纵", "2018-2026"),
    "survey-topo": ("测量点生成地形", "场地与道路", "0.3.0", "地", "2018-2026"),
    "text-replace": ("文字批量查找替换", "标注与标记", "0.2.0", "替", "2018-2026"),
    "filter-copy": ("视图过滤器复制", "视图与显示", "0.1.0", "滤", "2018-2026"),
    "vt-transfer": ("视图样板跨项目传递", "视图与显示", "0.1.0", "样", "2018-2026"),
    "unhide-all": ("显示视图隐藏构件", "视图与显示", "0.1.0", "显", "2018-2026"),
    "pipe-slope": ("管道坡度检查", "机电管线", "0.2.0", "坡", "2018-2026"),
    "cost-estimate": ("单价表造价估算", "工程量统计", "0.1.0", "价", "2018-2026"),
    "level-change": ("构件换标高（位置不动）", "参数与族", "0.2.0", "层", "2018-2026"),
    "where-visible": ("构件出现在哪些图纸", "图纸与导出", "0.1.0", "哪", "2018-2026"),
    "section-box-fit": ("局部三维剖切框", "视图与显示", "0.2.1", "框", "2018-2026"),
    "crop-copy": ("裁剪区域复制到视图", "视图与显示", "0.1.0", "范", "2018-2026"),
    "filter-audit": ("视图过滤器使用情况", "视图与显示", "0.1.0", "查", "2018-2026"),
    "room-mass": ("房间生成体块", "视图与显示", "0.1.0", "块", "2018-2026"),
    "lpd-calc": ("照明功率密度计算", "机电管线", "0.2.0", "照", "2018-2026"),
    "workset-check": ("工作集归属检查", "模型检查与清理", "0.1.0", "集", "2018-2026"),
    "space-from-rooms": ("按链接房间建空间", "机电管线", "0.2.0", "间", "2018-2026"),
    "door-swing": ("门开启方向填写", "参数与族", "0.2.0", "门", "2018-2026"),
    "datum-tidy": ("轴网标高整理", "视图与显示", "0.1.0", "轴", "2018-2026"),
    "graphics-reset": ("清除视图图形替换", "视图与显示", "0.1.0", "清", "2018-2026"),
    "filter-by-value": ("按参数值批量建过滤器", "视图与显示", "0.2.0", "建", "2018-2026"),
    "match-elevation": ("管线标高对齐", "机电管线", "0.1.0", "平", "2018-2026"),
    "views-by-workset": ("按工作集建三维视图", "视图与显示", "0.2.0", "视", "2018-2026"),
    "highlight-sel": ("所选高亮其余灰显", "视图与显示", "0.1.0", "亮", "2018-2026"),
    "sel-sum": ("选中构件长度面积合计", "工程量统计", "0.1.0", "计", "2018-2026"),
    "element-inspect": ("构件信息导出", "参数与族", "0.1.0", "息", "2018-2026"),
    "finish-base": ("饰面墙基层写入", "砌体与装修", "0.2.0", "饰", "2018-2026"),
    "qty-fill": ("数量参数统一填写", "工程量统计", "0.1.0", "量", "2018-2026"),
    "fill-blank": ("空参数批量补横杠", "参数与族", "0.2.0", "空", "2018-2026"),
    "model-cleanup": ("模型清理瘦身", "模型检查与清理", "0.3.0", "清", "2018-2026"),
    "sheet-print": ("图纸批量打印", "图纸与导出", "0.1.0", "印", "2018-2026"),
    "diffuser-ceiling": ("风口贴吊顶", "机电管线", "0.1.0", "顶", "2018-2026"),
    "door-rooms": ("门两侧房间写入", "参数与族", "0.2.0", "门", "2018-2026"),
    "scope-box-audit": ("范围框使用情况", "模型检查与清理", "0.1.0", "框", "2018-2026"),
    "pipe-connect": ("管线自动连接", "机电管线", "0.2.0", "接", "2018-2026"),
    "fitting-prefs": ("管件选择设置", "机电管线", "0.1.0", "件", "2018-2026"),
    "rule-report": ("细则检查报告", "模型检查与清理", "0.1.1", "细", "2018-2026"),
    "assembly-auto": ("部件自动生成标注", "图纸与导出", "0.2.0", "部", "2018-2026"),
    "mep-arrange": ("管综断面排布出图", "机电管线", "0.1.1", "综", "2018-2026"),
    "well-round": ("圆井异形井大样", "井大样出图", "0.1.0", "圆", "2018-2026"),
    "gim-family": ("电网 GIM 转族", "参数与族", "0.1.1", "G", "2018-2026"),
    "circuit-name": ("回路负荷名称生成", "参数与族", "0.2.0", "路", "2018-2026"),
    "schedule-headers": ("明细表表头批量改", "图纸与导出", "0.2.0", "表", "2018-2026"),
    "cad-audit": ("CAD 导入链接清点", "模型检查与清理", "0.1.0", "清", "2018-2026"),
    "annotation-visibility": ("注释可见性控制", "视图与显示", "0.3.1", "注", "2018-2026"),
    "select-by-family-type": ("按族类型筛选构件", "参数与族", "0.1.0", "按", "2018-2026"),
    "beam-end-disallow-join": ("梁端点连接设置", "结构与钢筋", "0.2.0", "梁", "2018-2026"),
    "beam-split-at-cross": ("梁交点打断", "结构与钢筋", "0.1.4", "梁", "2018-2026"),
    "project-element-count": ("项目构件统计", "工程量统计", "0.1.0", "构", "2018-2026"),
    "show-grids-basepoint-3d": ("三维轴网与基点显示控制", "视图与显示", "0.2.0", "三", "2022-2026"),
    "vt-usage": ("视图样板使用情况", "模型检查与清理", "0.1.0", "样", "2018-2026"),
    "room-batch": ("房间清单批量创建", "参数与族", "0.3.0", "房", "2018-2026"),
    "elev-marker-clean": ("空立面符号清理", "模型检查与清理", "0.1.0", "立", "2018-2026"),
    "dim-text-copy": ("尺寸文字复制", "标注与标记", "0.1.0", "寸", "2018-2026"),
    "rev-cloud-elements": ("按构件画云线", "图纸与导出", "0.2.0", "云", "2018-2026"),
    "graphics-match": ("图形替换格式刷", "视图与显示", "0.1.0", "刷", "2018-2026"),
    "zu-cloud": ("云族库", "参数与族", "0.1.0", "云", "2018-2026"),
    "int-elevs": ("房间室内立面一键生成", "视图与显示", "0.3.2", "室", "2018-2026"),
    "line-style-purge": ("未使用线样式清理", "模型检查与清理", "0.1.0", "线", "2018-2026"),
    "text-increment": ("文字编号递增", "标注与标记", "0.2.0", "增", "2018-2026"),
    "dwg-layers": ("DWG 图层批量开关", "视图与显示", "0.1.0", "层", "2018-2026"),
    "halftone-sel": ("所选构件半色调透明", "视图与显示", "0.2.0", "淡", "2018-2026"),
    "room-callouts": ("房间放大平面批量建", "视图与显示", "0.2.0", "索", "2018-2026"),
    "cmd-search": ("命令搜索", "工位小工具", "0.1.1", "搜", "2018-2026"),
    "link-batch": ("链接批量载入管理", "协同与对接", "0.1.1", "链", "2018-2026"),
    "model-export": ("IFC 与三维格式批量导出", "图纸与导出", "0.1.1", "IFC", "2018-2026"),
    "param-swap": ("共享参数改名替换", "参数与族", "0.1.1", "换", "2018-2026"),
    "nested-params": ("嵌套族参数批量关联", "参数与族", "0.1.1", "嵌", "2018-2026"),
    "rebar-bsw": ("梁板墙批量配筋", "结构与钢筋", "0.2.0", "筋", "2018-2026"),
    "pipe-spool": ("管段预制切分下料", "机电管线", "0.1.1", "段", "2018-2026"),
    "bank-cable": ("电缆占孔与长度统计", "井与排管", "0.1.1", "缆", "2018-2026"),
    "sprinkler-layout": ("喷淋布点与连管", "机电管线", "0.2.0", "喷", "2018-2026"),
    "sprinkler-cad": ("喷淋 CAD 翻模", "机电管线", "0.1.0", "淋", "2018-2026"),
    "script-pad": ("脚本小工作台", "工位小工具", "0.1.0", "脚", "2018-2026"),
    "room-finish": ("房间装修面层生成", "砌体与装修", "0.1.1", "装", "2018-2026"),
    "infill-frame": ("二次结构布置", "砌体与装修", "0.3.0", "二", "2018-2026"),
    "brick-layout": ("砌体排砖", "砌体与装修", "0.2.0", "砌", "2018-2026"),
    "tile-layout": ("墙地砖铺贴排版", "砌体与装修", "0.2.0", "砖", "2018-2026"),
    "opening-detail": ("门窗大样与门窗表", "图纸与导出", "0.1.4", "窗", "2018-2026"),
    "car-ramp": ("汽车坡道生成", "场地与道路", "0.2.0", "坡", "2018-2026"),
    "legend-labels": ("图例构件批量标注", "标注与标记", "0.1.0", "例", "2018-2026"),
    "dim-freeze": ("尺寸标注冻结", "标注与标记", "0.1.0", "冻", "2018-2026"),
    "sheet-layout": ("图纸布局对齐与复制", "图纸与导出", "0.1.1", "齐", "2018-2026"),
    "rev-manager": ("修订云线管理", "图纸与导出", "0.1.1", "修", "2018-2026"),
    "excel-table": ("Excel 表格放进图纸", "图纸与导出", "0.1.1", "表", "2018-2026"),
    "sheet-qa": ("图纸签发前检查", "图纸与导出", "0.1.1", "签", "2018-2026"),
    "bulk-rename": ("批量改名（全类型）", "参数与族", "0.1.1", "名", "2018-2026"),
    "param-grid": ("参数表格直接编辑", "参数与族", "0.1.1", "格", "2018-2026"),
    "param-flow": ("参数搬运与文字处理", "参数与族", "0.1.1", "搬", "2018-2026"),
    "match-props": ("属性格式刷", "参数与族", "0.1.1", "刷", "2018-2026"),
    "schedule-kit": ("明细表批量工具", "工程量统计", "0.1.1", "册", "2018-2026"),
    "layer-text": ("构造做法写成文字", "参数与族", "0.1.1", "层", "2018-2026"),
    "param-audit": ("项目参数清点清理", "参数与族", "0.1.1", "清", "2018-2026"),
    "cad-to-model": ("CAD 图纸翻模", "协同与对接", "0.1.1", "翻", "2018-2026"),
    "keynote-edit": ("注释记号表编辑", "标注与标记", "0.1.1", "记", "2018-2026"),
    "dim-line": ("沿线标尺寸", "标注与标记", "0.1.1", "沿", "2018-2026"),
    "dim-tidy": ("尺寸标注整理", "标注与标记", "0.2.0", "理", "2018-2026"),
    "spot-batch": ("高程点坐标点批量标注", "标注与标记", "0.1.1", "高", "2018-2026"),
    "anno-copy": ("注释复制到其他视图", "标注与标记", "0.1.1", "贴", "2018-2026"),
    "style-merge": ("文字尺寸样式统一", "标注与标记", "0.1.1", "统", "2018-2026"),
    "note-kit": ("常用说明与参数文字", "标注与标记", "0.1.1", "说", "2018-2026"),
    "text-io": ("图面文字导出翻译回写", "标注与标记", "0.1.1", "译", "2018-2026"),
    "quick-section": ("快速剖面", "视图与显示", "0.1.1", "剖", "2018-2026"),
    "vis-across": ("多视图批量显隐", "视图与显示", "0.1.1", "隐", "2018-2026"),
    "why-hidden": ("构件为什么看不见", "视图与显示", "0.1.1", "找", "2018-2026"),
    "view-marks": ("剖面立面符号整理", "视图与显示", "0.1.1", "符", "2018-2026"),
    "view-batch": ("视图批量设置与复制", "视图与显示", "0.1.1", "批", "2018-2026"),
    "view-sync": ("视图同步与跳转", "视图与显示", "0.1.1", "步", "2018-2026"),
    "doc-copy": ("跨项目复制", "协同与对接", "0.1.2", "搬", "2018-2026"),
    "warn-center": ("警告中心", "模型检查与清理", "0.1.1", "警", "2018-2026"),
    "bulk-purge": ("多余内容批量删除", "模型检查与清理", "0.1.2", "删", "2018-2026"),
    "owner-check": ("构件归属查询", "协同与对接", "0.1.1", "谁", "2018-2026"),
    "family-slim": ("族体积检查瘦身", "参数与族", "0.1.1", "瘦", "2018-2026"),
    "family-batch": ("族文件批量处理", "参数与族", "0.1.2", "批", "2018-2026"),
    "family-catalog": ("族类型表导入导出", "参数与族", "0.1.1", "表", "2018-2026"),
    "family-palette": ("族快捷面板", "参数与族", "0.1.1", "板", "2018-2026"),
    "material-kit": ("材质管理", "参数与族", "0.1.1", "材", "2018-2026"),
    "select-kit": ("选择工具箱", "工位小工具", "0.1.1", "选", "2018-2026"),
    "align-kit": ("构件对齐与排布", "工位小工具", "0.1.2", "齐", "2018-2026"),
    "find-all": ("全模型搜索", "工位小工具", "0.1.1", "搜", "2018-2026"),
    "pick-number": ("点选编号", "参数与族", "0.1.1", "点", "2018-2026"),
    "room-dept": ("部门面积汇总", "工程量统计", "0.1.1", "部", "2018-2026"),
    "quick-tools": ("快捷小操作", "工位小工具", "0.1.1", "捷", "2018-2026"),
    "clash-any": ("任意类别碰撞检查", "模型检查与清理", "0.1.1", "撞", "2018-2026"),
    "issue-board": ("模型问题看板", "协同与对接", "0.1.1", "题", "2018-2026"),
    "link-datum": ("链接标高轴网核对", "协同与对接", "0.1.1", "核", "2018-2026"),
    "link-elements": ("链接构件工具", "协同与对接", "0.1.1", "链", "2018-2026"),
    "file-keeper": ("模型文件整理", "协同与对接", "0.1.1", "档", "2018-2026"),
    "time-track": ("项目用时统计", "工位小工具", "0.1.1", "时", "2018-2026"),
    "batch-files": ("模型文件批量处理", "协同与对接", "0.1.1", "理", "2018-2026"),
    "workset-kit": ("工作集阶段工具", "协同与对接", "0.1.1", "集", "2018-2026"),
    "cad-detail": ("CAD 图形转详图线", "图纸与导出", "0.1.1", "转", "2018-2026"),
    "mesh-import": ("三维模型导入", "协同与对接", "0.1.1", "导", "2018-2026"),
    "measure-kit": ("测量工具箱", "标注与标记", "0.1.1", "量", "2018-2026"),
    "view-state": ("视图收藏与恢复", "视图与显示", "0.1.1", "藏", "2018-2026"),
    "carbon-calc": ("建材碳排估算", "工程量统计", "0.1.1", "碳", "2018-2026"),
}


def expand(text):
    return INCLUDE_RE.sub(lambda m: (ROOT / "python-src" / m.group(1)).read_text(encoding="utf-8").rstrip() + "\n", text)


def doc_of(text):
    try:
        for n in ast.parse(text).body:
            if isinstance(n, ast.Assign) and any(getattr(t, "id", "") == "__doc__" for t in n.targets):
                return ast.literal_eval(n.value).strip()
    except Exception:
        pass
    return ""


def pack_dotnet(catalog, install):
    """C# 插件：按 Revit 2020 的 API、net472 编译，打成 2018~2024 宿主用的包（plugin.json 的 revit 改成 2018-2024）。
    同一个 DLL 在 2018~2024 都能加载：tools/check_plugin_years.py 逐年核对过源码能编、DLL 引用的接口都在。"""
    import subprocess, shutil
    for mf in sorted((ROOT / "plugins").glob("*/plugin.json")):
        d = mf.parent
        m = json.loads(mf.read_text(encoding="utf-8-sig"))
        r = subprocess.run(["dotnet", "build", "-c", "Release", "-p:Revit2020=1", "-v:q", "-nologo"], cwd=d, capture_output=True, text=True, encoding="utf-8", errors="replace")
        dll = d / "bin2020" / "Release" / "net472" / m["dll"]
        if r.returncode != 0 or not dll.exists():
            print("  [跳过] 2020 编译失败：", m["id"])
            continue
        m["revit"] = "2018-2024"
        pkg = OUT / f'{m["id"]}_{m["version"]}.thlp'
        with detzip.create(pkg) as z:
            detzip.writestr(z, "plugin.json", json.dumps(m, ensure_ascii=False, indent=2))
            detzip.write(z, dll, m["dll"])
            pdb = dll.with_suffix(".pdb")
            if pdb.exists():
                detzip.write(z, pdb, pdb.name)
            wo = d / "worker-out"        # 独立求解进程（.NET 8 程序，单独运行，不受 Revit 版本影响）
            if wo.is_dir():
                for f in sorted(x for x in wo.rglob("*") if x.is_file() and x.suffix != ".pdb"):
                    detzip.write(z, f, "worker/" + f.relative_to(wo).as_posix())
        print(pkg.name, f"{pkg.stat().st_size/1024:.1f} KB")
        catalog.append({"id": m["id"], "name": m["name"], "version": m["version"], "summary": m.get("description", m["name"]).splitlines()[0],
                        "category": m.get("category", ""), "status": "beta", "download": pkg.name, "glyph": m.get("glyph", ""),
                        "color": m.get("color", ""), "revit": "2018-2024", "hostApi": m.get("hostApi", 1),
                        "sha256": hashlib.sha256(pkg.read_bytes()).hexdigest(), "tier": "official"})
        if install:
            dst = pathlib.Path(os.environ["APPDATA"]) / "Tianheluo" / "Revit2020" / "plugins" / m["id"]
            if dst.exists():
                shutil.rmtree(dst)
            import zipfile
            zipfile.ZipFile(pkg).extractall(dst)


def main():
    OUT.mkdir(exist_ok=True)
    install = "--install" in sys.argv
    catalog = []
    for pid, (name, cat, ver, glyph, revit) in PLUGINS.items():
        text = expand((ROOT / "python-src" / pid / "script.py").read_text(encoding="utf-8"))
        ast.parse(text)   # 语法自检
        mf = {"id": pid, "name": name, "version": ver, "description": doc_of(text) or name, "category": cat,
              "revit": revit, "hostApi": 1, "type": "python", "script": "script.py", "glyph": glyph}
        pkg = OUT / f"{pid}_{ver}.thlp"
        with detzip.create(pkg) as z:
            detzip.writestr(z, "plugin.json", json.dumps(mf, ensure_ascii=False, indent=2))
            detzip.writestr(z, "script.py", text)
        print(pkg.name, f"{pkg.stat().st_size/1024:.1f} KB")
        catalog.append({"id": pid, "name": name, "version": ver, "summary": (doc_of(text) or name).splitlines()[0], "category": cat,
                        "status": ("tested" if pid == "hanger-auto" else "beta"), "download": pkg.name, "glyph": glyph, "revit": revit, "hostApi": 1,
                        "sha256": hashlib.sha256(pkg.read_bytes()).hexdigest(), "tier": "official"})
        if install:
            d = pathlib.Path(os.environ["APPDATA"]) / "Tianheluo" / "Revit2020" / "plugins" / pid
            d.mkdir(parents=True, exist_ok=True)
            (d / "plugin.json").write_text(json.dumps(mf, ensure_ascii=False, indent=2), encoding="utf-8")
            (d / "script.py").write_text(text, encoding="utf-8")
            print("  installed ->", d)
    if "--no-dotnet" not in sys.argv:
        pack_dotnet(catalog, install)
    (OUT / "plugins2020.json").write_text(json.dumps({"plugins": catalog}, ensure_ascii=False, indent=2), encoding="utf-8")
    print("catalog ->", OUT / "plugins2020.json")
    if install:   # 本机 2020 宿主的商店目录指向它（上线后改成网站地址）
        cfg = pathlib.Path(os.environ["APPDATA"]) / "Tianheluo" / "Revit2020" / "config.json"
        c = json.loads(cfg.read_text(encoding="utf-8")) if cfg.exists() else {}
        c["catalogUrl"] = str(OUT / "plugins2020.json")
        cfg.parent.mkdir(parents=True, exist_ok=True)
        cfg.write_text(json.dumps(c, ensure_ascii=False, indent=2), encoding="utf-8")
        print("config catalogUrl ->", c["catalogUrl"])


if __name__ == "__main__":
    main()
