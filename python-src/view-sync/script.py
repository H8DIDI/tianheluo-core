# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图同步\n与跳转"
__author__ = "tianheluo"
__doc__ = ("开一个小窗：打开的多个平面一起平移缩放，方便上下层、各专业对照看图。\n"
           "切到别的视图时保持同样的显示位置；在最近两个视图之间来回跳；图纸视口和视图互相跳转。\n"
           "常用视图可以收藏，双击就打开。只改显示，不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def moved(old, new, tol):
    """哪些视图的显示范围变了。old/new: {键: (x0, y0, x1, y1)}"""
    out = []
    for k, b in new.items():
        a = old.get(k)
        if a is not None and max(abs(p - q) for p, q in zip(a, b)) > tol:
            out.append(k)
    return out


def fit(center, half_w, half_h):
    return center[0] - half_w, center[1] - half_h, center[0] + half_w, center[1] + half_h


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
TITLE = "视图同步与跳转"
KEY = "thl.panel.view-sync"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


class Job(UI.IExternalEventHandler):
    """所有碰 Revit 的动作都排队到这里做。"""

    def __init__(self):
        self.q = []
        self.panel = None

    def Execute(self, uiapp):
        q, self.q = self.q, []
        for fn in q:
            try:
                fn(uiapp.ActiveUIDocument)
            except Exception as ex:
                self.panel.say(rk_err(ex))

    def GetName(self):
        return TITLE


class Panel(object):
    def __init__(self, job, ev):
        self.job, self.ev = job, ev
        self.last, self.hist, self.where = {}, [], {}
        self.fav = rk_load("view-sync", {})
        f = self.f = WF.Form()
        f.Text = TITLE
        f.Font = SD.Font("Microsoft YaHei UI", 9.0)
        f.FormBorderStyle = WF.FormBorderStyle.FixedToolWindow
        f.StartPosition = WF.FormStartPosition.Manual
        a = WF.Screen.PrimaryScreen.WorkingArea
        f.Location = SD.Point(a.Right - 320, a.Top + 160)
        f.ClientSize = SD.Size(290, 400)
        f.ShowInTaskbar = False
        self.sync = WF.CheckBox()
        self.sync.Text = "打开的平面一起平移缩放"
        self.sync.Location = SD.Point(12, 10)
        self.sync.Size = SD.Size(266, 24)
        f.Controls.Add(self.sync)
        self.keep = WF.CheckBox()
        self.keep.Text = "切换平面时保持同样的位置"
        self.keep.Location = SD.Point(12, 34)
        self.keep.Size = SD.Size(266, 24)
        f.Controls.Add(self.keep)
        ui_btn(f, "回到上一个视图", 12, 64, 130, 28, lambda: self.do(self.back))
        ui_btn(f, "视口 ⇄ 视图", 148, 64, 130, 28, lambda: self.do(self.hop))
        ui_lbl(f, "收藏的视图（双击打开）", 12, 100, 200)
        lb = self.lb = WF.ListBox()
        lb.Location = SD.Point(12, 122)
        lb.Size = SD.Size(266, 200)
        lb.DoubleClick += lambda s, e: self.do(self.open_fav)
        f.Controls.Add(lb)
        ui_btn(f, "收藏当前视图", 12, 330, 130, 28, lambda: self.do(self.add_fav))
        ui_btn(f, "取消收藏", 148, 330, 130, 28, lambda: self.do(self.del_fav))
        self.info = ui_lbl(f, "", 12, 366, 266)
        t = self.t = WF.Timer()
        t.Interval = 350
        t.Tick += lambda s, e: self.tick()
        t.Start()
        f.FormClosed += self.closed
        self.shown = None

    def closed(self, s, e):
        self.t.Stop()
        System.AppDomain.CurrentDomain.SetData(KEY, None)

    def say(self, s):
        self.info.Text = s

    def do(self, fn):
        self.info.Text = ""
        self.job.q.append(fn)
        self.ev.Raise()

    def tick(self):
        if self.poll not in self.job.q:
            self.job.q.append(self.poll)
            self.ev.Raise()

    def corners(self, uidoc):
        """打开着的平面 → {视图ID: (x0, y0, x1, y1)}，以及 UIView。"""
        out, uv = {}, {}
        for u in uidoc.GetOpenUIViews():
            v = uidoc.Document.GetElement(u.ViewId)
            if v is not None and v.ViewType in PLANS:
                a, b = u.GetZoomCorners()
                k = thl_eid(u.ViewId)
                out[k] = (min(a.X, b.X), min(a.Y, b.Y), max(a.X, b.X), max(a.Y, b.Y))
                uv[k] = u
        return out, uv

    def zoom(self, u, box):
        u.ZoomAndCenterRectangle(DB.XYZ(box[0], box[1], 0), DB.XYZ(box[2], box[3], 0))

    def poll(self, uidoc):
        if uidoc is None:
            return
        doc = uidoc.Document
        if self.shown != doc.PathName + doc.Title:
            self.shown = doc.PathName + doc.Title
            self.last, self.hist = {}, []
            self.fill()
        act = thl_eid(uidoc.ActiveView.Id)
        now, uv = self.corners(uidoc)
        came = None
        if not self.hist or self.hist[-1] != act:
            came = self.hist[-1] if self.hist else None
            self.hist = [x for x in self.hist if x != act][-20:] + [act]
        if came is not None and self.keep.Checked and act in uv and came in self.last:
            self.zoom(uv[act], self.last[came])
            now, uv = self.corners(uidoc)
        elif self.sync.Checked and act in now and act in moved(self.last, now, 0.05):
            for k, u in uv.items():
                if k != act:
                    self.zoom(u, now[act])
            now, uv = self.corners(uidoc)
        self.last = now

    def back(self, uidoc):
        if len(self.hist) < 2:
            self.say("还没有上一个视图")
            return
        v = uidoc.Document.GetElement(thl_make_eid(self.hist[-2]))
        if v is None:
            self.hist.pop(-2)
            self.say("上一个视图已经删除")
            return
        uidoc.ActiveView = v

    def hop(self, uidoc):
        doc = uidoc.Document
        v = uidoc.ActiveView
        if isinstance(v, DB.ViewSheet):
            vp = [e for e in rk_sel(uidoc) if isinstance(e, DB.Viewport)]
            if not vp:
                self.say("先在图纸上选中一个视口")
                return
            uidoc.ActiveView = doc.GetElement(vp[0].ViewId)
            return
        for p in DB.FilteredElementCollector(doc).OfClass(DB.Viewport):
            if p.ViewId == v.Id:
                uidoc.ActiveView = doc.GetElement(p.SheetId)
                rk_select(uidoc, [p])
                return
        self.say("这个视图还没有放到图纸上")

    def favs(self):
        return self.fav.setdefault(self.shown or "", [])

    def fill(self):
        self.lb.Items.Clear()
        for u, n in self.favs():
            self.lb.Items.Add(n)

    def add_fav(self, uidoc):
        v = uidoc.ActiveView
        if v.UniqueId not in [u for u, _ in self.favs()]:
            self.favs().append([v.UniqueId, rk_vlabel(v)])
            rk_save("view-sync", self.fav)
            self.fill()

    def del_fav(self, uidoc):
        i = self.lb.SelectedIndex
        if i >= 0:
            self.favs().pop(i)
            rk_save("view-sync", self.fav)
            self.fill()

    def open_fav(self, uidoc):
        i = self.lb.SelectedIndex
        if i < 0:
            return
        v = uidoc.Document.GetElement(self.favs()[i][0])
        if v is None:
            self.say("这个视图已经删除")
        else:
            uidoc.ActiveView = v


class Owner(WF.IWin32Window):
    def __init__(self, h):
        self.h = h

    @property
    def Handle(self):
        return self.h


def main():
    old = System.AppDomain.CurrentDomain.GetData(KEY)
    if old is not None:
        old.Activate()
        return
    job = Job()
    p = Panel(job, UI.ExternalEvent.Create(job))
    job.panel = p
    System.AppDomain.CurrentDomain.SetData(KEY, p.f)
    h = getattr(revit.uidoc.Application, "MainWindowHandle", None)      # 2019 起
    if h is None:
        p.f.TopMost = True
        p.f.Show()
    else:
        p.f.Show(Owner(h))


if __name__ == "__main__":
    main()
