// 天河落 · 图框批量打印：水印和签名图片放在哪里。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Frames
{
    /// <summary>一张图片：放在图签里「设计」「校对」这几个字的右边；Label 空着就放在图框右下角。长度都是纸面毫米。</summary>
    public class StampItem { public string Label = "", File = ""; public double W = 18, Dx = 2, Dy; }

    public class StampSet
    {
        public string Water = ""; public List<StampItem> Items = new List<StampItem>(); public bool On;
        public bool Any => On && (Water.Length > 0 || Items.Count > 0);

        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public string Save() => string.Join("\n", new[] { (On ? "1" : "0") + "|" + Water.Replace("|", " ").Replace("\n", " ") }.Concat(Items.Select(i => string.Join("|", i.Label.Replace("|", ""), i.File, i.W.ToString(IC), i.Dx.ToString(IC), i.Dy.ToString(IC)))));
        public static StampSet Load(string s)
        {
            var r = new StampSet(); var l = (s ?? "").Split('\n'); var h = l[0].Split('|'); if (h.Length < 2) return r; r.On = h[0] == "1"; r.Water = h[1];
            foreach (var x in l.Skip(1)) { var p = x.Split('|'); if (p.Length == 5 && double.TryParse(p[2], NumberStyles.Float, IC, out var w) && double.TryParse(p[3], NumberStyles.Float, IC, out var dx) && double.TryParse(p[4], NumberStyles.Float, IC, out var dy)) r.Items.Add(new StampItem { Label = p[0], File = p[1], W = w, Dx = dx, Dy = dy }); }
            return r;
        }
    }

    /// <summary>放好的图片：左边 X、竖向中间 Y、宽 W，图形单位。Bottom：Y 是底边。</summary>
    public class Placed { public StampItem Item; public double X, Y, W; public bool Bottom; }

    public static class StampRules
    {
        static string Key(string s) => Regex.Replace(s ?? "", @"[\s　:：]", "").ToUpperInvariant();
        // 图签常写成「设计 DESIGNED」
        static bool Same(string s, string label) => s == label || s.StartsWith(label, StringComparison.Ordinal) && Regex.IsMatch(s.Substring(label.Length), @"^[A-Z./()（）]+$");
        /// <summary>1 毫米纸面等于几个图形单位；不认识的图幅按长边 420 估。</summary>
        public static double Unit(Frame f) => f.Scale > 0 ? f.Scale : Math.Max(f.W, f.H) / 420;

        /// <summary>texts：这个图框所在空间的文字。找不到那几个字的写进 miss。</summary>
        public static List<Placed> Place(Frame f, IEnumerable<FrameText> texts, IEnumerable<StampItem> items, List<string> miss)
        {
            var u = Unit(f); var res = new List<Placed>(); var inside = texts.Where(t => t.Space == f.Space && t.Cx > f.X0 && t.Cx < f.X1 && t.Cy > f.Y0 && t.Cy < f.Y1).ToList();
            foreach (var i in items)
            {
                if (Key(i.Label).Length == 0) { res.Add(new Placed { Item = i, W = i.W * u, X = f.X1 - (i.Dx + i.W) * u, Y = f.Y0 + i.Dy * u, Bottom = true }); continue; }
                // 图签一般在右下；说明里也可能出现同样的字，取离右下角最近的
                var t = inside.Where(x => Same(Key(x.S), Key(i.Label))).OrderBy(x => (f.X1 - x.Cx) * (f.X1 - x.Cx) + (x.Cy - f.Y0) * (x.Cy - f.Y0)).FirstOrDefault();
                if (t == null) { if (!miss.Contains(i.Label)) miss.Add(i.Label); continue; }
                res.Add(new Placed { Item = i, W = i.W * u, X = t.X1 + i.Dx * u, Y = t.Cy + i.Dy * u });
            }
            return res;
        }

        /// <summary>水印：中心、字高、角度。沿对角线写，占对角线六成。</summary>
        public static (double x, double y, double h, double rot) Water(Frame f, string s)
        {
            double d = Math.Sqrt(f.W * f.W + f.H * f.H), w = Math.Max(1, s.Sum(c => c > 255 ? 1.0 : 0.65)); return ((f.X0 + f.X1) / 2, (f.Y0 + f.Y1) / 2, Math.Min(d * 0.6 / w, Math.Min(f.W, f.H) * 0.2), Math.Atan2(f.H, f.W));
        }
    }
}
