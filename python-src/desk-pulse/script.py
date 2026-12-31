# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "工位操\n久坐提醒"
__author__ = "tianheluo"
__doc__ = ("画图久坐提醒：喝水、护眼、肩颈、起身走走、提肛，到点在屏幕右下角弹出一张带步骤和倒计时的小卡片。\n"
           "开着一个小面板就行，各项可单独开关、改间隔；午休时段不打扰，今日完成次数自动统计。\n"
           "只读：不碰模型，不联网。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
# id: (名称, 默认间隔分钟, 一句话)
REMINDERS = [
    ("water", "喝水", 45, "起身倒杯水，慢慢喝几口"),
    ("eyes", "护眼", 20, "看 6 米外的远处 20 秒"),
    ("neck", "肩颈", 60, "跟着做一组肩颈放松"),
    ("walk", "起身", 50, "站起来走两分钟"),
    ("kegel", "提肛", 90, "坐着就能做，没人看得出来"),
]


def default_settings():
    return {"items": dict((r[0], {"on": True, "every": r[2]}) for r in REMINDERS),
            "quiet": "12:00-13:30", "paused": False}


def steps_for(rid):
    """返回 [(动作说明, 秒数)]，卡片按顺序倒计时。"""
    if rid == "water":
        return [("起身倒杯水，慢慢喝几口（150–200 ml）", 30)]
    if rid == "eyes":
        return [("眼睛离开屏幕，看向窗外或 6 米外的远处", 20), ("用力闭眼 2 秒再睁开，重复几次", 10)]
    if rid == "neck":
        return [("慢慢低头，下巴找锁骨", 6), ("慢慢抬头，看天花板", 6), ("头向左歪，右肩下沉", 8),
                ("头向右歪，左肩下沉", 8), ("双肩向上耸起，停住", 4), ("放松落下，肩膀向后绕圈", 8)]
    if rid == "walk":
        return [("站起来，离开座位走一走（去接水、看看窗外都行）", 120)]
    if rid == "kegel":
        out = []
        for i in range(10):
            out.append(("第 %d/10 组：收紧（像憋住小便那样）" % (i + 1), 3))
            out.append(("第 %d/10 组：放松" % (i + 1), 3))
        return out
    return [("休息一下", 20)]


def parse_quiet(text):
    """'12:00-13:30, 18:00-18:30' → [(720, 810), (1080, 1110)]；写错的段落忽略。"""
    out = []
    for part in (text or "").replace("，", ",").split(","):
        part = part.strip().replace("：", ":").replace("~", "-").replace("—", "-")
        if "-" not in part:
            continue
        a, b = part.split("-", 1)
        try:
            ha, ma = [int(x) for x in a.strip().split(":")]
            hb, mb = [int(x) for x in b.strip().split(":")]
        except ValueError:
            continue
        if 0 <= ha < 24 and 0 <= hb < 24 and 0 <= ma < 60 and 0 <= mb < 60:
            out.append((ha * 60 + ma, hb * 60 + mb))
    return out


def in_quiet(minute_of_day, ranges):
    for a, b in ranges:
        if a <= b and a <= minute_of_day < b:
            return True
        if a > b and (minute_of_day >= a or minute_of_day < b):   # 跨午夜
            return True
    return False


def due_ids(last, settings, now):
    """last: {id: 上次提醒/完成的时间戳}；返回到点的 id 列表（按 REMINDERS 顺序）。"""
    out = []
    for r in REMINDERS:
        it = settings["items"].get(r[0]) or {}
        if not it.get("on"):
            continue
        every = max(1, int(it.get("every") or r[2]))
        if now - last.get(r[0], now) >= every * 60:
            out.append(r[0])
    return out


def streak_days(stats, today):
    """到今天为止连续几天完成过提醒；今天还没做就从昨天算起。"""
    import datetime
    day = today if stats.get(today.isoformat()) else today - datetime.timedelta(days=1)
    n = 0
    while stats.get(day.isoformat()):
        n, day = n + 1, day - datetime.timedelta(days=1)
    return n


def mmss(sec):
    sec = max(0, int(sec))
    return "%d:%02d" % (sec // 60, sec % 60)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
import time
import datetime
import System
from System.Windows import SystemParameters
from System.Windows.Threading import DispatcherTimer
from System.Windows.Controls import CheckBox, TextBox, TextBlock, Grid, ColumnDefinition, RowDefinition
from pyrevit import forms

# @include _shared/thl_panel.py

KEY = "desk-pulse"
NAMES = dict((r[0], r[1]) for r in REMINDERS)

PANEL_XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="工位操 · 久坐提醒" Width="330" SizeToContent="Height" ResizeMode="CanMinimize"
        Background="#FFFFFF" Foreground="#1D232B" FontSize="13" ShowInTaskbar="False">
  <StackPanel Margin="14">
    <TextBlock Text="到点在右下角弹卡片，跟着做完点「完成」。点 × 只是收起来，照样计时提醒；再点一次插件就打开。" Foreground="#5F6B7A" Margin="0,0,0,8" TextWrapping="Wrap"/>
    <Grid x:Name="rows"/>
    <StackPanel Orientation="Horizontal" Margin="0,10,0,0">
      <TextBlock Text="不打扰时段" VerticalAlignment="Center" Width="80"/>
      <TextBox x:Name="quiet" Width="200" Background="#F5F7FA" Foreground="#1D232B" BorderBrush="#D8DDE5"/>
    </StackPanel>
    <TextBlock x:Name="today" Margin="0,10,0,0" Foreground="#006EDC" TextWrapping="Wrap"/>
    <StackPanel Orientation="Horizontal" Margin="0,10,0,0" HorizontalAlignment="Right">
      <Button x:Name="btn_quit" Content="退出提醒" Padding="10,4" Margin="0,0,8,0" Foreground="#D9650A"/>
      <Button x:Name="btn_now" Content="现在来一组肩颈" Padding="10,4" Margin="0,0,8,0"/>
      <Button x:Name="btn_pause" Content="暂停全部" Padding="10,4"/>
    </StackPanel>
    <TextBlock x:Name="status" Margin="0,8,0,0" Foreground="#D9650A" TextWrapping="Wrap"/>
  </StackPanel>
</Window>"""

TOAST_XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Width="320" SizeToContent="Height" WindowStyle="None" ResizeMode="NoResize" ShowInTaskbar="False"
        Topmost="True" ShowActivated="False" Background="#F5F7FA" Foreground="#1D232B" FontSize="13"
        BorderBrush="#006EDC" BorderThickness="0,3,0,0">
  <StackPanel Margin="16,12">
    <TextBlock x:Name="title" FontSize="16" FontWeight="Bold"/>
    <TextBlock x:Name="step" Margin="0,10,0,4" TextWrapping="Wrap" FontSize="14"/>
    <TextBlock x:Name="count" FontSize="28" Foreground="#006EDC" HorizontalAlignment="Center"/>
    <ProgressBar x:Name="bar" Height="4" Margin="0,6,0,10" Foreground="#006EDC" Background="#D8DDE5" BorderThickness="0"/>
    <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
      <Button x:Name="btn_done" Content="完成" Padding="12,3" Margin="0,0,6,0"/>
      <Button x:Name="btn_snooze" Content="5 分钟后" Padding="12,3" Margin="0,0,6,0"/>
      <Button x:Name="btn_skip" Content="跳过" Padding="12,3"/>
    </StackPanel>
  </StackPanel>
</Window>"""


class Toast(forms.WPFWindow):
    def __init__(self, rid, on_close, on_error):
        forms.WPFWindow.__init__(self, TOAST_XAML, literal_string=True, handle_esc=False)
        self.rid, self.on_close, self.on_error = rid, on_close, on_error
        self.steps = steps_for(rid)
        self.total = sum(s[1] for s in self.steps)
        self.i, self.left, self.elapsed = 0, self.steps[0][1], 0
        self.title.Text = "该%s了 · %s" % (NAMES.get(rid, ""), dict((r[0], r[3]) for r in REMINDERS).get(rid, ""))
        self.bar.Maximum = self.total
        self.btn_done.Click += panel_safe(lambda s, e: self.finish("done"), on_error)
        self.btn_snooze.Click += panel_safe(lambda s, e: self.finish("snooze"), on_error)
        self.btn_skip.Click += panel_safe(lambda s, e: self.finish("skip"), on_error)
        self.MouseLeftButtonDown += panel_safe(lambda s, e: self.DragMove(), on_error)
        self.timer = DispatcherTimer()
        self.timer.Interval = System.TimeSpan.FromSeconds(1)
        self.timer.Tick += panel_safe(self.tick, on_error)
        self.closed_once = False
        self.Loaded += panel_safe(self.place, on_error)
        self.render()

    def place(self, s=None, e=None):
        wa = SystemParameters.WorkArea
        self.Left = wa.Right - self.ActualWidth - 12
        self.Top = wa.Bottom - self.ActualHeight - 12

    def render(self):
        self.step.Text = self.steps[self.i][0]
        self.count.Text = mmss(self.left)
        self.bar.Value = self.elapsed

    def tick(self, s, e):
        self.left -= 1
        self.elapsed += 1
        if self.left <= 0:
            if self.i + 1 < len(self.steps):
                self.i += 1
                self.left = self.steps[self.i][1]
            else:
                self.step.Text = "做完了，点「完成」记一次。"
                self.count.Text = "✓"
                self.bar.Value = self.total
                self.timer.Stop()
                return
        self.render()

    def start(self):
        self.Show()
        self.timer.Start()

    def finish(self, how):
        if self.closed_once:
            return
        self.closed_once = True
        self.timer.Stop()
        self.Close()
        self.on_close(self.rid, how)


class Panel(forms.WPFWindow):
    def __init__(self):
        forms.WPFWindow.__init__(self, PANEL_XAML, literal_string=True, handle_esc=False)
        self.cfg = panel_load(KEY + "-settings", None) or default_settings()
        base = default_settings()
        for k, v in base["items"].items():
            self.cfg["items"].setdefault(k, v)
        self.stats = panel_load(KEY + "-stats", {})
        now = time.time()
        self.last = dict((r[0], now) for r in REMINDERS)
        self.snooze = {}
        self.queue, self.toast = [], None
        self.boxes, self.left_labels = {}, {}
        self.build_rows()
        self.quiet.Text = self.cfg.get("quiet", "")
        self.quiet.LostFocus += panel_safe(self.save_quiet, self.err)
        self.btn_pause.Click += panel_safe(self.toggle_pause, self.err)
        self.btn_now.Click += panel_safe(lambda s, e: self.fire("neck"), self.err)
        self.timer = DispatcherTimer()
        self.timer.Interval = System.TimeSpan.FromSeconds(1)
        self.timer.Tick += panel_safe(self.tick, self.err)
        self.quitting = False
        self.btn_quit.Click += panel_safe(self.quit, self.err)
        self.Closing += panel_safe(self.on_closing, None)      # 点 × 只收起，计时不停
        self.Closed += panel_safe(lambda s, e: self.timer.Stop(), None)
        self.refresh_pause()
        self.refresh_today()
        self.timer.Start()

    def err(self, ex):
        self.status.Text = "出错了：%s" % ex

    def on_closing(self, s, e):
        if not self.quitting:
            e.Cancel = True
            self.Hide()

    def quit(self, s, e):
        self.quitting = True
        self.Close()

    def build_rows(self):
        g = self.rows
        for w in (70, 60, 50, 1):
            cd = ColumnDefinition()
            cd.Width = System.Windows.GridLength(w, System.Windows.GridUnitType.Star if w == 1 else System.Windows.GridUnitType.Pixel)
            g.ColumnDefinitions.Add(cd)
        for i, r in enumerate(REMINDERS):
            rid = r[0]
            g.RowDefinitions.Add(RowDefinition())
            it = self.cfg["items"][rid]
            cb = CheckBox()
            cb.Content = r[1]
            cb.IsChecked = bool(it.get("on"))
            cb.Foreground = self.Foreground
            cb.Margin = System.Windows.Thickness(0, 4, 0, 4)
            cb.Click += panel_safe(self.make_toggle(rid, cb), self.err)
            tb = TextBox()
            tb.Text = str(it.get("every", r[2]))
            tb.Width = 44
            tb.Margin = System.Windows.Thickness(0, 3, 4, 3)
            tb.Background = self.quiet.Background
            tb.Foreground = self.Foreground
            tb.LostFocus += panel_safe(self.make_every(rid, tb), self.err)
            unit = TextBlock()
            unit.Text = "分钟一次"
            unit.VerticalAlignment = System.Windows.VerticalAlignment.Center
            unit.Foreground = System.Windows.Media.Brushes.Gray
            left = TextBlock()
            left.VerticalAlignment = System.Windows.VerticalAlignment.Center
            left.HorizontalAlignment = System.Windows.HorizontalAlignment.Right
            for col, el in enumerate((cb, tb, unit, left)):
                Grid.SetRow(el, i)
                Grid.SetColumn(el, col)
                g.Children.Add(el)
            self.boxes[rid] = tb
            self.left_labels[rid] = left

    def make_toggle(self, rid, cb):
        def f(s, e):
            self.cfg["items"][rid]["on"] = bool(cb.IsChecked)
            self.last[rid] = time.time()
            panel_save(KEY + "-settings", self.cfg)
        return f

    def make_every(self, rid, tb):
        def f(s, e):
            try:
                v = max(1, min(600, int(tb.Text.strip())))
            except ValueError:
                v = self.cfg["items"][rid]["every"]
            tb.Text = str(v)
            self.cfg["items"][rid]["every"] = v
            panel_save(KEY + "-settings", self.cfg)
        return f

    def save_quiet(self, s, e):
        self.cfg["quiet"] = self.quiet.Text.strip()
        n = len(parse_quiet(self.cfg["quiet"]))
        self.status.Text = "" if n or not self.cfg["quiet"] else "不打扰时段格式：12:00-13:30，多段用逗号隔开"
        panel_save(KEY + "-settings", self.cfg)

    def toggle_pause(self, s, e):
        self.cfg["paused"] = not self.cfg.get("paused")
        if not self.cfg["paused"]:
            now = time.time()
            for k in self.last:
                self.last[k] = now
        panel_save(KEY + "-settings", self.cfg)
        self.refresh_pause()

    def refresh_pause(self):
        self.btn_pause.Content = "继续提醒" if self.cfg.get("paused") else "暂停全部"

    def today_key(self):
        return datetime.date.today().isoformat()

    def refresh_today(self):
        d = self.stats.get(self.today_key(), {})
        parts = ["%s %d" % (NAMES[k], d[k]) for k in NAMES if d.get(k)]
        n = streak_days(self.stats, datetime.date.today())
        self.today.Text = "今天完成：" + ("、".join(parts) if parts else "还没有，加油") + (("\n已经连续打卡 %d 天" % n) if n >= 2 else "")

    def tick(self, s, e):
        now = time.time()
        quiet = in_quiet(datetime.datetime.now().hour * 60 + datetime.datetime.now().minute, parse_quiet(self.cfg.get("quiet")))
        for r in REMINDERS:
            rid = r[0]
            it = self.cfg["items"][rid]
            lab = self.left_labels[rid]
            if not it.get("on"):
                lab.Text = "关"
                continue
            if self.cfg.get("paused"):
                lab.Text = "暂停"
                continue
            lab.Text = mmss(int(it.get("every", r[2])) * 60 - (now - self.last[rid]))
        if self.cfg.get("paused"):
            return
        if quiet:
            for k in self.last:
                self.last[k] = now
            return
        for rid in due_ids(self.last, self.cfg, now):
            self.last[rid] = now
            if rid not in self.queue:
                self.queue.append(rid)
        if self.toast is None and self.queue:
            self.fire(self.queue.pop(0))

    def fire(self, rid):
        if self.toast is not None:
            if rid not in self.queue:
                self.queue.append(rid)
            return
        self.toast = Toast(rid, self.toast_closed, self.err)
        self.toast.start()

    def toast_closed(self, rid, how):
        self.toast = None
        now = time.time()
        if how == "snooze":
            self.last[rid] = now - max(0, int(self.cfg["items"][rid].get("every", 30)) * 60 - 300)
        else:
            self.last[rid] = now
        if how == "done":
            d = self.stats.setdefault(self.today_key(), {})
            d[rid] = d.get(rid, 0) + 1
            for k in sorted(self.stats.keys())[:-30]:   # 只留最近 30 天
                del self.stats[k]
            panel_save(KEY + "-stats", self.stats)
            self.refresh_today()


def main():
    if panel_existing(KEY):
        return
    w = Panel()
    panel_owner(w)
    panel_register(KEY, w)
    w.Show()


if __name__ == "__main__":
    main()
