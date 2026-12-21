# -*- coding: utf-8 -*-
__title__ = 'GIM 转\n族'
__author__ = 'tianheluo'
__doc__ = ('把电网 GIM 模型（.gim，变电站设备）转成 Revit 族（.rfa）：自动解包，读 CBM→DEV→PHM→MOD/STL 的装配关系和矩阵，'
           '把长方体、圆柱、圆台、棱台、拉伸体、布尔体和 STL 网格建成族里的实体，按 GIM 颜色配材质，每个设备存一个 rfa。\n'
           '也可以把整站按原坐标导入当前项目（DirectShape）。.gim 里是 7z 包时需要电脑装有 7-Zip / WinRAR / Bandizip 之一，或先手动解压再选文件夹。')

import re
import math
import struct

# ============================================================
# 纯函数（离线测试见 tests/test_ref_ports.py）
# 格式知识参考 xyzbety/gim3（MIT），见 SOURCE.md；代码为天河落改写。
# ============================================================
IDENTITY = [1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0]
EMPTY = (u'', u'/', u'-', u'null')
SIG_7Z = b'7z\xbc\xaf\x27\x1c'
SIG_ZIP = b'PK\x03\x04'


def find_payload(head):
    """.gim 文件开头字节 → ('7z'|'zip'|None, 偏移)。GIM 头之后跟 7z 或 zip 包。"""
    best = None
    for kind, sig in ((u'7z', SIG_7Z), (u'zip', SIG_ZIP)):
        i = head.find(sig)
        if i >= 0 and (best is None or i < best[1]):
            best = (kind, i)
    return best if best else (None, -1)


def decode_text(b):
    if b[:3] == b'\xef\xbb\xbf':
        b = b[3:]
    try:
        return b.decode('utf-8')
    except Exception:
        return b.decode('gb18030', 'replace')


def parse_kv(text):
    out = {}
    for line in text.splitlines():
        line = line.strip()
        if not line or u'=' not in line:
            continue
        k, v = line.split(u'=', 1)
        if re.match(u'^[A-Za-z][A-Za-z0-9_.]*$', k):
            out[k.upper()] = v.strip()
    return out


def is_empty(v):
    return v is None or (u'%s' % v).strip().lower() in EMPTY


def parse_matrix(text):
    try:
        vals = [float(x) for x in re.split(u'[,\\s]+', (text or u'').strip()) if x]
    except Exception:
        return list(IDENTITY)
    if len(vals) != 16 or any(not (abs(v) < 1e12) for v in vals):
        return list(IDENTITY)
    return vals


def mat_mul(a, b):
    """列主序 4x4：a*b。"""
    r = [0.0] * 16
    for c in range(4):
        for row in range(4):
            r[c * 4 + row] = sum(a[k * 4 + row] * b[c * 4 + k] for k in range(4))
    return r


def mat_point(m, p):
    x, y, z = p
    return (m[0] * x + m[4] * y + m[8] * z + m[12],
            m[1] * x + m[5] * y + m[9] * z + m[13],
            m[2] * x + m[6] * y + m[10] * z + m[14])


def mat_scales(m):
    return [math.sqrt(m[i] ** 2 + m[i + 1] ** 2 + m[i + 2] ** 2) for i in (0, 4, 8)]


def _slots(text, groups, default_mode):
    """按出现顺序把 SOLIDMODELn / SUBDEVICEn / SOLIDSn 和紧跟的 TRANSFORMMATRIXn、COLORn 归到各组。"""
    mode = default_mode
    data = dict((g, {}) for g in groups)
    for line in text.splitlines():
        line = line.strip()
        if not line or u'=' not in line:
            continue
        k, v = line.split(u'=', 1)
        ku = k.strip().upper()
        v = v.strip()
        hit = False
        for g, (num_key, item_re) in groups.items():
            if ku == num_key:
                mode, hit = g, True
                break
            m = re.match(u'^' + item_re + u'(\\d+)$', ku)
            if m:
                mode, hit = g, True
                data[g].setdefault(int(m.group(1)), {})[u'ref'] = v
                break
        if hit:
            continue
        m = re.match(u'^TRANSFORMMATRIX(\\d+)$', ku)
        if m and mode in data:
            data[mode].setdefault(int(m.group(1)), {})[u'matrix'] = v
            continue
        m = re.match(u'^COLOR(\\d+)$', ku)
        if m and mode in data:
            data[mode].setdefault(int(m.group(1)), {})[u'color'] = v
    return data


def parse_dev(text):
    kv = parse_kv(text)
    groups = {u'solid': (u'SOLIDMODELS.NUM', u'SOLIDMODEL'), u'sub': (u'SUBDEVICES.NUM', u'SUBDEVICE')}
    data = _slots(text, groups, None)
    out = {u'meta': kv, u'solids': [], u'subs': []}
    for g, key in ((u'solid', u'solids'), (u'sub', u'subs')):
        try:
            n = int(kv.get(groups[g][0]) or 0)
        except Exception:
            n = 0
        for i in range(min(n, 100000)):
            s = data[g].get(i)
            if s and not is_empty(s.get(u'ref')):
                out[key].append({u'ref': s[u'ref'], u'matrix': parse_matrix(s.get(u'matrix', u''))})
    return out


