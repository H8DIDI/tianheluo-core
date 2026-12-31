# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "毒舌待办"
__author__ = "tianheluo"
__doc__ = ("贴在 Revit 角落的小待办清单，每条带截止日期：还剩几天 / 今天到期 / 逾期几天一眼看清，逾期天数记成「拖延债」。\n"
           "旁边有个角色看着你：「毒舌监理」会吐槽，「温柔前辈」会夸奖，也可以静音；7 天没动的事项会问你还做不做。\n"
           "只读：不碰模型，不联网；清单存在本机 %APPDATA%\\Tianheluo\\data。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import datetime

STALE_DAYS = 7

LINES = {
    "毒舌监理": {
        "add": ["又加一条？上一条做完了吗。", "写下来就算开始了？行吧，记账了。", "截止日期写这么近，挺有自信。"],
        "done": ["哟，居然做完了。", "这条我收了，下一条别拖。", "早这样不就好了。"],
        "all_done": ["清单清空了，今天可以准点下班。", "全做完了？我去复核一下。"],
        "overdue": ["逾期 {n} 天了，这图是打算留着过年吗。", "拖延债 {n} 天，利息我先不算。"],
        "idle": ["还有 {n} 条没做，Revit 开着不是为了好看的。", "剩 {n} 条。我就看着，不说话。"],
        "stale": ["「{t}」放了一周没动，还做不做？", "「{t}」在清单里落灰了。"],
        "hello": ["开工。今天打算拖哪条？", "来了？先把清单看一眼。"],
    },
    "温柔前辈": {
        "add": ["记下来了，慢慢来。", "好的，这条我帮你盯着。", "拆小一点会更好开始哦。"],
        "done": ["做得好！", "又完成一条，辛苦啦。", "稳稳的，继续保持。"],
        "all_done": ["全部完成了，今天真棒，早点休息。", "清单空了，奖励自己一杯奶茶吧。"],
        "overdue": ["有 {n} 天的逾期，没关系，先挑最小的一条做。", "逾期 {n} 天了，要不要改一下截止日期？"],
        "idle": ["还有 {n} 条，先做一条最简单的吧。", "剩 {n} 条，喝口水再继续。"],
        "stale": ["「{t}」一周没动了，还需要它吗？", "「{t}」要不要拆成小步骤？"],
        "hello": ["早呀，今天也一起加油。", "来啦，先看看今天要做什么。"],
    },
}
PERSONAS = list(LINES.keys()) + ["静音"]


def parse_day(s):
    return datetime.datetime.strptime(s, "%Y-%m-%d").date()


def due_status(due, today):
    """→ (文字, 级别)  级别：ok / today / late"""
    d = (parse_day(due) - today).days
    if d > 1:
        return ("剩 %d 天" % d, "ok")
    if d == 1:
        return ("明天到期", "ok")
    if d == 0:
        return ("今天到期", "today")
    return ("逾期 %d 天" % (-d), "late")


def debt_days(tasks, today):
    """所有未完成事项的逾期天数之和。"""
    n = 0
    for t in tasks:
        if not t.get("done"):
            n += max(0, (today - parse_day(t["due"])).days)
    return n


def done_today(tasks, today):
    return len([t for t in tasks if t.get("done") and t.get("touched") == today.isoformat()])


def stale_tasks(tasks, today):
    return [t for t in tasks if not t.get("done") and not t.get("void")
            and (today - parse_day(t.get("touched") or t["due"])).days >= STALE_DAYS]


def quick_due(label, today):
    """今天/明天/本周五/下周一 → 日期字符串。"""
    if label == "明天":
        d = today + datetime.timedelta(days=1)
    elif label == "周五":
        d = today + datetime.timedelta(days=(4 - today.weekday()) % 7)
    elif label == "下周一":
        d = today + datetime.timedelta(days=7 - today.weekday())
    else:
        d = today
    return d.isoformat()


def pick_line(persona, event, seed, **kw):
    if persona not in LINES:
        return ""
    pool = LINES[persona].get(event) or [""]
    return pool[seed % len(pool)].format(**kw)


def sort_key(t):
    return (bool(t.get("done")), t["due"], t.get("created", ""))


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
import random
import System
from System.Windows import Thickness, Visibility, SystemParameters
from System.Windows.Media import SolidColorBrush, Color, Brushes
from System.Windows.Controls import StackPanel, CheckBox, TextBlock, Button, DockPanel, Orientation, Dock
from System.Windows.Threading import DispatcherTimer
from pyrevit import forms

# @include _shared/thl_panel.py

KEY = "task-hud"

XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Width="300" SizeToContent="Height" WindowStyle="None" AllowsTransparency="True" Background="Transparent"
        ResizeMode="NoResize" ShowInTaskbar="False" FontSize="13">
  <Border Background="#F7FFFFFF" CornerRadius="10" Padding="12,8" BorderBrush="#D8DDE5" BorderThickness="1">
    <StackPanel>
      <DockPanel x:Name="header" Background="Transparent">
        <Button x:Name="btn_close" DockPanel.Dock="Right" Content="✕" Width="22" Background="Transparent" Foreground="#5F6B7A" BorderThickness="0"/>
        <Button x:Name="btn_fold" DockPanel.Dock="Right" Content="—" Width="22" Background="Transparent" Foreground="#5F6B7A" BorderThickness="0"/>
        <TextBlock x:Name="head" Foreground="#1D232B" FontWeight="Bold" VerticalAlignment="Center"/>
      </DockPanel>
      <StackPanel x:Name="body">
        <Border Background="#F5F7FA" CornerRadius="8" Padding="8,6" Margin="0,8,0,8">
          <DockPanel>
            <TextBlock x:Name="avatar" DockPanel.Dock="Left" FontSize="22" Margin="0,0,8,0" VerticalAlignment="Center"/>
            <TextBlock x:Name="line" Foreground="#1D232B" TextWrapping="Wrap" VerticalAlignment="Center"/>
          </DockPanel>
        </Border>
        <StackPanel x:Name="list"/>
        <StackPanel x:Name="stale_box" Visibility="Collapsed" Margin="0,6,0,0">
          <TextBlock x:Name="stale_text" Foreground="#D9650A" TextWrapping="Wrap"/>
          <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,4,0,0">
            <Button x:Name="btn_keep" Content="继续做" Padding="8,2" Margin="0,0,6,0"/>
            <Button x:Name="btn_void" Content="作废" Padding="8,2"/>
          </StackPanel>
        </StackPanel>
        <DockPanel Margin="0,8,0,0">
          <ComboBox x:Name="due_pick" DockPanel.Dock="Right" Width="70" Margin="6,0,0,0"/>
          <TextBox x:Name="input" Background="#F5F7FA" Foreground="#1D232B" BorderBrush="#D8DDE5" Padding="4,2"/>
        </DockPanel>
        <DockPanel Margin="0,6,0,0">
          <ComboBox x:Name="persona" DockPanel.Dock="Right" Width="90"/>
          <TextBlock x:Name="debt" Foreground="#5F6B7A" VerticalAlignment="Center"/>
        </DockPanel>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>"""

LEVEL_COLOR = {"ok": "#5F6B7A", "today": "#006EDC", "late": "#D9650A"}
AVATAR = {"毒舌监理": "😼", "温柔前辈": "😊", "静音": "📝"}


def brush(hexstr):
    c = System.Windows.Media.ColorConverter.ConvertFromString(hexstr)
    return SolidColorBrush(c)


class Hud(forms.WPFWindow):
    def __init__(self):
        forms.WPFWindow.__init__(self, XAML, literal_string=True, handle_esc=False)
        self.data = panel_load(KEY, {"tasks": [], "persona": "毒舌监理", "pos": None, "folded": False})
        self.data.setdefault("tasks", [])
        self.rnd = random.Random()
        wa = SystemParameters.WorkArea
        pos = self.data.get("pos")
        if pos and wa.Left - 50 <= pos[0] <= wa.Right - 50 and wa.Top - 50 <= pos[1] <= wa.Bottom - 50:
            self.Left, self.Top = pos[0], pos[1]
        else:
            self.Left, self.Top = wa.Right - 320, wa.Top + 120
        for x in ["今天", "明天", "周五", "下周一"]:
            self.due_pick.Items.Add(x)
        self.due_pick.SelectedIndex = 0
        for p in PERSONAS:
            self.persona.Items.Add(p)
        self.persona.SelectedItem = self.data.get("persona") if self.data.get("persona") in PERSONAS else PERSONAS[0]
        self.persona.SelectionChanged += panel_safe(self.on_persona, self.err)
        self.input.KeyDown += panel_safe(self.on_key, self.err)
        self.header.MouseLeftButtonDown += panel_safe(lambda s, e: self.DragMove(), None)
        self.LocationChanged += panel_safe(self.remember_pos, None)
        self.btn_close.Click += panel_safe(lambda s, e: self.Close(), None)
        self.btn_fold.Click += panel_safe(self.toggle_fold, self.err)
        self.btn_keep.Click += panel_safe(lambda s, e: self.answer_stale(False), self.err)
        self.btn_void.Click += panel_safe(lambda s, e: self.answer_stale(True), self.err)
        self.stale_cur = None
        self.timer = DispatcherTimer()
        self.timer.Interval = System.TimeSpan.FromMinutes(20)
        self.timer.Tick += panel_safe(self.nag, self.err)
        self.Closed += panel_safe(self.on_closed, None)
        self.apply_fold()
        self.refresh()
        self.say("hello")
        self.check_stale()
        self.timer.Start()

    # ---- 基本 ----
    def err(self, ex):
        self.line.Text = "出错了：%s" % ex

    def today(self):
        return datetime.date.today()

    def save(self):
        panel_save(KEY, self.data)

    def live(self):
        return [t for t in self.data["tasks"] if not t.get("void")]

    def say(self, event, **kw):
        p = self.data.get("persona") or PERSONAS[0]
        self.avatar.Text = AVATAR.get(p, "")
        txt = pick_line(p, event, self.rnd.randint(0, 99), **kw)
        if txt:
            self.line.Text = txt
        elif p == "静音":
            self.line.Text = ""

    def remember_pos(self, s, e):
        self.data["pos"] = [self.Left, self.Top]

    def on_closed(self, s, e):
        self.timer.Stop()
        self.save()

    def on_persona(self, s, e):
        self.data["persona"] = str(self.persona.SelectedItem)
        self.save()
        self.say("hello")

    def toggle_fold(self, s, e):
        self.data["folded"] = not self.data.get("folded")
        self.apply_fold()
        self.save()

    def apply_fold(self):
        self.body.Visibility = Visibility.Collapsed if self.data.get("folded") else Visibility.Visible
        self.btn_fold.Content = "▢" if self.data.get("folded") else "—"

    # ---- 清单 ----
    def refresh(self):
        today = self.today()
        tasks = sorted(self.live(), key=sort_key)
        self.list.Children.Clear()
        open_n = 0
        for t in tasks:
            row = DockPanel()
            row.Margin = Thickness(0, 2, 0, 2)
            rm = Button()
            rm.Content = "✕"
            rm.Width = 20
            rm.Background = Brushes.Transparent
            rm.BorderThickness = Thickness(0)
            rm.Foreground = brush("#5F6B7A")
            rm.ToolTip = "删除"
            rm.Click += panel_safe(self.make_remove(t), self.err)
            DockPanel.SetDock(rm, Dock.Right)
            row.Children.Add(rm)
            st = TextBlock()
            st.Margin = Thickness(6, 0, 4, 0)
            st.VerticalAlignment = System.Windows.VerticalAlignment.Center
            if t.get("done"):
                st.Text = "已完成"
                st.Foreground = brush("#5F6B7A")
            else:
                open_n += 1
                txt, lv = due_status(t["due"], today)
                st.Text = txt
                st.Foreground = brush(LEVEL_COLOR[lv])
            DockPanel.SetDock(st, Dock.Right)
            row.Children.Add(st)
            cb = CheckBox()
            cb.IsChecked = bool(t.get("done"))
            cb.Foreground = brush("#5F6B7A" if t.get("done") else "#1D232B")
            tb = TextBlock()
            tb.Text = t["text"]
            tb.TextWrapping = System.Windows.TextWrapping.Wrap
            if t.get("done"):
                tb.TextDecorations = System.Windows.TextDecorations.Strikethrough
            cb.Content = tb
            cb.Click += panel_safe(self.make_check(t, cb), self.err)
            row.Children.Add(cb)
            self.list.Children.Add(row)
        if not tasks:
            empty = TextBlock()
            empty.Text = "清单是空的。在下面输入事项，回车添加。"
            empty.Foreground = brush("#5F6B7A")
            empty.TextWrapping = System.Windows.TextWrapping.Wrap
            self.list.Children.Add(empty)
        d = debt_days(self.live(), today)
        n = done_today(self.data["tasks"], today)
        self.debt.Text = (("拖延债 %d 天" % d) if d else "没有拖延债") + ((" · 今天做完 %d 件" % n) if n else "")
        self.debt.Foreground = brush("#D9650A" if d else "#006EDC")
        self.head.Text = "待办 %d 条" % open_n if open_n else "待办 · 全部完成"

    def on_key(self, s, e):
        if e.Key != System.Windows.Input.Key.Enter:
            return
        text = self.input.Text.strip()
        if not text:
            return
        today = self.today()
        due = quick_due(str(self.due_pick.SelectedItem), today)
        self.data["tasks"].append({"text": text[:120], "due": due, "created": today.isoformat(),
                                   "touched": today.isoformat(), "done": False})
        self.input.Text = ""
        self.save()
        self.refresh()
        self.say("add")

    def make_check(self, t, cb):
        def f(s, e):
            t["done"] = bool(cb.IsChecked)
            t["touched"] = self.today().isoformat()
            self.save()
            self.refresh()
            if t["done"]:
                if not [x for x in self.live() if not x.get("done")]:
                    self.say("all_done")
                else:
                    self.say("done")
        return f

    def make_remove(self, t):
        def f(s, e):
            if t in self.data["tasks"]:
                self.data["tasks"].remove(t)
            self.save()
            self.refresh()
        return f

    # ---- 角色定时念叨、久未处理 ----
    def nag(self, s, e):
        today = self.today()
        self.refresh()
        d = debt_days(self.live(), today)
        open_n = len([t for t in self.live() if not t.get("done")])
        if d:
            self.say("overdue", n=d)
        elif open_n:
            self.say("idle", n=open_n)
        self.check_stale()
        # 完成超过 3 天的事项自动清走，清单保持清爽
        self.data["tasks"] = [t for t in self.data["tasks"] if not (
            (t.get("done") or t.get("void")) and (today - parse_day(t.get("touched") or t["due"])).days > 3)]
        self.save()

    def check_stale(self):
        st = stale_tasks(self.live(), self.today())
        if not st:
            self.stale_box.Visibility = Visibility.Collapsed
            self.stale_cur = None
            return
        self.stale_cur = st[0]
        self.stale_text.Text = pick_line("温柔前辈" if self.data.get("persona") == "静音" else self.data.get("persona"),
                                         "stale", 0, t=st[0]["text"][:30])
        self.stale_box.Visibility = Visibility.Visible

    def answer_stale(self, void):
        t = self.stale_cur
        if t is not None:
            t["touched"] = self.today().isoformat()
            if void:
                t["void"] = True
            self.save()
        self.refresh()
        self.check_stale()


def main():
    if panel_existing(KEY):
        return
    w = Hud()
    panel_owner(w)
    panel_register(KEY, w)
    w.Show()


if __name__ == "__main__":
    main()
