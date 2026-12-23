# ---- view3d（天河落共用片段，打包时内联进脚本）--------------------------------
# WinForms 窗口里的三维预览框（WPF Viewport3D 嵌在 ElementHost 里，不需要另装东西）。显示 _shared/scene3d.py 的 S3Scene。
# 左键拖动旋转，右键或中键拖动平移，滚轮缩放，双击回到初始视角。
# 生成前确认：v3_confirm(标题, 汇总文字列表, 场景) → 'ok' / 'back' / None（要先 include form_fit.py）。
# 用法：v = V3View(); 窗口.Controls.Add(v.host); v.show(场景)。WPF 起不来时 v.ok 为 False，v.host 是一行说明文字，插件其余功能照常。
import math as _v3_math
import clr as _v3_clr
_v3_clr.AddReference('System.Windows.Forms')
_v3_clr.AddReference('System.Drawing')
import System as _V3S
import System.Windows.Forms as _V3W
import System.Drawing as _V3D

try:
    _v3_clr.AddReference('PresentationCore')
    _v3_clr.AddReference('PresentationFramework')
    _v3_clr.AddReference('WindowsBase')
    _v3_clr.AddReference('WindowsFormsIntegration')
    from System.Windows.Forms.Integration import ElementHost as _V3Host
    import System.Windows.Controls as _V3C
    import System.Windows.Input as _V3I
    import System.Windows.Media as _V3M
    import System.Windows.Media.Media3D as _V3T
    _V3_OK = True
except Exception:
    _V3_OK = False

_V3_VIEWS = {u"iso": (-55.0, 22.0), u"front": (-90.0, 2.0), u"side": (0.0, 2.0), u"top": (-90.0, 89.0)}