def parse_phm(text):
    kv = parse_kv(text)
    groups = {u'solids': (u'SOLIDS.NUM', u'SOLIDS'), u'models': (u'SOLIDMODELS.NUM', u'SOLIDMODEL')}
    data = _slots(text, groups, u'models')
    refs = []
    for g in (u'solids', u'models'):
        try:
            n = int(kv.get(groups[g][0]) or 0)
        except Exception:
            n = 0
        for i in range(min(n, 100000)):
            s = data[g].get(i)
            if s and not is_empty(s.get(u'ref')):
                refs.append({u'ref': s[u'ref'], u'matrix': parse_matrix(s.get(u'matrix', u'')), u'color': s.get(u'color', u'')})
    return {u'meta': kv, u'refs': refs}


def parse_color(text):
    """'255,0,0' / '255,0,0,255' / '#FF0000' → (r,g,b) 或 None。"""
    t = (text or u'').strip()
    if t.startswith(u'#') and len(t) >= 7:
        try:
            return int(t[1:3], 16), int(t[3:5], 16), int(t[5:7], 16)
        except Exception:
            return None
    p = [x for x in re.split(u'[,\\s;]+', t) if x]
    if len(p) >= 3:
        try:
            v = [float(x) for x in p[:3]]
        except Exception:
            return None
        if all(0 <= x <= 1.0 for x in v) and any(x != int(x) for x in v):
            v = [x * 255 for x in v]
        return tuple(int(max(0, min(255, round(x)))) for x in v)
    return None


class Index(object):
    """解包目录的文件索引：按相对路径或文件名（不分大小写）找文件。"""

    def __init__(self, files):
        self.exact, self.base = {}, {}
        for rel, full in files:
            k = rel.replace(u'\\', u'/').lstrip(u'./').lower()
            self.exact.setdefault(k, []).append(full)
            self.base.setdefault(k.split(u'/')[-1], []).append(full)

    def resolve(self, ref):
        k = (u'%s' % ref).replace(u'\\', u'/').lstrip(u'./').lower()
        m = self.exact.get(k) or self.base.get(k.split(u'/')[-1]) or []
        return m[0] if m else None

    def by_ext(self, ext):
        return sorted(set(p for k, ps in self.exact.items() if k.endswith(ext) for p in ps))


class Graph(object):
    """CBM → DEV → PHM → MOD/STL。read(path)->文字。"""

    def __init__(self, index, read):
        self.ix, self.read = index, read
        self.cache = {}
        self.missing, self.cycles = [], 0

    def _get(self, ref, parser):
        p = self.ix.resolve(ref)
        if p is None:
            self.missing.append(ref)
            return None
        if p not in self.cache:
            self.cache[p] = parser(self.read(p))
        return self.cache[p]

    def devices(self, root=u'project.cbm'):
        """→ [{dev, label, entity, cls, matrix}]（站里每个放置的设备）。"""
        out = []
        start = self._get(root, parse_kv)
        if start is None:
            return out
        first = start.get(u'SUBSYSTEM')
        if first:
            self._walk_cbm(first, list(IDENTITY), 0, u'', out)
        else:
            self._walk_node(start, list(IDENTITY), 0, u'', out, root)
        return out

    def _walk_cbm(self, ref, pm, depth, label, out):
        if depth > 64:
            self.cycles += 1
            return
        d = self._get(ref, parse_kv)
        if d is None:
            return
        self._walk_node(d, pm, depth, label, out, ref)

    def _walk_node(self, d, pm, depth, label, out, ref):
        own = d.get(u'TRANSFORMMATRIX')
        m = parse_matrix(own) if own else pm
        names = [d.get(u'SYSTEMNAME%d' % i, u'') for i in (1, 2, 3, 4)]
        names = [n for n in names if n]
        if names:
            label = u'/'.join(names)
        devref = d.get(u'OBJECTMODELPOINTER')
        entity = d.get(u'ENTITYNAME', u'')
        if devref and entity.upper() not in (u'PARTINDEX', u'DEV_SUBDEVICE'):
            out.append({u'dev': devref, u'label': label, u'entity': entity, u'cls': d.get(u'SYSCLASSIFYNAME', u''),
                        u'matrix': m, u'cbm': ref})
        for i in range(int(d.get(u'SUBSYSTEMS.NUM') or 0)):
            c = d.get(u'SUBSYSTEM%d' % i)
            if c:
                self._walk_cbm(c, m, depth + 1, label, out)
        if not devref:
            for i in range(int(d.get(u'SUBDEVICES.NUM') or 0)):
                c = d.get(u'SUBDEVICE%d' % i)
                if c and c.lower().endswith(u'.cbm'):
                    self._walk_cbm(c, m, depth + 1, label, out)

    def leaves(self, devref, m=None):
        """设备 → [(MOD/STL 路径, 累计矩阵, 颜色)]，矩阵以设备原点为准（m 默认单位阵）。"""
        out = []
        self._walk_dev(devref, list(m or IDENTITY), [], out, 0)
        return out

    def _walk_dev(self, ref, m, stack, out, depth):
        if ref in stack or depth > 64:
            self.cycles += 1
            return
        d = self._get(ref, parse_dev)
        if d is None:
            return
        for s in d[u'solids']:
            self._walk_solid(s[u'ref'], mat_mul(m, s[u'matrix']), stack + [ref], u'', out, depth + 1)
        for s in d[u'subs']:
            self._walk_dev(s[u'ref'], mat_mul(m, s[u'matrix']), stack + [ref], out, depth + 1)

    def _walk_solid(self, ref, m, stack, color, out, depth):
        if ref in stack or depth > 64:
            self.cycles += 1
            return
        if ref.lower().endswith(u'.phm'):
            d = self._get(ref, parse_phm)
            if d is None:
                return
            for r in d[u'refs']:
                self._walk_solid(r[u'ref'], mat_mul(m, r[u'matrix']), stack + [ref], r.get(u'color') or color, out, depth + 1)
            return
        p = self.ix.resolve(ref)
        if p is None:
            self.missing.append(ref)
            return
        out.append((p, m, color))

    def dev_name(self, devref):
        d = self._get(devref, parse_dev)
        if d is None:
            return devref
        meta = d[u'meta']
        for k in (u'DEVICENAME', u'NAME', u'ENTITYNAME', u'SYMBOLNAME', u'TYPE'):
            if meta.get(k) and not is_empty(meta.get(k)):
                return meta[k]
        return re.sub(u'\\.dev$', u'', devref.split(u'/')[-1], flags=re.I)


