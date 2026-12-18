# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图截图\n标注"
__author__ = "tianheluo"
__doc__ = ("一键截下当前视图（或整个 Revit 窗口），在弹出的画板上用画笔、方框、箭头、文字、序号圈问题点。\n"
           "可在角上加「项目 · 视图 · 日期」水印；保存为 PNG（桌面「天河落截图」文件夹）或直接复制，粘到微信/邮件/报告里。\n"
           "只读：不改模型，不联网。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math
import re


def arrow_head(x1, y1, x2, y2, size):
    """线段终点 (x2,y2) 处的箭头三角形三个点。"""
    ang = math.atan2(y2 - y1, x2 - x1)
    a1, a2 = ang + math.radians(150), ang - math.radians(150)
    return [(x2, y2), (x2 + size * math.cos(a1), y2 + size * math.sin(a1)),
            (x2 + size * math.cos(a2), y2 + size * math.sin(a2))]


def stroke_for(width_px):
    """按截图宽度给线宽：1920 宽约 4 像素，最细 2。"""
    return max(2.0, round(width_px / 480.0, 1))


def rect_norm(x1, y1, x2, y2):
    """两角点 → (左, 上, 宽, 高)。"""
    return (min(x1, x2), min(y1, y2), abs(x2 - x1), abs(y2 - y1))


def safe_filename(s, limit=60):
    s = re.sub(r'[\\/:*?"<>|\r\n\t]+', "_", s or "").strip(" ._")
    return (s or "截图")[:limit]


def clamp_rect(l, t, r, b, sl, st, sr, sb):
    """把截图矩形裁进屏幕范围；裁完为空返回 None。"""
    l, t, r, b = max(l, sl), max(t, st), min(r, sr), min(b, sb)
    if r - l < 4 or b - t < 4:
        return None
    return (l, t, r, b)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
clr.AddReference("System.Drawing")
clr.AddReference("System.Windows.Forms")
import os
import datetime
import System
from System.Windows import Point, Rect, Thickness, Clipboard
from System.Windows.Media import (SolidColorBrush, Colors, Brushes, PointCollection, VisualBrush, DrawingVisual,
                                  PixelFormats, Stretch, BrushMappingMode, PathGeometry, PathFigure, LineSegment,
                                  GeometryGroup, LineGeometry, PenLineCap)
from System.Windows.Media.Imaging import BitmapImage, BitmapCacheOption, RenderTargetBitmap, PngBitmapEncoder, BitmapFrame
from System.Windows.Shapes import Polyline, Rectangle, Path, Ellipse
from System.Windows.Controls import Canvas, TextBlock, Border, Grid
from System.Windows.Threading import DispatcherTimer
from pyrevit import revit, forms

TITLE = "视图截图标注"
COLORS = [("红", Colors.Red), ("黄", Colors.Gold), ("蓝", Colors.DeepSkyBlue), ("绿", Colors.LimeGreen), ("黑", Colors.Black)]

XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="视图截图标注" Width="1100" Height="760" Background="#1E1F24" Foreground="#E6E6E6" FontSize="13"
        WindowStartupLocation="CenterScreen">
  <DockPanel>
    <WrapPanel DockPanel.Dock="Top" Margin="8,6">
      <RadioButton x:Name="t_pen" Content="画笔" GroupName="tool" Foreground="#E6E6E6" Margin="0,0,10,0" IsChecked="True"/>
      <RadioButton x:Name="t_rect" Content="方框" GroupName="tool" Foreground="#E6E6E6" Margin="0,0,10,0"/>
      <RadioButton x:Name="t_arrow" Content="箭头" GroupName="tool" Foreground="#E6E6E6" Margin="0,0,10,0"/>
      <RadioButton x:Name="t_text" Content="文字" GroupName="tool" Foreground="#E6E6E6" Margin="0,0,10,0"/>
      <RadioButton x:Name="t_num" Content="序号" GroupName="tool" Foreground="#E6E6E6" Margin="0,0,16,0"/>
      <ComboBox x:Name="color" Width="60" Margin="0,0,16,0"/>
      <CheckBox x:Name="wm" Content="加水印" Foreground="#E6E6E6" Margin="0,0,16,0" IsChecked="True"/>
      <Button x:Name="btn_undo" Content="撤销" Padding="10,2" Margin="0,0,6,0"/>
      <Button x:Name="btn_whole" Content="改截整个 Revit 窗口" Padding="10,2" Margin="0,0,16,0"/>
      <Button x:Name="btn_pin" Content="钉在屏幕上" Padding="10,2" Margin="0,0,6,0"/>
      <Button x:Name="btn_copy" Content="复制" Padding="10,2" Margin="0,0,6,0"/>
      <Button x:Name="btn_save" Content="保存 PNG" Padding="10,2"/>
    </WrapPanel>
    <TextBlock x:Name="status" DockPanel.Dock="Bottom" Margin="8,4" Foreground="#9AA0A6"/>
    <Viewbox Stretch="Uniform" StretchDirection="DownOnly" Margin="8">
      <Grid x:Name="board" ClipToBounds="True">
        <Image x:Name="shot" Stretch="Fill"/>
        <Canvas x:Name="ink" Background="Transparent" ClipToBounds="True"/>
      </Grid>
    </Viewbox>
  </DockPanel>
</Window>"""


def capture(rect):
    """屏幕矩形 (l,t,r,b)（物理像素）→ WPF BitmapImage。"""
    from System.Drawing import Bitmap, Graphics, Size
    from System.Drawing.Imaging import ImageFormat
    from System.Windows.Forms import SystemInformation
    vs = SystemInformation.VirtualScreen
    r = clamp_rect(rect[0], rect[1], rect[2], rect[3], vs.Left, vs.Top, vs.Right, vs.Bottom)
    if r is None:
        return None
    w, h = int(r[2] - r[0]), int(r[3] - r[1])
    bmp = Bitmap(w, h)
    g = Graphics.FromImage(bmp)
    try:
        g.CopyFromScreen(int(r[0]), int(r[1]), 0, 0, Size(w, h))
    finally:
        g.Dispose()
    ms = System.IO.MemoryStream()
    bmp.Save(ms, ImageFormat.Png)
    bmp.Dispose()
    ms.Position = 0
    bi = BitmapImage()
    bi.BeginInit()
    bi.CacheOption = BitmapCacheOption.OnLoad
    bi.StreamSource = ms
    bi.EndInit()
    bi.Freeze()
    return bi


def view_rect(uidoc):
    av = uidoc.ActiveView
    for uv in uidoc.GetOpenUIViews():
        if uv.ViewId == av.Id:
            r = uv.GetWindowRectangle()
            return (r.Left, r.Top, r.Right, r.Bottom)
    return None


def main_rect(uiapp):
    try:
        r = uiapp.MainWindowExtents
        return (r.Left, r.Top, r.Right, r.Bottom)
    except Exception:
        return None


class Board(forms.WPFWindow):
    def __init__(self, img, whole_rect, label):
        forms.WPFWindow.__init__(self, XAML, literal_string=True)
        self.whole_rect, self.label = whole_rect, label
        for n, c in COLORS:
            self.color.Items.Add(n)
        self.color.SelectedIndex = 0
        self.drawing, self.start, self.num = None, None, 0
        self.wm_el = None
        self.ink.MouseLeftButtonDown += self.safe(self.on_down)
        self.ink.MouseMove += self.safe(self.on_move)
        self.ink.MouseLeftButtonUp += self.safe(self.on_up)
        self.btn_undo.Click += self.safe(self.undo)
        self.btn_save.Click += self.safe(self.save)
        self.btn_copy.Click += self.safe(self.copy)
        self.btn_pin.Click += self.safe(self.pin)
        self.btn_whole.Click += self.safe(self.recapture)
        self.wm.Click += self.safe(lambda s, e: self.apply_watermark())
        self.btn_whole.IsEnabled = whole_rect is not None
        self.set_image(img)

    def safe(self, fn):
        def w(*a):
            try:
                fn(*a)
            except Exception as ex:
                self.status.Text = "出错了：%s" % ex
        return w

    # ---- 图片与水印 ----
    def set_image(self, img):
        self.img = img
        self.pw, self.ph = img.PixelWidth, img.PixelHeight
        self.shot.Source = img
        for el in (self.board, self.shot, self.ink):
            el.Width, el.Height = self.pw, self.ph
        self.ink.Children.Clear()
        self.wm_el, self.num = None, 0
        self.sw = stroke_for(self.pw)
        self.apply_watermark()
        self.status.Text = "截图 %d × %d。选工具在图上画；文字和序号点一下放置。" % (self.pw, self.ph)

    def apply_watermark(self):
        if self.wm_el is not None:
            self.ink.Children.Remove(self.wm_el)
            self.wm_el = None
        if not self.wm.IsChecked:
            return
        b = Border()
        b.Background = SolidColorBrush(System.Windows.Media.Color.FromArgb(170, 0, 0, 0))
        b.Padding = Thickness(8, 3, 8, 3)
        t = TextBlock()
        t.Text = self.label
        t.Foreground = Brushes.White
        t.FontSize = max(12.0, self.pw / 90.0)
        b.Child = t
        b.Tag = "wm"
        b.Measure(System.Windows.Size(self.pw, self.ph))
        Canvas.SetLeft(b, 6)
        Canvas.SetTop(b, self.ph - b.DesiredSize.Height - 6)
        self.ink.Children.Add(b)
        self.wm_el = b

    # ---- 画 ----
    def brush(self):
        return SolidColorBrush(COLORS[max(0, self.color.SelectedIndex)][1])

    def tool(self):
        for name in ("pen", "rect", "arrow", "text", "num"):
            if getattr(self, "t_" + name).IsChecked:
                return name
        return "pen"

    def on_down(self, s, e):
        p = e.GetPosition(self.ink)
        tl = self.tool()
        if tl == "text":
            txt = forms.ask_for_string(default="", prompt="标注文字：", title=TITLE)
            if txt:
                b = Border()
                b.Background = SolidColorBrush(System.Windows.Media.Color.FromArgb(200, 255, 255, 255))
                b.BorderBrush = self.brush()
                b.BorderThickness = Thickness(self.sw / 2)
                b.Padding = Thickness(6, 2, 6, 2)
                t = TextBlock()
                t.Text = txt
                t.Foreground = self.brush()
                t.FontSize = max(14.0, self.pw / 70.0)
                t.FontWeight = System.Windows.FontWeights.Bold
                b.Child = t
                Canvas.SetLeft(b, p.X)
                Canvas.SetTop(b, p.Y)
                self.ink.Children.Add(b)
            return
        if tl == "num":
            self.num += 1
            d = max(22.0, self.pw / 45.0)
            g = Grid()
            g.Width = g.Height = d
            el = Ellipse()
            el.Fill = self.brush()
            t = TextBlock()
            t.Text = str(self.num)
            t.Foreground = Brushes.White
            t.FontWeight = System.Windows.FontWeights.Bold
            t.FontSize = d * 0.55
            t.HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            t.VerticalAlignment = System.Windows.VerticalAlignment.Center
            g.Children.Add(el)
            g.Children.Add(t)
            Canvas.SetLeft(g, p.X - d / 2)
            Canvas.SetTop(g, p.Y - d / 2)
            self.ink.Children.Add(g)
            return
        self.start = p
        if tl == "pen":
            el = Polyline()
            el.Points = PointCollection()
            el.Points.Add(p)
            el.StrokeLineJoin = System.Windows.Media.PenLineJoin.Round
        elif tl == "rect":
            el = Rectangle()
        else:
            el = Path()
            el.Fill = self.brush()
        el.Stroke = self.brush()
        el.StrokeThickness = self.sw
        el.StrokeStartLineCap = el.StrokeEndLineCap = PenLineCap.Round
        self.ink.Children.Add(el)
        self.drawing = el
        self.ink.CaptureMouse()

    def on_move(self, s, e):
        if self.drawing is None:
            return
        p = e.GetPosition(self.ink)
        el, a = self.drawing, self.start
        if isinstance(el, Polyline):
            el.Points.Add(p)
        elif isinstance(el, Rectangle):
            l, t, w, h = rect_norm(a.X, a.Y, p.X, p.Y)
            Canvas.SetLeft(el, l)
            Canvas.SetTop(el, t)
            el.Width, el.Height = w, h
        else:
            grp = GeometryGroup()
            grp.Children.Add(LineGeometry(a, p))
            pts = arrow_head(a.X, a.Y, p.X, p.Y, self.sw * 4)
            fig = PathFigure()
            fig.StartPoint = Point(pts[0][0], pts[0][1])
            fig.IsClosed = True
            fig.IsFilled = True
            for x, y in pts[1:]:
                fig.Segments.Add(LineSegment(Point(x, y), True))
            pg = PathGeometry()
            pg.Figures.Add(fig)
            grp.Children.Add(pg)
            el.Data = grp

    def on_up(self, s, e):
        if self.drawing is not None:
            self.ink.ReleaseMouseCapture()
            self.drawing = None

    def undo(self, s, e):
        for i in range(self.ink.Children.Count - 1, -1, -1):
            el = self.ink.Children[i]
            if el is not self.wm_el:
                self.ink.Children.RemoveAt(i)
                if isinstance(el, Grid):
                    self.num = max(0, self.num - 1)
                return

    # ---- 输出 ----
    def render(self):
        self.board.UpdateLayout()
        rtb = RenderTargetBitmap(self.pw, self.ph, 96, 96, PixelFormats.Pbgra32)
        dv = DrawingVisual()
        dc = dv.RenderOpen()
        vb = VisualBrush(self.board)
        vb.ViewboxUnits = BrushMappingMode.Absolute
        vb.Viewbox = Rect(0, 0, self.pw, self.ph)
        vb.Stretch = Stretch.Fill
        dc.DrawRectangle(vb, None, Rect(0, 0, self.pw, self.ph))
        dc.Close()
        rtb.Render(dv)
        rtb.Freeze()
        return rtb

    def pin(self, s, e):
        """把标注好的图钉在屏幕上（置顶小窗）：拖动移动，滚轮缩放，双击或右键关闭。关掉画板后也还在。"""
        img = self.render()
        w = System.Windows.Window()
        w.WindowStyle = getattr(System.Windows.WindowStyle, "None")
        w.ResizeMode = System.Windows.ResizeMode.NoResize
        w.Topmost = True
        w.ShowInTaskbar = False
        w.Title = "贴图"
        w.SizeToContent = System.Windows.SizeToContent.WidthAndHeight
        w.BorderBrush = Brushes.DeepSkyBlue
        w.BorderThickness = Thickness(1)
        im = System.Windows.Controls.Image()
        im.Source = img
        im.Stretch = Stretch.Fill
        im.Width = min(float(self.pw), 520.0)
        im.Height = im.Width * self.ph / float(self.pw)
        w.Content = im
        w.ToolTip = "拖动移动 · 滚轮缩放 · 双击或右键关闭"

        def guard(fn):
            def g(sender, args):
                try:
                    fn(sender, args)
                except Exception:
                    pass
            return g

        def wheel(sender, args):
            k = 1.1 if args.Delta > 0 else 1 / 1.1
            nw = max(80.0, min(float(self.pw) * 2, im.Width * k))
            im.Height = nw * im.Height / im.Width
            im.Width = nw

        def down(sender, args):
            if args.ClickCount >= 2:
                w.Close()
            else:
                w.DragMove()
        w.MouseLeftButtonDown += guard(down)
        w.MouseRightButtonUp += guard(lambda sender, args: w.Close())
        w.MouseWheel += guard(wheel)
        w.Left, w.Top = self.Left + 40, self.Top + 80
        w.Show()
        self.status.Text = "已钉在屏幕上：拖动移动，滚轮缩放，双击或右键关闭。"

    def copy(self, s, e):
        Clipboard.SetImage(self.render())
        self.status.Text = "已复制，可直接粘贴到微信、邮件或文档里。"

    def save(self, s, e):
        folder = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop), "天河落截图")
        if not os.path.isdir(folder):
            os.makedirs(folder)
        path = os.path.join(folder, safe_filename(self.label.replace(" · ", "_")) + "_" +
                            datetime.datetime.now().strftime("%H%M%S") + ".png")
        enc = PngBitmapEncoder()
        enc.Frames.Add(BitmapFrame.Create(self.render()))
        fs = System.IO.FileStream(path, System.IO.FileMode.Create)
        try:
            enc.Save(fs)
        finally:
            fs.Close()
        self.status.Text = "已保存：" + path

    def recapture(self, s, e):
        """把画板挪到屏幕外，等 Revit 重绘后截整个主窗口，再挪回来。"""
        if self.whole_rect is None:
            return
        self.old_pos = (self.Left, self.Top)
        self.Left, self.Top = -32000, -32000
        tm = DispatcherTimer()
        tm.Interval = System.TimeSpan.FromMilliseconds(450)

        def done(sender, args):
            tm.Stop()
            try:
                img = capture(self.whole_rect)
                if img is not None:
                    self.set_image(img)
            except Exception as ex:
                self.status.Text = "重截失败：%s" % ex
            self.Left, self.Top = self.old_pos
            self.btn_whole.IsEnabled = False
        tm.Tick += done
        tm.Start()


def main():
    uidoc = revit.uidoc
    if uidoc is None:
        forms.alert("请先打开一个项目或族。", title=TITLE)
        return
    doc = uidoc.Document
    rect = view_rect(uidoc)
    whole = main_rect(revit.uiapp)
    img = capture(rect) if rect else None
    if img is None and whole:
        img = capture(whole)
    if img is None:
        forms.alert("没找到当前视图窗口的位置，无法截图。", title=TITLE)
        return
    label = "%s · %s · %s" % (doc.Title, uidoc.ActiveView.Name, datetime.date.today().isoformat())
    Board(img, whole, label).show_dialog()


if __name__ == "__main__":
    main()
