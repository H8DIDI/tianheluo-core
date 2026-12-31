# ---- settings_ui（天河落共用片段，打包时内联进脚本）-----------------------------
# 图形化「设置」窗口：每个参数一行（中文名、输入框/下拉框/勾选、单位和说明），保存、恢复默认、取消。
# 参数多时左边按分组切换、可按名字查找；填好的一整套参数可以存成「方案」，能导出给同事、导入别人的。
# 依赖 form_fit（插件里要先 include _shared/form_fit.py）。
# 用法：su_fields_dialog(标题, 说明, 字段列表, 当前值, 默认值) -> 新值字典 或 None（取消）。
# 字段 dict：key、label、kind（header 分组标题 / num 数字 / text 文本 / list 逗号分隔的列表 / choice 下拉（只能选）/
#           combo 下拉（可选可手填）/ bool 勾选 / palette 颜色列表「R,G,B; R,G,B」/ lines 多行文本，每行一项，rows 行高）、hint 说明、
#           choices [(值, 显示文字), ...]、min、max、int（数字取整）。
# 实时预览（可选）：preview=函数(值字典) -> S3Scene（要先 include scene3d.py、view3d.py），改参数后自动重画；
#           preview_fields 是只影响预览的示例参数（同样的字段写法），排在预览框下面，不会存进设置。
# scheme 是方案文件的名字，默认用窗口标题；传 False 不显示方案栏。
import re as _su_re
import json as _su_json
import os as _su_os
import clr as _su_clr
_su_clr.AddReference('System.Windows.Forms')
_su_clr.AddReference('System.Drawing')
import System as _SUS
import System.Windows.Forms as _SUW
import System.Drawing as _SUD
import System.Diagnostics as _SUDG


def su_open_file(path):
    """用记事本打开设置文件。"""
    try:
        _SUDG.Process.Start(u"notepad.exe", path)
    except Exception:
        pass


def _su_split(text):
    return [x.strip() for x in _su_re.split(u"[,，;；\\n\\r]+", text or u"") if x.strip()]


def _su_to_text(fld, val):
    kind = fld.get(u"kind", u"text")
    if kind == u"list":
        return u", ".join(u"%s" % x for x in (val or []))
    if kind == u"lines":
        return u"\r\n".join(u"%s" % x for x in (val or []))
    if kind == u"palette":
        return u"; ".join(u"%d,%d,%d" % tuple(c[:3]) for c in (val or []))
    if kind == u"num":
        try:
            v = float(val)
            return (u"%d" % v) if v == int(v) else (u"%g" % v)
        except Exception:
            return u"" if val is None else u"%s" % val
    return u"" if val is None else u"%s" % val


def _su_pub(fields):
    return [f for f in fields if f.get(u"kind") != u"header"]


def su_scheme_path(key):
    docs = _SUS.Environment.GetFolderPath(_SUS.Environment.SpecialFolder.MyDocuments)
    return _su_os.path.join(docs, u"KaifaTools", u"参数方案", _su_re.sub(u'[\\\\/:*?"<>|·\\s]+', u"_", key).strip(u"_") + u".json")


def su_scheme_load(path):
    """读方案文件 {方案名: {参数: 值}}；没有或读不出返回空字典。"""
    try:
        with open(path, "r", encoding="utf-8") as fp:
            d = _su_json.load(fp)
        return dict((k, v) for k, v in d.items() if isinstance(v, dict))
    except Exception:
        return {}


def su_scheme_save(path, data):
    folder = _su_os.path.dirname(path)
    if not _su_os.path.isdir(folder):
        _su_os.makedirs(folder)
    with open(path, "w", encoding="utf-8") as fp:
        fp.write(_su_json.dumps(data, ensure_ascii=False, indent=1))