# ---------------- MOD（变电 XML）→ 图元说明
def _num(v):
    try:
        return float((v or u'').strip())
    except Exception:
        return None


def _local(tag):
    return tag.split(u'}')[-1]


def prim_spec(tag, a):
    """XML 图元 → 规格 dict（单位 mm，局部坐标：长方体/圆柱/圆台底面中心在原点、向 +Z）。不认识返回 None。"""
    t = _local(tag).lower()
    g = lambda k: _num(a.get(k) if k in a else a.get(k.upper(), a.get(k.lower())))
    try:
        if t == u'cuboid':
            return {u'kind': u'box', u'l': g(u'L'), u'w': g(u'W'), u'h': g(u'H')}
        if t == u'cylinder':
            return {u'kind': u'cone', u'r0': g(u'R'), u'r1': g(u'R'), u'h': g(u'H'), u'dx': 0.0, u'dy': 0.0}
        if t == u'truncatedcone':
            return {u'kind': u'cone', u'r0': g(u'BR'), u'r1': g(u'TR'), u'h': g(u'H'), u'dx': 0.0, u'dy': 0.0}
        if t == u'eccentrictruncatedcone':
            return {u'kind': u'cone', u'r0': g(u'BR'), u'r1': g(u'TR'), u'h': g(u'H'),
                    u'dx': g(u'TOPXOFF') or 0.0, u'dy': g(u'TOPYOFF') or 0.0}
        if t == u'sphere':
            return {u'kind': u'sphere', u'r': g(u'R')}
        if t == u'offsetrectangulartable':
            return {u'kind': u'table', u'l0': g(u'LL'), u'w0': g(u'LW'), u'l1': g(u'TL'), u'w1': g(u'TW'), u'h': g(u'H'),
                    u'dx': g(u'XOFF') or 0.0, u'dy': g(u'YOFF') or 0.0}
        if t == u'stretchedbody':
            pts = []
            for s in (a.get(u'Array') or a.get(u'ARRAY') or u'').split(u';'):
                v = [_num(x) for x in s.split(u',')]
                if len(v) == 3 and None not in v:
                    if not pts or tuple(v) != pts[-1]:
                        pts.append(tuple(v))
            if len(pts) > 1 and pts[-1] == pts[0]:
                pts.pop()
            n = [_num(x) for x in (a.get(u'Normal') or a.get(u'NORMAL') or u'').split(u',')]
            L = g(u'L')
            if len(pts) < 3 or len(n) != 3 or None in n or not L:
                return None
            mag = math.sqrt(sum(x * x for x in n))
            if mag <= 0:
                return None
            return {u'kind': u'extrude', u'pts': pts, u'dir': tuple(x / mag for x in n), u'len': L}
    except Exception:
        return None
    return None


