# ---- look（天河落共用片段，打包时内联进脚本）------------------------------------
# 统一样式、操作演示动画、先出窗口再读数据。全项目只用三种颜色：蓝、灰白、橙（只用于警告和删除）。
# C# 同样的一份在 plugins/_shared/Kit/KitLook.cs、KitDemo.cs，改这里要一起改。
# 放在 form_fit.py 后面 include：之后每个走 ff_fit(form) 的窗口自动带上样式，AcceptButton 当蓝色主按钮。
#   lk_main(btn) / lk_danger(btn) / lk_link(btn)       指定按钮样子（在 ff_fit 之前）
#   lk_clip(标题, 一句话, lambda s, t: ...)             一段演示；s 是画布 LkStage（280×124），t 从 0 到 1
#   lk_demo(parent, clips, x, y, w, h)                  把演示放进窗口，返回控制器：.play(标题)、.follow(控件, 标题)
#   lk_howto(标题, clips)                               单独的「怎么用」窗口
#   lk_help(form, 标题, clips, x, y)                    放一个「怎么用」按钮
#   lk_later(form, 状态标签, [(说明, 函数), ...])       窗口先出来，再一步步读数据；函数可以是生成器，每 yield 一次窗口就能响应一次
import clr as _lk_clr
_lk_clr.AddReference('System.Windows.Forms')
_lk_clr.AddReference('System.Drawing')
import System as _LKS
import System.Windows.Forms as _LKW
import System.Drawing as _LKD
import System.Drawing.Drawing2D as _LK2


def _lk_c(r, g, b):
    return _LKD.Color.FromArgb(r, g, b)


LK_BLUE, LK_BLUE_DARK, LK_BLUE_TINT = _lk_c(0, 110, 220), _lk_c(0, 92, 184), _lk_c(230, 241, 252)
LK_ORANGE, LK_ORANGE_TINT = _lk_c(217, 101, 10), _lk_c(252, 239, 227)
LK_INK, LK_MUTE, LK_LINE, LK_SOFT = _lk_c(29, 35, 43), _lk_c(106, 116, 130), _lk_c(211, 217, 226), _lk_c(244, 246, 249)
LK_WHITE = _LKD.Color.White
_LK_F = _LKW.TextFormatFlags
_LK_PIX = _LKD.GraphicsUnit.Pixel


def lk_round(x, y, w, h, r):
    """圆角矩形路径，用完要 Dispose。"""
    d = max(1.0, min(r * 2.0, w, h))
    p = _LK2.GraphicsPath()
    for ax, ay, a in ((x, y, 180), (x + w - d, y, 270), (x + w - d, y + h - d, 0), (x, y + h - d, 90)):
        p.AddArc(_LKD.RectangleF(ax, ay, d, d), float(a), 90.0)
    p.CloseFigure()
    return p


def lk_three(c):
    """把别的颜色归到三种里：红黄归橙，绿蓝紫归蓝，灰归次要字。"""
    s, b = c.GetSaturation(), c.GetBrightness()
    if s < 0.25 or b < 0.08 or b > 0.97:
        return LK_MUTE if b > 0.35 else LK_INK
    h = c.GetHue()
    return LK_ORANGE if h < 70 or h > 320 else LK_BLUE


# ---- 按钮 ----
_lk_state = {}      # 按钮 -> {'kind': plain/main/danger/link, 'hover': bool}


