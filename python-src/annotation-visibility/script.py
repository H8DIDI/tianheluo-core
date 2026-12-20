# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "注释可见性\n控制"
__author__ = "尹维喜"
__doc__ = ("读取当前视图全部构件的「注释」参数，按注释值分组；"
           "每个注释值一个勾选框，独立控制该组构件在当前视图的显示/隐藏。"
           "支持备注重命名、窗口置顶、定时逐组播放、进度滑杆。"
           "写操作通过 Revit ExternalEvent 在合法 API 上下文执行，非模态窗口不阻塞界面，"
           "全部改动一次事务提交，Ctrl+Z 可撤销；不弹任何消息框，结果以 JSON 返回。")

# ============================================================
# 依赖与兼容片段（沿用天河落内置 pyrevit 兼容层 + 版本探测写法）
# ============================================================
import sys
import types
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
import System
from pyrevit import revit, DB, forms
# @include _shared/compat.py

# 面板 slot 点击路径可能不注入 UI 全局；自行导入兜底，避免 ExternalEvent 创建失败
try:
    UI
except NameError:
    try:
        clr.AddReference('RevitAPIUI')
        import Autodesk.Revit.UI as _ui_mod
        UI = _ui_mod
    except Exception:
        UI = None

try:
    _thl_json
except NameError:
    import json as _thl_json


# 诊断日志：写文件，不弹窗；记录面板点击路径的执行情况，便于排错
def _diag(msg):
    try:
        appdata = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData)
        p = System.IO.Path.Combine(appdata, "Tianheluo", "Revit2020", "data", "thl_annvis_diag.log")
        with open(p, "a") as f:
            f.write(msg + "\n")
    except Exception:
        pass

EMPTY_LABEL = "（空注释）"
ALIAS_KEY = "@aliases"          # 注册表顶层别名键（避免与 view id 冲突）

_HAS_ID_VALUE = hasattr(DB.ElementId, 'Value')


def eid_int(x):
    return -1 if x is None else thl_eid(x)


def make_eid(n):
    return thl_make_eid(n)


def comment_of(e):
    """取构件「注释」参数文本；中英文参数名都试，取不到返回空串。"""
    p = e.LookupParameter("注释")
    if p is None:
        p = e.LookupParameter("Comments")
    if p is None:
        try:
            p = e.LookupParameter(DB.BuiltInParameter.ALL_MODEL_DESCRIPTION)
        except Exception:
            p = None
    if p is None or not p.HasValue:
        return ""
    if p.StorageType == DB.StorageType.String:
        return (p.AsString() or "").strip()
    return (p.AsValueString() or "").strip()


def is_camera(e):
    """视图专有相机不参与注释分组与可见性控制。"""
    try:
        if e is None:
            return False
        cat = e.Category
        if cat is None:
            return False
        try:
            if thl_eid(cat.Id) == int(DB.BuiltInCategory.OST_Cameras):
                return True
        except Exception:
            pass
        name = (cat.Name or "").strip().lower()
        return name in ("相机", "camera", "cameras")
    except Exception:
        return False


def is_level(e):
    """标高（Levels）不参与注释分组与可见性控制。"""
    try:
        if e is None:
            return False
        cat = e.Category
        if cat is None:
            return False
        try:
            if thl_eid(cat.Id) == int(DB.BuiltInCategory.OST_Levels):
                return True
        except Exception:
            pass
        name = (cat.Name or "").strip().lower()
        return name in ("标高", "level", "levels")
    except Exception:
        return False


def is_nonphysical(e):
    """过滤无类别的视图辅助元素（如 ExtentElem 视图范围框），它们不渲染几何、界面看不到。"""
    try:
        if e is None:
            return True
        if e.Category is None:
            return True
        return False
    except Exception:
        return True


def label_of(raw, aliases):
    """原始注释值 -> 显示名（别名优先；空值显示 EMPTY_LABEL）。"""
    if raw in aliases:
        return aliases[raw]
    return raw if raw else EMPTY_LABEL


def sorted_labels_ex(groups, aliases):
    """按显示名（别名优先）的文字顺序排序。"""
    return sorted(groups.keys(), key=lambda k: (label_of(k, aliases), k))


