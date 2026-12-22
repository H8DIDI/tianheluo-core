# -*- coding: utf-8 -*-
"""天河落 THL 内置的 pyrevit 兼容层：只实现 Antigravity 脚本用到的那一小部分接口。
这样原样的 pyRevit 脚本可以在没有安装 pyRevit 的电脑上运行。"""
import clr
import sys
import types

clr.AddReference('RevitAPI')
clr.AddReference('THL.Host')
from Autodesk.Revit import DB
try:
    clr.AddReference('RevitAPIUI')
    from Autodesk.Revit import UI
except Exception:   # 仅在 Revit 之外做离线测试时可能没有 UI 程序集
    UI = None
from THL.Host import PyBridge
from System import Array


def _strs(seq):
    """Python 列表 -> .NET string[]（.NET 方法不接受 Python list）"""
    return Array[str]([str(x) for x in seq])


def _uiapp():
    return PyBridge.UIApp


# ---------------------------------------------------------------- revit
revit = types.ModuleType('pyrevit.revit')


class _Tx(object):
    """with revit.Transaction("名称"): ..."""
    def __init__(self, name="天河落", doc=None, **kw):
        self._doc = doc or _uiapp().ActiveUIDocument.Document
        self._name = name
        self._tx = None

    def __enter__(self):
        self._tx = DB.Transaction(self._doc, self._name)
        self._tx.Start()
        return self._tx

    def __exit__(self, et, ev, tb):
        if et is None:
            self._tx.Commit()
        else:
            try:
                self._tx.RollBack()
            except Exception:
                pass
        return False


class _Query(object):
    @staticmethod
    def get_name(elem):
        try:
            return elem.Name
        except Exception:
            return DB.Element.Name.GetValue(elem)


class _RevitModule(types.ModuleType):
    @property
    def uidoc(self):
        return _uiapp().ActiveUIDocument

    @property
    def doc(self):
        return _uiapp().ActiveUIDocument.Document

    @property
    def uiapp(self):
        return _uiapp()


class _TxGroup(object):
    """with revit.TransactionGroup("名称"): ...  正常结束 Assimilate，出错 RollBack。"""
    def __init__(self, name="天河落", doc=None, assimilate=True, **kw):
        self._doc = doc or _uiapp().ActiveUIDocument.Document
        self._name = name
        self._assimilate = assimilate
        self._tg = None

    def __enter__(self):
        self._tg = DB.TransactionGroup(self._doc, self._name)
        self._tg.Start()
        return self._tg

    def __exit__(self, et, ev, tb):
        if et is None:
            if self._assimilate:
                self._tg.Assimilate()
            else:
                self._tg.Commit()
        else:
            try:
                self._tg.RollBack()
            except Exception:
                pass
        return False


class _Selection(object):
    """revit.get_selection() 的返回值：常用的 elements / element_ids / first / is_empty / set_to。"""
    def __init__(self, uidoc):
        self._uidoc = uidoc

    @property
    def element_ids(self):
        return list(self._uidoc.Selection.GetElementIds())

    @property
    def elements(self):
        d = self._uidoc.Document
        return [d.GetElement(i) for i in self._uidoc.Selection.GetElementIds()]

    @property
    def first(self):
        els = self.elements
        return els[0] if els else None

    @property
    def is_empty(self):
        return self._uidoc.Selection.GetElementIds().Count == 0

    def __len__(self):
        return self._uidoc.Selection.GetElementIds().Count

    def __iter__(self):
        return iter(self.elements)

    def set_to(self, items):
        from System.Collections.Generic import List
        ids = List[DB.ElementId]()
        for x in items:
            ids.Add(x if isinstance(x, DB.ElementId) else x.Id)
        self._uidoc.Selection.SetElementIds(ids)


def _get_selection():
    return _Selection(_uiapp().ActiveUIDocument)


def _pick_element(message='', **kw):
    """点选一个构件；Esc 取消返回 None。"""
    uidoc = _uiapp().ActiveUIDocument
    try:
        ref = uidoc.Selection.PickObject(UI.Selection.ObjectType.Element, str(message or '选择构件'))
        return uidoc.Document.GetElement(ref)
    except Exception:
        return None


