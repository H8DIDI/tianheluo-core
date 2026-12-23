using KaifaTools.Kit;

namespace KaifaTools.PlanGen;

/// <summary>按房间面积表排矩形平面，mm。面积按墙中心线算。</summary>
internal static class PlanMath
{
    internal sealed class Need { public string Name = ""; public double Area; }
    internal sealed class Room { public string Name = ""; public double Want, X0, Y0, X1, Y1; public P2? Door; public double Area => (X1 - X0) * (Y1 - Y0) / 1e6; }

    /// <summary>每行：名称 面积㎡ [数量]。</summary>
    public static List<Need> Read(IEnumerable<string> lines)
    {
        var l = new List<Need>(); foreach (var s in lines)
        {
            var p = s.Split(new[] { ' ', '\t', ',', '，', ';' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length == 0) continue; if (p.Length < 2 || !Csv.Num(p[1].Replace("㎡", "").Replace("m²", "").Replace("m2", ""), out double a) || a <= 0) throw new KitException($"这行看不懂：{s}\n写法是：名称 面积 数量"); int n = 1; if (p.Length > 2 && !(int.TryParse(p[2], out n) && n is > 0 and <= 500)) throw new KitException($"数量要是 1 到 500 的整数：{s}");
            for (int i = 1; i <= n; i++) l.Add(new Need { Name = n > 1 ? p[0] + i : p[0], Area = a });
        }
        return l.Count > 0 ? l : throw new KitException("面积表是空的。");
    }

    /// <summary>中间一条走廊，房间排在两边（或一边）。depth 是单侧进深；step 是开间模数。</summary>
    public static List<Room> Corridor(IList<Need> ns, double depth, double cor, bool both, double step, double door)
    {
        var res = new List<Room>(); double xa = 0, xb = 0; var next = new List<(Need N, bool Up)>(); foreach (var n in ns) next.Add((n, true));
        double W(Need n) { double w = n.Area * 1e6 / depth; return step > 0 ? Math.Max(step, KitMathRound(w, step)) : w; }
        if (both) { double a = 0, b = 0; for (int i = 0; i < next.Count; i++) { double w = W(next[i].N); bool up = a <= b; next[i] = (next[i].N, up); if (up) a += w; else b += w; } }
        foreach (var (n, up) in next) { double w = W(n); if (w < door + 200) throw new KitException($"「{n.Name}」按这个进深开间只有 {w:0} mm，放不下门。把进深改小。"); if (up) { res.Add(new Room { Name = n.Name, Want = n.Area, X0 = xa, X1 = xa + w, Y0 = cor, Y1 = cor + depth, Door = new P2(xa + 150 + door / 2, cor) }); xa += w; } else { res.Add(new Room { Name = n.Name, Want = n.Area, X0 = xb, X1 = xb + w, Y0 = -depth, Y1 = 0, Door = new P2(xb + 150 + door / 2, 0) }); xb += w; } }
        res.Add(new Room { Name = "走廊", X0 = 0, X1 = Math.Max(xa, xb), Y0 = 0, Y1 = cor }); return res;
    }
    private static double KitMathRound(double v, double s) => Math.Round(v / s, MidpointRounding.AwayFromZero) * s;

    /// <summary>方块图：把所有房间铺满一个长宽比给定的矩形，每间尽量接近正方形（squarified treemap）。</summary>
    public static List<Room> Tree(IList<Need> ns, double ratio)
    {
        double tot = ns.Sum(n => n.Area) * 1e6, W = Math.Sqrt(tot * ratio), H = tot / W; var q = ns.OrderByDescending(n => n.Area).ToList(); var res = new List<Room>(); double x = 0, y = 0, w = W, h = H; int i = 0;
        while (i < q.Count)
        {
            double side = Math.Min(w, h), sum = 0, best = double.MaxValue; int k = i; for (int j = i; j < q.Count; j++) { double s = sum + q[j].Area * 1e6, t = s / side, worst = 0; for (int m = i; m <= j; m++) { double l = q[m].Area * 1e6 / t; worst = Math.Max(worst, Math.Max(l / t, t / l)); } if (worst > best) break; best = worst; sum = s; k = j; }
            double th = sum / side, p = 0; for (int m = i; m <= k; m++) { double l = q[m].Area * 1e6 / th; res.Add(w >= h ? new Room { Name = q[m].Name, Want = q[m].Area, X0 = x, X1 = x + th, Y0 = y + p, Y1 = y + p + l } : new Room { Name = q[m].Name, Want = q[m].Area, X0 = x + p, X1 = x + p + l, Y0 = y, Y1 = y + th }); p += l; }
            if (w >= h) { x += th; w -= th; } else { y += th; h -= th; } i = k + 1;
        }
        return res;
    }

    /// <summary>去重后的墙中线：同一条线上重叠、相接的边合成一段。outer 表示这段只有一侧有房间。</summary>
    public static List<(P2 A, P2 B)> Walls(IList<Room> rs)
    {
        var res = new List<(P2, P2)>(); void One(IEnumerable<(double C, double A, double B)> es, bool vert)
        {
            foreach (var g in es.GroupBy(e => Math.Round(e.C))) { double a = double.NaN, b = 0; foreach (var e in g.OrderBy(e => e.A)) { if (double.IsNaN(a)) { a = e.A; b = e.B; } else if (e.A <= b + 1) b = Math.Max(b, e.B); else { Add(g.First().C, a, b); a = e.A; b = e.B; } } if (!double.IsNaN(a)) Add(g.First().C, a, b); }
            void Add(double c, double a, double b) => res.Add(vert ? (new P2(c, a), new P2(c, b)) : (new P2(a, c), new P2(b, c)));
        }
        One(rs.SelectMany(r => new[] { (r.Y0, r.X0, r.X1), (r.Y1, r.X0, r.X1) }), false); One(rs.SelectMany(r => new[] { (r.X0, r.Y0, r.Y1), (r.X1, r.Y0, r.Y1) }), true); return res;
    }
}