def sorted_labels(groups):
    """兼容旧调用：无别名时按原始注释文字排序。"""
    return sorted(groups.keys(), key=lambda k: (k is None, str(k)))


# ============================================================
# 持久化状态（挂 .NET AppDomain，跨 thl_run_plugin 调用存活）
# ============================================================
_APP_KEY = "THL_AnnotationVisibility_State_v2"
_domain = System.AppDomain.CurrentDomain


class _State(object):
    def __init__(self):
        self.window = None
        self.ext_event = None
        self.handler = None
        self.request = None       # {"states":..., "groups":..., "done":False, "seq":int}
        self.last_result = None
        self.seq = 0


def _state():
    s = _domain.GetData(_APP_KEY)
    if s is None:
        s = _State()
        _domain.SetData(_APP_KEY, s)
    return s


# ============================================================
# ExternalEventHandler：在 Revit 合法 API 上下文里执行事务
# ============================================================
class _ApplyHandler(object):
    """实现 IExternalEventHandler；Execute 由 Revit 在 Idling 上下文回调。"""
    def __init__(self):
        self._impl = None

    def Execute(self, uiapp):
        s = _state()
        req = s.request
        if not req or req.get("done"):
            return
        try:
            doc = uiapp.ActiveUIDocument.Document
            view = doc.ActiveView
            groups = req["groups"]
            states = req["states"]
            to_hide, to_unhide = [], []
            for label, want in states.items():
                g = groups.get(label)
                if g is None or want is None:
                    continue
                (to_unhide if want else to_hide).extend(g["ids"])
            to_hide = list(dict.fromkeys(to_hide))
            to_unhide = list(dict.fromkeys(to_unhide))

            errors = []
            tx = DB.Transaction(doc, "注释可见性控制")
            tx.Start()
            try:
                if to_unhide:
                    view.UnhideElements(List[DB.ElementId]([make_eid(i) for i in to_unhide]))
                if to_hide:
                    view.HideElements(List[DB.ElementId]([make_eid(i) for i in to_hide]))
                tx.Commit()
            except Exception as ex:
                try:
                    tx.RollBack()
                except Exception:
                    pass
                errors.append(str(ex))
            s.last_result = {
                "committed": not errors,
                "hiddenCount": 0 if errors else len(to_hide),
                "shownCount": 0 if errors else len(to_unhide),
                "errors": errors,
            }
        except Exception as ex:
            s.last_result = {"committed": False, "errors": [str(ex)]}
        finally:
            req["done"] = True

    def GetName(self):
        return "注释可见性应用"


def _ensure_external_event():
    """在 API 上下文里创建 ExternalEvent 并持久化 handler。"""
    s = _state()
    if s.ext_event is not None:
        return True, ""
    try:
        impl = _ApplyHandler()
        try:
            handler = UIExternalEventHandler(impl)
        except NameError:
            class _H(UI.IExternalEventHandler):
                def __init__(self, target):
                    self._t = target
                def Execute(self, uiapp):
                    return self._t.Execute(uiapp)
                def GetName(self):
                    return self._t.GetName()
            handler = _H(impl)
        s.handler = handler
        s.ext_event = UI.ExternalEvent.Create(handler)
        return True, ""
    except Exception as ex:
        return False, str(ex)


# 兼容：优先用 clr 的 __implement__ 生成接口实例（若可用）
try:
    class UIExternalEventHandler(UI.IExternalEventHandler):
        def __init__(self, target):
            self._t = target
        def Execute(self, uiapp):
            return self._t.Execute(uiapp)
        def GetName(self):
            return self._t.GetName()
except Exception:
    UIExternalEventHandler = None


# ============================================================
# 纯逻辑：分组 + 可见性 + 别名持久化
# ============================================================
def _registry_path(doc):
    try:
        from pyrevit import script
        return script.get_document_data_file("thl_annotation_visibility", "json")
    except Exception:
        import os
        return os.path.join(os.path.dirname(doc.PathName) or os.getcwd(),
                            "_thl_annotation_visibility_{0}.json".format(doc.Title))


