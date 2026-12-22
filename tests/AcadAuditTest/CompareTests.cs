// 图纸比对（dwg-compare）配对规则的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad.Compare;

static class CompareTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "比对 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }
    static Ent T(string h, string s, double x, double y, string lay = "字") => new Ent { Handle = h, Kind = "文字", Text = s, Layer = lay, Pts = new[] { x, y }, Nums = new[] { 3.0, 0 } };
    static Ent L(string h, params double[] p) => new Ent { Handle = h, Kind = "直线", Layer = "线", Pts = p };
    static Ent B(string h, string n, double x, double y, string at = "") => new Ent { Handle = h, Kind = "图块", Name = n, Text = at, Layer = "块", Pts = new[] { x, y }, Nums = new[] { 1.0, 1, 0 } };

    public static int Run()
    {
        _fail = 0; var o = new CompareOptions(); string S(Result r) => string.Join("|", r.Diffs.Select(d => d.TypeText + d.Title + ":" + d.What));
        var a = new[] { T("1", "DN100", 0, 0), T("2", "说明", 50, 50), L("3", 0, 0, 100, 0), B("4", "井", 10, 10, "编号=W1"), L("5", 0, 5, 100, 5), B("6", "阀", 70, 70) };
        Check("一样", CompareRules.Compare(a, a, o).Diffs.Count == 0);
        var b = new[] { T("1", "DN150", 0, 0), T("2", "说明", 50, 60), L("3", 0, 0, 120, 0), B("4", "井", 10, 10, "编号=W2"), B("6", "闸阀", 70, 70), T("9", "新加", 5, 5) };
        var r = CompareRules.Compare(a, b, o);
        Check("改动说明", S(r) == "改动文字:文字 「DN100」 改成 「DN150」|改动文字:挪动 10|改动图块 井:文字 「编号=W1」 改成 「编号=W2」|改动直线:形状变了|改动图块 闸阀:阀 换成 闸阀|新增文字:「新加」|删除直线:图层 线", S(r));
        Check("数量", r.Same == 0 && r.OldCount == 6);

        // 重新画过一遍，编号全变了
        var c = b.Select((e, i) => { var x = (e.Kind == "直线" ? L("A" + i, e.Pts) : e.Kind == "图块" ? B("A" + i, e.Name, e.X, e.Y, e.Text) : T("A" + i, e.Text, e.X, e.Y)); return x; }).ToList();
        r = CompareRules.Compare(a, c, o);
        Check("没有编号也能配", r.Diffs.Count(d => d.Type == Dif.Changed) == 5 && r.Diffs.Count(d => d.Type == Dif.Added) == 1 && r.Diffs.Count(d => d.Type == Dif.Removed) == 1, S(r));
        r = CompareRules.Compare(new[] { T("1", "甲", 0, 0) }, new[] { T("1", "乙", 900, 900) }, o); Check("编号碰巧相同不算一个", r.Diffs.Count == 2, S(r));

        // 整张图挪了
        var many = Enumerable.Range(0, 30).Select(i => T("" + i, "字" + i, i * 10 + 0.3337, i % 7 * 5)).ToList(); var mv = many.Select(e => T("x" + e.Handle, e.Text == "字3" ? "字三" : e.Text, e.X + 1234.5678, e.Y - 77.7)).ToList();
        r = CompareRules.Compare(many, mv, o); Check("整张图挪位置", r.Shifted && Math.Abs(r.Dx - 1234.5678) < 1e-6 && r.Same == 29 && S(r) == "改动文字:文字 「字3」 改成 「字三」", r.Same + S(r));
        Check("不自动对时如实列", !CompareRules.Compare(many, mv, new CompareOptions { AutoShift = false }).Shifted);

        r = CompareRules.Compare(new[] { L("1", 0.005, 0, 10, 0) }, new[] { L("2", 0.0050001, 0, 10, 0) }, o); Check("误差以内算没变", r.Diffs.Count == 0 && r.Same == 1, S(r));
        r = CompareRules.Compare(new[] { T("1", "a", 0, 0) }, new[] { T("1", "a", 0, 0, "新层") }, o); Check("图层变了", S(r) == "改动文字:图层 字 改成 新层", S(r));
        o.SkipLayers.Add("字"); Check("跳过图层", CompareRules.Compare(a, b, o).Diffs.All(d => d.Main.Kind != "文字")); o.SkipLayers.Clear();
        var dup = Enumerable.Range(0, 3).Select(i => L("" + i, 0, 0, 1, 1)); Check("重叠的线少一根", CompareRules.Compare(dup, dup.Take(2), o).Diffs.Single().Type == Dif.Removed);

        var g = CompareRules.Group(new[] { new double[] { 0, 0, 1, 1 }, new double[] { 5, 0, 6, 1 }, new double[] { 1.5, 0, 4.5, 1 }, new double[] { 50, 50, 51, 51 } }, 0.6); Check("合并云线", g.Count == 2 && g[0][2] == 6, g.Count);
        var p = CompareRules.PairFiles(new[] { @"D:\旧\J-01_v1.dwg", @"D:\旧\J-02.dwg", @"D:\旧\J-09.dwg" }, new[] { @"D:\新\J-02.dwg", @"D:\新\J-01_V2.dwg", @"D:\新\J-10.dwg" });
        Check("文件配对", p.Count == 4 && p[0] == (@"D:\旧\J-01_v1.dwg", @"D:\新\J-01_V2.dwg") && p[1].old != null && p[1].now != null && p[2].now == null && p[3].old == null, string.Join(";", p));

        var rnd = new Random(1); var big = Enumerable.Range(0, 60000).Select(i => L("" + i, rnd.Next(100000), rnd.Next(100000), rnd.Next(100000), rnd.Next(100000))).ToList(); var sw = System.Diagnostics.Stopwatch.StartNew();
        CompareRules.Compare(big, big.Skip(500), o); Check("六万个对象不慢", sw.Elapsed.TotalSeconds < 5, sw.Elapsed);
        return _fail;
    }
}
