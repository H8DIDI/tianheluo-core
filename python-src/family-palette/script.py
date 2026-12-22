# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "族快捷面板"
__author__ = "tianheluo"
__doc__ = ("把项目里载入的族变成带缩略图的面板，搜索、按类别筛，点一下就开始放置。\n"
           "常用的可以收藏，收藏的排在最前面；窗口一直开着，边画边选。\n"
           "只能放项目里已载入的族；要从文件夹载入请用「族库」类插件。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def order(items, favs):
    """items: [(键, 名字)]；收藏的按收藏先后在前，其余按原顺序。"""
    pos = dict((k, i) for i, k in enumerate(favs))
    return sorted(items, key=lambda t: (0, pos[t[0]]) if t[0] in pos else (1, 0))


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
TITLE = "族快捷面板"
KEY = "thl.panel.family-palette"
ALL = "全部类别"
FAV = "只看收藏"


class Job(UI.IExternalEventHandler):
    def __init__(self):
        self.q = []
        self.panel = None

    def Execute(self, uiapp):
        q, self.q = self.q, []
        for fn in q:
            try:
                fn(uiapp.ActiveUIDocument)
            except Exception as ex:
                self.panel.info.Text = rk_err(ex)

    def GetName(self):
        return TITLE


class Owner(WF.IWin32Window):
    def __init__(self, h):
        self.h = h

    @property
    def Handle(self):
        return self.h


class Panel(object):
    def __init__(self, job, ev, uidoc):
        self.job, self.ev = job, ev
        self.items, self.pic = [], {}
        self.fav = rk_load("family-palette", [])
        f = self.f = WF.Form()
        f.Text = TITLE
        f.Font = SD.Font("Microsoft YaHei UI", 9.0)
        f.FormBorderStyle = WF.FormBorderStyle.SizableToolWindow
        f.StartPosition = WF.FormStartPosition.Manual
        a = WF.Screen.PrimaryScreen.WorkingArea
        f.Location = SD.Point(a.Right - 400, a.Top + 140)
        f.ClientSize = SD.Size(370, 560)
        f.ShowInTaskbar = False
        A = WF.AnchorStyles
        self.cat = ui_combo(f, [ALL], 8, 8, 150)
        self.key = ui_text(f, "", 164, 8, 120)
        self.key.Anchor = A.Top | A.Left | A.Right
        b = ui_btn(f, "刷新", 290, 6, 72, 26, lambda: self.do(self.load))
        b.Anchor = A.Top | A.Right
        lv = self.lv = WF.ListView()
        lv.View = WF.View.LargeIcon
        lv.Location = SD.Point(8, 40)
        lv.Size = SD.Size(354, 456)
        lv.Anchor = A.Top | A.Bottom | A.Left | A.Right
        lv.MultiSelect = False
        lv.ShowItemToolTips = True
        self.img = WF.ImageList()
        self.img.ImageSize = SD.Size(72, 72)
        self.img.ColorDepth = WF.ColorDepth.Depth32Bit
        lv.LargeImageList = self.img
        lv.ItemActivate += lambda s, e: self.do(self.place)
        f.Controls.Add(lv)
        for i, (t, fn) in enumerate((("放置", lambda: self.do(self.place)), ("收藏 / 取消", self.star), ("选中同类型", lambda: self.do(self.same)))):
            b = ui_btn(f, t, 8 + i * 120, 502, 114, 28, fn)
            b.Anchor = A.Bottom | A.Left
        self.info = ui_lbl(f, "双击或回车放置", 8, 534, 354)
        self.info.Anchor = A.Bottom | A.Left | A.Right
        self.cat.SelectedIndexChanged += lambda s, e: self.fill()
        self.key.TextChanged += lambda s, e: self.fill()
        f.FormClosed += lambda s, e: System.AppDomain.CurrentDomain.SetData(KEY, None)
        self.load(uidoc)

    def do(self, fn):
        self.job.q.append(fn)
        self.ev.Raise()

    def load(self, uidoc):
        doc = uidoc.Document
        self.items = []
        for s in DB.FilteredElementCollector(doc).OfClass(DB.FamilySymbol):
            c = s.Category
            if c is None or c.CategoryType not in (DB.CategoryType.Model, DB.CategoryType.Annotation) or c.IsTagCategory or thl_bic(c) in (DB.BuiltInCategory.OST_TitleBlocks, DB.BuiltInCategory.OST_ProfileFamilies):
                continue
            k = "%s|%s|%s" % (c.Name, s.FamilyName, rk_name(s))
            self.items.append((k, "%s：%s" % (s.FamilyName, rk_name(s)), c.Name, s.UniqueId))
            if k not in self.pic:
                try:
                    im = s.GetPreviewImage(SD.Size(72, 72))
                except Exception:
                    im = None
                if im is not None:
                    self.img.Images.Add(k, im)
                self.pic[k] = im is not None
        self.items.sort(key=lambda t: (t[2], natural_key(t[1])))
        old = self.cat.Text
        self.cat.Items.Clear()
        for n in [ALL, FAV] + sorted(set(t[2] for t in self.items)):
            self.cat.Items.Add(n)
        self.cat.SelectedIndex = max(0, self.cat.Items.IndexOf(old))
        self.fill()

    def fill(self):
        words, cat = self.key.Text.lower().split(), self.cat.Text
        lv = self.lv
        lv.BeginUpdate()
        lv.Items.Clear()
        n = 0
        for k, label, c, uid in order(self.items, self.fav):
            if cat not in (ALL, FAV, "") and c != cat or cat == FAV and k not in self.fav:
                continue
            if not all(w in (label + c).lower() for w in words):
                continue
            it = WF.ListViewItem(("★" if k in self.fav else "") + label.replace("：", "\n", 1))
            it.Tag = (k, uid)
            it.ToolTipText = "%s\n%s" % (c, label)
            if self.pic.get(k):
                it.ImageKey = k
            lv.Items.Add(it)
            n += 1
            if n >= 600:
                break
        lv.EndUpdate()
        self.info.Text = "显示 %d 个，双击放置%s" % (n, "（太多了，请搜索缩小范围）" if n >= 600 else "")

    def cur(self):
        return self.lv.SelectedItems[0].Tag if self.lv.SelectedItems.Count else None

    def star(self):
        c = self.cur()
        if c:
            if c[0] in self.fav:
                self.fav.remove(c[0])
            else:
                self.fav.append(c[0])
            rk_save("family-palette", self.fav)
            self.fill()

    def sym(self, uidoc):
        c = self.cur()
        s = uidoc.Document.GetElement(c[1]) if c else None
        if c and s is None:
            self.info.Text = "当前项目里没有这个类型，点「刷新」"
        return s

    def place(self, uidoc):
        s = self.sym(uidoc)
        if s is None:
            return
        if not s.IsActive:
            with RkTx(uidoc.Document, "激活族类型"):
                s.Activate()
        uidoc.PostRequestForElementTypePlacement(s)

    def same(self, uidoc):
        s = self.sym(uidoc)
        if s is not None:
            es = [e for e in DB.FilteredElementCollector(uidoc.Document).OfClass(DB.FamilyInstance) if e.GetTypeId() == s.Id]
            rk_select(uidoc, es)
            self.info.Text = "选中了 %d 个" % len(es)


def main():
    old = System.AppDomain.CurrentDomain.GetData(KEY)
    if old is not None:
        old.Activate()
        return
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    job = Job()
    p = Panel(job, UI.ExternalEvent.Create(job), revit.uidoc)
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
