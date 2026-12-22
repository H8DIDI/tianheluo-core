using System.Text.RegularExpressions;
using KaifaTools.Kit;

namespace KaifaTools.Cable3d;

internal sealed class Cable { public string Name = ""; public double Od; }

internal static class CableMath
{
    /// <summary>每行「名称, 外径 mm, 根数」。</summary>
    public static List<Cable> Parse(IEnumerable<string> lines)
    {
        var r = new List<Cable>(); foreach (var l in lines) { var p = Regex.Split(l, @"\s*[,，\t]\s*"); if (p.Length < 2 || !Csv.Num(p[1], out double od) || od <= 0) throw new KitException($"看不懂这行：{l}\n写法：名称, 外径, 根数"); int n = 1; if (p.Length > 2 && (!int.TryParse(p[2], out n) || n < 1)) throw new KitException($"根数不对：{l}"); for (int i = 0; i < n; i++) r.Add(new Cable { Name = p[0], Od = od }); if (r.Count > 300) throw new KitException("一次最多 300 根。"); } return r;
    }
    /// <summary>
    /// 在净宽 w、净高 h 的桥架里从左往右、一层层码放，返回每根中心（相对桥架底面中点，向右、向上）。gap 是电缆间净距。放不下的返回 null。
    /// </summary>
    public static List<P2?> Lay(IList<Cable> cs, double w, double h, double gap)
    {
        var res = new P2?[cs.Count]; double x = -w / 2, y = 0, row = 0; foreach (int i in Enumerable.Range(0, cs.Count).OrderByDescending(i => cs[i].Od).ToList()) { double d = cs[i].Od; if (x + d > w / 2 + 1e-6) { x = -w / 2; y += row; row = 0; } if (d > w || y + d > h + 1e-6) continue; res[i] = new P2(x + d / 2, y + d / 2); x += d + gap; row = Math.Max(row, d); } return res.ToList();
    }
    public static double Fill(IEnumerable<Cable> cs, double w, double h) => cs.Sum(c => Math.PI * c.Od * c.Od / 4) / (w * h);
}
