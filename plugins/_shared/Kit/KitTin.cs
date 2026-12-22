namespace KaifaTools.Kit;

/// <summary>空间三角形，用来查地面高度。</summary>
internal readonly struct Tri
{
    public readonly P2 A, B, C; public readonly double Za, Zb, Zc;
    public Tri(P2 a, double za, P2 b, double zb, P2 c, double zc) { A = a; B = b; C = c; Za = za; Zb = zb; Zc = zc; }
}

/// <summary>按平面网格分桶的三角网，查任意点的最高面标高。</summary>
internal sealed class Tin
{
    private readonly Dictionary<(int, int), List<int>> _g = new Dictionary<(int, int), List<int>>();
    private readonly double _c; public readonly List<Tri> Tris;
    public Tin(IEnumerable<Tri> tris)
    {
        Tris = tris.Where(t => Math.Abs((t.B - t.A).Cross(t.C - t.A)) > 1e-9).ToList();
        if (Tris.Count == 0) { _c = 1; return; }
        double w = Tris.Max(t => Math.Max(t.A.X, Math.Max(t.B.X, t.C.X))) - Tris.Min(t => Math.Min(t.A.X, Math.Min(t.B.X, t.C.X))), h = Tris.Max(t => Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y))) - Tris.Min(t => Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)));
        _c = Math.Max(1e-3, Math.Sqrt(Math.Max(w * h, 1e-6) / Tris.Count) * 1.5); _c = Math.Max(_c, Math.Max(w, h) / 2000);
        for (int i = 0; i < Tris.Count; i++)
        {
            var t = Tris[i];
            for (int x = F(Math.Min(t.A.X, Math.Min(t.B.X, t.C.X))); x <= F(Math.Max(t.A.X, Math.Max(t.B.X, t.C.X))); x++)
                for (int y = F(Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y))); y <= F(Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y))); y++)
                { if (!_g.TryGetValue((x, y), out var l)) _g[(x, y)] = l = new List<int>(); l.Add(i); }
        }
    }
    private int F(double v) => (int)Math.Floor(v / _c);

    /// <summary>点所在三角形的标高；多层取最高；不在地形上返回 null。</summary>
    public double? Z(P2 p)
    {
        if (!_g.TryGetValue((F(p.X), F(p.Y)), out var l)) return null;
        double? best = null;
        foreach (int i in l)
        {
            var t = Tris[i]; double d = (t.B - t.A).Cross(t.C - t.A), u = (p - t.A).Cross(t.C - t.A) / d, v = (t.B - t.A).Cross(p - t.A) / d;
            if (u < -1e-7 || v < -1e-7 || u + v > 1 + 1e-7) continue;
            double z = t.Za + (t.Zb - t.Za) * u + (t.Zc - t.Za) * v; if (best is null || z > best) best = z;
        }
        return best;
    }

    /// <summary>由散点建三角网（逐点插入的 Delaunay）。返回顶点下标。</summary>
    public static List<(int A, int B, int C)> Delaunay(IList<P2> pts)
    {
        int n = pts.Count; var res = new List<(int, int, int)>(); if (n < 3) return res;
        double cx = (pts.Min(p => p.X) + pts.Max(p => p.X)) / 2, cy = (pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2, s = Math.Max(Math.Max(pts.Max(p => p.X) - pts.Min(p => p.X), pts.Max(p => p.Y) - pts.Min(p => p.Y)), 1e-9);
        var q = pts.Select(p => new P2((p.X - cx) / s, (p.Y - cy) / s)).ToList(); q.Add(new P2(-50, -40)); q.Add(new P2(50, -40)); q.Add(new P2(0, 60));
        var open = new List<(int A, int B, int C, double X, double Y, double R)> { Circ(q, n, n + 1, n + 2) }; var done = new List<(int A, int B, int C)>();
        foreach (int i in Enumerable.Range(0, n).OrderBy(k => q[k].X).ThenBy(k => q[k].Y))
        {
            var edges = new Dictionary<(int, int), int>(); var keep = new List<(int A, int B, int C, double X, double Y, double R)>();
            foreach (var t in open)
            {
                double dx = q[i].X - t.X, dy = q[i].Y - t.Y;
                if (dx > 0 && dx * dx > t.R + 1e-12) { done.Add((t.A, t.B, t.C)); continue; }      // 外接圆整个在左边，以后不会再变
                if (dx * dx + dy * dy >= t.R - 1e-14) { keep.Add(t); continue; }
                foreach (var (a, b) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }) { var k = a < b ? (a, b) : (b, a); edges[k] = edges.TryGetValue(k, out int c) ? c + 1 : 1; }
            }
            foreach (var e in edges) if (e.Value == 1 && Math.Abs((q[e.Key.Item2] - q[e.Key.Item1]).Cross(q[i] - q[e.Key.Item1])) > 1e-14) keep.Add(Circ(q, e.Key.Item1, e.Key.Item2, i));
            open = keep;
        }
        done.AddRange(open.Select(t => (t.A, t.B, t.C)));
        foreach (var (a, b, c) in done) if (a < n && b < n && c < n) res.Add((pts[b] - pts[a]).Cross(pts[c] - pts[a]) > 0 ? (a, b, c) : (a, c, b));
        return res;
    }
    private static (int, int, int, double, double, double) Circ(List<P2> q, int a, int b, int c)
    {
        P2 p = q[b] - q[a], r = q[c] - q[a]; double d = 2 * p.Cross(r), x = (r.Y * p.Dot(p) - p.Y * r.Dot(r)) / d, y = (p.X * r.Dot(r) - r.X * p.Dot(p)) / d; return (a, b, c, q[a].X + x, q[a].Y + y, x * x + y * y);
    }
}
