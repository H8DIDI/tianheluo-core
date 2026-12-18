# ---- thl_panel（天河落共用片段，打包时内联进脚本）------------------------------
# 「常驻小面板」类插件（不碰模型的工位小工具）共用的几样东西：
#   panel_existing(key)        同一个面板已经开着就把它拿到前台，返回 True（脚本应直接结束）
#   panel_register(key, win)   记住这个面板；关掉时自动忘掉
#   panel_owner(win)           让面板跟随 Revit 主窗口（在 Revit 之上、随 Revit 最小化），不抢别的软件
#   panel_safe(fn, on_error)   包一层：非模态窗口的事件里抛异常会让 Revit 崩溃，所以一律吞掉并交给 on_error
#   panel_load(name, default) / panel_save(name, data)   插件自己的 JSON 数据（%APPDATA%\Tianheluo\data 下）
# 面板窗口用 Show()（非模态），脚本执行完后窗口仍在，事件照常响应；关掉 Revit 时随之关闭。
# 面板里不要调用 Revit API：命令结束后文档上下文已经释放。
import json as _pn_json
import io as _pn_io
import System as _pn_System
from System.Windows.Interop import WindowInteropHelper as _pn_WIH


def _pn_slot(key):
    return "thl.panel." + key


def panel_existing(key):
    try:
        w = _pn_System.AppDomain.CurrentDomain.GetData(_pn_slot(key))
    except Exception:
        w = None
    if w is None:
        return False
    try:
        if not w.IsLoaded:
            return False
        if w.WindowState == _pn_System.Windows.WindowState.Minimized:
            w.WindowState = _pn_System.Windows.WindowState.Normal
        w.Show()
        w.Activate()
        return True
    except Exception:
        return False


def panel_register(key, win):
    _pn_System.AppDomain.CurrentDomain.SetData(_pn_slot(key), win)

    def _closed(s, e):
        try:
            _pn_System.AppDomain.CurrentDomain.SetData(_pn_slot(key), None)
        except Exception:
            pass
    win.Closed += _closed


def panel_owner(win, uiapp=None):
    try:
        app = uiapp if uiapp is not None else __revit__   # noqa: F821  (宿主预置)
        h = getattr(app, "MainWindowHandle", None)        # 2019+
        if h is not None and h != _pn_System.IntPtr.Zero:
            _pn_WIH(win).Owner = h
            return True
    except Exception:
        pass
    win.Topmost = True
    return False


def panel_safe(fn, on_error=None):
    def wrapper(*args):
        try:
            return fn(*args)
        except Exception as ex:
            try:
                if on_error is not None:
                    on_error(ex)
            except Exception:
                pass
    return wrapper


def _pn_path(name):
    from pyrevit import script as _pn_script
    return _pn_script.get_universal_data_file(name, "json")


def panel_load(name, default):
    try:
        with _pn_io.open(_pn_path(name), "r", encoding="utf-8") as f:
            return _pn_json.load(f)
    except Exception:
        return default


def panel_save(name, data):
    try:
        with _pn_io.open(_pn_path(name), "w", encoding="utf-8") as f:
            f.write(_pn_json.dumps(data, ensure_ascii=False, indent=1))
        return True
    except Exception:
        return False
