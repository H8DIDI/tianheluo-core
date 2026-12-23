using KaifaTools.Kit;

namespace KaifaTools.MepOptimize;

/// <summary>一段水平（或小坡度）直管。长度单位毫米；x 是沿管线从 A 端量起的距离。</summary>
internal sealed class Run
{
    public long Id; public string Name = "", Sys = "", Size = ""; public int Cat;      // Cat：0 水管 1 风管 2 桥架 3 线管
    public P2 A, U; public double L, Z0, Z1, W, H, Ins, Level; public bool Round, Locked;      // Locked：没选中，只当障碍
    public List<double> Keep = new List<double>();      // 支管接在管身上的位置，翻弯要避开
    public HashSet<int> Near = new HashSet<int>(), NearStat = new HashSet<int>();      // 直接相连的管段和管件，不算碰撞
    // 下面由 Solver 按参数填
    public int Kind; public bool Fixed; public string Why = "";
    public double Fw => W + 2 * Ins; public double Fh => H + 2 * Ins;
    public double Base(double x) => Z0 + (Z1 - Z0) * (L < 1e-6 ? 0 : x / L);
}

/// <summary>不会动的障碍：平面凸轮廓加上下标高。</summary>
internal sealed class Stat { public long Id; public string Name = ""; public P2[] Hull = Array.Empty<P2>(); public double Z0, Z1; public bool Structure, Slab; }

/// <summary>一处翻弯：X0 到 X1 是抬高（D 为负是压低）的平段，两边斜段水平长 R。</summary>
internal sealed class Hop { public double X0, X1, R, D; public List<string> Who = new List<string>(); }

internal sealed class Opt
{
    public static readonly string[] Kinds = { "重力水管", "风管", "桥架", "水管", "线管" };
    public static readonly string[] Dirs = { "哪边省走哪边", "尽量往上翻", "尽量往下翻", "只往上翻", "只往下翻" };
    public double GapMep = 50, GapStr = 50, Angle = 45, Radius = 1.5, End = 100, Between = 300, MaxD = 1500, Step = 10, Clear = 2200, LenCost = 0.5;
    public int Prefer, Budget = 700; public bool SizeFirst, SmallYields = true, Swap = true, Reverse = true, UseIns = true;
    public string Gravity = "排水,污水,废水,雨水,重力,通气,冷凝,Sanitary,Storm,Drain,Waste,Vent", Order = "重力水管,风管,桥架,水管,线管";
    public HashSet<int> Move = new HashSet<int> { 1, 2, 3, 4 };      // 哪些专业可以翻弯（Kinds 的序号）
}

internal sealed class Plan
{
    public List<Hop>[] Hops = Array.Empty<List<Hop>>(); public string[] Fail = Array.Empty<string>(); public double Cost;
    public int HardBefore, HardAfter, GapBefore, GapAfter;
    public int Bends => Hops.Sum(h => h.Count) * 4;
}

/// <summary>管综避让：强的不动，弱的翻弯；按弯头数、翻弯高度和长度打分，再对调先后次序找更省的。</summary>
internal sealed class Solver
{
    private sealed class Pair { public int S; public bool Stat; public double R0, R1, S0, S1; }
    private struct Block { public double X0, X1, Lo, Hi; public int S; public bool Stat; }
    public readonly List<Run> Runs; public readonly List<Stat> Stats; public readonly Opt O;
    private readonly List<Pair>[] _gap, _hard; private readonly double _sin, _tan, _half; private readonly int[] _rank;

    public Solver(List<Run> runs, List<Stat> stats, Opt o)
    {
        Runs = runs; Stats = stats; O = o; double t = o.Angle * Math.PI / 180; _sin = Math.Sin(t); _tan = o.Angle > 89.9 ? double.PositiveInfinity : Math.Tan(t); _half = Math.Tan(t / 2);
        var ord = o.Order.Replace('，', ',').Replace('、', ',').Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        foreach (var x in ord) if (!Opt.Kinds.Contains(x)) throw new KitException($"让位次序里的「{x}」不认识，只能写：{string.Join("、", Opt.Kinds)}。");
        _rank = Opt.Kinds.Select(k => { int i = ord.IndexOf(k); return i < 0 ? 99 : i; }).ToArray();
        var kw = o.Gravity.Replace('，', ',').Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        foreach (var r in runs)
        {
            r.Kind = r.Cat switch { 1 => 1, 2 => 2, 3 => 4, _ => kw.Any(k => r.Sys.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) ? 0 : 3 };
            r.Fixed = r.Locked || !o.Move.Contains(r.Kind); r.Why = r.Locked ? "没选中" : r.Fixed ? Opt.Kinds[r.Kind] + "设成了不动" : "";
        }
        _gap = Pairs(true); _hard = Pairs(false);
    }

