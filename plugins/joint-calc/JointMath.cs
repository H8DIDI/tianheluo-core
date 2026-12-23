using KaifaTools.Kit;

namespace KaifaTools.JointCalc;

/// <summary>螺栓群和角焊缝验算，GB 50017-2017 第 11 章。单位 N、mm。不碰 Revit。</summary>
internal static class JointMath
{
    public static readonly int[] Dia = { 12, 16, 20, 22, 24, 27, 30 };
    private static readonly double[] P109 = { 0, 100, 155, 190, 225, 290, 355 }, P88 = { 0, 80, 125, 150, 175, 230, 280 }, Ae = { 84.3, 156.7, 244.8, 303.4, 352.5, 459.4, 560.6 };
    public static readonly string[] Kinds = { "10.9 级高强螺栓，摩擦型", "8.8 级高强螺栓，摩擦型", "10.9 级高强螺栓，承压型", "8.8 级高强螺栓，承压型", "C 级普通螺栓（4.6、4.8 级）" };
    /// <summary>预拉力 kN，表 11.4.2-2。</summary>
    public static double Pre(int kind, int di) => kind is 0 or 2 ? P109[di] : P88[di];
    /// <summary>标准孔直径。</summary>
    public static double Hole(int d) => d <= 16 ? d + 1.5 : d <= 24 ? d + 2 : d + 3;

    /// <summary>单个螺栓抗剪承载力 N。nf 剪切面或摩擦面数，t 较小总厚度，fcb 承压强度，mu 抗滑移系数。</summary>
    public static double Shear(int kind, int di, int nf, double t, double fcb, double mu)
    {
        int d = Dia[di]; if (kind <= 1) return 0.9 * 1.0 * nf * mu * Pre(kind, di) * 1000;
        double fv = kind == 2 ? 310 : kind == 3 ? 250 : 140, a = kind == 4 ? Math.PI * d * d / 4 : Ae[di]; return Math.Min(nf * a * fv, d * t * fcb);      // 承压型按螺纹在剪切面处
    }
    public static double Tension(int kind, int di) => kind <= 1 ? 0.8 * Pre(kind, di) * 1000 : Ae[di] * (kind == 2 ? 500 : kind == 3 ? 400 : 170);

    /// <summary>螺栓群在剪力 V（竖向）、轴力 N（水平向）、面内扭矩 T 下受力最大的一个螺栓 N。rows×cols，间距 p（竖向）、g（水平）。</summary>
    public static double Worst(int rows, int cols, double p, double g, double v, double n, double t)
    {
        double s2 = 0, best = 0; double X(int c) => (c - (cols - 1) / 2.0) * g; double Y(int r) => (r - (rows - 1) / 2.0) * p; for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) s2 += X(c) * X(c) + Y(r) * Y(r); int k = rows * cols;
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) { double fx = n / k + (s2 > 0 ? t * Y(r) / s2 : 0), fy = v / k + (s2 > 0 ? t * X(c) / s2 : 0); best = Math.Max(best, Math.Sqrt(fx * fx + fy * fy)); }
        return best;
    }
    /// <summary>间距边距检查，表 11.5.2：中距 ≥ 3d0，端距 ≥ 2d0，边距 ≥ 1.5d0（切割边）。</summary>
    public static List<string> Layout(int d, int rows, int cols, double p, double g, double e1, double e2) { double h = Hole(d); var r = new List<string>(); if (rows > 1 && p < 3 * h - 0.01) r.Add($"竖向间距小于 3 倍孔径（{3 * h:0}）"); if (cols > 1 && g < 3 * h - 0.01) r.Add($"横向间距小于 3 倍孔径（{3 * h:0}）"); if (e1 < 2 * h - 0.01) r.Add($"端距小于 2 倍孔径（{2 * h:0}）"); if (e2 < 1.5 * h - 0.01) r.Add($"边距小于 1.5 倍孔径（{1.5 * h:0}）"); return r; }

    /// <summary>两条竖向角焊缝受剪力 V、轴力 N（垂直焊缝）、弯矩 M（面外）的折算应力，11.2.2：√((σf/βf)²+τf²) ≤ ffw。</summary>
    public static double Weld(double hf, double len, double v, double n, double m, bool dynamic)
    {
        double he = 0.7 * hf, lw = len - 2 * hf; if (lw <= 0) throw new KitException("焊缝太短，扣掉两端起灭弧后没有有效长度。"); double a = 2 * he * lw, w = 2 * he * lw * lw / 6, s = n / a + m / w, t = v / a, b = dynamic ? 1 : 1.22; return Math.Sqrt(s / b * (s / b) + t * t);
    }
    /// <summary>角焊缝最小焊脚（母材厚度取较厚的，低氢焊条按较薄的），GB 50017 表 11.3.5。</summary>
    public static double MinLeg(double t) => t <= 6 ? 3 : t <= 12 ? 5 : t <= 20 ? 6 : 8;
}
