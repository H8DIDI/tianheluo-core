using KaifaTools.Kit;

namespace KaifaTools.CutList;

internal sealed class Bar { public string Name = ""; public double Len; }
internal sealed class Stock { public double Len; public List<Bar> Cuts = new List<Bar>(); public double Used; }

internal static class CutMath
{
    /// <summary>
    /// 一维套裁：每根原料能切哪些。kerf 是锯缝，stocks 是可选定尺（不限数量）。先按最长优先放进剩得最少的那根，
    /// 再逐根用「尽量填满」重排，取用料少的结果。下料长度超过最长定尺的放进 tooLong。
    /// </summary>
    public static List<Stock> Nest(IEnumerable<Bar> bars, IList<double> stocks, double kerf, out List<Bar> tooLong)
    {
        double max = stocks.Max(); var all = bars.ToList(); tooLong = all.Where(b => b.Len > max + 1e-6).ToList(); var ok = all.Where(b => b.Len <= max + 1e-6).OrderByDescending(b => b.Len).ToList();
        var a = BestFit(ok, max, kerf); var b2 = Fill(ok, max, kerf); var r = b2.Count < a.Count ? b2 : a;
        foreach (var s in r) s.Len = stocks.Where(x => x >= s.Used - 1e-6).Min();      // 装得下的最短定尺
        return r;
    }
    private static double Need(Stock s, Bar b, double kerf) => s.Used + (s.Cuts.Count > 0 ? kerf : 0) + b.Len;
    private static List<Stock> BestFit(List<Bar> bars, double max, double kerf)
    {
        var r = new List<Stock>();
        foreach (var b in bars) { var s = r.Where(x => Need(x, b, kerf) <= max + 1e-6).OrderByDescending(x => x.Used).FirstOrDefault(); if (s is null) r.Add(s = new Stock { Len = max }); s.Used = Need(s, b, kerf); s.Cuts.Add(b); }
        return r;
    }
    /// <summary>每根都从剩下的里挑一组最接近定尺的（子集和，精度 1 mm），最长的那根必选。</summary>
    private static List<Stock> Fill(List<Bar> bars, double max, double kerf)
    {
        var rest = bars.ToList(); var r = new List<Stock>(); int cap = (int)Math.Floor(max + kerf + 1e-6);
        while (rest.Count > 0)
        {
            int W(Bar b) => (int)Math.Ceiling(b.Len + kerf - 1e-6);
            int left = cap - W(rest[0]); var pick = new List<int> { 0 };
            if (left > 0 && rest.Count > 1)
            {
                var from = new int[left + 1]; for (int i = 0; i <= left; i++) from[i] = -1; from[0] = 0; int lim = Math.Min(rest.Count, 400);
                for (int i = 1; i < lim; i++) { int w = W(rest[i]); for (int v = left; v >= w; v--) if (from[v] < 0 && from[v - w] >= 0 && from[v - w] < i) from[v] = i; }
                int best = left; while (from[best] < 0) best--;
                while (best > 0) { int i = from[best]; pick.Add(i); best -= W(rest[i]); }
            }
            var s = new Stock { Len = max }; foreach (int i in pick.OrderBy(x => x)) { s.Used = Need(s, rest[i], kerf); s.Cuts.Add(rest[i]); }
            foreach (int i in pick.OrderByDescending(x => x)) rest.RemoveAt(i); r.Add(s);
        }
        return r;
    }
    /// <summary>切法文字：2×3000 + 1×2500。</summary>
    public static string Text(Stock s) => string.Join(" + ", s.Cuts.GroupBy(c => Math.Round(c.Len, 1)).OrderByDescending(g => g.Key).Select(g => $"{g.Count()}×{g.Key:0.#}"));
}
