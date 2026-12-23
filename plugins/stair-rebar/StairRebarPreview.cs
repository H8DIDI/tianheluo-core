using KaifaTools.Kit;

namespace KaifaTools.StairRebar;

internal static class StairRebarPreview
{
    /// <summary>毫米。slope 是梯板倾角（弧度）。只画板底面，好看清钢筋。</summary>
    public static Scene Make(double len, double wid, double t, double slope, double cov, double dm, double dd, double sm, double sd, double la, double lb, double ratio)
    {
        V3 S = new V3(Math.Cos(slope), 0, Math.Sin(slope)), N = new V3(-Math.Sin(slope), 0, Math.Cos(slope)), W = new V3(0, 1, 0); V3 P(double s, double w, double h) => S * s + W * w + N * h; var r = new Scene();
        r.Poly(Scene.Concrete, P(0, 0, 0), P(len, 0, 0), P(len, wid, 0), P(0, wid, 0)); foreach (double w in new[] { 0, wid }) foreach (double h in new[] { 0, t }) r.Bar(Scene.Concrete, P(0, w, h), P(len, w, h), 8, 8);
        double kg = 0; foreach (var l in StairRebarMath.Lay(len, t, cov, dm, dd, la, lb, ratio))
        {
            double d = l.Main ? dm : dd, e = cov + d / 2, a = l.Main ? e : Math.Max(l.From, e), b = l.Main ? wid - e : Math.Min(l.To, len - e); if (b <= a) continue; int n = StairRebarMath.Count(b - a, l.Main ? sm : sd); if (n > 400) throw new KitException("间距太密。"); bool top = l.H > t / 2;
            for (int i = 0; i < n; i++) { double at = a + (b - a) * i / Math.Max(1, n - 1); if (l.Main) r.Cyl(top ? Scene.Rebar2 : Scene.Rebar, P(l.S0, at, l.H), P(l.S1, at, l.H), d, 0, 6); else r.Cyl(Scene.Accent, P(at, cov, l.H), P(at, wid - cov, l.H), d, 0, 6); } kg += n * (l.Main ? l.S1 - l.S0 : wid - 2 * cov) / 1000 * d * d * 0.00617;
        }
        r.View = "iso-up"; r.Note = $"取第一个梯段：斜长 {len:0}、宽 {wid:0}、板厚 {t:0} mm，约 {kg:0.0} kg。红色下部纵筋，蓝色上部筋，橙色分布筋。"; return r;
    }
}
