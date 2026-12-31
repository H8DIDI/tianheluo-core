# -*- coding: utf-8 -*-
"""「框选提量」窗口：用假构件跑一遍并截图，不需要 Revit。用法：ipy qty.py <仓库目录> <输出目录>。会读写 文档\KaifaTools 里的设置，只在 CI 或 Linux 上跑。"""
from __future__ import unicode_literals
import io
import os
import re
import sys
import time
import types
import clr
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
import System.Windows.Forms as W
import System.Drawing as D
from System.Collections.Generic import List

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8', line_buffering=True)
ROOT, OUT = sys.argv[1], sys.argv[2]
WIN = System.Environment.OSVersion.Platform == System.PlatformID.Win32NT
if WIN and not os.environ.get('CI'):
    print('只在 CI 或 Linux 上跑。')
    sys.exit(2)


class Any(object):
    """什么属性都有的假对象。"""
    def __init__(self, name='x'):
        self._n = name

    def __getattr__(self, k):
        if k.startswith('__'):
            raise AttributeError(k)
        return Any(k)

    def __call__(self, *a, **k):
        return Any()

    def __iter__(self):
        return iter(())

    def __int__(self):
        return abs(hash(self._n)) % 100000


class Sel(object):
    got = []

    def SetElementIds(self, ids):
        Sel.got = list(ids)


UIDOC = Any()
UIDOC.Selection = Sel()
DB = Any()
DB.ElementId = System.Object
revit = Any()
revit.doc, revit.uidoc = Any(), UIDOC
for n, v in (('Autodesk', {}), ('Autodesk.Revit', {'DB': DB}), ('Autodesk.Revit.UI', {}), ('Autodesk.Revit.UI.Selection', {'ISelectionFilter': object}),
             ('pyrevit', {'revit': revit, 'DB': DB, 'UI': Any(), 'forms': Any()})):
    m = types.ModuleType(str(n))
    m.__path__ = []
    m.__dict__.update(v)
    sys.modules[n] = m

SRC = os.path.join(ROOT, 'python-src')
text = io.open(os.path.join(SRC, 'quantity-export', 'script.py'), encoding='utf-8').read().replace("clr.AddReference('RevitAPI')", 'pass')
text = re.sub(r'^# @include (\S+)\s*$', lambda m: '' if 'compat' in m.group(1) else io.open(os.path.join(SRC, m.group(1)), encoding='utf-8').read(), text, flags=re.M)
q = {'__name__': 'qty', 'thl_eid': lambda x: x, 'thl_make_eid': lambda x: x}
exec(compile(text, 'quantity-export', 'exec'), q)
for k in ('QTO_SET', 'DEPTH_SET', 'EXCLUDE_FILE'):
    if os.path.exists(q[k]):
        os.remove(q[k])


class E(object):
    def __init__(self, i, g):
        self.Id, self.g = i, g


def add(e, res, g=None):
    if e.g == 'col':
        a = res['conc'].setdefault(('F%d' % (e.Id % 5 + 1), '结构柱', 'C30 柱 500×500' if e.Id % 3 else 'C30 柱 600×600', '混凝土 C30'), [0, 0.0, 0.0, 0.0, None, None])
        a[0] += 1
        a[1] += 0.9
    elif e.g == 'rebar':
        a = res['rebar'].setdefault(('F1', 8.0 + e.Id % 4 * 2), [0, 0.0, 0.0])
        a[0] += 10
        a[1] += 30.0
        a[2] += 18.5
    elif e.g.startswith('well:'):
        res['wells'].append(('A-%d' % e.Id, '强电井', 'EM2', 'EM2-2000(L)x1200(W)', 2000.0 + e.Id % 40 * 80, e.Id, 2000, 1200, 1.0, 5.8, 3.2, '参数', (), []))
    elif e.g == 'bad':
        raise ValueError('坏构件')


KIND = ['col', 'rebar', 'well:强电井', 'x:OST_DuctCurves', 'col', 'col']
PROJECT = [E(i, KIND[i % 6]) for i in range(12000)]
q['_group_of'] = lambda e: e.g
q['_add_one'] = add
q['_census'] = lambda es: dict((e.g, [1, {'col': '结构柱', 'rebar': '钢筋', 'x:OST_DuctCurves': '风管'}.get(e.g, e.g)]) for e in es)
q['_scope_elems'] = lambda scope: PROJECT[:600] if scope == q['SCOPE_VIEW'] else PROJECT
bad = []


def check(name, ok, info=''):
    print(('通过 ' if ok else '失败 ') + name + ('' if ok else '  %s' % (info,)))
    if not ok:
        bad.append(name)


def walk(c):
    for x in c.Controls:
        yield x
        for y in walk(x):
            yield y


def shot(f, name):
    for _ in range(12):
        W.Application.DoEvents()
        time.sleep(0.01)
    path = os.path.join(OUT, name + '.png')
    if WIN:
        bmp = D.Bitmap(f.Width, f.Height)
        D.Graphics.FromImage(bmp).CopyFromScreen(f.Left, f.Top, 0, 0, bmp.Size)
        bmp.Save(path)
    else:
        System.Diagnostics.Process.Start('import', '-window root -crop %dx%d+0+0 %s' % (f.Width, f.Height, path)).WaitForExit()


