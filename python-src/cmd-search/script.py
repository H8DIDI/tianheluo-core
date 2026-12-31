# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "命令\n搜索"
__author__ = "tianheluo"
__doc__ = ("一个搜索框，找到并运行 Revit 自带命令、已装的天河落插件和其他插件的按钮。\n"
           "支持中文、拼音、首字母（dq = 对齐）、英文名和快捷键；上下键选、回车运行。用过的排在前面。只负责启动命令，本身不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_ref_ports.py）
# ============================================================
import re

# Revit 自带命令的中文名和常用叫法（API 里的命令名 | 中文名 | 别名）。功能区上能读到的以功能区文字为准，
# 这里补：功能区上没有的（保存、撤销、关闭隐藏窗口…）、英文版 Revit、以及大家习惯的叫法。
NAMES = """
ArchitecturalWall|墙：建筑|建筑墙 画墙
StructuralWall|墙：结构|结构墙 剪力墙
Wall|墙|画墙
WallByFaceWall|面墙|体量墙
Door|门|
Window|窗|
Room|房间|
RoomSeparator|房间分隔|房间分隔线
RoomTag|标记房间|房间标记
Area|面积|
AreaBoundary|面积边界|
AreaPlan|面积平面|防火分区
ArchitecturalFloor|楼板：建筑|建筑楼板 画板
StructuralFloor|楼板：结构|结构楼板 画板
FloorByFaceFloor|面楼板|
SlabEdgeFloor|楼板边缘|
RoofByFootprint|迹线屋顶|屋顶
RoofByExtrusion|拉伸屋顶|屋顶
RoofByFace|面屋顶|
AutomaticCeiling|天花板|吊顶
Stair|楼梯|
Ramp|坡道|
Railing|栏杆扶手|栏杆 扶手
CurtainGrid|幕墙网格|
CurtainWallMullion|竖梃|幕墙竖梃
ArchitecturalColumn|柱：建筑|建筑柱
StructuralColumn|结构柱|柱
Beam|梁|
Brace|支撑|斜撑
AutomaticBeamSystem|梁系统|次梁
Isolated|独立基础|基础
Slab|基础底板|筏板
StructuralTrusses|桁架|
StructuralRebar|钢筋|配筋
StructuralAreaReinforcement|面积钢筋|区域钢筋
StructuralPathReinforcement|路径钢筋|
RebarCoverSettings|钢筋保护层设置|保护层
Level|标高|楼层
Grid|轴网|轴线
ReferencePlane|参照平面|
ReferenceLine|参照线|
ModelLine|模型线|
DetailLine|详图线|
DetailComponent|详图构件|
FilledRegion|填充区域|填充
MaskingRegion|遮罩区域|遮罩
RepeatingDetailComponent|重复详图构件|
Insulation|隔热层|保温
RevisionCloud|云线批注|云线
Symbol|符号|
Text|文字|文本 注释
FindOrReplace|查找/替换|查找文字
CheckSpelling|拼写检查|
AlignedDimension|对齐尺寸标注|尺寸标注 标尺寸
LinearDimension|线性尺寸标注|尺寸标注
AngularDimension|角度尺寸标注|角度标注
RadialDimension|半径尺寸标注|半径标注
DiameterDimension|直径尺寸标注|直径标注
ArcLengthDimension|弧长尺寸标注|弧长标注
SpotElevation|高程点|标高点
SpotCoordinate|高程点坐标|坐标标注
SpotSlope|高程点坡度|坡度标注
TagByCategory|按类别标记|打标记
TagAllNotTagged|全部标记|标记所有未标记
MultiCategoryTag|多类别标记|
MaterialTag|材质标记|
ColorFillLegend|颜色填充图例|
Legend|图例|
LegendComponent|图例构件|
PlaceAComponent|放置构件|放族
ModelInPlace|内建模型|
InPlaceMass|内建体量|
PlaceMass|放置体量|
ModelText|模型文字|
CreateGroup|创建组|模型组 成组
CreateAssembly|创建部件|装配体
CreateParts|创建零件|
Opening|洞口|开洞
OpeningByFace|按面洞口|开洞
ShaftOpening|竖井洞口|竖井
WallOpening|墙洞口|墙开洞
VerticalOpening|垂直洞口|
DormerOpening|老虎窗洞口|
Toposolid|地形实体|地形
SiteComponent|场地构件|
ParkingComponent|停车场构件|停车位
PropertyLine|建筑红线|红线
GradedRegion|平整区域|
LabelContours|标记等高线|等高线
Align|对齐|
Offset|偏移|
Move|移动|
Copy|复制|
Rotate|旋转|
MirrorPickAxis|镜像 - 拾取轴|镜像
MirrorDrawAxis|镜像 - 绘制轴|镜像
Array|阵列|
Scale|缩放|
SplitElement|拆分图元|打断
SplitWithGap|用间隙拆分|打断
TrimOrExtendToCorner|修剪/延伸为角|修剪 延伸
TrimOrExtendSingleElement|修剪/延伸单个图元|修剪 延伸
TrimOrExtendMultipleElements|修剪/延伸多个图元|修剪 延伸
Pin|锁定|
Unpin|解锁|
Delete|删除|
CreateSimilar|创建类似|创建类似实例
MatchTypeProperties|匹配类型属性|格式刷 类型匹配
JoinGeometry|连接几何图形|连接
UnjoinGeometry|取消连接几何图形|取消连接
SwitchJoinOrder|切换连接顺序|
CutGeometry|剪切几何图形|剪切
UncutGeometry|取消剪切几何图形|取消剪切
WallJoins|墙连接|
BeamOrColumnJoins|梁/柱连接|梁柱连接
JoinOrUnjoinRoof|连接/取消连接屋顶|
SplitFace|拆分面|
Paint|填色|刷材质
RemovePaint|删除填色|
Demolish|拆除|
Linework|线处理|
CutProfile|剖切面轮廓|
MeasureBetweenTwoReferences|测量两个参照之间的距离|测量 量距离
MeasureAlongAnElement|沿图元测量|测量
Undo|放弃|撤销 撤回
Redo|重做|恢复
CopyToClipboard|复制到剪贴板|
CutToClipboard|剪切到剪贴板|
PasteFromClipboard|从剪贴板粘贴|粘贴
AlignedToSelectedLevels|粘贴：与选定的标高对齐|对齐粘贴 复制到楼层
AlignedToSelectedViews|粘贴：与选定的视图对齐|对齐粘贴
AlignedToCurrentView|粘贴：与当前视图对齐|对齐粘贴
AlignedToSamePlace|粘贴：与同一位置对齐|原位粘贴
Default3DView|默认三维视图|三维 3D
Camera|相机|透视
Walkthrough|漫游|
Section|剖面|
Callout|详图索引|索引
BuildingElevation|立面|
FramingElevation|框架立面|
FloorPlan|楼层平面|平面
ReflectedCeilingPlan|天花板投影平面|天花平面
StructuralPlan|结构平面|
PlanRegion|平面区域|
DraftingView|绘图视图|
DuplicateView|复制视图|
DuplicateWithDetailing|带细节复制视图|
DuplicateAsDependent|复制作为相关|从属视图
NewSheet|新建图纸|图纸
PlaceView|放置视图|
TitleBlock|标题栏|图框
GuideGrid|导向轴网|
Matchline|拼接线|
ViewReference|视图参照|
SheetIssuesOrRevisions|图纸发布/修订|修订
ScheduleOrQuantities|明细表/数量|明细表 统计
MaterialTakeoff|材质提取|材质明细表
SheetList|图纸列表|图纸目录
ViewList|视图列表|
NoteBlock|注释块|
GraphicalColumnSchedule|图形柱明细表|柱表
VisibilityOrGraphics|可见性/图形|可见性 VV
Filters|过滤器|视图过滤器
ThinLines|细线|
HideElements|在视图中隐藏图元|隐藏
HideCategory|在视图中隐藏类别|隐藏
OverrideByElement|按图元替换视图中的图形|替换图形
OverrideByCategory|按类别替换视图中的图形|替换图形
ToggleRevealHiddenElementsMode|显示隐藏的图元|小灯泡
SelectionBox|选择框|局部三维 剖面框
ScopeBox|范围框|
ManageViewTemplates|管理视图样板|视图样板
CreateTemplateFromCurrentView|从当前视图创建样板|视图样板
ApplyTemplatePropertiesToCurrentView|将样板属性应用于当前视图|视图样板
CloseInactiveViews|关闭非活动视图|关闭隐藏窗口
TabViews|选项卡视图|
TileViews|平铺视图|平铺窗口
ProjectBrowser|项目浏览器|
TogglePropertiesPalette|属性|属性面板
SystemBrowser|系统浏览器|
BrowserOrganization|浏览器组织|
ViewCube|ViewCube|
NavigationBar|导航栏|
KeyboardShortcuts|快捷键|键盘快捷键
SunSettings|日光设置|
Render|渲染|
Materials|材质|材质浏览器
ObjectStyles|对象样式|
Snaps|捕捉|
ProjectInformation|项目信息|
ProjectParameters|项目参数|
SharedParameters|共享参数|
GlobalParameters|全局参数|
ProjectUnits|项目单位|单位
TransferProjectStandards|传递项目标准|
PurgeUnused|清除未使用项|清理
Phases|阶段化|阶段
DesignOptions|设计选项|
LineStyles|线样式|
LineWeights|线宽|
LinePatterns|线型图案|线型
FillPatterns|填充样式|填充图案
HalftoneOrUnderlay|半色调/基线|
LoadedTagsAndSymbols|载入的标记和符号|
Arrowheads|箭头|
StructuralSettings|结构设置|
MechanicalSettings|机械设置|机电设置 管道设置
ElectricalSettings|电气设置|
FabricationSettings|预制设置|
Location|地点|
RelocateProject|重新定位项目|
RotateTrueNorth|旋转正北|
RotateProjectNorth|旋转项目北|
MirrorProject|镜像项目|
AcquireCoordinates|获取坐标|共享坐标
PublishCoordinates|发布坐标|共享坐标
SpecifyCoordinatesAtPoint|在点上指定坐标|
ReportSharedCoordinates|报告共享坐标|
ReviewWarnings|查看警告|警告
IdsOfSelection|选择项的 ID|图元ID 查ID
SelectById|按 ID 选择图元|查ID
SaveSelection|保存选择|选择集
LoadSelection|载入选择|选择集
EditSelection|编辑选择|选择集
MacroManager|宏管理器|
AddInsManager|附加模块管理器|
Dynamo|Dynamo|可视化编程
DynamoPlayer|Dynamo 播放器|
LoadAutodeskFamily|载入 Autodesk 族|
LoadShapes|载入形状|
ManageLinks|管理链接|链接
LinkRevit|链接 Revit|链接模型
LinkCAD|链接 CAD|底图
LinkIFC|链接 IFC|
LinkPDF|链接 PDF|
LinkImage|链接图像|
LinkTopography|链接地形|
PointCloud|点云|
CoordinationModelLocal|协调模型|Navisworks
ImportCAD|导入 CAD|
ImportImage|导入图像|图片
ImportPDF|导入 PDF|
ManageImages|管理图像|
Insert2DElementsFromFile|从文件插入二维图元|
InsertViewsFromFile|从文件插入视图|
PlaceDecal|放置贴花|
RunInterferenceCheck|运行碰撞检查|碰撞
ShowLastReport|显示上一个碰撞报告|碰撞报告
CopyMonitorSelectLink|复制/监视：选择链接|复制监视
CopyMonitorUseCurrentProject|复制/监视：使用当前项目|复制监视
CoordinationReviewUseCurrentProject|协调查阅：使用当前项目|
CoordinationSelectLink|协调查阅：选择链接|
Collaborate|协作|启用工作共享 中心文件
Worksets|工作集|
SynchronizeNow|立即同步|与中心文件同步
SynchronizeAndModifySettings|同步并修改设置|与中心文件同步
ReloadLatest|重新载入最新工作集|重新载入最新
RelinquishAllMine|放弃全部请求|释放权限
EditingRequests|正在编辑请求|
ShowHistory|显示历史记录|
RestoreBackup|恢复备份|
GrayInactiveWorksets|灰显非活动工作集|
WorksharingMonitor|工作共享监视器|
RepairCentralModel|修复中心模型|
Duct|风管|画风管
DuctPlaceholder|风管占位符|
DuctFitting|风管管件|
DuctAccessory|风管附件|风阀
FlexDuct|软风管|
ConvertToFlexDuct|转换为软风管|
AirTerminal|风道末端|风口
MechanicalEquipment|机械设备|设备
Pipe|管道|水管 画水管
PipePlaceholder|管道占位符|
ParallelPipes|平行管道|
PipeFitting|管件|水管管件
PipeAccessory|管路附件|阀门
FlexPipe|软管|
PlumbingFixture|卫浴装置|洁具
Sprinkler|喷头|喷淋
CableTray|电缆桥架|桥架
CableTrayFitting|电缆桥架配件|桥架配件
Conduit|线管|导管
ParallelConduits|平行线管|
ConduitFitting|线管配件|
ArcWire|弧形导线|导线
ChamferedWire|带倒角导线|导线
SplineWire|样条曲线导线|导线
ElectricalEquipment|电气设备|配电箱
ElectricalFixture|电气装置|插座
LightingFixture|照明设备|灯具
Lighting|照明装置|开关
Communication|通讯|
Data|数据|
FireAlarm|火警|烟感
Security|安全|
Telephone|电话|
PanelSchedules|配电盘明细表|
CheckDuctSystems|检查风管系统|
CheckPipeSystems|检查管道系统|
CheckCircuits|检查线路|
ShowDisconnects|显示隔离开关|未连接
DuctLegend|风管图例|
PipeLegend|管道图例|
Space|空间|
SpaceSeparator|空间分隔符|
SpaceTag|空间标记|
ZoneBySketch|分区|HVAC
MultiPointRouting|多点布线|
EnergySettings|能量设置|
PathOfTravel|行进路线|疏散
OpenRevitFile|打开|打开文件
OpenProject|打开项目|
OpenFamily|打开族|
OpenIFC|打开 IFC|
NewProject|新建项目|
NewFamily|新建族|
NewTitleBlock|新建标题栏|图框
NewAnnotationSymbol|新建注释符号|
Close|关闭|
Save|保存|
SaveAsProject|另存为项目|另存为
SaveAsFamily|另存为族|
SaveAsTemplate|另存为样板|
SaveAsLibraryFamily|另存为库：族|导出族
SaveAsLibraryView|另存为库：视图|
SaveAsCloudModel|另存为云模型|
Print|打印|
PrintPreview|打印预览|
PrintSetup|打印设置|
BatchPrint|批处理打印|批量打印
ExportCADFormatsDWG|导出 DWG|导出CAD
ExportCADFormatsDXF|导出 DXF|
ExportCADFormatsDGN|导出 DGN|
ExportCADFormatsACIS_SAT|导出 SAT|
ExportCADFormatsSTL|导出 STL|
ExportCADFormatsOBJ|导出 OBJ|
ExportCADFormatsSTEP|导出 STEP|
ExportPDF|导出 PDF|
ExportDWFOrDWFx|导出 DWF/DWFx|
ExportFBX|导出 FBX|
ExportIFC|导出 IFC|
ExportGBXML|导出 gbXML|
ExportODBCDatabase|导出 ODBC 数据库|
ExportImagesandAnimationsImage|导出图像|导出图片
ExportImagesandAnimationsWalkthrough|导出漫游动画|
ExportReportsSchedule|导出明细表报告|导出明细表
ExportReportsRoomOrAreaReport|导出房间/面积报告|
ExportOptionsExportSetupsDWGOrDXF|导出设置 DWG/DXF|图层映射
Options|选项|
ExitRevit|退出 Revit|
FamilyCategoryAndParameters|族类别和族参数|
FamilyTypes|族类型|
SolidExtrusion|拉伸|实心拉伸
SolidBlend|融合|
SolidRevolve|旋转（实心）|
SolidSweep|放样|
SolidSweptBlend|放样融合|
VoidExtrusion|空心拉伸|
VoidBlend|空心融合|
VoidRevolve|空心旋转|
VoidSweep|空心放样|
VoidSweptBlend|空心放样融合|
SymbolicLine|符号线|
Label|标签|
SetWorkPlane|设置工作平面|工作平面
ShowWorkPlane|显示工作平面|
CanvasTheme|画布主题|深色背景
"""

SYN = (("尺寸", "标注"), ("删除", "清除", "清理"), ("水管", "管道"), ("吊顶", "天花板"), ("打断", "拆分"), ("线管", "导管"),
       ("另存", "导出"), ("图元", "构件"), ("明细表", "统计表"), ("三维", "3d"), ("撤销", "放弃"), ("轴线", "轴网"))


def parse_names(text):
    """NAMES → {命令名: (中文名, 别名)}。"""
    out = {}
    for line in text.strip().split("\n"):
        a, b, c = line.split("|")
        out[a] = (b, c)
    return out


def split_camel(s):
    """'TrimOrExtendToCorner' → 'Trim Or Extend To Corner'。"""
    return re.sub(r"(?<=[a-z0-9])(?=[A-Z])", " ", s)


def clean_text(s):
    """功能区按钮文字：换行变空格（中文之间直接去掉），连续空白压成一个。"""
    s = re.sub(r"\s+", " ", s or "").strip()
    return re.sub("(?<=[\u4e00-\u9fff]) (?=[\u4e00-\u9fff])", "", s)


def slot_of_ribbon_id(rid):
    """天河落插件按钮的功能区 ID（…%THL_Slot05）→ 5；不是返回 None。"""
    m = re.search(r"%THL_Slot(\d+)$", rid or "")
    return int(m.group(1)) if m else None


def use_bonus(n):
    """用得越多排得越靠前，但不盖过「名字明显更像」的结果。"""
    return min(n, 6) * 0.25


def plugin_note(on, has_button, can_direct):
    """天河落插件不能直接运行的原因（列表里的灰字）；能直接运行返回空。can_direct：宿主有「按编号运行插件」的入口。"""
    if not on:
        return "已停用，到插件中心启用"
    return "" if has_button or can_direct else "没排进功能区，到插件中心运行"


def record_use(hist, key, limit=200):
    """hist: {"count": {key: 次数}, "recent": [key, ...]}，返回更新后的。"""
    c = dict(hist.get("count") or {})
    c[key] = c.get(key, 0) + 1
    r = [key] + [k for k in (hist.get("recent") or []) if k != key]
    r = r[:limit]
    return {"count": dict((k, v) for k, v in c.items() if k in r), "recent": r}


def start_list(items, hist, n_recent=12):
    """没输入时的列表：最近用过的在前，然后是天河落插件。items: [dict(key, kind…)]。"""
    by = dict((it["key"], it) for it in items)
    top = [by[k] for k in (hist.get("recent") or []) if k in by][:n_recent]
    keys = set(it["key"] for it in top)
    return top + [it for it in items if it["kind"] == "thl" and it["key"] not in keys]


# @include _shared/pinyin_lite.py


def build_index(it):
    return py_index([(it["name"], 10), (it.get("alias"), 9), (it.get("keys"), 9), (it.get("en"), 6), (it.get("desc"), 3), (it.get("path"), 3)])


def search(items, query, hist, limit=60):
    """items 里每个 dict 要有 key、name、idx（build_index 的结果）。返回按像的程度排好的前 limit 个。"""
    q = py_parse(query, SYN)
    if not q:
        return start_list(items, hist)[:limit * 3]
    cnt = hist.get("count") or {}
    whole = re.sub(r"\s+", "", (query or "").lower())
    out = []
    for i, it in enumerate(items):
        s = py_score(it["idx"], q)
        if s <= 0:
            continue
        if whole and whole in [k.lower() for k in (it.get("keys") or "").split()]:
            s += 6          # 打的正好是它的快捷键
        out.append((-(s + use_bonus(cnt.get(it["key"], 0))), len(it["name"]), i, it))
    out.sort(key=lambda x: x[:3])
    return [x[3] for x in out[:limit]]


# ============================================================
# Revit
# ============================================================
import io
import json
import os
import traceback
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
import System
from System.Windows import Thickness, TextTrimming, HorizontalAlignment, VerticalAlignment
from System.Windows.Controls import ListBoxItem, TextBlock, DockPanel, Dock, StackPanel, Orientation
from System.Windows.Input import Key
from System.Windows.Media import BrushConverter
from pyrevit import revit, UI, forms, script

TITLE = "命令搜索"
SELF_ID = "cmd-search"
# 全项目只用三种颜色：蓝、灰白、橙（橙只用于警告和删除，这里用不上）
BLUE, INK, MUTE = "#006EDC", "#1D232B", "#5F6B7A"
KIND = {"thl": ("天河落", BLUE), "revit": ("Revit", MUTE), "addin": ("其他插件", MUTE)}

XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="命令搜索" Width="640" Height="520" MinWidth="460" MinHeight="300" WindowStartupLocation="CenterScreen"
        Background="#FFFFFF" Foreground="#1D232B" FontSize="13" FontFamily="Microsoft YaHei UI, Segoe UI" ShowInTaskbar="False">
  <DockPanel Margin="12">
    <TextBox x:Name="q" DockPanel.Dock="Top" FontSize="18" Padding="10,8" Background="#F5F7FA" Foreground="#1D232B"
             BorderBrush="#006EDC" CaretBrush="#006EDC"/>
    <TextBlock x:Name="tip" DockPanel.Dock="Bottom" Foreground="#5F6B7A" Margin="2,8,0,0" TextWrapping="Wrap"/>
    <ListBox x:Name="lst" Margin="0,8,0,0" Background="#FFFFFF" Foreground="#1D232B" BorderThickness="0"
             HorizontalContentAlignment="Stretch" ScrollViewer.HorizontalScrollBarVisibility="Disabled"/>
  </DockPanel>
</Window>"""


def brush(h):
    return BrushConverter().ConvertFromString(h)


def load_hist():
    try:
        with io.open(script.get_universal_data_file(SELF_ID, "json"), "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


def save_hist(h):
    try:
        with io.open(script.get_universal_data_file(SELF_ID, "json"), "w", encoding="utf-8") as f:
            f.write(json.dumps(h, ensure_ascii=False))
    except Exception:
        print("使用记录没存上：" + traceback.format_exc())


def load_shortcuts(app):
    """用户改过快捷键后 Revit 会写 KeyboardShortcuts.xml：{命令ID: (命令名, 快捷键)}。没有这个文件就返回空。"""
    out = {}
    base = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData)
    p = os.path.join(base, "Autodesk", "Revit", "Autodesk Revit " + app.VersionNumber, "KeyboardShortcuts.xml")
    if not os.path.exists(p):
        return out
    try:
        clr.AddReference("System.Xml")
        from System.Xml import XmlDocument
        x = XmlDocument()
        x.Load(p)
        for n in x.GetElementsByTagName("ShortcutItem"):
            cid = n.GetAttribute("CommandId")
            if cid:
                out[cid] = (clean_text(n.GetAttribute("CommandName")), (n.GetAttribute("Shortcuts") or "").replace("#", " "))
    except Exception:
        print("读快捷键文件失败：" + traceback.format_exc())
    return out


def ribbon_items():
    """走一遍功能区，返回 [(id, 文字, 说明, 选项卡 > 面板, 是否可见)]。"""
    try:
        clr.AddReference("AdWindows")
    except Exception:
        for a in System.AppDomain.CurrentDomain.GetAssemblies():
            if a.GetName().Name == "AdWindows":
                clr.AddReference(a)
                break
    from Autodesk.Windows import ComponentManager
    out = []

    def tip_of(it):
        t = getattr(it, "ToolTip", None)
        if t is None:
            return ""
        if hasattr(t, "Content"):
            t = getattr(t, "Content", None)
        return clean_text("%s" % t) if isinstance(t, type("")) else ""

    def walk(items, path, shown, depth):
        for it in items:
            try:
                vis = shown and bool(getattr(it, "IsVisible", True))
                rid = getattr(it, "Id", None)
                text = clean_text(getattr(it, "Text", None) or getattr(it, "AutomationName", None) or "")
                if rid:
                    out.append((rid, text, tip_of(it), path, vis))
                sub = getattr(it, "Items", None)
                if sub is not None and depth < 6:
                    walk(sub, path, vis, depth + 1)
            except Exception:
                continue

    for tab in ComponentManager.Ribbon.Tabs:
        for panel in tab.Panels:
            try:
                src = panel.Source
                path = clean_text(tab.Title or "") + " > " + clean_text(src.Title or "")
                walk(src.Items, path, True, 0)
            except Exception:
                continue
    return out


def lookup(name):
    try:
        return UI.RevitCommandId.LookupCommandId(name)
    except Exception:
        return None


def host_plugins():
    """已装的天河落插件：[(槽位号或 0, 清单, 是否启用, 一句话说明)]。"""
    clr.AddReference("THL.Host")
    from THL.Host import Store
    slots = {}
    for kv in Store.LoadConfig().Slots:
        try:
            slots[kv.Value] = int(kv.Key)
        except Exception:
            pass
    out = []
    for p in Store.List():
        m = p.Manifest
        if m.Id == SELF_ID:
            continue
        out.append((slots.get(m.Id, 0), m, bool(p.Enabled), (m.Description or "").split("\n")[0]))
    return out


def plugin_launcher():
    """宿主「按编号运行插件」的入口；旧宿主没有，返回 None（没排进功能区的插件就引导到插件中心）。"""
    try:
        clr.AddReference("THL.Host")
        from THL.Host import PluginLauncher
        return PluginLauncher
    except Exception:
        return None


def collect(uiapp):
    """收集能启动的命令。返回 (items, 插件中心的命令)。"""
    zh = parse_names(NAMES)
    keys = load_shortcuts(uiapp.Application)
    items, seen = [], set()

    native = {}      # 命令编号 → (英文名, RevitCommandId)
    for v in System.Enum.GetValues(UI.PostableCommand):
        try:
            cid = UI.RevitCommandId.LookupPostableCommandId(v)
            if cid is not None:
                native.setdefault(cid.Id, ("%s" % v, cid))
        except Exception:
            continue

    try:
        rib = ribbon_items()
    except Exception:
        print("读功能区失败，只列 Revit 常用命令：" + traceback.format_exc())
        rib = []
    slot_cmd, center, rib_native = {}, None, {}
    for rid, text, tip, path, vis in rib:
        if rid.endswith("%THL_Open"):
            center = lookup(rid) or center
            continue
        n = slot_of_ribbon_id(rid)
        if n is not None:
            if vis:
                c = lookup(rid)
                if c is not None:
                    slot_cmd[n] = c
            continue
        cid = lookup(rid)
        if cid is None:
            continue
        if cid.Id in native:
            if text and cid.Id not in rib_native:
                rib_native[cid.Id] = (text, tip, path)
            continue
        if not text or not vis or cid.Id in seen or not rid.startswith("CustomCtrl_"):
            continue
        try:
            if not uiapp.CanPostCommand(cid):
                continue
        except Exception:
            continue
        seen.add(cid.Id)
        items.append({"key": rid, "kind": "addin", "name": text, "alias": "", "en": "", "desc": tip[:120], "path": path,
                      "keys": keys.get(rid, ("", ""))[1], "cmd": cid})

    for num, (en, cid) in native.items():
        try:
            if not uiapp.CanPostCommand(cid):
                continue
        except Exception:
            continue
        zname, alias = zh.get(en, ("", ""))
        text, tip, path = rib_native.get(num, ("", "", ""))
        kname, ks = keys.get(cid.Name, ("", ""))
        name = zname or kname or text or split_camel(en)
        extra = " ".join(x for x in (alias, kname, text) if x and x != name)
        items.append({"key": "revit:" + en, "kind": "revit", "name": name, "alias": extra, "en": split_camel(en), "desc": "",
                      "path": path, "keys": ks, "cmd": cid})

    try:
        plugs = host_plugins()
    except Exception:
        print("读天河落插件列表失败：" + traceback.format_exc())
        plugs = []
    direct = plugin_launcher() is not None
    for slot, m, on, first in plugs:
        cmd = slot_cmd.get(slot) if on else None
        note = plugin_note(on, cmd is not None, direct)
        items.append({"key": "thl:" + m.Id, "kind": "thl", "name": m.Name, "alias": "", "en": m.Id, "desc": first,
                      "path": m.Category or "", "keys": "", "cmd": cmd, "note": note, "id": m.Id})
    order = {"thl": 0, "revit": 1, "addin": 2}
    items.sort(key=lambda it: (order[it["kind"]], it["name"]))
    for it in items:
        it["idx"] = build_index(it)
    return items, center


class Win(forms.WPFWindow):
    def __init__(self, items, hist):
        forms.WPFWindow.__init__(self, XAML, literal_string=True)
        self.items_all, self.hist, self.picked = items, hist, None
        self.counts = "共 {} 个命令，其中天河落插件 {} 个。".format(len(items), len([i for i in items if i["kind"] == "thl"]))
        self.q.TextChanged += lambda s, e: self.fill()
        self.q.PreviewKeyDown += self.on_key
        self.lst.MouseDoubleClick += lambda s, e: self.ok()
        self.lst.PreviewKeyDown += self.on_key
        self.lst.SelectionChanged += lambda s, e: self.hint()
        self.Loaded += lambda s, e: self.q.Focus()
        self.fill()

    def row(self, it):
        d = DockPanel()
        d.LastChildFill = True
        label, color = KIND[it["kind"]]
        tag = TextBlock()
        tag.Text = label
        tag.Foreground = brush(color)
        tag.Width = 62
        tag.VerticalAlignment = VerticalAlignment.Center
        DockPanel.SetDock(tag, Dock.Left)
        d.Children.Add(tag)
        if it.get("keys"):
            k = TextBlock()
            k.Text = it["keys"]
            k.Foreground = brush(MUTE)
            k.Margin = Thickness(8, 0, 4, 0)
            k.VerticalAlignment = VerticalAlignment.Center
            DockPanel.SetDock(k, Dock.Right)
            d.Children.Add(k)
        sp = StackPanel()
        a = TextBlock()
        a.Text = it["name"]
        a.FontSize = 14
        a.Foreground = brush(MUTE if it.get("note") else INK)
        sp.Children.Add(a)
        sub = it.get("note") or it.get("desc") or it.get("path") or it.get("en")
        if sub and sub != it["name"]:
            b = TextBlock()
            b.Text = sub
            b.FontSize = 11.5
            b.Foreground = brush(MUTE)
            b.TextTrimming = TextTrimming.CharacterEllipsis
            sp.Children.Add(b)
        d.Children.Add(sp)
        li = ListBoxItem()
        li.Content = d
        li.Padding = Thickness(6, 4, 6, 4)
        li.HorizontalContentAlignment = HorizontalAlignment.Stretch
        li.Tag = it["key"]
        return li

    def fill(self):
        try:
            self.shown = search(self.items_all, self.q.Text, self.hist)
            self.lst.Items.Clear()
            for it in self.shown:
                self.lst.Items.Add(self.row(it))
            if self.shown:
                self.lst.SelectedIndex = 0
                self.lst.ScrollIntoView(self.lst.Items[0])
                self.hint()
            else:
                self.tip.Text = "没有找到。Revit 有少数命令不允许插件启动，这里搜不到，只能在功能区里点。"
        except Exception as ex:
            print(traceback.format_exc())
            self.tip.Text = "搜索出错：%s" % ex

    def hint(self):
        """底下一行：回车会发生什么。"""
        i = self.lst.SelectedIndex
        if not 0 <= i < len(self.shown):
            return
        it = self.shown[i]
        if it["cmd"] is None and it.get("note"):
            self.tip.Text = "「{}」{}。回车打开插件中心。".format(it["name"], it.get("note"))
        else:
            self.tip.Text = self.counts + " 可打中文、拼音、首字母、英文；↑↓ 选择，回车运行，Esc 关闭。"

    def on_key(self, s, e):
        if e.Key == Key.Enter:
            e.Handled = True
            self.ok()
        elif e.Key in (Key.Down, Key.Up, Key.PageDown, Key.PageUp):
            n = self.lst.Items.Count
            if n:
                step = {Key.Down: 1, Key.Up: -1, Key.PageDown: 8, Key.PageUp: -8}[e.Key]
                self.lst.SelectedIndex = max(0, min(n - 1, self.lst.SelectedIndex + step))
                self.lst.ScrollIntoView(self.lst.SelectedItem)
            e.Handled = True

    def ok(self):
        i = self.lst.SelectedIndex
        if 0 <= i < len(self.shown):
            self.picked = self.shown[i]
            self.Close()


def main():
    uiapp = revit.uiapp
    items, center = collect(uiapp)
    if not items:
        forms.alert("没有读到任何命令。请把 %APPDATA%\\Tianheluo\\logs\\cmd-search.log 发回来。", title=TITLE)
        return
    hist = load_hist()
    w = Win(items, hist)
    w.ShowDialog()
    it = w.picked
    if it is None:
        return
    cmd = it["cmd"]
    why = "「{}」{}。".format(it["name"], it.get("note"))
    if it["kind"] == "thl" and not it["note"]:
        # 有宿主入口就优先用：本次会话里新装的插件，按钮有了但 PostCommand 启动不了它（Revit 限制，重启后才行）
        pl = plugin_launcher()
        if pl is not None:
            why = pl.Request(it["id"])     # 空字符串 = 已排好，本插件结束后宿主马上运行它
            if not why:
                save_hist(record_use(hist, it["key"]))
                return
    if cmd is None:
        if center is None:
            forms.alert(why, title=TITLE)
            return
        cmd = center
    try:
        uiapp.PostCommand(cmd)       # 本插件结束后 Revit 接着启动它，和点功能区按钮一样
    except Exception as ex:
        forms.alert("Revit 现在不能启动「{}」：{}".format(it["name"], ex), title=TITLE)
        return
    save_hist(record_use(hist, it["key"]))


if __name__ == "__main__":
    main()
