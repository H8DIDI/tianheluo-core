# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "Power BI\n数据源"
__author__ = "tianheluo"
__doc__ = ("把模型数据导出成一个文件夹的 CSV 表（构件、类别汇总、楼层、图纸、房间、警告），Power BI 和 Excel 的 Power Query 直接读。\n"
           "每次导出还往「历史」表里追加一行快照（构件数、警告数、图纸数……），在 Power BI 里就能画出模型随时间的变化曲线。\n"
           "同时生成一个 .pbids（双击用 Power BI Desktop 连上这个文件夹）和一份 Power Query 公式。只读，不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import json

# 各表里哪些列是数字（Power Query 公式里转成数字类型）
NUMERIC = {
    "构件": ["体积m3", "面积m2", "长度m"],
    "类别汇总": ["数量", "体积m3", "面积m2", "长度m"],
    "楼层": ["标高m", "构件数"],
    "图纸": ["视图数"],
    "房间": ["面积m2", "体积m3"],
    "警告": ["构件数"],
    "历史_概况": ["构件数", "类别数", "警告数", "图纸数", "房间数", "视图数", "族数", "文件MB"],
    "历史_类别": ["数量"],
}


def csv_cell(v):
    """一个单元格 → CSV 文本（逗号、引号、换行要加引号）。数字保持原样，浮点保留 4 位小数。"""
    if v is None:
        return ""
    if isinstance(v, bool):
        return "1" if v else "0"
    if isinstance(v, float):
        s = ("%.4f" % v).rstrip("0").rstrip(".")
        return s if s not in ("", "-0") else "0"
    s = "%s" % v
    if any(ch in s for ch in (",", "\"", "\n", "\r")):
        s = "\"" + s.replace("\"", "\"\"") + "\""
    return s


def csv_text(rows):
    return "\r\n".join(",".join(csv_cell(c) for c in r) for r in rows) + "\r\n"


def summarize(elems):
    """elems: [{"类别", "体积m3", "面积m2", "长度m"}] → 类别汇总行（按数量从多到少）。"""
    acc = {}
    for e in elems:
        a = acc.setdefault(e["类别"], [0, 0.0, 0.0, 0.0])
        a[0] += 1
        a[1] += e.get("体积m3") or 0.0
        a[2] += e.get("面积m2") or 0.0
        a[3] += e.get("长度m") or 0.0
    out = [[k, v[0], round(v[1], 3), round(v[2], 3), round(v[3], 3)] for k, v in acc.items()]
    out.sort(key=lambda r: (-r[1], r[0]))
    return out


def m_string(s):
    return "\"" + s.replace("\"", "\"\"") + "\""


def m_query(path, numeric_cols):
    """一张 CSV 的 Power Query（M）公式：UTF-8 读入、提升标题、数字列转成数字。"""
    lines = ["let",
             "    Source = Csv.Document(File.Contents(%s), [Delimiter=\",\", Encoding=65001, QuoteStyle=QuoteStyle.Csv])," % m_string(path),
             "    Promoted = Table.PromoteHeaders(Source, [PromoteAllScalars=true])"]
    last = "Promoted"
    if numeric_cols:
        pairs = ", ".join("{%s, type number}" % m_string(c) for c in numeric_cols)
        lines[-1] += ","
        lines.append("    Typed = Table.TransformColumnTypes(Promoted, {%s}, \"en-US\")" % pairs)
        last = "Typed"
    lines += ["in", "    " + last]
    return "\n".join(lines)


def pbids(folder):
    """Power BI 数据源文件：双击后 Power BI Desktop 直接打开「文件夹」连接。"""
    return json.dumps({"version": "0.1", "connections": [
        {"details": {"protocol": "folder", "address": {"path": folder}}, "options": {}, "mode": None}]},
        ensure_ascii=False, indent=2)


def history_rows(stamp, model, counts, cats):
    """一次快照 → (概况一行, 类别多行)。counts: dict；cats: [(类别, 数量)]。"""
    head = [stamp, model] + [counts.get(k, 0) for k in NUMERIC["历史_概况"]]
    return head, [[stamp, model, c, n] for c, n in cats]


def safe_name(s):
    for ch in "\\/:*?\"<>|":
        s = s.replace(ch, "_")
    return s.strip() or "模型"


# ============================================================
# Revit
# ============================================================
import io
import os
import datetime
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py

import System

TITLE = "Power BI 数据源"
FT = 0.3048
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "PowerBI数据源设置.json")
DEFAULTS = {"folder": "", "scope": "all", "sheets": True, "rooms": True, "warnings": True, "history": True,
            "xlsx": False, "params": []}
