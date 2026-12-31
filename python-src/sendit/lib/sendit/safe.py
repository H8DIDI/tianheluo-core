# -*- coding: utf-8 -*-
"""窗口保护：窗口里任何一步出错都只提示并记日志，不让 Revit 跟着退出。"""

import io
import os
import traceback

import System
from System.Windows import MessageBox
from System.Windows.Threading import Dispatcher, DispatcherUnhandledExceptionEventHandler

_busy = []


def report(text):
    path = u""
    try:
        folder = os.path.join(os.environ.get("APPDATA") or os.path.expanduser("~"), "Tianheluo", "logs")
        if not os.path.isdir(folder):
            os.makedirs(folder)
        path = os.path.join(folder, "ui-errors.log")
        with io.open(path, "a", encoding="utf-8") as fh:
            fh.write(u"%s\n%s\n" % (System.DateTime.Now.ToString("s"), text))
    except Exception:
        pass
    if _busy:
        return
    _busy.append(1)
    try:
        MessageBox.Show(u"这一步出错了，Revit 和模型不受影响。\n错误记录在：%s\n\n%s" % (path, text[:600]), u"天河落")
    except Exception:
        pass
    finally:
        del _busy[:]


def _on_error(sender, args):
    try:
        args.Handled = True
        report(u"%s" % args.Exception)
    except Exception:
        pass


def show(window):
    """window.show_dialog()，期间事件里漏出来的异常在这里接住。"""
    dispatcher = Dispatcher.CurrentDispatcher
    handler = DispatcherUnhandledExceptionEventHandler(_on_error)
    dispatcher.UnhandledException += handler
    try:
        return window.show_dialog()
    except Exception:
        report(traceback.format_exc())
    finally:
        dispatcher.UnhandledException -= handler
