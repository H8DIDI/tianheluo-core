// 天河落 · 管道纵断面：读表、核对、排版。只按给的标高画，不算水力。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.LongSec
{
    /// <summary>一口井（或一个变坡点）。单位米，管径毫米。Dia、Slope 是到下一口井这段管的。</summary>
    public class Node { public string Name = "", DiaText = "", Note = ""; public double Sta, Ground, In, Out, Dia; public double? Slope; public int Row; }
    public class Crossing { public double Sta, Z, Dia; public string Name = ""; }

    public class ProfData
    {
        public List<Node> Nodes = new List<Node>(); public List<Crossing> Cross = new List<Crossing>(); public List<string> Errors = new List<string>(), Notes = new List<string>();
        public bool Ok => Errors.Count == 0 && Nodes.Count > 1;
    }

    public class ProfOptions
    {
        public double H = 500, V = 100, Unit = 1, Text = 3, MaxLen = 0; public string Title = ""; public bool Cover = true, MmCoord;
    }

    /// <summary>画图用的基本图形。坐标是图纸毫米，最后统一放大。</summary>
    public class Prim { public string Layer; public List<double> Pts; public bool Closed; public string Text; public double H, Rot; public int Align; /* 0 左 1 中 2 右；竖向都居中 */ }

    public static class ProfRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public const string LGround = "THL-纵断-地面线", LPipe = "THL-纵断-管线", LWell = "THL-纵断-井", LTable = "THL-纵断-表格", LText = "THL-纵断-文字", LCross = "THL-纵断-交叉管";

        // ---------------------------------------------------------------- 读表
        static readonly (string key, string rx)[] Cols =
        {
            ("sta", @"桩号|里程"), ("dist", @"间距|管长|段长|^距离|井距|长度"), ("ground", @"地面|路面|井盖|井面"), ("in", @"(进水?|上游来|来水).*(管|底|标高)|进管"), ("out", @"(出水?|去水).*(管|底|标高)|出管"),
            ("inv", @"管(内)?底|沟底|流水面|管底标高"), ("well", @"井底"), ("dia", @"管径|直径|^D[NEe]?$|规格"), ("slope", @"坡度|坡降|^i$"), ("x", @"^坐标\s*X|^X"), ("y", @"^坐标\s*Y|^Y"), ("gx", @"图上\s*X"), ("gy", @"图上\s*Y"), ("name", @"井号|编号|点号|节点|名称"), ("note", @"备注|说明"),
        };

        static double? Num(string s)
        {
            s = (s ?? "").Trim().Replace("，", ",").Replace(",", ""); if (s.Length == 0) return null;
            return double.TryParse(s, NumberStyles.Float, IC, out var v) ? v : Regex.Match(s, @"^[^\d\-+]{0,4}([-+]?\d+(?:\.\d+)?)\s*(?:m|M|米)?$") is var m && m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, IC, out v) ? v : (double?)null;
        }

        /// <summary>桩号：K0+123.4、0+123.4、123.4 都认。</summary>
        public static double? Station(string s) { var m = Regex.Match((s ?? "").Trim(), @"^[A-Za-z]{0,4}(\d+)\s*\+\s*(\d+(?:\.\d+)?)$"); return m.Success ? double.Parse(m.Groups[1].Value, IC) * 1000 + double.Parse(m.Groups[2].Value, IC) : Num(s); }
        public static string StaText(double s) { s = Math.Round(s, 2); var k = Math.Floor(s / 1000 + 1e-9); return $"{k:0}+{(s - k * 1000).ToString("000.00", IC)}"; }

        /// <summary>坡度：0.003、3‰、0.3%、i=0.003 都认。</summary>
        public static double? SlopeOf(string s) { var m = Regex.Match((s ?? "").Trim(), @"^(?:i\s*=\s*)?([-+]?\d+(?:\.\d+)?)\s*([‰%％]?)$", RegexOptions.IgnoreCase); if (!m.Success) return null; var v = double.Parse(m.Groups[1].Value, IC); return m.Groups[2].Value == "‰" ? v / 1000 : m.Groups[2].Value.Length > 0 ? v / 100 : v; }

        /// <summary>管径：DN300、d300、300、De315 取数；800×600 取高 600。</summary>
        public static double DiaOf(string s) { var m = Regex.Match(s ?? "", @"(\d+(?:\.\d+)?)\s*[×xX*]\s*(\d+(?:\.\d+)?)"); if (m.Success) return double.Parse(m.Groups[2].Value, IC); m = Regex.Match(s ?? "", @"\d+(?:\.\d+)?"); return m.Success ? double.Parse(m.Value, IC) : 0; }

        public static ProfData Parse(IList<string[]> rows, IList<string[]> cross, ProfOptions o)
        {
            var d = new ProfData(); int hr = -1; Dictionary<string, int> c = null;
            for (int r = 0; r < Math.Min(rows.Count, 10); r++) { var m = Map(rows[r]); if (m.ContainsKey("ground") && (c == null || m.Count > c.Count)) { c = m; hr = r; } }
            if (c == null) { d.Errors.Add("没找到表头。表头里至少要有「地面标高」和「管底标高」，还要有「桩号」「间距」或坐标。可以先存一份模板照着填。"); return d; }
            bool H(string k) => c.ContainsKey(k); var inv = H("inv") || H("in") || H("out"); if (!inv && !H("well")) d.Errors.Add("没找到「管底标高」这一列。"); var xy = H("x") && H("y") ? ("x", "y") : H("gx") && H("gy") ? ("gx", "gy") : ("", "");
            if (!H("sta") && !H("dist") && xy.Item1.Length == 0) d.Errors.Add("没找到「桩号」「间距」或坐标，不知道两口井隔多远。"); if (d.Errors.Count > 0) return d;
            if (!inv) d.Notes.Add("没有「管底标高」，用「井底标高」代替。井底有沉泥槽时会偏低，请核对。");
            double sta = 0, px = 0, py = 0, lastDist = 0; var useSta = H("sta"); var useDist = !useSta && H("dist");
            for (int r = hr + 1; r < rows.Count; r++)
            {
                string G(string k) => c.TryGetValue(k, out var i) && i < rows[r].Length ? (rows[r][i] ?? "").Trim() : ""; if (rows[r].All(string.IsNullOrWhiteSpace)) continue; if (G("name").StartsWith("合计", StringComparison.Ordinal)) continue;
                var n = new Node { Row = r + 1, Name = G("name"), DiaText = G("dia"), Note = G("note") }; void Bad(string s) => d.Errors.Add($"第 {n.Row} 行{(n.Name.Length > 0 ? "（" + n.Name + "）" : "")}：{s}");
                var g = Num(G("ground")); if (g == null) { Bad($"地面标高{(G("ground").Length == 0 ? "是空的" : "「" + G("ground") + "」不是数")}。"); continue; } n.Ground = g.Value;
                double? a = Num(G("in")), b = Num(G("out")), e = Num(G("inv")) ?? (inv ? null : Num(G("well"))); var i0 = a ?? e ?? b; var o0 = b ?? e ?? a; if (i0 == null) { Bad("管底标高是空的或不是数。"); continue; } n.In = i0.Value; n.Out = o0.Value;
                if (useSta) { var s = Station(G("sta")); if (s == null) { Bad($"桩号「{G("sta")}」看不懂。"); continue; } sta = s.Value; }
                else if (useDist) { if (d.Nodes.Count > 0) sta += lastDist; lastDist = Num(G("dist")) ?? -1; }
                else { var x = Num(G(xy.Item1)); var y = Num(G(xy.Item2)); if (x == null || y == null) { Bad("坐标是空的或不是数。"); continue; } if (d.Nodes.Count > 0) sta += Math.Sqrt((x.Value - px) * (x.Value - px) + (y.Value - py) * (y.Value - py)) / (o.MmCoord ? 1000 : 1); px = x.Value; py = y.Value; }
                n.Sta = sta; n.Dia = DiaOf(n.DiaText); if (G("slope").Length > 0) { n.Slope = SlopeOf(G("slope")); if (n.Slope == null) d.Notes.Add($"第 {n.Row} 行坡度「{G("slope")}」看不懂，按标高算出来的写。"); }
                if (useDist && d.Nodes.Count > 0 && Bads(d, sta)) Bad("上一行的间距是空的或不是正数。"); d.Nodes.Add(n);
            }
            if (d.Nodes.Count < 2 && d.Errors.Count == 0) d.Errors.Add("至少要有两口井。");
            if (xy.Item1.Length > 0 && !useSta && !useDist) d.Notes.Add("距离是按坐标算的，表里的先后顺序就是管线走向，请核对。" + (xy.Item1 == "gx" ? "用的是图上坐标，单位按" + (o.MmCoord ? "毫米。" : "米。") : ""));
            Fill(d); if (d.Errors.Count == 0) Verify(d);
            if (cross != null && cross.Count > 1) Crosses(d, cross);
            return d;
        }

        static bool Bads(ProfData d, double sta) => sta <= d.Nodes[d.Nodes.Count - 1].Sta;

        static Dictionary<string, int> Map(string[] row)
        {
            var m = new Dictionary<string, int>(); for (int i = 0; i < row.Length; i++) { var t = Regex.Replace(row[i] ?? "", @"[\s]|[（(].*?[)）]", ""); if (t.Length == 0 || t.Length > 14) continue; foreach (var (k, rx) in Cols) if (Regex.IsMatch(t, rx, RegexOptions.IgnoreCase)) { if (!m.ContainsKey(k)) m[k] = i; break; } }
            return m;
        }

        // 管径空着的跟上一段一样
        static void Fill(ProfData d) { for (int i = 1; i < d.Nodes.Count - 1; i++) if (d.Nodes[i].DiaText.Length == 0) { d.Nodes[i].DiaText = d.Nodes[i - 1].DiaText; d.Nodes[i].Dia = d.Nodes[i - 1].Dia; } }

        static void Verify(ProfData d)
        {
            for (int i = 0; i < d.Nodes.Count; i++)
            {
                var n = d.Nodes[i]; string W(Node x) => x.Name.Length > 0 ? x.Name : "第 " + x.Row + " 行"; if (n.Ground - Math.Min(n.In, n.Out) < n.Dia / 1000) d.Notes.Add($"{W(n)}：管顶高出地面，请核对标高。"); if (n.Ground - Math.Min(n.In, n.Out) > 20) d.Notes.Add($"{W(n)}：埋深超过 20 米，请核对标高。");
                if (n.In < n.Out - 0.0005) d.Notes.Add($"{W(n)}：出水管底比进水管底高 {(n.Out - n.In).ToString("0.000", IC)} 米。"); if (i == d.Nodes.Count - 1) break; var q = d.Nodes[i + 1];
                if (q.Sta <= n.Sta) { d.Errors.Add($"{W(q)}：桩号没有比上一口井大。"); continue; } var s = (n.Out - q.In) / (q.Sta - n.Sta);
                if (n.Slope != null && Math.Abs(Math.Abs(n.Slope.Value) - Math.Abs(s)) * (q.Sta - n.Sta) > 0.02) d.Notes.Add($"{W(n)} 到 {W(q)}：表里坡度 {SlopeText(Math.Abs(n.Slope.Value))}，按标高算是 {SlopeText(Math.Abs(s))}，对不上。图上写表里的。");
                if (s < -1e-6 && d.Nodes[0].Out > d.Nodes[d.Nodes.Count - 1].In) d.Notes.Add($"{W(n)} 到 {W(q)}：是倒坡。");
            }
        }

        static void Crosses(ProfData d, IList<string[]> rows)
        {
            var h = rows[0].Select(x => (x ?? "").Trim()).ToList(); int F(string rx) => h.FindIndex(x => Regex.IsMatch(x, rx)); int a = F("桩号|里程"), b = F("标高|高程"), c = F("管径|直径|规格"), n = F("名称|管线|类别"); if (a < 0 || b < 0) { d.Notes.Add("「交叉管线」表里要有「桩号」和「标高」两列，没画交叉管。"); return; }
            for (int r = 1; r < rows.Count; r++) { string G(int i) => i >= 0 && i < rows[r].Length ? (rows[r][i] ?? "").Trim() : ""; if (rows[r].All(string.IsNullOrWhiteSpace)) continue; var s = Station(G(a)); var z = Num(G(b)); if (s == null || z == null) { d.Notes.Add($"「交叉管线」第 {r + 1} 行的桩号或标高看不懂，没画。"); continue; } if (d.Nodes.Count > 1 && (s < d.Nodes[0].Sta || s > d.Nodes[d.Nodes.Count - 1].Sta)) { d.Notes.Add($"「交叉管线」第 {r + 1} 行不在这段桩号里，没画。"); continue; } d.Cross.Add(new Crossing { Sta = s.Value, Z = z.Value, Dia = DiaOf(G(c)), Name = (G(n) + " " + G(c)).Trim() }); }
        }

        public static string SlopeText(double s) => "i=" + s.ToString("0.####", IC);
        static string Z(double v) => v.ToString("0.000", IC);

        // ---------------------------------------------------------------- 排版
        /// <summary>单行文字大概多宽。</summary>
        public static double Width(string s, double h) => s.Sum(ch => ch > 255 ? 1.0 : 0.62) * h;

        /// <summary>一排竖着写的字，挨太近的往两边让，尽量少动。</summary>
        public static double[] Spread(IList<double> x, double gap)
        {
            var g = new List<(double sum, int n)>();      // 每组：各字「想待的位置减去组内偏移」之和、个数
            foreach (var v in x) { g.Add((v, 1)); while (g.Count > 1) { var b = g[g.Count - 1]; var a = g[g.Count - 2]; double sa = a.sum / a.n, sb = b.sum / b.n; if (sa + a.n * gap <= sb + 1e-9) break; g.RemoveRange(g.Count - 2, 2); g.Add((a.sum + b.sum - b.n * a.n * gap, a.n + b.n)); } }
            var r = new List<double>(); foreach (var (sum, n) in g) for (int i = 0; i < n; i++) r.Add(sum / n + i * gap); return r.ToArray();
        }

        /// <summary>太长时分成几段往下排，断在井上，断开的井两边各画一次。</summary>
        public static List<(int a, int b)> Parts(IList<Node> n, double h, double maxLen)
        {
            var r = new List<(int, int)>(); int a = 0; for (int i = 1; i < n.Count; i++) if (maxLen > 0 && (n[i].Sta - n[a].Sta) * 1000 / h > maxLen && i - 1 > a) { r.Add((a, i - 1)); a = i - 1; }
            r.Add((a, n.Count - 1)); return r;
        }

        public static List<Prim> Layout(ProfData d, ProfOptions o)
        {
            var all = new List<Prim>(); double top = 0; var parts = Parts(d.Nodes, o.H, o.MaxLen); int k = 0;
            if (o.Title.Length > 0) { all.Add(new Prim { Layer = LText, Text = o.Title, H = o.Text * 1.6, Align = 1, Pts = new List<double> { Math.Min(parts.Max(p => (d.Nodes[p.b].Sta - d.Nodes[p.a].Sta) * 1000 / o.H), 1e9) / 2, 0 } }); all.Add(new Prim { Layer = LText, Text = $"横向 1:{o.H:0.##}　竖向 1:{o.V:0.##}", H = o.Text, Align = 1, Pts = new List<double> { all[0].Pts[0], -o.Text * 2.6 } }); top = -o.Text * 5; }
            foreach (var (a, b) in parts) { var p = One(d, a, b, o, ++k, parts.Count); double hi = p.Max(x => Hi(x)), lo = p.Min(x => Lo(x)); foreach (var x in p) { for (int i = 1; i < x.Pts.Count; i += 2) x.Pts[i] += top - hi; all.Add(x); } top += lo - hi - 20; }
            return all;
        }
        static double Hi(Prim p) => p.Text == null ? Ys(p).Max() : p.Pts[1] + (p.Rot > 0 ? Width(p.Text, p.H) / 2 : p.H); static double Lo(Prim p) => p.Text == null ? Ys(p).Min() : p.Pts[1] - (p.Rot > 0 ? Width(p.Text, p.H) / 2 : p.H); static IEnumerable<double> Ys(Prim p) => p.Pts.Where((_, i) => i % 2 == 1);

        static List<Prim> One(ProfData d, int a, int b, ProfOptions o, int part, int parts)
        {
            var r = new List<Prim>(); var n = d.Nodes.Skip(a).Take(b - a + 1).ToList(); double t = o.Text, kx = 1000 / o.H, ky = 1000 / o.V, s0 = n[0].Sta, x1 = (n[n.Count - 1].Sta - s0) * kx;
            void L(string layer, params double[] p) => r.Add(new Prim { Layer = layer, Pts = p.ToList() }); void T(string s, double x, double y, double rot = 0, int al = 1, double h = 0) => r.Add(new Prim { Layer = LText, Text = s, H = h > 0 ? h : t, Rot = rot, Align = al, Pts = new List<double> { x, y } });
            var cr = d.Cross.Where(c => c.Sta >= s0 && c.Sta <= n[n.Count - 1].Sta).ToList(); double zmin = n.Min(q => Math.Min(q.In, q.Out)), zmax = n.Max(q => Math.Max(q.Ground, Math.Max(q.In, q.Out) + q.Dia / 1000)); foreach (var c in cr) { zmin = Math.Min(zmin, c.Z - c.Dia / 2000); zmax = Math.Max(zmax, c.Z + c.Dia / 2000); }
            // 标尺间隔：图上至少隔 8 毫米
            var step = new[] { 0.5, 1, 2, 5, 10, 20, 50 }.First(v => v * ky >= 8 || v == 50); double z0 = Math.Floor((zmin - 0.3) / step) * step, z1 = Math.Ceiling((zmax + 0.2) / step) * step; double X(Node q) => (q.Sta - s0) * kx; double Y(double z) => (z - z0) * ky;
            // 左边标尺，黑白相间
            double rx = -8; for (var z = z0; z < z1 - 1e-9; z += step) { var odd = (int)Math.Round((z - z0) / step) % 2 == 1; r.Add(new Prim { Layer = LTable, Closed = true, Pts = new List<double> { rx, Y(z), rx + 2, Y(z), rx + 2, Y(z + step), rx, Y(z + step) } }); if (odd) L(LTable, rx + 1, Y(z), rx + 1, Y(z + step)); T(z.ToString("0.0", IC), rx - 1, Y(z), 0, 2); }
            T(z1.ToString("0.0", IC), rx - 1, Y(z1), 0, 2);
            // 地面线、井、管
            r.Add(new Prim { Layer = LGround, Pts = n.SelectMany(q => new[] { X(q), Y(q.Ground) }).ToList() }); double w = 1;
            for (int i = 0; i < n.Count; i++)
            {
                var q = n[i]; double x = X(q), lo = Y(Math.Min(q.In, q.Out)); L(LWell, x - w, Y(q.Ground), x - w, lo, x + w, lo, x + w, Y(q.Ground)); L(LTable, x, 0, x, lo); if (i == n.Count - 1) break; var e = n[i + 1]; double xa = x + w, xb = X(e) - w; if (xb <= xa) { xa = x; xb = X(e); } double ya = Y(q.Out), yb = Y(e.In), dh = q.Dia / 1000 * ky; L(LPipe, xa, ya, xb, yb); if (dh > 0.2) L(LPipe, xa, ya + dh, xb, yb + dh);
                var lab = (q.DiaText.Length > 0 && Regex.IsMatch(q.DiaText, @"^\d+(\.\d+)?$") ? "DN" + q.DiaText : q.DiaText); if (lab.Length > 0 && Width(lab, t) < (xb - xa) * 0.95) { var ang = Math.Atan2(yb - ya, xb - xa); T(lab, (xa + xb) / 2 - Math.Sin(ang) * t, (ya + yb) / 2 + dh + Math.Cos(ang) * t, ang); }
            }
            foreach (var c in cr) { double x = (c.Sta - s0) * kx, y = Y(c.Z), hx = Math.Max(0.5, c.Dia / 2000 * kx), hy = Math.Max(0.5, c.Dia / 2000 * ky); r.Add(new Prim { Layer = LCross, Closed = true, Pts = Enumerable.Range(0, 24).SelectMany(i => new[] { x + hx * Math.Cos(i * Math.PI / 12), y + hy * Math.Sin(i * Math.PI / 12) }).ToList() }); T((c.Name + " " + Z(c.Z)).Trim(), x + hx + 1, y, 0, 0, t * 0.8); }
            // 下面的表
            double left = -14 - Width("进管底标高(m)", t) - 6, y0 = 0; double gap = t * 1.35; var sx = Spread(n.Select(X).ToList(), gap); double end = Math.Max(x1, sx[sx.Length - 1]) + t * 1.5; left = Math.Min(left, sx[0] - t * 1.5 - Width("进管底标高(m)", t));
            double tall = Width("0000.000", t) + 5, low = t * 2; L(LTable, left, 0, end, 0);
            void Row(string head, double h, Action<double> body) { T(head, left + 2, y0 - h / 2, 0, 0); body(y0 - h / 2); y0 -= h; L(LTable, left, y0, end, y0); }
            void Up(string head, Func<Node, string> f) { var h = Math.Max(tall, n.Max(q => Width(f(q), t)) + 5); Row(head, h, y => { for (int i = 0; i < n.Count; i++) { T(f(n[i]), sx[i], y, Math.PI / 2); L(LTable, X(n[i]), y + h / 2, X(n[i]), y + h / 2 - 1); if (Math.Abs(sx[i] - X(n[i])) > 0.01) L(LTable, X(n[i]), y + h / 2 - 1, sx[i], y + h / 2 - 1.5); } }); }
            // 每段管的内容：放不下就缩小，还放不下就竖着写，仍放不下就写到结果提示里，不硬挤
            void Seg(string head, Func<Node, Node, string> f)
            {
                var tx = Enumerable.Range(0, n.Count - 1).Select(i => f(n[i], n[i + 1])).ToList(); var up = Enumerable.Range(0, n.Count - 1).Any(i => Width(tx[i], t * 0.7) > (X(n[i + 1]) - X(n[i])) * 0.95); var h = up ? Math.Max(low, tx.Max(s => Width(s, t)) + 2) : low;
                Row(head, h, y => { for (int i = 0; i < tx.Count; i++) { double p = X(n[i]), q = X(n[i + 1]), sp = q - p, wd = Width(tx[i], t); L(LTable, q, y + h / 2, q, y - h / 2); if (i == 0) L(LTable, p, y + h / 2, p, y - h / 2); if (tx[i].Length == 0) continue; if (wd <= sp * 0.95) T(tx[i], (p + q) / 2, y); else if (wd * 0.7 <= sp * 0.95) T(tx[i], (p + q) / 2, y, 0, 1, t * 0.7); else T(tx[i], (p + q) / 2, y, Math.PI / 2, 1, Math.Min(t, Math.Max(0.5, sp * 0.8))); } });
            }
            var io = n.Any(q => Math.Abs(q.In - q.Out) > 0.0005); double top = 0;
            Up("地面标高(m)", q => Z(q.Ground)); if (io) { Up("进管底标高(m)", q => Z(q.In)); Up("出管底标高(m)", q => Z(q.Out)); } else Up("管底标高(m)", q => Z(q.In));
            if (o.Cover) Up("埋深(m)", q => (q.Ground - Math.Min(q.In, q.Out)).ToString("0.00", IC));
            Seg("管径", (p, q) => p.DiaText); Seg("坡度", (p, q) => SlopeText(Math.Abs(p.Slope ?? (p.Out - q.In) / (q.Sta - p.Sta)))); Seg("平面距离(m)", (p, q) => (q.Sta - p.Sta).ToString("0.00", IC));
            Up("桩号", q => StaText(q.Sta)); Up("井号", q => q.Name);
            L(LTable, left, top, left, y0); L(LTable, end, top, end, y0); var hd = Math.Min(-10.5, sx[0] - t); L(LTable, hd, top, hd, y0);
            if (parts > 1) T($"（{part}/{parts}）", (left + end) / 2, Y(z1) + t * 1.5);
            return r;
        }

        public static List<string[]> Template() => new List<string[]>
        {
            new[] { "井号", "桩号", "地面标高", "进管底标高", "出管底标高", "管径", "坡度", "备注" },
            new[] { "W1", "0+000", "12.350", "", "10.200", "DN300", "0.003", "管径和坡度写到下一口井这段的" }, new[] { "W2", "0+030", "12.300", "10.110", "10.110", "DN300", "0.003", "" }, new[] { "W3", "0+065", "12.180", "10.005", "9.905", "DN400", "0.002", "进出不一样高就分开写" }, new[] { "W4", "0+105", "12.050", "9.825", "", "", "", "" },
        };
        public static List<string[]> TemplateCross() => new List<string[]> { new[] { "桩号", "标高", "管径", "名称" }, new[] { "0+048", "11.200", "DN200", "给水" } };
    }
}
