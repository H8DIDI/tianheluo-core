using System.Diagnostics;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.AutoSave;
using Form = System.Windows.Forms.Form;
using IWin32Window = System.Windows.Forms.IWin32Window;

namespace KaifaTools.Commands;

/// <summary>
/// 自动保存：打开常驻小窗。窗口已经开着就拿到前面。
/// 随 Revit 启动时（宿主在 JournalData 里放 thl.startup，旧宿主没有）不显示窗口，只按上次选的方式在后台开启；从没选过就什么也不做。
/// </summary>
[Transaction(TransactionMode.Manual)]
public class AutoSaveCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        bool startup = commandData.JournalData?.ContainsKey("thl.startup") == true;
        if (startup && !SavePlan.ResumeOnStartup(SavePanel.SavedMode())) return Result.Succeeded;

        // 宿主每次点击都重新载入 DLL，所以按类型全名找；更新过插件的话关掉旧窗口换新的。
        // 后台运行时窗口没显示过，不一定在 OpenForms 里，所以另外记在 AppDomain 上
        var open = AppDomain.CurrentDomain.GetData(SavePanel.Slot) as Form is { IsDisposed: false } kept ? kept : System.Windows.Forms.Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().FullName == typeof(SavePanel).FullName);
        if (open is not null)
        {
            if (startup) return Result.Succeeded;
            if (open.GetType().Assembly.ManifestModule.ModuleVersionId == typeof(SavePanel).Assembly.ManifestModule.ModuleVersionId)
            {
                if (!open.Visible) open.Show(new Owner());
                open.WindowState = System.Windows.Forms.FormWindowState.Normal;
                open.Activate();
                return Result.Succeeded;
            }
            open.Close();
            if (!open.IsDisposed) open.Dispose();
        }
        var bridge = new SaveBridge();
        bridge.Event = ExternalEvent.Create(bridge);
        var panel = new SavePanel(bridge);
        bridge.Panel = panel;
        AppDomain.CurrentDomain.SetData(SavePanel.Slot, panel);
        if (startup) panel.StartBackground(); else panel.Show(new Owner());
        bridge.Execute(commandData.Application);      // 现在就在命令里，直接列一次文件
        return Result.Succeeded;
    }

    internal sealed class Owner : IWin32Window
    {
        public IntPtr Handle => Process.GetCurrentProcess().MainWindowHandle;
    }
}
