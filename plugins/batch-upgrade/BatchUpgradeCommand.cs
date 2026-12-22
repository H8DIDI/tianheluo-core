using System.Diagnostics;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.BatchUpgrade;
using IWin32Window = System.Windows.Forms.IWin32Window;

namespace KaifaTools.Commands;

/// <summary>文件和族批量升级：扫描文件夹 → 看清单勾选 → 逐个打开、另存到新文件夹。原文件不动，也不碰当前打开的项目。</summary>
[Transaction(TransactionMode.Manual)]
public class BatchUpgradeCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        using var form = new UpgradeForm(new Upgrader(commandData.Application));
        form.ShowDialog(new Owner());
        return Result.Succeeded;
    }

    private sealed class Owner : IWin32Window
    {
        public IntPtr Handle => Process.GetCurrentProcess().MainWindowHandle;
    }
}
