using System.Text.RegularExpressions;
using KaifaTools.Kit;

namespace KaifaTools.BoqCode;

/// <summary>一条清单规则。空条件表示不限；关键字可以写几个，用 | 隔开，有一个对得上就行。</summary>
internal sealed class Item { public string Code = "", Name = "", Unit = "", Cat = "", Type = "", Mat = "", Level = ""; public double Factor = 1; public int Row; }

internal static class BoqMath
{
    public static readonly string[] Head = { "编码", "名称", "单位", "类别", "类型包含", "材质包含", "楼层包含", "系数" };
    /// <summary>表头按名字认列，顺序随意；编码必填。</summary>
    public static List<Item> Parse(List<string[]> t)
    {
        int h = t.FindIndex(r => r.Any(x => x.Trim() is "编码" or "清单编码" or "项目编码")); if (h < 0) throw new KitException("找不到「编码」这一列。第一行要有表头：" + string.Join("、", Head)); int C(params string[] n) => Array.FindIndex(t[h], x => n.Contains(x.Trim())); int code = C("编码", "清单编码", "项目编码"), name = C("名称", "项目名称", "清单名称"), unit = C("单位", "计量单位"), cat = C("类别", "Revit类别"), type = C("类型包含", "类型"), mat = C("材质包含", "材质"), lv = C("楼层包含", "楼层"), f = C("系数"); var r = new List<Item>();
        for (int i = h + 1; i < t.Count; i++) { string G(int c) => c >= 0 && c < t[i].Length ? t[i][c].Trim() : ""; if (G(code) == "") continue; double k = 1; if (G(f) != "" && !Csv.Num(G(f), out k)) throw new KitException($"第 {i + 1} 行的系数看不懂：{G(f)}"); r.Add(new Item { Code = G(code), Name = G(name), Unit = Norm(G(unit)), Cat = G(cat), Type = G(type), Mat = G(mat), Level = G(lv), Factor = k, Row = i + 1 }); if (Kind(r[r.Count - 1].Unit) < 0) throw new KitException($"第 {i + 1} 行的单位「{G(unit)}」不认识。能用：m3、m2、m、个（樘、套、根、块、台、处）、kg、t"); } return r.Count > 0 ? r : throw new KitException("清单表里没有内容。");
    }
    public static string Norm(string u) => Regex.Replace(u.Trim().ToLowerInvariant().Replace("³", "3").Replace("²", "2"), @"\s", "") switch { "立方米" or "m^3" => "m3", "平方米" or "m^2" => "m2", "米" => "m", "吨" => "t", "千克" or "公斤" => "kg", var x => x };
    /// <summary>0 体积 1 面积 2 长度 3 个数 4 重量 kg 5 重量 t，-1 不认识。</summary>
    public static int Kind(string u) => u switch { "m3" => 0, "m2" => 1, "m" => 2, "个" or "樘" or "套" or "根" or "块" or "台" or "处" or "只" or "组" or "座" or "扇" or "件" or "" => 3, "kg" => 4, "t" => 5, _ => -1 };
    private static bool Hit(string cond, string v) => cond == "" || cond.Split('|').Any(k => k.Trim() != "" && v.IndexOf(k.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
    /// <summary>从上往下第一条四个条件都对得上的。</summary>
    public static Item? Find(IEnumerable<Item> items, string cat, string type, string mat, string level) => items.FirstOrDefault(i => (i.Cat == "" || i.Cat.Split('|').Any(k => k.Trim() == cat)) && Hit(i.Type, type) && Hit(i.Mat, mat) && Hit(i.Level, level));
}