def parse_mod_xml(text):
    """→ (实体列表, 不认识的图元名集合)。实体：{id, visible, matrix, color, spec 或 bool:(type,id1,id2)}。"""
    import xml.etree.ElementTree as ET
    root = ET.fromstring(text.encode('utf-8') if not isinstance(text, bytes) else text)
    ents, unknown = [], set()
    for e in root.iter():
        if _local(e.tag).lower() != u'entity':
            continue
        ent = {u'id': e.get(u'ID'), u'visible': (e.get(u'Visible') or u'true').strip().lower() != u'false',
               u'matrix': list(IDENTITY), u'color': None, u'spec': None, u'bool': None}
        for c in list(e):
            n = _local(c.tag).lower()
            if n == u'transformmatrix':
                ent[u'matrix'] = parse_matrix(c.get(u'Value') or c.get(u'VALUE') or u'')
            elif n == u'color':
                try:
                    ent[u'color'] = (int(c.get(u'R')), int(c.get(u'G')), int(c.get(u'B')))
                except Exception:
                    pass
            elif n == u'boolean':
                ent[u'bool'] = ((c.get(u'Type') or c.get(u'TYPE') or u'union').lower(), c.get(u'Entity1'), c.get(u'Entity2'))
            else:
                sp = prim_spec(c.tag, dict(c.attrib))
                if sp is not None:
                    ent[u'spec'] = sp
                else:
                    unknown.add(_local(c.tag))
        ents.append(ent)
    return ents, unknown


def parse_stl(data):
    """STL（二进制或 ASCII）→ 三角形列表 [((x,y,z),(x,y,z),(x,y,z))]。"""
    tris = []
    if len(data) >= 84:
        n = struct.unpack('<I', data[80:84])[0]
        if 84 + n * 50 == len(data):
            for i in range(n):
                o = 84 + i * 50 + 12
                v = struct.unpack('<9f', data[o:o + 36])
                tris.append(((v[0], v[1], v[2]), (v[3], v[4], v[5]), (v[6], v[7], v[8])))
            return tris
    text = decode_text(data)
    vs = [tuple(float(x) for x in m.groups()) for m in
          re.finditer(u'vertex\\s+(\\S+)\\s+(\\S+)\\s+(\\S+)', text)]
    for i in range(0, len(vs) - 2, 3):
        tris.append((vs[i], vs[i + 1], vs[i + 2]))
    return tris


def safe_file(name):
    s = re.sub(u'[\\\\/:*?"<>|\\r\\n\\t]+', u'_', (name or u'').strip()) or u'GIM设备'
    return s[:80]


# ============================================================
# Revit
# ============================================================
import os
import io
import json
import time
import tempfile
import zipfile
import shutil
from pyrevit import revit, DB, forms
import System
from System.Collections.Generic import List

# @include _shared/compat.py

doc = revit.doc
uidoc = revit.uidoc
app = doc.Application
TITLE = u'GIM 转族'
MM = 1.0 / 304.8
DOCS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools')
SETTINGS = os.path.join(DOCS, u'GIM转族设置.json')
CATS = [(u'常规模型', u'OST_GenericModel'), (u'电气设备', u'OST_ElectricalEquipment'), (u'机械设备', u'OST_MechanicalEquipment'),
        (u'结构框架', u'OST_StructuralFraming')]


def load_cfg():
    d = {u'last_dir': u'', u'out_dir': u'', u'template': u'', u'cat': u'OST_GenericModel'}
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_cfg(d):
    try:
        if not os.path.isdir(DOCS):
            os.makedirs(DOCS)
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def read_text(p):
    with io.open(p, 'rb') as f:
        return decode_text(f.read())


# ------------------------------------------------------------------ 解包
def extractors():
    env = System.Environment
    roots = [env.GetEnvironmentVariable(k) for k in ('ProgramW6432', 'ProgramFiles', 'ProgramFiles(x86)')]
    roots = [r for r in roots if r]
    cands = []
    for r in roots:
        cands.append((u'7z', os.path.join(r, u'7-Zip', u'7z.exe')))
        cands.append((u'winrar', os.path.join(r, u'WinRAR', u'WinRAR.exe')))
        cands.append((u'bz', os.path.join(r, u'Bandizip', u'bz.exe')))
    for d in (env.GetEnvironmentVariable('PATH') or u'').split(u';'):
        if d.strip():
            cands.append((u'7z', os.path.join(d.strip(), u'7z.exe')))
    win = env.GetEnvironmentVariable('SystemRoot') or u'C:\\Windows'
    cands.append((u'tar', os.path.join(win, u'System32', u'tar.exe')))
    seen, out = set(), []
    for k, p in cands:
        if p.lower() not in seen and os.path.isfile(p):
            seen.add(p.lower())
            out.append((k, p))
    return out


def run_exe(exe, args, timeout_ms=300000):
    psi = System.Diagnostics.ProcessStartInfo(exe, args)
    psi.UseShellExecute = False
    psi.CreateNoWindow = True
    pr = System.Diagnostics.Process.Start(psi)
    ok = pr.WaitForExit(timeout_ms)
    return ok and pr.ExitCode == 0


