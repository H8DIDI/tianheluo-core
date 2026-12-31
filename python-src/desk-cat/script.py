# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "工位小羊"
__author__ = "tianheluo"
__doc__ = ("在 Revit 窗口上养一只圆滚滚的小羊：你敲键盘它拍左爪，点鼠标它拍右爪，眼睛跟着鼠标转。\n"
           "统计今天在 Revit 里敲了多少键、点了多少下；半小时没动静它会睡着，按住可拖到任意位置，右键菜单可关闭。\n"
           "只读：不碰模型，不联网；只在 Revit 里有效，不监听别的软件。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math

SLEEP_AFTER = 30 * 60      # 秒，没有任何输入就睡着
MILESTONES = [100, 500, 1000, 2000, 5000, 10000, 20000, 50000]


def pupil_offset(cx, cy, mx, my, r=3.0):
    """眼睛中心 (cx,cy)，鼠标 (mx,my) → 瞳孔偏移 (dx,dy)，最多 r。"""
    dx, dy = mx - cx, my - cy
    d = math.hypot(dx, dy)
    if d < 1e-9:
        return (0.0, 0.0)
    k = min(r, d / 40.0) / d
    return (dx * k, dy * k)


def edges(prev, cur):
    """按键/按钮集合的上一帧和这一帧 → 新按下的个数（按住不放只算一次）。"""
    return len(set(cur) - set(prev))


def mood(keys, clicks, idle_sec):
    if idle_sec >= SLEEP_AFTER:
        return "sleep"
    total = keys + clicks
    if total >= 5000:
        return "fire"
    return "awake"


def combo(count, last_at, now, n, gap=1.5):
    """连续敲击数：两次敲击间隔超过 gap 秒就从头数。"""
    return (count if now - last_at <= gap else 0) + n


def combo_line(before, after):
    for m, text in ((200, "连击 200！键盘冒烟了"), (100, "连击 100！手速惊人"), (50, "连击 50！")):
        if before < m <= after:
            return text
    return ""


PET_LINES = ["咩～", "再摸一下嘛", "毛很软吧", "别摸了，快画图", "咩？收工了吗"]
SIZES = (("小", 0.75), ("中", 1.0), ("大", 1.35))


def milestone_hit(before, after):
    """计数从 before 涨到 after，跨过了哪个里程碑（没有返回 None）。"""
    for m in MILESTONES:
        if before < m <= after:
            return m
    return None


def bubble_for(m):
    if m is None:
        return ""
    if m >= 10000:
        return "今天敲了 %d 下，这图该出完了吧" % m
    if m >= 2000:
        return "%d 下了，喝口水？" % m
    return "%d 下！" % m


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
clr.AddReference("System.Windows.Forms")
import time
import datetime
import System
from System.Windows.Threading import DispatcherTimer
from System.Windows.Input import Keyboard, Key
from System.Windows.Forms import Control, MouseButtons
from System.Windows.Controls import ContextMenu, MenuItem
from pyrevit import forms

# @include _shared/thl_panel.py

KEY = "desk-cat"

# 只看常用键：字母、数字、空格、回车、退格、删除、Esc、Tab、方向键、Ctrl、Shift
WATCH_KEYS = [getattr(Key, n) for n in
              [chr(c) for c in range(ord("A"), ord("Z") + 1)] +
              ["D%d" % i for i in range(10)] + ["NumPad%d" % i for i in range(10)] +
              ["Space", "Enter", "Back", "Delete", "Escape", "Tab", "Left", "Right", "Up", "Down",
               "LeftCtrl", "RightCtrl", "LeftShift", "RightShift"]]

CAT_XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Width="190" Height="190" WindowStyle="None" AllowsTransparency="True" Background="Transparent"
        ResizeMode="NoResize" ShowInTaskbar="False" ShowActivated="False">
  <Canvas x:Name="root" Width="190" Height="190">
    <!-- 尾巴：一小团毛 -->
    <Path x:Name="tail" Data="M154,134 C160,120 180,124 174,136 C188,140 178,158 166,150 C160,158 150,150 154,134 Z" Fill="#FFFDF6" Stroke="#4A3F35" StrokeThickness="3" StrokeLineJoin="Round"/>
    <!-- 身子：云朵一样的羊毛 -->
    <Ellipse Canvas.Left="40" Canvas.Top="96" Width="40" Height="40" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="33" Canvas.Top="117" Width="38" Height="38" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="53" Canvas.Top="129" Width="38" Height="38" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="78" Canvas.Top="129" Width="42" Height="42" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="107" Canvas.Top="129" Width="38" Height="38" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="127" Canvas.Top="117" Width="38" Height="38" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="118" Canvas.Top="96" Width="40" Height="40" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="60" Canvas.Top="85" Width="78" Height="78" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="43" Canvas.Top="99" Width="34" Height="34" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="36" Canvas.Top="120" Width="32" Height="32" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="56" Canvas.Top="132" Width="32" Height="32" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="81" Canvas.Top="132" Width="36" Height="36" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="110" Canvas.Top="132" Width="32" Height="32" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="130" Canvas.Top="120" Width="32" Height="32" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="121" Canvas.Top="99" Width="34" Height="34" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="63" Canvas.Top="88" Width="72" Height="72" Fill="#FFFDF6"/>
    <!-- 耳朵 -->
    <Path Data="M56,70 C36,64 24,80 30,90 C40,94 54,86 60,80 Z" Fill="#FFDFC4" Stroke="#4A3F35" StrokeThickness="3" StrokeLineJoin="Round"/>
    <Path Data="M142,70 C162,64 174,80 168,90 C158,94 144,86 138,80 Z" Fill="#FFDFC4" Stroke="#4A3F35" StrokeThickness="3" StrokeLineJoin="Round"/>
    <!-- 脸 -->
    <Ellipse Canvas.Left="53" Canvas.Top="45" Width="92" Height="72" Fill="#FFE9D6" Stroke="#4A3F35" StrokeThickness="3"/>
    <!-- 小卷角 -->
    <Path Data="M62,46 C44,32 34,50 45,57 C53,61 57,52 50,49" Stroke="#4A3F35" StrokeThickness="9" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Fill="Transparent"/>
    <Path Data="M62,46 C44,32 34,50 45,57 C53,61 57,52 50,49" Stroke="#E8B46A" StrokeThickness="5" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Fill="Transparent"/>
    <Path Data="M136,46 C154,32 164,50 153,57 C145,61 141,52 148,49" Stroke="#4A3F35" StrokeThickness="9" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Fill="Transparent"/>
    <Path Data="M136,46 C154,32 164,50 153,57 C145,61 141,52 148,49" Stroke="#E8B46A" StrokeThickness="5" StrokeStartLineCap="Round" StrokeEndLineCap="Round" Fill="Transparent"/>
    <!-- 头顶卷毛 -->
    <Ellipse Canvas.Left="57" Canvas.Top="33" Width="30" Height="30" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="69" Canvas.Top="22" Width="34" Height="34" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="85" Canvas.Top="18" Width="36" Height="36" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="103" Canvas.Top="25" Width="32" Height="32" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="117" Canvas.Top="38" Width="26" Height="26" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="49" Canvas.Top="45" Width="24" Height="24" Fill="#4A3F35"/>
    <Ellipse Canvas.Left="60" Canvas.Top="36" Width="24" Height="24" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="72" Canvas.Top="25" Width="28" Height="28" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="88" Canvas.Top="21" Width="30" Height="30" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="106" Canvas.Top="28" Width="26" Height="26" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="120" Canvas.Top="41" Width="20" Height="20" Fill="#FFFDF6"/>
    <Ellipse Canvas.Left="52" Canvas.Top="48" Width="18" Height="18" Fill="#FFFDF6"/>
    <!-- 眼睛 -->
    <Ellipse x:Name="eye_l" Canvas.Left="68" Canvas.Top="66" Width="18" Height="19" Fill="White" Stroke="#4A3F35" StrokeThickness="2"/>
    <Ellipse x:Name="eye_r" Canvas.Left="112" Canvas.Top="66" Width="18" Height="19" Fill="White" Stroke="#4A3F35" StrokeThickness="2"/>
    <Ellipse x:Name="pupil_l" Canvas.Left="72" Canvas.Top="70.5" Width="10" Height="10" Fill="#2B211A"/>
    <Ellipse x:Name="pupil_r" Canvas.Left="116" Canvas.Top="70.5" Width="10" Height="10" Fill="#2B211A"/>
    <Path x:Name="sleep_l" Data="M69,76 Q77,83 85,76" Stroke="#4A3F35" StrokeThickness="2.5" Visibility="Collapsed"/>
    <Path x:Name="sleep_r" Data="M113,76 Q121,83 129,76" Stroke="#4A3F35" StrokeThickness="2.5" Visibility="Collapsed"/>
    <!-- 鼻子嘴巴腮红 -->
    <Ellipse Canvas.Left="95" Canvas.Top="86" Width="8" Height="5" Fill="#C9805C"/>
    <Path Data="M90,95 Q94.5,100 99,94 Q103.5,100 108,95" Stroke="#4A3F35" StrokeThickness="2" Fill="Transparent" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
    <Ellipse Canvas.Left="59" Canvas.Top="88" Width="17" Height="10" Fill="#FFC1B0"/>
    <Ellipse Canvas.Left="122" Canvas.Top="88" Width="17" Height="10" Fill="#FFC1B0"/>
    <TextBlock x:Name="zzz" Canvas.Left="150" Canvas.Top="22" Text="z Z" FontSize="16" FontWeight="Bold" Foreground="#006EDC" Visibility="Collapsed"/>
    <!-- 桌子：左边键盘，右边鼠标 -->
    <Rectangle Canvas.Left="4" Canvas.Top="150" Width="182" Height="36" RadiusX="6" RadiusY="6" Fill="#D8DDE5"/>
    <Rectangle Canvas.Left="18" Canvas.Top="156" Width="78" Height="18" RadiusX="3" RadiusY="3" Fill="#5F6B7A"/>
    <Path Data="M24,161 H90 M24,166 H90" Stroke="#D8DDE5" StrokeThickness="2" StrokeDashArray="1.5 1.5"/>
    <Ellipse Canvas.Left="128" Canvas.Top="154" Width="20" Height="26" Fill="#5F6B7A"/>
    <!-- 爪子：抬起/拍下两种位置，靠 Canvas.Top 切换 -->
    <Rectangle x:Name="paw_l" Canvas.Left="51" Canvas.Top="134" Width="26" Height="21" RadiusX="11" RadiusY="10" Fill="#8A6A55" Stroke="#4A3F35" StrokeThickness="3"/>
    <Rectangle x:Name="paw_r" Canvas.Left="125" Canvas.Top="134" Width="26" Height="21" RadiusX="11" RadiusY="10" Fill="#8A6A55" Stroke="#4A3F35" StrokeThickness="3"/>
    <TextBlock x:Name="counter" Canvas.Left="10" Canvas.Top="170" Width="170" TextAlignment="Center"
               FontSize="11" Foreground="#1D232B"/>
    <Border x:Name="bubble" Canvas.Left="6" Canvas.Top="0" Background="#FFFFFF" CornerRadius="8" Padding="8,3"
            Visibility="Collapsed" BorderBrush="#555" BorderThickness="1">
      <TextBlock x:Name="bubble_text" FontSize="12" Foreground="#333"/>
    </Border>
  </Canvas>
</Window>"""

PAW_UP, PAW_DOWN = 128.0, 146.0


class Cat(forms.WPFWindow):   # 插件编号沿用 desk-cat，画面是小羊
    def __init__(self):
        forms.WPFWindow.__init__(self, CAT_XAML, literal_string=True, handle_esc=False)
        self.data = panel_load(KEY, {})
        self.today = datetime.date.today().isoformat()
        d = self.data.get(self.today, {})
        self.keys, self.clicks = int(d.get("keys", 0)), int(d.get("clicks", 0))
        pos = self.data.get("pos")
        wa = System.Windows.SystemParameters.WorkArea
        if pos and wa.Left - 50 <= pos[0] <= wa.Right - 50 and wa.Top - 50 <= pos[1] <= wa.Bottom - 50:
            self.Left, self.Top = pos[0], pos[1]
        else:
            self.Left, self.Top = wa.Right - 230, wa.Bottom - 230
        self.prev_keys, self.prev_btn = set(), set()
        self.last_input = time.time()
        self.paw_l_t = self.paw_r_t = 0
        self.bubble_t = 0
        self.dirty = 0
        self.combo, self.combo_at, self.pets = 0, 0.0, 0
        self.size = 1.0
        self.resize(self.data.get("size", 1.0))
        self.MouseLeftButtonDown += panel_safe(self.on_press, None)
        self.LocationChanged += panel_safe(self.remember_pos, None)
        menu = ContextMenu()
        for text, fn in (("今天的统计", self.show_stats), ("让它睡觉 / 叫醒", self.toggle_sleep), ("关闭工位小羊", self.quit)):
            mi = MenuItem()
            mi.Header = text
            mi.Click += panel_safe(fn, None)
            menu.Items.Add(mi)
        for label, k in SIZES:
            mi = MenuItem()
            mi.Header = "大小：" + label
            mi.Click += panel_safe((lambda v: lambda s, e: self.resize(v))(k), None)
            menu.Items.Insert(menu.Items.Count - 1, mi)
        help_item = MenuItem()
        help_item.Header = "怎么玩"
        help_item.Click += panel_safe(lambda s, e: self.say("点一下摸摸它，按住能拖走\n打字越快，连击越高"), None)
        menu.Items.Insert(0, help_item)
        self.ContextMenu = menu
        self.forced_sleep = False
        self.timer = DispatcherTimer()
        self.timer.Interval = System.TimeSpan.FromMilliseconds(40)
        self.timer.Tick += panel_safe(self.tick, None)
        self.Closed += panel_safe(self.on_closed, None)
        self.render_counter()
        self.timer.Start()

    # ---- 输入采样：只读 Revit 主线程的键盘状态和全局鼠标按钮 / 位置 ----
    def sample(self):
        down = set()
        for k in WATCH_KEYS:
            try:
                if Keyboard.IsKeyDown(k):
                    down.add(k)
            except Exception:
                pass
        btn = set()
        b = Control.MouseButtons
        for name, flag in (("L", MouseButtons.Left), ("R", MouseButtons.Right), ("M", MouseButtons.Middle)):
            if (b & flag) == flag:
                btn.add(name)
        return down, btn

    def tick(self, s, e):
        now = time.time()
        if datetime.date.today().isoformat() != self.today:
            self.today, self.keys, self.clicks = datetime.date.today().isoformat(), 0, 0
        down, btn = self.sample()
        nk, nb = edges(self.prev_keys, down), edges(self.prev_btn, btn)
        self.prev_keys, self.prev_btn = down, btn
        before = self.keys + self.clicks
        if nk:
            self.keys += nk
            self.paw_l_t = now
            last = self.combo if now - self.combo_at <= 1.5 else 0
            self.combo, self.combo_at = combo(self.combo, self.combo_at, now, nk), now
            cheer = combo_line(last, self.combo)
            if cheer:
                self.say(cheer)
        if nb:
            self.clicks += nb
            self.paw_r_t = now
        if nk or nb:
            self.last_input = now
            self.forced_sleep = False
            self.dirty += 1
            m = milestone_hit(before, self.keys + self.clicks)
            if m:
                self.say(bubble_for(m))
            self.render_counter()
        st = "sleep" if self.forced_sleep else mood(self.keys, self.clicks, now - self.last_input)
        self.render(now, st)
        if self.dirty >= 50:
            self.save()

    def render(self, now, st):
        asleep = st == "sleep"
        vis, col = System.Windows.Visibility.Visible, System.Windows.Visibility.Collapsed
        for el in (self.eye_l, self.eye_r, self.pupil_l, self.pupil_r):
            el.Visibility = col if asleep else vis
        for el in (self.sleep_l, self.sleep_r, self.zzz):
            el.Visibility = vis if asleep else col
        System.Windows.Controls.Canvas.SetTop(self.paw_l, PAW_DOWN if now - self.paw_l_t < 0.12 else PAW_UP)
        System.Windows.Controls.Canvas.SetTop(self.paw_r, PAW_DOWN if now - self.paw_r_t < 0.12 else PAW_UP)
        if not asleep:
            mp = Control.MousePosition
            try:
                src = self.PointFromScreen(System.Windows.Point(mp.X, mp.Y))
                mx, my = src.X / self.size, src.Y / self.size
            except Exception:
                mx, my = 99.0, 300.0
            for pupil, cx in ((self.pupil_l, 77.0), (self.pupil_r, 121.0)):
                dx, dy = pupil_offset(cx, 75.0, mx, my)
                System.Windows.Controls.Canvas.SetLeft(pupil, cx - 5 + dx)
                System.Windows.Controls.Canvas.SetTop(pupil, 70.5 + dy)
        self.tail.RenderTransform = System.Windows.Media.RotateTransform(
            (6 if st == "fire" else 3) * math.sin(now * (6 if st == "fire" else 2)) if not asleep else 0, 160, 140)
        if self.bubble_t and now - self.bubble_t > 4:
            self.bubble.Visibility = col
            self.bubble_t = 0

    def say(self, text):
        if not text:
            return
        self.bubble_text.Text = text
        self.bubble.Visibility = System.Windows.Visibility.Visible
        self.bubble_t = time.time()

    def resize(self, k):
        self.size = float(k)
        self.root.LayoutTransform = System.Windows.Media.ScaleTransform(self.size, self.size)
        self.Width = self.Height = 190 * self.size
        self.data["size"] = self.size

    def on_press(self, s, e):
        before = (self.Left, self.Top)
        self.DragMove()                       # 松开鼠标才返回
        if (self.Left, self.Top) == before:   # 没拖动就是在摸它
            self.say(PET_LINES[self.pets % len(PET_LINES)])
            self.pets += 1
            self.forced_sleep = False
            self.last_input = time.time()

    def render_counter(self):
        self.counter.Text = "键 %d · 点 %d" % (self.keys, self.clicks)

    def show_stats(self, s, e):
        days = sorted(k for k in self.data.keys() if k[:2] == "20")[-7:]
        lines = []
        for k in days:
            d = self.data[k]
            lines.append("%s  键 %d  点 %d" % (k, d.get("keys", 0), d.get("clicks", 0)))
        lines.append("%s  键 %d  点 %d（今天）" % (self.today, self.keys, self.clicks))
        self.say("\n".join(lines[-4:]))

    def toggle_sleep(self, s, e):
        self.forced_sleep = not self.forced_sleep

    def remember_pos(self, s, e):
        self.data["pos"] = [self.Left, self.Top]

    def save(self):
        self.dirty = 0
        self.data[self.today] = {"keys": self.keys, "clicks": self.clicks}
        for k in sorted(k for k in self.data.keys() if k[:2] == "20")[:-30]:
            del self.data[k]
        panel_save(KEY, self.data)

    def quit(self, s, e):
        self.Close()

    def on_closed(self, s, e):
        self.timer.Stop()
        self.save()


def main():
    if panel_existing(KEY):
        return
    w = Cat()
    panel_owner(w)
    panel_register(KEY, w)
    w.Show()


if __name__ == "__main__":
    main()