def _load_registries(doc):
    path = _registry_path(doc)
    try:
        import io
        with io.open(path, "r", encoding="utf-8") as f:
            data = _thl_json.load(f)
        return data if isinstance(data, dict) else {}
    except Exception:
        return {}


def _save_registries(doc, regs):
    path = _registry_path(doc)
    try:
        import io
        with io.open(path, "w", encoding="utf-8") as f:
            _thl_json.dump(regs, f, ensure_ascii=False, indent=1)
    except Exception:
        pass


def _registry_for(doc, view):
    key = str(eid_int(view.Id))
    regs = _load_registries(doc)
    reg = regs.get(key)
    if not isinstance(reg, dict):
        reg = {}
        regs[key] = reg
    return regs, reg, key


def _load_aliases(doc):
    """读取备注别名映射：{原始注释值: 显示名}。"""
    regs = _load_registries(doc)
    a = regs.get(ALIAS_KEY)
    return dict(a) if isinstance(a, dict) else {}


def _save_alias(doc, raw, name):
    """保存单个别名；name 为空则清除该别名（恢复原始注释文字）。"""
    regs = _load_registries(doc)
    a = regs.get(ALIAS_KEY)
    if not isinstance(a, dict):
        a = {}
        regs[ALIAS_KEY] = a
    name = (name or "").strip()
    if name:
        a[raw] = name
    else:
        a.pop(raw, None)
    _save_registries(doc, regs)
    return a


def collect_groups(doc, view):
    """按注释值分组当前视图构件（含已隐藏的），返回 (groups, total, warnings)。"""
    groups = {}
    warnings = []
    regs, registry, view_key = _registry_for(doc, view)
    registry = dict((int(k), v) for k, v in registry.items() if str(k).lstrip("-").isdigit())

    col = DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType()
    for e in col:
        if is_camera(e) or is_level(e) or is_nonphysical(e):
            continue
        iid = eid_int(e.Id)
        raw = comment_of(e)
        cat = ""
        try:
            cat = e.Category.Name if e.Category is not None else ""
        except Exception:
            pass
        registry[iid] = {"comment": raw, "cat": cat}

    for dead in [iid for iid in registry.keys()
                 if (doc.GetElement(make_eid(iid)) is None
                     or is_camera(doc.GetElement(make_eid(iid)))
                     or is_level(doc.GetElement(make_eid(iid)))
                     or is_nonphysical(doc.GetElement(make_eid(iid))))]:
        del registry[dead]

    for iid, meta in registry.items():
        el = doc.GetElement(make_eid(iid))
        if el is None or is_camera(el) or is_level(el) or is_nonphysical(el):
            continue
        # 实时刷新注释值：用户调整注释后立即反映，不用缓存旧值
        raw = comment_of(el)
        cat = ""
        try:
            cat = el.Category.Name if el.Category is not None else ""
        except Exception:
            pass
        meta["comment"] = raw
        meta["cat"] = cat
        label = raw if raw else EMPTY_LABEL
        g = groups.get(label)
        if g is None:
            g = {"key": raw, "ids": [], "cat": cat, "visible": 0}
            groups[label] = g
        if not g["cat"] and cat:
            g["cat"] = cat
        g["ids"].append(iid)
        try:
            if not el.IsHidden(view):
                g["visible"] += 1
        except Exception as ex:
            warnings.append("IsHidden({0}): {1}".format(iid, ex))

    regs[view_key] = registry
    _save_registries(doc, regs)
    return groups, sum(len(g["ids"]) for g in groups.values()), warnings


