# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间室内\n立面一键生成"
__author__ = "tianheluo"
__doc__ = ("在平面里给选中的房间（不选就从列表勾选）每间放一个立面符号、一次建好朝四个方向的室内立面，裁剪框按房间大小收好，视图名自动起成「101 办公室-北」这样。\n"
           "需要在楼层平面里运行；可选立面类型、比例和视图样板；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def facing(dx, dy):
    """视线方向（看向哪边）→ 北/东/南/西（项目北，y 向上为北）。"""
    if abs(dx) >= abs(dy):
        return "东" if dx > 0 else "西"
    return "北" if dy > 0 else "南"


def unique_name(base, taken):
    """taken 是已有视图名集合；重名时加 (2)、(3)…，并把新名字加进 taken。"""
    name = base
    i = 2
    while name in taken:
        name = "{}({})".format(base, i)
        i += 1
    taken.add(name)
    return name


def extent(points, margin):
    """裁剪坐标系里的二维点 → (minx, miny, maxx, maxy)，四周加 margin。"""
    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    return min(xs) - margin, min(ys) - margin, max(xs) + margin, max(ys) + margin


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "房间室内立面一键生成"
NO_TPL = "（不套样板）"


def room_label(r):
    p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
    return "{} {}".format(r.Number or "", p.AsString() if p is not None else "").strip()


def _clip(s, t):
    for i in range(3):
        s.Row(i, "%d 办公室" % (101 + i), t > 0.3 and i < 2, False)
    s.Button("生成", 200, 92, 66, t > 0.7)
    s.Mouse(t, 0.0, 150, 110, 0.25, 32, 22, 0.45, 32, 46, 0.68, 232, 104)
    s.Click(t, 0.28, 32, 22)
    s.Click(t, 0.48, 32, 46)
    s.Click(t, 0.7, 232, 104)
    if t > 0.8:
        s.Done(t)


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


def ask(rooms, checked, type_names, tpl_names):
    """一个窗口里挑房间、填参数。返回 (房间下标, 参数) 或 None。参数记住上次。"""
    old = rk_load("int-elevs", {})
    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = SD.Size(660, 420)
    ui_lbl(f, "勾选房间，每间生成朝四个方向的室内立面。", 12, 6, 630)
    lv = ui_checklist(f, [("房间", 250)], 12, 36, 280, 330)
    for i, r in enumerate(rooms):
        ui_item(lv, [room_label(r)], i, i in checked)
    every = WF.CheckBox()
    every.Text = "全选"
    every.Location = SD.Point(14, 376)
    every.Size = SD.Size(80, 26)
    every.Checked = len(checked) == len(rooms)
    f.Controls.Add(every)

    def pick(label, y, items, value, editable=False):
        ui_lbl(f, label, 310, y, 130)
        c = ui_combo(f, items, 444, y, 200)
        if editable:
            c.DropDownStyle = WF.ComboBoxStyle.DropDown
            c.Text = value
        else:
            c.SelectedIndex = items.index(value) if value in items else 0
        return c
    kind = pick("立面类型", 40, type_names, old.get("type"))
    scale = pick("比例 1:", 76, ["20", "25", "30", "50", "100"], old.get("scale") or "50", True)
    tpl = pick("视图样板", 112, tpl_names, old.get("tpl"))
    ui_lbl(f, "裁剪框外扩（毫米）", 310, 148, 130)
    margin = ui_text(f, old.get("margin") or "300", 444, 148, 200)
    ui_lbl(f, "视图名", 310, 184, 130)
    name = ui_text(f, old.get("name") or "{房间}-{朝向}", 444, 184, 200)
    ui_lbl(f, "可用 {房间}、{朝向}", 444, 212, 200)
    note = ui_lbl(f, "", 310, 330, 334, 40)

    ok = WF.Button()
    ok.Location = SD.Point(458, 378)
    ok.Size = SD.Size(100, 30)
    cancel = WF.Button()
    cancel.Text = "取消"
    cancel.Location = SD.Point(566, 378)
    cancel.Size = SD.Size(78, 30)
    cancel.DialogResult = WF.DialogResult.Cancel
    f.Controls.Add(ok)
    f.Controls.Add(cancel)
    f.AcceptButton = ok
    f.CancelButton = cancel
    lk_help(f, TITLE, [lk_clip("出室内立面", "勾选房间，点「生成」，每个房间得到四个立面。", _clip)], 310, 379)

    def count():
        n = lv.CheckedItems.Count
        ok.Text = "生成 %d 个" % (n * 4)
        ok.Enabled = n > 0

    def check_all(sender, e):
        for it in lv.Items:
            it.Checked = every.Checked

    result = []

    def confirm(sender, e):
        values = {"type": kind.SelectedItem, "scale": scale.Text, "tpl": tpl.SelectedItem,
                  "margin": margin.Text, "name": name.Text}
        out = dict(values)
        for key, label, lo, hi in (("scale", "比例", 1, 10000), ("margin", "裁剪框外扩", 0, 100000)):
            try:
                out[key] = float(values[key].strip())
            except ValueError:
                out[key] = None
            if out[key] is None or not lo <= out[key] <= hi:
                note.Text = "「%s」要填 %d 到 %d 之间的数字。" % (label, lo, hi)
                return
        rk_save("int-elevs", values)
        result.append(([it.Tag for it in lv.CheckedItems], out))
        f.DialogResult = WF.DialogResult.OK
        f.Close()

    lv.ItemChecked += lambda s, e: count()
    shift_check(lv)
    every.CheckedChanged += check_all
    ok.Click += confirm
    count()
    f.Shown += lambda s, e: count()
    ff_fit(f)
    f.ShowDialog()
    return result[0] if result else None


def main():
    doc = revit.doc
    plan = doc.ActiveView
    if plan.ViewType != DB.ViewType.FloorPlan:
        forms.alert("请在楼层平面里运行。", title=TITLE)
        return
    selected = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    selected = [r for r in selected if isinstance(r, DB.SpatialElement) and r.Area > 0]
    rooms = [r for r in DB.FilteredElementCollector(doc, plan.Id).OfCategory(DB.BuiltInCategory.OST_Rooms)
             if r.Area > 0]
    known = set(thl_eid(r.Id) for r in rooms)
    rooms += [r for r in selected if thl_eid(r.Id) not in known]
    if not rooms:
        forms.alert("当前平面里没有已放置的房间。", title=TITLE)
        return
    rooms.sort(key=room_label)
    vfts = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.Elevation]
    if not vfts:
        forms.alert("项目里没有立面视图类型。", title=TITLE)
        return
    names = [DB.Element.Name.GetValue(t) for t in vfts]
    tpls = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSection) if v.IsTemplate]
    picked = set(thl_eid(r.Id) for r in selected)
    checked = set(i for i, r in enumerate(rooms) if not picked or thl_eid(r.Id) in picked)
    answer = ask(rooms, checked, names, [NO_TPL] + sorted(v.Name for v in tpls))
    if answer is None:
        return
    rooms = [rooms[i] for i in answer[0]]
    c = answer[1]
    vft = vfts[names.index(c["type"])]
    scale, margin = int(c["scale"]), c["margin"] / RK_FT
    tpl = ([v for v in tpls if v.Name == c["tpl"]] or [None])[0]
    pat = c["name"].strip() or "{房间}-{朝向}"
    taken = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    made, bad = 0, []
    with revit.Transaction(TITLE):
        for r in rooms:
            bb = r.get_BoundingBox(None)
            if bb is None:
                bad.append(room_label(r))
                continue
            o = (bb.Min + bb.Max) * 0.5
            o = DB.XYZ(o.X, o.Y, plan.GenLevel.Elevation if plan.GenLevel is not None else o.Z)
            try:
                m = DB.ElevationMarker.CreateElevationMarker(doc, vft.Id, o, scale)
            except Exception:
                bad.append(room_label(r))
                continue
            for i in range(4):
                try:
                    v = m.CreateElevation(doc, plan.Id, i)
                except Exception:
                    continue
                look = v.ViewDirection.Negate()
                v.Name = unique_name(rk_view_name(pat.replace("{房间}", room_label(r)).replace("{朝向}", facing(look.X, look.Y))), taken)
                try:
                    cb = v.CropBox
                    inv = cb.Transform.Inverse
                    pts = []
                    for x in (bb.Min.X, bb.Max.X):
                        for y in (bb.Min.Y, bb.Max.Y):
                            for z in (bb.Min.Z, bb.Max.Z):
                                q = inv.OfPoint(DB.XYZ(x, y, z))
                                pts.append((q.X, q.Y))
                    x0, y0, x1, y1 = extent(pts, margin)
                    cb.Min = DB.XYZ(x0, y0, cb.Min.Z)
                    cb.Max = DB.XYZ(x1, y1, cb.Max.Z)
                    v.CropBox = cb
                    v.CropBoxActive = True
                except Exception:
                    pass
                if tpl is not None:
                    try:
                        v.ViewTemplateId = tpl.Id
                    except Exception:
                        pass
                made += 1
    msg = "已为 {} 个房间生成 {} 个室内立面。".format(len(rooms) - len(bad), made)
    if bad:
        msg += "\n没生成的房间：" + "、".join(bad[:20])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
