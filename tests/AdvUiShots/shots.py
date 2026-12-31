# -*- coding: utf-8 -*-
"""共用设置窗口、族参数窗口、三维预览的截图检查。用 IronPython 3.4 跑，不需要 Revit（用最小的假 DB 顶替）。
Windows 上能看到真的三维预览（WPF）；Linux 用 mono 跑只能看排版。用法：ipy shots.py <仓库目录> <输出目录>
有一个窗口打不开、或 Windows 上三维预览起不来，就以非 0 退出。"""
from __future__ import unicode_literals
import io
import math
import os
import sys
import traceback
import clr
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
import System.Windows.Forms as W
import System.Drawing as D
from System.Collections.Generic import List

sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8', line_buffering=True)
ROOT, OUT = sys.argv[1], sys.argv[2]
SRC = os.path.join(ROOT, 'python-src')
WIN = System.Environment.OSVersion.Platform == System.PlatformID.Win32NT


class _Any(object):
    pass


class DB(object):
    IFamilyLoadOptions = object
    IFailuresPreprocessor = object


def thl_make_eid(n):
    return n


def thl_eid(n):
    return n


def frag(name):
    with io.open(os.path.join(SRC, '_shared', name + '.py'), encoding='utf-8') as f:
        exec(compile(f.read(), name, 'exec'), globals())


for n in ('form_fit', 'look', 'scene3d', 'view3d', 'settings_ui', 'family_slot'):
    frag(n)

fails = []


def snap(name, fn, before=None):
    """跑 fn（会弹模态窗口），稍等后截图、关掉。before(窗口) 在截图前执行。"""
    st = {'n': 0, 'shot': False}
    t = W.Timer()
    t.Interval = 700

    def tick(s, e):
        if W.Application.OpenForms.Count == 0:
            return
        f = W.Application.OpenForms[W.Application.OpenForms.Count - 1]
        st['n'] += 1
        f.Location = D.Point(0, 0)
        if st['n'] == 1:
            if before:
                before(f)
            return
        t.Stop()
        W.Application.DoEvents()
        path = os.path.join(OUT, name + '.png')
        if WIN:
            bmp = D.Bitmap(f.Width, f.Height)
            g = D.Graphics.FromImage(bmp)
            g.CopyFromScreen(f.Left, f.Top, 0, 0, bmp.Size)
            bmp.Save(path)
        else:
            System.Diagnostics.Process.Start('import', '-window root -crop %dx%d+0+0 %s' % (f.Width, f.Height, path)).WaitForExit()
        st['shot'] = True
        f.Close()
    t.Tick += tick
    t.Start()
    try:
        fn()
        if not st['shot']:
            fails.append(name + '：窗口没出来')
    except Exception:
        fails.append(name + '：' + traceback.format_exc())
    t.Stop()
    print(('OK   ' if st['shot'] else 'FAIL ') + name)


def plugin_part(pid, start, end):
    """取插件脚本里从 start 到 end 之前的一段（纯计算部分）执行。"""
    with io.open(os.path.join(SRC, pid, 'script.py'), encoding='utf-8') as f:
        t = f.read()
    a = t.index(start)
    exec(compile('from __future__ import unicode_literals\n' + t[a:t.index(end, a)], pid, 'exec'), globals())


def nav(i):
    def go(f):
        for c in f.Controls:
            if isinstance(c, W.ListBox):
                c.SelectedIndex = i
    return go


exec(compile(io.open(os.path.join(ROOT, 'tests', 'AdvUiShots', 'cases.py'), encoding='utf-8').read(), 'cases', 'exec'), globals())

if WIN and not V3View().ok:
    fails.append('三维预览起不来：' + V3View().err)
for x in fails:
    print(x)
print('窗口检查完成，%d 个问题' % len(fails))
sys.exit(1 if fails else 0)
