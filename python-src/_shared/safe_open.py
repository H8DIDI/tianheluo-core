# ---- safe_open（天河落共用片段，打包时内联进脚本）------------------------------
# 打开文件、文件夹、网址。Revit 2025/2026 是 .NET 8，Process.Start(路径) 默认当程序启动会直接报错，
# 必须写明 UseShellExecute=True。打不开（比如电脑没装能开这种文件的软件）时给中文提示，不抛异常。
import os
import System
import clr
clr.AddReference('System.Windows.Forms')
for _so_asm in ('System.Diagnostics.Process',):          # .NET 8 上单独的程序集
    try:
        clr.AddReference(_so_asm)
    except Exception:
        pass


def thl_open(path, title=u'天河落'):
    """打开成功返回 True；打不开时弹中文提示（文件会在文件夹里选中）并返回 False。"""
    try:
        psi = System.Diagnostics.ProcessStartInfo(path)
        psi.UseShellExecute = True
        System.Diagnostics.Process.Start(psi)
        return True
    except Exception as ex:
        shown = False
        try:
            if os.path.isfile(path):
                System.Diagnostics.Process.Start(u'explorer.exe', u'/select,"%s"' % path)
                shown = True
        except Exception:
            pass
        tip = u'文件没有问题，已经在文件夹里选中，可以手动打开。' if shown else u'请按下面的位置手动打开。'
        System.Windows.Forms.MessageBox.Show(
            u'电脑没能自动打开它。%s\n\n%s\n\n原因：%s' % (tip, path, ex), title)
        return False
