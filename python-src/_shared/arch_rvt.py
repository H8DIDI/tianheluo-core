# ---- arch_rvt（天河落共用片段，打包时内联进脚本）---------------------------------
# 土建 / 装修类插件共用的 Revit 小工具。先 include compat.py、arch_geo.py；脚本里已有 DB、forms。
# 坐标约定：返回给纯计算部分的都是毫米，写回 Revit 时再除以 AR_FT。
import io as _ar_io
import os as _ar_os
import json as _ar_json
import System as _ar_System
from System.Collections.Generic import List as _ar_List

AR_FT = 304.8


def ar_name(e):
    return DB.Element.Name.GetValue(e)


def ar_cfg_path(name):
    d = _ar_os.path.join(_ar_System.Environment.GetFolderPath(_ar_System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
    return _ar_os.path.join(d, name + '.json')


def ar_load(name, defaults):
    c = dict(defaults)
    p = ar_cfg_path(name)
    if _ar_os.path.exists(p):
        try:
            with _ar_io.open(p, 'r', encoding='utf-8-sig') as f:
                c.update(_ar_json.load(f))
        except Exception:
            pass
    return c


def ar_save(name, cfg):
    p = ar_cfg_path(name)
    try:
        if not _ar_os.path.isdir(_ar_os.path.dirname(p)):
            _ar_os.makedirs(_ar_os.path.dirname(p))
        with _ar_io.open(p, 'w', encoding='utf-8') as f:
            f.write(_ar_json.dumps(cfg, ensure_ascii=False, indent=2))
    except Exception:
        pass      # 存不下设置不影响本次生成


class _ArQuiet(DB.IFailuresPreprocessor):
    """把「墙重叠」「连接但不相交」这类警告收掉（数一数，结果里报），错误照常弹出。"""
    count = 0

    def PreprocessFailures(self, fa):
        for m in list(fa.GetFailureMessages()):
            if m.GetSeverity() == DB.FailureSeverity.Warning:
                _ArQuiet.count += 1
                fa.DeleteWarning(m)
        return DB.FailureProcessingResult.Continue


class ArTx(object):
    """with ArTx(doc, '名称')：正常提交、出错回滚；提交被 Revit 拒绝时抛错，不假装成功。"""
    def __init__(self, doc, name):
        self.t = DB.Transaction(doc, name)

    def __enter__(self):
        _ArQuiet.count = 0
        self.t.Start()
        o = self.t.GetFailureHandlingOptions()
        o.SetFailuresPreprocessor(_ArQuiet())
        self.t.SetFailureHandlingOptions(o)
        return self

    def __exit__(self, et, ev, tb):
        if et is not None:
            if self.t.HasStarted() and not self.t.HasEnded():
                self.t.RollBack()
            return False
        if self.t.Commit() != DB.TransactionStatus.Committed:
            raise Exception('Revit 没有接受这次修改，已回滚。')
        return False


def ar_warnings():
    return _ArQuiet.count


def ar_set(e, bip, v):
    p = e.get_Parameter(bip)
    if p is None or p.IsReadOnly:
        return False
    return p.Set(v)


def ar_mark(e, text):
    """在「注释」里写标记，重跑时靠它找到上次生成的构件。"""
    ar_set(e, DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, text)


def ar_marked(doc, bics, prefix):
    out = []
    for b in bics:
        for e in DB.FilteredElementCollector(doc).OfCategory(b).WhereElementIsNotElementType():
            p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            if p is not None and (p.AsString() or '').startswith(prefix):
                out.append(e)
    return out


def ar_delete(doc, elems):
    n = 0
    for i in [e.Id for e in elems]:
        if doc.GetElement(i) is not None:
            doc.Delete(i)
            n += 1
    return n


def ar_layer_types(doc, cls):
    """能当面层用的系统类型：基本墙 / 楼板（不含基础底板）/ 带构造层的天花板。"""
    out = []
    for t in DB.FilteredElementCollector(doc).OfClass(cls):
        try:
            if cls == DB.WallType and t.Kind != DB.WallKind.Basic:
                continue
            if cls == DB.FloorType and t.IsFoundationSlab:
                continue
            if t.GetCompoundStructure() is None:
                continue
        except Exception:
            continue
        out.append(t)
    return sorted(out, key=ar_name)


def ar_ensure_type(doc, cls, name, mm):
    """按名字找类型；没有就复制一个并改成单层、厚 mm。要在事务里调用。"""
    ts = ar_layer_types(doc, cls)
    for t in ts:
        if ar_name(t) == name:
            return t
    if not ts:
        raise Exception('项目里没有可以复制的%s类型。' % {'WallType': '基本墙', 'FloorType': '楼板'}.get(cls.__name__, '天花板'))
    ts.sort(key=lambda t: t.GetCompoundStructure().LayerCount)
    new = ts[0].Duplicate(name)
    cs = new.GetCompoundStructure()
    if cs.LayerCount == 1:
        cs.SetLayerWidth(0, mm / AR_FT)
    else:
        cap = cs.EndCap
        cs = DB.CompoundStructure.CreateSingleLayerCompoundStructure(DB.MaterialFunctionAssignment.Structure, mm / AR_FT,
                                                                     DB.ElementId.InvalidElementId)
        cs.EndCap = cap
    new.SetCompoundStructure(cs)
    return new


def ar_type_mm(t):
    return t.GetCompoundStructure().GetWidth() * AR_FT


def ar_floor(doc, loops, ftype, level):
    """loops：[[DB.Curve]]，第一条是外轮廓，其余是洞口，都是水平的。返回楼板。"""
    if hasattr(DB.Floor, 'Create'):                      # 2022+
        ls = _ar_List[DB.CurveLoop]()
        for l in loops:
            cl = DB.CurveLoop()
            for c in l:
                cl.Append(c)
            ls.Add(cl)
        return DB.Floor.Create(doc, ls, ftype.Id, level.Id)

    def arr(l):
        a = DB.CurveArray()
        for c in l:
            a.Append(c)
        return a
    f = doc.Create.NewFloor(arr(loops[0]), ftype, level, False)
    if len(loops) > 1:
        doc.Regenerate()
        for l in loops[1:]:
            doc.Create.NewOpening(f, arr(l), True)
    return f


def ar_wall_base(w):
    """墙底绝对标高、墙高（毫米，内部坐标）。"""
    lv = w.Document.GetElement(w.LevelId)
    bo = w.get_Parameter(DB.BuiltInParameter.WALL_BASE_OFFSET).AsDouble()
    h = w.get_Parameter(DB.BuiltInParameter.WALL_USER_HEIGHT_PARAM).AsDouble()
    return (lv.ProjectElevation + bo) * AR_FT, h * AR_FT


def ar_is_straight(w):
    return isinstance(w, DB.Wall) and isinstance(w.Location, DB.LocationCurve) and isinstance(w.Location.Curve, DB.Line) \
        and w.WallType.Kind == DB.WallKind.Basic


def ar_wall_axes(w):
    c = w.Location.Curve
    a, b = c.GetEndPoint(0), c.GetEndPoint(1)
    return a, (b - a).Normalize()


def ar_face_loops(face, origin, u, v):
    """平面的所有边界环，换成 (沿 u, 沿 v) 的毫米坐标。"""
    out = []
    for loop in face.GetEdgesAsCurveLoops():
        pts = []
        for c in loop:
            for p in list(c.Tessellate())[:-1]:
                d = p - origin
                pts.append((d.DotProduct(u) * AR_FT, d.DotProduct(v) * AR_FT))
        if len(pts) >= 3:
            out.append(pts)
    return out


def ar_wall_loops(w):
    """直墙立面轮廓（已扣门窗洞和切掉它的梁柱）：[(沿墙方向, 离墙底高度)] 的环。"""
    o, u = ar_wall_axes(w)
    z0, _ = ar_wall_base(w)
    o = DB.XYZ(o.X, o.Y, z0 / AR_FT)
    out = []
    for r in DB.HostObjectUtils.GetSideFaces(w, DB.ShellLayerType.Exterior):
        f = w.GetGeometryObjectFromReference(r)
        if isinstance(f, DB.PlanarFace):
            out += ar_face_loops(f, o, u, DB.XYZ.BasisZ)
    return out


def ar_insert_width(e, u):
    """门窗洞宽（毫米）：先读宽度参数，读不到就量外包框在沿墙方向的长度。"""
    for o in (e, e.Document.GetElement(e.GetTypeId())):
        if o is None:
            continue
        for b in (DB.BuiltInParameter.DOOR_WIDTH, DB.BuiltInParameter.FAMILY_WIDTH_PARAM):
            p = o.get_Parameter(b)
            if p is not None and p.StorageType == DB.StorageType.Double and p.AsDouble() > 0:
                return p.AsDouble() * AR_FT
        for n in ('宽度', '洞口宽度', 'Width'):
            p = o.LookupParameter(n)
            if p is not None and p.StorageType == DB.StorageType.Double and p.AsDouble() > 0:
                return p.AsDouble() * AR_FT
    bb = e.get_BoundingBox(None)
    d = bb.Max - bb.Min
    return (abs(d.X * u.X) + abs(d.Y * u.Y)) * AR_FT


# ---- 画图（绘图视图 / 图例 / 平面里的详图线、文字、尺寸）----
def ar_unique_view(doc, base):
    for ch in '\\:{}[]|;<>?`~':
        base = base.replace(ch, '-')
    used = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    n, i = base, 2
    while n in used:
        n = '%s (%d)' % (base, i)
        i += 1
    return n


def ar_drafting(doc, name, scale):
    ts = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.Drafting]
    if not ts:
        raise Exception('项目里没有「绘图视图」类型。')
    v = DB.ViewDrafting.Create(doc, ts[0].Id)
    v.Name = ar_unique_view(doc, name)
    v.Scale = scale
    return v


def ar_line_style(doc, bic):
    try:
        return DB.Category.GetCategory(doc, bic).GetGraphicsStyle(DB.GraphicsStyleType.Projection)
    except Exception:
        return None


class ArPen(object):
    """在视图里画毫米坐标的线和字。plane=(原点, u, v)，默认是绘图视图的 XY 平面。"""
    def __init__(self, doc, view, plane=None):
        self.doc, self.view = doc, view
        self.o, self.u, self.v = plane or (DB.XYZ.Zero, DB.XYZ.BasisX, DB.XYZ.BasisY)
        self.thin = ar_line_style(doc, DB.BuiltInCategory.OST_CurvesThinLines)
        self.wide = ar_line_style(doc, DB.BuiltInCategory.OST_CurvesWideLines)
        self.tt = doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType)
        self.short = doc.Application.ShortCurveTolerance * AR_FT
        self.lines = 0

    def pt(self, x, y):
        return self.o + self.u * (x / AR_FT) + self.v * (y / AR_FT)

    def line(self, x0, y0, x1, y1, wide=False):
        if _ag_m.hypot(x1 - x0, y1 - y0) <= self.short * 1.01:
            return None
        c = self.doc.Create.NewDetailCurve(self.view, DB.Line.CreateBound(self.pt(x0, y0), self.pt(x1, y1)))
        st = self.wide if wide else self.thin
        if st is not None:
            c.LineStyle = st
        self.lines += 1
        return c

    def poly(self, pts, wide=False):
        for i in range(len(pts)):
            self.line(pts[i - 1][0], pts[i - 1][1], pts[i][0], pts[i][1], wide)

    def text(self, x, y, s, center=False):
        op = DB.TextNoteOptions(self.tt)
        if center:
            op.HorizontalAlignment = DB.HorizontalTextAlignment.Center
        return DB.TextNote.Create(self.doc, self.view.Id, self.pt(x, y), s, op)

    def dims(self, marks, at, vertical=False, tick=100.0):
        """marks：沿一个方向的若干位置；at：尺寸线在另一方向的位置。先画短界线，再对界线标尺寸。"""
        ra = DB.ReferenceArray()
        for m in marks:
            c = self.line(at - tick, m, at + tick, m) if vertical else self.line(m, at - tick, m, at + tick)
            ra.Append(c.GeometryCurve.Reference)
        a, b = (self.pt(at, marks[0]), self.pt(at, marks[-1])) if vertical else (self.pt(marks[0], at), self.pt(marks[-1], at))
        return self.doc.Create.NewDimension(self.view, DB.Line.CreateBound(a, b), ra)
# ---- arch_rvt 结束 --------------------------------------------------------------
