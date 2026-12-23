# ---- scene3d（天河落共用片段，打包时内联进脚本）--------------------------------
# 三维预览用的「场景」：往里加方块、圆管、角钢、三角网，单位 mm，Z 向上。纯计算，不依赖 .NET / Revit，能离线测试。
# 用法：s = S3Scene(); s.box(...); s.cyl(...); s.angle(...)；显示用 _shared/view3d.py，造实体用各插件自己的代码。
# s.note 是预览框下面的一行说明；s.view 是建议的初始视角（iso / front / side / top）。
import math as _s3_math

S3_STEEL = (0.55, 0.60, 0.68)
S3_PIPE = (0.25, 0.60, 0.42)
S3_DUCT = (0.45, 0.65, 0.88)
S3_TRAY = (0.90, 0.62, 0.25)
S3_CONC = (0.80, 0.80, 0.78)
S3_WARN = (0.88, 0.32, 0.28)


def s3_sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def s3_add(a, b, k=1.0):
    return (a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k)


def s3_cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def s3_unit(a):
    n = _s3_math.sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2])
    return (a[0] / n, a[1] / n, a[2] / n) if n > 1e-12 else (0.0, 0.0, 1.0)


def s3_frame(p0, p1, up=None):
    """杆件的局部坐标：返回 (轴向, 横向 a, 横向 b)，都是单位向量、互相垂直。"""
    ax = s3_unit(s3_sub(p1, p0))
    up = up or ((0.0, 0.0, 1.0) if abs(ax[2]) < 0.95 else (0.0, 1.0, 0.0))
    a = s3_unit(s3_cross(up, ax))
    return ax, a, s3_cross(ax, a)


class S3Scene(object):
    def __init__(self):
        self.meshes = {}        # {(r, g, b, 不透明度): ([顶点], [三角形 (i, j, k)])}
        self.note = u""
        self.view = u"iso"

    def _m(self, color, alpha):
        return self.meshes.setdefault((color[0], color[1], color[2], alpha), ([], []))

    def poly(self, pts, color, alpha=1.0):
        """平面凸多边形。"""
        vs, ts = self._m(color, alpha)
        n = len(vs)
        vs.extend(pts)
        for i in range(1, len(pts) - 1):
            ts.append((n, n + i, n + i + 1))

    def mesh(self, verts, tris, color, alpha=1.0):
        vs, ts = self._m(color, alpha)
        n = len(vs)
        vs.extend(verts)
        ts.extend((a + n, b + n, c + n) for a, b, c in tris)

    def prism(self, prof, p0, p1, color, alpha=1.0, up=None, caps=None):
        """截面沿 p0→p1 拉伸。prof 是 [(a, b)]（mm，按 s3_frame 的两个横向）；
        截面不是凸的（角钢）时，用 caps 给出拆成凸块的端面 [[点号…]…]。"""
        ax, a, b = s3_frame(p0, p1, up)
        r0 = [s3_add(s3_add(p0, a, x), b, y) for x, y in prof]
        d = s3_sub(p1, p0)
        r1 = [s3_add(p, d) for p in r0]
        n = len(prof)
        for i in range(n):
            j = (i + 1) % n
            self.poly([r0[i], r0[j], r1[j], r1[i]], color, alpha)
        for cap in (caps or [list(range(n))]):
            self.poly([r0[i] for i in reversed(cap)], color, alpha)
            self.poly([r1[i] for i in cap], color, alpha)

    def box(self, lo, hi, color, alpha=1.0):
        x0, y0, z0 = lo
        x1, y1, z1 = hi
        self.poly([(x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0)], color, alpha)
        self.poly([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], color, alpha)
        self.poly([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], color, alpha)
        self.poly([(x0, y1, z0), (x0, y1, z1), (x1, y1, z1), (x1, y1, z0)], color, alpha)
        self.poly([(x0, y0, z0), (x0, y0, z1), (x0, y1, z1), (x0, y1, z0)], color, alpha)
        self.poly([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], color, alpha)

    def bar(self, p0, p1, w, h, color, alpha=1.0, up=None):
        """矩形杆件：中心线 p0→p1，横向宽 w，竖向高 h。"""
        self.prism([(-w / 2.0, -h / 2.0), (w / 2.0, -h / 2.0), (w / 2.0, h / 2.0), (-w / 2.0, h / 2.0)], p0, p1, color, alpha, up)

    def cyl(self, p0, p1, r, color, alpha=1.0, n=20):
        ax, a, b = s3_frame(p0, p1)
        ring = []
        for i in range(n):
            t = 2.0 * _s3_math.pi * i / n
            ring.append(s3_add(s3_add((0.0, 0.0, 0.0), a, r * _s3_math.cos(t)), b, r * _s3_math.sin(t)))
        lo = [s3_add(p0, q) for q in ring]
        hi = [s3_add(p1, q) for q in ring]
        tris = []
        for i in range(n):
            j = (i + 1) % n
            tris.append((i, j, n + j))
            tris.append((i, n + j, n + i))
        self.mesh(lo + hi, tris, color, alpha)      # 侧面共用顶点，看起来是圆的
        self.poly(list(reversed(lo)), color, alpha)
        self.poly(hi, color, alpha)

    def angle(self, p0, p1, b, t, color, da=1, db=1, alpha=1.0, up=None):
        """等边角钢：肢背线 p0→p1，两肢分别沿横向 ±a、±b 伸出（da、db 取 1 或 -1）。"""
        self.prism(s3_angle_prof(b, t, da, db), p0, p1, color, alpha, up, caps=[[0, 1, 2, 3], [0, 3, 4, 5]])

    def bounds(self):
        lo, hi = [1e30] * 3, [-1e30] * 3
        for vs, _ in self.meshes.values():
            for v in vs:
                for i in (0, 1, 2):
                    if v[i] < lo[i]:
                        lo[i] = v[i]
                    if v[i] > hi[i]:
                        hi[i] = v[i]
        if lo[0] > hi[0]:
            return (0.0, 0.0, 0.0), (1.0, 1.0, 1.0)
        return tuple(lo), tuple(hi)

    def count(self):
        return sum(len(ts) for _, ts in self.meshes.values())