def unpack(gim_path):
    with io.open(gim_path, 'rb') as f:
        data = f.read()
    kind, off = find_payload(data[:1024 * 1024])
    if kind is None:
        raise Exception(u'文件里没找到 7z 或 zip 数据包，可能不是 GIM 文件或已损坏')
    out = os.path.join(tempfile.gettempdir(), u'thl_gim_%d' % int(time.time()))
    os.makedirs(out)
    if kind == u'zip':
        zp = os.path.join(out, u'_payload.zip')
        with io.open(zp, 'wb') as f:
            f.write(data[off:])
        zipfile.ZipFile(zp).extractall(out)
        os.remove(zp)
        return out
    sp = os.path.join(out, u'_payload.7z')
    with io.open(sp, 'wb') as f:
        f.write(data[off:])
    for k, exe in extractors():
        if k == u'7z':
            args = u'x -y -o"%s" "%s"' % (out, sp)
        elif k == u'winrar':
            args = u'x -ibck -y "%s" "%s\\"' % (sp, out)
        elif k == u'bz':
            args = u'x -y -o:"%s" "%s"' % (out, sp)
        else:
            args = u'-xf "%s" -C "%s"' % (sp, out)
        try:
            if run_exe(exe, args) and len(os.listdir(out)) > 1:
                os.remove(sp)
                return out
        except Exception:
            continue
    raise Exception(u'这个 GIM 是 7z 压缩包，电脑上没找到能解压的软件（7-Zip / WinRAR / Bandizip）。\n'
                    u'装一个 7-Zip（免费），或把 .gim 改名为 .7z 手动解压，再用「选已解压的文件夹」。')


def build_index(folder):
    files = []
    for dp, _dn, fn in os.walk(folder):
        for n in fn:
            full = os.path.join(dp, n)
            files.append((os.path.relpath(full, folder), full))
    return Index(files)


# ------------------------------------------------------------------ 几何
def xyz(p, k=MM):
    return DB.XYZ(p[0] * k, p[1] * k, p[2] * k)


def to_transform(m):
    """列主序矩阵（mm）→ Revit Transform（英尺）；带缩放的会把基向量单位化（返回是否有缩放）。"""
    sc = mat_scales(m)
    t = DB.Transform.Identity
    t.BasisX = DB.XYZ(m[0], m[1], m[2]).Normalize()
    t.BasisY = DB.XYZ(m[4], m[5], m[6]).Normalize()
    t.BasisZ = DB.XYZ(m[8], m[9], m[10]).Normalize()
    t.Origin = DB.XYZ(m[12] * MM, m[13] * MM, m[14] * MM)
    return t, any(abs(s - 1.0) > 1e-3 for s in sc)


def loop_poly(pts):
    lp = DB.CurveLoop()
    n = len(pts)
    for i in range(n):
        a, b = pts[i], pts[(i + 1) % n]
        if a.DistanceTo(b) > 1e-6:
            lp.Append(DB.Line.CreateBound(a, b))
    return lp


def loop_circle(cx, cy, z, r):
    c = DB.XYZ(cx, cy, z)
    lp = DB.CurveLoop()
    lp.Append(DB.Arc.Create(c, r, 0.0, math.pi, DB.XYZ.BasisX, DB.XYZ.BasisY))
    lp.Append(DB.Arc.Create(c, r, math.pi, 2 * math.pi, DB.XYZ.BasisX, DB.XYZ.BasisY))
    return lp


def rect_pts(l, w, z, dx=0.0, dy=0.0):
    return [DB.XYZ(dx - l / 2, dy - w / 2, z), DB.XYZ(dx + l / 2, dy - w / 2, z),
            DB.XYZ(dx + l / 2, dy + w / 2, z), DB.XYZ(dx - l / 2, dy + w / 2, z)]


def _loops(*lps):
    return List[DB.CurveLoop](list(lps))


def solid_of(sp):
    G = DB.GeometryCreationUtilities
    k = sp[u'kind']
    if k == u'box':
        l, w, h = sp[u'l'] * MM, sp[u'w'] * MM, sp[u'h'] * MM
        return G.CreateExtrusionGeometry(_loops(loop_poly(rect_pts(l, w, 0))), DB.XYZ.BasisZ, h)
    if k == u'cone':
        r0, r1, h = sp[u'r0'] * MM, sp[u'r1'] * MM, sp[u'h'] * MM
        dx, dy = sp[u'dx'] * MM, sp[u'dy'] * MM
        if abs(r0 - r1) < 1e-9 and abs(dx) < 1e-9 and abs(dy) < 1e-9:
            return G.CreateExtrusionGeometry(_loops(loop_circle(0, 0, 0, r0)), DB.XYZ.BasisZ, h)
        r0, r1 = max(r0, 1e-3), max(r1, 1e-3)
        return G.CreateBlendGeometry(loop_circle(0, 0, 0, r0), loop_circle(dx, dy, h, r1), None)
    if k == u'table':
        h = sp[u'h'] * MM
        b = loop_poly(rect_pts(sp[u'l0'] * MM, sp[u'w0'] * MM, 0))
        t = loop_poly(rect_pts(sp[u'l1'] * MM, sp[u'w1'] * MM, h, sp[u'dx'] * MM, sp[u'dy'] * MM))
        return G.CreateBlendGeometry(b, t, None)
    if k == u'sphere':
        r = sp[u'r'] * MM
        frame = DB.Frame(DB.XYZ.Zero, DB.XYZ.BasisX, DB.XYZ.BasisY, DB.XYZ.BasisZ)
        lp = DB.CurveLoop()
        lp.Append(DB.Arc.Create(DB.XYZ(0, 0, -r), DB.XYZ(0, 0, r), DB.XYZ(r, 0, 0)))
        lp.Append(DB.Line.CreateBound(DB.XYZ(0, 0, r), DB.XYZ(0, 0, -r)))
        return G.CreateRevolvedGeometry(frame, _loops(lp), 0.0, 2 * math.pi)
    if k == u'extrude':
        pts = [xyz(p) for p in sp[u'pts']]
        return G.CreateExtrusionGeometry(_loops(loop_poly(pts)), DB.XYZ(*sp[u'dir']), sp[u'len'] * MM)
    return None


