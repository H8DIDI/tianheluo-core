# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "摸鱼\n背单词"
__author__ = "tianheluo"
__doc__ = ("Revit 角落里的低打扰背单词小窗：内置 BIM / 建筑结构 / 机电 / 施工合同四本行业英语词书，也能导入自己的词表（CSV）。\n"
           "点一下看释义，选「认识 / 不认识」，按遗忘曲线安排复习；可开自动轮播，可朗读发音（Windows 自带语音）。\n"
           "只读：不碰模型，不联网；进度存在本机。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import datetime

BOOKS = {
    "BIM 与 Revit": [
        ("family", "族"), ("type", "类型"), ("instance", "实例"), ("parameter", "参数"),
        ("shared parameter", "共享参数"), ("schedule", "明细表"), ("sheet", "图纸"), ("view template", "视图样板"),
        ("level", "标高"), ("grid", "轴网"), ("workset", "工作集"), ("central model", "中心模型"),
        ("linked model", "链接模型"), ("phase", "阶段"), ("design option", "设计选项"), ("annotation", "注释"),
        ("tag", "标记"), ("dimension", "尺寸标注"), ("section", "剖面"), ("elevation", "立面"),
        ("callout", "详图索引"), ("legend", "图例"), ("title block", "图框"), ("clash detection", "碰撞检查"),
        ("level of development (LOD)", "模型发展程度"), ("coordination", "协调"), ("federated model", "整合模型"),
        ("BIM execution plan (BEP)", "BIM 执行计划"), ("common data environment (CDE)", "公共数据环境"),
        ("as-built model", "竣工模型"), ("model element", "模型图元"), ("host", "主体"), ("nested family", "嵌套族"),
        ("reference plane", "参照平面"), ("constraint", "约束"), ("filter", "过滤器"), ("override", "替换"),
        ("scope box", "范围框"), ("crop region", "裁剪区域"), ("view range", "视图范围"),
    ],
    "建筑与结构": [
        ("beam", "梁"), ("column", "柱"), ("slab", "楼板"), ("load-bearing wall", "承重墙"),
        ("partition wall", "隔墙"), ("foundation", "基础"), ("pile", "桩"), ("pile cap", "承台"),
        ("footing", "独立基础"), ("raft foundation", "筏板基础"), ("retaining wall", "挡土墙"), ("rebar", "钢筋"),
        ("stirrup", "箍筋"), ("concrete cover", "保护层"), ("reinforced concrete", "钢筋混凝土"),
        ("precast concrete", "预制混凝土"), ("steel structure", "钢结构"), ("truss", "桁架"), ("brace", "支撑"),
        ("cantilever", "悬挑"), ("shear wall", "剪力墙"), ("core tube", "核心筒"), ("expansion joint", "伸缩缝"),
        ("settlement joint", "沉降缝"), ("curtain wall", "幕墙"), ("mullion", "竖梃"), ("parapet", "女儿墙"),
        ("lintel", "过梁"), ("staircase", "楼梯"), ("handrail", "扶手"), ("ramp", "坡道"), ("ceiling", "吊顶"),
        ("floor finish", "楼面面层"), ("waterproofing", "防水"), ("insulation", "保温"), ("facade", "立面外墙"),
        ("gross floor area", "建筑面积"), ("setback", "退线"), ("floor-to-floor height", "层高"),
        ("clear height", "净高"),
    ],
    "机电 MEP": [
        ("duct", "风管"), ("pipe", "管道"), ("cable tray", "桥架"), ("conduit", "线管"), ("fitting", "管件"),
        ("elbow", "弯头"), ("tee", "三通"), ("reducer", "变径"), ("valve", "阀门"), ("damper", "风阀"),
        ("diffuser", "散流器"), ("air terminal", "风口"), ("fan coil unit", "风机盘管"),
        ("air handling unit (AHU)", "空调机组"), ("chiller", "冷水机组"), ("cooling tower", "冷却塔"),
        ("boiler", "锅炉"), ("pump", "水泵"), ("sprinkler", "喷头"), ("fire hydrant", "消火栓"),
        ("drainage", "排水"), ("water supply", "给水"), ("storm water", "雨水"), ("manhole", "检查井"),
        ("hanger", "吊架"), ("support", "支架"), ("insulation lining", "内衬保温"), ("invert level", "管底标高"),
        ("slope", "坡度"), ("riser", "立管"), ("shaft", "管井"), ("switchboard", "配电柜"),
        ("distribution board", "配电箱"), ("lighting fixture", "灯具"), ("socket outlet", "插座"),
        ("grounding", "接地"), ("busway", "母线槽"), ("smoke exhaust", "排烟"), ("fresh air", "新风"),
        ("utility tunnel", "综合管廊"),
    ],
    "施工与合同": [
        ("request for information (RFI)", "技术核定单 / 信息请求"), ("submittal", "报审资料"),
        ("shop drawing", "深化图"), ("change order", "变更单"), ("variation", "变更"), ("bill of quantities", "工程量清单"),
        ("quantity takeoff", "算量"), ("tender", "招标"), ("bid", "投标"), ("contractor", "承包商"),
        ("subcontractor", "分包"), ("owner", "业主"), ("supervisor", "监理"), ("site meeting", "工地例会"),
        ("milestone", "里程碑"), ("critical path", "关键线路"), ("Gantt chart", "横道图"), ("as-built drawing", "竣工图"),
        ("handover", "移交"), ("defect", "缺陷"), ("punch list", "收尾清单"), ("inspection", "验收 / 检查"),
        ("safety", "安全"), ("formwork", "模板"), ("scaffolding", "脚手架"), ("excavation", "基坑开挖"),
        ("backfill", "回填"), ("tower crane", "塔吊"), ("progress payment", "进度款"), ("retention", "质保金"),
        ("liquidated damages", "误期罚款"), ("claim", "索赔"), ("specification", "技术规范"),
        ("method statement", "施工方案"), ("mock-up", "样板"), ("tolerance", "允许偏差"),
        ("site survey", "现场踏勘 / 测量"), ("setting out", "放线"), ("benchmark", "水准点"),
        ("commissioning", "调试"),
    ],
}

# 莱特纳盒子：第 n 盒答对后隔多少天再复习
INTERVALS = [0, 1, 2, 4, 7, 15, 30]


def combo_line(n):
    """连着认识 n 个时给一句鼓励。"""
    if n >= 20:
        return "连对 %d 个，今天状态爆棚" % n
    if n >= 10:
        return "连对 %d 个，停不下来了" % n
    if n >= 3:
        return "连对 %d 个" % n
    return ""


def card_key(book, word):
    return book + "|" + word


def review(card, known, today):
    """card: {"box": n, "due": "YYYY-MM-DD"}；答对进一盒，答错回第 0 盒。返回新的 card。"""
    box = int(card.get("box", 0))
    box = min(box + 1, len(INTERVALS) - 1) if known else 0
    due = today + datetime.timedelta(days=INTERVALS[box])
    return {"box": box, "due": due.isoformat(), "seen": int(card.get("seen", 0)) + 1, "last": today.isoformat()}


def pick_next(words, cards, today, book, avoid=None, new_per_day=20, new_today=0):
    """先复习到期的（盒子小的优先），再学新词（每天限量）；都没有返回 None。words: [(词, 释义)]"""
    t = today.isoformat()
    due, fresh = [], []
    for w, m in words:
        c = cards.get(card_key(book, w))
        if c is None:
            fresh.append((w, m))
        elif c.get("due", t) <= t:
            due.append((c.get("box", 0), c.get("due", t), w, m))
    due.sort()
    for b, d, w, m in due:
        if w != avoid:
            return (w, m)
    if new_today < new_per_day:
        for w, m in fresh:
            if w != avoid:
                return (w, m)
    if due:
        return (due[0][2], due[0][3])
    return None


def parse_wordlist(text):
    """自定义词表：每行「单词,释义」或「单词<Tab>释义」；# 开头是注释。Excel 另存的引号、多余逗号、表头行都认。"""
    out = []
    for line in (text or "").splitlines():
        line = line.strip().lstrip("\ufeff")
        if not line or line.lstrip('"').startswith("#"):
            continue
        for sep in ("\t", ",", "，"):
            if sep in line:
                w, m = line.split(sep, 1)
                w, m = w.strip().strip('"'), m.strip().rstrip(",\t ").strip('"').strip()
                if w and m and not (w in ("单词", "word") and m in ("释义", "meaning")):
                    out.append((w, m))
                break
    return out


TEMPLATE = ("# 单词导入模板：在下面接着加，一行一个单词，左边单词、右边释义，改完直接保存（Excel 打开就是两列）。\r\n"
            "# 以 # 开头的行不会导入。下面三个是示例，不要可以删掉。\r\n"
            "单词,释义\r\n"
            "clearance,净高\r\n"
            "cable tray,电缆桥架\r\n"
            "as-built,竣工的\r\n")


def _csv_cell(v):
    v = "%s" % v
    return '"%s"' % v.replace('"', '""') if any(c in v for c in ',"\n') else v


def export_rows(cards, books):
    """学过的单词 → CSV 文本：单词, 释义, 词书, 掌握程度, 认过几次, 上次学习, 下次复习。"""
    rows = [("单词", "释义", "词书", "掌握程度", "认过几次", "上次学习", "下次复习")]
    means = dict((card_key(b, w), m) for b, ws in books.items() for w, m in ws)
    for k in sorted(cards):
        book, _, word = k.partition("|")
        c = cards[k]
        box = int(c.get("box", 0))
        rows.append((word, means.get(k, ""), book, "已掌握" if box >= 4 else ("学习中" if box else "还不熟"),
                     c.get("seen", 1), c.get("last", ""), c.get("due", "")))
    return "".join(",".join(_csv_cell(v) for v in r) + "\r\n" for r in rows)


def progress(words, cards, book):
    """→ (学过的, 已掌握(盒≥4), 总数)"""
    learned = mastered = 0
    for w, m in words:
        c = cards.get(card_key(book, w))
        if c:
            learned += 1
            if c.get("box", 0) >= 4:
                mastered += 1
    return learned, mastered, len(words)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
import io
import System
from System.Windows import Visibility, SystemParameters
from System.Windows.Threading import DispatcherTimer
from pyrevit import forms

# @include _shared/thl_panel.py
# @include _shared/thl_voice.py

KEY = "word-float"

XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Width="280" SizeToContent="Height" WindowStyle="None" AllowsTransparency="True" Background="Transparent"
        ResizeMode="NoResize" ShowInTaskbar="False" FontSize="13">
  <Border x:Name="card" Background="#F7FFFFFF" CornerRadius="10" Padding="12,8" BorderBrush="#D8DDE5" BorderThickness="1">
    <StackPanel>
      <DockPanel x:Name="header" Background="Transparent">
        <Button x:Name="btn_close" DockPanel.Dock="Right" Content="✕" Width="22" Background="Transparent" Foreground="#5F6B7A" BorderThickness="0"/>
        <Button x:Name="btn_menu" DockPanel.Dock="Right" Content="⋯" Width="22" Background="Transparent" Foreground="#5F6B7A" BorderThickness="0"/>
        <TextBlock x:Name="book_name" Foreground="#5F6B7A" FontSize="11" VerticalAlignment="Center"/>
      </DockPanel>
      <TextBlock x:Name="word" FontSize="22" FontWeight="Bold" Foreground="#1D232B" TextWrapping="Wrap" Margin="0,6,0,2" Cursor="Hand"/>
      <TextBlock x:Name="meaning" FontSize="15" Foreground="#006EDC" TextWrapping="Wrap" Text="点单词看释义"/>
      <StackPanel x:Name="actions" Orientation="Horizontal" Margin="0,8,0,0">
        <Button x:Name="btn_yes" Content="认识" Padding="10,2" Margin="0,0,6,0"/>
        <Button x:Name="btn_no" Content="不认识" Padding="10,2" Margin="0,0,6,0"/>
        <Button x:Name="btn_say" Content="🔊" Padding="6,2"/>
      </StackPanel>
      <TextBlock x:Name="stat" Foreground="#5F6B7A" FontSize="11" Margin="0,6,0,0"/>
    </StackPanel>
  </Border>
</Window>"""


class WordWin(forms.WPFWindow):
    def __init__(self):
        forms.WPFWindow.__init__(self, XAML, literal_string=True, handle_esc=False)
        self.data = panel_load(KEY, {})
        self.data.setdefault("cards", {})
        self.data.setdefault("custom", {})
        self.data.setdefault("book", "BIM 与 Revit")
        self.data.setdefault("auto", 0)
        self.cur, self.revealed, self.after_fail = None, False, False
        self.run = 0
        self.voice = None
        wa = SystemParameters.WorkArea
        pos = self.data.get("pos")
        if pos and wa.Left - 50 <= pos[0] <= wa.Right - 50 and wa.Top - 50 <= pos[1] <= wa.Bottom - 50:
            self.Left, self.Top = pos[0], pos[1]
        else:
            self.Left, self.Top = wa.Left + 40, wa.Bottom - 220
        self.header.MouseLeftButtonDown += panel_safe(lambda s, e: self.DragMove(), None)
        self.LocationChanged += panel_safe(lambda s, e: self.data.__setitem__("pos", [self.Left, self.Top]), None)
        self.word.MouseLeftButtonDown += panel_safe(lambda s, e: self.reveal(), self.err)
        self.btn_yes.Click += panel_safe(lambda s, e: self.answer(True), self.err)
        self.btn_no.Click += panel_safe(lambda s, e: self.answer(False), self.err)
        self.btn_say.Click += panel_safe(lambda s, e: self.say(), self.err)
        self.btn_close.Click += panel_safe(lambda s, e: self.Close(), None)
        self.btn_menu.Click += panel_safe(self.menu, self.err)
        self.Closed += panel_safe(self.on_closed, None)
        self.timer = DispatcherTimer()
        self.timer.Tick += panel_safe(self.auto_tick, self.err)
        self.apply_auto()
        self.next_word()

    def err(self, ex):
        self.stat.Text = "出错了：%s" % ex

    def books(self):
        b = dict((k, v) for k, v in BOOKS.items())
        for k, v in self.data["custom"].items():
            b[k] = [tuple(x) for x in v]
        return b

    def words(self):
        bs = self.books()
        if self.data["book"] not in bs:
            self.data["book"] = "BIM 与 Revit"
        return bs[self.data["book"]]

    def today_new(self):
        d = self.data.get("new_day") or {}
        return int(d.get(datetime.date.today().isoformat(), 0))

    def next_word(self):
        ws = self.words()
        avoid = self.cur[0] if self.cur else None
        self.cur = pick_next(ws, self.data["cards"], datetime.date.today(), self.data["book"], avoid,
                             new_today=self.today_new())
        self.revealed = False
        self.book_name.Text = self.data["book"]
        if self.cur is None:
            self.word.Text = "今天学完了"
            self.meaning.Text = "明天再来，或在 ⋯ 里换一本词书"
        else:
            self.word.Text = self.cur[0]
            self.meaning.Text = "点单词看释义"
            self.meaning.Foreground = System.Windows.Media.Brushes.Gray
        l, m, n = progress(ws, self.data["cards"], self.data["book"])
        self.stat.Text = "学过 %d / %d · 掌握 %d · 今天新学 %d" % (l, n, m, self.today_new())

    def reveal(self):
        if self.cur is None:
            return
        self.revealed = True
        self.meaning.Text = self.cur[1]
        self.meaning.Foreground = System.Windows.Media.SolidColorBrush(
            System.Windows.Media.ColorConverter.ConvertFromString("#006EDC"))

    def answer(self, known):
        if self.cur is None:
            return
        if self.after_fail:            # 刚才点了「不认识」，释义已亮出：这次点哪个都只是翻到下一个
            self.after_fail = False
            self.next_word()
            return
        k = card_key(self.data["book"], self.cur[0])
        today = datetime.date.today().isoformat()
        if k not in self.data["cards"]:
            n = self.today_new()
            self.data["new_day"] = {today: n + 1}
        self.data["cards"][k] = review(self.data["cards"].get(k, {}), known, datetime.date.today())
        panel_save(KEY, self.data)
        self.run = self.run + 1 if known else 0
        if not known:
            self.reveal()
            self.after_fail = True
            self.stat.Text = "记住它，点任意按钮继续"
            return
        self.next_word()
        cheer = combo_line(self.run)
        if cheer:
            self.stat.Text = cheer + " · " + self.stat.Text

    def say(self):
        if self.cur is None:
            return
        if self.voice is None:
            self.voice = Voice()
            self.voice.prefer("409")
        if not self.voice.ok:
            self.stat.Text = "这台电脑没有可用的 Windows 语音组件"
            return
        self.voice.speak(self.cur[0].split("(")[0])

    # ---- 自动轮播：先显示单词，过一半时间亮出释义，再换下一个（不计入复习记录）----
    def apply_auto(self):
        self.timer.Stop()
        sec = int(self.data.get("auto") or 0)
        if sec > 0:
            self.timer.Interval = System.TimeSpan.FromSeconds(max(2, sec // 2))
            self.timer.Start()

    def auto_tick(self, s, e):
        if not self.revealed and self.cur is not None:
            self.reveal()
            return
        ws = self.words()
        if ws:
            import random
            self.cur = random.choice(ws)
            self.revealed = False
            self.word.Text = self.cur[0]
            self.meaning.Text = ""

    def menu(self, s, e):
        opts = ["换词书", "导入自己的词表（CSV）", "自动轮播：%s" % ("开" if self.data.get("auto") else "关"),
                "清空当前词书进度", "导出学过的单词（CSV）", "拿一份导入模板（往里加词就行）"]
        ch = forms.CommandSwitchWindow.show(opts, message="摸鱼背单词")
        if not ch:
            return
        if ch == opts[0]:
            names = sorted(self.books().keys())
            b = forms.SelectFromList.show(names, title="选词书")
            if b:
                self.data["book"] = b
        elif ch == opts[1]:
            p = forms.pick_file(file_ext="csv", title="选择词表：每行 单词,释义（UTF-8）")
            if not p:
                return
            try:
                with io.open(p, "r", encoding="utf-8-sig") as f:
                    text = f.read()
            except UnicodeError:            # 中文版 Excel 另存的 CSV 是 GBK
                with io.open(p, "r", encoding="gbk", errors="replace") as f:
                    text = f.read()
            ws = parse_wordlist(text)
            if not ws:
                forms.alert("没读到单词。点 ⋯ 里的「拿一份导入模板」，照着里面的格式加词。", title="摸鱼背单词")
                return
            import os
            name = "我的 · " + os.path.splitext(os.path.basename(p))[0]
            self.data["custom"][name] = [list(x) for x in ws[:5000]]
            self.data["book"] = name
            forms.alert("导入 %d 个单词到「%s」。" % (len(ws), name), title="摸鱼背单词")
        elif ch == opts[2]:
            if self.data.get("auto"):
                self.data["auto"] = 0
            else:
                v = forms.ask_for_string(default="20", prompt="每个单词停留几秒：", title="自动轮播")
                try:
                    self.data["auto"] = max(4, min(600, int(v)))
                except (TypeError, ValueError):
                    return
            self.apply_auto()
        elif ch == opts[3]:
            if forms.alert("清空「%s」的学习进度？" % self.data["book"], yes=True, no=True):
                pre = self.data["book"] + "|"
                self.data["cards"] = dict((k, v) for k, v in self.data["cards"].items() if not k.startswith(pre))
        elif ch == opts[4]:
            if not self.data["cards"]:
                self.stat.Text = "还没有学过的单词，先点几个「认识 / 不认识」"
                return
            if self.save_text("我学过的单词.csv", export_rows(self.data["cards"], self.books())):
                self.stat.Text = "已导出 %d 个学过的单词" % len(self.data["cards"])
            return
        elif ch == opts[5]:
            p = self.save_text("单词导入模板.csv", TEMPLATE)
            if p:
                System.Diagnostics.Process.Start(p)
                self.stat.Text = "模板打开了：加词、保存，再点「导入自己的词表」"
            return
        panel_save(KEY, self.data)
        self.next_word()

    def save_text(self, name, text):
        p = forms.save_file(file_ext="csv", default_name=name)
        if p:
            with io.open(p, "w", encoding="utf-8-sig", newline="") as f:
                f.write(text)
        return p

    def on_closed(self, s, e):
        self.timer.Stop()
        panel_save(KEY, self.data)


def main():
    if panel_existing(KEY):
        return
    w = WordWin()
    panel_owner(w)
    panel_register(KEY, w)
    w.Show()


if __name__ == "__main__":
    main()
