# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "门窗大样\n与门窗表"
__author__ = "tianheluo"
__doc__ = ("把项目里用到的门窗类型一次排成门窗大样图：每樘带立面、洞口尺寸、分格尺寸、窗台高和楼面线，下面写编号、洞口尺寸和数量。\n"
           "同时按楼层统计数量，可导出门窗表 Excel。\n"
           "大样画在新的图例视图里：先在任意图例中放一个立面方向的图例构件作样板，本插件复制它再逐个换成门窗类型。不改门窗本身；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米
# ============================================================
# @include _shared/arch_geo.py

BAR = 130.0            # 相距不超过这么多的平行棱线算同一根窗框


def divisions(edges, size, other):
    """edges：[(位置, 棱线长)]，位置从洞口一边量起。返回分格线位置 [0, 中梃中心…, size]。
    太短的棱线（把手、合页）和贴着洞边的框不算。"""
    xs = sorted(p for p, L in edges if L >= other * 0.4 and -1.0 <= p <= size + 1.0)
    bars = []
    for x in xs:
        if bars and x - bars[-1][1] <= BAR:
            bars[-1][1] = x
        else:
            bars.append([x, x])
    mids = [(a + b) / 2.0 for a, b in bars if a > BAR and b < size - BAR and b - a <= BAR * 2]
    return [0.0] + [m for m in mids if BAR < m < size - BAR] + [float(size)]


def flow(cells, max_w, gap):
    """从左到右、放满换行地排格子。cells：[(宽, 高)]；返回每格左上角 (x, y)，y 向下为负。"""
    out, x, y, row_h = [], 0.0, 0.0, 0.0
    for w, h in cells:
        if x > 0 and x + w > max_w:
            x, y, row_h = 0.0, y - row_h - gap, 0.0
        out.append((x, y))
        x += w + gap
        row_h = max(row_h, h)
    return out


def table(items, levels):
    """门窗表：items = [dict(cat, no, type, W, H, by={楼层: 数量}, note)]；没有门窗的楼层不出列。"""
    used = [l for l in levels if any(i["by"].get(l) for i in items)]
    rows = [["类别", "编号", "类型", "洞宽 mm", "洞高 mm"] + used + ["合计", "备注"]]
    for i in items:
        rows.append([i["cat"], i["no"], i["type"], int(round(i["W"])), int(round(i["H"]))] + [i["by"].get(l) or "" for l in used]
                    + [sum(i["by"].values()), i["note"]])
    return rows


def one_value(vals, tol=1.0):
    """都一样就返回这个值，否则 None。"""
    vals = list(vals)
    return vals[0] if vals and max(vals) - min(vals) <= tol else None


# ============================================================
# Revit
# ============================================================
import traceback
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/ui_kit.py
# @include _shared/xlsx_lite.py
# @include _shared/arch_rvt.py

doc = revit.doc
TITLE = "门窗大样与门窗表"
CFG = "门窗大样设置"
DEFAULTS = {"比例": 50, "每行宽": 700.0, "编号": "类型名称", "分格": True}
NO_SRC = ("类型名称", "类型标记", "类型注释")


def ptext(e, bip):
    p = e.get_Parameter(bip)
    return (p.AsString() or "").strip() if p is not None else ""


def number_of(sym, how):
    if how == "类型标记":
        s = ptext(sym, DB.BuiltInParameter.ALL_MODEL_TYPE_MARK)
    elif how == "类型注释":
        s = ptext(sym, DB.BuiltInParameter.ALL_MODEL_TYPE_COMMENTS)
    else:
        s = ""
    return s or ar_name(sym)


def height_of(sym, inst):
    for o in (sym, inst):
        for b in (DB.BuiltInParameter.DOOR_HEIGHT, DB.BuiltInParameter.FAMILY_HEIGHT_PARAM):
            p = o.get_Parameter(b)
            if p is not None and p.StorageType == DB.StorageType.Double and p.AsDouble() > 0:
                return p.AsDouble() * AR_FT
        for n in ("高度", "洞口高度", "Height"):
            p = o.LookupParameter(n)
            if p is not None and p.StorageType == DB.StorageType.Double and p.AsDouble() > 0:
                return p.AsDouble() * AR_FT
    bb = inst.get_BoundingBox(None)
    return (bb.Max.Z - bb.Min.Z) * AR_FT


def collect(how):
    """项目里放了的门窗，按类型归并。"""
    levels = [l.Name for l in sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)]
    out = []
    for cat, bic in (("门", DB.BuiltInCategory.OST_Doors), ("窗", DB.BuiltInCategory.OST_Windows)):
        by = {}
        for e in DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType():
            if isinstance(e, DB.FamilyInstance) and e.SuperComponent is None:
                by.setdefault(thl_eid(e.GetTypeId()), []).append(e)
        for es in by.values():
            sym = es[0].Symbol
            cnt = {}
            for e in es:
                l = doc.GetElement(e.LevelId)
                n = l.Name if l is not None else "未定楼层"
                cnt[n] = cnt.get(n, 0) + 1
            sills = []
            for e in es:
                p = e.get_Parameter(DB.BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM)
                if p is not None:
                    sills.append(p.AsDouble() * AR_FT)
            out.append({"cat": cat, "sym": sym, "no": number_of(sym, how), "type": ar_name(sym), "W": ar_insert_width(es[0], DB.XYZ.BasisX),
                        "H": height_of(sym, es[0]), "by": cnt, "note": ptext(sym, DB.BuiltInParameter.ALL_MODEL_DESCRIPTION),
                        "sill": one_value(sills) if cat == "窗" else None})
    out.sort(key=lambda i: (i["cat"] != "门", natural_key(i["no"])))
    return out, levels + ["未定楼层"]