def mod_solids(path, stats):
    """MOD 文件 → [(实体 Solid（MOD 局部坐标）, 颜色)]。"""
    ents, unknown = parse_mod_xml(read_text(path))
    for u in unknown:
        stats[u'unknown'][u] = stats[u'unknown'].get(u, 0) + 1
    by_id = dict((e[u'id'], e) for e in ents if e[u'id'] is not None)
    cache = {}

    def build(e, depth=0):
        key = id(e)
        if key in cache:
            return cache[key]
        s = None
        try:
            if e[u'bool'] and depth < 20:
                typ, a, b = e[u'bool']
                sa = build(by_id[a], depth + 1) if a in by_id else None
                sb = build(by_id[b], depth + 1) if b in by_id else None
                if sa is not None and sb is not None:
                    op = {u'union': DB.BooleanOperationsType.Union, u'intersection': DB.BooleanOperationsType.Intersect,
                          u'intersect': DB.BooleanOperationsType.Intersect}.get(typ, DB.BooleanOperationsType.Difference)
                    try:
                        s = DB.BooleanOperationsUtils.ExecuteBooleanOperation(sa, sb, op)
                    except Exception:
                        s = sa
                        stats[u'bool_fail'] += 1
                else:
                    s = sa or sb
            elif e[u'spec'] is not None:
                s = solid_of(e[u'spec'])
            if s is not None:
                t, scaled = to_transform(e[u'matrix'])
                if scaled:
                    stats[u'scaled'] += 1
                s = DB.SolidUtils.CreateTransformed(s, t)
        except Exception:
            stats[u'fail'] += 1
            s = None
        cache[key] = s
        return s
    used = set()
    for e in ents:
        if e[u'bool']:
            used.add(e[u'bool'][1])
            used.add(e[u'bool'][2])
    out = []
    for e in ents:
        if not e[u'visible'] or (e[u'id'] in used and not e[u'bool']):
            continue
        s = build(e)
        if s is not None and s.Volume > 1e-9:
            out.append((s, e[u'color']))
    return out


def stl_mesh(path, t):
    with io.open(path, 'rb') as f:
        tris = parse_stl(f.read())
    if not tris:
        return None
    b = DB.TessellatedShapeBuilder()
    b.OpenConnectedFaceSet(False)
    for tri in tris:
        pts = List[DB.XYZ]([t.OfPoint(xyz(p)) for p in tri])
        try:
            b.AddFace(DB.TessellatedFace(pts, DB.ElementId.InvalidElementId))
        except Exception:
            continue
    b.CloseConnectedFaceSet()
    b.Target = DB.TessellatedShapeBuilderTarget.AnyGeometry
    b.Fallback = DB.TessellatedShapeBuilderFallback.Mesh
    b.Build()
    return list(b.GetBuildResult().GetGeometricalObjects())


def device_geometry(graph, devref, base, stats):
    """→ ([(Solid, 颜色)], [网格几何])，坐标英尺，以 base 矩阵定位。"""
    solids, meshes = [], []
    for path, m, color in graph.leaves(devref, base):
        t, scaled = to_transform(m)
        if scaled:
            stats[u'scaled'] += 1
        low = path.lower()
        try:
            if low.endswith(u'.stl'):
                g = stl_mesh(path, t)
                if g:
                    meshes.extend(g)
            elif low.endswith(u'.mod'):
                head = read_text(path)[:200].lstrip()
                if not head.startswith(u'<'):
                    stats[u'unknown'][u'线路 MOD（文字格式）'] = stats[u'unknown'].get(u'线路 MOD（文字格式）', 0) + 1
                    continue
                for s, c in mod_solids(path, stats):
                    solids.append((DB.SolidUtils.CreateTransformed(s, t), c or parse_color(color)))
            else:
                ext = os.path.splitext(low)[1] or u'(无扩展名)'
                stats[u'unknown'][ext] = stats[u'unknown'].get(ext, 0) + 1
        except Exception:
            stats[u'fail'] += 1
    return solids, meshes


