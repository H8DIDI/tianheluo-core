using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using KaifaTools.Kit;

namespace KaifaTools.ClashAny;

/// <summary>一处碰撞。Tag 里放它，编号和文字而已，不存 Revit 对象。</summary>
internal sealed class Hit
{
    public string Key = "", Level = "", A = "", B = "", What = "", SrcA = "", SrcB = "", CatA = "", CatB = "", IfcA = "", IfcB = ""; public long IdA, IdB; public int LevelNo; public double[] Box = new double[6]; public bool Gap; public double Deep;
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
    public static readonly string[] Scopes = { "整个模型", "当前视图里的", "图上选中的" };
    public const string AllLinks = "本模型和所有链接", Words = "排管 管块 电缆沟 bank";

    /// <summary>find(参数, 结果)：一边找一边往结果里加；b.Halt 为真就收尾。</summary>
    public static KitBoard Make(string title, IList<string> srcs, IList<string> cats, Skips skips, Func<KitBoard, List<Hit>, IEnumerable<string>> find)
    {
        Func<KitBoard, bool> mep = x => x.I("mode") == 0, own = x => x.I("mode") == 1;
        var b = new KitBoard(title, "clash-any", ("楼层", 56), ("情况", 104), ("重叠 mm", 66), ("第一个", 200), ("碰到", 200), ("所在模型", 74), ("标记", 60)) { Size = new System.Drawing.Size(1180, 620), Empty = "没有碰撞", Live = true };
        b.Part("查什么").Choice("mode", "查法", new[] { "管线碰到了什么", "自己选两组类别" }).Choice("scope", "查哪些", Scopes, 0, "选「图上选中的」时，换了选择要点「重新全查」。")
            .Bool("m", "碰别的管线和设备", true).When(mep).Bool("f", "碰梁、柱、基础", true).When(mep).Bool("w", "碰墙、楼板、屋顶", false).When(mep).Bool("link", "链接模型里的也算", true).When(mep)
            .Bool("fit", "弯头、三通、阀门也查", true).When(mep).Bool("bank", "排管也当管线查", true).When(mep).Text("words", "名称里有这些字的结构框架是排管", Words, "用空格隔开。图上先选中的不看名称。").When(x => mep(x) && x.B("bank")).Bool("same", "同一个系统自己碰自己也算", true).When(mep)
            .Choice("sa", "第一组取自", srcs).When(own).Many("ca", "第一组类别", cats, DefA.Where(cats.Contains), 6).When(own)
            .Choice("sb", "第二组取自", new[] { AllLinks }.Concat(srcs).ToList()).When(own).Many("cb", "第二组类别", cats, DefB.Where(cats.Contains), 6).When(own)
            .Part("怎么算碰撞").Num("gap", "还要留多少净距 mm", 0, 0, 2000, "0 就只查碰上的；填 50 会把离得不到 50 mm 的也找出来。").Num("tol", "重叠不到多少 mm 不算", 5, 0, 500, "用来滤掉只是贴着的。").Num("vol", "相交小于多少升不算", 0.01, 0, 1000).Bool("rel", "本来就接在一起的不算", true, "管件和管线、已连接的墙梁、门窗和所在的墙。").Num("most", "最多列多少处", 3000, 10, 50000)
            .Part("清单和定位").Choice("by", "清单怎么分类", new[] { "按楼层", "按碰到的东西" }).Bool("old", "标过「没问题」的也列出来", false)
            .Choice("see", "双击后在哪里看", new[] { "三维里只剩碰撞那一块", "就在现在的视图里放大" }).Num("pad", "四周多留 mm", 800, 0, 20000);
        b.Calc = x => Go(x, skips, find); b.Help(Clips); return b;
    }

    private static IEnumerable<string> Go(KitBoard b, Skips skips, Func<KitBoard, List<Hit>, IEnumerable<string>> find)
    {
        if (b.I("mode") == 1 && (b.L("ca").Count == 0 && b.I("scope") != 2 || b.L("cb").Count == 0)) throw new KitException("左边两组各勾至少一个类别，勾完自动开始查。");
        if (b.I("mode") == 0 && !b.B("m") && !b.B("f") && !b.B("w")) throw new KitException("左边「碰别的管线」「碰梁、柱」「碰墙」至少勾一个。");
        var hits = new List<Hit>(); int hid = 0, at = 0;
        void Add() { for (; at < hits.Count; at++) { var h = hits[at]; bool skip = skips.Keys.Contains(h.Key); if (skip && !b.B("old")) { hid++; continue; } b.Rows.Add(new BoardRow(h, h.Level, h.What, h.Gap ? null : (object)Math.Round(h.Deep), h.A, h.B, h.SrcA == h.SrcB ? h.SrcA : h.SrcB, skip ? "没问题" : "") { Group = b.I("by") == 0 ? h.Level : h.CatB, On = false }); } }
        foreach (var s in find(b, hits)) { Add(); yield return s; }
        Add(); var l = b.Rows.OrderBy(r => ((Hit)r.Tag!).LevelNo).ThenBy(r => ((Hit)r.Tag!).CatA, StringComparer.CurrentCulture).ToList(); if (b.I("by") == 1) l = l.OrderBy(r => r.Group, StringComparer.CurrentCulture).ToList(); b.Rows.Clear(); b.Rows.AddRange(l);
        int gap = b.Rows.Count(r => ((Hit)r.Tag!).Gap); b.Head = $"{b.Rows.Count} 处" + (gap > 0 ? $"，其中 {gap} 处是净距不够" : "") + (hid > 0 ? $"　　另有 {hid} 处标过「没问题」，没列出" : "") + b.Head;
    }

