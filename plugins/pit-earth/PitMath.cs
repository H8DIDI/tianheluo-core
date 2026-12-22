using KaifaTools.Kit;

namespace KaifaTools.PitEarth;

/// <summary>一个基坑：坑底轮廓（已含工作面）、坑底标高、放坡系数（每下挖 1 向外放 Slope）。</summary>
internal sealed class Pit { public string Name = ""; public List<P2> Base = new List<P2>(); public double Bottom, Slope; public double Vol, Area, MaxDepth, AvgZ, Fill; }

internal static class PitMath
{
    /// <summary>坑面在 p 处的标高：坑底以内是坑底，外面按放坡升高；直壁且在外面返回 null。</summary>
    public static double? Surface(Pit p, P2 q)
    {
        if (Geo.Inside(q, p.Base)) return p.Bottom; if (p.Slope <= 1e-9) return null; return p.Bottom + Geo.Dist(q, p.Base) / p.Slope;
    }
    /// <summary>
    /// 网格法算挖方：每格中心取所有坑里最低的坑面，和地面比较。重叠部分归给更低的那个坑，不重复算。
    /// 边界格用 3×3 细分，减小锯齿误差。返回没有地面数据的格子数。
    /// </summary>
    public static int Dig(IList<Pit> pits, Func<P2, double?> ground, double cell, double reach)
    {
        int miss = 0; if (pits.Count == 0) return 0; var box = pits.Select(p => { double d = p.Slope > 0 ? reach * p.Slope : 0; return (X0: p.Base.Min(q => q.X) - d, X1: p.Base.Max(q => q.X) + d, Y0: p.Base.Min(q => q.Y) - d, Y1: p.Base.Max(q => q.Y) + d); }).ToList(); var gz = new double[pits.Count]; var gn = new double[pits.Count];
        double x0 = box.Min(b => b.X0), y0 = box.Min(b => b.Y0); var cells = new HashSet<(int, int)>(); foreach (var b in box) for (int i = (int)((b.X0 - x0) / cell); i <= (int)((b.X1 - x0) / cell); i++) for (int j = (int)((b.Y0 - y0) / cell); j <= (int)((b.Y1 - y0) / cell); j++) cells.Add((i, j));
        double sub = cell / 3, da = sub * sub;
        foreach (var (i, j) in cells)
        {
            var mid = new P2(x0 + (i + 0.5) * cell, y0 + (j + 0.5) * cell); var near = new List<int>(); for (int k = 0; k < pits.Count; k++) if (mid.X > box[k].X0 - cell && mid.X < box[k].X1 + cell && mid.Y > box[k].Y0 - cell && mid.Y < box[k].Y1 + cell) near.Add(k); if (near.Count == 0) continue;
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
            {
                var q = mid + new P2(a * sub, b * sub); int best = -1; double low = double.MaxValue; foreach (int k in near) if (Surface(pits[k], q) is { } z && z < low) { low = z; best = k; } if (best < 0) continue; if (ground(q) is not { } g) { if (Geo.Inside(q, pits[best].Base)) miss++; continue; } if (g <= low) continue;
                var p = pits[best]; p.Vol += (g - low) * da; p.Area += da; p.MaxDepth = Math.Max(p.MaxDepth, g - low); gz[best] += g * da; gn[best] += da;
            }
        }
        for (int k = 0; k < pits.Count; k++) pits[k].AvgZ = gn[k] > 0 ? gz[k] / gn[k] : 0; return miss;
    }
    /// <summary>规整棱台公式（地面水平时核对用）：V = h/3 (A1+A2+√(A1A2))。</summary>
    public static double Frustum(double a, double b, double h, double slope) { double A = a * b, B = (a + 2 * h * slope) * (b + 2 * h * slope), M = (a + h * slope) * (b + h * slope); return h / 6 * (A + 4 * M + B); }
}