def _lk_paint_btn(b, st, g):
    kind, on, hot = st['kind'], b.Enabled, st['hover']
    hue = LK_ORANGE if kind == 'danger' else LK_BLUE
    g.SmoothingMode = _LK2.SmoothingMode.AntiAlias
    g.Clear(b.Parent.BackColor if b.Parent is not None else LK_WHITE)
    path = lk_round(0.5, 0.5, b.Width - 1.5, b.Height - 1.5, min(b.Height / 4.0, b.Font.Height / 2.0))
    if kind != 'link' or hot:
        if not on:
            col = LK_SOFT
        elif kind == 'main':
            col = LK_BLUE_DARK if hot else LK_BLUE
        else:
            col = (LK_ORANGE_TINT if kind == 'danger' else LK_BLUE_TINT) if hot else LK_WHITE
        br = _LKD.SolidBrush(col)
        g.FillPath(br, path)
        br.Dispose()
    if kind in ('plain', 'danger'):
        pen = _LKD.Pen(hue if on and (hot or kind == 'danger' or b.Focused) else LK_LINE)
        g.DrawPath(pen, path)
        pen.Dispose()
    path.Dispose()
    if not on:
        col = _lk_c(160, 168, 180)
    else:
        col = {'main': LK_WHITE, 'plain': LK_INK}.get(kind, hue)
    left = b.TextAlign in (_LKD.ContentAlignment.MiddleLeft, _LKD.ContentAlignment.TopLeft)
    pad = max(b.Padding.Left, 0 if kind == 'link' else 6) if left else 0
    fl = (_LK_F.Left if left else _LK_F.HorizontalCenter) | _LK_F.VerticalCenter | _LK_F.EndEllipsis | _LK_F.NoPadding
    if '\n' not in (b.Text or ''):
        fl = fl | _LK_F.SingleLine
    _LKW.TextRenderer.DrawText(g, b.Text, b.Font, _LKD.Rectangle(pad, 0, b.Width - pad, b.Height), col, fl)


def _lk_btn(b, kind):
    st = _lk_state.get(b)
    if st is not None:
        st['kind'] = kind
        b.Invalidate()
        return b
    st = _lk_state[b] = {'kind': kind, 'hover': False}
    b.FlatStyle = _LKW.FlatStyle.Flat
    b.FlatAppearance.BorderSize = 0
    b.UseVisualStyleBackColor = False
    b.BackColor = LK_WHITE
    b.FlatAppearance.MouseOverBackColor = LK_WHITE
    b.FlatAppearance.MouseDownBackColor = LK_WHITE
    b.Cursor = _LKW.Cursors.Hand

    def hover(v):
        def _h(s, e):
            st['hover'] = v
            b.Invalidate()
        return _h
    b.MouseEnter += hover(True)
    b.MouseLeave += hover(False)
    b.Paint += lambda s, e: _lk_paint_btn(b, st, e.Graphics)
    b.Disposed += lambda s, e: _lk_state.pop(b, None)
    return b


def lk_main(b):
    return _lk_btn(b, 'main')


def lk_danger(b):
    return _lk_btn(b, 'danger')


def lk_link(b):
    return _lk_btn(b, 'link')


def _lk_guess(b):
    c = b.BackColor
    if b.UseVisualStyleBackColor or c.GetSaturation() < 0.3 or c.GetBrightness() > 0.85:
        return 'plain'
    h = c.GetHue()
    return 'danger' if h < 60 or h > 320 else 'main'


