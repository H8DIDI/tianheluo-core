# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "剪贴板\n历史"
__author__ = "tianheluo"
__doc__ = ("开一个小窗记住最近复制过的 100 段文字，点一下就重新复制，方便在 Revit 里反复粘贴图名、说明、参数值。\n"
           "可把常用说明钉成「常用短语」，支持 {date} {time} 等变量自动替换；带搜索。\n"
           "只读：不碰模型，不联网；历史默认只在内存里，关掉就清空，钉住的短语才存到本机。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import datetime

MAX_HISTORY = 100
MAX_LEN = 20000

DEFAULT_SNIPPETS = [
    "图中尺寸以毫米计，标高以米计。",
    "本图须与相关专业图纸配合使用。",
    "未注明处按相关规范及标准图集施工。",
    "{date} 提资",
]


def add_history(hist, text, limit=MAX_HISTORY):
    """新复制的文字放到最前；重复的挪到最前；空白或过长的忽略。返回新列表。"""
    if text is None:
        return list(hist)
    if not text.strip() or len(text) > MAX_LEN:
        return list(hist)
    out = [text] + [h for h in hist if h != text]
    return out[:limit]


def expand_vars(text, now):
    rep = {"{date}": now.strftime("%Y-%m-%d"), "{time}": now.strftime("%H:%M"),
           "{datetime}": now.strftime("%Y-%m-%d %H:%M"), "{year}": now.strftime("%Y"),
           "{date_cn}": "%d年%d月%d日" % (now.year, now.month, now.day)}
    for k, v in rep.items():
        text = text.replace(k, v)
    return text


def matches(text, q):
    q = (q or "").strip().lower()
    if not q:
        return True
    t = text.lower()
    return all(part in t for part in q.split())


def preview(text, n=80):
    one = " ".join(text.split())
    return one if len(one) <= n else one[:n - 1] + "…"


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
import System
from System.Windows import Clipboard, Thickness
from System.Windows.Controls import ListBoxItem, TextBlock, StackPanel
from System.Windows.Media import Brushes
from System.Windows.Threading import DispatcherTimer
from pyrevit import forms

# @include _shared/thl_panel.py

KEY = "clip-hub"

XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="剪贴板历史（点一下即复制）" Width="380" Height="520" MinWidth="280" MinHeight="300"
        Background="#1E1F24" Foreground="#E6E6E6" FontSize="13" ShowInTaskbar="False">
  <DockPanel Margin="8">
    <TextBox x:Name="q" DockPanel.Dock="Top" Background="#2A2C33" Foreground="#E6E6E6" BorderBrush="#3A3D46" Padding="4,3"
             ToolTip="搜索（空格隔开多个关键字）"/>
    <DockPanel DockPanel.Dock="Bottom" Margin="0,6,0,0">
      <CheckBox x:Name="keep" DockPanel.Dock="Right" Content="记住历史" Foreground="#9AA0A6" VerticalAlignment="Center"
                ToolTip="勾选后历史存到本机，下次打开还在；不勾只在内存里"/>
      <TextBlock x:Name="status" Foreground="#9AA0A6" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
    </DockPanel>
    <StackPanel DockPanel.Dock="Bottom" Orientation="Horizontal" Margin="0,6,0,0">
      <Button x:Name="btn_pin" Content="钉成常用短语" Padding="8,2" Margin="0,0,6,0"/>
      <Button x:Name="btn_new" Content="新建短语" Padding="8,2" Margin="0,0,6,0"/>
      <Button x:Name="btn_del" Content="删除" Padding="8,2" Margin="0,0,6,0"/>
      <Button x:Name="btn_clear" Content="清空历史" Padding="8,2"/>
    </StackPanel>
    <TabControl x:Name="tabs" Background="#24262D" Margin="0,6,0,0">
      <TabItem Header="最近复制">
        <ListBox x:Name="hist" Background="#24262D" Foreground="#E6E6E6" BorderThickness="0"
                 ScrollViewer.HorizontalScrollBarVisibility="Disabled"/>
      </TabItem>
      <TabItem Header="常用短语">
        <ListBox x:Name="snip" Background="#24262D" Foreground="#E6E6E6" BorderThickness="0"
                 ScrollViewer.HorizontalScrollBarVisibility="Disabled"/>
      </TabItem>
    </TabControl>
  </DockPanel>
</Window>"""


class Hub(forms.WPFWindow):
    def __init__(self):
        forms.WPFWindow.__init__(self, XAML, literal_string=True, handle_esc=False)
        self.data = panel_load(KEY, {})
        self.data.setdefault("snippets", list(DEFAULT_SNIPPETS))
        self.keep.IsChecked = bool(self.data.get("keep"))
        self.history = list(self.data.get("history", [])) if self.data.get("keep") else []
        self.last_seen = None
        self.self_copy = None
        try:
            if Clipboard.ContainsText():
                self.last_seen = Clipboard.GetText()
                self.history = add_history(self.history, self.last_seen)
        except Exception:
            pass
        self.q.TextChanged += panel_safe(lambda s, e: self.fill(), self.err)
        self.hist.MouseLeftButtonUp += panel_safe(lambda s, e: self.use(self.hist, False), self.err)
        self.snip.MouseLeftButtonUp += panel_safe(lambda s, e: self.use(self.snip, True), self.err)
        self.btn_pin.Click += panel_safe(self.pin, self.err)
        self.btn_new.Click += panel_safe(self.new_snip, self.err)
        self.btn_del.Click += panel_safe(self.delete, self.err)
        self.btn_clear.Click += panel_safe(self.clear, self.err)
        self.keep.Click += panel_safe(self.toggle_keep, self.err)
        self.Closed += panel_safe(self.on_closed, None)
        self.timer = DispatcherTimer()
        self.timer.Interval = System.TimeSpan.FromMilliseconds(800)
        self.timer.Tick += panel_safe(self.poll, None)
        self.fill()
        self.timer.Start()

    def err(self, ex):
        self.status.Text = "出错了：%s" % ex

    def save(self):
        self.data["keep"] = bool(self.keep.IsChecked)
        self.data["history"] = self.history if self.data["keep"] else []
        panel_save(KEY, self.data)

    def on_closed(self, s, e):
        self.timer.Stop()
        self.save()

    def poll(self, s, e):
        try:
            if not Clipboard.ContainsText():
                return
            t = Clipboard.GetText()
        except Exception:
            return          # 剪贴板被别的程序占着，下次再读
        if t == self.last_seen:
            return
        self.last_seen = t
        if t == self.self_copy:
            return
        self.history = add_history(self.history, t)
        self.fill()
        if self.keep.IsChecked:
            self.save()

    def fill(self):
        q = self.q.Text
        for lb, items in ((self.hist, self.history), (self.snip, self.data["snippets"])):
            lb.Items.Clear()
            for t in items:
                if not matches(t, q):
                    continue
                li = ListBoxItem()
                tb = TextBlock()
                tb.Text = preview(t)
                tb.TextWrapping = System.Windows.TextWrapping.Wrap
                li.Content = tb
                li.Tag = t
                li.ToolTip = t if len(t) < 600 else t[:600] + "…"
                li.Padding = Thickness(2, 3, 2, 3)
                lb.Items.Add(li)
        self.status.Text = "历史 %d 条 · 短语 %d 条" % (len(self.history), len(self.data["snippets"]))

    def use(self, lb, is_snip):
        li = lb.SelectedItem
        if li is None:
            return
        t = li.Tag
        if is_snip:
            t = expand_vars(t, datetime.datetime.now())
        Clipboard.SetText(t)
        self.self_copy = t
        self.status.Text = "已复制：" + preview(t, 30) + "（到 Revit 里 Ctrl+V）"

    def current_tab_list(self):
        return self.snip if self.tabs.SelectedIndex == 1 else self.hist

    def pin(self, s, e):
        li = self.hist.SelectedItem
        if li is None:
            self.status.Text = "先在「最近复制」里选一条"
            return
        if li.Tag not in self.data["snippets"]:
            self.data["snippets"].insert(0, li.Tag)
            self.save()
            self.fill()
        self.tabs.SelectedIndex = 1

    def new_snip(self, s, e):
        t = forms.ask_for_string(default="", prompt="短语内容（可用 {date} {time} {date_cn} 变量）：", title="新建短语")
        if t and t.strip():
            self.data["snippets"].insert(0, t.strip())
            self.save()
            self.fill()
            self.tabs.SelectedIndex = 1

    def delete(self, s, e):
        lb = self.current_tab_list()
        li = lb.SelectedItem
        if li is None:
            return
        if lb is self.snip:
            self.data["snippets"] = [x for x in self.data["snippets"] if x != li.Tag]
        else:
            self.history = [x for x in self.history if x != li.Tag]
        self.save()
        self.fill()

    def clear(self, s, e):
        self.history = []
        self.save()
        self.fill()

    def toggle_keep(self, s, e):
        self.save()
        self.status.Text = "历史会存到本机" if self.keep.IsChecked else "历史只在内存里，关掉就清空"


def main():
    if panel_existing(KEY):
        return
    w = Hub()
    panel_owner(w)
    panel_register(KEY, w)
    w.Show()


if __name__ == "__main__":
    main()