def wait(f, ready, secs=25):
    t = time.time()
    while not ready() and time.time() - t < secs:
        W.Application.DoEvents()
        time.sleep(0.005)
    return ready()


def drive(f):
    f.Location = D.Point(0, 0)
    t0 = time.time()
    of = lambda k: [c for c in walk(f) if isinstance(c, k)]
    say = [c for c in of(W.Label) if c.Tag is not None and c.Height == 40][0]
    tabs, cb = of(W.TabControl)[0], of(W.ComboBox)[0]
    xls = [b for b in of(W.Button) if b.Text.startswith('导出 Excel')][0]
    check('先出窗口、统计时按钮是灰的', not xls.Enabled)
    check('当前视图统计完', wait(f, lambda: xls.Enabled))
    print('当前视图 600 个：%.0f ms' % ((time.time() - t0) * 1000))
    check('没统计的在底部说明', '风管 100' in say.Text, say.Text)
    names = [p.Text for p in tabs.TabPages]
    check('按表分页、带行数', '井明细 100' in names and '混凝土 10' in names, names)
    shot(f, 'qty-view')
    tabs.SelectedIndex = [i for i, n in enumerate(names) if n.startswith('混凝土')][0]
    g = list(tabs.SelectedTab.Controls)[0]
    check('合计行在最后', g.Rows[g.Rows.Count - 1].Cells[0].Value == '合计' and g.Rows.Count == 11, g.Rows.Count)
    head = System.Windows.Forms.DataGridViewCellMouseEventArgs(4, -1, 0, 0, W.MouseEventArgs(W.MouseButtons.Left, 1, 0, 0, 0))
    click = clr.GetClrType(W.DataGridView).GetMethod('OnColumnHeaderMouseClick', System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
    for _ in (1, 2):                                            # 点两次表头：先正序再倒序
        click.Invoke(g, System.Array[System.Object]([head]))
    v = [g.Rows[i].Cells[4].Value for i in range(10)]
    check('倒序后合计还在最后', v == sorted(v, reverse=True) and g.Rows[10].Cells[0].Value == '合计', v)
    n = g.Rows[0].Tag
    ids = q['_row_ids'](ST['res'], '混凝土', n, ST['shown'][tabs.SelectedIndex][2][n])
    check('排序后双击选中的是这一行的构件', len(ids) == v[0] and len(set((i % 5, bool(i % 3)) for i in ids)) == 1, (len(ids), v[0]))
    r = [x for x in ST['tables'] if x[0] == '井汇总'][0]
    check('井汇总每一行都找得回构件', all(len(q['_row_ids'](ST['res'], '井汇总', i, x)) == x[6] for i, x in enumerate(r[2])))
    shot(f, 'qty-conc')
    t0 = time.time()
    cb.SelectedItem = q['SCOPE_ALL']
    check('换范围后重新统计', wait(f, lambda: xls.Enabled and ST.get('n') == 10000), ST.get('n'))
    print('整个项目 12000 个：%.0f ms' % ((time.time() - t0) * 1000))
    shot(f, 'qty-all')
    p = os.path.join(OUT, 'qty-plan.json')
    q['_write_json'](p, q['_plan_now']())
    q['QCFG']['extra_cats'] = ['OST_DuctCurves']
    q['_qcfg_save'](dict(q['QCFG']))
    q['_plan_use'](p)
    check('方案存得下、读得回', q['QCFG']['extra_cats'] == ['OST_PipeCurves'] and q['QCFG']['last_scope'] == q['SCOPE_ALL'], q['QCFG'])
    os.remove(p)


def show(fn, act):
    err = []
    t = W.Timer()
    t.Interval = 60

    def tick(s, e):
        if W.Application.OpenForms.Count == 0:
            return
        t.Stop()
        f = W.Application.OpenForms[W.Application.OpenForms.Count - 1]
        try:
            act(f)
        except Exception as ex:
            err.append(ex)
        f.Close()
    t.Tick += tick
    t.Start()
    fn()
    if err:
        raise err[0]


q['_qcfg_load']()
for name, fn in (('统计', lambda: q['_quantities'](PROJECT)), ('出表', lambda: q['_table_rows'](q['_quantities'](PROJECT)))):
    t0 = time.time()
    fn()
    print('%s 12000 个：%.0f ms' % (name, (time.time() - t0) * 1000))
tb = [x for x in q['_table_rows'](q['_quantities'](PROJECT))[0] if x[0] == '井明细'][0]
t0 = time.time()
q['_grid'](tb[1], tb[2], tb[3], None)
print('搭 2000 行的表：%.0f ms' % ((time.time() - t0) * 1000))
ST = {'scope': q['QCFG']['last_scope'], 'cands': None, 'picked': []}
check('默认统计当前视图', ST['scope'] == q['SCOPE_VIEW'])
show(lambda: q['_show_window'](ST), drive)
for i in range(4):
    f = q['lk_howto_form'](q['TITLE'], q['QTO_CLIPS'])
    f.Show()
    f.Location = D.Point(0, 0)
    lb = [c for c in f.Controls if isinstance(c, W.ListBox)][0]
    lb.SelectedIndex = i
    end = time.time() + 1.9
    while time.time() < end:
        W.Application.DoEvents()
        time.sleep(0.02)
    shot(f, 'qty-help-%d' % i)
    f.Close()
print('全部通过' if not bad else '%d 项失败' % len(bad))
sys.exit(1 if bad else 0)