def su_ask_text(title, label, text=u""):
    """问一行文字；取消返回 None。"""
    f = _SUW.Form()
    f.Text = title
    f.Font = _SUD.Font(u"Microsoft YaHei UI", 9.0)
    f.StartPosition = _SUW.FormStartPosition.CenterScreen
    f.FormBorderStyle = _SUW.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = _SUD.Size(380, 112)
    lb = _SUW.Label()
    lb.Text = label
    lb.Location = _SUD.Point(12, 12)
    lb.Size = _SUD.Size(356, 20)
    t = _SUW.TextBox()
    t.Text = text
    t.Location = _SUD.Point(12, 36)
    t.Size = _SUD.Size(356, 24)
    ok = _SUW.Button()
    ok.Text = u"确定"
    ok.Location = _SUD.Point(184, 72)
    ok.Size = _SUD.Size(88, 28)
    ok.DialogResult = _SUW.DialogResult.OK
    ca = _SUW.Button()
    ca.Text = u"取消"
    ca.Location = _SUD.Point(280, 72)
    ca.Size = _SUD.Size(88, 28)
    ca.DialogResult = _SUW.DialogResult.Cancel
    for c in (t, lb, ok, ca):
        f.Controls.Add(c)
    f.AcceptButton = ok
    f.CancelButton = ca
    ff_fit(f)
    r = f.ShowDialog()
    v = (t.Text or u"").strip()
    return v if r == _SUW.DialogResult.OK and v else None