def sym_edges(sym, W, H):
    """族类型几何里的竖直、水平棱线：([(离左边, 长)], [(离底边, 长)])。族坐标 X 沿宽度、Z 向上、宽度居中。"""
    op = DB.Options()
    op.DetailLevel = DB.ViewDetailLevel.Fine
    solids = []

    def walk(g):
        for o in g:
            if isinstance(o, DB.GeometryInstance):
                walk(o.GetInstanceGeometry())
            elif isinstance(o, DB.Solid) and o.Faces.Size > 0:
                solids.append(o)
    geo = sym.get_Geometry(op)
    if geo is None:
        return [], []
    walk(geo)
    vs, hs, zs = [], [], []
    for s in solids:
        for e in s.Edges:
            c = e.AsCurve()
            if not isinstance(c, DB.Line):
                continue
            a, b, d = c.GetEndPoint(0), c.GetEndPoint(1), c.Direction
            zs += [a.Z * AR_FT, b.Z * AR_FT]
            if abs(d.Z) > 0.999:
                vs.append((a.X * AR_FT + W / 2.0, c.Length * AR_FT))
            elif abs(d.X) > 0.999:
                hs.append((a.Z * AR_FT, c.Length * AR_FT))
    z0 = min(zs) if zs else 0.0
    return vs, [(z - z0, L) for z, L in hs]


def legend_comps(v):
    return list(DB.FilteredElementCollector(doc, v.Id).OfCategory(DB.BuiltInCategory.OST_LegendComponents).WhereElementIsNotElementType())


def source_legends():
    return sorted([v for v in DB.FilteredElementCollector(doc).OfClass(DB.View)
                   if v.ViewType == DB.ViewType.Legend and not v.IsTemplate and legend_comps(v)], key=lambda v: natural_key(v.Name))


