# ---- compat（天河落共用片段，打包时内联进脚本）---------------------------------
# 让同一份插件脚本在 Revit 2020 和 Revit 2026 里都能跑（中间的 2021–2025 大体按功能探测，同样适用）。
# 原则：不用「年份」判断，用「这个 API 在不在」判断（hasattr），Autodesk 以后再改名也不用来改版本表。
#   thl_eid(x)      ElementId → 整数（2024 起新增 .Value，更早只有 .IntegerValue；2026 已删 .IntegerValue）
#   thl_make_eid(n) 整数 → ElementId（2024 起要 Int64）
#   thl_bic(cat)    Category → BuiltInCategory 枚举（Category.BuiltInCategory 是 2022 起才有的）
#   THL_HAS_*       有没有某个新功能，没有的时候脚本走降级写法，别硬调（硬调会 AttributeError）
# 名字都带 thl_ 前缀，是为了不和插件里常见的局部变量名 eid / bic 撞上（局部变量会盖住同名函数）。
import clr as _cp_clr
import System as _cp_System
from Autodesk.Revit import DB as _cpDB

THL_HAS_ID_VALUE = hasattr(_cpDB.ElementId, 'Value')                       # 2024+
THL_HAS_CAT_BIC = hasattr(_cpDB.Category, 'BuiltInCategory')               # 2022+
THL_HAS_FORGE_TYPES = hasattr(_cpDB, 'SpecTypeId') and hasattr(_cpDB, 'GroupTypeId')   # 2022+ / 2024+
THL_HAS_PDF_EXPORT = hasattr(_cpDB, 'PDFExportOptions')                    # 2022+
THL_HAS_TOPOSOLID = hasattr(_cpDB.BuiltInCategory, 'OST_Toposolid')        # 2024+
THL_HAS_SHEET_COLLECTION = hasattr(_cpDB, 'SheetCollection')               # 2025+
THL_HAS_GROUP_TYPES = hasattr(_cpDB, 'GroupTypeId')                         # 2022+（参数分组改用 ForgeTypeId）
THL_HAS_VP_TRANSFORM = hasattr(_cpDB.Viewport, 'GetProjectionToSheetTransform')   # 2022+


def thl_eid(x):
    """ElementId → 整数；None 或不是 ElementId 返回 -1。"""
    if x is None:
        return -1
    if THL_HAS_ID_VALUE:
        try:
            return int(x.Value)
        except AttributeError:
            pass
    try:
        return int(x.IntegerValue)
    except AttributeError:
        return int(x)


def thl_make_eid(n):
    """整数 → ElementId（2024 起要 Int64）；BuiltInCategory / BuiltInParameter 枚举直接转。"""
    if isinstance(n, (_cpDB.BuiltInCategory, _cpDB.BuiltInParameter)):
        return _cpDB.ElementId(n)
    n = int(n)
    if THL_HAS_ID_VALUE:
        return _cpDB.ElementId(_cp_System.Int64(n))
    return _cpDB.ElementId(n)


def thl_bic(cat):
    """Category → DB.BuiltInCategory 枚举值；自定义类别（ID 为正数）返回 None。"""
    if cat is None:
        return None
    if THL_HAS_CAT_BIC:
        try:
            return cat.BuiltInCategory
        except Exception:
            return None
    v = thl_eid(cat.Id)
    if v >= 0:
        return None
    try:
        return _cp_System.Enum.ToObject(_cpDB.BuiltInCategory, v)
    except Exception:
        return None


def thl_group(name='Data'):
    """参数分组：2022+ 用 GroupTypeId.<name>（ForgeTypeId），更早用 BuiltInParameterGroup.PG_<NAME>。
    name 用 GroupTypeId 的写法（Data、Geometry、Constraints、IdentityData、Text、General 等）。"""
    if THL_HAS_GROUP_TYPES:
        g = getattr(_cpDB.GroupTypeId, name, None)
        return g if g is not None else _cpDB.GroupTypeId.Data
    old = {'IdentityData': 'PG_IDENTITY_DATA', 'Geometry': 'PG_GEOMETRY', 'Constraints': 'PG_CONSTRAINTS',
           'Text': 'PG_TEXT', 'General': 'PG_GENERAL', 'Graphics': 'PG_GRAPHICS', 'Materials': 'PG_MATERIALS',
           'Construction': 'PG_CONSTRUCTION', 'Data': 'PG_DATA'}.get(name, 'PG_' + name.upper())
    return getattr(_cpDB.BuiltInParameterGroup, old, _cpDB.BuiltInParameterGroup.PG_DATA)


def thl_bind(doc, definition, binding, group='Data'):
    """把参数定义绑定到类别（ParameterBindings.Insert），分组按版本自动选写法。"""
    return doc.ParameterBindings.Insert(definition, binding, thl_group(group))


def thl_spec(name):
    """参数数据类型：'Length' / 'Text' / 'Number' / 'Integer' / 'YesNo'。2022+ 返回 SpecTypeId，更早返回 ParameterType。"""
    if hasattr(_cpDB, 'SpecTypeId'):
        if name == 'Text':
            return _cpDB.SpecTypeId.String.Text
        if name == 'Integer':
            return _cpDB.SpecTypeId.Int.Integer
        if name == 'YesNo':
            return _cpDB.SpecTypeId.Boolean.YesNo
        return getattr(_cpDB.SpecTypeId, name)
    return getattr(_cpDB.ParameterType, name)


def thl_is_spec(definition, name):
    """参数定义是不是某种数据类型（name 同 thl_spec）。取不到返回 False。"""
    try:
        if hasattr(definition, 'GetDataType'):
            return definition.GetDataType() == thl_spec(name)
        return definition.ParameterType == thl_spec(name)
    except Exception:
        return False


def thl_spec_name(definition):
    """参数数据类型的简短名字（如 length、text、number），用于显示 / 比较；取不到返回空串。"""
    try:
        if hasattr(definition, 'GetDataType'):
            return str(definition.GetDataType().TypeId).split(':')[-1].split('-')[0]
        return str(definition.ParameterType).lower()
    except Exception:
        return ''


class _ThlVpT(object):
    def __init__(self, origin):
        self.Origin = origin


def thl_vp_transform(vp, view=None):
    """视口的「视图 → 图纸」变换（只保证 .Origin 可用）。2022+ 直接用 GetProjectionToSheetTransform；
    更早的版本按「视口外框中心 = 裁剪框中心」反推原点（视图里有远处注释撑大外框时会有偏差）。"""
    if THL_HAS_VP_TRANSFORM:
        return vp.GetProjectionToSheetTransform()
    if view is None:
        view = vp.Document.GetElement(vp.ViewId)
    cb = view.CropBox
    sc = float(view.Scale)
    c = vp.GetBoxCenter()
    return _ThlVpT(_cpDB.XYZ(c.X - (cb.Min.X + cb.Max.X) / 2.0 / sc, c.Y - (cb.Min.Y + cb.Max.Y) / 2.0 / sc, 0))


def thl_bic_by_name(name):
    """按名字取 BuiltInCategory（如 'OST_Toposolid'）；这个版本没有就返回 None，不报错。"""
    return getattr(_cpDB.BuiltInCategory, name, None)
