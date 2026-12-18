# ---- ui_kit（天河落共用片段，打包时内联进脚本）-------------------------------------
# WinForms 小零件：标签、按钮、下拉、文本框、勾选列表、预览确认窗。用 # @include _shared/ui_kit.py 引入，
# 需要脚本里已 import System.Windows.Forms as WF、System.Drawing as SD，并已 include form_fit.py（预览窗用 ff_fit）。
import re as _uk_re


def natural_key(s):
    """自然排序：F2 排在 F10 前面。"""
    return [int(t) if t.isdigit() else t.lower() for t in _uk_re.split('(\\d+)', s or '')]


def ui_lbl(parent, text, x, y, w=120, h=22):
    l = WF.Label()
    l.Text = text
    l.Location = SD.Point(x, y + 3)
    l.Size = SD.Size(w, h)
    parent.Controls.Add(l)
    return l


def ui_btn(parent, text, x, y, w=110, h=28, cb=None):
    b = WF.Button()
    b.Text = text
    b.Location = SD.Point(x, y)
    b.Size = SD.Size(w, h)
    if cb is not None:
        b.Click += lambda s, e: cb()
    parent.Controls.Add(b)
    return b


def ui_combo(parent, items, x, y, w):
    c = WF.ComboBox()
    c.DropDownStyle = WF.ComboBoxStyle.DropDownList
    c.Location = SD.Point(x, y)
    c.Size = SD.Size(w, 24)
    for it in items:
        c.Items.Add(it)
    parent.Controls.Add(c)
    return c


def ui_text(parent, val, x, y, w):
    t = WF.TextBox()
    t.Text = '%s' % val
    t.Location = SD.Point(x, y)
    t.Size = SD.Size(w, 24)
    parent.Controls.Add(t)
    return t


def ui_checklist(parent, columns, x, y, w, h):
    """带勾选框的明细列表；columns = [(标题, 宽)]。往 .Items 里加 ListViewItem，.Tag 放业务对象。"""
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.CheckBoxes = True
    lv.FullRowSelect = True
    lv.GridLines = True
    lv.Location = SD.Point(x, y)
    lv.Size = SD.Size(w, h)
    for t, cw in columns:
        lv.Columns.Add(t, cw)
    parent.Controls.Add(lv)
    return lv


def ui_item(lv, cells, tag, checked=False):
    it = WF.ListViewItem('%s' % cells[0])
    for c in cells[1:]:
        it.SubItems.Add('%s' % c)
    it.Tag = tag
    it.Checked = checked
    lv.Items.Add(it)
    return it


def ui_preview(title, intro, headers, rows, ok_text='生成'):
    """预览确认窗：返回 True=用户点了确认。"""
    f = WF.Form()
    f.Text = title
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.ClientSize = SD.Size(860, 540)
    lb = WF.Label()
    lb.Text = intro
    lb.Location = SD.Point(12, 8)
    lb.Size = SD.Size(836, 70)
    lb.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    f.Controls.Add(lb)
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.FullRowSelect = True
    lv.GridLines = True
    lv.Location = SD.Point(12, 82)
    lv.Size = SD.Size(836, 404)
    lv.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Bottom | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    for h, w in headers:
        lv.Columns.Add(h, w)
    for r in rows[:3000]:
        it = WF.ListViewItem('%s' % r[0])
        for c in r[1:]:
            it.SubItems.Add('%s' % c)
        lv.Items.Add(it)
    f.Controls.Add(lv)
    ok = WF.Button()
    ok.Text = ok_text
    ok.Size = SD.Size(110, 30)
    ok.Location = SD.Point(620, 496)
    ok.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
    ok.DialogResult = WF.DialogResult.OK
    ca = WF.Button()
    ca.Text = '取消'
    ca.Size = SD.Size(110, 30)
    ca.Location = SD.Point(738, 496)
    ca.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
    ca.DialogResult = WF.DialogResult.Cancel
    f.Controls.Add(ok)
    f.Controls.Add(ca)
    f.AcceptButton = ok
    f.CancelButton = ca
    ff_fit(f)
    return f.ShowDialog() == WF.DialogResult.OK