def su_fields_dialog(title, intro, fields, values, defaults=None, extra_buttons=None, width=680, height=640,
                     preview=None, preview_fields=None, scheme=None):
    """弹出设置窗口。extra_buttons: [(按钮文字, 回调)]，回调不带参数（如「用记事本打开文件」）。返回新值 dict 或 None。"""
    A = _SUW.AnchorStyles
    f = _SUW.Form()
    f.Text = title
    f.Font = _SUD.Font(u"Microsoft YaHei UI", 9.0)
    f.StartPosition = _SUW.FormStartPosition.CenterScreen
    f.FormBorderStyle = _SUW.FormBorderStyle.Sizable      # 自己定好锚点，ff_fit 只管按屏幕缩放
    f.MinimizeBox = False
    f.ShowInTaskbar = False
    k = _ff_dpi(f) / 96.0
    gray = _SUD.Color.FromArgb(110, 110, 110)

    def text_h(text, w, font=None):
        """w 宽（100% 缩放下的像素）里显示这段文字要多高。"""
        fnt = font or f.Font
        flags = _SUW.TextFormatFlags.WordBreak | _SUW.TextFormatFlags.TextBoxControl
        return int(_SUW.TextRenderer.MeasureText(text, fnt, _SUD.Size(int((w - 4) * k), 100000), flags).Height / k) + 4

    def mk(cls, parent, x, y, w, h, text=None, anchor=None):
        c = cls()
        if text is not None:
            c.Text = text
        c.Location = _SUD.Point(x, y)
        c.Size = _SUD.Size(w, h)
        if anchor is not None:
            c.Anchor = anchor
        parent.Controls.Add(c)
        return c

    heads = [fld for fld in fields if fld.get(u"kind") == u"header"]
    pub = _su_pub(fields)
    values = dict(values)
    use_scheme = scheme is not False and len(pub) >= 3
    pages_on = len(heads) >= 3 and len(pub) >= 12      # 参数多：左边按分组切换
    nav_w = 150 if pages_on else 0
    left_w = max(width, 560 + nav_w) - 20              # 左半边（分组 + 参数）的宽度
    pv_w = 470 if preview is not None else 0
    W = left_w + 20 + (pv_w + 10 if pv_w else 0)
    H = max(height, 600) if preview is not None else height
    f.ClientSize = _SUD.Size(W, H)

    top = 8
    if intro:
        ih = text_h(intro, W - 28)
        mk(_SUW.Label, f, 14, top, W - 28, ih, intro, A.Top | A.Left | A.Right)
        top += ih + 6

    # ---- 参数控件 ----
    ctrls, rows, all_fields, state = {}, {}, {}, {u"busy": False}

    def add_fields(panel, flds, lab_w, w):
        """在 panel 里从上往下摆参数，返回用掉的高度。"""
        y = 8
        x2 = lab_w + 14
        cw = w - x2 - 28
        for fld in flds:
            kind = fld.get(u"kind", u"text")
            if kind == u"header":
                bold = _SUD.Font(f.Font, _SUD.FontStyle.Bold)
                mk(_SUW.Label, panel, 6, y + 4, w - 40, 22, fld[u"label"], A.Top | A.Left | A.Right).Font = bold
                y += 32
                continue
            lh = text_h(fld[u"label"], lab_w)
            l = mk(_SUW.Label, panel, 6, y + 3, lab_w, lh, fld[u"label"])
            key = fld[u"key"]
            lines_h = int(fld.get(u"rows", 6)) * 18 + 8
            wide = A.Top | A.Left | A.Right
            if kind in (u"choice", u"combo"):
                c = mk(_SUW.ComboBox, panel, x2, y, cw, 24, None, wide)
                c.DropDownStyle = _SUW.ComboBoxStyle.DropDownList if kind == u"choice" else _SUW.ComboBoxStyle.DropDown
                for _v, _t in fld.get(u"choices", []):
                    c.Items.Add(_t)
            elif kind == u"bool":
                bt = fld.get(u"bool_text", u"启用")
                c = mk(_SUW.CheckBox, panel, x2, y + 2, cw, max(22, text_h(bt, cw - 20)), bt, wide)
            elif kind == u"lines":
                c = mk(_SUW.TextBox, panel, x2, y, cw, 24, None, wide)
                c.Multiline = True
                c.ScrollBars = _SUW.ScrollBars.Both
                c.WordWrap = False
                c.AcceptsReturn = True
                c.Font = _SUD.Font(u"Consolas", 9.0)
                c.Size = _SUD.Size(cw, lines_h)
            else:
                c = mk(_SUW.TextBox, panel, x2, y, cw, 24, None, wide)
            ctrls[key] = c
            all_fields[key] = fld
            rows[key] = (panel, l)
            y += max(lines_h if kind == u"lines" else 26, lh + 4)
            if fld.get(u"hint"):
                hh = text_h(fld[u"hint"], cw)
                mk(_SUW.Label, panel, x2, y, cw, hh, fld[u"hint"], wide).ForeColor = gray
                y += hh + 2
            y += 6
        return y

    # ---- 方案栏 ----
    box = {}
    x = 14
    if use_scheme:
        mk(_SUW.Label, f, 14, top + 4, 62, 20, u"参数方案")
        box[u"cb"] = mk(_SUW.ComboBox, f, 78, top, 170, 24)
        box[u"cb"].DropDownStyle = _SUW.ComboBoxStyle.DropDownList
        x = 254
        for key, text, w in ((u"save", u"存为方案", 76), (u"del", u"删除", 50), (u"imp", u"导入", 50), (u"exp", u"导出", 50)):
            box[key] = mk(_SUW.Button, f, x, top - 1, w, 26, text)
            x += w + 4
    if len(pub) >= 15:
        fx = 10 + left_w - 140
        fy = top if x + 60 <= fx else top + 30
        mk(_SUW.Label, f, fx - 38, fy + 4, 36, 20, u"查找")
        box[u"find"] = mk(_SUW.TextBox, f, fx, fy, 140, 24)
        top = fy
    if box:
        top += 32

    area_h = H - top - 54
    pages = []
    if pages_on:
        groups, cur = [], None
        for fld in fields:
            if fld.get(u"kind") == u"header":
                cur = (fld[u"label"], [fld] if u"（" in fld[u"label"] else [])      # 左边不显示括号，说明放到右边第一行
                groups.append(cur)
            else:
                if cur is None:
                    cur = (u"常用", [])
                    groups.append(cur)
                cur[1].append(fld)
        groups = [g for g in groups if g[1]]
        nav = mk(_SUW.ListBox, f, 10, top, nav_w - 6, area_h, None, A.Top | A.Bottom | A.Left)
        nav.IntegralHeight = False
        nav.DrawMode = _SUW.DrawMode.OwnerDrawFixed
        nav.ItemHeight = int(30 * k)
        for name, _ in groups:
            nav.Items.Add(name.split(u"（")[0])      # 左边窄，括号里的说明在右边看

        def draw_nav(s, e):
            if e.Index < 0:
                return
            e.DrawBackground()
            sel = (int(e.State) & int(_SUW.DrawItemState.Selected)) != 0
            col = _SUD.SystemColors.HighlightText if sel else _SUD.SystemColors.WindowText
            r = _SUD.Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height)
            _SUW.TextRenderer.DrawText(e.Graphics, s.Items[e.Index], s.Font, r, col,
                                       _SUW.TextFormatFlags.VerticalCenter | _SUW.TextFormatFlags.Left | _SUW.TextFormatFlags.EndEllipsis)
        nav.DrawItem += draw_nav
        for name, flds in groups:
            pages.append((flds, nav))
    else:
        nav = None
        pages.append((list(fields), None))
    panels = []
    pw = left_w - nav_w
    for flds, _n in pages:
        p = mk(_SUW.Panel, f, 10 + nav_w, top, pw, area_h, None, A.Top | A.Bottom | A.Left | (A.Right if preview is None else A.Left))
        p.AutoScroll = True
        p.BorderStyle = _SUW.BorderStyle.FixedSingle
        add_fields(p, flds, 200 if pages_on else 236, pw)
        p.Visible = not panels
        panels.append(p)

    def go_page(i):
        for j, p in enumerate(panels):
            p.Visible = j == i
        if nav is not None and nav.SelectedIndex != i:
            nav.SelectedIndex = i
    if nav is not None:
        nav.SelectedIndex = 0
        nav.SelectedIndexChanged += lambda s, e: go_page(max(0, nav.SelectedIndex))

    def put(fld, val):
        c = ctrls.get(fld[u"key"])
        if c is None:
            return
        kind = fld.get(u"kind", u"text")
        if kind == u"bool":
            c.Checked = bool(val)
        elif kind in (u"choice", u"combo"):
            chs = fld.get(u"choices", [])
            idx = [i for i, (v, t) in enumerate(chs) if v == val]
            if idx:
                c.SelectedIndex = idx[0]
            elif kind == u"combo":
                c.Text = u"" if val is None else u"%s" % val
            elif chs:
                c.SelectedIndex = 0
        else:
            c.Text = _su_to_text(fld, val)

    def get(fld):
        """读控件的值并校验；不合格抛 ValueError(说明)。"""
        c = ctrls[fld[u"key"]]
        kind = fld.get(u"kind", u"text")
        name = fld[u"label"]
        if kind == u"bool":
            return bool(c.Checked)
        if kind == u"choice":
            chs = fld.get(u"choices", [])
            return chs[c.SelectedIndex][0] if 0 <= c.SelectedIndex < len(chs) else None
        if kind == u"combo":
            txt = (c.Text or u"").strip()
            for v, t in fld.get(u"choices", []):
                if t == txt:
                    return v
            return txt
        txt = (c.Text or u"").strip()
        if kind == u"num":
            try:
                v = float(txt)
            except Exception:
                raise ValueError(u"「%s」要填数字。" % name)
            if fld.get(u"min") is not None and v < fld[u"min"]:
                raise ValueError(u"「%s」不能小于 %s。" % (name, fld[u"min"]))
            if fld.get(u"max") is not None and v > fld[u"max"]:
                raise ValueError(u"「%s」不能大于 %s。" % (name, fld[u"max"]))
            return int(round(v)) if fld.get(u"int") else v
        if kind == u"list":
            return _su_split(txt)
        if kind == u"lines":
            return [x.strip() for x in (c.Text or u"").splitlines() if x.strip()]
        if kind == u"palette":
            out = []
            for part in [x.strip() for x in _su_re.split(u"[;；\n\r]+", txt) if x.strip()]:
                nums = [x for x in _su_re.split(u"[ ,]+", part) if x]
                try:
                    rgb = [int(x) for x in nums[:3]]
                except Exception:
                    rgb = []
                if len(rgb) != 3 or any(n < 0 or n > 255 for n in rgb):
                    raise ValueError(u"「%s」里「%s」不是有效的颜色，格式是 R,G,B（0–255），多个颜色用分号隔开。" % (name, part))
                out.append(rgb)
            if not out:
                raise ValueError(u"「%s」至少要有一个颜色。" % name)
            return out
        if fld.get(u"required") and not txt:
            raise ValueError(u"「%s」不能为空。" % name)
        return txt

    for fld in pub:
        put(fld, values.get(fld[u"key"]))

    def put_all(vals):
        """整套填进窗口（方案、恢复默认）；里面没有的参数保持现状。"""
        state[u"busy"] = True
        try:
            for fld in pub:
                if fld[u"key"] in vals:
                    put(fld, vals[fld[u"key"]])
        finally:
            state[u"busy"] = False
        refresh()

    def show_field(key):
        """翻到这个参数所在的分组并让它可见。"""
        panel, l = rows[key]
        if panel in panels:
            go_page(panels.index(panel))
            panel.ScrollControlIntoView(ctrls[key])

    def read_all(flds):
        out = {}
        for fld in flds:
            try:
                out[fld[u"key"]] = get(fld)
            except ValueError:
                state[u"bad"] = fld[u"key"]
                raise
        return out

    # ---- 预览 ----
    timer = None
    if preview is not None:
        px = left_w + 20
        demo = list(preview_fields or [])
        for fld in demo:
            values.setdefault(fld[u"key"], fld.get(u"value"))
        dp = _SUW.Panel()
        dp.Size = _SUD.Size(pv_w, 100)      # 先定宽再放控件，不然右锚点会把输入框撑出去
        dh = min(add_fields(dp, demo, 130, pv_w), 190) if demo else 0
        dp.Location = _SUD.Point(px, H - 54 - dh)
        dp.Size = _SUD.Size(pv_w, dh)
        dp.AutoScroll = True
        dp.Anchor = A.Bottom | A.Left | A.Right
        note_h = 58
        view = globals()['V3View']()        # 没用预览的插件不必引入 view3d.py
        bx = px
        for text, name in ((u"轴测", u"iso"), (u"正面", u"front"), (u"侧面", u"side"), (u"俯视", u"top")):
            b = mk(_SUW.Button, f, bx, top - 1, 50, 25, text)
            b.Click += (lambda s, e, n=name: view.look(n))
            bx += 53
        lb = mk(_SUW.Label, f, bx + 4, top + 4, pv_w - (bx - px) - 4, 20, u"左键转 · 右键移 · 滚轮缩放", A.Top | A.Left | A.Right)
        lb.ForeColor = gray
        view.host.Location = _SUD.Point(px, top + 28)
        view.host.Size = _SUD.Size(pv_w, H - 54 - dh - note_h - top - 32)
        view.host.Anchor = A.Top | A.Bottom | A.Left | A.Right
        f.Controls.Add(view.host)
        note = mk(_SUW.Label, f, px, H - 54 - dh - note_h, pv_w, note_h, u"", A.Bottom | A.Left | A.Right)
        f.Controls.Add(dp)
        for fld in demo:
            put(fld, values.get(fld[u"key"]))
        timer = _SUW.Timer()
        timer.Interval = 250

        def redraw():
            try:
                vals = dict(values)
                vals.update(read_all(pub + demo))
                sc = preview(vals)
                view.show(sc)
                note.ForeColor = _SUD.SystemColors.ControlText
                note.Text = sc.note if sc is not None else u""
            except Exception as ex:          # 参数填到一半、或这组参数做不出来：说明原因，窗口照常能用
                note.ForeColor = _SUD.Color.FromArgb(190, 60, 40)
                note.Text = u"%s" % ex

        def on_tick(s, e):
            timer.Stop()
            redraw()
        timer.Tick += on_tick

    def refresh():
        if timer is not None and not state[u"busy"]:
            timer.Stop()
            timer.Start()
    if timer is not None:
        for c in ctrls.values():
            if isinstance(c, _SUW.CheckBox):
                c.CheckedChanged += lambda s, e: refresh()
            else:
                c.TextChanged += lambda s, e: refresh()
                if isinstance(c, _SUW.ComboBox):
                    c.SelectedIndexChanged += lambda s, e: refresh()
        f.Shown += lambda s, e: redraw()

    # ---- 查找 ----
    if u"find" in box:
        def on_find(s, e):
            q = (box[u"find"].Text or u"").strip().lower()
            first = None
            for fld in pub:
                l = rows[fld[u"key"]][1]
                hit = bool(q) and q in (fld[u"label"] + u" " + (fld.get(u"hint") or u"") + u" " + (fld.get(u"bool_text") or u"")).lower()
                l.BackColor = _SUD.Color.FromArgb(255, 236, 150) if hit else _SUD.Color.Empty
                if hit and first is None:
                    first = fld[u"key"]
            if first is not None:
                show_field(first)
        box[u"find"].TextChanged += on_find

    # ---- 方案 ----
    if use_scheme:
        path = su_scheme_path(scheme or title)
        cb = box[u"cb"]
        plans = {}

        def list_plans(sel=None):
            plans.clear()
            plans.update(su_scheme_load(path))
            state[u"list"] = True
            cb.Items.Clear()
            cb.Items.Add(u"（当前参数）")
            for n in sorted(plans):
                cb.Items.Add(n)
            cb.SelectedIndex = cb.Items.IndexOf(sel) if sel in plans else 0
            state[u"list"] = False

        def on_pick(s, e):
            if not state.get(u"list") and cb.SelectedIndex > 0:
                put_all(plans.get(cb.SelectedItem, {}))

        def write(data, sel=None):
            try:
                su_scheme_save(path, data)
            except Exception as ex:
                _SUW.MessageBox.Show(u"方案没存成：%s" % ex, title)
            list_plans(sel)

        def on_save(s, e):
            try:
                vals = read_all(pub)
            except ValueError as ex:
                show_field(state[u"bad"])
                _SUW.MessageBox.Show(u"%s" % ex, title)
                return
            name = su_ask_text(title, u"方案名称（同名的会覆盖）", cb.SelectedItem if cb.SelectedIndex > 0 else u"")
            if name:
                d = dict(plans)
                d[name] = vals
                write(d, name)

        def on_del(s, e):
            if cb.SelectedIndex <= 0:
                _SUW.MessageBox.Show(u"先在左边选一个方案。", title)
                return
            n = cb.SelectedItem
            if _SUW.MessageBox.Show(u"删除方案「%s」？窗口里现在的参数不变。" % n, title, _SUW.MessageBoxButtons.YesNo) == _SUW.DialogResult.Yes:
                d = dict(plans)
                d.pop(n, None)
                write(d)

        def on_imp(s, e):
            dlg = _SUW.OpenFileDialog()
            dlg.Title = u"导入参数方案"
            dlg.Filter = u"参数方案 (*.json)|*.json"
            if dlg.ShowDialog() != _SUW.DialogResult.OK:
                return
            keys = set(fld[u"key"] for fld in pub)
            got = dict((n, v) for n, v in su_scheme_load(dlg.FileName).items() if keys & set(v))
            if not got:
                _SUW.MessageBox.Show(u"这个文件里没有本插件的参数方案。", title)
                return
            d = dict(plans)
            for n in got:
                m, i = n, 2
                while m in plans and plans[m] != got[n]:
                    m, i = u"%s (%d)" % (n, i), i + 1
                d[m] = got[n]
            write(d)
            _SUW.MessageBox.Show(u"导入了 %d 个方案，在「参数方案」里选用。" % len(got), title)

        def on_exp(s, e):
            if not plans:
                _SUW.MessageBox.Show(u"还没有方案，先点「存为方案」。", title)
                return
            dlg = _SUW.SaveFileDialog()
            dlg.Title = u"导出全部参数方案"
            dlg.Filter = u"参数方案 (*.json)|*.json"
            dlg.FileName = _su_os.path.basename(path)
            if dlg.ShowDialog() == _SUW.DialogResult.OK:
                try:
                    su_scheme_save(dlg.FileName, plans)
                except Exception as ex:
                    _SUW.MessageBox.Show(u"导出失败：%s" % ex, title)
        cb.SelectedIndexChanged += on_pick
        box[u"save"].Click += on_save
        box[u"del"].Click += on_del
        box[u"imp"].Click += on_imp
        box[u"exp"].Click += on_exp
        list_plans()

    # ---- 底部按钮 ----
    result = {u"v": None}
    br = A.Bottom | A.Right
    b_ok = mk(_SUW.Button, f, W - 200, H - 42, 88, 30, u"保存", br)
    b_ok.Name = u"su_ok"
    b_ca = mk(_SUW.Button, f, W - 100, H - 42, 88, 30, u"取消", br)
    b_ca.Name = u"su_cancel"
    f.CancelButton = b_ca
    bx = 14
    if defaults:
        b_def = mk(_SUW.Button, f, bx, H - 42, 88, 30, u"恢复默认", A.Bottom | A.Left)
        b_def.Name = u"su_default"
        bx += 96
        b_def.Click += lambda s, e: put_all(defaults)
    for text, cb2 in (extra_buttons or []):
        bw = max(110, int(_SUW.TextRenderer.MeasureText(text, f.Font).Width / k) + 22)
        b = mk(_SUW.Button, f, bx, H - 42, bw, 30, text, A.Bottom | A.Left)
        bx += bw + 8
        b.Click += (lambda s, e, cb=cb2: cb())

    def _on_ok(s, e):
        try:
            result[u"v"] = read_all(pub)
        except ValueError as ex:
            show_field(state[u"bad"])
            _SUW.MessageBox.Show(u"%s" % ex, title)
            return
        f.Close()
    b_ok.Click += _on_ok
    b_ca.Click += (lambda s, e: f.Close())
    main = globals().get('lk_main')
    if main:
        main(b_ok)
    ff_fit(f)
    f.MinimumSize = _SUD.Size(min(f.Width, int(W * k * 0.75)), min(f.Height, int(420 * k)))
    try:
        f.ShowDialog()
    finally:
        if timer is not None:
            timer.Dispose()
    return result[u"v"]