HEAD_ELEM = ["快照时间", "模型", "构件ID", "UniqueId", "类别", "族", "类型", "楼层", "工作集", "阶段", "标记", "注释",
             "体积m3", "面积m2", "长度m"]


def load_settings():
    d = dict(DEFAULTS)
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_settings(d):
    try:
        if not os.path.isdir(os.path.dirname(SETTINGS)):
            os.makedirs(os.path.dirname(SETTINGS))
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def ask(cur):
    fields = [
        {"key": "h1", "label": "导出范围", "kind": "header"},
        {"key": "scope", "label": "构件范围", "kind": "choice", "choices": [("all", "整个模型"), ("view", "当前视图里看得见的")]},
        {"key": "params", "label": "额外导出的参数", "kind": "list",
         "hint": "参数名，逗号分隔，如「系统名称, 材质, 施工段」。实例参数优先，没有就取类型参数。"},
        {"key": "h2", "label": "附带的表", "kind": "header"},
        {"key": "sheets", "label": "图纸表", "kind": "bool", "hint": "图号、图名、当前修订、修订日期、视图数。"},
        {"key": "rooms", "label": "房间表", "kind": "bool"},
        {"key": "warnings", "label": "警告表", "kind": "bool"},
        {"key": "history", "label": "追加历史快照", "kind": "bool", "hint": "每次导出往「历史_概况」「历史_类别」追加，用来画趋势。"},
        {"key": "xlsx", "label": "另存一份 Excel", "kind": "bool", "hint": "所有表放进一个 xlsx（各表一个工作表），方便直接发人。"},
    ]
    return su_fields_dialog(TITLE, "导出到：%s\nCSV 是 UTF-8 编码，Power BI / Excel「从文件夹」或「从文本/CSV」直接读。" % cur["folder"],
                            fields, cur, DEFAULTS, height=560)


def _pstr(p):
    if p is None or not p.HasValue:
        return ""
    try:
        st = p.StorageType
        if st == DB.StorageType.String:
            return p.AsString() or ""
        if st == DB.StorageType.ElementId:
            return p.AsValueString() or ""
        return p.AsValueString() or ("%s" % (p.AsDouble() if st == DB.StorageType.Double else p.AsInteger()))
    except Exception:
        return ""


def _bip(e, name):
    b = getattr(DB.BuiltInParameter, name, None)
    return e.get_Parameter(b) if b is not None else None


def _num(e, name, factor):
    p = _bip(e, name)
    if p is None or not p.HasValue or p.StorageType != DB.StorageType.Double:
        return None
    try:
        return round(p.AsDouble() * factor, 4)
    except Exception:
        return None


class Reader(object):
    def __init__(self, doc):
        self.doc = doc
        self.levels = {}
        self.phases = {}
        self.ws = doc.GetWorksetTable() if doc.IsWorkshared else None
        self.ws_cache = {}

    def level(self, e):
        try:
            lid = e.LevelId
        except Exception:
            return ""
        if lid is None or lid == DB.ElementId.InvalidElementId:
            p = _bip(e, "FAMILY_LEVEL_PARAM") or _bip(e, "SCHEDULE_LEVEL_PARAM") or _bip(e, "RBS_START_LEVEL_PARAM")
            return _pstr(p)
        k = thl_eid(lid)
        if k not in self.levels:
            lv = self.doc.GetElement(lid)
            self.levels[k] = lv.Name if lv is not None else ""
        return self.levels[k]

    def workset(self, e):
        if self.ws is None:
            return ""
        try:
            k = e.WorksetId.IntegerValue
        except Exception:
            return ""
        if k not in self.ws_cache:
            try:
                self.ws_cache[k] = self.ws.GetWorkset(e.WorksetId).Name
            except Exception:
                self.ws_cache[k] = ""
        return self.ws_cache[k]

    def phase(self, e):
        try:
            pid = e.CreatedPhaseId
        except Exception:
            return ""
        if pid is None or pid == DB.ElementId.InvalidElementId:
            return ""
        k = thl_eid(pid)
        if k not in self.phases:
            ph = self.doc.GetElement(pid)
            self.phases[k] = ph.Name if ph is not None else ""
        return self.phases[k]

    def extra(self, e, t, name):
        p = e.LookupParameter(name)
        if (p is None or not p.HasValue) and t is not None:
            p = t.LookupParameter(name)
        return _pstr(p)


