# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间装修\n面层生成"
__author__ = "tianheluo"
__doc__ = ("按房间批量生成装修面层：楼地面、墙面、墙裙、踢脚线、天花板一次建好，并列出每间房的面层工程量。\n"
           "按房间名称指定做法（如「卫生间」用地砖 + 墙砖），做法会记住，下次同名房间自动带出。\n"
           "墙面面层和原墙连接，门窗洞自动留出；踢脚线遇门断开；幕墙和房间分隔线处不生成。\n"
           "先预览再生成，重跑会替换上次生成的面层；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米
# ============================================================
import re

# @include _shared/arch_geo.py

PARTS = ("楼地面", "墙面", "墙裙", "踢脚线", "天花板")
NONE = "（不做）"
NEW = "新建："


def preset(text):
    """「新建：THL 墙面抹灰 20mm」→ (类型名, 厚度)；不是新建项返回 None。"""
    if not text.startswith(NEW):
        return None
    name = text[len(NEW):]
    m = re.search(r"(\d+(?:\.\d+)?)mm$", name)
    return (name, float(m.group(1))) if m else None


def heights(room_h, floor_top, wall_h, dado_h, skirt_h, ceil_h, has):
    """各部位的 (底, 高)，相对房间底标高。has：做哪些部位。墙面高填 0 时做到天花板底，没有天花板就做到房间顶。"""
    top = wall_h if wall_h > 0 else (ceil_h if has.get("天花板") else room_h)
    base = floor_top if has.get("楼地面") else 0.0
    out = {}
    split = base
    if has.get("墙裙"):
        split = min(top, base + dado_h)
        out["墙裙"] = (base, split - base)
    if has.get("墙面"):
        out["墙面"] = (split, top - split)
    if has.get("踢脚线"):
        out["踢脚线"] = (base, skirt_h)
    return dict((k, v) for k, v in out.items() if v[1] > 1.0)


def merge_runs(segs, keys, tol=0.5):
    """把同一道墙上首尾相接、方向相同的碎段并成一段。返回 [(边, key)]，顺序不变。"""
    out = []
    for (a, b), k in zip(segs, keys):
        if out and k is not None and out[-1][1] == k:
            (p, q), _ = out[-1]
            L = _ag_m.hypot(b[0] - p[0], b[1] - p[1])
            off = abs((b[0] - p[0]) * (q[1] - p[1]) - (b[1] - p[1]) * (q[0] - p[0])) / max(L, 1e-9)
            fwd = (q[0] - p[0]) * (b[0] - a[0]) + (q[1] - p[1]) * (b[1] - a[1]) > 0
            if off < tol and fwd:
                out[-1] = ((p, b), k)
                continue
        out.append(((a, b), k))
    return out


def door_cuts(seg, doors):
    """seg：踢脚线所在边；doors：[(中心点, 宽)]。返回去掉门洞后剩下的边。"""
    (ax, ay), (bx, by) = seg
    L = _ag_m.hypot(bx - ax, by - ay)
    ux, uy = (bx - ax) / L, (by - ay) / L
    cuts = []
    for (cx, cy), w in doors:
        s = (cx - ax) * ux + (cy - ay) * uy
        cuts.append((s - w / 2.0, s + w / 2.0))
    return [((ax + ux * s, ay + uy * s), (ax + ux * e, ay + uy * e)) for s, e in ag_subtract(0.0, L, cuts)]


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
TITLE = "房间装修面层生成"
CFG = "房间装修面层设置"
MARK = "THL装修:"
HAS_CEILING = hasattr(DB.Ceiling, 'Create')       # 2022+
CLS = {"楼地面": DB.FloorType, "墙面": DB.WallType, "墙裙": DB.WallType, "踢脚线": DB.WallType, "天花板": DB.CeilingType}
PRESETS = {"楼地面": ["THL 地砖面层 50mm", "THL 水泥砂浆面层 20mm"], "墙面": ["THL 墙面抹灰 20mm", "THL 墙砖面层 25mm"],
           "墙裙": ["THL 墙裙面砖 25mm"], "踢脚线": ["THL 踢脚线 10mm"], "天花板": []}
DEFAULTS = {"做法": {}, "地面顶偏移": 0.0, "墙面高": 0.0, "墙裙高": 1200.0, "踢脚高": 100.0, "天花高": 2600.0, "写房间参数": True}
NUMS = [("地面顶偏移", "地面面层顶（相对房间底）"), ("墙面高", "墙面做到多高（0=到天花或房间顶）"), ("墙裙高", "墙裙高"),
        ("踢脚高", "踢脚线高"), ("天花高", "天花板高")]


def room_name(r):
    return (r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or "").strip() or "（无名称）"


def rooms_in(level):
    out = []
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
        if r.Area > 0 and (level is None or r.LevelId == level.Id):
            out.append(r)
    return out


def room_loops(r):
    """[[(曲线, 边界构件)]]，外轮廓在前；方向统一成房间在左手边。"""
    loops = []
    for l in r.GetBoundarySegments(DB.SpatialElementBoundaryOptions()):
        cs = [(s.GetCurve(), doc.GetElement(s.ElementId)) for s in l]
        pts = [(p.X * AR_FT, p.Y * AR_FT) for c, _ in cs for p in list(c.Tessellate())[:-1]]
        loops.append((ag_area(pts), cs))
    loops.sort(key=lambda x: -abs(x[0]))
    out = []
    for i, (a, cs) in enumerate(loops):
        if (a > 0) != (i == 0):
            cs = [(c.CreateReversed(), e) for c, e in reversed(cs)]
        out.append(cs)
    return out, abs(loops[0][0]) - sum(abs(a) for a, _ in loops[1:]) if loops else 0.0


def skip_edge(e):
    """幕墙、房间分隔线这种边不贴面层。"""
    if e is None:
        return False
    if isinstance(e, DB.Wall):
        return e.WallType.Kind == DB.WallKind.Curtain
    return isinstance(e, DB.CurveElement)


def xy(p):
    return (p.X * AR_FT, p.Y * AR_FT)


def edges_of(cs):
    """一个环 → 合并后的边 [dict(line/arc, host)]。"""
    out = []
    run, keys, hosts = [], [], {}

    def flush():
        for seg, k in merge_runs(run, keys):
            out.append({"seg": seg, "arc": None, "host": hosts.get(k)})
        del run[:]
        del keys[:]
    for c, e in cs:
        if isinstance(c, DB.Line):
            k = thl_eid(e.Id) if e is not None else None
            hosts[k] = e
            run.append((xy(c.GetEndPoint(0)), xy(c.GetEndPoint(1))))
            keys.append(k)
        else:
            flush()
            out.append({"seg": (xy(c.GetEndPoint(0)), xy(c.GetEndPoint(1))), "arc": c, "host": e})
    flush()
    return out


def arc_offset(c, mm):
    """弧线往左手边（房间内）偏移。"""
    d = c.ComputeDerivatives(0.5, True)
    t = d.BasisX.Normalize()
    want = d.Origin + DB.XYZ(-t.Y, t.X, 0) * (mm / AR_FT)
    cands = []
    for s in (1.0, -1.0):
        try:
            cands.append(c.CreateOffset(s * mm / AR_FT, DB.XYZ.BasisZ))
        except Exception:
            pass          # 半径不够往里偏
    return min(cands, key=lambda q: q.Evaluate(0.5, True).DistanceTo(want)) if cands else None


def curves_at(edges, mm, z):
    """整圈往房间里偏移 mm：[(边, 曲线, 平面端点)]，跳过不贴面层的边。"""
    fixed = set(i for i, e in enumerate(edges) if e["arc"] is not None)
    segs = ag_offset_loop([e["seg"] for e in edges], [mm] * len(edges), fixed)
    out = []
    for i, e in enumerate(edges):
        if skip_edge(e["host"]):
            continue
        if i in fixed:
            c = arc_offset(e["arc"], mm)
            if c is not None:
                out.append((e, c, None))
        elif segs[i] is not None:
            out.append((e, None, segs[i]))
    return out


def line_of(seg, z):
    a, b = seg
    if _ag_m.hypot(b[0] - a[0], b[1] - a[1]) < 5.0:
        return None
    return DB.Line.CreateBound(DB.XYZ(a[0] / AR_FT, a[1] / AR_FT, z), DB.XYZ(b[0] / AR_FT, b[1] / AR_FT, z))


def doors_on(host, z_mm):
    """墙上底边低于 z_mm 的门洞：[(中心, 宽)]。"""
    if not isinstance(host, DB.Wall) or not ar_is_straight(host):
        return []
    _, u = ar_wall_axes(host)
    out = []
    for i in host.FindInserts(True, False, False, False):
        e = doc.GetElement(i)
        bb = e.get_BoundingBox(None) if e is not None else None
        if bb is None or bb.Min.Z * AR_FT > z_mm:
            continue
        if isinstance(e, DB.FamilyInstance) and isinstance(e.Location, DB.LocationPoint):
            out.append((xy(e.Location.Point), ar_insert_width(e, u)))
        else:
            c = (bb.Min + bb.Max) * 0.5
            d = bb.Max - bb.Min
            out.append((xy(c), (abs(d.X * u.X) + abs(d.Y * u.Y)) * AR_FT))
    return out


def room_height(r):
    h = r.UnboundedHeight * AR_FT
    return h if h > 100 else 3000.0


def build_room(r, types, cfg, rec, joins):
    """给一间房建面层。rec 收集 (房间, 部位, 类型, 构件)。"""
    level = r.Level
    base = r.BaseOffset * AR_FT
    z = level.ProjectElevation
    loops, _ = room_loops(r)
    if not loops:
        raise Exception("房间没有封闭边界")
    has = dict((p, p in types) for p in PARTS)
    hs = heights(room_height(r), cfg["地面顶偏移"], cfg["墙面高"], cfg["墙裙高"], cfg["踢脚高"], cfg["天花高"], has)
    label = "%s %s" % (r.Number or "", room_name(r))
    mark = MARK + "%d:" % thl_eid(r.Id)

    def add(part, e):
        ar_mark(e, mark + part)
        rec.append((label, part, ar_name(types[part]), e))

    curves = [[c for c, _ in l] for l in loops]
    if has["楼地面"]:
        f = ar_floor(doc, curves, types["楼地面"], level)
        ar_set(f, DB.BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, (base + cfg["地面顶偏移"]) / AR_FT)
        add("楼地面", f)
    if has["天花板"]:
        ls = _ar_List[DB.CurveLoop]()
        for l in curves:
            cl = DB.CurveLoop()
            for c in l:
                cl.Append(c)
            ls.Add(cl)
        c = DB.Ceiling.Create(doc, ls, types["天花板"].Id, level.Id)
        ar_set(c, DB.BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM, (base + cfg["天花高"]) / AR_FT)
        add("天花板", c)
    wall_t = dict((p, ar_type_mm(types[p])) for p in ("墙面", "墙裙", "踢脚线") if has[p])
    for cs in loops:
        edges = edges_of(cs)
        for part in ("墙裙", "墙面", "踢脚线"):
            if part not in hs:
                continue
            b, h = hs[part]
            behind = wall_t.get("墙裙", wall_t.get("墙面", 0.0)) if part == "踢脚线" else 0.0
            for e, arc, seg in curves_at(edges, behind + wall_t[part] / 2.0, z):
                if arc is not None:
                    cvs = [arc]
                elif part == "踢脚线":
                    cvs = [line_of(s, z) for s in door_cuts(seg, doors_on(e["host"], z * AR_FT + base + b + h))]
                else:
                    cvs = [line_of(seg, z)]
                for c in cvs:
                    if c is None:
                        continue
                    w = DB.Wall.Create(doc, c, types[part].Id, level.Id, h / AR_FT, (base + b) / AR_FT, False, False)
                    ar_set(w, DB.BuiltInParameter.WALL_ATTR_ROOM_BOUNDING, 0)
                    add(part, w)
                    if part != "踢脚线" and isinstance(e["host"], DB.Wall):
                        joins.append((w, e["host"]))
    if cfg["写房间参数"]:
        for part, bip in (("楼地面", DB.BuiltInParameter.ROOM_FINISH_FLOOR), ("墙面", DB.BuiltInParameter.ROOM_FINISH_WALL),
                          ("踢脚线", DB.BuiltInParameter.ROOM_FINISH_BASE), ("天花板", DB.BuiltInParameter.ROOM_FINISH_CEILING)):
            if has[part]:
                ar_set(r, bip, ar_name(types[part]))


def measure(e):
    """(面积 m2, 长度 m)"""
    p = e.get_Parameter(DB.BuiltInParameter.HOST_AREA_COMPUTED)
    a = p.AsDouble() * 0.09290304 if p is not None else 0.0
    q = e.get_Parameter(DB.BuiltInParameter.CURVE_ELEM_LENGTH)
    return a, (q.AsDouble() * AR_FT / 1000.0 if q is not None else 0.0)


class MainForm(WF.Form):
    def __init__(self, cfg, level):
        self.cfg, self.level, self.result = cfg, level, None
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(1000, 640)
        ui_lbl(self, "范围", 12, 10, 40)
        opts = (["本层：" + level.Name] if level is not None else []) + ["整个模型"]
        self.c_scope = ui_combo(self, opts, 56, 10, 240)
        self.lv = ui_checklist(self, [("房间名称", 150), ("间数", 50), ("面积 m²", 80)] + [(p, 135) for p in PARTS], 12, 44, 976, 330)
        ui_btn(self, "全选", 12, 380, 70, cb=lambda: self.check_all(True))
        ui_btn(self, "全不选", 88, 380, 70, cb=lambda: self.check_all(False))
        ui_lbl(self, "选好下面的做法，点「用到勾选的房间」。做法按房间名称记住。", 176, 382, 700)
        self.combos = {}
        for i, p in enumerate(PARTS):
            x = 12 + i * 196
            ui_lbl(self, p, x, 414, 180)
            items = [NONE]
            if p != "天花板" or HAS_CEILING:
                items += [NEW + n for n in PRESETS[p]] + [ar_name(t) for t in ar_layer_types(doc, CLS[p])]
            self.combos[p] = ui_combo(self, items, x, 438, 186)
            self.combos[p].DropDownWidth = 320
            self.combos[p].SelectedIndex = 0
        ui_btn(self, "用到勾选的房间", 12, 474, 140, 30, cb=self.assign)
        if not HAS_CEILING:
            ui_lbl(self, "Revit 2021 及更早没有建天花板的接口，天花板这一项用不了。", 170, 476, 600)
        self.nums = {}
        for i, (k, t) in enumerate(NUMS):
            x = 12 + (i % 3) * 330
            y = 516 + (i // 3) * 34
            ui_lbl(self, t + " mm", x, y, 235)
            self.nums[k] = ui_text(self, "%g" % cfg[k], x + 238, y, 70)
        self.k_param = WF.CheckBox()
        self.k_param.Text = "同时写房间的面层参数"
        self.k_param.Checked = bool(cfg["写房间参数"])
        self.k_param.Location = SD.Point(672, 550)
        self.k_param.Size = SD.Size(220, 24)
        self.Controls.Add(self.k_param)
        self.k_xlsx = WF.CheckBox()
        self.k_xlsx.Text = "生成完顺便导出工程量 Excel"
        self.k_xlsx.Checked = bool(cfg.get("导出Excel", False))
        self.k_xlsx.Location, self.k_xlsx.Size = SD.Point(110, 598), SD.Size(240, 24)
        self.Controls.Add(self.k_xlsx)
        ui_btn(self, "预览并生成…", 740, 594, 130, 32, cb=self.run)
        lk_help(self, TITLE, _clips(), 12, 596, 78, 28)
        ui_btn(self, "关闭", 884, 594, 100, 32, cb=self.Close)
        self.c_scope.SelectedIndexChanged += lambda s, e: self.fill()
        self.c_scope.SelectedIndex = 0

    def fill(self):
        lv = self.level if self.level is not None and self.c_scope.SelectedIndex == 0 else None
        self.lv.Items.Clear()
        groups = {}
        for r in rooms_in(lv):
            groups.setdefault(room_name(r), []).append(r)
        for n in sorted(groups, key=natural_key):
            sch = self.cfg["做法"].get(n, {})
            rs = groups[n]
            ui_item(self.lv, [n, len(rs), "%.1f" % (sum(r.Area for r in rs) * 0.09290304)] + [sch.get(p, "") for p in PARTS],
                    (n, rs), bool(sch))

    def check_all(self, on):
        for it in self.lv.Items:
            it.Checked = on

    def assign(self):
        sch = {}
        for p in PARTS:
            t = "%s" % self.combos[p].SelectedItem
            if t != NONE:
                sch[p] = t
        n = 0
        for it in self.lv.Items:
            if it.Checked:
                n += 1
                self.cfg["做法"][it.Tag[0]] = dict(sch)
                for i, p in enumerate(PARTS):
                    it.SubItems[3 + i].Text = sch.get(p, "")
        if not n:
            forms.alert("先在列表里勾选房间名称。", title=TITLE)

    def run(self):
        try:
            for k, _ in NUMS:
                self.cfg[k] = float(self.nums[k].Text)
        except ValueError:
            forms.alert("高度要填数字。", title=TITLE)
            return
        self.cfg["写房间参数"] = self.k_param.Checked
        self.cfg["导出Excel"] = bool(self.k_xlsx.Checked)
        jobs = [(r, self.cfg["做法"][it.Tag[0]]) for it in self.lv.Items if it.Checked and self.cfg["做法"].get(it.Tag[0])
                for r in it.Tag[1]]
        if not jobs:
            forms.alert("勾选的房间还没有指定做法：先选下面的做法，再点「用到勾选的房间」。", title=TITLE)
            return
        rows = []
        for r, sch in jobs:
            _, area = room_loops(r)
            hs = heights(room_height(r), self.cfg["地面顶偏移"], self.cfg["墙面高"], self.cfg["墙裙高"], self.cfg["踢脚高"],
                         self.cfg["天花高"], sch)
            per = r.Perimeter * AR_FT / 1000.0
            w = sum(per * hs[p][1] / 1000.0 for p in ("墙面", "墙裙") if p in hs)
            rows.append(["%s %s" % (r.Number or "", room_name(r)), "%.2f" % (area / 1e6), "%.1f" % per, "%.1f" % w,
                         "；".join("%s=%s" % (p, sch[p]) for p in PARTS if sch.get(p))])
        if ui_preview(TITLE + " · 预览", "将给 %d 间房生成面层。墙面面积没扣门窗洞，生成后按实际构件统计。\n这些房间里上次由本插件生成的面层会先删掉，其他构件不动。" % len(jobs),
                      [("房间", 170), ("地面 m²", 80), ("周长 m", 80), ("墙面毛面积 m²", 110), ("做法", 380)], rows):
            self.result = jobs
            self.Close()


def resolve(part, text, cache):
    """界面上选的文字 → 类型；「新建：」的在这里建。"""
    k = (part, text)
    if k not in cache:
        ps = preset(text)
        if ps:
            cache[k] = ar_ensure_type(doc, CLS[part], ps[0], ps[1])
        else:
            hit = [t for t in ar_layer_types(doc, CLS[part]) if ar_name(t) == text]
            if not hit:
                raise Exception("项目里没有类型「%s」，请重新指定做法" % text)
            cache[k] = hit[0]
    return cache[k]


def _clip_room(s, t):
    for i, name in enumerate((u'办公室', u'走廊', u'卫生间')):
        s.Row(i, name, t > 0.25 + i * 0.08, False, 16, 130, 16)
    s.Button(u'用到勾选的房间', 16, 90, 110, 0.55 < t < 0.68)
    k = s.Ease(t, 0.68, 0.84)
    s.Frame(s.Ink, 170, 16, 90, 90)
    if k > 0:
        s.Box(s.Blue, 172, 94, 86 * k, 10)
        s.Box(s.Gray, 172, 18, 8, 76 * k)
        s.Box(s.Gray, 250, 18, 8, 76 * k)
    s.Mouse(t, 0, 150, 118, 0.25, 30, 26, 0.45, 30, 66, 0.55, 70, 102)
    s.Click(t, 0.58, 70, 102)
    s.Done(t)


def _clips():
    return [lk_clip(u'勾房间，选做法', u'勾房间、选地面墙面的做法、点「用到勾选的房间」，再预览生成。', _clip_room)]


def main():
    lv = doc.ActiveView.GenLevel
    cfg = ar_load(CFG, DEFAULTS)
    if not rooms_in(None):
        forms.alert("模型里没有已放置的房间。先放房间再运行。", title=TITLE)
        return
    f = MainForm(cfg, lv)
    ff_fit(f)
    f.ShowDialog()
    if not f.result:
        return
    ar_save(CFG, cfg)
    rec, joins, errs, cache, nj = [], [], [], {}, 0
    ids = set("%s%d:" % (MARK, thl_eid(r.Id)) for r, _ in f.result)
    bics = [DB.BuiltInCategory.OST_Walls, DB.BuiltInCategory.OST_Floors, DB.BuiltInCategory.OST_Ceilings]
    try:
        with ArTx(doc, TITLE):
            old = [e for e in ar_marked(doc, bics, MARK)
                   if any(e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString().startswith(i) for i in ids)]
            ar_delete(doc, old)
            doc.Regenerate()
            for r, sch in f.result:
                st = DB.SubTransaction(doc)
                st.Start()
                n_rec, n_join = len(rec), len(joins)
                try:
                    build_room(r, dict((p, resolve(p, t, cache)) for p, t in sch.items() if p != "天花板" or HAS_CEILING), cfg, rec, joins)
                    st.Commit()
                except Exception as ex:
                    st.RollBack()
                    del rec[n_rec:]
                    del joins[n_join:]
                    cache.clear()
                    errs.append("%s %s：%s" % (r.Number or "", room_name(r), ex))
            doc.Regenerate()
            for w, h in joins:
                try:
                    if not DB.JoinGeometryUtils.AreElementsJoined(doc, w, h):
                        DB.JoinGeometryUtils.JoinGeometry(doc, w, h)
                except Exception:
                    nj += 1
    except Exception:
        forms.alert("生成失败，已全部回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    tot = {}
    rows = [["房间", "部位", "类型", "面积 m²", "长度 m", "构件 ID"]]
    for label, part, tn, e in rec:
        a, l = measure(e)
        rows.append([label, part, tn, round(a, 3), round(l, 3), thl_eid(e.Id)])
        t = tot.setdefault((part, tn), [0.0, 0.0])
        t[0] += a
        t[1] += l
    msg = "已给 %d 间房生成 %d 个面层构件。\n" % (len(f.result) - len(errs), len(rec))
    msg += "\n".join("%s %s：%s" % (p, tn, "%.1f m" % v[1] if p == "踢脚线" else "%.1f m²" % v[0]) for (p, tn), v in sorted(tot.items()))
    if nj:
        msg += "\n\n%d 段面层没能和原墙连接，那里的门窗洞要手动处理。" % nj
    if errs:
        msg += "\n\n没生成的房间：\n" + "\n".join(errs[:10])
    forms.alert(msg, title=TITLE)
    if rec and cfg.get("导出Excel"):
        path = forms.save_file(file_ext='xlsx', default_name="房间装修面层工程量.xlsx", title=TITLE)
        if path:
            sm = [["部位", "类型", "面积 m²", "长度 m"]] + [[p, tn, round(v[0], 2), round(v[1], 2)] for (p, tn), v in sorted(tot.items())]
            xlsx_write(path, [("汇总", sm, {"widths": [12, 30, 12, 12]}), ("明细", rows, {"widths": [22, 12, 30, 12, 12, 14]})])


if __name__ == "__main__":
    main()
