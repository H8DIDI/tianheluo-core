# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "快捷小操作"
__author__ = "tianheluo"
__doc__ = ("把常用但藏得深的小动作放在一起：黑白背景切换、打开项目所在文件夹、复制文件路径。\n"
           "还有把当前视图设成工作平面、关掉其他视图、看模型文件大小、把 Revit 截图放进剪贴板。\n"
           "点一下就做，不改模型内容。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def size_text(n):
    for u in ("B", "KB", "MB", "GB"):
        if n < 1024 or u == "GB":
            return "%.1f %s" % (n, u) if u != "B" else "%d B" % n
        n /= 1024.0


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
TITLE = "快捷小操作"


def path_of(doc):
    if doc.IsWorkshared:
        c = doc.GetWorksharingCentralModelPath()
        if c is not None and not doc.PathName:
            return DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(c)
    return doc.PathName


def do_bg():
    app = revit.uidoc.Application.Application
    c = app.BackgroundColor
    dark = c.Red + c.Green + c.Blue < 384
    v = 255 if dark else 0
    app.BackgroundColor = DB.Color(v, v, v)


def do_open():
    p = path_of(revit.doc)
    if not p or not os.path.exists(p):
        forms.alert("这个文件还没有保存过，或是云端模型，本机没有对应的文件夹。", title=TITLE)
        return
    System.Diagnostics.Process.Start("explorer.exe", '/select,"%s"' % p)


def do_info():
    doc = revit.doc
    p = path_of(doc)
    out = ["文件：%s" % (p or "（没有保存过）")]
    if p and os.path.exists(p):
        out.append("大小：%s" % size_text(os.path.getsize(p)))
        WF.Clipboard.SetText(p)
        out.append("路径已复制到剪贴板。")
    if doc.IsWorkshared:
        c = doc.GetWorksharingCentralModelPath()
        if c is not None:
            out.append("中心文件：%s" % DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(c))
    forms.alert("\n".join(out), title=TITLE)


def do_plane():
    doc = revit.doc
    v = doc.ActiveView
    if isinstance(v, (DB.ViewSheet, DB.ViewSchedule)):
        forms.alert("请在模型视图里用。", title=TITLE)
        return
    o = v.Origin
    if isinstance(v, DB.View3D):
        o = v.GetOrientation().EyePosition
        es = rk_sel(revit.uidoc)
        bb = es[0].get_BoundingBox(None) if es else None
        if bb is not None:      # 选了构件就让工作平面过它的中心，不然离模型太远
            o = (bb.Min + bb.Max).Multiply(0.5)
    with RkTx(doc, "工作平面 = 当前视图平面"):
        v.SketchPlane = DB.SketchPlane.Create(doc, DB.Plane.CreateByNormalAndOrigin(v.ViewDirection, o))
    forms.alert("工作平面已经设成平行于屏幕。三维视图里先选中一个构件再用，平面会经过它。", title=TITLE)


def do_close():
    uidoc = revit.uidoc
    n = 0
    for u in uidoc.GetOpenUIViews():
        if u.ViewId != uidoc.ActiveView.Id:
            u.Close()
            n += 1
    if not n:
        forms.alert("没有别的视图开着。", title=TITLE)


def do_shot():
    r = revit.uidoc.Application.MainWindowExtents
    w, h = r.Right - r.Left, r.Bottom - r.Top
    b = SD.Bitmap(w, h)
    g = SD.Graphics.FromImage(b)
    WF.Application.DoEvents()
    System.Threading.Thread.Sleep(300)      # 等菜单窗口消失
    g.CopyFromScreen(r.Left, r.Top, 0, 0, SD.Size(w, h))
    WF.Clipboard.SetImage(b)
    g.Dispose()
    forms.alert("Revit 窗口截图已放进剪贴板，可直接粘贴到微信、Word。", title=TITLE)


def main():
    rk_menu(TITLE, [("黑白背景切换", do_bg), ("打开项目所在文件夹", do_open), ("文件大小和路径（复制路径）", do_info), ("工作平面设成平行于屏幕", do_plane), ("关掉其他视图", do_close), ("Revit 窗口截图到剪贴板", do_shot)])


if __name__ == "__main__":
    main()
