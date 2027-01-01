# 窗口保护：窗口里任何一步出错都只提示并记日志，不让 Revit 跟着退出。
# 用法：sf_show(form) 代替 form.ShowDialog()；勾选列表用 sf_shift_check / sf_later。
import clr
clr.AddReference("System.Windows.Forms")
import System
import System.Windows.Forms as WF
import io as _sf_io
import os as _sf_os
import traceback as _sf_tb

_sf_busy = []


def sf_report(text):
    path = u""
    try:
        folder = _sf_os.path.join(_sf_os.environ.get("APPDATA") or _sf_os.path.expanduser("~"), "Tianheluo", "logs")
        if not _sf_os.path.isdir(folder):
            _sf_os.makedirs(folder)
        path = _sf_os.path.join(folder, "ui-errors.log")
        with _sf_io.open(path, "a", encoding="utf-8") as fh:
            fh.write(u"%s\n%s\n" % (System.DateTime.Now.ToString("s"), text))
    except Exception:
        pass
    if _sf_busy:          # 提示框开着时又出错：只记日志，不叠窗口
        return
    _sf_busy.append(1)
    try:
        WF.MessageBox.Show(u"这一步出错了，Revit 和模型不受影响。\n错误记录在：%s\n\n%s" % (path, text[:600]), u"天河落")
    except Exception:
        pass
    finally:
        del _sf_busy[:]


def _sf_on_thread_error(sender, e):
    try:
        ex = e.Exception
        detail = u"%s" % ex
        try:
            detail += u"\n" + u"%s" % ex.StackTrace
        except Exception:
            pass
        sf_report(detail)
    except Exception:
        pass


def sf_show(form, owner=None):
    """显示模态窗口。事件里漏出来的异常由这里接住，不弹 .NET 的「退出 / 继续」框。"""
    # 直接挂函数，不写委托类型名：它在 .NET 4.x 和 .NET 8 里不在同一个程序集
    hooked = False
    try:
        WF.Application.ThreadException += _sf_on_thread_error
        hooked = True
    except Exception:
        sf_report(_sf_tb.format_exc())
    try:
        return form.ShowDialog(owner) if owner is not None else form.ShowDialog()
    except Exception:
        sf_report(_sf_tb.format_exc())
        return WF.DialogResult.Cancel
    finally:
        if hooked:
            WF.Application.ThreadException -= _sf_on_thread_error


def sf_later(control, key, fn, pending={}):
    """等当前这条界面消息处理完再执行 fn；同一个 key 连续触发只执行一次。
    不在列表控件的勾选通知里直接改列表，那样会重入原生控件。"""
    def run():
        pending.pop((id(control), key), None)
        try:
            if not control.IsDisposed:
                fn()
        except Exception:
            sf_report(_sf_tb.format_exc())
    if not control.IsHandleCreated:
        run()
        return
    if (id(control), key) not in pending:
        pending[(id(control), key)] = True
        control.BeginInvoke(System.Action(run))


def sf_shift_check(lv, apply):
    """多选几行后点其中一个勾，这几行一起勾上或取消。apply(行列表, 是否勾选) 负责真正改。
    只有「一次只变了一个勾」才往外带：空格键和按 Shift 选行时控件自己会批量改，不再叠加。"""
    changed, applying = [], []

    def settle():
        batch = list(changed)
        del changed[:]
        if len(batch) != 1:
            return
        item, state, rows = batch[0]
        if len(rows) < 2 or item.ListView is None:
            return
        applying.append(1)
        try:
            apply([r for r in rows if r.ListView is not None], state)
        finally:
            del applying[:]

    def on_check(sender, e):
        try:
            if applying or not lv.Focused:
                return
            item = lv.Items[e.Index]
            rows = list(lv.SelectedItems) if item.Selected else []
            changed.append((item, str(e.NewValue) == "Checked", rows))
            sf_later(lv, "shift", settle)
        except Exception:
            sf_report(_sf_tb.format_exc())
    lv.ItemCheck += on_check