class V3View(object):
    def __init__(self):
        self.ok = _V3_OK
        self.err = u""
        self.yaw, self.pitch, self.dist = -55.0, 22.0, 1000.0
        self.center = (0.0, 0.0, 0.0)
        self._mid = (0.0, 0.0, 0.0)
        self.size = 1000.0
        self.home = u"iso"
        self._drag = None
        self._fresh = True
        if self.ok:
            try:
                self._build()
                return
            except Exception as ex:
                self.ok = False
                self.err = u"%s" % ex
        lb = _V3W.Label()
        lb.Text = u"这台电脑显示不了三维预览，其余功能不受影响。" + (u"\n" + self.err if self.err else u"")
        lb.BackColor = _V3D.Color.WhiteSmoke
        lb.TextAlign = _V3D.ContentAlignment.MiddleCenter
        self.host = lb

    def _build(self):
        g = _V3C.Border()
        g.Background = _V3M.LinearGradientBrush(_V3M.Color.FromRgb(250, 251, 253), _V3M.Color.FromRgb(218, 224, 232), 90.0)
        vp = _V3C.Viewport3D()
        self.cam = _V3T.PerspectiveCamera()
        self.cam.FieldOfView = 35.0
        self.cam.UpDirection = _V3T.Vector3D(0, 0, 1)
        vp.Camera = self.cam
        lights = _V3T.Model3DGroup()
        lights.Children.Add(_V3T.AmbientLight(_V3M.Color.FromRgb(110, 110, 115)))
        lights.Children.Add(_V3T.DirectionalLight(_V3M.Color.FromRgb(150, 150, 145), _V3T.Vector3D(0.5, 0.9, -1.0)))
        lights.Children.Add(_V3T.DirectionalLight(_V3M.Color.FromRgb(70, 72, 80), _V3T.Vector3D(-0.9, -0.3, -0.2)))
        lv = _V3T.ModelVisual3D()
        lv.Content = lights
        vp.Children.Add(lv)
        self.model = _V3T.ModelVisual3D()
        vp.Children.Add(self.model)
        g.Child = vp
        g.MouseDown += self._down
        g.MouseMove += self._move
        g.MouseUp += self._up
        g.MouseWheel += self._wheel
        self.pane = g
        h = _V3Host()
        h.Child = g
        self.host = h

    def _down(self, s, e):
        if e.ClickCount == 2:
            self.look(self.home)
            return
        p = e.GetPosition(self.pane)
        self._drag = (p.X, p.Y, e.ChangedButton == _V3I.MouseButton.Left)
        self.pane.CaptureMouse()

    def _move(self, s, e):
        if self._drag is None:
            return
        p = e.GetPosition(self.pane)
        x, y, turn = self._drag
        dx, dy = p.X - x, p.Y - y
        self._drag = (p.X, p.Y, turn)
        if turn:
            self.yaw -= dx * 0.4
            self.pitch = max(-89.0, min(89.0, self.pitch + dy * 0.4))
        else:
            k = self.dist * 0.63 / max(self.pane.ActualWidth, 50.0)
            d, r, u = self._axes()
            self.center = tuple(self.center[i] - r[i] * dx * k + u[i] * dy * k for i in (0, 1, 2))
        self._aim()

    def _up(self, s, e):
        self._drag = None
        self.pane.ReleaseMouseCapture()

    def _wheel(self, s, e):
        self.dist = max(self.size * 0.05, min(self.size * 12.0, self.dist * (0.88 if e.Delta > 0 else 1.14)))
        self._aim()

    def _axes(self):
        """视线方向（指向模型）、右、上。"""
        y, p = _v3_math.radians(self.yaw), _v3_math.radians(self.pitch)
        d = (-_v3_math.cos(p) * _v3_math.cos(y), -_v3_math.cos(p) * _v3_math.sin(y), -_v3_math.sin(p))
        r = (-_v3_math.sin(y), _v3_math.cos(y), 0.0)
        u = (r[1] * d[2] - r[2] * d[1], r[2] * d[0] - r[0] * d[2], r[0] * d[1] - r[1] * d[0])
        return d, r, u

    def _aim(self):
        d, r, u = self._axes()
        c = self.center
        self.cam.Position = _V3T.Point3D(c[0] - d[0] * self.dist, c[1] - d[1] * self.dist, c[2] - d[2] * self.dist)
        self.cam.LookDirection = _V3T.Vector3D(d[0], d[1], d[2])
        self.cam.UpDirection = _V3T.Vector3D(u[0], u[1], u[2])
        self.cam.NearPlaneDistance = max(self.dist * 0.01, 0.5)
        self.cam.FarPlaneDistance = self.dist + self.size * 10.0

    def look(self, view):
        """换到标准视角并让模型充满画面：iso / front / side / top。"""
        if not self.ok:
            return
        self.yaw, self.pitch = _V3_VIEWS.get(view, _V3_VIEWS[u"iso"])
        self.center = self._mid
        self.dist = self.size * 1.75
        self._aim()

    def show(self, scene, reset=False):
        """显示场景。第一次或 reset 时回到场景建议的视角；之后保持用户转好的视角，只在大小明显变化时重新取景。"""
        if not self.ok or scene is None:
            return
        grp = _V3T.Model3DGroup()
        for key in sorted(scene.meshes, key=lambda c: -c[3]):       # 不透明的先画
            vs, ts = scene.meshes[key]
            m = _V3T.MeshGeometry3D()
            pts = _V3T.Point3DCollection(len(vs))
            for v in vs:
                pts.Add(_V3T.Point3D(v[0], v[1], v[2]))
            idx = _V3M.Int32Collection(len(ts) * 3)
            for a, b, c in ts:
                idx.Add(a)
                idx.Add(b)
                idx.Add(c)
            m.Positions = pts
            m.TriangleIndices = idx
            m.Freeze()
            r, g, b, al = key
            br = _V3M.SolidColorBrush(_V3M.Color.FromArgb(int(al * 255), int(r * 255), int(g * 255), int(b * 255)))
            br.Freeze()
            mat = _V3T.DiffuseMaterial(br)
            gm = _V3T.GeometryModel3D(m, mat)
            gm.BackMaterial = mat
            grp.Children.Add(gm)
        self.model.Content = grp
        lo, hi = scene.bounds()
        mid = tuple((lo[i] + hi[i]) / 2.0 for i in (0, 1, 2))
        size = max(_v3_math.sqrt(sum((hi[i] - lo[i]) ** 2 for i in (0, 1, 2))), 1.0)
        far = abs(size - self.size) > self.size * 0.35
        self._mid = mid
        self.size = size
        self.home = scene.view
        if self._fresh or reset or far:
            keep = None if (self._fresh or reset) else (self.yaw, self.pitch)
            self.look(scene.view)
            if keep:
                self.yaw, self.pitch = keep
                self._aim()
            self._fresh = False
        else:
            self._aim()