# ------------------------------------------------------------------ 族 / 项目
def material_id(fdoc, color, cache):
    if color is None:
        return None
    key = u'GIM_%d_%d_%d' % color
    if key in cache:
        return cache[key]
    mid = None
    for m in DB.FilteredElementCollector(fdoc).OfClass(DB.Material):
        if m.Name == key:
            mid = m.Id
            break
    if mid is None:
        try:
            mid = DB.Material.Create(fdoc, key)
            mat = fdoc.GetElement(mid)
            mat.Color = DB.Color(color[0], color[1], color[2])
        except Exception:
            mid = None
    cache[key] = mid
    return mid


def find_template(cfg):
    if cfg.get(u'template') and os.path.isfile(cfg[u'template']):
        return cfg[u'template']
    roots = []
    try:
        roots.append(app.FamilyTemplatePath)
    except Exception:
        pass
    pd = System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData)
    roots.append(os.path.join(pd, u'Autodesk', u'RVT %s' % app.VersionNumber, u'Family Templates'))
    for r in roots:
        if not r or not os.path.isdir(r):
            continue
        for dp, _dn, fn in os.walk(r):
            for n in fn:
                ln = n.lower()
                if ln.endswith(u'.rft') and (n in (u'公制常规模型.rft', u'Metric Generic Model.rft') or
                                              (u'常规模型' in n and u'基于' not in n and u'自适应' not in n and u'线' not in n)):
                    return os.path.join(dp, n)
    return None


def ds_ok(ds, g):
    """DirectShape 能不能放这块几何。IsValidGeometry 只认实体，网格要用 IsValidShape。"""
    try:
        return ds.IsValidShape(List[DB.GeometryObject]([g]))
    except Exception:
        try:
            return ds.IsValidGeometry(g)
        except Exception:
            return False


def make_family(template, out_path, solids, meshes, cat_name):
    fdoc = app.NewFamilyDocument(template)
    try:
        t = DB.Transaction(fdoc, u'GIM 几何')
        t.Start()
        try:
            bic = getattr(DB.BuiltInCategory, cat_name, None)
            if bic is not None and cat_name != u'OST_GenericModel':
                try:
                    fdoc.OwnerFamily.FamilyCategory = fdoc.Settings.Categories.get_Item(bic)
                except Exception:
                    pass
            cache, n = {}, 0
            for s, c in solids:
                try:
                    ff = DB.FreeFormElement.Create(fdoc, s)
                    n += 1
                    mid = material_id(fdoc, c, cache)
                    if mid is not None:
                        p = ff.get_Parameter(DB.BuiltInParameter.MATERIAL_ID_PARAM)
                        if p is not None and not p.IsReadOnly:
                            p.Set(mid)
                except Exception:
                    meshes.append(s)
            if meshes:
                st = DB.SubTransaction(fdoc)
                st.Start()
                try:
                    ds = DB.DirectShape.CreateElement(fdoc, thl_make_eid(DB.BuiltInCategory.OST_GenericModel))
                    ok = [g for g in meshes if ds_ok(ds, g)]
                    if ok:
                        ds.SetShape(List[DB.GeometryObject](ok))
                        n += len(ok)
                    st.Commit()
                except Exception:
                    st.RollBack()
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        opt = DB.SaveAsOptions()
        opt.OverwriteExistingFile = True
        fdoc.SaveAs(out_path, opt)
        return n
    finally:
        fdoc.Close(False)


def to_project(graph, devs, stats):
    n = 0
    t = DB.Transaction(doc, TITLE)
    t.Start()
    try:
        for d in devs:
            solids, meshes = device_geometry(graph, d[u'dev'], d[u'matrix'], stats)
            geo = [s for s, _c in solids] + meshes
            if not geo:
                continue
            ds = DB.DirectShape.CreateElement(doc, thl_make_eid(DB.BuiltInCategory.OST_GenericModel))
            ok = [g for g in geo if ds_ok(ds, g)]
            if not ok:
                doc.Delete(ds.Id)
                continue
            ds.SetShape(List[DB.GeometryObject](ok))
            try:
                ds.Name = (d[u'label'] or d[u'entity'] or graph.dev_name(d[u'dev']))[:60]
            except Exception:
                pass
            try:
                ds.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).Set(u'GIM %s %s' % (d[u'cls'], d[u'dev']))
            except Exception:
                pass
            n += 1
        t.Commit()
    except Exception:
        t.RollBack()
        raise
    return n


