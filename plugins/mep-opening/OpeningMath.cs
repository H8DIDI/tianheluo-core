// 开洞与套管的纯计算：不引用 Revit，离线测试在 tests/GapToolsTest。长度单位不限（调用方统一用毫米）。
namespace KaifaTools.MepOpening;

internal readonly struct V3
{
    public readonly double X, Y, Z;
    public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
    public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
    public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public V3 Cross(V3 b) => new V3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));
    public V3 Unit() { double l = Length; return l < 1e-12 ? this : this * (1 / l); }
}

/// <summary>洞在墙面 / 板面上的矩形范围（沿 u、v 两个方向的坐标）。</summary>
internal struct UvBox
{
    public double U0, U1, V0, V1;
    public double Width => U1 - U0;
    public double Height => V1 - V0;
    public UvBox Union(UvBox b) => new UvBox { U0 = Math.Min(U0, b.U0), U1 = Math.Max(U1, b.U1), V0 = Math.Min(V0, b.V0), V1 = Math.Max(V1, b.V1) };
    /// <summary>两个洞之间的净距；重叠时为 0。</summary>
    public double Gap(UvBox b)
    {
        double du = Math.Max(0, Math.Max(b.U0 - U1, U0 - b.U1)), dv = Math.Max(0, Math.Max(b.V0 - V1, V0 - b.V1));
        return Math.Sqrt(du * du + dv * dv);
    }
}

internal static class OpeningMath
{
    /// <summary>常用焊接钢管：公称直径、外径、壁厚（毫米）。</summary>
    private static readonly (int Dn, double Od, double T)[] Steel =
    {
        (25, 33.7, 3.2), (32, 42.4, 3.5), (40, 48.3, 3.5), (50, 60.3, 3.8), (65, 76.1, 4), (80, 88.9, 4), (100, 114.3, 4), (125, 139.7, 4),
        (150, 168.3, 4.5), (200, 219.1, 6), (250, 273, 6), (300, 325, 6), (350, 377, 7), (400, 426, 7), (450, 480, 7), (500, 530, 8), (600, 630, 8),
    };

    /// <summary>选套管：内径不小于「管外径（含保温）+ 两侧间隙」的最小一档；比 DN600 还大时按实际尺寸卷管，Dn 返回 0。</summary>
    public static (int Dn, double Od, double T) PickSleeve(double pipeOd, double clearance)
    {
        double need = pipeOd + 2 * clearance;
        foreach (var s in Steel) if (s.Od - 2 * s.T >= need - 1e-6) return s;
        const double t = 10;
        return (0, RoundUp(need + 2 * t, 10), t);
    }

    public static double RoundUp(double v, double step) => step <= 0 ? v : Math.Ceiling(v / step - 1e-6) * step;

    /// <summary>管线截面轮廓上的点（以管中心为原点）。圆取外切正 16 边形，保证不比圆小。</summary>
    public static List<V3> Section(bool round, double width, double height, V3 xDir, V3 yDir)
    {
        var pts = new List<V3>();
        if (round)
        {
            double r = width / 2 / Math.Cos(Math.PI / 16);
            for (int i = 0; i < 16; i++) { double a = Math.PI * (2 * i + 1) / 16; pts.Add(xDir * (r * Math.Cos(a)) + yDir * (r * Math.Sin(a))); }
        }
        else
            foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) pts.Add(xDir * (sx * width / 2) + yDir * (sy * height / 2));
        return pts;
    }

    /// <summary>
    /// 管线扫过墙 / 板时在面上占的范围：截面各点沿管线方向落到进、出两个面上，再投到 u、v。
    /// 斜着穿过时会比截面大。和面的夹角太小（|t·n| &lt; minCos）返回 false。
    /// </summary>
    public static bool Footprint(V3 enter, V3 exit, List<V3> section, V3 u, V3 v, double minCos, out UvBox box)
    {
        box = new UvBox { U0 = double.MaxValue, V0 = double.MaxValue, U1 = double.MinValue, V1 = double.MinValue };
        V3 t = (exit - enter).Unit(), n = u.Cross(v).Unit();
        double tn = t.Dot(n);
        if (Math.Abs(tn) < minCos) return false;
        foreach (var c in new[] { enter, exit })
            foreach (var o in section)
            {
                V3 p = c + o - t * (o.Dot(n) / tn);
                double pu = p.Dot(u), pv = p.Dot(v);
                box.U0 = Math.Min(box.U0, pu); box.U1 = Math.Max(box.U1, pu);
                box.V0 = Math.Min(box.V0, pv); box.V1 = Math.Max(box.V1, pv);
            }
        return true;
    }

    /// <summary>四周加间隙，并把宽、高向上取整（两边均分，中心不动）。</summary>
    public static UvBox Grow(UvBox b, double clearance, double step)
    {
        double w = RoundUp(b.Width + 2 * clearance, step), h = RoundUp(b.Height + 2 * clearance, step);
        double cu = (b.U0 + b.U1) / 2, cv = (b.V0 + b.V1) / 2;
        return new UvBox { U0 = cu - w / 2, U1 = cu + w / 2, V0 = cv - h / 2, V1 = cv + h / 2 };
    }

    /// <summary>净距小于 maxGap 的洞归成一组（按合并后的外框反复归并，直到不再变化）。返回每组的下标。</summary>
    public static List<List<int>> Group(IList<UvBox> boxes, double maxGap)
    {
        var groups = new List<(UvBox Box, List<int> Ids)>();
        for (int i = 0; i < boxes.Count; i++) groups.Add((boxes[i], new List<int> { i }));
        bool again = maxGap > 0;
        while (again)
        {
            again = false;
            for (int i = 0; i < groups.Count && !again; i++)
                for (int j = i + 1; j < groups.Count && !again; j++)
                    if (groups[i].Box.Gap(groups[j].Box) < maxGap)
                    {
                        groups[i] = (groups[i].Box.Union(groups[j].Box), groups[i].Ids.Concat(groups[j].Ids).ToList());
                        groups.RemoveAt(j);
                        again = true;
                    }
        }
        return groups.Select(g => g.Ids).ToList();
    }
}