    public static string Mark(Skips skips, List<BoardRow> rows)
    {
        var keys = rows.Select(r => ((Hit)r.Tag!).Key).ToList(); bool back = keys.All(skips.Keys.Contains);
        if (back) skips.Keys.ExceptWith(keys); else skips.Keys.UnionWith(keys); skips.Save();
        return back ? $"{keys.Count} 处改回待处理。" : $"{keys.Count} 处标成「没问题」，以后不再列出。";
    }

    public static readonly Clip[] Clips =
    {
        new Clip("打开就开始查", "默认查管线碰到了什么，查到一处列一处，随时能停。查的时候 Revit 照样能动。", (s, t) =>
        {
            s.Row(0, "碰管线", true, false, 10, 90, 20); s.Row(1, "碰梁柱", true, false, 10, 90, 20); s.Row(2, "碰墙板", t > 0.62f, false, 10, 90, 20); string[] r = { "风管 × 梁", "桥架 × 风管", "水管 × 柱", "水管 × 墙" }; for (int i = 0; i < 4; i++) if (t > (i < 3 ? 0.12f + i * 0.13f : 0.76f)) s.Row(i, r[i], false, false, 118, 150, 20);
            s.Click(t, 0.62f, 22, 70); s.Mouse(t, 0.4f, 90, 104, 0.6f, 22, 70);
        }),
        new Clip("双击去看，窗口不会关", "图上跳到碰撞的地方，清单还在，接着点下一处。挡住模型就拖开，或者点「收起参数」。", (s, t) =>
        {
            bool one = t > 0.25f, two = t > 0.68f; for (int i = 0; i < 3; i++) s.Row(i, "碰撞 " + (i + 1), false, two ? i == 1 : one && i == 0, 6, 100); s.Button("下一处", 24, 92, 64, t is > 0.6f and < 0.68f, false);
            s.Frame(Stage.Gray, 116, 8, 158, 108); if (one) { float x = two ? 214 : 166; s.Box(Stage.Gray, x - 40, 50, 80, 22); s.Pipe(Stage.Orange, 11, x, 18, x, 106); s.Frame(Stage.Blue, x - 20, 40, 40, 42, 2); }
            s.Click(t, 0.17f, 60, 20); s.Click(t, 0.23f, 60, 20); s.Click(t, 0.6f, 56, 104); s.Mouse(t, 0.02f, 90, 60, 0.15f, 60, 20, 0.4f, 60, 20, 0.58f, 56, 104);
        }),
        new Clip("改完复查", "改了管以后点「改完复查」，只重查清单里这些，已经好了的自动去掉。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.5f, 0.66f); string[] r = { "喷淋 DN100 × 风管", "桥架 × 梁 300×700", "消防 DN65 × 风管" }; int n = 0; for (int i = 0; i < 3; i++) if (i != 1 || k < 1) s.Row(n++, r[i], false, i == 1, 20, 240, 8);
            s.Button("改完复查", 98, 90, 84, t is > 0.34f and < 0.42f, false); s.Click(t, 0.34f, 140, 102); s.Mouse(t, 0.02f, 230, 60, 0.3f, 140, 102); s.Done(t);
        }),
        new Clip("确认过的不再报", "勾上点「标成没问题」，换天再查也不列了。按住 Shift 能选中一片一起勾。", (s, t) =>
        {
            bool ok = t > 0.6f; for (int i = 0; i < 3; i++) if (!(ok && i == 1)) s.Row(ok && i == 2 ? 1 : i, "碰撞 " + (i + 1), i == 1 && t > 0.25f, i == 1 && t > 0.25f); s.Button("标成没问题", 100, 96, 100, t is > 0.52f and < 0.6f, false); s.Click(t, 0.25f, 32, 40); s.Click(t, 0.52f, 150, 107); s.Mouse(t, 0.05f, 200, 60, 0.22f, 32, 40, 0.5f, 150, 107); s.Done(t);
        }),
    };
}
