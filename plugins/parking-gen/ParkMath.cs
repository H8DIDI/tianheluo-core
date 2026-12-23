using KaifaTools.Kit;

namespace KaifaTools.ParkingGen;

/// <summary>在边界里排车位，mm。按平行车道的“车位-车道-车位”模块平移、换角度试排，取数量最多的。</summary>
internal static class ParkMath
{
    internal sealed class Set { public double W = 2400, L = 5300, Aisle = 5500, Angle = 90, Margin = 200, Step = 500; public bool Cross = true; }
    internal sealed class Result { public List<P2[]> Cars = new List<P2[]>(); public List<P2[]> Aisles = new List<P2[]>(); public double Turn; }

    /// <summary>一个车位在自身坐标里的四角：前边（靠车道）从原点沿 +X，车位向 +Y 伸。up=false 时向 -Y。Pitch 是沿车道的间距，Depth 是垂直车道的进深。</summary>
    public static (double Pitch, double Depth) Size(Set s) { double a = s.Angle * Math.PI / 180; return s.Angle < 1 ? (s.L, s.W) : (s.W / Math.Sin(a), s.L * Math.Sin(a) + s.W * Math.Cos(a)); }
    private static P2[] Car(Set s, double x, double y, bool up)
    {
        P2[] q; if (s.Angle < 1) q = new[] { new P2(0, 0), new P2(s.L, 0), new P2(s.L, s.W), new P2(0, s.W) };
        else { double a = s.Angle * Math.PI / 180; P2 u = new P2(Math.Cos(a), Math.Sin(a)), v = new P2(-Math.Sin(a), Math.Cos(a)); P2 o = new P2(s.W * Math.Sin(a), 0); q = new[] { o, o + u * s.L, o + u * s.L + v * s.W, o + v * s.W }; }
        return q.Select(p => new P2(x + p.X, up ? y + p.Y : y - p.Y)).ToArray();
    }

    public static Result Best(IList<P2> bound, IList<IList<P2>> holes, Set s)
    {
        var turns = new List<double>(); for (int i = 0; i < bound.Count; i++) { P2 e = bound[(i + 1) % bound.Count] - bound[i]; if (e.Len < 3000) continue; double t = Math.Atan2(e.Y, e.X); foreach (double k in s.Cross ? new[] { 0, Math.PI / 2 } : new[] { 0.0 }) { double q = (t + k) % Math.PI; if (q < 0) q += Math.PI; if (!turns.Any(z => Math.Abs(z - q) < 0.02 || Math.Abs(Math.Abs(z - q) - Math.PI) < 0.02)) turns.Add(q); } } if (turns.Count == 0) turns.Add(0); Result best = new Result(); foreach (double t in turns.Take(12)) { var r = One(bound, holes, s, t); if (r.Cars.Count > best.Cars.Count) best = r; } return best;
    }

    private static Result One(IList<P2> bound0, IList<IList<P2>> holes0, Set s, double turn)
    {
        var b = bound0.Select(p => p.Rot(-turn)).ToList(); if (Geo.Area(b) < 0) b.Reverse(); if (s.Margin > 0) b = Geo.Offset(b, -s.Margin); if (Geo.Area(b) <= 0) return new Result(); var hs = holes0.Select(h => (IList<P2>)h.Select(p => p.Rot(-turn)).ToList()).ToList(); double x0 = b.Min(p => p.X), x1 = b.Max(p => p.X), y0 = b.Min(p => p.Y), y1 = b.Max(p => p.Y); var (pitch, dep) = Size(s); double mod = 2 * dep + s.Aisle; var best = new Result();
        // 平移一个模块内的所有起点，顶上不够整模块时允许只剩一排
        for (double off = 0; off < mod; off += s.Step)
        {
            var r = new Result { Turn = turn }; for (double y = y0 - mod + off; y < y1; y += mod)
            {
                double a0 = y + dep, a1 = a0 + s.Aisle; bool any = false; foreach (bool up in new[] { false, true })
                {
                    double yy = up ? a1 : a0; double x = x0; while (x + pitch <= x1 + 1)
                    {
                        var car = Car(s, x, yy, up); double cx1 = car.Max(p => p.X); P2[] front = { new P2(x, a0 + 1), new P2(x + pitch, a0 + 1), new P2(x + pitch, a1 - 1), new P2(x, a1 - 1) };
                        if (cx1 <= x1 + 1 && In(car, b, hs) && In(front, b, hs)) { r.Cars.Add(car); any = true; x += pitch; } else x += Math.Min(100, pitch / 10);
                    }
                }
                if (any) r.Aisles.Add(new[] { new P2(x0, a0), new P2(x1, a0), new P2(x1, a1), new P2(x0, a1) });
            }
            if (r.Cars.Count > best.Cars.Count) best = r;
        }
        best.Cars = best.Cars.Select(q => q.Select(p => p.Rot(turn)).ToArray()).ToList(); best.Aisles = best.Aisles.Select(q => q.Select(p => p.Rot(turn)).ToArray()).ToList(); return best;
    }

    /// <summary>凸四边形整个在边界里，并且不碰任何障碍。</summary>
    public static bool In(IList<P2> q, IList<P2> b, IList<IList<P2>> holes)
    {
        P2 c = Geo.Centroid(q); var t = q.Select(p => c + (p - c) * 0.9995).ToList(); foreach (var p in t) if (!Geo.Inside(p, b)) return false; if (Crosses(t, b)) return false; foreach (var p in b) if (Geo.Inside(p, t)) return false;
        foreach (var h in holes) { if (h.Any(p => Geo.Inside(p, t)) || t.Any(p => Geo.Inside(p, h)) || Crosses(t, h)) return false; } return true;
    }
    private static bool Crosses(IList<P2> a, IList<P2> b) { for (int i = 0; i < a.Count; i++) for (int j = 0; j < b.Count; j++) { P2 p = a[i], u = a[(i + 1) % a.Count] - p, q = b[j], v = b[(j + 1) % b.Count] - q; if (Geo.Hit(p, u, q, v, out double s, out double t) && s is >= 0 and <= 1 && t is >= 0 and <= 1) return true; } return false; }
}