def apply_states(doc, view, groups, states):
    """在单事务内按 states 切换可见性；仅在 API 上下文调用。"""
    to_hide, to_unhide = [], []
    skipped = []
    for label, want in states.items():
        g = groups.get(label)
        if g is None:
            skipped.append("未知注释组: {0}".format(label))
            continue
        if want is None:
            skipped.append("三态未改动: {0}".format(label))
            continue
        (to_unhide if want else to_hide).extend(g["ids"])
    to_hide = list(dict.fromkeys(to_hide))
    to_unhide = list(dict.fromkeys(to_unhide))

    errors = []
    tx = DB.Transaction(doc, "注释可见性控制")
    tx.Start()
    try:
        if to_unhide:
            view.UnhideElements(List[DB.ElementId]([make_eid(i) for i in to_unhide]))
        if to_hide:
            view.HideElements(List[DB.ElementId]([make_eid(i) for i in to_hide]))
        tx.Commit()
    except Exception as ex:
        try:
            tx.RollBack()
        except Exception:
            pass
        errors.append("事务失败: {0}".format(ex))
    return {
        "hiddenCount": 0 if errors else len(to_hide),
        "shownCount": 0 if errors else len(to_unhide),
        "errors": errors,
        "skipped": skipped,
        "committed": not errors,
    }


def groups_json(groups, aliases=None):
    aliases = aliases or {}
    out = []
    for label in sorted_labels_ex(groups, aliases):
        g = groups[label]
        n = len(g["ids"])
        out.append({
            "comment": label,
            "displayName": label_of(label, aliases),
            "count": n,
            "visible": g["visible"],
            "hidden": n - g["visible"],
            "categorySample": g["cat"],
            "state": (g["visible"] == n),  # 两态：全部可见=True，其余=False（无半选）
        })
    return out


# ============================================================
# WPF 界面（非模态；所有写操作只 Raise ExternalEvent，绝不直接开事务）
# ============================================================
XAML = '''<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="注释可见性控制" Height="660" Width="640"
        WindowStartupLocation="CenterScreen" MinHeight="420" MinWidth="500">
  <Grid Margin="12">
    <Grid.RowDefinitions>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="*"/>
      <RowDefinition Height="Auto"/>
      <RowDefinition Height="Auto"/>
    </Grid.RowDefinitions>
    <TextBlock x:Name="Summary" Grid.Row="0" FontSize="13" FontWeight="Bold" Margin="0,0,0,6"/>
    <TextBlock Grid.Row="1" Text="勾选＝显示该组；改名＝在备注框输入后按回车或离开输入框；相机与无类别辅助元素已忽略。"
               Foreground="#555" TextWrapping="Wrap" Margin="0,0,0,6"/>

    <StackPanel Grid.Row="2" Orientation="Horizontal" Margin="0,0,0,6" VerticalAlignment="Center">
      <CheckBox x:Name="ChkTopmost" Content="窗口置顶" Margin="0,0,14,0" VerticalAlignment="Center"/>
      <TextBlock Text="间隔(秒):" VerticalAlignment="Center" Margin="0,0,4,0"/>
      <TextBox x:Name="IntervalBox" Text="2" Width="46" VerticalAlignment="Center" Margin="0,0,8,0"/>
      <Button x:Name="BtnPlay" Content="播放" Width="62" Height="26" Margin="0,0,6,0"/>
      <Button x:Name="BtnStop" Content="停止" Width="62" Height="26" Margin="0,0,8,0"/>
      <TextBlock x:Name="PlayState" Text="就绪" Foreground="#888" VerticalAlignment="Center"/>
    </StackPanel>

    <StackPanel Grid.Row="3" Orientation="Horizontal" Margin="0,0,0,6" VerticalAlignment="Center">
      <TextBlock Text="进度:" VerticalAlignment="Center" Margin="0,0,6,0"/>
      <Slider x:Name="ProgressSlider" Minimum="0" Maximum="0" SmallChange="1" LargeChange="1"
              TickFrequency="1" IsSnapToTickEnabled="True" Width="360" VerticalAlignment="Center"/>
      <TextBlock x:Name="ProgressLabel" Text="0/0" VerticalAlignment="Center" Margin="10,0,0,0" Foreground="#444"/>
    </StackPanel>

    <ScrollViewer Grid.Row="4" VerticalScrollBarVisibility="Auto" BorderBrush="#CCC" BorderThickness="1" Padding="8">
      <StackPanel x:Name="GroupList"/>
    </ScrollViewer>

    <TextBlock x:Name="Status" Grid.Row="5" Margin="0,6,0,6" Foreground="#444" TextWrapping="Wrap" Text=""/>

    <StackPanel Grid.Row="6" Orientation="Horizontal" HorizontalAlignment="Right">
      <Button x:Name="BtnAllOn" Content="勾选全显" Width="78" Height="28" Margin="0,0,6,0"/>
      <Button x:Name="BtnAllOff" Content="勾选全隐" Width="78" Height="28" Margin="0,0,6,0"/>
      <Button x:Name="BtnShowAllNow" Content="全部显示(立即)" Width="118" Height="28" Margin="0,0,6,0" ToolTip="一键立即显示所有注释组的构件，无需再点应用"/>
      <Button x:Name="BtnApply" Content="应用" Width="62" Height="28" Margin="0,0,6,0"/>
      <Button x:Name="BtnRefresh" Content="刷新" Width="62" Height="28" Margin="0,0,6,0"/>
      <Button x:Name="BtnClose" Content="关闭" Width="60" Height="28"/>
    </StackPanel>
  </Grid>
</Window>'''


