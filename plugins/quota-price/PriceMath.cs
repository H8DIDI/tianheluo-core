using KaifaTools.Kit;

namespace KaifaTools.QuotaPrice;

/// <summary>自备定额库：读表、挂接、取费。</summary>
internal static class PriceMath
{
    internal sealed class Quota { public string Code = "", Name = "", Unit = ""; public double Factor = 1, Labor, Mat, Mach; public string[] Keys = Array.Empty<string>(); public string Cat = "", By = ""; public double Price => Labor + Mat + Mach; }

    /// <summary>表头：编号,名称,单位,人工费,材料费,机械费,类别,关键字,工程量。只有一列单价时写「单价」，算进材料费。单位带数字（10m³、100m2）自动换算。</summary>
    public static List<Quota> Read(List<string[]> rows, List<string> bad)
    {
        int h = rows.FindIndex(r => r.Any(x => x.Contains("编号") || x.Contains("编码")) && r.Any(x => x.Contains("单位"))); if (h < 0) throw new KitException("定额表第一行要有表头：编号,名称,单位,人工费,材料费,机械费,类别,关键字,工程量"); int C(params string[] k) => Array.FindIndex(rows[h], x => k.Any(x.Contains)); int a = C("编号", "编码"), b = C("名称"), u = C("单位"), l = C("人工"), m = C("材料"), j = C("机械"), p = C("单价", "基价"), ct = C("类别"), ky = C("关键"), by = C("工程量", "计量"); if (l < 0 && m < 0 && p < 0) throw new KitException("定额表里没有「单价」或「人工费、材料费、机械费」。");
        string G(string[] r, int i) => i >= 0 && i < r.Length ? r[i].Trim() : ""; double N(string[] r, int i) => Csv.Num(G(r, i).Replace(",", ""), out double v) ? v : 0; var q = new List<Quota>(); for (int i = h + 1; i < rows.Count; i++) { var r = rows[i]; if (G(r, a).Length == 0) continue; var (f, un) = Unit(G(r, u)); var x = new Quota { Code = G(r, a), Name = G(r, b), Unit = un, Factor = f, Labor = N(r, l), Mat = N(r, m), Mach = N(r, j), Cat = G(r, ct), By = G(r, by), Keys = G(r, ky).Split(new[] { '|', '、' }, StringSplitOptions.RemoveEmptyEntries).Select(k => k.Trim()).ToArray() }; if (x.Price == 0) x.Mat = N(r, p); if (x.Price <= 0) { bad.Add($"{x.Code} 没有单价"); continue; } if (un.Length == 0) { bad.Add($"{x.Code} 单位「{G(r, u)}」不认识"); continue; } q.Add(x); }
        return q;
    }
    /// <summary>「10m³」→ (10, m³)。支持 m³ m² m t kg 个。</summary>
    public static (double F, string U) Unit(string s)
    {
        s = s.Trim().Replace("立方米", "m³").Replace("平方米", "m²").Replace("m3", "m³").Replace("m2", "m²").Replace("M3", "m³").Replace("M2", "m²").Replace("米", "m").Replace("吨", "t"); int i = 0; while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++; double f = i > 0 && Csv.Num(s.Substring(0, i), out double v) && v > 0 ? v : 1; string u = s.Substring(i).Trim(); return (f, u switch { "m³" or "m²" or "m" or "t" or "kg" => u, "个" or "套" or "台" or "樘" or "根" or "件" or "组" or "只" or "块" => "个", _ => "" });
    }
    /// <summary>取费（工料单价法）：管理费、利润按人工加机械，规费按人工，税金按税前合计。</summary>
    public static List<(string Name, double V)> Fees(double lab, double mat, double mac, double manage, double profit, double gui, double measure, double tax)
    { double dir = lab + mat + mac, ms = dir * measure / 100, mg = (lab + mac) * manage / 100, pf = (lab + mac) * profit / 100, g = lab * gui / 100, pre = dir + ms + mg + pf + g, t = pre * tax / 100; return new List<(string, double)> { ("人工费", lab), ("材料费", mat), ("机械费", mac), ("措施费", ms), ("管理费", mg), ("利润", pf), ("规费", g), ("税金", t), ("工程造价", pre + t) }; }
}