def _pick_elements(message='', **kw):
    """框选/点选多个构件（完成后点左上角「完成」）；Esc 取消返回空列表。"""
    uidoc = _uiapp().ActiveUIDocument
    try:
        refs = uidoc.Selection.PickObjects(UI.Selection.ObjectType.Element, str(message or '选择构件'))
        return [uidoc.Document.GetElement(r) for r in refs]
    except Exception:
        return []


def _pick_point(message='', **kw):
    try:
        return _uiapp().ActiveUIDocument.Selection.PickPoint(str(message or '点取一个点'))
    except Exception:
        return None


revit = _RevitModule('pyrevit.revit')
revit.Transaction = _Tx
revit.TransactionGroup = _TxGroup
revit.query = _Query
revit.get_selection = _get_selection
revit.pick_element = _pick_element
revit.pick_elements = _pick_elements
revit.pick_point = _pick_point
revit.DB = DB
revit.UI = UI

# ---------------------------------------------------------------- forms
forms = types.ModuleType('pyrevit.forms')


class TemplateListItem(object):
    """可子类化：重写 name 属性来自定义列表里显示的文字。"""
    def __init__(self, orig_item, checked=False, **kw):
        self.item = orig_item
        self.checked = checked

    @property
    def name(self):
        return str(self.item)

    def __str__(self):
        return self.name


def _label(item):
    if isinstance(item, TemplateListItem):
        return item.name
    return str(item)


def _unwrap(item):
    return item.item if isinstance(item, TemplateListItem) else item


def alert(msg, title=None, sub_msg=None, expanded=None, footer='', ok=True, cancel=False,
          yes=False, no=False, retry=False, warn_icon=True, options=None, exitscript=False, **kw):
    text = str(msg)
    if sub_msg:
        text += "\n\n" + str(sub_msg)
    res = PyBridge.Alert(text, title or "天河落", bool(yes), bool(no), bool(cancel))
    if exitscript and not res:
        sys.exit()
    return res


class SelectFromList(object):
    @staticmethod
    def show(items, title='选择', button_name='确定', multiselect=False, name_attr=None, width=None,
             height=None, **kw):
        items = list(items)
        labels = [(_label(i) if name_attr is None else str(getattr(i, name_attr))) for i in items]
        idx = PyBridge.Select(_strs(labels), str(title), str(button_name), bool(multiselect))
        if idx is None:
            return None
        picked = [_unwrap(items[i]) for i in idx]
        if multiselect:
            return picked
        return picked[0] if picked else None


class CommandSwitchWindow(object):
    @staticmethod
    def show(options, message='', **kw):
        labels = [str(o) for o in options]
        i = PyBridge.Choose(_strs(labels), str(message))
        if i < 0:
            return None
        return labels[i]


def ask_for_string(default='', prompt='', title='', **kw):
    return PyBridge.AskString(str(prompt), str(title), str(default))


def pick_folder(title=None, **kw):
    return PyBridge.PickFolder(title or "选择文件夹")


def pick_file(file_ext='', files_filter='', init_dir='', restore_dir=True, multi_file=False, unc_paths=False, title=None, **kw):
    return PyBridge.PickFile(str(file_ext or ''), title or '')


def save_file(file_ext='', files_filter='', init_dir='', default_name='', restore_dir=True, unc_paths=False, title=None, **kw):
    return PyBridge.SaveFile(str(file_ext or ''), str(default_name or ''), title or '')


clr.AddReference('PresentationFramework')
clr.AddReference('PresentationCore')
clr.AddReference('WindowsBase')
clr.AddReference('IronPython.Wpf')
from System.Windows import Window as _Window


class WPFWindow(_Window):
    """XAML 窗口基类（只实现常用部分）：把 XAML 里带 Name 的控件变成实例属性。
    用法与 pyRevit 相同：
        class MyWin(forms.WPFWindow):
            def __init__(self, xaml): forms.WPFWindow.__init__(self, xaml, literal_string=True)"""
    def __init__(self, xaml_source, literal_string=False, handle_esc=True, set_owner=True, **kw):
        import wpf
        from System.IO import StringReader
        _Window.__init__(self)
        if literal_string:
            wpf.LoadComponent(self, StringReader(xaml_source))
        else:
            wpf.LoadComponent(self, xaml_source)
        if handle_esc:
            def _esc(sender, args):
                from System.Windows.Input import Key
                if args.Key == Key.Escape:
                    self.Close()
            self.PreviewKeyDown += _esc

    def show_dialog(self):
        return self.ShowDialog()

    def show(self, modal=False):
        return self.ShowDialog() if modal else self.Show()


