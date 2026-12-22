// 线条批量处理（line-tools）几何计算的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad.Lines;

static class LineTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "线条 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }
    static bool Eq(double a, double b) => Math.Abs(a - b) < 1e-6;
    static string S(Path2 p) => string.Join(" ", p.P.Select(v => $"{Math.Round(v.X, 3)},{Math.Round(v.Y, 3)}" + (Eq(v.B, 0) ? "" : $"({Math.Round(v.B, 3)})"))) + (p.Closed ? " 闭合" : "");
    static Path2 L(params double[] a) => new Path2(a);

    public static int Run()
    {
        _fail = 0; var half = new Path2 { P = { new V(0, 0, 1), new V(2, 0) } };
        Check("弧长和中点", Eq(half.Length, Math.PI) && Eq(half.PointAt(Math.PI / 2).Y, -1) && Eq(half.PointAt(Math.PI / 2).X, 1), S(half) + half.PointAt(Math.PI / 2).Y);
        var n = half.Near(1, -5); Check("弧上最近点", Eq(n.dist, 4) && Eq(n.at, Math.PI / 2)); Check("弧外最近点是端点", Eq(half.Near(-1, 3).at, 0));
        var sub = half.Sub(Math.PI / 2, Math.PI); Check("截一段弧", sub.P.Count == 2 && Eq(sub.P[0].Y, -1) && Eq(sub.Length, Math.PI / 2), S(sub));
        var rv = new Path2 { P = { new V(0, 0, 1), new V(2, 0), new V(5, 0) } }; rv.Reverse(); Check("反向", S(rv) == "5,0 2,0(-1) 0,0" && Eq(rv.PointAt(3 + Math.PI / 2).Y, -1), S(rv));

        var j = LineRules.Join(new[] { L(0, 0, 10, 0), L(20, 0, 10, 0), L(20, 0, 20, 5) }, 0.01); Check("首尾相接", j.Count == 1 && S(j[0].Path) == "0,0 10,0 20,0 20,5" && j[0].From.Count == 3, j.Count);
        j = LineRules.Join(new[] { L(0, 0, 10, 0), L(10, 10, 10, 0), L(0, 10, 10, 10), L(0, 0, 0, 10) }, 0.01); Check("连成圈", j.Count == 1 && j[0].Path.Closed && j[0].Path.P.Count == 4 && Eq(j[0].Path.Length, 40), S(j[0].Path));
        j = LineRules.Join(new[] { L(0, 0, 10, 0), L(10, 0, 20, 0), L(10, 0, 10, 9), L(20, 0, 30, 0) }, 0.01); Check("三通不猜", j.Count == 1 && S(j[0].Path) == "10,0 20,0 30,0", string.Join("|", j.Select(x => S(x.Path))));
        j = LineRules.Join(new[] { L(0, 0, 9.8, 0), L(10, 0.2, 10, 10) }, 0.5); Check("有缝时延长到拐角", S(j[0].Path) == "0,0 10,0 10,10", S(j[0].Path));
        j = LineRules.Join(new[] { L(0, 0, 9.8, 0), L(10.2, 0, 20, 0) }, 0.5); LineRules.Clean(j[0].Path, 0.01); Check("同一直线上的缝", S(j[0].Path) == "0,0 20,0", S(j[0].Path));
        j = LineRules.Join(new[] { L(5, 5, 0, 0), new Path2 { P = { new V(0, 0, 1), new V(2, 0) } } }, 0.01); Check("线接弧", S(j[0].Path) == "5,5 0,0(1) 2,0", S(j[0].Path));

        var c = L(0, 0, 1, 0, 2, 0.001, 3, 0, 3, 0, 3, 4); Check("删多余顶点", LineRules.Clean(c, 0.01) == 3 && S(c) == "0,0 3,0 3,4", S(c));
        c = L(5, 0, 10, 0, 10, 10, 0, 10, 0, 0); c.Closed = true; LineRules.Clean(c, 0.01); Check("闭合线起点也删", c.P.Count == 4 && Eq(c.Length, 40), S(c));
        c = new Path2 { P = { new V(0, 0), new V(1, 0, 1), new V(3, 0), new V(4, 0), new V(5, 0) } }; LineRules.Clean(c, 0.01); Check("圆弧两头留着", S(c) == "0,0 1,0(1) 3,0 5,0", S(c));

        var h = LineRules.Hits(L(0, 0, 10, 0), L(4, -5, 4, 5)); Check("直线交点", h.Count == 1 && Eq(h[0].da, 4) && Eq(h[0].db, 5) && !h[0].vert);
        Check("过顶点只算一次", LineRules.Hits(L(0, 0, 5, 0, 10, 0), L(5, -5, 5, 5)).Count == 1); Check("平行没有交点", LineRules.Hits(L(0, 0, 9, 0), L(0, 1, 9, 1)).Count == 0);
        h = LineRules.Hits(half, L(1, -5, 1, 5)); Check("弧和线", h.Count == 1 && Eq(h[0].da, Math.PI / 2) && Eq(h[0].db, 4), h.Count);
        h = LineRules.Hits(half, new Path2 { P = { new V(1, 0, 1), new V(3, 0) } }); Check("弧和弧", h.Count == 1 && Eq(half.PointAt(h[0].da).X, 1.5), h.Count);

        var r = LineRules.Cut(L(0, 0, 10, 0), new[] { 4.0 }, 2, false, out var k); Check("断开", k == 1 && string.Join("|", r.Select(S)) == "0,0 3,0|5,0 10,0", string.Join("|", r.Select(S)));
        r = LineRules.Cut(L(0, 0, 10, 0), new[] { 4.0 }, 2, true, out k); Check("跳弧朝上", S(r[0]) == "0,0 3,0(-1) 5,0 10,0" && Eq(r[0].PointAt(3 + Math.PI / 2).Y, 1), S(r[0]));
        r = LineRules.Cut(L(10, 0, 0, 0), new[] { 6.0 }, 2, true, out k); Check("反着画的也朝上", Eq(r[0].PointAt(5 + Math.PI / 2).Y, 1), S(r[0]));
        r = LineRules.Cut(L(0, 0, 0, 10), new[] { 5.0 }, 2, true, out k); Check("竖线朝左", Eq(r[0].PointAt(4 + Math.PI / 2).X, -1), S(r[0]));
        r = LineRules.Cut(L(0, 0, 10, 0), new[] { 0.5, 4, 5, 9.9 }, 2, false, out k); Check("线头不断，挨着的合并", k == 2 && string.Join("|", r.Select(S)) == "0,0 3,0|6,0 10,0", string.Join("|", r.Select(S)));
        var sq = L(0, 0, 10, 0, 10, 10, 0, 10); sq.Closed = true; r = LineRules.Cut(sq, new[] { 5.0 }, 2, false, out k); Check("闭合线断一处还是一根", r.Count == 1 && !r[0].Closed && Eq(r[0].Length, 38), string.Join("|", r.Select(S)));
        r = LineRules.Cut(sq, new[] { 5.0 }, 2, true, out k); Check("闭合线跳弧还闭合", r[0].Closed && Eq(r[0].Length, 38 + Math.PI), S(r[0]));

        var m = LineRules.Middle(L(0, 0, 10, 0), L(10, 2, 0, 2), 0.01); Check("中线", S(m) == "0,1 10,1", S(m));
        m = LineRules.Middle(L(0, 0, 10, 0, 10, 10), L(0, 2, 8, 2, 8, 10), 0.01); Check("拐弯的中线", S(m) == "0,1 9,1 9,10", S(m));
        m = LineRules.Middle(new Path2 { P = { new V(-10, 0, 1), new V(10, 0) } }, new Path2 { P = { new V(-8, 0, 1), new V(8, 0) } }, 0.01); Check("弧的中线", m.P.All(v => Math.Abs(Math.Sqrt(v.X * v.X + v.Y * v.Y) - 9) < 0.03), S(m));

        var rnd = new Random(2); var many = Enumerable.Range(0, 20000).Select(i => L(i, 0, i + 1, 0)).OrderBy(_ => rnd.Next()).ToList(); var sw = System.Diagnostics.Stopwatch.StartNew(); j = LineRules.Join(many, 0.01);
        Check("两万根连成一根", j.Count == 1 && j[0].Path.P.Count == 20001 && sw.Elapsed.TotalSeconds < 5, sw.Elapsed);
        return _fail;
    }
}