def build(src, items, cfg):
    """复制样板图例 → 换类型 → 排版 → 标尺寸写字。要在事务里调用。"""
    errs = []
    new = doc.GetElement(src.Duplicate(DB.ViewDuplicateOption.WithDetailing))
    new.Name = ar_unique_view(doc, "门窗大样")
    tid = new.ViewTemplateId
    if tid != DB.ElementId.InvalidElementId:
        new.ViewTemplateId = DB.ElementId.InvalidElementId
    new.Scale = cfg["比例"]
    comps = legend_comps(new)
    tmpl = comps[0]
    keep = tmpl.Id
    junk = [e.Id for e in DB.FilteredElementCollector(doc, new.Id).WhereElementIsNotElementType()
            if e.Id != keep and e.Category is not None and e.ViewSpecific]
    for i in junk:
        try:
            doc.Delete(i)
        except Exception:
            pass                       # 有些内部元素删不掉，不影响
    doc.Regenerate()
    k = float(cfg["比例"])
    made = []
    for it in items:
        el = doc.GetElement(list(DB.ElementTransformUtils.CopyElement(doc, keep, DB.XYZ.Zero))[0])
        p = el.get_Parameter(DB.BuiltInParameter.LEGEND_COMPONENT)
        if p is None or p.IsReadOnly or not p.Set(it["sym"].Id):
            doc.Delete(el.Id)
            errs.append("%s：这个族不能放进图例" % it["no"])
            continue
        made.append((el, it))
    doc.Delete(keep)
    doc.Regenerate()
    if not made:
        raise Exception("没有一个门窗类型能放进图例。")
    flat = 0
    for el, it in made:
        bb = el.get_BoundingBox(new)
        if bb is None or (bb.Max.Y - bb.Min.Y) * AR_FT < it["H"] * 0.5:
            flat += 1
    if flat > len(made) / 2.0:
        raise Exception("样板图例构件不是立面方向。请在图例「%s」里选中图例构件，把选项栏的「视图」改成「立面：前」，再运行。" % src.Name)
    pen = ArPen(doc, new)
    left, below, above = 22 * k, 34 * k, 6 * k          # 左侧尺寸、下方尺寸和文字、上方留白
    cells = [(it["W"] + left, it["H"] + (it["sill"] or 0.0) + below + above) for _, it in made]
    for (el, it), (x, y), (cw, ch) in zip(made, flow(cells, cfg["每行宽"] * k, 10 * k), cells):
        W, H, sill = it["W"], it["H"], it["sill"] or 0.0
        ox, oy = x + left, y - above - H                 # 洞口左下角
        bb = el.get_BoundingBox(new)
        if bb is None:
            errs.append("%s：图例里没有图形" % it["no"])
            continue
        DB.ElementTransformUtils.MoveElement(doc, el.Id, pen.pt(ox + W / 2.0, oy) - DB.XYZ((bb.Min.X + bb.Max.X) / 2.0, bb.Min.Y, 0))
        dv, dh = [0.0, W], [0.0, H]
        if cfg["分格"]:
            try:
                vs, hs = sym_edges(it["sym"], W, H)
                dv, dh = divisions(vs, W, H), divisions(hs, H, W)
            except Exception as ex:
                errs.append("%s：分格没认出来（%s）" % (it["no"], ex))
        fl = oy - sill
        try:
            if len(dv) > 2:
                pen.dims([ox + v for v in dv], fl - 6 * k, False, 1.5 * k)
            pen.dims([ox, ox + W], fl - (12 if len(dv) > 2 else 6) * k, False, 1.5 * k)
            if len(dh) > 2:
                pen.dims([oy + v for v in dh], ox - 6 * k, True, 1.5 * k)
            pen.dims(([fl] if sill > 1.0 else []) + [oy, oy + H], ox - (12 if len(dh) > 2 else 6) * k, True, 1.5 * k)
        except Exception as ex:
            errs.append("%s：尺寸没标全（%s）" % (it["no"], ex))
        pen.line(ox - 4 * k, fl, ox + W + 4 * k, fl, True)
        n = sum(it["by"].values())
        pen.text(ox, fl - 16 * k, "%s\n洞口 %.0f×%.0f　共 %d 樘%s" % (it["no"], W, H, n, "\n窗台高 %.0f" % sill if sill > 1.0 else ""))
    return new, len(made), errs


def shift_check(lv):
    """Shift / Ctrl 选中多行后，勾一个就一起勾、取消一个就一起取消。"""
    busy = []

    def on(sender, e):
        if busy or not lv.Focused:
            return
        item = lv.Items[e.Index]
        if not item.Selected or lv.SelectedItems.Count < 2:
            return
        state = str(e.NewValue) == "Checked"
        busy.append(1)
        try:
            for other in list(lv.SelectedItems):
                if other.Index != e.Index:
                    other.Checked = state
        finally:
            del busy[:]
    lv.ItemCheck += on


