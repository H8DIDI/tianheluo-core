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
        FormClosed += (_, _) => { if (ReferenceEquals(AppDomain.CurrentDomain.GetData(_slot), this)) AppDomain.CurrentDomain.SetData(_slot, null); Post(Unhook); };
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
    public void Execute(UIApplication app) { while (_q.TryDequeue(out var a)) Safe(() => a(app)); }
    /// <summary>非模态窗口里抛出异常会带崩 Revit，一律接住写到状态栏。</summary>
    protected void Safe(Action a) { try { a(); } catch (Exception ex) { if (ex is not KitException) KitLog.Write(_slot, ex); Status("出错了：" + ex.Message.Split('\n')[0]); } }
    protected void Status(string s) { if (!IsDisposed) Bar.Text = s; }
}