class AnnotationVisibilityWindow(forms.WPFWindow):
    def __init__(self, doc, view):
        forms.WPFWindow.__init__(self, XAML, literal_string=True)
        self.doc = doc
        self.view = view
        self.groups = {}
        self.ordered = []
        self.boxes = {}          # raw -> CheckBox
        self.aliasBoxes = {}     # raw -> TextBox
        self.infos = {}          # raw -> TextBlock
        self._handlers = []      # 保持事件处理器引用，避免被 GC
        self._aliases = _load_aliases(doc)
        self._last_seq = 0
        self._progress_n = 0
        self._suppress_slider = False
        self._suppress_alias_save = False
        self._playing = False
        self._play_index = 0

        self.ChkTopmost.Click += self.on_topmost
        self.BtnPlay.Click += self.on_play
        self.BtnStop.Click += self.on_stop
        self.ProgressSlider.ValueChanged += self.on_slider_changed
        self.BtnAllOn.Click += self.on_all_on
        self.BtnAllOff.Click += self.on_all_off
        self.BtnShowAllNow.Click += self.on_show_all_now
        self.BtnApply.Click += self.on_apply
        self.BtnRefresh.Click += self.on_refresh
        self.BtnClose.Click += self.on_close

        # 轮询 ExternalEvent 完成状态（纯 UI 线程操作，不碰 Revit API 写）
        self._timer = System.Windows.Threading.DispatcherTimer()
        self._timer.Interval = System.TimeSpan.FromMilliseconds(300)
        self._timer.Tick += self.on_tick
        self._timer.Start()

        # 播放定时器（间隔由输入框决定）
        self._playTimer = System.Windows.Threading.DispatcherTimer()
        self._playTimer.Interval = System.TimeSpan.FromSeconds(2)
        self._playTimer.Tick += self.on_play_tick

        self.refresh()

    # ---------- 构建界面 ----------
    def refresh(self):
        self._aliases = _load_aliases(self.doc)
        self.groups, total, warns = collect_groups(self.doc, self.view)
        self.ordered = sorted_labels_ex(self.groups, self._aliases)
        self.Summary.Text = "视图：{0}    构件：{1}    注释组：{2}".format(
            self.view.Name, total, len(self.groups))

        self._suppress_slider = True
        try:
            self.ProgressSlider.Maximum = len(self.ordered)
            self.ProgressSlider.Value = self._progress_n
        except Exception:
            pass
        finally:
            self._suppress_slider = False
        self.ProgressLabel.Text = "{0}/{1}".format(self._progress_n, len(self.ordered))

        self._suppress_alias_save = True
        try:
            self.GroupList.Children.Clear()
            self.boxes.clear()
            self.aliasBoxes.clear()
            self.infos.clear()
            for raw in self.ordered:
                g = self.groups[raw]
                n = len(g["ids"])

                row = System.Windows.Controls.StackPanel()
                row.Orientation = System.Windows.Controls.Orientation.Horizontal
                row.Margin = System.Windows.Thickness(2, 3, 2, 3)

                cb = System.Windows.Controls.CheckBox()
                cb.IsThreeState = False
                cb.Content = "显示"
                cb.Width = 54
                cb.IsChecked = (g["visible"] == n)
                cb.Tag = raw
                cb.VerticalAlignment = System.Windows.VerticalAlignment.Center

                tb = System.Windows.Controls.TextBox()
                tb.Text = label_of(raw, self._aliases)
                tb.Width = 150
                tb.Tag = raw
                tb.VerticalAlignment = System.Windows.VerticalAlignment.Center
                tb.ToolTip = "重命名备注（回车或离开输入框生效）"

                info = System.Windows.Controls.TextBlock()
                info.Text = "[{0} 个 · 可见 {1} · 隐藏 {2}]{3}".format(
                    n, g["visible"], n - g["visible"],
                    ("    " + g["cat"]) if g["cat"] else "")
                info.Foreground = System.Windows.Media.Brushes.DimGray
                info.VerticalAlignment = System.Windows.VerticalAlignment.Center
                info.Margin = System.Windows.Thickness(10, 0, 0, 0)

                # 别名编辑事件：回车 / 失焦保存；闭包绑定 raw 与 tb
                def _save_alias_of(r, box):
                    if getattr(self, "_suppress_alias_save", False):
                        return
                    txt = box.Text or ""
                    default = label_of(r, {})
                    new = "" if txt.strip() == default else txt
                    if new == (self._aliases.get(r, default)):
                        return  # 无变化，避免无谓刷新
                    self._set_alias(r, new)
                def _mk_lost(r, box):
                    def _h(sender, args):
                        _save_alias_of(r, box)
                    return _h
                def _mk_key(r, box):
                    def _h(sender, args):
                        try:
                            if args.Key == System.Windows.Input.Key.Return:
                                _save_alias_of(r, box)
                        except Exception:
                            pass
                    return _h
                h_lost = _mk_lost(raw, tb)
                h_key = _mk_key(raw, tb)
                self._handlers.append(h_lost)
                self._handlers.append(h_key)
                tb.LostFocus += h_lost
                tb.KeyDown += h_key

                row.Children.Add(cb)
                row.Children.Add(tb)
                row.Children.Add(info)
                self.GroupList.Children.Add(row)
                self.boxes[raw] = cb
                self.aliasBoxes[raw] = tb
                self.infos[raw] = info
        finally:
            self._suppress_alias_save = False

        if not getattr(self, "_applied_msg", ""):
            self.Status.Text = ("已读取；警告 {0} 条".format(len(warns))) if warns else "已读取当前视图全部注释。"

    def _set_alias(self, raw, name):
        self._aliases = _save_alias(self.doc, raw, name)
        self._applied_msg = ""
        self.Status.Text = "备注已更新，正在刷新排序…"
        self.refresh()

    def checkbox_states(self):
        out = {}
        for raw, cb in self.boxes.items():
            out[raw] = bool(cb.IsChecked)
        return out

    # ---------- 提交（唯一写入口，全部走 ExternalEvent） ----------
    def _submit(self, states, message):
        s = _state()
        if s.ext_event is None:
            self.Status.Text = "错误：ExternalEvent 未就绪，无法应用；请用 MCP apply 模式。"
            return
        s.seq += 1
        s.request = {"states": states, "groups": self.groups, "done": False, "seq": s.seq}
        s.last_result = None
        self._last_seq = s.seq
        self._applied_msg = ""
        self.Status.Text = message
        s.ext_event.Raise()

    def progress_states(self, n):
        """前 n 组显示、其余隐藏；n 按界面排序后的顺序计。"""
        n = max(0, min(int(n), len(self.ordered)))
        out = {}
        for i, raw in enumerate(self.ordered):
            out[raw] = (i < n)
        return out

    def apply_progress(self, n, message=None):
        n = max(0, min(int(n), len(self.ordered)))
        self._progress_n = n
        states = self.progress_states(n)
        for raw, cb in self.boxes.items():
            cb.IsChecked = states.get(raw, False)
        self._suppress_slider = True
        try:
            self.ProgressSlider.Value = n
        except Exception:
            pass
        finally:
            self._suppress_slider = False
        self.ProgressLabel.Text = "{0}/{1}".format(n, len(self.ordered))
        self._submit(states, message or ("已提交进度 {0}/{1}…".format(n, len(self.ordered))))

    # ---------- 按钮事件 ----------
    def on_topmost(self, sender, args):
        self.Topmost = bool(self.ChkTopmost.IsChecked)
        self.Status.Text = "窗口置顶已" + ("开启" if self.Topmost else "关闭") + "。"

    def on_play(self, sender, args):
        if not self.ordered:
            self.Status.Text = "没有注释组，无法播放。"
            return
        try:
            sec = float(self.IntervalBox.Text or "2")
        except Exception:
            sec = 2.0
        if sec < 0.2:
            sec = 0.2
        if sec > 60:
            sec = 60.0
        try:
            self._playTimer.Stop()
        except Exception:
            pass
        self._playTimer.Interval = System.TimeSpan.FromSeconds(sec)
        self._play_index = 0
        self._playing = True
        self.PlayState.Text = "播放中"
        self.BtnPlay.Content = "播放中…"
        self.apply_progress(0, "播放开始：全部隐藏，间隔 {0} 秒…".format(sec))
        self._playTimer.Start()

    def on_play_tick(self, sender, args):
        if not self._playing:
            return
        # 上一个请求未完成则跳过本拍，避免覆盖
        s = _state()
        if s.request is not None and not s.request.get("done"):
            return
        self._play_index += 1
        if self._play_index > len(self.ordered):
            self.on_stop(sender, args)
            self.Status.Text = "播放完成：全部显示。"
            return
        self.apply_progress(self._play_index,
                            "播放 {0}/{1}…".format(self._play_index, len(self.ordered)))

    def on_stop(self, sender, args):
        self._playing = False
        self._playTimer.Stop()
        self.PlayState.Text = "已停止"
        self.BtnPlay.Content = "播放"

    def on_slider_changed(self, sender, args):
        if getattr(self, "_suppress_slider", False):
            return
        if self._playing:
            self.on_stop(sender, args)
        try:
            n = int(sender.Value)
        except Exception:
            return
        self.apply_progress(n)

    def on_all_on(self, sender, args):
        for cb in self.boxes.values():
            cb.IsChecked = True
        self._applied_msg = ""
        self.Status.Text = "已勾选全部组为「显示」，点「应用」提交。"

    def on_all_off(self, sender, args):
        for cb in self.boxes.values():
            cb.IsChecked = False
        self._applied_msg = ""
        self.Status.Text = "已勾选全部组为「隐藏」，点「应用」提交。"

    def on_apply(self, sender, args):
        self._submit(self.checkbox_states(), "已提交到 Revit，正在应用…")

    def on_show_all_now(self, sender, args):
        if self._playing:
            self.on_stop(sender, args)
        self.apply_progress(len(self.ordered), "已提交：显示全部构件…")

    def on_tick(self, sender, args):
        s = _state()
        req = s.request
        if req is None or not req.get("done"):
            return
        if req.get("seq") != getattr(self, "_last_seq", -1):
            return
        r = s.last_result or {}
        if r.get("committed"):
            self._applied_msg = "1"
            self.Status.Text = "已提交：显示 {0} 个，隐藏 {1} 个。Ctrl+Z 可撤销。".format(
                r.get("shownCount", 0), r.get("hiddenCount", 0))
            self._applied_msg = self.Status.Text
            try:
                self.refresh()
            except Exception:
                pass
            self.Status.Text = self._applied_msg
        else:
            self.Status.Text = "未提交，错误：" + "；".join(r.get("errors", ["未知错误"]))
        s.request = None

    def on_refresh(self, sender, args):
        self._applied_msg = ""
        self.refresh()

    def on_close(self, sender, args):
        self.on_stop(sender, args)
        try:
            self._timer.Stop()
        except Exception:
            pass
        s = _state()
        s.window = None
        self.Close()


