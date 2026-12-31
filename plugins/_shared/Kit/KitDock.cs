using System.Collections.Concurrent;
using System.Drawing;
using System.Windows.Forms;
using Autodesk.Revit.UI;

namespace KaifaTools.Kit;

/// <summary>常驻小窗：不挡住 Revit。窗口里要碰模型的事都用 Post 排队，等 Revit 空闲时执行。</summary>
internal abstract class Resident : Form, IExternalEventHandler
{
    private readonly ConcurrentQueue<Action<UIApplication>> _q = new ConcurrentQueue<Action<UIApplication>>(); private readonly ExternalEvent _ev; private readonly string _slot;
    protected readonly Label Bar = new Label { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(6, 4, 6, 4), AutoEllipsis = true };
    protected Resident(string id, string title, int w, int h)
    {
        _slot = "thl.dock." + id; _ev = ExternalEvent.Create(this); Text = title; Font = Ui.Font; FormBorderStyle = FormBorderStyle.SizableToolWindow; StartPosition = FormStartPosition.CenterScreen; ShowInTaskbar = false; ClientSize = new Size(w, h); Controls.Add(Bar);
        FormClosed += (_, _) => { if (ReferenceEquals(AppDomain.CurrentDomain.GetData(_slot), this)) AppDomain.CurrentDomain.SetData(_slot, null); Leave(); };
    }

    // ───── 点 × 直接回到模型 ─────
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);
    /// <summary>正在 Revit 里做这个小窗排的事。图上点选也算：点选没结束，那件事就没返回。</summary>
    private bool _running;
    /// <summary>
    /// 窗口关了：没开始的都不做了；还停在图上点选的，替用户按 Esc，不用他自己再按一次。
    /// 计时器不跟着窗口走（窗口已经没了）；事情一返回就停，免得把用户后面自己的操作也 Esc 掉。
    /// </summary>
    private void Leave()
    {
        while (_q.TryDequeue(out _)) { }
        Post(Unhook); var revit = Kit.Owner.Me.Handle; if (IsWindowEnabled(revit)) SetForegroundWindow(revit); if (!_running) return;
        int tries = 0; var timer = new System.Windows.Forms.Timer { Interval = 30 };
        timer.Tick += (_, _) =>
        {
            if (!_running || tries >= 8) { timer.Dispose(); return; }
            timer.Interval = 300; if (!IsWindowEnabled(revit)) return;      // 上面还压着别的对话框，等它关
            tries++; PostMessage(revit, 0x100, (IntPtr)0x1B, (IntPtr)0x00010001); PostMessage(revit, 0x101, (IntPtr)0x1B, unchecked((IntPtr)(int)0xC0010001));
        };
        timer.Start();
    }

    /// <summary>已经开着同一版就拿到前面，返回 true；旧版本先关掉。</summary>
    public static bool Reuse(string id)
    {
        if (AppDomain.CurrentDomain.GetData("thl.dock." + id) is not Form { IsDisposed: false } f) return false; if (f.GetType().Assembly.ManifestModule.ModuleVersionId == typeof(Resident).Assembly.ManifestModule.ModuleVersionId) { f.WindowState = FormWindowState.Normal; f.Activate(); return true; } f.Close(); return false;
    }
    /// <summary>在命令里调用：挂上事件并显示。</summary>
    public void Open(UIApplication app) { AppDomain.CurrentDomain.SetData(_slot, this); Hook(app); Look.Apply(this); DpiFit.Apply(this); Show(Kit.Owner.Me); }
    /// <summary>挂 Revit 事件，只能在 Revit 主线程里做，Open 和 Execute 已经保证。</summary>
    protected virtual void Hook(UIApplication app) { }
    protected virtual void Unhook(UIApplication app) { }
    protected void Post(Action<UIApplication> a) { _q.Enqueue(a); _ev.Raise(); }
    protected int Waiting => _q.Count;
    public string GetName() => "THL " + _slot;
    public void Execute(UIApplication app) { while (_q.TryDequeue(out var a)) { _running = true; try { Safe(() => a(app)); } finally { _running = false; } } }
    /// <summary>非模态窗口里抛出异常会带崩 Revit，一律接住写到状态栏。</summary>
    protected void Safe(Action a) { try { a(); } catch (Exception ex) { if (ex is not KitException) KitLog.Write(_slot, ex); Status("出错了：" + ex.Message.Split('\n')[0]); } }
    protected void Status(string s) { if (!IsDisposed) Bar.Text = s; }
}
