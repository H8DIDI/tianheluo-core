using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using KaifaTools.Kit;

namespace KaifaTools.ClashAny;

/// <summary>一处碰撞。Tag 里放它，编号和文字而已，不存 Revit 对象。</summary>
internal sealed class Hit
{
    public string Key = "", Level = "", A = "", B = "", What = "", SrcA = "", SrcB = "", CatA = "", CatB = "", IfcA = "", IfcB = ""; public long IdA, IdB; public int LevelNo; public double[] Box = new double[6]; public bool Gap;
}

/// <summary>标过「没问题」的碰撞，存在 文档\KaifaTools\。</summary>
internal sealed class Skips
{
    private readonly string _path; public readonly HashSet<string> Keys = new HashSet<string>();
    /// <summary>old 是 0.1 版的 JSON 记录，第一次用时把里面的标记搬过来。</summary>
    public Skips(string path, string? old = null)
    {
        _path = path;
        try
        {
            if (File.Exists(path)) Keys.UnionWith(File.ReadAllLines(path, Encoding.UTF8).Where(l => l.Length > 0));
            else if (old != null && File.Exists(old)) foreach (Match m in Regex.Matches(File.ReadAllText(old, Encoding.UTF8), "\"([^\"\\\\]*\\|[^\"\\\\]*)\"\\s*:\\s*1")) Keys.Add(m.Groups[1].Value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public void Save() { Directory.CreateDirectory(Path.GetDirectoryName(_path)!); File.WriteAllLines(_path, Keys.OrderBy(k => k, StringComparer.Ordinal), Encoding.UTF8); }
}

/// <summary>窗口，不碰 Revit。</summary>
internal static class ClashBoard
{
    private static readonly string[] DefA = { "风管", "管道", "电缆桥架", "线管" }, DefB = { "结构框架", "结构柱", "墙", "楼板" };

    /// <summary>find(参数, 结果)：一边找一边往结果里加。</summary>
    public static KitBoard Make(string title, IList<string> srcs, IList<string> cats, Skips skips, Func<KitBoard, List<Hit>, IEnumerable<string>> find)
    {
        var b = new KitBoard(title, "clash-any", ("标高", 60), ("情况", 115), ("第一组", 190), ("第二组", 190), ("所在模型", 90), ("标记", 60)) { Size = new System.Drawing.Size(1200, 720), Empty = "没有发现碰撞" };
        b.Part("第一组").Choice("sa", "取自哪个模型", srcs).Many("ca", "类别", cats, DefA.Where(cats.Contains), 7)
            .Part("第二组").Choice("sb", "取自哪个模型", srcs).Many("cb", "类别", cats, DefB.Where(cats.Contains), 7)
            .Part("怎么算碰撞").Num("gap", "还要留多少净距 mm", 0, 0, 2000, "0 就只查碰上的；填 50 会把离得不到 50 mm 的也找出来。").Num("vol", "相交小于多少升不算", 0.01, 0, 1000).Bool("rel", "本来就接在一起的不算", true, "已连接的墙梁、门窗和所在的墙、管件和管线。").Bool("old", "标过「没问题」的也列出来", false);
        b.Calc = x => Go(x, skips, find); b.Help(Clips); return b;
    }

    private static IEnumerable<string> Go(KitBoard b, Skips skips, Func<KitBoard, List<Hit>, IEnumerable<string>> find)
    {
        if (b.L("ca").Count == 0 || b.L("cb").Count == 0) throw new KitException("左边两组各勾至少一个类别，勾完自动开始查。");
        var hits = new List<Hit>(); foreach (var s in find(b, hits)) yield return s;
        int hid = 0; foreach (var h in hits.OrderBy(h => h.LevelNo).ThenBy(h => h.CatA, StringComparer.CurrentCulture))
        {
            bool skip = skips.Keys.Contains(h.Key); if (skip && !b.B("old")) { hid++; continue; }
            b.Rows.Add(new BoardRow(h, h.Level, h.What, h.A, h.B, h.SrcA == h.SrcB ? h.SrcA : h.SrcB, skip ? "没问题" : "") { Group = h.Level, On = false, Warn = false });
        }
        int gap = b.Rows.Count(r => ((Hit)r.Tag!).Gap); b.Head = $"{b.Rows.Count} 处" + (gap > 0 ? $"，其中 {gap} 处是净距不够" : "") + (hid > 0 ? $"　　另有 {hid} 处标过「没问题」，没列出" : "");
    }

    public static string Mark(Skips skips, List<BoardRow> rows)
    {
        var keys = rows.Select(r => ((Hit)r.Tag!).Key).ToList(); bool back = keys.All(skips.Keys.Contains);
        if (back) skips.Keys.ExceptWith(keys); else skips.Keys.UnionWith(keys); skips.Save();
        return back ? $"{keys.Count} 处改回待处理。" : $"{keys.Count} 处标成「没问题」，以后不再列出。";
    }

    public static readonly Clip[] Clips =
    {
        new Clip("勾两组就开始查", "左边两组各勾几个类别，右边自动出碰撞清单。", (s, t) =>
        {
            s.Row(0, "风管", t > 0.2f, false, 10, 90, 20); s.Row(1, "管道", t > 0.35f, false, 10, 90, 20); float k = Stage.Ease(t, 0.45f, 0.8f); for (int i = 0; i < 3; i++) if (k > i * 0.33f) s.Row(i, new[] { "风管 × 梁", "风管 × 柱", "管道 × 梁" }[i], false, false, 118, 150, 20); s.Click(t, 0.2f, 22, 30); s.Click(t, 0.35f, 22, 50); s.Mouse(t, 0.05f, 90, 104, 0.18f, 22, 30, 0.33f, 22, 50);
        }),
        new Clip("双击去三维里看", "窗口收起，三维里只剩碰撞的那一块；再点一次插件，清单还在。", (s, t) =>
        {
            if (t < 0.4f) { for (int i = 0; i < 3; i++) s.Row(i, "碰撞 " + (i + 1), false, i == 1 && t > 0.25f); s.Click(t, 0.25f, 120, 40); s.Click(t, 0.31f, 120, 40); s.Mouse(t, 0.02f, 230, 110, 0.22f, 120, 40); }
            else { s.Frame(Stage.Blue, 60, 12, 160, 100); s.Box(Stage.Gray, 80, 34, 120, 26); s.Pipe(Stage.Orange, 12, 140, 18, 140, 104); }
        }),
        new Clip("确认过的不再报", "勾上点「标成没问题」，下次就不列了。", (s, t) =>
        {
            bool ok = t > 0.6f; for (int i = 0; i < 3; i++) if (!(ok && i == 1)) s.Row(ok && i == 2 ? 1 : i, "碰撞 " + (i + 1), i == 1 && t > 0.25f, i == 1 && t > 0.25f); s.Button("标成没问题", 100, 96, 100, t is > 0.52f and < 0.6f, false); s.Click(t, 0.25f, 32, 40); s.Click(t, 0.52f, 150, 107); s.Mouse(t, 0.05f, 200, 60, 0.22f, 32, 40, 0.5f, 150, 107); s.Done(t);
        }),
    };
}