def main():
    cfg = load_cfg()
    src = forms.CommandSwitchWindow.show([u'选 .gim 文件', u'选已解压的文件夹'], message=u'GIM 模型从哪来？')
    if not src:
        return
    if src.startswith(u'选 .gim'):
        gp = forms.pick_file(file_ext='gim', title=u'选择 GIM 文件')
        if not gp:
            return
        try:
            folder = unpack(gp)
        except Exception as ex:
            forms.alert(u'%s' % ex, title=TITLE)
            return
    else:
        folder = forms.pick_folder(title=u'选 GIM 解压后的文件夹（里面有 CBM、DEV、PHM、MOD）')
        if not folder:
            return
    ix = build_index(folder)
    g = Graph(ix, read_text)
    roots = [u'project.cbm'] if ix.resolve(u'project.cbm') else []
    placed = g.devices(roots[0]) if roots else []
    devs = {}
    for d in placed:
        devs.setdefault(d[u'dev'].lower(), d)
    if not devs:
        for p in ix.by_ext(u'.dev'):
            ref = os.path.basename(p)
            devs[ref.lower()] = {u'dev': ref, u'label': u'', u'entity': u'', u'cls': u'', u'matrix': list(IDENTITY)}
    if not devs:
        forms.alert(u'解包后没找到设备（DEV）文件。线路类 GIM 暂不支持。', title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(
        [u'每种设备存一个族（.rfa）', u'整站按原坐标导入当前项目（DirectShape）'] if placed else [u'每种设备存一个族（.rfa）'],
        message=u'找到 %d 种设备%s。怎么转？' % (len(devs), (u'、%d 个放置' % len(placed)) if placed else u''))
    if not mode:
        return
    stats = {u'unknown': {}, u'fail': 0, u'bool_fail': 0, u'scaled': 0}
    if mode.startswith(u'整站'):
        if doc.IsFamilyDocument:
            forms.alert(u'请在项目文件里用这一项。', title=TITLE)
            return
        n = to_project(g, placed, stats)
        msg = u'已导入 %d 个设备（DirectShape，常规模型，注释里写了 GIM 分类和来源文件）。Ctrl+Z 可撤销。' % n
    else:
        labels, keys = [], []
        for k, d in sorted(devs.items()):
            labels.append(u'%s  [%s]' % (g.dev_name(d[u'dev']), d[u'cls'] or d[u'label'] or d[u'dev']))
            keys.append(k)
        pick = forms.SelectFromList.show(labels, title=u'选要转成族的设备（可多选）', multiselect=True, button_name=u'下一步')
        if not pick:
            return
        cat = forms.CommandSwitchWindow.show([c[0] for c in CATS], message=u'族类别')
        if not cat:
            return
        cfg[u'cat'] = dict(CATS)[cat]
        tpl = find_template(cfg)
        if not tpl:
            tpl = forms.pick_file(file_ext='rft', title=u'没找到「公制常规模型.rft」，请选一个族样板')
            if not tpl:
                return
        cfg[u'template'] = tpl
        out = forms.pick_folder(title=u'族保存到哪个文件夹')
        if not out:
            return
        cfg[u'out_dir'] = out
        save_cfg(cfg)
        done, bad = [], []
        sel = set(pick)
        with forms.ProgressBar(title=TITLE + u'  {value}/{max_value}', cancellable=True) as pb:
            todo = [(l, k) for l, k in zip(labels, keys) if l in sel]
            used = set()
            for i, (l, k) in enumerate(todo):
                if pb.cancelled:
                    break
                d = devs[k]
                name = safe_file(g.dev_name(d[u'dev']))
                base, j = name, 2
                while name.lower() in used:
                    name = u'%s_%d' % (base, j)
                    j += 1
                used.add(name.lower())
                try:
                    solids, meshes = device_geometry(g, d[u'dev'], None, stats)
                    if not solids and not meshes:
                        bad.append(u'%s：没有能建的几何' % name)
                    else:
                        p = os.path.join(out, name + u'.rfa')
                        n = make_family(tpl, p, solids, meshes, cfg[u'cat'])
                        done.append(u'%s（%d 块）' % (name, n))
                except Exception as ex:
                    bad.append(u'%s：%s' % (name, ex))
                pb.update_progress(i + 1, len(todo))
        msg = u'已生成 %d 个族，保存在：\n%s\n\n%s' % (len(done), out, u'\n'.join(done[:20]))
        if bad:
            msg += u'\n\n没成功 %d 个：\n' % len(bad) + u'\n'.join(bad[:10])
    notes = []
    if stats[u'unknown']:
        notes.append(u'暂不支持、已跳过的图元：' + u'、'.join(u'%s×%d' % kv for kv in sorted(stats[u'unknown'].items())[:12]))
    if stats[u'fail'] or stats[u'bool_fail']:
        notes.append(u'建失败 %d 个，布尔运算失败按原体保留 %d 个' % (stats[u'fail'], stats[u'bool_fail']))
    if stats[u'scaled']:
        notes.append(u'%d 处矩阵带缩放，已按不缩放处理，尺寸请核对' % stats[u'scaled'])
    if g.missing:
        notes.append(u'包里缺 %d 个被引用的文件（如 %s）' % (len(g.missing), g.missing[0]))
    forms.alert(msg + (u'\n\n' + u'\n'.join(notes) if notes else u''), title=TITLE)


if __name__ == '__main__':
    main()
