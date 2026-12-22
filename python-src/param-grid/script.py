# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "参数表格\n直接编辑"
__author__ = "tianheluo"
__doc__ = ("在 Revit 里像 Excel 一样改参数：一行一个构件，一列一个参数，可多格粘贴、整列填充。\n"
           "选中的构件或某个类别都行；类型参数会标出来，改一个同类型的全部跟着变。\n"
           "改过的格子变色，确认清单后一次写入，可撤销；也能导出 Excel。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_tsv(text):
    """Excel 复制出来的文字 → 二维列表；处理带换行、带引号的格子。"""
    rows, row, cell, i, q = [], [], "", 0, False
    t = text.replace("\r\n", "\n").replace("\r", "\n")
    while i < len(t):
        ch = t[i]
        if q:
            if ch == '"':
                if t[i + 1:i + 2] == '"':
                    cell += '"'
                    i += 1
                else:
                    q = False
            else:
                cell += ch
        elif ch == '"' and cell == "":
            q = True
        elif ch == "\t":
            row.append(cell)
            cell = ""
        elif ch == "\n":
            row.append(cell)
            rows.append(row)
            row, cell = [], ""
        else:
            cell += ch
        i += 1
    if cell or row:
        row.append(cell)
        rows.append(row)
    return rows


def paste_cells(data, r0, c0, nr, nc, sel):
    """粘贴展开：只复制了一格就填满选区；否则从左上角按原形状铺开。返回 [(行, 列, 文字)]，超出表格的丢掉。"""
    if len(data) == 1 and len(data[0]) == 1:
        return [(r, c, data[0][0]) for r, c in sel]
    out = []
    for i, row in enumerate(data):
        for j, v in enumerate(row):
            if r0 + i < nr and c0 + j < nc:
                out.append((r0 + i, c0 + j, v))
    return out


# ============================================================
# Revit
# ============================================================
import os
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
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py
# @include _shared/xlsx_lite.py

TITLE = "参数表格直接编辑"
LIMIT = 3000


def pick_elems(doc, uidoc):
    sel = [e for e in rk_sel(uidoc) if e.Category is not None]
    if sel and rk_yes("用当前选中的 %d 个构件吗？选「否」按类别挑。" % len(sel), TITLE):
        return sel
    by = {}
    view = forms.CommandSwitchWindow.show(["当前视图", "整个项目"], message="范围")
    if not view:
        return None
    col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if view == "当前视图" else DB.FilteredElementCollector(doc)
    for e in col.WhereElementIsNotElementType():
        c = e.Category
        if c is not None and c.CategoryType in (DB.CategoryType.Model, DB.CategoryType.Annotation) and thl_eid(c.Id) not in _RK_NOISE and e.Parameters.Size:
            by.setdefault(c.Name, []).append(e)
    k = rk_pick(sorted(by), lambda n: "%s（%d）" % (n, len(by[n])), "选类别")
    return by[k] if k else None


class Grid(object):
    def __init__(self, doc, elems, cols):
        """cols: [(参数名, 是不是类型参数)]"""
        self.doc, self.elems, self.cols = doc, elems, cols
        self.changed = {}
        self.busy = True
        f = self.f = WF.Form()
        f.Text = "%s（%d 个构件）" % (TITLE, len(elems))
        f.Font = SD.Font("Microsoft YaHei UI", 9.0)
        f.StartPosition = WF.FormStartPosition.CenterScreen
        f.ClientSize = SD.Size(1080, 640)
        A = WF.AnchorStyles
        lb = ui_lbl(f, "从 Excel 复制后点左上角的格子按 Ctrl+V 粘贴；选中多格按 Delete 清空；Ctrl+D 用最上面一格填满选中的同列格子。灰色格子只读，表头带「类型」的改了会影响同类型全部构件。", 12, 6, 1056, 38)
        lb.Anchor = A.Top | A.Left | A.Right
        g = self.g = WF.DataGridView()
        g.Location = SD.Point(12, 48)
        g.Size = SD.Size(1056, 540)
        g.Anchor = A.Top | A.Bottom | A.Left | A.Right
        g.AllowUserToAddRows = g.AllowUserToDeleteRows = False
        g.RowHeadersWidth = 30
        g.BackgroundColor = SD.Color.White
        g.ClipboardCopyMode = WF.DataGridViewClipboardCopyMode.EnableWithoutHeaderText
        for h, w in (("ID", 80), ("族和类型", 200)):
            g.Columns[g.Columns.Add(h, h)].Width = w
        for n, typ in cols:
            g.Columns[g.Columns.Add(n, n + ("（类型）" if typ else ""))].Width = 130
        for c in range(g.Columns.Count):
            g.Columns[c].SortMode = WF.DataGridViewColumnSortMode.NotSortable
        gray = SD.Color.FromArgb(238, 238, 238)
        self.tkey = []
        for i, e in enumerate(elems):
            r = g.Rows.Add()
            g.Rows[r].Cells[0].Value = "%s" % thl_eid(e.Id)
            g.Rows[r].Cells[1].Value = rk_type_name(e)
            t = rk_type(e)
            self.tkey.append(thl_eid(e.GetTypeId()))
            for j, (n, typ) in enumerate(cols):
                h = t if typ else e
                p = h.LookupParameter(n) if h is not None else None
                cell = g.Rows[r].Cells[j + 2]
                cell.Value = rk_pstr(p)
                if p is None or p.IsReadOnly or p.StorageType == DB.StorageType.ElementId:
                    cell.ReadOnly = True
                    cell.Style.BackColor = gray
            for j in (0, 1):
                g.Rows[r].Cells[j].ReadOnly = True
                g.Rows[r].Cells[j].Style.BackColor = gray
        g.Columns[1].Frozen = True
        f.Controls.Add(g)
        g.CellValueChanged += self.on_change
        g.KeyDown += self.on_key
        b = ui_btn(f, "写入修改", 838, 600, 110, 30, self.apply)
        x = ui_btn(f, "导出 Excel", 718, 600, 110, 30, self.export)
        q = ui_btn(f, "关闭", 958, 600, 110, 30)
        q.DialogResult = WF.DialogResult.Cancel
        for w in (b, x, q):
            w.Anchor = A.Bottom | A.Right
        self.info = ui_lbl(f, "", 12, 604, 500)
        self.info.Anchor = A.Bottom | A.Left
        self.go = False
        self.busy = False
        ff_fit(f)

    def on_change(self, s, a):
        if self.busy or a.RowIndex < 0 or a.ColumnIndex < 2:
            return
        self.put(a.RowIndex, a.ColumnIndex, self.g.Rows[a.RowIndex].Cells[a.ColumnIndex].Value or "")
        self.info.Text = "改了 %d 格" % len(self.changed)

    def put(self, r, c, v):
        """记下一格的修改；类型参数把同类型的行一起改掉，免得同一个类型填出两个值。"""
        rows = [r]
        if self.cols[c - 2][1]:
            rows = [i for i, k in enumerate(self.tkey) if k == self.tkey[r]]
        old = self.busy
        self.busy = True
        for i in rows:
            cell = self.g.Rows[i].Cells[c]
            if cell.ReadOnly:
                continue
            cell.Value = "%s" % v
            cell.Style.BackColor = SD.Color.FromArgb(255, 242, 180)
            self.changed[i, c] = "%s" % v
        self.busy = old

    def on_key(self, s, a):
        sel = sorted((c.RowIndex, c.ColumnIndex) for c in self.g.SelectedCells)
        if not sel:
            return
        todo = None
        if a.Control and a.KeyCode == WF.Keys.V:
            t = WF.Clipboard.GetText()
            if t:
                todo = paste_cells(parse_tsv(t), sel[0][0], min(c for _, c in sel), self.g.Rows.Count, self.g.Columns.Count, sel)
        elif a.Control and a.KeyCode == WF.Keys.D:
            top = {}
            for r, c in sel:
                top.setdefault(c, self.g.Rows[r].Cells[c].Value or "")
            todo = [(r, c, top[c]) for r, c in sel]
        elif a.KeyCode == WF.Keys.Delete:
            todo = [(r, c, "") for r, c in sel]
        if todo is None:
            return
        for r, c, v in todo:
            if c >= 2 and not self.g.Rows[r].Cells[c].ReadOnly:
                self.put(r, c, v)
        self.info.Text = "改了 %d 格" % len(self.changed)
        a.Handled = True

    def export(self):
        path = forms.save_file(file_ext="xlsx", default_name="参数表格.xlsx", title="保存到")
        if not path:
            return
        g = self.g
        rows = [["%s" % g.Columns[c].HeaderText for c in range(g.Columns.Count)]]
        rows += [["%s" % (g.Rows[r].Cells[c].Value or "") for c in range(g.Columns.Count)] for r in range(g.Rows.Count)]
        xlsx_write(path, [("参数", rows, {"widths": [12, 34] + [18] * len(self.cols)})])
        forms.alert("已导出：\n%s" % path, title=TITLE)

    def apply(self):
        self.g.EndEdit()
        if not self.changed:
            forms.alert("还没有改任何格子。", title=TITLE)
            return
        self.go = True
        self.f.Close()


def main():
    doc, uidoc = revit.doc, revit.uidoc
    elems = pick_elems(doc, uidoc)
    if not elems:
        return
    if len(elems) > LIMIT:
        if not rk_yes("有 %d 个构件，一次最多显示 %d 个。只取前 %d 个继续吗？" % (len(elems), LIMIT, LIMIT), TITLE):
            return
        elems = elems[:LIMIT]
    inst = [(n, False) for n in rk_pnames(elems, kind="inst")]
    typ = [(n, True) for n in rk_pnames(elems, kind="type")]
    last = [tuple(x) for x in rk_load("param-grid", {}).get("cols", [])]
    keep = [c for c in last if c in inst or c in typ]
    lab = lambda c: ("[类型] " if c[1] else "") + c[0]
    if not (keep and rk_yes("列沿用上次的吗？\n%s\n选「否」重新挑。" % "、".join(lab(c) for c in keep), TITLE)):
        keep = rk_pick(inst + typ, lab, "勾选要显示成列的参数", multi=True)
        if not keep:
            return
        rk_save("param-grid", {"cols": keep})
    w = Grid(doc, elems, keep)
    w.f.ShowDialog()
    if not w.go:
        return
    jobs, rows, seen = [], [], set()
    for (r, c), v in sorted(w.changed.items()):
        n, is_t = keep[c - 2]
        host = rk_type(elems[r]) if is_t else elems[r]
        k = (thl_eid(host.Id), n, is_t)
        p = host.LookupParameter(n)
        if k in seen or rk_pstr(p) == v:
            continue
        seen.add(k)
        jobs.append((p, v, host))
        rows.append(["%s" % thl_eid(host.Id), rk_type_name(elems[r]) if not is_t else rk_name(host), lab(keep[c - 2]), rk_pstr(p), v])
    if not jobs:
        forms.alert("改完的值和原来一样，不用写。", title=TITLE)
        return
    if not ui_preview(TITLE, "将写入 %d 个参数值。" % len(jobs), [("ID", 80), ("构件 / 类型", 240), ("参数", 150), ("原值", 160), ("新值", 160)], rows, ok_text="写入"):
        return
    done, bad = rk_each(doc, TITLE, jobs, lambda j: rk_pset(j[0], j[1]), lambda j: "%s %s" % (thl_eid(j[2].Id), j[0].Definition.Name))
    rk_report(TITLE, "已写入 %d 个值。" % len(done), bad, "Ctrl+Z 可撤销。")


if __name__ == "__main__":
    main()
