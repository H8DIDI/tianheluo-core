using KaifaTools.Kit;

namespace KaifaTools.LineBuild;

internal static class LineMath
{
    /// <summary>
    /// 一堆线段围出的最小闭合区域（逆时针）。线段先互相打断；端点离别的线不到 snap 的自动接上。只返回单个区域的外边界，不处理「回」字形里的洞。
    /// </summary>
    public static List<List<P2>> Regions(IList<(P2 A, P2 B)> segs, double snap)
    {
        var s = segs.Where(x => (x.B - x.A).Len > snap).ToList(); var nodes = new List<P2>();
        int Node(P2 p) { for (int i = 0; i < nodes.Count; i++) if ((nodes[i] - p).Len <= snap) return i; nodes.Add(p); return nodes.Count - 1; }
        var cuts = s.Select(_ => new List<double> { 0, 1 }).ToList();
        for (int i = 0; i < s.Count; i++)
            for (int j = i + 1; j < s.Count; j++)
            {
                P2 u = s[i].B - s[i].A, v = s[j].B - s[j].A; double lu = u.Len, lv = v.Len;
                if (Math.Abs(u.Unit().Cross(v.Unit())) > 0.01)
                {
                    if (!Geo.Hit(s[i].A, u, s[j].A, v, out double t, out double q)) continue;
                    if (t * lu > -snap && t * lu < lu + snap && q * lv > -snap && q * lv < lv + snap) { cuts[i].Add(t); cuts[j].Add(q); }
                }
                else       // 平行或共线：端点落在对方线上也要断开
                {
                    foreach (var p in new[] { s[j].A, s[j].B }) if (Geo.Dist(p, s[i].A, s[i].B, out double t) <= snap) cuts[i].Add(t);
                    foreach (var p in new[] { s[i].A, s[i].B }) if (Geo.Dist(p, s[j].A, s[j].B, out double t) <= snap) cuts[j].Add(t);
                }
            }
        var adj = new Dictionary<int, HashSet<int>>();
        void Link(int a, int b) { if (a == b) return; if (!adj.TryGetValue(a, out var h)) adj[a] = h = new HashSet<int>(); h.Add(b); if (!adj.TryGetValue(b, out h)) adj[b] = h = new HashSet<int>(); h.Add(a); }
        for (int i = 0; i < s.Count; i++)
        {
            int prev = -1;
            foreach (double t in cuts[i].OrderBy(x => x)) { int n = Node(s[i].A + (s[i].B - s[i].A) * t); if (prev >= 0) Link(prev, n); prev = n; }
        }
        for (bool more = true; more;)       // 去掉悬挂的线头
        {
            more = false;
            foreach (int k in adj.Where(x => x.Value.Count == 1).Select(x => x.Key).ToList()) { foreach (int o in adj[k]) adj[o].Remove(k); adj.Remove(k); more = true; }
            foreach (int k in adj.Where(x => x.Value.Count == 0).Select(x => x.Key).ToList()) adj.Remove(k);
        }
        var ring = adj.ToDictionary(x => x.Key, x => x.Value.OrderBy(o => Math.Atan2(nodes[o].Y - nodes[x.Key].Y, nodes[o].X - nodes[x.Key].X)).ToList());
        var seen = new HashSet<(int, int)>(); var res = new List<List<P2>>();
        foreach (var kv in ring)
            foreach (int first in kv.Value)
            {
                int a = kv.Key, b = first; if (seen.Contains((a, b))) continue;
                var loop = new List<P2>();
                while (seen.Add((a, b))) { loop.Add(nodes[a]); var l = ring[b]; int nx = l[(l.IndexOf(a) + l.Count - 1) % l.Count]; a = b; b = nx; }   // 每次取顺时针方向的下一条，走出来的就是左侧最小区域
                if (Geo.Area(loop) > snap * snap) res.Add(Geo.Clean(loop));
            }
        return res;
    }

    /// <summary>两条平行线之间的中线和间距；重叠段太短返回 false。</summary>
    public static bool Between((P2 A, P2 B) p, (P2 A, P2 B) q, out P2 a, out P2 b, out double gap)
    {
        P2 u = (p.B - p.A).Unit(); a = b = p.A; gap = 0;
        if (Math.Abs(u.Cross((q.B - q.A).Unit())) > 0.005) return false;
        double off = u.Cross(q.A - p.A), s0 = (q.A - p.A).Dot(u), s1 = (q.B - p.A).Dot(u);
        double lo = Math.Min(0, Math.Min(s0, s1)), hi = Math.Max((p.B - p.A).Len, Math.Max(s0, s1));
        if (Math.Min((p.B - p.A).Len, Math.Max(s0, s1)) - Math.Max(0, Math.Min(s0, s1)) <= 0) return false;
        gap = Math.Abs(off); P2 m = u.Left * (off / 2);
        a = p.A + u * lo + m; b = p.A + u * hi + m; return gap > 1e-6;
    }
}