def v3_confirm(title, lines, scene, ok=u"确认生成", back=u"返回改参数", width=1120, height=680):
    """生成前的确认窗：左边文字汇总，右边三维效果。返回 'ok' / 'back' / None（取消）。back 传空串就没有这个按钮。"""
    A = _V3W.AnchorStyles
    f = _V3W.Form()
    f.Text = title
    f.Font = _V3D.Font(u"Microsoft YaHei UI", 9.0)
    f.StartPosition = _V3W.FormStartPosition.CenterScreen
    f.FormBorderStyle = _V3W.FormBorderStyle.Sizable
    f.MinimizeBox = False
    f.ShowInTaskbar = False
    f.ClientSize = _V3D.Size(width, height)
    lw = 380
    t = _V3W.TextBox()
    t.Multiline = True
    t.ReadOnly = True
    t.ScrollBars = _V3W.ScrollBars.Vertical
    t.BackColor = _V3D.Color.White
    t.Text = u"\r\n".join(x.replace(u"\r", u"").replace(u"\n", u"\r\n") for x in lines)
    t.Location = _V3D.Point(10, 10)
    t.Size = _V3D.Size(lw, height - 64)
    t.Anchor = A.Top | A.Bottom | A.Left
    view = V3View()
    x = lw + 20
    for text, name in ((u"轴测", u"iso"), (u"正面", u"front"), (u"侧面", u"side"), (u"俯视", u"top")):
        b = _V3W.Button()
        b.Text = text
        b.Location = _V3D.Point(x, 9)
        b.Size = _V3D.Size(52, 26)
        b.Click += (lambda s, e, n=name: view.look(n))
        f.Controls.Add(b)
        x += 55
    lb = _V3W.Label()
    lb.Text = (scene.note + u"    " if scene.note else u"") + u"左键转 · 右键移 · 滚轮缩放 · 双击复位"
    lb.ForeColor = _V3D.Color.DimGray
    lb.Location = _V3D.Point(x + 6, 14)
    lb.Size = _V3D.Size(width - x - 16, 20)
    lb.Anchor = A.Top | A.Left | A.Right
    f.Controls.Add(lb)
    view.host.Location = _V3D.Point(lw + 20, 40)
    view.host.Size = _V3D.Size(width - lw - 30, height - 94)
    view.host.Anchor = A.Top | A.Bottom | A.Left | A.Right
    f.Controls.Add(view.host)
    f.Controls.Add(t)
    st = {u"r": None}
    x = width - 10
    for text, val in ((u"取消", None), (back, u"back"), (ok, u"ok")):
        if not text:
            continue
        b = _V3W.Button()
        b.Text = text
        w = max(90, 30 + 14 * len(text))
        x -= w
        b.Location = _V3D.Point(x, height - 42)
        b.Size = _V3D.Size(w, 30)
        b.Anchor = A.Bottom | A.Right
        b.Click += (lambda s, e, v=val: (st.__setitem__(u"r", v), f.Close()))
        f.Controls.Add(b)
        if val is None:
            f.CancelButton = b
        x -= 8
    f.Shown += lambda s, e: (view.show(scene, True), t.Select(0, 0))
    ff_fit(f)
    f.ShowDialog()
    return st[u"r"]
# ---- view3d 结束 ----------------------------------------------------------------