    private double Ins(Run r) => O.UseIns ? r.Ins : 0;
    private double Hw(Run r) => r.W / 2 + Ins(r);
    private double Hh(Run r) => r.H / 2 + Ins(r);
    /// <summary>弯头占的直线长度。</summary>
    public double Tangent(Run r) => O.Radius * r.H * _half;
    /// <summary>斜段要放得下两个弯头，所以抬压高度有下限。</summary>
    public double MinD(Run r) => (2 * Tangent(r) + 20) * _sin;

    // ───── 平面上谁和谁会遇到（翻弯不改平面位置，只算一次） ─────
    /// <summary>多边形在 |y| 不超过 h 的范围里的 x 区间（管线自己的坐标）。</summary>
    internal static bool Strip(IList<P2> poly, P2 a, P2 u, double h, out double x0, out double x1)
    {
        double lo = double.MaxValue, hi = double.MinValue; void Add(double x) { lo = Math.Min(lo, x); hi = Math.Max(hi, x); }
        P2 L(P2 p) { var d = p - a; return new P2(d.Dot(u), u.Cross(d)); }
        for (int i = 0; i < poly.Count; i++)
        {
            P2 p = L(poly[i]), q = L(poly[(i + 1) % poly.Count]); if (Math.Abs(p.Y) <= h) Add(p.X);
            foreach (double y in new[] { -h, h }) if ((p.Y - y) * (q.Y - y) < 0) Add(p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y));
        }
        x0 = lo; x1 = hi; return hi > lo;
    }
    private static P2[] Rect(Run r, double x0, double x1, double h) { P2 n = r.U.Left * h, a = r.A + r.U * x0, b = r.A + r.U * x1; return new[] { a - n, b - n, b + n, a + n }; }

    private List<Pair>[] Pairs(bool gap)
    {
        int n = Runs.Count; var res = Enumerable.Range(0, n).Select(_ => new List<Pair>()).ToArray(); double gm = gap ? O.GapMep : 0;
        var box = Runs.Select(r => Box(Rect(r, 0, r.L, Hw(r)))).ToArray(); var sb = Stats.Select(s => Box(s.Hull)).ToArray(); double g0 = Math.Max(O.GapMep, O.GapStr);
        for (int i = 0; i < n; i++)
        {
            var r = Runs[i]; if (r.Locked) continue; double hr = Hw(r);
            for (int k = 0; k < Stats.Count; k++)
            {
                if (r.NearStat.Contains(k) || Apart(box[i], sb[k], g0)) continue; var s = Stats[k]; double g = gap ? s.Structure ? O.GapStr : O.GapMep : 0;
                if (Strip(s.Hull, r.A, r.U, hr + g, out double a, out double b) && b + g > 0 && a - g < r.L) res[i].Add(new Pair { S = k, Stat = true, R0 = Math.Max(0, a - g), R1 = Math.Min(r.L, b + g) });
            }
            for (int k = 0; k < n; k++)
            {
                if (k == i || k < i && !Runs[k].Locked || r.Near.Contains(k) || Apart(box[i], box[k], g0)) continue; var s = Runs[k]; double hs = Hw(s);
                if (!Strip(Rect(s, 0, s.L, hs), r.A, r.U, hr + gm, out double a, out double b)) continue; a = Math.Max(0, a - gm); b = Math.Min(r.L, b + gm); if (b - a < 1e-6) continue;
                // 斜交、平行时重叠很长，切成小段，两根管的高度才对得上位置
                int m = Math.Min(400, Math.Max(1, (int)Math.Ceiling((b - a) / Math.Max(500, 2 * (hs + gm) + 1))));
                for (int j = 0; j < m; j++)
                {
                    double x0 = a + (b - a) * j / m, x1 = a + (b - a) * (j + 1) / m; if (!Strip(Rect(r, x0, x1, hr), s.A, s.U, hs + gm, out double c, out double d)) continue;
                    c = Math.Max(0, c - gm); d = Math.Min(s.L, d + gm); if (d - c < 1e-6) continue;
                    res[i].Add(new Pair { S = k, R0 = x0, R1 = x1, S0 = c, S1 = d }); if (!s.Locked) res[k].Add(new Pair { S = i, R0 = c, R1 = d, S0 = x0, S1 = x1 });
                }
            }
        }
        return res;
    }
    private static (double, double, double, double) Box(IList<P2> p) => (p.Min(q => q.X), p.Min(q => q.Y), p.Max(q => q.X), p.Max(q => q.Y));
    private static bool Apart((double A, double B, double C, double D) p, (double A, double B, double C, double D) q, double g) => p.A > q.C + g || q.A > p.C + g || p.B > q.D + g || q.B > p.D + g;

    // ───── 高度 ─────
    /// <summary>管线在 x0 到 x1 之间占的高度范围（含保温）。</summary>
    public (double Lo, double Hi) Z(Run r, IList<Hop> hops, double x0, double x1)
    {
        double lo = double.MaxValue, hi = double.MinValue, e = Hh(r) * _half; void Add(double v) { lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
        bool free = true;
        foreach (var h in hops)
        {
            double a = Math.Max(x0 - e, h.X0 - h.R), b = Math.Min(x1 + e, h.X1 + h.R); if (a > b) continue; if (x0 >= h.X0 - h.R + e && x1 <= h.X1 + h.R - e) free = false;
            foreach (double x in new[] { a, b }) if (h.R > 1e-6) Add(x < h.X0 ? h.D * (x - h.X0 + h.R) / h.R : x > h.X1 ? h.D * (h.X1 + h.R - x) / h.R : h.D);
            if (a <= h.X1 && b >= h.X0) Add(h.D);
        }
        if (free || lo > hi) Add(0); double p = r.Base(x0), q = r.Base(x1); return (lo + Math.Min(p, q) - Hh(r), hi + Math.Max(p, q) + Hh(r));
    }

    private List<Block> Blocks(int i, List<Hop>[] st, Func<int, bool> use)
    {
        var l = new List<Block>();
        foreach (var p in _gap[i])
            if (p.Stat) { var s = Stats[p.S]; double g = s.Structure ? O.GapStr : O.GapMep; l.Add(new Block { X0 = p.R0, X1 = p.R1, Lo = s.Z0 - g, Hi = s.Z1 + g, S = p.S, Stat = true }); }
            else if (use(p.S)) { var (lo, hi) = Z(Runs[p.S], st[p.S], p.S0, p.S1); l.Add(new Block { X0 = p.R0, X1 = p.R1, Lo = lo - O.GapMep, Hi = hi + O.GapMep, S = p.S }); }
        return l;
    }
    private bool Bad(Run r, IList<Hop> h, Block b) { var (lo, hi) = Z(r, h, b.X0, b.X1); return lo < b.Hi - 0.5 && hi > b.Lo + 0.5; }
    private string Who(Block b) => b.Stat ? Stats[b.S].Name : Runs[b.S].Name;

    // ───── 一根管怎么翻 ─────
    private double CostOf(Run r, Hop h) { bool up = h.D > 0; return (1 + Math.Max(r.W, r.H) / 400) * (4 + Math.Abs(h.D) / 500 + (h.X1 - h.X0) / 1000 * O.LenCost + (O.Prefer == 1 && !up || O.Prefer == 2 && up ? 6 : 0)); }

    private Hop? Grow(Run r, List<Block> bs, double x0, double x1, int dir, out string why)
    {
        why = ""; double d = MinD(r), tan = Tangent(r), e = Hh(r) * _half; double Slope(double v) => double.IsPositiveInfinity(_tan) ? 0 : v / _tan;
        double RoundUp(double v) => Math.Ceiling(v / Math.Max(1, O.Step) - 1e-6) * Math.Max(1, O.Step); d = RoundUp(d); var one = new Hop[1];
        for (int it = 0; it < 500; it++)
        {
            if (x1 - x0 < 2 * tan) { double m = (x0 + x1) / 2; x0 = m - tan; x1 = m + tan; }
            if (d > O.MaxD) { why = $"要{(dir > 0 ? "抬高" : "压低")}超过 {O.MaxD:0} mm"; return null; }
            double run = Slope(d); var h = one[0] = new Hop { X0 = x0, X1 = x1, R = run, D = d * dir };
            if (x0 - run - tan < O.End || x1 + run + tan > r.L - O.End) { why = "两端直段不够长，放不下翻弯"; return null; }
            if (r.Keep.Any(k => k > x0 - run - tan && k < x1 + run + tan)) { why = "这一段接着支管"; return null; }
            if (dir < 0 && O.Clear > 0 && Math.Min(r.Base(x0), r.Base(x1)) - d - Hh(r) < r.Level + O.Clear) { why = $"压下去净高不到 {O.Clear:0} mm"; return null; }
            bool ch = false;
            foreach (var b in bs)
            {
                if (b.X1 <= x0 - run - e || b.X0 >= x1 + run + e || !Bad(r, one, b)) continue;
                if (b.X0 - e < x0 - 0.01) { x0 = b.X0 - e; ch = true; }      // 拐角内侧会低一点，平段两头多留 e
                if (b.X1 + e > x1 + 0.01) { x1 = b.X1 + e; ch = true; }
                if (ch) break;
                double lo = Math.Min(r.Base(b.X0), r.Base(b.X1)) - Hh(r), hi = Math.Max(r.Base(b.X0), r.Base(b.X1)) + Hh(r), need = RoundUp(dir > 0 ? b.Hi - lo : hi - b.Lo);
                if (need > d + 0.01) { d = need; ch = true; break; }
                why = "翻弯的斜段又碰到" + Who(b); return null;
            }
            if (!ch) { h.Who = new List<string>(); return h; }
        }
        why = "找不到合适的高度"; return null;
    }

    /// <summary>返回 null 表示翻不开，why 是原因。</summary>
    private List<Hop>? Solve(Run r, List<Block> bs, out string why)
    {
        why = ""; var none = new List<Hop>(); var hit = bs.Where(b => Bad(r, none, b)).OrderBy(b => b.X0).ToList(); if (hit.Count == 0) return none;
        if (r.Fixed) { why = r.Why + "，要由对方让"; return null; }
        var g = new List<(double A, double B)>(); foreach (var b in hit) if (g.Count > 0 && b.X0 <= g[g.Count - 1].B + 1) g[g.Count - 1] = (g[g.Count - 1].A, Math.Max(g[g.Count - 1].B, b.X1)); else g.Add((b.X0, b.X1));
        string w = ""; Hop? Best(double a, double b)
        {
            Hop? m = null; string w1 = "", w2 = ""; if (O.Prefer != 4) m = Grow(r, bs, a, b, 1, out w1); if (O.Prefer != 3) { var k = Grow(r, bs, a, b, -1, out w2); if (k != null && (m == null || CostOf(r, k) < CostOf(r, m))) m = k; }
            if (m == null) w = w1 == w2 || w2 == "" ? w1 : w1 == "" ? w2 : $"往上：{w1}；往下：{w2}"; return m;
        }
        double gapx = O.Between + 2 * Tangent(r); var hs = new List<Hop?>(); foreach (var (a, b) in g) hs.Add(Best(a, b));
        for (; ; )
        {
            int at = -1; Hop? mg = null;
            for (int i = 0; i + 1 < g.Count && at < 0; i++)
            {
                Hop? p = hs[i], q = hs[i + 1]; bool near = p != null && q != null && q.X0 - q.R - (p.X1 + p.R) < gapx, bad = p == null || q == null;
                if (near || bad) { mg = Best(g[i].A, g[i + 1].B); if (near || mg != null) at = i; }
                else if (g[i + 1].A - g[i].B < 30000) { mg = Best(g[i].A, g[i + 1].B); if (mg != null && CostOf(r, mg) < CostOf(r, p!) + CostOf(r, q!) - 1e-6) at = i; }      // 两处并成一处更省
            }
            if (at < 0) break; g[at] = (g[at].A, g[at + 1].B); g.RemoveAt(at + 1); hs[at] = mg; hs.RemoveAt(at + 1);
        }
        if (hs.Any(h => h == null)) { if (w.Length == 0) foreach (var (a, b) in g) if (Best(a, b) == null) break; why = w; return null; }
        var res = hs.Select(h => h!).ToList(); if (bs.Any(b => Bad(r, res, b))) { why = "几处翻弯挤在一起"; return null; }
        foreach (var b in hit) { var h = res.FirstOrDefault(x => b.X1 > x.X0 - x.R && b.X0 < x.X1 + x.R); string s = Who(b); if (h != null && !h.Who.Contains(s)) h.Who.Add(s); }
        return res;
    }

    // ───── 整体 ─────
    private (List<Hop>[] St, string[] Fail, double Cost) Pass(List<int> order)
    {
        int n = Runs.Count; var st = Enumerable.Range(0, n).Select(_ => new List<Hop>()).ToArray(); var fail = Enumerable.Repeat("", n).ToArray(); var on = new bool[n];
        for (int i = 0; i < n; i++) if (Runs[i].Fixed) on[i] = true;
        foreach (int i in order) { var h = Solve(Runs[i], Blocks(i, st, k => on[k]), out string w); if (h == null) fail[i] = w; else st[i] = h; on[i] = true; }
        if (O.Reverse)      // 弱的翻不开，试试让挡着它的强管翻
            foreach (int i in order)
            {
                if (fail[i].Length == 0) continue; var none = st[i]; bool ok = true; var bad = Blocks(i, st, _ => true).Where(b => Bad(Runs[i], none, b)).ToList(); if (bad.Any(b => b.Stat || Runs[b.S].Fixed)) continue; var back = new Dictionary<int, List<Hop>>();
                foreach (int k in bad.Select(b => b.S).Distinct()) { var h = Solve(Runs[k], Blocks(k, st, _ => true), out _); if (h == null) { ok = false; break; } back[k] = st[k]; st[k] = h; }
                if (ok) fail[i] = ""; else foreach (var p in back) st[p.Key] = p.Value;
            }
        double c = 0; for (int i = 0; i < n; i++) c += st[i].Sum(h => CostOf(Runs[i], h)) + (fail[i].Length > 0 ? 1000 : 0); return (st, fail, c);
    }

    public Plan Go()
    {
        var order = Enumerable.Range(0, Runs.Count).Where(i => !Runs[i].Fixed).ToList(); int s = O.SmallYields ? -1 : 1; double Sz(int i) => s * Runs[i].W * Runs[i].H; int K(int i) => _rank[Runs[i].Kind];
        order = (O.SizeFirst ? order.OrderBy(Sz).ThenBy(K) : order.OrderBy(K).ThenBy(Sz)).ThenByDescending(i => Runs[i].L).ThenBy(i => Runs[i].Id).ToList();
        var best = Pass(order); var sw = System.Diagnostics.Stopwatch.StartNew(); bool again = O.Swap;
        while (again && sw.ElapsedMilliseconds < O.Budget)
        {
            again = false;
            foreach (int i in order.ToList())
            {
                if (best.St[i].Count == 0 && best.Fail[i].Length == 0) continue; int at = order.IndexOf(i);
                foreach (int k in _gap[i].Where(p => !p.Stat && !Runs[p.S].Fixed && (O.SizeFirst || _rank[Runs[p.S].Kind] == _rank[Runs[i].Kind])).Select(p => p.S).Distinct().ToList())
                {
                    int to = order.IndexOf(k); if (to > at) continue; if (sw.ElapsedMilliseconds >= O.Budget) break;
                    var o2 = order.ToList(); o2.RemoveAt(at); o2.Insert(to, i); var r = Pass(o2); if (r.Cost < best.Cost - 1e-6) { best = r; order = o2; at = to; again = true; }
                }
            }
        }
        var zero = Runs.Select(_ => new List<Hop>()).ToArray(); var p2 = new Plan { Hops = best.St, Fail = best.Fail, Cost = best.Cost };
        (p2.HardBefore, p2.GapBefore) = Count(zero); (p2.HardAfter, p2.GapAfter) = Count(best.St); return p2;
    }

    /// <summary>真碰上的对数、和净距不够的对数（含真碰上的）。</summary>
    public (int Hard, int Gap) Count(List<Hop>[] st) => (Clashes(st, false).Count, Clashes(st, true).Count);
    public HashSet<(int R, int S, bool Stat)> Clashes(List<Hop>[] st, bool gap)
    {
        var set = new HashSet<(int, int, bool)>(); var ps = gap ? _gap : _hard;
        for (int i = 0; i < Runs.Count; i++) foreach (var p in ps[i])
            {
                var (lo, hi) = Z(Runs[i], st[i], p.R0, p.R1); double a, b, g = !gap ? 0 : p.Stat && Stats[p.S].Structure ? O.GapStr : O.GapMep; if (p.Stat) { a = Stats[p.S].Z0; b = Stats[p.S].Z1; } else (a, b) = Z(Runs[p.S], st[p.S], p.S0, p.S1);
                if (lo < b + g - 0.5 && hi > a - g + 0.5) set.Add(p.Stat || Runs[p.S].Locked ? (i, p.S, p.Stat) : (Math.Min(i, p.S), Math.Max(i, p.S), false));
            }
        return set;
    }

    /// <summary>翻弯后的折点：x 和轴线标高，头尾是原来的管端。</summary>
    public static List<(double X, double Z)> Points(Run r, IEnumerable<Hop> hops)
    {
        var l = new List<(double, double)> { (0, r.Z0) };
        foreach (var h in hops.OrderBy(h => h.X0)) { double a = h.X0 - h.R, b = h.X1 + h.R; l.Add((a, r.Base(a))); l.Add((h.X0, r.Base(h.X0) + h.D)); l.Add((h.X1, r.Base(h.X1) + h.D)); l.Add((b, r.Base(b))); }
        l.Add((r.L, r.Z1)); return l;
    }
}