class ProgressBar(object):
    def __init__(self, title='', cancellable=False, step=1, **kw):
        self._p = PyBridge.OpenProgress(title, bool(cancellable))

    @property
    def cancelled(self):
        return self._p.Cancelled

    def update_progress(self, new_value, max_value=100):
        self._p.Update(int(new_value), int(max_value))

    def __enter__(self):
        return self

    def __exit__(self, et, ev, tb):
        self.close()
        return False

    def close(self):
        self._p.Close()


def ask_for_one_item(items, default=None, prompt='', title=None, **kw):
    items = list(items)
    if not items:
        return None
    idx = PyBridge.Select(_strs([str(i) for i in items]), str(title or prompt or '选择'), '确定', False)
    if idx is None or len(idx) == 0:
        return None
    return items[idx[0]]


def _select_elements(elems, title, multiple, filterfunc, button_name):
    elems = [e for e in elems if (filterfunc is None or filterfunc(e))]
    elems.sort(key=lambda e: _Query.get_name(e))
    if not elems:
        alert('没有可选的项目。', title=title)
        return [] if multiple else None
    idx = PyBridge.Select(_strs([_Query.get_name(e) for e in elems]), str(title), str(button_name), bool(multiple))
    if idx is None:
        return [] if multiple else None
    picked = [elems[i] for i in idx]
    if multiple:
        return picked
    return picked[0] if picked else None


def select_views(title='选择视图', button_name='确定', multiple=True, filterfunc=None, doc=None, **kw):
    d = doc or _uiapp().ActiveUIDocument.Document
    views = [v for v in DB.FilteredElementCollector(d).OfClass(DB.View) if not v.IsTemplate
             and v.ViewType not in (DB.ViewType.ProjectBrowser, DB.ViewType.SystemBrowser, DB.ViewType.Internal, DB.ViewType.DrawingSheet)]
    return _select_elements(views, title, multiple, filterfunc, button_name)


def select_sheets(title='选择图纸', button_name='确定', multiple=True, filterfunc=None, doc=None, **kw):
    d = doc or _uiapp().ActiveUIDocument.Document
    sheets = [s for s in DB.FilteredElementCollector(d).OfClass(DB.ViewSheet) if not s.IsPlaceholder]
    return _select_elements(sheets, title, multiple, filterfunc, button_name)


def select_levels(title='选择标高', button_name='确定', multiple=True, filterfunc=None, doc=None, **kw):
    d = doc or _uiapp().ActiveUIDocument.Document
    return _select_elements(list(DB.FilteredElementCollector(d).OfClass(DB.Level)), title, multiple, filterfunc, button_name)


def check_selection(exitscript=False, message='请先选中构件再运行。'):
    if _get_selection().is_empty:
        alert(message)
        if exitscript:
            sys.exit()
        return False
    return True


def check_workshared(doc=None, message='这个模型没有启用工作共享。', exitscript=False):
    d = doc or _uiapp().ActiveUIDocument.Document
    if not d.IsWorkshared:
        alert(message)
        if exitscript:
            sys.exit()
        return False
    return True


def toast(message, title='', **kw):
    print(message)


def inform_wip():
    alert('这个功能还在开发中。', exitscript=True)


forms.ask_for_one_item = ask_for_one_item
forms.select_views = select_views
forms.select_sheets = select_sheets
forms.select_levels = select_levels
forms.check_selection = check_selection
forms.check_workshared = check_workshared
forms.toast = toast
forms.inform_wip = inform_wip
forms.TemplateListItem = TemplateListItem
forms.alert = alert
forms.SelectFromList = SelectFromList
forms.CommandSwitchWindow = CommandSwitchWindow
forms.ask_for_string = ask_for_string
forms.pick_folder = pick_folder
forms.ProgressBar = ProgressBar
forms.pick_file = pick_file
forms.save_file = save_file
forms.WPFWindow = WPFWindow

# ---------------------------------------------------------------- script
script = types.ModuleType('pyrevit.script')


