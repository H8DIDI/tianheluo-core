# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "摸鱼资讯"
__author__ = "tianheluo"
__doc__ = ("在 Revit 旁边开一个小窗看资讯：科技、建筑设计、BIM、新闻等 RSS 频道，可自己添加订阅源。\n"
           "看摘要、标已读、复制原文链接；可以让电脑朗读（用 Windows 自带语音）。按 Esc 一键藏起来，再点按钮又出来。\n"
           "只读：不碰模型。需要联网：只访问你订阅的 RSS 地址。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re

# (分组, 名称, 地址)  地址都是各网站公开的 RSS/Atom 订阅地址
# 第一次打开默认订阅这些；以后版本新加的默认源会自动补进来（用户删过的不再加回）
DEFAULT_FEEDS = [
    ("科技", "少数派", "https://sspai.com/feed"),
    ("科技", "IT之家", "https://www.ithome.com/rss/"),
    ("科技", "爱范儿", "https://www.ifanr.com/feed"),
    ("科技", "36氪", "https://36kr.com/feed"),
    ("科技", "虎嗅", "https://www.huxiu.com/rss/0.xml"),
    ("科技", "Solidot", "https://www.solidot.org/index.rss"),
    ("科技", "阮一峰的网络日志", "https://www.ruanyifeng.com/blog/atom.xml"),
    ("建筑设计", "谷德设计网", "https://www.gooood.cn/feed"),
    ("建筑设计", "ArchDaily", "https://feeds.feedburner.com/Archdaily"),
    ("建筑设计", "Dezeen", "https://www.dezeen.com/feed/"),
    ("BIM", "Autodesk Revit Blog", "https://blogs.autodesk.com/revit/feed/"),
    ("BIM", "Dynamo Blog", "https://dynamobim.org/feed/"),
    ("BIM", "AEC Magazine", "https://aecmag.com/feed/"),
    ("新闻", "中国新闻网 · 滚动", "https://www.chinanews.com.cn/rss/scroll-news.xml"),
    ("新闻", "BBC 中文", "https://feeds.bbci.co.uk/zhongwen/simp/rss.xml"),
    ("海外", "Hacker News", "https://hnrss.org/frontpage"),
    ("海外", "The Verge", "https://www.theverge.com/rss/index.xml"),
]

# 「添加订阅」里可以直接勾选的内置订阅源（不用自己找地址）
EXTRA_FEEDS = [
    ("科技", "极客公园", "https://www.geekpark.net/rss"),
    ("科技", "cnBeta", "https://www.cnbeta.com.tw/backend.php"),
    ("科技", "开源中国 · 资讯", "https://www.oschina.net/news/rss"),
    ("科技", "V2EX", "https://www.v2ex.com/index.xml"),
    ("科技", "GitHub Blog", "https://github.blog/feed/"),
    ("建筑设计", "designboom", "https://www.designboom.com/feed/"),
    ("建筑设计", "Dezeen · 建筑", "https://www.dezeen.com/architecture/feed/"),
    ("建筑设计", "Architizer", "https://architizer.com/blog/feed/"),
    ("建筑设计", "Archinect 新闻", "https://archinect.com/feed/1/news"),
    ("BIM", "buildingSMART", "https://www.buildingsmart.org/feed/"),
    ("BIM", "The Building Coder（Revit API）", "https://jeremytammik.github.io/tbc/a/feed.xml"),
    ("新闻", "FT中文网", "https://www.ftchinese.com/rss/news"),
    ("新闻", "纽约时报中文网", "https://cn.nytimes.com/rss/"),
    ("新闻", "知乎每日精选", "https://www.zhihu.com/rss"),
    ("海外", "Ars Technica", "https://feeds.arstechnica.com/arstechnica/index"),
    ("海外", "TechCrunch", "https://techcrunch.com/feed/"),
    ("海外", "Wired", "https://www.wired.com/feed/rss"),
]

_TAG = re.compile(r"<[^>]+>")
_WS = re.compile(r"[ \t\r\f\v\u3000\xa0]+")
_ENT = {"&nbsp;": " ", "&amp;": "&", "&lt;": "<", "&gt;": ">", "&quot;": '"', "&#39;": "'", "&apos;": "'",
        "&hellip;": "…", "&mdash;": "—", "&ldquo;": "“", "&rdquo;": "”", "&lsquo;": "‘", "&rsquo;": "’"}


def strip_html(s):
    """HTML 片段 → 纯文本（段落换行保留，空白压缩）。"""
    if not s:
        return ""
    s = re.sub(r"(?is)<(script|style)[^>]*>.*?</\1>", "", s)
    s = re.sub(r"(?i)<br\s*/?>|</p>|</div>|</li>|</h\d>", "\n", s)
    s = _TAG.sub("", s)
    for k, v in _ENT.items():
        s = s.replace(k, v)
    s = re.sub(r"&#(\d+);", lambda m: _chr(int(m.group(1))), s)
    s = re.sub(r"&#x([0-9a-fA-F]+);", lambda m: _chr(int(m.group(1), 16)), s)
    lines = [_WS.sub(" ", l).strip() for l in s.split("\n")]
    out, blank = [], False
    for l in lines:
        if l:
            out.append(l)
            blank = False
        elif not blank and out:
            out.append("")
            blank = True
    return "\n".join(out).strip()


def _chr(n):
    try:
        return chr(n)
    except (ValueError, OverflowError):
        return ""


def summarize(text, limit=160):
    """取开头几句作摘要（不调用 AI）：到句号截断，不超过 limit 字。"""
    t = " ".join(l for l in text.split("\n") if l.strip())
    if len(t) <= limit:
        return t
    cut = t[:limit]
    best = max(cut.rfind(p) for p in "。！？.!?；")
    if best >= limit * 0.5:
        return cut[:best + 1]
    return cut.rstrip() + "…"


_MONTHS = {"jan": 1, "feb": 2, "mar": 3, "apr": 4, "may": 5, "jun": 6, "jul": 7, "aug": 8, "sep": 9, "oct": 10,
           "nov": 11, "dec": 12}


def parse_time(s):
    """RSS(RFC 822) 或 Atom(ISO 8601) 时间 → 'YYYY-MM-DD HH:MM'（按原时区，不换算）；认不出返回 ''。"""
    s = (s or "").strip()
    m = re.match(r"(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})", s)
    if m:
        return "%s-%s-%s %s:%s" % m.groups()
    m = re.search(r"(\d{1,2})\s+([A-Za-z]{3})[a-z]*\s+(\d{4})\s+(\d{1,2}):(\d{2})", s)
    if m and m.group(2).lower() in _MONTHS:
        return "%s-%02d-%02d %02d:%s" % (m.group(3), _MONTHS[m.group(2).lower()], int(m.group(1)),
                                         int(m.group(4)), m.group(5))
    m = re.match(r"(\d{4})-(\d{2})-(\d{2})", s)
    if m:
        return "%s-%s-%s 00:00" % m.groups()
    return ""


def merge_items(old, new, limit=200):
    """按链接去重，新抓到的覆盖旧的；按时间倒序，最多 limit 条。"""
    seen = {}
    for it in list(old) + list(new):
        seen[it.get("link") or it.get("title")] = it
    items = list(seen.values())
    items.sort(key=lambda it: it.get("time") or "", reverse=True)
    return items[:limit]


def valid_feed_url(u):
    return bool(re.match(r"^https?://[^\s/]+\.[^\s/]+(/\S*)?$", (u or "").strip()))


def sync_default_feeds(cfg, defaults):
    """把还没见过的默认源补进订阅列表；用户删过的（已见过）不加回。返回新增个数。"""
    feeds = cfg.setdefault("feeds", [])
    seen = set(cfg.get("seen_defaults") or [f["url"] for f in feeds])
    have = set(f["url"] for f in feeds)
    added = 0
    for g, n, u in defaults:
        if u not in seen and u not in have:
            feeds.append({"group": g, "name": n, "url": u})
            have.add(u)
            added += 1
        seen.add(u)
    cfg["seen_defaults"] = sorted(seen)
    return added


def catalog_choices(feeds, catalog):
    """内置源里还没订阅的，按 (显示名, (分组, 名称, 地址)) 列出。"""
    have = set(f["url"] for f in feeds)
    return [("%s · %s" % (g, n), (g, n, u)) for g, n, u in catalog if u not in have]


def speech_text(title, summary, limit=600):
    return (title + "。" + summary)[:limit]


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference("PresentationFramework")
clr.AddReference("PresentationCore")
clr.AddReference("WindowsBase")
clr.AddReference("System.Xml")
# Revit 2025+（.NET 8）里 WebClient / ServicePointManager 在单独的程序集；2018–2024（.NET Framework）里本来就有
# System.Uri 在 .NET 8 里也单独放在 System.Private.Uri，不引用就报「'System' object has no attribute 'Uri'」
for _asm in ("System.Private.Uri", "System.Runtime", "System.Net.WebClient", "System.Net.ServicePoint",
             "System.Net.Requests", "System.Net.Primitives"):
    try:
        clr.AddReference(_asm)
    except Exception:
        pass
import time
import System
from System.Windows import Visibility, Clipboard
from System.Windows.Controls import ListBoxItem, TextBlock, StackPanel
from System.Windows.Media import Brushes
from pyrevit import forms


def make_uri(url):
    """各版本 Revit 都能用的 System.Uri（2025+ 里命名空间上可能拿不到，就按类型名找）。"""
    try:
        return System.Uri(url)
    except AttributeError:
        for name in ("System.Uri, System.Private.Uri", "System.Uri, System.Runtime", "System.Uri, System"):
            t = System.Type.GetType(name)
            if t is not None:
                return System.Activator.CreateInstance(t, url)
        raise

# @include _shared/thl_panel.py
# @include _shared/thl_voice.py

KEY = "news-nook"

XAML = """
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="摸鱼资讯（Esc 一键藏起）" Width="860" Height="540" MinWidth="560" MinHeight="320"
        Background="#1E1F24" Foreground="#E6E6E6" FontSize="13" ShowInTaskbar="False">
  <Grid Margin="8">
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width="170"/>
      <ColumnDefinition Width="300"/>
      <ColumnDefinition Width="*"/>
    </Grid.ColumnDefinitions>
    <Grid.RowDefinitions>
      <RowDefinition Height="*"/>
      <RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>
    <ListBox x:Name="feeds" Grid.Column="0" Background="#24262D" Foreground="#E6E6E6" BorderThickness="0"/>
    <ListBox x:Name="items" Grid.Column="1" Margin="6,0" Background="#24262D" Foreground="#E6E6E6" BorderThickness="0"
             ScrollViewer.HorizontalScrollBarVisibility="Disabled"/>
    <DockPanel Grid.Column="2">
      <StackPanel DockPanel.Dock="Bottom" Orientation="Horizontal" Margin="0,6,0,0">
        <Button x:Name="btn_read" Content="朗读" Padding="10,3" Margin="0,0,6,0"/>
        <Button x:Name="btn_stop" Content="停止" Padding="10,3" Margin="0,0,6,0"/>
        <Button x:Name="btn_copy" Content="复制原文链接" Padding="10,3"/>
      </StackPanel>
      <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="10,0,4,0">
          <TextBlock x:Name="title" FontSize="17" FontWeight="Bold" TextWrapping="Wrap"/>
          <TextBlock x:Name="meta" Foreground="#9AA0A6" Margin="0,4,0,8"/>
          <TextBlock x:Name="summary" Foreground="#7FD1AE" TextWrapping="Wrap" Margin="0,0,0,10"/>
          <TextBox x:Name="content" TextWrapping="Wrap" IsReadOnly="True" BorderThickness="0"
                   Background="Transparent" Foreground="#D0D0D0"/>
        </StackPanel>
      </ScrollViewer>
    </DockPanel>
    <DockPanel Grid.Row="1" Grid.ColumnSpan="3" Margin="0,8,0,0">
      <Button x:Name="btn_refresh" DockPanel.Dock="Right" Content="刷新" Padding="10,3" Margin="6,0,0,0"/>
      <Button x:Name="btn_unread" DockPanel.Dock="Right" Content="只看未读" Padding="10,3" Margin="6,0,0,0"/>
      <Button x:Name="btn_del" DockPanel.Dock="Right" Content="删除订阅" Padding="10,3" Margin="6,0,0,0"/>
      <Button x:Name="btn_add" DockPanel.Dock="Right" Content="添加订阅" Padding="10,3" Margin="6,0,0,0"/>
      <TextBlock x:Name="status" Foreground="#9AA0A6" VerticalAlignment="Center" TextTrimming="CharacterEllipsis"/>
    </DockPanel>
  </Grid>
</Window>"""

ALL = "（全部）"


class Nook(forms.WPFWindow):
    def __init__(self):
        forms.WPFWindow.__init__(self, XAML, literal_string=True, handle_esc=False)
        self.cfg = panel_load(KEY + "-settings", None) or {}
        sync_default_feeds(self.cfg, DEFAULT_FEEDS)
        self.cache = panel_load(KEY + "-cache", {})        # url -> [item]
        self.read = set(self.cfg.get("read", []))
        self.only_unread = bool(self.cfg.get("only_unread"))
        self.pending = 0
        self.errors = []
        self.cur = None
        self.voice = None
        self.PreviewKeyDown += panel_safe(self.on_key, self.err)
        self.feeds.SelectionChanged += panel_safe(lambda s, e: self.show_items(), self.err)
        self.items.SelectionChanged += panel_safe(self.on_item, self.err)
        self.btn_refresh.Click += panel_safe(lambda s, e: self.refresh_all(), self.err)
        self.btn_add.Click += panel_safe(self.add_feed, self.err)
        self.btn_del.Click += panel_safe(self.del_feed, self.err)
        self.btn_unread.Click += panel_safe(self.toggle_unread, self.err)
        self.btn_copy.Click += panel_safe(self.copy_link, self.err)
        self.btn_read.Click += panel_safe(self.speak, self.err)
        self.btn_stop.Click += panel_safe(lambda s, e: self.voice and self.voice.stop(), self.err)
        self.Closed += panel_safe(self.on_closed, None)
        self.fill_feeds()
        self.refresh_unread_btn()
        self.timer = System.Windows.Threading.DispatcherTimer()
        self.timer.Interval = System.TimeSpan.FromMinutes(30)
        self.timer.Tick += panel_safe(lambda s, e: self.refresh_all(), self.err)
        self.timer.Start()
        self.refresh_all()

    # ---- 基本 ----
    def err(self, ex):
        self.status.Text = "出错了：%s" % ex

    def on_key(self, s, e):
        if e.Key == System.Windows.Input.Key.Escape:
            e.Handled = True
            if self.voice:
                self.voice.stop()
            self.Hide()          # 再点一次插件按钮就回来

    def save(self):
        self.cfg["read"] = list(self.read)[-3000:]
        self.cfg["only_unread"] = self.only_unread
        panel_save(KEY + "-settings", self.cfg)
        panel_save(KEY + "-cache", self.cache)

    def on_closed(self, s, e):
        self.timer.Stop()
        if self.voice:
            try:
                self.voice.stop()
            except Exception:
                pass
        self.save()

    # ---- 频道 ----
    def fill_feeds(self):
        keep = self.feeds.SelectedItem.Tag if self.feeds.SelectedItem is not None else ALL
        self.feeds.Items.Clear()
        sel = None
        for f in [None] + self.cfg["feeds"]:
            it = ListBoxItem()
            if f is None:
                it.Content, it.Tag = ALL, ALL
            else:
                it.Content, it.Tag = "%s · %s" % (f["group"], f["name"]), f["url"]
                it.ToolTip = f["url"]
            self.feeds.Items.Add(it)
            if it.Tag == keep:
                sel = it
        self.feeds.SelectedItem = sel or self.feeds.Items[0]

    def add_feed(self, s, e):
        CUSTOM = "✎ 自己填 RSS / Atom 地址…"
        opts = catalog_choices(self.cfg["feeds"], DEFAULT_FEEDS + EXTRA_FEEDS)
        labels = [CUSTOM] + [lab for lab, _ in opts]
        picked = forms.SelectFromList.show(labels, title="添加订阅（可多选内置源）", multiselect=True,
                                           button_name="添加", width=420, height=520)
        if not picked:
            return
        by_label = dict(opts)
        new_urls = []
        for lab in picked:
            if lab in by_label:
                g, n, u = by_label[lab]
                self.cfg["feeds"].append({"group": g, "name": n, "url": u})
                new_urls.append(u)
        if CUSTOM in picked:
            url = forms.ask_for_string(default="https://", prompt="RSS / Atom 订阅地址：", title="添加订阅")
            url = (url or "").strip()
            if url and valid_feed_url(url):
                name = forms.ask_for_string(default="", prompt="给它起个名字：", title="添加订阅") or url
                group = forms.ask_for_string(default="我的", prompt="分组：", title="添加订阅") or "我的"
                self.cfg["feeds"].append({"group": group.strip(), "name": name.strip(), "url": url})
                new_urls.append(url)
            elif url and url != "https://":
                self.status.Text = "地址不对：要以 http:// 或 https:// 开头"
        if not new_urls:
            return
        self.save()
        self.fill_feeds()
        for u in new_urls:
            self.fetch(u)

    def del_feed(self, s, e):
        it = self.feeds.SelectedItem
        if it is None or it.Tag == ALL:
            self.status.Text = "先在左边选中要删除的订阅"
            return
        self.cfg["feeds"] = [f for f in self.cfg["feeds"] if f["url"] != it.Tag]
        self.cache.pop(it.Tag, None)
        self.save()
        self.fill_feeds()

    # ---- 抓取（异步，不卡 Revit）----
    def refresh_all(self):
        self.errors = []
        for f in self.cfg["feeds"]:
            self.fetch(f["url"])

    def fetch(self, url):
        try:
            System.Net.ServicePointManager.SecurityProtocol = (
                System.Net.ServicePointManager.SecurityProtocol | System.Net.SecurityProtocolType.Tls12)
        except Exception:
            pass
        wc = System.Net.WebClient()
        wc.Headers.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) THL-NewsNook/0.1")
        disp = self.Dispatcher

        def done(sender, args):
            # 可能在后台线程回调：只做最少的事，再切回界面线程
            try:
                ok = args.Error is None and not args.Cancelled
                data = args.Result if ok else None
                why = "" if ok else str(args.Error.Message if args.Error is not None else "取消")
            except Exception as ex:
                data, why = None, str(ex)

            def ui():
                try:
                    self.on_fetched(url, data, why)
                except Exception as ex:
                    self.err(ex)
            try:
                disp.BeginInvoke(System.Action(ui))
            except Exception:
                pass
        wc.DownloadDataCompleted += done
        self.pending += 1
        self.status.Text = "正在更新 %d 个订阅…" % self.pending
        wc.DownloadDataAsync(make_uri(url))

    def on_fetched(self, url, data, why):
        self.pending = max(0, self.pending - 1)
        name = next((f["name"] for f in self.cfg["feeds"] if f["url"] == url), url)
        if data is None:
            self.errors.append("%s（%s）" % (name, why))
        else:
            try:
                items = self.parse(data, name)
                self.cache[url] = merge_items(self.cache.get(url, []), items, 120)
            except Exception as ex:
                self.errors.append("%s（解析失败：%s）" % (name, ex))
        if self.pending == 0:
            n = sum(len(v) for v in self.cache.values())
            msg = "已更新 %s · 共 %d 条" % (time.strftime("%H:%M"), n)
            if self.errors:
                msg += " · %d 个订阅没取到：%s" % (len(self.errors), "、".join(self.errors[:3]))
            self.status.Text = msg
            self.save()
        self.show_items()

    def parse(self, data, source):
        from System.Xml import XmlDocument, XmlReader, XmlReaderSettings, DtdProcessing
        st = XmlReaderSettings()
        st.DtdProcessing = DtdProcessing.Ignore
        st.XmlResolver = None
        doc = XmlDocument()
        doc.XmlResolver = None
        doc.Load(XmlReader.Create(System.IO.MemoryStream(data), st))
        out = []

        def text_of(node, *names):
            for n in names:
                for c in node.ChildNodes:
                    if c.LocalName == n:
                        if n == "link" and c.Attributes is not None and c.Attributes["href"] is not None:
                            rel = c.Attributes["rel"]
                            if rel is None or rel.Value == "alternate":
                                return c.Attributes["href"].Value
                            continue
                        if c.InnerText:
                            return c.InnerText
            return ""
        nodes = [n for n in doc.GetElementsByTagName("item")] or \
                [n for n in doc.GetElementsByTagName("entry")]
        for n in nodes[:60]:
            title = strip_html(text_of(n, "title")) or "（无标题）"
            link = text_of(n, "link", "guid", "id").strip()
            body = strip_html(text_of(n, "encoded", "content", "description", "summary"))
            out.append({"title": title, "link": link, "source": source,
                        "time": parse_time(text_of(n, "pubDate", "published", "updated", "date")),
                        "body": body[:4000], "summary": summarize(body)})
        return out

    # ---- 列表与阅读 ----
    def current_items(self):
        it = self.feeds.SelectedItem
        url = it.Tag if it is not None else ALL
        if url == ALL:
            allv = []
            for v in self.cache.values():
                allv.extend(v)
            items = merge_items([], allv, 300)
        else:
            items = self.cache.get(url, [])
        if self.only_unread:
            items = [x for x in items if x.get("link") not in self.read]
        return items

    def show_items(self):
        keep = self.cur.get("link") if self.cur else None
        self.items.Items.Clear()
        for x in self.current_items():
            li = ListBoxItem()
            sp = StackPanel()
            t = TextBlock()
            t.Text = x["title"]
            t.TextWrapping = System.Windows.TextWrapping.Wrap
            if x.get("link") in self.read:
                t.Foreground = Brushes.Gray
            m = TextBlock()
            m.Text = "%s  %s" % (x.get("source", ""), (x.get("time") or "")[5:])
            m.Foreground = Brushes.DimGray
            m.FontSize = 11
            sp.Children.Add(t)
            sp.Children.Add(m)
            li.Content = sp
            li.Tag = x
            self.items.Items.Add(li)
            if keep and x.get("link") == keep:
                self.items.SelectedItem = li

    def on_item(self, s, e):
        li = self.items.SelectedItem
        if li is None:
            return
        x = li.Tag
        self.cur = x
        self.title.Text = x["title"]
        self.meta.Text = "%s  %s" % (x.get("source", ""), x.get("time", ""))
        self.summary.Text = ("摘要：" + x["summary"]) if x.get("summary") else ""
        self.content.Text = x.get("body") or "（这个订阅只给了标题，点「复制原文链接」到浏览器里看全文）"
        if x.get("link") and x["link"] not in self.read:
            self.read.add(x["link"])
            try:
                li.Content.Children[0].Foreground = Brushes.Gray
            except Exception:
                pass

    def toggle_unread(self, s, e):
        self.only_unread = not self.only_unread
        self.refresh_unread_btn()
        self.show_items()

    def refresh_unread_btn(self):
        self.btn_unread.Content = "显示全部" if self.only_unread else "只看未读"

    def copy_link(self, s, e):
        if self.cur and self.cur.get("link"):
            Clipboard.SetText(self.cur["link"])
            self.status.Text = "链接已复制，粘贴到浏览器打开"

    def speak(self, s, e):
        if not self.cur:
            return
        if self.voice is None:
            self.voice = Voice()
        if not self.voice.ok:
            self.status.Text = "这台电脑没有可用的 Windows 语音组件，朗读不可用"
            return
        self.voice.speak(speech_text(self.cur["title"], self.cur.get("summary") or self.cur.get("body", "")))


def main():
    if panel_existing(KEY):
        return
    w = Nook()
    panel_owner(w)
    panel_register(KEY, w)
    w.Show()


if __name__ == "__main__":
    main()