def collect_elems(doc, cfg, stamp, model):
    if cfg.get("scope") == "view":
        col = DB.FilteredElementCollector(doc, doc.ActiveView.Id)
    else:
        col = DB.FilteredElementCollector(doc)
    rd = Reader(doc)
    rows = []
    dicts = []
    extra = [x for x in (cfg.get("params") or []) if x]
    elems = [e for e in col.WhereElementIsNotElementType()
             if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model and not isinstance(e, DB.View)]
    with forms.ProgressBar(title="正在读取构件…", cancellable=True) as pb:
        for i, e in enumerate(elems):
            if pb.cancelled:
                return None, None
            if i % 200 == 0:
                pb.update_progress(i, len(elems))
            try:
                t = doc.GetElement(e.GetTypeId())
                fam = getattr(t, "FamilyName", "") if t is not None else ""
                tn = revit.query.get_name(t) if t is not None else ""
                d = {"类别": e.Category.Name,
                     "体积m3": _num(e, "HOST_VOLUME_COMPUTED", FT ** 3),
                     "面积m2": _num(e, "HOST_AREA_COMPUTED", FT ** 2),
                     "长度m": _num(e, "CURVE_ELEM_LENGTH", FT)}
                row = [stamp, model, thl_eid(e.Id), e.UniqueId, d["类别"], fam or "", tn or "", rd.level(e), rd.workset(e),
                       rd.phase(e), _pstr(_bip(e, "ALL_MODEL_MARK")), _pstr(_bip(e, "ALL_MODEL_INSTANCE_COMMENTS")),
                       d["体积m3"], d["面积m2"], d["长度m"]]
                row += [rd.extra(e, t, n) for n in extra]
                rows.append(row)
                dicts.append(d)
            except Exception:
                pass
    return [HEAD_ELEM + extra] + rows, dicts


def collect_levels(doc, elem_rows):
    cnt = {}
    for r in elem_rows[1:]:
        cnt[r[7]] = cnt.get(r[7], 0) + 1
    rows = [["楼层", "标高m", "构件数"]]
    for lv in sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.Elevation):
        rows.append([lv.Name, round(lv.Elevation * FT, 3), cnt.get(lv.Name, 0)])
    return rows


def collect_sheets(doc):
    rows = [["图号", "图名", "当前修订", "修订日期", "视图数", "图纸ID"]]
    for sh in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet):
        if sh.IsPlaceholder:
            continue
        try:
            nv = len(list(sh.GetAllPlacedViews()))
        except Exception:
            nv = 0
        rows.append([sh.SheetNumber, sh.Name, _pstr(_bip(sh, "SHEET_CURRENT_REVISION")),
                     _pstr(_bip(sh, "SHEET_CURRENT_REVISION_DATE")), nv, thl_eid(sh.Id)])
    rows[1:] = sorted(rows[1:], key=lambda r: r[0])
    return rows


def collect_rooms(doc):
    rows = [["编号", "名称", "楼层", "面积m2", "体积m3", "房间ID"]]
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
        try:
            if r.Area <= 0:
                continue
            lv = r.Level.Name if r.Level is not None else ""
            rows.append([r.Number, _pstr(_bip(r, "ROOM_NAME")), lv, round(r.Area * FT ** 2, 3), round(r.Volume * FT ** 3, 3),
                         thl_eid(r.Id)])
        except Exception:
            pass
    return rows


def collect_warnings(doc):
    rows = [["序号", "警告", "构件数", "构件ID"]]
    for i, w in enumerate(doc.GetWarnings()):
        ids = [thl_eid(x) for x in w.GetFailingElements()]
        rows.append([i + 1, w.GetDescriptionText(), len(ids), " ".join(str(x) for x in ids)])
    return rows


def file_mb(doc):
    try:
        p = doc.PathName
        if p and os.path.isfile(p):
            return round(os.path.getsize(p) / 1048576.0, 1)
    except Exception:
        pass
    return 0


def write_csv(path, rows):
    with io.open(path, "w", encoding="utf-8-sig", newline="") as f:
        f.write(csv_text(rows))


def append_csv(path, head, rows):
    new = not os.path.isfile(path)
    with io.open(path, "a", encoding="utf-8-sig" if new else "utf-8", newline="") as f:
        f.write(csv_text(([head] if new else []) + rows))


