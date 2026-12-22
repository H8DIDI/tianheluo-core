# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "项目用时\n统计"
__author__ = "tianheluo"
__doc__ = ("开一个小窗，自动记每个项目今天画了多久；离开超过 5 分钟不算。\n"
           "按天、按项目汇总，能导出 Excel 填工时表。\n"
           "只记在自己电脑上，不上传，也不记录你做了什么。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def project_of(title):
    """Revit 主窗口标题 → 项目名。例：Autodesk Revit 2024 - [办公楼.rvt - 楼层平面: 一层]"""
    m = _re.search(r"\[(.*)\]", title or "")
    s = m.group(1) if m else ""
    if not s and " - " in (title or ""):
        s = title.split(" - ", 1)[1]
    s = s.split(" - ")[0].strip()
    s = _re.sub(r"\.(rvt|rfa|rte)$", "", s, flags=_re.I)
    return "" if not s or s in ("主页", "主视图", "Home") else s


def hm(sec):
    return "%d:%02d" % (sec // 3600, sec % 3600 // 60)


def add(log, day, proj, sec):
    d = log.setdefault(day, {})
    d[proj] = d.get(proj, 0) + sec


def table(log, days):
    """近几天的合计：[(项目, 秒)] 多的在前。"""
    by = {}
    for d in days:
        for p, s in log.get(d, {}).items():
            by[p] = by.get(p, 0) + s
    return sorted(by.items(), key=lambda t: (-t[1], t[0]))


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
# @include _shared/xlsx_lite.py
clr.AddReference("WindowsBase")
import datetime
from System.Windows.Interop import ComponentDispatcher

TITLE = "项目用时统计"
KEY = "thl.panel.time-track"
STEP = 15
IDLE = 300


def main_title():
    me = System.Diagnostics.Process.GetCurrentProcess()
    me.Refresh()
    return me.MainWindowTitle or ""


def today():
    return datetime.date.today().strftime("%Y-%m-%d")


class Panel(object):
    def __init__(self):
        f = self.f = WF.Form()
        f.Text = TITLE
        f.Font = SD.Font("Microsoft YaHei UI", 9.0)
        f.FormBorderStyle = WF.FormBorderStyle.FixedToolWindow
        f.StartPosition = WF.FormStartPosition.Manual
        a = WF.Screen.PrimaryScreen.WorkingArea
        f.ClientSize = SD.Size(290, 190)
        f.Location = SD.Point(a.Right - 310, a.Bottom - 240)
        f.TopMost = True
        f.ShowInTaskbar = False
        self.head = ui_lbl(f, "", 10, 6, 270)
        self.rng = ui_combo(f, ["今天", "最近 7 天", "最近 30 天"], 10, 30, 120)
        lv = self.lv = WF.ListView()
        lv.View = WF.View.Details
        lv.HeaderStyle = getattr(WF.ColumnHeaderStyle, "None")
        lv.Location = SD.Point(10, 60)
        lv.Size = SD.Size(270, 90)
        lv.Columns.Add("", 180)
        lv.Columns.Add("", 64)
        f.Controls.Add(lv)
        ui_btn(f, "导出 Excel", 10, 156, 100, 28, self.export)
        ui_btn(f, "收起，后台继续记", 120, 156, 160, 28, f.Hide)
        self.rng.SelectedIndexChanged += lambda s, e: self.show()
        self.last = System.DateTime.MinValue
        ComponentDispatcher.ThreadPreprocessMessage += self.on_msg
        t = self.t = WF.Timer()
        t.Interval = STEP * 1000
        t.Tick += lambda s, e: self.tick()
        t.Start()
        f.FormClosing += self.closing
        self.show()

    def closing(self, s, e):
        if e.CloseReason == WF.CloseReason.UserClosing:      # 点 × 只是收起，记时不停
            e.Cancel = True
            self.f.Hide()

    def on_msg(self, msg, handled):
        """Revit 收到鼠标、键盘消息就算在用；切到别的软件时收不到，自然不计。"""
        m = getattr(msg, "Value", msg).message      # 引用参数会包一层
        if 0x100 <= m <= 0x105 or 0x200 <= m <= 0x20E:
            self.last = System.DateTime.Now

    def tick(self):
        try:
            busy = (System.DateTime.Now - self.last).TotalSeconds < IDLE
            p = project_of(main_title()) if busy else ""
            if p:
                log = rk_load("time-track", {})
                add(log, today(), p, STEP)
                rk_save("time-track", log)
            if self.f.Visible:
                self.show(p)
        except Exception:      # 记时失败不能打扰画图
            pass

    def show(self, cur=None):
        log = rk_load("time-track", {})
        n = [1, 7, 30][self.rng.SelectedIndex]
        d0 = datetime.date.today()
        rows = table(log, [(d0 - datetime.timedelta(days=i)).strftime("%Y-%m-%d") for i in range(n)])
        self.head.Text = "合计 %s%s" % (hm(sum(s for _, s in rows)), "    正在记：%s" % cur if cur else "")
        self.lv.Items.Clear()
        for p, s in rows:
            it = WF.ListViewItem(p)
            it.SubItems.Add(hm(s))
            self.lv.Items.Add(it)

    def export(self):
        log = rk_load("time-track", {})
        path = forms.save_file(file_ext="xlsx", default_name="项目用时.xlsx", title="保存到")
        if path:
            ds = sorted(log)
            xlsx_write(path, [("明细", [["日期", "项目", "小时"]] + [[d, p, round(s / 3600.0, 2)] for d in ds for p, s in sorted(log[d].items())], {"widths": [14, 50, 10]}),
                              ("按项目", [["项目", "小时"]] + [[p, round(s / 3600.0, 2)] for p, s in table(log, ds)], {"widths": [50, 10]})])
            forms.alert("已导出：\n%s" % path, title=TITLE)


def main():
    old = System.AppDomain.CurrentDomain.GetData(KEY)
    if old is not None:
        old.Show()
        old.Activate()
        return
    p = Panel()
    System.AppDomain.CurrentDomain.SetData(KEY, p.f)
    p.f.Tag = p
    if not globals().get("__thl_startup__"):
        p.f.Show()


if __name__ == "__main__":
    main()
