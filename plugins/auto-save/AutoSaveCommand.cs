using System.Diagnostics;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.AutoSave;
using Form = System.Windows.Forms.Form;
using IWin32Window = System.Windows.Forms.IWin32Window;

namespace KaifaTools.Commands;

/// <summary>自动保存：打开常驻小窗。窗口已经开着就拿到前面。</summary>
[Transaction(TransactionMode.Manual)]
public class AutoSaveCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        // 宿主每次点击都重新载入 DLL，所以按类型全名找；更新过插件的话关掉旧窗口换新的
        var open = System.Windows.Forms.Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().FullName == typeof(SavePanel).FullName);
        if (open is not null)
        {
            if (open.GetType().Assembly.ManifestModule.ModuleVersionId == typeof(SavePanel).Assembly.ManifestModule.ModuleVersionId)
            {
                open.WindowState = System.Windows.Forms.FormWindowState.Normal;
                open.Activate();
                return Result.Succeeded;
            }
            open.Close();
        }
        var bridge = new SaveBridge();
        bridge.Event = ExternalEvent.Create(bridge);
        var panel = new SavePanel(bridge);
        bridge.Panel = panel;
        panel.Show(new Owner());
        bridge.Execute(commandData.Application);      // 现在就在命令里，直接列一次文件
        return Result.Succeeded;
    }

    private sealed class Owner : IWin32Window
    {
        public IntPtr Handle => Process.GetCurrentProcess().MainWindowHandle;
    }
}