# ============================================================
# 入口
#   mode = ui      打开 WPF 面板（非模态，写走 ExternalEvent）
#   mode = inspect 只读取，不开界面，返回 JSON
#   mode = apply   按 states 应用（API 上下文直接事务），返回 JSON
#   mode = rename  设置备注别名：params={raw, name}
#   mode = window_state 查询窗口是否存活
# ============================================================
def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    p = globals().get("params") or {}
    mode = p.get("mode", "ui")
    _diag("ENTER mode={0} UI={1} doc={2} view={3}".format(
        mode, "ok" if UI is not None else "NONE",
        getattr(doc, "Title", "?"), getattr(view, "Name", "?")))

    aliases = _load_aliases(doc)
    groups, total, warns = collect_groups(doc, view)
    base = {
        "view": view.Name,
        "totalElements": total,
        "groupCount": len(groups),
        "groups": groups_json(groups, aliases),
        "aliases": aliases,
        "revitWarnings": warns,
    }

    if mode == "inspect":
        base["mode"] = "inspect"
        return base

    if mode == "rename":
        raw = p.get("raw", "")
        name = p.get("name", "")
        a = _save_alias(doc, raw, name)
        base["mode"] = "rename"
        base["aliases"] = a
        base["groups"] = groups_json(groups, a)
        return base

    if mode == "apply":
        states = p.get("states") or {}
        r = apply_states(doc, view, groups, states)
        base["mode"] = "apply"
        base["apply"] = r
        groups2, total2, warns2 = collect_groups(doc, view)
        base["totalElements"] = total2
        base["groupCount"] = len(groups2)
        base["groups"] = groups_json(groups2, _load_aliases(doc))
        base["revitWarnings"] = warns + warns2
        return base

    if mode == "window_state":
        s = _state()
        w = s.window
        alive = False
        if w is not None:
            try:
                alive = bool(w.IsLoaded)
            except Exception:
                alive = False
        base["mode"] = "window_state"
        base["windowOpen"] = alive
        base["externalEventReady"] = s.ext_event is not None
        if alive:
            try:
                base["windowTitle"] = str(w.Title)
                base["checkboxCount"] = len(w.boxes)
                base["topmost"] = bool(w.Topmost)
                base["playing"] = bool(w._playing)
                base["intervalText"] = str(w.IntervalBox.Text)
                base["sliderMaximum"] = float(w.ProgressSlider.Maximum)
                base["sliderValue"] = float(w.ProgressSlider.Value)
                base["progressLabel"] = str(w.ProgressLabel.Text)
                base["orderedLabels"] = [label_of(r, w._aliases) for r in w.ordered]
                base["aliasBoxCount"] = len(w.aliasBoxes)
            except Exception as ex:
                base["windowProbeError"] = str(ex)
        return base

    # 默认：非模态界面（必须在 API 上下文里创建 ExternalEvent）
    ok, err = _ensure_external_event()
    _diag("EXTERNAL_EVENT ok={0} err={1}".format(ok, err))
    if not ok:
        base["mode"] = "ui_unavailable"
        base["reason"] = "ExternalEvent 创建失败：" + err
        base["hint"] = "请用 mode=apply + states 通过 MCP 控制可见性。"
        return base

    s = _state()
    old = s.window
    if old is not None:
        try:
            old.on_stop(None, None)
        except Exception:
            pass
        try:
            old._timer.Stop()
        except Exception:
            pass
        try:
            old.Close()
        except Exception:
            pass
    s.window = None
    try:
        win = AnnotationVisibilityWindow(doc, view)
        s.window = win
        win.show()
        base["mode"] = "ui"
        base["windowOpened"] = True
        _diag("WINDOW_OPENED OK")
    except Exception as ex:
        _diag("WINDOW_ERROR {0}: {1}".format(type(ex).__name__, ex))
        base["mode"] = "ui_error"
        base["reason"] = "{0}: {1}".format(type(ex).__name__, ex)
    return base


try:
    result = main()
except Exception as _ex:
    import traceback as _tb
    _diag("FATAL {0}: {1}\n{2}".format(type(_ex).__name__, _ex, _tb.format_exc()))
    result = {"mode": "error", "error": "{0}: {1}".format(type(_ex).__name__, _ex)}