# ---- 整个窗口 ----
def _lk_group(c, g):
    g.Clear(c.Parent.BackColor if c.Parent is not None else LK_WHITE)
    g.SmoothingMode = _LK2.SmoothingMode.AntiAlias
    th = c.Font.Height
    bold = _LKD.Font(c.Font, _LKD.FontStyle.Bold)
    path, pen = lk_round(0.5, th / 2.0, c.Width - 1.5, c.Height - th / 2.0 - 1, th / 2.0), _LKD.Pen(LK_LINE)
    g.DrawPath(pen, path)
    pen.Dispose()
    path.Dispose()
    if c.Text:
        br = _LKD.SolidBrush(c.Parent.BackColor if c.Parent is not None else LK_WHITE)
        g.FillRectangle(br, th // 2, 0, _LKW.TextRenderer.MeasureText(c.Text, bold).Width, th + 1)
        br.Dispose()
        _LKW.TextRenderer.DrawText(g, c.Text, bold, _LKD.Point(th // 2, 0), LK_INK)
    bold.Dispose()


def _lk_grid(g):
    g.BackgroundColor = LK_WHITE
    g.GridColor = LK_LINE
    g.BorderStyle = _LKW.BorderStyle.FixedSingle
    g.CellBorderStyle = _LKW.DataGridViewCellBorderStyle.SingleHorizontal
    g.EnableHeadersVisualStyles = False
    g.ColumnHeadersBorderStyle = getattr(_LKW.DataGridViewHeaderBorderStyle, 'None')
    h, d = g.ColumnHeadersDefaultCellStyle, g.DefaultCellStyle
    h.BackColor = h.SelectionBackColor = LK_SOFT
    h.ForeColor = h.SelectionForeColor = LK_MUTE
    d.SelectionBackColor = LK_BLUE_TINT
    d.SelectionForeColor = d.ForeColor = LK_INK


def _lk_walk(parent):
    for c in list(parent.Controls):
        if isinstance(c, _LKW.Button):
            if c.Image is None and c not in _lk_state:
                _lk_btn(c, _lk_guess(c))
        elif isinstance(c, _LKW.LinkLabel):
            c.LinkColor = c.ActiveLinkColor = c.VisitedLinkColor = LK_BLUE
        elif isinstance(c, (_LKW.Label, _LKW.CheckBox, _LKW.RadioButton)):
            c.ForeColor = lk_three(c.ForeColor)
        elif isinstance(c, _LKW.GroupBox):
            c.ForeColor = LK_INK
            c.Paint += lambda s, e: _lk_group(s, e.Graphics)
        elif isinstance(c, _LKW.DataGridView):
            _lk_grid(c)
            continue
        elif isinstance(c, _LKW.ListView):
            c.GridLines = False
            c.BorderStyle = _LKW.BorderStyle.FixedSingle
        elif isinstance(c, _LKW.ListBox):
            c.BorderStyle = _LKW.BorderStyle.FixedSingle
        _lk_walk(c)


def lk_apply(f, main=None, danger=()):
    """给窗口上样式。ff_fit(f) 会自动调；main 不给时用 AcceptButton。同一个窗口只做一次。"""
    if f.Tag == 'lk':
        return f
    if f.Tag is None:
        f.Tag = 'lk'
    f.BackColor = LK_WHITE
    f.ForeColor = LK_INK
    _lk_walk(f)
    ok = main or f.AcceptButton
    if ok is not None and _lk_state.get(ok, {}).get('kind') == 'plain':
        lk_main(ok)
    for b in danger:
        lk_danger(b)
    return f


# ---- 演示动画 ----
class LkStage(object):
    """画演示用的画布，280×124。方法名和参数跟 C# 的 Stage 一样。"""
    W, H = 280, 124
    Ink, Blue, Gray, Mute, Orange, White = LK_INK, LK_BLUE, LK_LINE, LK_MUTE, LK_ORANGE, LK_WHITE

    def __init__(self, g):
        self.g = g

    @staticmethod
    def Ease(t, a, b):
        v = max(0.0, min(1.0, (t - a) / float(b - a)))
        return v * v * (3 - 2 * v)

    def Pipe(self, c, w, *xy):
        p = _LKD.Pen(c, float(w))
        p.StartCap = p.EndCap = _LK2.LineCap.Round
        for i in range(0, len(xy) - 2, 2):
            self.g.DrawLine(p, float(xy[i]), float(xy[i + 1]), float(xy[i + 2]), float(xy[i + 3]))
        p.Dispose()

    def Dash(self, c, w, x1, y1, x2, y2):
        p = _LKD.Pen(c, float(w))
        p.DashStyle = _LK2.DashStyle.Dash
        self.g.DrawLine(p, float(x1), float(y1), float(x2), float(y2))
        p.Dispose()

    def Box(self, c, x, y, w, h):
        b = _LKD.SolidBrush(c)
        self.g.FillRectangle(b, float(x), float(y), float(w), float(h))
        b.Dispose()

    def Frame(self, c, x, y, w, h, line=1.5):
        p, r = _LKD.Pen(c, float(line)), lk_round(x, y, w, h, 3)
        self.g.DrawPath(p, r)
        p.Dispose()
        r.Dispose()

    def Dot(self, c, x, y, r):
        b = _LKD.SolidBrush(c)
        self.g.FillEllipse(b, float(x - r), float(y - r), float(r * 2), float(r * 2))
        b.Dispose()

    def Drag(self, x1, y1, x2, y2, k):
        if k <= 0:
            return
        x, y = x1 + (x2 - x1) * k, y1 + (y2 - y1) * k
        a, b, w, h = min(x1, x), min(y1, y), abs(x - x1), abs(y - y1)
        self.Box(_LKD.Color.FromArgb(30, LK_BLUE), a, b, w, h)
        p = _LKD.Pen(LK_BLUE)
        p.DashStyle = _LK2.DashStyle.Dash
        self.g.DrawRectangle(p, float(a), float(b), float(w), float(h))
        p.Dispose()

    def Text(self, s, x, y, c=None, size=11, align=0, bold=False):
        f = _LKD.Font('Microsoft YaHei UI', float(size), _LKD.FontStyle.Bold if bold else _LKD.FontStyle.Regular, _LK_PIX)
        b, m = _LKD.SolidBrush(c or LK_MUTE), _LKD.StringFormat(_LKD.StringFormatFlags.NoWrap)
        al = _LKD.StringAlignment
        m.Alignment = al.Near if align < 0 else al.Far if align > 0 else al.Center
        m.LineAlignment = al.Center
        self.g.DrawString(s, f, b, float(x), float(y), m)
        for o in (f, b, m):
            o.Dispose()

    def Row(self, n, s, check=None, hot=False, x=20, w=240, top=10):
        y = top + n * 20
        self.Box(LK_BLUE_TINT if hot else LK_WHITE, x, y, w, 19)
        self.Box(LK_LINE, x, y + 19, w, 1)
        tx = x + 8
        if check is not None:
            if check:
                self.Box(LK_BLUE, x + 6, y + 4, 11, 11)
                self.Pipe(LK_WHITE, 1.6, x + 8.5, y + 9.5, x + 11, y + 12, x + 14.5, y + 7)
            else:
                self.Frame(LK_MUTE, x + 6, y + 4, 11, 11, 1)
            tx = x + 24
        self.Text(s, tx, y + 10, LK_INK, 11, -1)

    def Button(self, s, x, y, w, down=False, main=True):
        r = lk_round(x, y, w, 22, 5)
        b = _LKD.SolidBrush((LK_BLUE_DARK if down else LK_BLUE) if main else (LK_BLUE_TINT if down else LK_WHITE))
        self.g.FillPath(b, r)
        b.Dispose()
        if not main:
            p = _LKD.Pen(LK_BLUE if down else LK_LINE)
            self.g.DrawPath(p, r)
            p.Dispose()
        r.Dispose()
        self.Text(s, x + w / 2.0, y + 11, LK_WHITE if main else LK_INK)

    def Click(self, t, at, x, y):
        p = (t - at) / 0.13
        if p <= 0 or p >= 1:
            return
        pen, r = _LKD.Pen(_LKD.Color.FromArgb(int(255 * (1 - p)), LK_BLUE), 2.5), 4 + p * 14
        self.g.DrawEllipse(pen, float(x - r), float(y - r), float(r * 2), float(r * 2))
        pen.Dispose()

    def Mouse(self, t, *keys):
        x, y = float(keys[1]), float(keys[2])
        for i in range(3, len(keys) - 2, 3):
            k = LkStage.Ease(t, keys[i - 3], keys[i])
            x += (keys[i + 1] - x) * k
            y += (keys[i + 2] - y) * k
        pts = _LKS.Array[_LKD.PointF]([_LKD.PointF(x + a, y + b) for a, b in
                                       ((0, 0), (0, 15), (4, 11.5), (7, 17.5), (9.7, 16.2), (6.6, 10.5), (11.5, 10.5))])
        b, p = _LKD.SolidBrush(LK_INK), _LKD.Pen(LK_WHITE, 1.3)
        self.g.FillPolygon(b, pts)
        self.g.DrawPolygon(p, pts)
        b.Dispose()
        p.Dispose()

    def Done(self, t, at=0.86):
        k = LkStage.Ease(t, at, at + 0.06)
        if k > 0:
            self.Dot(LK_BLUE, 264, 15, 10 * k)
        if k > 0.8:
            self.Pipe(LK_WHITE, 2.2, 259.5, 15, 263, 18.5, 269, 11.5)


def lk_clip(title, say, draw, seconds=3.4):
    return (title, say, draw, float(seconds))


class _LkDemo(object):
    """演示控制器。box 是控件（PictureBox，自带双缓冲）。"""

    def __init__(self, clips):
        self.clips, self.i, self.held, self.still = list(clips), 0, False, None
        self.clock = _LKS.Diagnostics.Stopwatch.StartNew()
        self.seen = _LKS.DateTime.Now
        b = self.box = _LKW.PictureBox()
        b.Cursor = _LKW.Cursors.Hand
        self.timer = _LKW.Timer()
        self.timer.Interval = 66
        self.timer.Tick += self._tick
        b.Paint += self._paint
        b.MouseDown += self._down
        b.MouseEnter += lambda s, e: self.wake()
        b.VisibleChanged += lambda s, e: self.wake() if b.Visible else self.timer.Stop()
        b.Disposed += lambda s, e: self.timer.Dispose()

    def wake(self):
        self.seen = _LKS.DateTime.Now
        self.timer.Start()

    def show(self, i):
        self.i = i % len(self.clips)
        self.clock.Restart()
        self.wake()
        self.box.Invalidate()

    def play(self, title):
        """只放这一段；给 None 恢复轮播。"""
        k = [n for n, c in enumerate(self.clips) if c[0] == title]
        self.held = bool(k)
        self.wake()
        if k and k[0] != self.i:
            self.show(k[0])

    def follow(self, ctrl, title):
        """鼠标停在 ctrl 上时放这一段。"""
        ctrl.MouseEnter += lambda s, e: self.play(title)

        def leave(s, e):
            self.held = False
        ctrl.MouseLeave += leave

    def _tick(self, s, e):
        if self.clock.Elapsed.TotalSeconds >= self.clips[self.i][3]:
            if (_LKS.DateTime.Now - self.seen).TotalSeconds > 60:      # 没人看就停，不占电脑
                self.timer.Stop()
                return
            if not self.held:
                self.i = (self.i + 1) % len(self.clips)
            self.clock.Restart()
        self.box.Invalidate()

    def _down(self, s, e):
        self.held = False
        self.show(self.i + (-1 if e.X < self.box.Width // 4 else 1))

    def _paint(self, s, e):
        g, b = e.Graphics, self.box
        title, say, draw, secs = self.clips[self.i]
        g.SmoothingMode = _LK2.SmoothingMode.AntiAlias
        g.Clear(b.Parent.BackColor if b.Parent is not None else LK_WHITE)
        path, br = lk_round(0, 0, b.Width - 1, b.Height - 1, 8), _LKD.SolidBrush(LK_SOFT)
        g.FillPath(br, path)
        path.Dispose()
        br.Dispose()
        line = b.Font.Height
        foot = line * 3 + line // 2 + 10
        k = min(b.Width / 280.0, (b.Height - foot) / 124.0)
        if k <= 0:
            return
        t = self.still if self.still is not None else min(1.0, self.clock.Elapsed.TotalSeconds / max(0.5, secs - 0.7))
        st = g.Save()
        g.TranslateTransform((b.Width - 280 * k) / 2.0, max(0.0, (b.Height - foot - 124 * k) / 2.0))
        g.ScaleTransform(k, k)
        try:
            draw(LkStage(g), t)
        except Exception:
            pass
        g.Restore(st)
        bold = _LKD.Font(b.Font, _LKD.FontStyle.Bold)
        y = b.Height - foot
        _LKW.TextRenderer.DrawText(g, title, bold, _LKD.Rectangle(0, y, b.Width, line + 2), LK_INK, LK_SOFT, _LK_F.HorizontalCenter)
        _LKW.TextRenderer.DrawText(g, say, b.Font, _LKD.Rectangle(8, y + line + 3, b.Width - 16, line * 2 + 2), LK_MUTE, LK_SOFT,
                                   _LK_F.HorizontalCenter | _LK_F.WordBreak)
        bold.Dispose()
        n = len(self.clips)
        if 1 < n < 15:
            u = line / 3.0
            x = b.Width / 2.0 - ((n - 1) * u * 2 + u * 3) / 2
            for i in range(n):
                w = u * 3 if i == self.i else u
                path, br = lk_round(x, b.Height - u - 5, w, u, u / 2), _LKD.SolidBrush(LK_BLUE if i == self.i else LK_LINE)
                g.FillPath(br, path)
                path.Dispose()
                br.Dispose()
                x += w + u


def lk_demo(parent, clips, x, y, w=280, h=186):
    d = _LkDemo(clips)
    d.box.Location = _LKD.Point(x, y)
    d.box.Size = _LKD.Size(w, h)
    parent.Controls.Add(d.box)
    return d


def lk_howto_form(title, clips):
    f = _LKW.Form()
    f.Text = title + ' · 怎么用'
    f.Font = _LKD.Font('Microsoft YaHei UI', 9.0)
    f.FormBorderStyle = _LKW.FormBorderStyle.Sizable
    f.StartPosition = _LKW.FormStartPosition.CenterScreen
    f.MinimizeBox = f.ShowInTaskbar = False
    f.KeyPreview = True
    left = 150 if len(clips) > 1 else 0
    h = max(300, min(520, len(clips) * 30 + 24))
    f.ClientSize = _LKD.Size(left + 444, h)
    A = _LKW.AnchorStyles
    d = lk_demo(f, clips, left + 12, 12, 420, h - 24)
    d.box.Anchor = A.Top | A.Bottom | A.Left | A.Right
    if left:
        lb = _LKW.ListBox()
        lb.Location = _LKD.Point(12, 12)
        lb.Size = _LKD.Size(left - 8, h - 24)
        lb.Anchor = A.Top | A.Bottom | A.Left
        lb.IntegralHeight = False
        for c in clips:
            lb.Items.Add(c[0])
        lb.SelectedIndex = 0
        lb.SelectedIndexChanged += lambda s, e: d.play(clips[max(0, lb.SelectedIndex)][0])
        f.Controls.Add(lb)
        d.held = True

    def key(s, e):
        if e.KeyCode == _LKW.Keys.Escape:
            f.Close()
    f.KeyDown += key
    ff_fit(f)
    return f


def lk_howto(title, clips, owner=None):
    """「怎么用」窗口：左边挑功能，右边放动画。不挡住别的窗口。"""
    f = lk_howto_form(title, clips)
    f.FormClosed += lambda s, e: f.Dispose()
    if owner is not None:
        f.Show(owner)
    else:
        f.Show()
    return f


def lk_help(form, title, clips, x, y, w=64, h=28):
    b = _LKW.Button()
    b.Text = '怎么用'
    b.Location = _LKD.Point(x, y)
    b.Size = _LKD.Size(w, h)
    b.Click += lambda s, e: lk_howto(title, clips, form)
    form.Controls.Add(b)
    return lk_link(b)


# ---- 先出窗口再读数据 ----
def lk_later(form, status, steps, done=''):
    """窗口显示后才开始读模型，每步先把说明写到 status（标签）上。函数返回生成器时，每 yield 一次让窗口响应一次。
    中途关窗就停；出错写在 status 上，不弹窗。"""
    st = {'on': False}

    def run(s, e):
        if st['on']:
            return
        st['on'] = True
        form.Update()
        for text, fn in steps:
            if form.IsDisposed or not form.Visible:
                return
            if status is not None:
                status.Text = text
                status.Update()
            try:
                r = fn()
                if hasattr(r, '__next__'):
                    for _ in r:
                        _LKW.Application.DoEvents()
                        if form.IsDisposed or not form.Visible:
                            return
            except Exception as ex:
                if status is not None:
                    status.ForeColor = LK_ORANGE
                    status.Text = '%s 没做成：%s' % (text.rstrip('…'), ex)
                return
        if status is not None and done is not None:
            status.Text = done
    form.Shown += run
# ---- look 结束 --------------------------------------------------------------------