class _Logger(object):
    def _w(self, level, msg, *a):
        try:
            text = (str(msg) % a) if a else str(msg)
        except Exception:
            text = str(msg)
        print('[%s] %s' % (level, text))
    def debug(self, m, *a): self._w('DEBUG', m, *a)
    def info(self, m, *a): self._w('INFO', m, *a)
    def warning(self, m, *a): self._w('WARN', m, *a)
    def error(self, m, *a): self._w('ERROR', m, *a)
    def critical(self, m, *a): self._w('CRIT', m, *a)
    def set_level(self, *a): pass


def _get_logger(*a, **k):
    return _Logger()


def _get_document_data_file(file_id, file_ext, add_cmd_name=False):
    d = _uiapp().ActiveUIDocument.Document
    return PyBridge.DataFile(d.Title, str(file_id), str(file_ext))


class _Output(object):
    """script.get_output()：pyRevit 的输出窗口在这里写进插件日志（%AppData%\\Tianheluo\\logs\\<插件>.log），
    不再因为脚本调用它而报错。"""
    def print_md(self, text): print(str(text))
    def print_html(self, text): print(str(text))
    def print_code(self, text): print(str(text))
    def insert_divider(self, *a, **k): print('-' * 40)
    def print_table(self, table_data, columns=None, title='', **kw):
        if title:
            print(str(title))
        if columns:
            print(' | '.join(str(c) for c in columns))
        for row in table_data:
            print(' | '.join(str(c) for c in row))
    def linkify(self, element_ids, title=None, **kw):
        try:
            ids = list(element_ids)
        except TypeError:
            ids = [element_ids]
        return title or ', '.join(str(getattr(i, 'IntegerValue', i)) for i in ids)
    def set_title(self, *a, **k): pass
    def set_width(self, *a, **k): pass
    def set_height(self, *a, **k): pass
    def center(self, *a, **k): pass
    def show(self, *a, **k): pass
    def hide(self, *a, **k): pass
    def close(self, *a, **k): pass
    def freeze(self, *a, **k): pass
    def unfreeze(self, *a, **k): pass
    def update_progress(self, *a, **k): pass
    def log_info(self, m): print('[INFO] ' + str(m))
    def log_warning(self, m): print('[WARN] ' + str(m))
    def log_error(self, m): print('[ERROR] ' + str(m))


class _Config(object):
    """script.get_config()：按名字存在用户目录的 JSON 里，属性读写 + get_option；script.save_config() 落盘。"""
    def __init__(self, name):
        import json, os
        object.__setattr__(self, '_path', PyBridge.DataFile('universal', 'config_' + str(name), 'json'))
        data = {}
        try:
            if os.path.exists(self._path):
                with open(self._path) as f:
                    data = json.load(f)
        except Exception:
            data = {}
        object.__setattr__(self, '_data', data)

    def __getattr__(self, k):
        try:
            return self.__dict__['_data'][k]
        except KeyError:
            raise AttributeError(k)

    def __setattr__(self, k, v):
        self._data[k] = v

    def has_option(self, k):
        return k in self._data

    def get_option(self, k, default_value=None):
        return self._data.get(k, default_value)

    def set_option(self, k, v):
        self._data[k] = v

    def _save(self):
        import json
        with open(self._path, 'w') as f:
            json.dump(self._data, f)


_configs = {}
# 引擎是每个插件一套，所以载入时的 id 就是这个插件的 id；AI 端口里直接跑代码时为空
_plugin_id = str(getattr(PyBridge, 'PluginId', '') or 'shared')


def _get_config(section=None):
    name = _plugin_id + '.' + str(section or 'default')   # 每个插件各存各的，不会互相覆盖
    if name not in _configs:
        _configs[name] = _Config(name)
    return _configs[name]


def _save_config():
    for c in _configs.values():
        try:
            c._save()
        except Exception:
            pass


script.get_logger = _get_logger
script.get_output = lambda *a, **k: _Output()
script.get_config = _get_config
script.save_config = _save_config
script.exit = lambda *a, **k: sys.exit()
script.get_document_data_file = _get_document_data_file
script.get_universal_data_file = lambda file_id, file_ext='dat', **k: PyBridge.DataFile('universal', str(file_id), str(file_ext))
sys.modules['pyrevit.script'] = script

# 让 `from pyrevit import revit, forms` 以及 `import pyrevit.forms` 都能工作
sys.modules['pyrevit.revit'] = revit
sys.modules['pyrevit.forms'] = forms
# pyrevit 包顶层也要能 `from pyrevit import script`
import sys as _sys
_this = _sys.modules[__name__]
_this.script = script