def main():
    doc = revit.doc
    cfg = load_settings()
    folder = cfg.get("folder") or ""
    if folder and os.path.isdir(folder):
        pick = forms.CommandSwitchWindow.show(["导出到上次的文件夹", "换一个文件夹", "取消"],
                                              message="上次导出到：\n%s" % folder)
        if not pick or pick == "取消":
            return
        if pick == "换一个文件夹":
            folder = ""
    if not folder or not os.path.isdir(folder):
        folder = forms.pick_folder(title="选一个文件夹存放 Power BI 数据（建议放在项目共享盘，大家的 Power BI 都连它）")
        if not folder:
            return
    cfg["folder"] = folder
    got = ask(cfg)
    if not got:
        return
    cfg.update(got)
    cfg["folder"] = folder
    save_settings(cfg)

    now = datetime.datetime.now()
    stamp = now.strftime("%Y-%m-%d %H:%M")
    model = doc.Title
    elem_rows, dicts = collect_elems(doc, cfg, stamp, model)
    if elem_rows is None:
        return
    tables = [("构件", elem_rows),
              ("类别汇总", [["类别", "数量", "体积m3", "面积m2", "长度m"]] + summarize(dicts)),
              ("楼层", collect_levels(doc, elem_rows))]
    sheets = collect_sheets(doc) if cfg.get("sheets") else None
    rooms = collect_rooms(doc) if cfg.get("rooms") else None
    warns = collect_warnings(doc) if cfg.get("warnings") else None
    for name, rows in (("图纸", sheets), ("房间", rooms), ("警告", warns)):
        if rows is not None:
            tables.append((name, rows))

    sub = os.path.join(folder, safe_name(model))
    if not os.path.isdir(sub):
        os.makedirs(sub)
    written = []
    for name, rows in tables:
        p = os.path.join(sub, name + ".csv")
        write_csv(p, rows)
        written.append((name, p))

    if cfg.get("history"):
        cats = [(r[0], r[1]) for r in tables[1][1][1:]]
        counts = {"构件数": len(elem_rows) - 1, "类别数": len(cats),
                  "警告数": len(doc.GetWarnings()),
                  "图纸数": len([s for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet) if not s.IsPlaceholder]),
                  "房间数": (len(rooms) - 1) if rooms else 0,
                  "视图数": len([v for v in DB.FilteredElementCollector(doc).OfClass(DB.View) if not v.IsTemplate]),
                  "族数": DB.FilteredElementCollector(doc).OfClass(DB.Family).GetElementCount(),
                  "文件MB": file_mb(doc)}
        head, cat_rows = history_rows(stamp, model, counts, cats)
        hp = os.path.join(folder, "历史_概况.csv")
        append_csv(hp, ["快照时间", "模型"] + NUMERIC["历史_概况"], [head])
        cp = os.path.join(folder, "历史_类别.csv")
        append_csv(cp, ["快照时间", "模型", "类别", "数量"], cat_rows)
        written += [("历史_概况", hp), ("历史_类别", cp)]

    with io.open(os.path.join(folder, "用PowerBI打开.pbids"), "w", encoding="utf-8") as f:
        f.write(pbids(folder))
    qs = ["// 天河落 · Power BI 数据源：每段是一张表的查询。Power BI「获取数据 → 空查询 → 高级编辑器」或 Excel「数据 → 获取数据 → 空白查询」，粘贴一段即可。\n"]
    for name, p in written:
        qs.append("// ---- %s ----\n%s\n" % (name, m_query(p, NUMERIC.get(name, []))))
    with io.open(os.path.join(folder, "PowerQuery公式.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(qs))

    if cfg.get("xlsx"):
        xp = os.path.join(sub, "%s_数据_%s.xlsx" % (safe_name(model), now.strftime("%Y%m%d-%H%M")))
        xlsx_write(xp, [(n, r, {"header_rows": 1}) for n, r in tables])

    msg = "已导出 %d 个构件到：\n%s\n\n%s" % (len(elem_rows) - 1, sub, "、".join(n for n, _ in written))
    msg += ("\n\n在 Power BI 里：双击文件夹里的「用PowerBI打开.pbids」，或把「PowerQuery公式.txt」里的查询粘进高级编辑器。"
            "以后重新导出同一个文件夹，Power BI 点「刷新」就是最新数据。")
    if forms.alert(msg + "\n\n现在打开这个文件夹吗？", title=TITLE, yes=True, no=True, ok=False):
        try:
            System.Diagnostics.Process.Start("explorer.exe", "\"%s\"" % folder)
        except Exception:
            pass


if __name__ == "__main__":
    main()