def s3_angle_prof(b, t, da=1, db=1):
    """角钢截面的 6 个点，肢背在原点。"""
    return [(x * da, y * db) for x, y in ((0, 0), (b, 0), (b, t), (t, t), (t, b), (0, b))]


# ---- 零件：同一份零件表既画预览，也造 Revit 实体（见 family_slot.py 的 fs_solids），所见即所得 ----
# ("L", p0, p1, 边宽, 厚, da, db) 角钢；("R", p0, p1, 直径) 圆杆；("B", 低角, 高角) 方块。坐标是局部 mm。
def s3_xf(ang=0.0, org=(0.0, 0.0, 0.0)):
    """局部 → 世界：绕 Z 转 ang（弧度）再平移。"""
    c, s = _s3_math.cos(ang), _s3_math.sin(ang)
    return lambda p: (org[0] + p[0] * c - p[1] * s, org[1] + p[0] * s + p[1] * c, org[2] + p[2])


def s3_parts(scene, parts, color=S3_STEEL, ang=0.0, org=(0.0, 0.0, 0.0), n=12):
    """把零件表画进场景。"""
    f = s3_xf(ang, org)
    for q in parts:
        if q[0] == "L":
            ax, a, b = s3_frame(q[1], q[2])
            d = s3_sub(q[2], q[1])
            r0 = [s3_add(s3_add(q[1], a, x), b, y) for x, y in s3_angle_prof(q[3], q[4], q[5], q[6])]
            r1 = [s3_add(p, d) for p in r0]
            w0, w1 = [f(p) for p in r0], [f(p) for p in r1]
            for i in range(6):
                j = (i + 1) % 6
                scene.poly([w0[i], w0[j], w1[j], w1[i]], color)
            for cap in ((0, 1, 2, 3), (0, 3, 4, 5)):
                scene.poly([w0[i] for i in cap], color)
                scene.poly([w1[i] for i in cap], color)
        elif q[0] == "R":
            scene.cyl(f(q[1]), f(q[2]), q[3] / 2.0, color, 1.0, n)
        elif q[0] == "B":
            (x0, y0, z0), (x1, y1, z1) = q[1], q[2]
            c = [f((x, y, z)) for z in (z0, z1) for x, y in ((x0, y0), (x1, y0), (x1, y1), (x0, y1))]
            for i in ((0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
                scene.poly([c[k] for k in i], color)
# ---- scene3d 结束 ----------------------------------------------------------------
