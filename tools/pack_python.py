"""把 Antigravity.extension 里的 pyRevit 按钮，原样复制打成天河落插件包（不改原文件）。
输出：dist/<id>_<version>.thlp（zip：plugin.json + script.py [+ icon.png]）"""
import json, pathlib, re, ast
import detzip
import sys as _sys
# 控制台不是 UTF-8（如 Git Bash 的 cp1252）时，打印中文不要整段崩掉
if hasattr(_sys.stdout, "reconfigure"): _sys.stdout.reconfigure(errors="replace")

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = pathlib.Path(r"C:\Users\PCB\Documents\revit_chajian\Antigravity.extension\Antigravity.tab\工具箱.panel")
OUT = pathlib.Path(__file__).resolve().parent.parent / "dist"
VERSION = "0.1.0"
# 单独升级过的插件（其余仍用上面的 VERSION）
VERSION_OVERRIDE = {"news-nook": "0.1.1", "control-points": "0.1.1", "export-dwg": "0.7.0", "export-nwc": "0.3.0", "family-param-dim": "0.1.2",
                    "pile-cushion": "0.5.1", "quantity-export": "0.4.2", "rebar-3d-view": "0.2.0", "rebar-cage": "0.3.0",
                    "sheet-organize": "0.6.6", "sheet-preview": "0.1.1", "well-annotate": "0.3.41", "well-audit": "0.2.2", "section-check": "0.1.0", "well-sync": "0.1.2",
                    "well-config": "0.1.1", "well-family-guard": "0.1.2", "well-number": "0.3.0",
                    "well-param-sync": "0.1.2", "well-sheet-fit": "0.1.4", "well-sheet-no": "0.1.7", "well-sheets": "0.5.15",
                    "well-spec-table": "0.1.5", "well-zone": "0.1.6", "duct-elev": "0.2.2", "well-gap-dim": "0.2.3", "tag-tidy": "0.1.8", "pipe-support": "0.1.2", "zone-sheets": "0.1.0", "sheet-pack": "0.1.0", "view-maker": "0.1.0", "tag-auto": "0.1.0", "dim-auto": "0.1.0", "legend-maker": "0.1.0", "assembly-sheets": "0.1.0", "well-duct-diff": "0.1.0"}
# 商店里显示的名字改过的插件（文件夹名不变，图标照旧从原文件夹取）
NAME_OVERRIDE = {"quantity-export": "框选提量导出Excel", "well-number": "一键编号 / 清除标记", "export-dwg": "一键导出图纸DWG/PDF", "tag-tidy": "构件标记一键整理"}
OUT.mkdir(exist_ok=True)