class MainForm(WF.Form):
    def __init__(self, cfg, srcs):
        self.cfg, self.srcs, self.result = cfg, srcs, None
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(820, 600)
        ui_lbl(self, "编号取自", 12, 10, 70)
        self.c_no = ui_combo(self, NO_SRC, 84, 10, 130)
        ui_lbl(self, "样板图例", 236, 10, 70)
        self.c_src = ui_combo(self, [v.Name for v in srcs], 308, 10, 300)
        if srcs:
            self.c_src.SelectedIndex = 0
        self.lv = ui_checklist(self, [("类别", 50), ("编号", 150), ("类型", 200), ("洞宽", 70), ("洞高", 70), ("窗台高", 70), ("数量", 60), ("备注", 110)], 12, 44, 796, 400)
        shift_check(self.lv)
        ui_btn(self, "全选", 12, 452, 70, cb=lambda: self.check_all(True))
        ui_btn(self, "全不选", 88, 452, 70, cb=lambda: self.check_all(False))
        ui_lbl(self, "比例 1:", 184, 454, 56)
        self.t_scale = ui_text(self, cfg["比例"], 242, 454, 50)
        ui_lbl(self, "每行纸面宽 mm", 312, 454, 110)
        self.t_w = ui_text(self, "%g" % cfg["每行宽"], 424, 454, 60)
        self.k = WF.CheckBox()
        self.k.Text, self.k.Checked = "标分格尺寸", bool(cfg["分格"])
        self.k.Location, self.k.Size = SD.Point(510, 454), SD.Size(140, 24)
        self.Controls.Add(self.k)
        ui_lbl(self, "窗台高只有同类型都一样时才标。" + ("" if srcs else "项目里还没有带图例构件的图例，只能导出门窗表；要出大样图，先建一张图例，放一个门或窗的图例构件，视图选「立面：前」。"),
               12, 492, 796, 44)
        ui_btn(self, "导出门窗表…", 420, 552, 120, 32, cb=self.export)
        b = ui_btn(self, "生成大样图", 552, 552, 130, 32, cb=self.run)
        b.Enabled = bool(srcs)
        ui_btn(self, "关闭", 694, 552, 114, 32, cb=self.Close)
        self.c_no.SelectedIndexChanged += lambda s, e: self.fill()
        self.c_no.SelectedIndex = max(0, list(NO_SRC).index(cfg["编号"]) if cfg["编号"] in NO_SRC else 0)

    def fill(self):
        self.cfg["编号"] = "%s" % self.c_no.SelectedItem
        self.items, self.levels = collect(self.cfg["编号"])
        self.lv.Items.Clear()
        for i in self.items:
            ui_item(self.lv, [i["cat"], i["no"], i["type"], "%.0f" % i["W"], "%.0f" % i["H"], "" if i["sill"] is None else "%.0f" % i["sill"],
                              sum(i["by"].values()), i["note"]], i, True)

    def check_all(self, on):
        for it in self.lv.Items:
            it.Checked = on

    def picked(self):
        r = [it.Tag for it in self.lv.Items if it.Checked]
        if not r:
            forms.alert("先勾选门窗类型。", title=TITLE)
        return r

    def export(self):
        r = self.picked()
        if not r:
            return
        path = forms.save_file(file_ext='xlsx', default_name="门窗表.xlsx", title=TITLE)
        if path:
            rows = table(r, self.levels)
            xlsx_write(path, [("门窗表", rows, {"widths": [8, 18, 26, 10, 10] + [8] * (len(rows[0]) - 7) + [8, 24]})])
            forms.alert("已导出：\n" + path, title=TITLE)

    def run(self):
        r = self.picked()
        if not r:
            return
        try:
            self.cfg["比例"], self.cfg["每行宽"] = int(self.t_scale.Text), float(self.t_w.Text)
            if self.cfg["比例"] < 1 or self.cfg["每行宽"] < 50:
                raise ValueError()
        except ValueError:
            forms.alert("比例和每行宽要填数字，每行宽不小于 50。", title=TITLE)
            return
        self.cfg["分格"] = self.k.Checked
        self.result = (self.srcs[self.c_src.SelectedIndex], r)
        self.Close()


def main():
    if not collect(NO_SRC[0])[0]:
        forms.alert("模型里没有门窗。", title=TITLE)
        return
    cfg = ar_load(CFG, DEFAULTS)
    f = MainForm(cfg, source_legends())
    ff_fit(f)
    f.ShowDialog()
    ar_save(CFG, cfg)
    if not f.result:
        return
    try:
        with ArTx(doc, TITLE):
            v, n, errs = build(f.result[0], f.result[1], cfg)
    except Exception as ex:
        forms.alert("没有生成，已全部回滚：\n%s\n\n%s" % (ex, traceback.format_exc()[-700:]), title=TITLE)
        return
    msg = "已在图例「%s」里排好 %d 个门窗大样。" % (v.Name, n)
    if errs:
        msg += "\n\n需要看一下：\n" + "\n".join(errs[:12])
    forms.alert(msg + "\n\n可 Ctrl+Z 一次撤销。", title=TITLE)
    try:
        revit.uidoc.ActiveView = v
    except Exception:
        pass


if __name__ == "__main__":
    main()
