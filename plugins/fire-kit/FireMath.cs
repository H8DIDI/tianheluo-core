using KaifaTools.Kit;

namespace KaifaTools.FireKit;

/// <summary>防火封堵做法和钢构件截面形状系数。不碰 Revit。</summary>
internal static class FireMath
{
    /// <summary>封堵做法建议。plastic 可燃管，dia 外径 mm。</summary>
    public static string Seal(string kind, bool plastic, double dia, bool wall) => kind switch
    {
        "风管" => "穿越处设防火阀（70 ℃，排烟 280 ℃），风管与洞口缝隙用防火封堵材料填实，两侧 2 m 内用不燃保温",
        "桥架" => "洞口内用防火包或防火板加防火泥分层封堵，桥架内部也要封",
        "线管" => "管口和缝隙用防火密封胶封堵",
        _ => plastic && dia >= 50 ? (wall ? "两侧" : "板下") + "加阻火圈，缝隙用防火密封胶" : "缝隙用岩棉填实，表面打防火密封胶"
    };
    public static bool Plastic(string n) => new[] { "PVC", "UPVC", "PE", "PP", "塑", "HDPE", "ABS" }.Any(k => n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) && new[] { "钢塑", "衬塑", "涂塑" }.All(k => !n.Contains(k));
    /// <summary>截面形状系数 Fi/V（1/m）：受火面积 ÷ 体积。</summary>
    public static double Factor(double area, double vol) => vol <= 0 ? 0 : area / vol;
    /// <summary>涂层厚度表：每行「形状系数上限 厚度 mm」。</summary>
    public static double Thick(List<(double F, double T)> t, double f) { foreach (var (a, b) in t) if (f <= a + 1e-6) return b; return t[t.Count - 1].T; }
    public static List<(double F, double T)> Table(IEnumerable<string> lines) { var r = new List<(double, double)>(); foreach (var l in lines) { var p = l.Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2 || !Csv.Num(p[0], out double a) || !Csv.Num(p[1], out double b)) throw new KitException($"厚度表这行看不懂：{l}"); r.Add((a, b)); } return r.Count > 0 ? r.OrderBy(x => x.Item1).ToList() : throw new KitException("厚度表是空的。"); }
}
