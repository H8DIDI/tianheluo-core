using System.Diagnostics;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.MepOpening;
using IWin32Window = System.Windows.Forms.IWin32Window;

namespace KaifaTools.Commands;

/// <summary>管线开洞与套管：查找管线穿墙板梁的位置 → 看清单勾选 → 开洞、放套管。查找不改模型，写入是一个事务。</summary>
[Transaction(TransactionMode.Manual)]
public class MepOpeningCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uidoc = commandData.Application.ActiveUIDocument;
        if (uidoc is null || uidoc.Document.IsFamilyDocument)
        {
            Autodesk.Revit.UI.TaskDialog.Show("管线开洞与套管", "请在项目文件里运行。");
            return Result.Cancelled;
        }
        using var form = new OpeningForm(uidoc);
        form.ShowDialog(new Owner());
        return form.Changed ? Result.Succeeded : Result.Cancelled;      // 没写入时返回 Cancelled，不留空的撤销记录
    }

    private sealed class Owner : IWin32Window
    {
        public IntPtr Handle => Process.GetCurrentProcess().MainWindowHandle;
    }
}