# 文件夹名 -> (id, 分类, 图标上的字)
PLUGINS = {
    "一键井展开图":       ("well-sheets",     "出图打印", "展"),
    "一键井大样标注":     ("well-annotate",   "出图打印", "标"),
    "一键布置松木桩垫层": ("pile-cushion",    "市政管线", "桩"),
    "一键编号":           ("well-number",     "数据处理", "号"),
    "井分区标记":         ("well-zone",       "数据处理", "区"),
    "井参数同步":         ("well-param-sync", "数据处理", "同"),
    "井族体检":           ("well-family-guard", "数据处理", "族"),
    "族尺寸参数化":       ("family-param-dim", "数据处理", "尺"),
    "井大样项目配置":     ("well-config",     "数据处理", "项"),
    "井图号重编":         ("well-sheet-no",   "出图打印", "号"),
    "井图比例排版":       ("well-sheet-fit",  "出图打印", "比"),
    "井规格表":           ("well-spec-table", "出图打印", "规"),
    "一键框选提量导出Excel": ("quantity-export", "数据处理", "量"),
    "一键图纸归类与图框编号": ("sheet-organize", "出图打印", "归"),
    "一键钢筋三维实体显示": ("rebar-3d-view", "数据处理", "筋"),
    "一键单构件快速配筋": ("rebar-cage", "数据处理", "配"),
    "一键导出井大样DWG":  ("export-dwg",      "图纸与导出", "DWG"),
    "一键导出NWC":        ("export-nwc",      "图纸与导出", "NWC"),
    "控制点坐标表":       ("control-points",  "市政管线", "点"),
    "图纸快速预览":       ("sheet-preview",   "出图打印", "览"),
    "井大样变动同步": ("well-sync", "井大样出图", "同"),
    "井大样体检": ("well-audit", "井大样出图", "检"),
    "RFI 取证包": ("rfi-pack", "井与管线", "证"),
    "井间距自动标注": ("well-gap-dim", "井与管线", "距"),
    "构件标记一键整理": ("tag-tidy", "标注与标记", "整"),
    "排管标高批量调整": ("duct-elev", "井与管线", "标"),
    "一键布置管道支墩": ("pipe-support", "井与管线", "墩"),
    "井接入排管高差更新": ("well-duct-diff", "井与管线", "差"),
    # 参考 GitHub 开源项目思路、独立重写的插件（源码只在 python-src/<id>/，没有本机按钮文件夹；来源见各目录 SOURCE.md）
    "标记对齐排布": ("tag-align", "标注与标记", "齐"),
    "构件贴面落位": ("snap-to-face", "管线调整", "贴"),
    "族与类型批量改名": ("family-rename", "参数与族", "名"),
    "模型规则质检": ("model-lint", "模型检查与清理", "规"),
    "楼板马凳筋布置": ("slab-chairs", "结构与算量", "凳"),
    "批量连接 / 取消连接": ("join-batch", "结构与算量", "连"),
    "重复类型查找合并": ("dup-types", "模型检查与清理", "重"),
    "直管段合并": ("pipe-merge", "管线调整", "并"),
    "分层分类工程量汇总": ("qty-summary", "结构与算量", "汇"),
    "分区出图与图纸信息": ("zone-sheets", "图纸与导出", "分"),
    "视图自动排版上图": ("sheet-pack", "图纸与导出", "排"),
    "批量建视图": ("view-maker", "视图与显示", "建"),
    "按类别自动标记": ("tag-auto", "标注与标记", "标"),
    "按类别自动标尺寸": ("dim-auto", "标注与标记", "尺"),
    "按类别建图例": ("legend-maker", "标注与标记", "例"),
    "装配体一键出图": ("assembly-sheets", "图纸与导出", "装"),
    "剖面一致性校核": ("section-check", "图纸与导出", "剖"),
    "按参数值着色": ("color-by-param", "视图与显示", "色"),
    "模型变化对比": ("model-diff", "模型检查与清理", "变"),
    "参数组合填写": ("param-combine", "参数与族", "组"),
    "对照表填参数": ("param-lookup", "参数与族", "对"),
    "按参数值筛选选择": ("select-by-value", "参数与族", "筛"),
    "重叠重复构件清理": ("dup-instances", "模型检查与清理", "叠"),
    "房间标记归位": ("room-tag-place", "标注与标记", "房"),
    "裁剪框贴合构件": ("crop-fit", "视图与显示", "裁"),
    "摸鱼资讯": ("news-nook", "工位小工具", "讯"),
    "工位操 · 久坐提醒": ("desk-pulse", "工位小工具", "操"),
    "工位猫": ("desk-cat", "工位小工具", "猫"),
    "毒舌待办": ("task-hud", "工位小工具", "办"),
    "摸鱼背单词": ("word-float", "工位小工具", "词"),
    "剪贴板历史": ("clip-hub", "工位小工具", "剪"),
    "视图截图标注": ("view-snap", "视图与显示", "截"),
    "图纸验版二维码": ("sheet-qr", "图纸与导出", "码"),
    "模型网页预览漫游": ("web-preview", "图纸与导出", "网"),
    "围护结构能耗粗评": ("energy-score", "模型检查与清理", "能"),
    "模型巡检视点": ("model-patrol", "模型检查与清理", "巡"),
    "Power BI 数据源": ("bi-feed", "协同联结", "数"),
    "Navisworks 碰撞回传": ("clash-back", "协同联结", "碰"),
    "局域网扫码看模型": ("lan-view", "协同联结", "扫"),
    "项目文件柜": ("proj-vault", "协同联结", "柜"),
    "报审记录台账": ("submit-log", "协同联结", "审"),
    "规范条文校核": ("code-check", "模型检查与清理", "规"),
    "模型体检报告": ("model-health", "模型检查与清理", "检"),
    "净高与覆土检查": ("clearance-check", "机电管线", "净"),
    "常用族库一键载入": ("family-lib", "参数与族", "族"),
    "共享参数批量添加": ("param-bind", "参数与族", "参"),
    "管网纵断面图": ("pipe-profile", "井与管线", "纵"),
    "测量点生成地形": ("survey-topo", "井与管线", "地"),
    "文字批量查找替换": ("text-replace", "标注与标记", "替"),
    "视图过滤器复制": ("filter-copy", "视图与显示", "滤"),
    "视图样板跨项目传递": ("vt-transfer", "视图与显示", "样"),
    "显示视图隐藏构件": ("unhide-all", "视图与显示", "显"),
    "管道坡度检查": ("pipe-slope", "管线调整", "坡"),
    "单价表造价估算": ("cost-estimate", "结构与算量", "价"),
    "构件换标高（位置不动）": ("level-change", "参数与族", "层"),
    "构件出现在哪些图纸": ("where-visible", "图纸与导出", "哪"),
    "局部三维剖切框": ("section-box-fit", "视图与显示", "框"),
    "裁剪区域复制到视图": ("crop-copy", "视图与显示", "范"),
    "视图过滤器使用情况": ("filter-audit", "视图与显示", "查"),
    "房间生成体块": ("room-mass", "视图与显示", "块"),
    "照明功率密度计算": ("lpd-calc", "管线调整", "照"),
    "工作集归属检查": ("workset-check", "模型检查与清理", "集"),
    "按链接房间建空间": ("space-from-rooms", "管线调整", "间"),
    "门开启方向填写": ("door-swing", "参数与族", "门"),
    "轴网标高整理": ("datum-tidy", "视图与显示", "轴"),
    "清除视图图形替换": ("graphics-reset", "视图与显示", "清"),
    "按参数值批量建过滤器": ("filter-by-value", "视图与显示", "建"),
    "管线标高对齐": ("match-elevation", "管线调整", "平"),
    "按工作集建三维视图": ("views-by-workset", "视图与显示", "视"),
    "所选高亮其余灰显": ("highlight-sel", "视图与显示", "亮"),
    "选中构件长度面积合计": ("sel-sum", "结构与算量", "计"),
    "构件信息导出": ("element-inspect", "参数与族", "息"),
    "饰面墙基层写入": ("finish-base", "砌体与装修", "饰"),
    "数量参数统一填写": ("qty-fill", "结构与算量", "量"),
    "空参数批量补横杠": ("fill-blank", "参数与族", "空"),
    "风口贴吊顶": ("diffuser-ceiling", "管线调整", "顶"),
    "门两侧房间写入": ("door-rooms", "参数与族", "门"),
    "范围框使用情况": ("scope-box-audit", "模型检查与清理", "框"),
    "回路负荷名称生成": ("circuit-name", "参数与族", "路"),
    "明细表表头批量改": ("schedule-headers", "图纸与导出", "表"),
    "CAD 导入链接清点": ("cad-audit", "模型检查与清理", "清"),
    "视图样板使用情况": ("vt-usage", "模型检查与清理", "样"),
    "房间清单批量创建": ("room-batch", "参数与族", "房"),
    "空立面符号清理": ("elev-marker-clean", "模型检查与清理", "立"),
    "尺寸文字复制": ("dim-text-copy", "标注与标记", "寸"),
    "按构件画云线": ("rev-cloud-elements", "图纸与导出", "云"),
    "图形替换格式刷": ("graphics-match", "视图与显示", "刷"),
    "云族库": ("zu-cloud", "参数与族", "云"),
    "房间室内立面一键生成": ("int-elevs", "视图与显示", "室"),
    "未使用线样式清理": ("line-style-purge", "模型检查与清理", "线"),
    "文字编号递增": ("text-increment", "标注与标记", "增"),
    "DWG 图层批量开关": ("dwg-layers", "视图与显示", "层"),
    "所选构件半色调透明": ("halftone-sel", "视图与显示", "淡"),
    "房间放大平面批量建": ("room-callouts", "视图与显示", "索"),
    "命令搜索": ("cmd-search", "工位小工具", "搜"),
    "链接批量载入管理": ("link-batch", "协同与对接", "链"),
    "IFC 与三维格式批量导出": ("model-export", "图纸与导出", "IFC"),
    "共享参数改名替换": ("param-swap", "参数与族", "换"),
    "嵌套族参数批量关联": ("nested-params", "参数与族", "嵌"),
    "梁板墙批量配筋": ("rebar-bsw", "结构与钢筋", "筋"),
    "管段预制切分下料": ("pipe-spool", "机电管线", "段"),
    "电缆占孔与长度统计": ("bank-cable", "井与排管", "缆"),
    "喷淋布点与连管": ("sprinkler-layout", "机电管线", "喷"),
    "喷淋 CAD 翻模": ("sprinkler-cad", "机电管线", "淋"),
    "脚本小工作台": ("script-pad", "工位小工具", "脚"),
    "房间装修面层生成": ("room-finish", "砌体与装修", "装"),
    "二次结构布置": ("infill-frame", "砌体与装修", "二"),
    "砌体排砖": ("brick-layout", "砌体与装修", "砌"),
    "墙地砖铺贴排版": ("tile-layout", "砌体与装修", "砖"),
    "门窗大样与门窗表": ("opening-detail", "图纸与导出", "窗"),
    "汽车坡道生成": ("car-ramp", "场地与道路", "坡"),
    "图例构件批量标注": ("legend-labels", "标注与标记", "例"),
    "尺寸标注冻结": ("dim-freeze", "标注与标记", "冻"),
    "图纸布局对齐与复制": ("sheet-layout", "图纸与导出", "齐"),
    "修订云线管理": ("rev-manager", "图纸与导出", "修"),
    "Excel 表格放进图纸": ("excel-table", "图纸与导出", "表"),
    "图纸签发前检查": ("sheet-qa", "图纸与导出", "签"),
    "批量改名（全类型）": ("bulk-rename", "参数与族", "名"),
    "参数表格直接编辑": ("param-grid", "参数与族", "格"),
    "参数搬运与文字处理": ("param-flow", "参数与族", "搬"),
    "属性格式刷": ("match-props", "参数与族", "刷"),
    "明细表批量工具": ("schedule-kit", "工程量统计", "册"),
    "构造做法写成文字": ("layer-text", "参数与族", "层"),
    "项目参数清点清理": ("param-audit", "参数与族", "清"),
    "CAD 图纸翻模": ("cad-to-model", "协同与对接", "翻"),
    "注释记号表编辑": ("keynote-edit", "标注与标记", "记"),
    "沿线标尺寸": ("dim-line", "标注与标记", "沿"),
    "尺寸标注整理": ("dim-tidy", "标注与标记", "理"),
    "高程点坐标点批量标注": ("spot-batch", "标注与标记", "高"),
    "注释复制到其他视图": ("anno-copy", "标注与标记", "贴"),
    "文字尺寸样式统一": ("style-merge", "标注与标记", "统"),
    "常用说明与参数文字": ("note-kit", "标注与标记", "说"),
    "图面文字导出翻译回写": ("text-io", "标注与标记", "译"),
    "快速剖面": ("quick-section", "视图与显示", "剖"),
    "多视图批量显隐": ("vis-across", "视图与显示", "隐"),
    "构件为什么看不见": ("why-hidden", "视图与显示", "找"),
    "剖面立面符号整理": ("view-marks", "视图与显示", "符"),
    "视图批量设置与复制": ("view-batch", "视图与显示", "批"),
    "视图同步与跳转": ("view-sync", "视图与显示", "步"),
    "跨项目复制": ("doc-copy", "协同与对接", "搬"),
    "警告中心": ("warn-center", "模型检查与清理", "警"),
    "多余内容批量删除": ("bulk-purge", "模型检查与清理", "删"),
    "构件归属查询": ("owner-check", "协同与对接", "谁"),
    "族体积检查瘦身": ("family-slim", "参数与族", "瘦"),
    "族文件批量处理": ("family-batch", "参数与族", "批"),
    "族类型表导入导出": ("family-catalog", "参数与族", "表"),
    "族快捷面板": ("family-palette", "参数与族", "板"),
    "材质管理": ("material-kit", "参数与族", "材"),
    "选择工具箱": ("select-kit", "工位小工具", "选"),
    "构件对齐与排布": ("align-kit", "工位小工具", "齐"),
    "全模型搜索": ("find-all", "工位小工具", "搜"),
    "点选编号": ("pick-number", "参数与族", "点"),
    "部门面积汇总": ("room-dept", "工程量统计", "部"),
    "快捷小操作": ("quick-tools", "工位小工具", "捷"),
    "任意类别碰撞检查": ("clash-any", "模型检查与清理", "撞"),
    "模型问题看板": ("issue-board", "协同与对接", "题"),
    "链接标高轴网核对": ("link-datum", "协同与对接", "核"),
    "链接构件工具": ("link-elements", "协同与对接", "链"),
    "模型文件整理": ("file-keeper", "协同与对接", "档"),
    "项目用时统计": ("time-track", "工位小工具", "时"),
    "模型文件批量处理": ("batch-files", "协同与对接", "理"),
    "工作集阶段工具": ("workset-kit", "协同与对接", "集"),
    "CAD 图形转详图线": ("cad-detail", "图纸与导出", "转"),
    "三维模型导入": ("mesh-import", "协同与对接", "导"),
    "测量工具箱": ("measure-kit", "标注与标记", "量"),
    "视图收藏与恢复": ("view-state", "视图与显示", "藏"),
    "建材碳排估算": ("carbon-calc", "工程量统计", "碳"),
}

