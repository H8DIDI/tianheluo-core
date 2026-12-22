// 天河落 · 编号与坐标（point-mark）的纯计算部分：不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Points
{
    public class Pt { public double X, Y; public object Ref; public Pt() { } public Pt(double x, double y, object r = null) { X = x; Y = y; Ref = r; } }

    public class NumberOptions
    {
        public string Prefix = "W", Suffix = ""; public int Start = 1, Step = 1, Digits = 1;
        public string At(int i) => Prefix + (Start + i * Step).ToString(CultureInfo.InvariantCulture).PadLeft(Math.Max(1, Digits), '0') + Suffix;
    }

    /// <summary>图上坐标和标注坐标的换算：标注值 = 图上值 × Factor + 偏移，Survey 时 X 取图上的 Y（朝北）。</summary>
    public class CoordOptions
    {
        public bool Survey; public double Factor = 1, OffX, OffY; public int Decimals = 3; public string LabelX = "X=", LabelY = "Y=";
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public void ToLabel(double x, double y, out double lx, out double ly)
        {
            double a = x * Factor, b = y * Factor;
            lx = (Survey ? b : a) + OffX; ly = (Survey ? a : b) + OffY;
        }
        public void ToDrawing(double lx, double ly, out double x, out double y)
        {
            double a = (lx - OffX) / Factor, b = (ly - OffY) / Factor;
            x = Survey ? b : a; y = Survey ? a : b;
        }
        public string F(double v) { var s = v.ToString("F" + Decimals, IC); return Regex.IsMatch(s, @"^-0(\.0*)?$") ? s.Substring(1) : s; }
        public string[] Lines(double x, double y) { ToLabel(x, y, out var a, out var b); return new[] { LabelX + F(a), LabelY + F(b) }; }
    }

    public class ImportRow
    {
        public int Line; public string No = ""; public double X, Y; public double? Z; public string Error = "";
        public List<KeyValuePair<string, string>> Extra = new List<KeyValuePair<string, string>>();
        public bool Ok => Error.Length == 0;
    }

    public class ImportMap { public int HeadRow = -1, No = -1, X = -1, Y = -1, Z = -1; public List<int> Extra = new List<int>(); }

    public static class PointRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static readonly string[] Orders = { "从左到右，再从上到下", "从上到下，再从左到右", "沿一条线路", "选择的先后" };

        // ---------------------------------------------------------------- 排序
        /// <summary>同一行（列）的判定距离：最近邻间距中位数的一半。</summary>
        public static double AutoTol(IList<Pt> ps)
        {
            if (ps.Count < 2) return 1;
            var step = Math.Max(1, ps.Count / 300);
            var d = new List<double>();
            for (int i = 0; i < ps.Count; i += step)
            {
                var m = double.MaxValue;
                for (int j = 0; j < ps.Count; j++) if (j != i) { double dx = ps[i].X - ps[j].X, dy = ps[i].Y - ps[j].Y, q = dx * dx + dy * dy; if (q > 0 && q < m) m = q; }
                if (m < double.MaxValue) d.Add(Math.Sqrt(m));
            }
            if (d.Count == 0) return 1;
            d.Sort();
            return d[d.Count / 2] / 2;
        }

        public static List<Pt> Sort(IList<Pt> ps, string order, Func<Pt, double> along = null)
        {
            if (order == Orders[2] && along != null) return ps.Select(p => (p, k: along(p))).OrderBy(x => x.k).Select(x => x.p).ToList();
            if (order != Orders[0] && order != Orders[1]) return ps.ToList();
            bool rows = order == Orders[0]; var tol = AutoTol(ps);
            var res = new List<Pt>(); var line = new List<Pt>(); double last = 0;
            void Flush() { res.AddRange(rows ? line.OrderBy(p => p.X) : line.OrderByDescending(p => p.Y)); line.Clear(); }
            foreach (var p in rows ? ps.OrderByDescending(p => p.Y) : ps.OrderBy(p => p.X))
            {
                var v = rows ? p.Y : p.X;
                if (line.Count > 0 && Math.Abs(v - last) > tol) Flush();
                line.Add(p); last = v;
            }
            Flush();
            return res;
        }

        // ---------------------------------------------------------------- 导点
        static string N(string s) => Regex.Replace(Regex.Replace((s ?? "").ToUpperInvariant(), @"[(（\[].*?[)）\]]", ""), @"[\s_\-:：/]", "");
        static readonly string[] HNo = { "井号", "井编号", "点号", "桩号编号", "桩号", "编号", "点名", "孔号", "名称", "NO", "NAME", "ID", "POINT", "PT" };
        static readonly string[][] HXY = { new[] { "图上X", "图上Y" }, new[] { "坐标X", "坐标Y" }, new[] { "X坐标", "Y坐标" }, new[] { "X", "Y" }, new[] { "EASTING", "NORTHING" }, new[] { "E", "N" }, new[] { "东坐标", "北坐标" }, new[] { "东", "北" }, new[] { "A", "B" } };
        static readonly string[] HZ = { "高程", "地面标高", "标高", "Z", "Z坐标", "ELEVATION", "ELEV", "H" };
        static readonly string[] HSkip = { "序号", "位置来源", "编号图层", "备注" };

        /// <summary>按表头认列。没有表头的（第一行就是数）按「点号 X Y [Z]」或「X Y [Z]」。</summary>
        public static ImportMap Guess(XSheet s)
        {
            var m = new ImportMap();
            for (int r = 0; r < Math.Min(s.Rows, 15); r++)
            {
                var h = Enumerable.Range(0, s.Cols).Select(c => N(s[r, c])).ToList();
                foreach (var p in HXY)
                {
                    int a = h.IndexOf(p[0]), b = h.IndexOf(p[1]);
                    if (a < 0 || b < 0) continue;
                    m.HeadRow = r; m.X = a; m.Y = b;
                    foreach (var n in HNo) { m.No = h.IndexOf(n); if (m.No >= 0) break; }
                    foreach (var z in HZ) { m.Z = h.IndexOf(z); if (m.Z >= 0) break; }
                    for (int c = 0; c < h.Count; c++)
                        if (c != m.No && c != a && c != b && h[c].Length > 0 && !HSkip.Contains(h[c]) && !HXY.Any(q => q.Contains(h[c])) && !h[c].StartsWith("附近文字")) m.Extra.Add(c);
                    return m;
                }
            }
            for (int r = 0; r < Math.Min(s.Rows, 5); r++)
            {
                var num = Enumerable.Range(0, s.Cols).Select(c => Num(s, r, c, out _)).ToList();
                m.HeadRow = r - 1;
                if (num.Count >= 3 && num[1] && num[2]) { m.No = 0; m.X = 1; m.Y = 2; m.Z = num.Count > 3 && num[3] ? 3 : -1; return m; }
                if (num.Count >= 2 && num[0] && num[1]) { m.X = 0; m.Y = 1; return m; }
            }
            m.HeadRow = -1;
            return m;
        }

        static bool Num(XSheet s, int r, int c, out double v)
        {
            v = 0;
            var x = c < 0 ? null : s.At(r, c);
            if (x == null) return false;
            if (x.Num.HasValue) { v = x.Num.Value; return true; }      // 用原值，不用显示时四舍五入过的
            return double.TryParse(x.Text.Replace(",", "").Trim(), NumberStyles.Float, IC, out v);
        }

        public static List<ImportRow> Rows(XSheet s, ImportMap m)
        {
            var res = new List<ImportRow>(); var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (m.X < 0 || m.Y < 0) return res;
            for (int r = m.HeadRow + 1; r < s.Rows; r++)
            {
                string no = m.No >= 0 ? s[r, m.No].Trim() : "", sx = s[r, m.X].Trim(), sy = s[r, m.Y].Trim();
                if (no.Length + sx.Length + sy.Length == 0) continue;
                var w = new ImportRow { Line = r + 1, No = no };
                if (!Num(s, r, m.X, out w.X) || !Num(s, r, m.Y, out w.Y)) w.Error = sx.Length == 0 || sy.Length == 0 ? "缺坐标" : "坐标不是数字";
                else if (no.Length > 0 && seen.TryGetValue(no, out var first)) w.Error = $"和第 {first} 行点号重复";
                if (no.Length > 0 && w.Ok) seen[no] = r + 1;
                if (Num(s, r, m.Z, out var z)) w.Z = z;
                foreach (var c in m.Extra) { var v = s[r, c].Trim(); if (v.Length > 0) w.Extra.Add(new KeyValuePair<string, string>(m.HeadRow >= 0 ? s[m.HeadRow, c].Trim() : "列" + (c + 1), v)); }
                res.Add(w);
            }
            return res;
        }

        /// <summary>像国家坐标系的测量坐标：X 是 6~7 位的北坐标、比 Y 大得多，图上要把 X 当成竖向。</summary>
        public static bool LooksSurvey(List<ImportRow> rows, string headX)
        {
            if (N(headX).StartsWith("图上") || N(headX).StartsWith("E") || N(headX).StartsWith("东")) return false;
            var ok = rows.Where(r => r.Ok).ToList();
            if (ok.Count == 0) return false;
            double x = ok.Select(r => r.X).OrderBy(v => v).ElementAt(ok.Count / 2), y = ok.Select(r => r.Y).OrderBy(v => v).ElementAt(ok.Count / 2);
            return x > 1.8e6 && x < 6e6 && (y > 1e5 && y < 1e6 || y > 1.3e7 && y < 4.6e7);
        }

        // ---------------------------------------------------------------- 桩号
        /// <summary>1234.5 米 → K1+234.500；整米不写小数。</summary>
        public static string Station(double m, string prefix = "K", int decimals = 3)
        {
            var s = m < 0 ? "-" : ""; m = Math.Round(Math.Abs(m), decimals);
            var km = Math.Floor(m / 1000 + 1e-12); var rest = m - km * 1000;
            var t = Math.Abs(rest - Math.Round(rest)) < 1e-9 ? Math.Round(rest).ToString("000", IC) : rest.ToString("000." + new string('0', decimals), IC);
            return s + prefix + km.ToString("0", IC) + "+" + t;
        }

        public static bool ParseStation(string s, out double m)
        {
            m = 0;
            var x = Regex.Match((s ?? "").Trim(), @"^(-)?[A-Za-z]*\s*(\d+)\s*\+\s*(\d+(?:\.\d+)?)$");
            if (x.Success) { m = double.Parse(x.Groups[2].Value, IC) * 1000 + double.Parse(x.Groups[3].Value, IC); if (x.Groups[1].Success) m = -m; return true; }
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, IC, out m);
        }

        /// <summary>要标的位置（沿线距离，图形单位）：起点、每个整桩号、可选的转折点、终点。unit = 1 米等于多少图形单位。</summary>
        public static List<double> Stations(double length, double start, double interval, double unit, IEnumerable<double> vertices)
        {
            var res = new List<double> { 0 };
            if (interval > 0 && unit > 0)
            {
                // 起点桩号不是整数时，从下一个整桩号开始
                var k = Math.Ceiling(start / interval - 1e-9);
                for (int i = 0; i < 20000; i++, k++)
                {
                    var d = (k * interval - start) * unit;
                    if (d >= length - 1e-9) break;
                    if (d > 1e-9) res.Add(d);
                }
            }
            if (vertices != null) res.AddRange(vertices.Where(v => v > 0 && v < length));
            res.Add(length);
            res.Sort();
            var tol = Math.Max(length * 1e-7, 1e-9); var u = new List<double>();
            foreach (var d in res) if (u.Count == 0 || d - u[u.Count - 1] > tol) u.Add(d);
            return u;
        }

        /// <summary>粗估一段文字的宽度（字高的倍数）。</summary>
        public static double WidthOf(string s) => s.Sum(c => c > 255 ? 1.05 : 0.75);
    }
}
