using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;
#if !NETFRAMEWORK
using System.Runtime.Loader;
#endif

namespace THL.Host;

/// <summary>
/// 插件窗口的按钮、勾选等事件里抛出的错误，不经过插件命令的 try/catch：WinForms 会弹系统的「继续 / 退出」框，点「退出」整个 Revit 就关了；
/// 常驻的 WPF 小窗出错则直接让 Revit 退出。这里只接天河落插件自己的错误：记日志、弹一句说明，Revit 照常运行；别家的错误按原来的方式处理。
/// 内存访问错误（0xc0000005）.NET 不会交给任何人处理，这里接不住。
/// </summary>
internal static class Guard
{
    static readonly ThreadExceptionEventHandler Handler = OnForms;
    static ThreadExceptionEventHandler? _previous;   // 装上我们的之前，这个线程原有的处理（WinForms 每个线程只留一个）
    static bool _wpf, _reported, _showing;
    static int _running;
    static string _last = "";
    static DateTime _lastAt;

    /// <summary>每次运行插件前调用（别的附加模块可能中途换掉了处理函数，所以每次都确认一遍）。</summary>
    public static IDisposable Enter()
    {
        try { ArmForms(); } catch (Exception ex) { Report("窗口错误保护没装上（不影响插件运行）：" + ex.Message); }
        try
        {
            if (!_wpf) { Dispatcher.CurrentDispatcher.UnhandledException += OnWpf; _wpf = true; }
        }
        catch (Exception ex) { Report("小窗错误保护没装上（不影响插件运行）：" + ex.Message); }
        _running++;
        return new Leaver();
    }

    sealed class Leaver : IDisposable
    {
        bool _done;
        public void Dispose() { if (_done) return; _done = true; _running--; }
    }

    static void Report(string text) { if (_reported) return; _reported = true; App.Log(text); }

    static void ArmForms()
    {
        // 直接 += 会顶掉原有的处理函数，所以先取出来存着；取不到就不装，免得影响 Revit 和别家插件
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var ctxType = typeof(System.Windows.Forms.Application).GetNestedType("ThreadContext", all) ?? throw new MissingMemberException("ThreadContext");
        var get = ctxType.GetMethod("FromCurrent", all, null, Type.EmptyTypes, null) ?? throw new MissingMemberException("FromCurrent");
        var ctx = get.Invoke(null, null) ?? throw new MissingMemberException("FromCurrent = null");
        FieldInfo? field = null;
        for (var t = ctx.GetType(); t != null && field == null; t = t.BaseType)
            field = t.GetFields(all).FirstOrDefault(f => !f.IsStatic && f.FieldType == typeof(ThreadExceptionEventHandler));
        if (field == null) throw new MissingMemberException("ThreadExceptionEventHandler");
        var now = (ThreadExceptionEventHandler?)field.GetValue(ctx);
        if (now == Handler) return;
        _previous = now;
        System.Windows.Forms.Application.ThreadException += Handler;
    }

    static void OnForms(object sender, ThreadExceptionEventArgs e)
    {
        if (IsOurs(e.Exception)) { Tell(e.Exception); return; }
        if (_previous != null) { _previous(sender, e); return; }
        // 原来没有处理函数：临时拿掉我们的，走系统默认的提示框
        System.Windows.Forms.Application.ThreadException -= Handler;
        try { System.Windows.Forms.Application.OnThreadException(e.Exception); }
        finally { System.Windows.Forms.Application.ThreadException += Handler; }
    }

    static void OnWpf(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // 插件命令还在运行（模态窗口）时，错误会从 ShowDialog 抛回命令里，由 HotLoader / PyRunner 提示，这里不拦
        if (e.Handled || _running > 0 || !IsOurs(e.Exception)) return;
        e.Handled = true;
        Tell(e.Exception);
    }

    /// <summary>出错的调用经过了我们加载的插件或插件用的 Python 引擎。</summary>
    static bool IsOurs(Exception? ex)
    {
        try
        {
            for (; ex != null; ex = ex.InnerException)
                foreach (var f in new StackTrace(ex).GetFrames() ?? Array.Empty<StackFrame>())
                    if (f?.GetMethod()?.Module.Assembly is { } a && (a == typeof(Guard).Assembly || a == typeof(IronPython.Hosting.Python).Assembly || IsPlugin(a))) return true;
        }
        catch { }
        return false;
    }

    static bool IsPlugin(Assembly a) =>
#if NETFRAMEWORK
        HotLoader.IsLoaded(a);
#else
        AssemblyLoadContext.GetLoadContext(a)?.Name?.StartsWith("THL-", StringComparison.Ordinal) == true;
#endif

    static void Tell(Exception ex)
    {
        if (PyRunner.IsUserCancel(ex)) return;   // 按 Esc 取消，不算出错
        var detail = PyRunner.Describe(ex);
        var key = ex.GetType().Name + ex.Message;
        // 同一个错误连着来（如批量勾选）只记一次、只弹一次
        bool repeat = key == _last && (DateTime.Now - _lastAt).TotalSeconds < 3;
        _last = key; _lastAt = DateTime.Now;
        if (repeat) return;
        App.Log("插件窗口出错（已接住，Revit 继续运行）：" + detail);
        if (_showing) return;
        _showing = true;
        try
        {
            System.Windows.MessageBox.Show("刚才这一步出错了，没有完成。Revit 不会因此关闭，建议先关掉这个插件窗口再重新打开。\n\n"
                + ex.Message + "\n\n详细内容已记到：\n" + App.LogFile, "天河落 · 插件出错", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
        catch { }
        finally { _showing = false; _lastAt = DateTime.Now; }
    }
}