INCLUDE_RE = re.compile(r"^# @include (\S+)\s*$", re.M)


def expand_includes(text):
    """把脚本里的 `# @include _shared/xxx.py` 换成 python-src/_shared/xxx.py 的内容（插件包只有一个 script.py）。"""
    def rep(m):
        f = ROOT / "python-src" / m.group(1)
        return f.read_text(encoding="utf-8").rstrip() + "\n"
    return INCLUDE_RE.sub(rep, text)


def doc_of(script_text):
    """取脚本里的 __doc__ 字符串作为简介。"""
    try:
        tree = ast.parse(script_text)
        for n in tree.body:
            if isinstance(n, ast.Assign) and any(getattr(t, "id", "") == "__doc__" for t in n.targets):
                return ast.literal_eval(n.value).strip()
    except Exception:
        pass
    return ""

# 打包副本里的界面文字修正：(文件夹名) -> [(旧文字, 新文字)]。只改文字，不动逻辑。
TEXT_PATCHES = {
    # 一键井展开图的进度条文字已直接改进源码，不再需要补丁
}
# 标注类功能仍在优化，商店里标为实验功能
EXPERIMENTAL = {"图纸快速预览"}

PLUGIN_MAP = json.loads((ROOT / "tools" / "plugin_map.json").read_text(encoding="utf-8"))["plugins"]
catalog = []
for folder, (pid, cat, glyph) in PLUGINS.items():
    cat = PLUGIN_MAP.get(pid, {}).get("group", cat)      # 分类以 tools/plugin_map.json 为准
    d = SRC / f"{folder}.pushbutton"
    # 仓库里的 python-src/<id>/script.py 优先（可在仓库里直接改规则）；没有就用本机 Antigravity 的原文件
    repo_script = ROOT / "python-src" / pid / "script.py"
    script = repo_script if repo_script.exists() else d / "script.py"
    text = expand_includes(script.read_text(encoding="utf-8"))
    for old, new in TEXT_PATCHES.get(folder, []):
        if old not in text: print("  [提示] 文字补丁未命中:", folder, old)
        text = text.replace(old, new)
    desc = doc_of(text) or folder
    if folder in EXPERIMENTAL: desc = "【实验功能，仍在优化】" + desc
    VER = VERSION_OVERRIDE.get(pid, VERSION)
    mf = {"id": pid, "name": NAME_OVERRIDE.get(pid, folder), "version": VER, "description": desc, "category": cat,
          "revit": "2026", "hostApi": 1, "type": "python", "script": "script.py", "glyph": glyph}
    pkg = OUT / f"{pid}_{VER}.thlp"
    with detzip.create(pkg) as z:
        detzip.writestr(z, "plugin.json", json.dumps(mf, ensure_ascii=False, indent=2))
        detzip.writestr(z, "script.py", text)          # 除界面文字补丁外，逻辑一字不改
        icon = d / "icon.png"
        if icon.exists(): detzip.write(z, icon, "icon.png")
    catalog.append((pid, NAME_OVERRIDE.get(pid, folder), cat, desc, pkg.stat().st_size))
    print(f"{pkg.name:34} {pkg.stat().st_size/1024:6.1f} KB  {folder}")
json.dump([{"id":a,"name":b,"category":c,"desc":d,"size":e} for a,b,c,d,e in catalog],
          open(OUT / "python_catalog.json","w",encoding="utf-8"), ensure_ascii=False, indent=1)
