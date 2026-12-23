using System.Collections;
using System.IO;
using System.Reflection;
using System.Text;
using Autodesk.Revit.UI;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>隐藏用不到的选项卡和面板，几套方案随时切换；不改 Revit 的安装和配置文件。</summary>
public class UiKitCommand : KitCommand
{
    protected override string Title => "功能区整理";
    private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", "功能区方案");
    private sealed class It { public object Obj = null!; public string Tab = "", Panel = "", Key = ""; public bool On; }

    internal override void Run(Ctx c)
    {
        var all = Read(); Directory.CreateDirectory(Dir); var fs = Directory.GetFiles(Dir, "*.txt").OrderBy(x => x, StringComparer.CurrentCulture).ToList(); int m = Menu.Show(Title, $"现在有 {all.Count(x => x.Panel.Length == 0)} 个选项卡，隐藏了 {all.Count(x => x.Panel.Length == 0 && !x.On)} 个。\n只影响这次打开的 Revit，重开就恢复；想要的样子可以存成方案，下次点一下就换上。", "选择显示哪些选项卡和面板", "换成存过的方案", "把现在的样子存成方案", "全部恢复显示"); if (m < 0) return; if (m == 3) { int n = 0; foreach (var x in all.Where(x => !x.On && x.Key.Length > 0 && Hidden().Contains(x.Key))) { Set(x, true); n++; } Hidden().Clear(); c.Say(n > 0 ? $"恢复了 {n} 个。" : "没有被这个插件隐藏的内容。"); return; }
        if (m == 2) { var a = new Ask(Title, "起个名字。", "").Text("n", "方案名", "我的方案", true); if (!a.Show()) return; string n = string.Join("_", a.S("n").Split(Path.GetInvalidFileNameChars())); File.WriteAllLines(Path.Combine(Dir, n + ".txt"), all.Where(x => Hidden().Contains(x.Key)).Select(x => x.Key), Encoding.UTF8); c.Say($"存好了「{n}」。"); return; }
        if (m == 1) { if (fs.Count == 0) throw new KitException("还没有存过方案。先用第一项调好，再存成方案。"); int i = Menu.Show(Title, "选一套方案。", fs.Select(f => Path.GetFileNameWithoutExtension(f)!).ToArray()); if (i < 0) return; var hide = new HashSet<string>(File.ReadAllLines(fs[i], Encoding.UTF8)); int k = Apply(all, hide); c.Say($"换成「{Path.GetFileNameWithoutExtension(fs[i])}」，隐藏了 {k} 个。"); return; }
        var show = all.Where(x => x.On || Hidden().Contains(x.Key)).ToList(); var pick = Sheet.Pick(Title, "勾上的显示，去掉勾的隐藏。隐藏选项卡会把它下面的面板一起藏起来。「修改」选项卡和天河落自己的选项卡不能藏。", new[] { "选项卡", "面板" }, show.Select(x => new object[] { x.Tab, x.Panel.Length > 0 ? x.Panel : "（整个选项卡）" }).ToList(), "应用", i => show[i].On); if (pick is null) return; var keep = new HashSet<int>(pick); int z = Apply(all, new HashSet<string>(show.Where((x, i) => !keep.Contains(i)).Select(x => x.Key))); c.Say($"隐藏了 {z} 个。要长期用，请再点一次插件，存成方案。");
    }

    /// <summary>记住是这个插件藏的，恢复时不去动 Revit 自己按情况隐藏的选项卡。</summary>
    private static HashSet<string> Hidden() { if (AppDomain.CurrentDomain.GetData("thl.ui-kit.hidden") is HashSet<string> h) return h; h = new HashSet<string>(); AppDomain.CurrentDomain.SetData("thl.ui-kit.hidden", h); return h; }
    private static int Apply(List<It> all, HashSet<string> hide) { int n = 0; foreach (var x in all) { bool h = hide.Contains(x.Key) && !Locked(x); if (h) { if (x.On) Set(x, false); Hidden().Add(x.Key); n++; } else if (Hidden().Remove(x.Key)) Set(x, true); } return n; }
    private static bool Locked(It x) => x.Panel.Length == 0 && (x.Tab is "修改" or "Modify" || x.Tab.Contains("天河落"));
    private static object? P(object o, string n) => o.GetType().GetProperty(n)?.GetValue(o); private static void Set(It x, bool v) => x.Obj.GetType().GetProperty("IsVisible")?.SetValue(x.Obj, v);
    private static List<It> Read()
    {
        var r = new List<It>(); var t = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AdWindows")?.GetType("Autodesk.Windows.ComponentManager"); if (t?.GetProperty("Ribbon", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not { } rb || P(rb, "Tabs") is not IEnumerable tabs) throw new KitException("这个版本的 Revit 读不到功能区。"); foreach (var tab in tabs) { if (tab is null || P(tab, "IsContextualTab") is true) continue; string id = P(tab, "Id") as string ?? "", tt = P(tab, "Title") as string ?? id; if (tt.Length == 0) continue; var x = new It { Obj = tab, Tab = tt, Key = id, On = P(tab, "IsVisible") is true }; r.Add(x); if (P(tab, "Panels") is IEnumerable ps) foreach (var p in ps) { if (p is null || P(p, "Source") is not { } s) continue; string pt = (P(s, "Title") as string ?? "").Replace("\n", " ").Trim(); if (pt.Length == 0) continue; r.Add(new It { Obj = p, Tab = tt, Panel = pt, Key = id + "|" + (P(s, "Id") as string is { Length: > 0 } q ? q : pt), On = P(p, "IsVisible") is true }); } } return r.GroupBy(x => x.Key).Select(g => g.First()).ToList();
    }
}
