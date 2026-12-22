// 天河落 · 图框批量打印（frame-plot）的纯计算部分：不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
// 输入：图里的矩形（多段线、四条线、图块里的矩形）和文字；输出：每个图框的图幅、比例、图号、图名和打印顺序。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Frames
{
    public class Seg { public double X0, Y0, X1, Y1; }

    /// <summary>候选矩形（已换算到所在空间的坐标，边与坐标轴平行）。</summary>
    public class Cand
    {
        public string Space = "";        // 空 = 模型空间，否则是布局名
        public double X0, Y0, X1, Y1;
        public string Block = "", Layer = "";
        public double W => X1 - X0;
        public double H => Y1 - Y0;
        public double Area => W * H;
    }

    public class FrameText
    {
        public string Space = "", S = "", Tag = "";     // Tag 不为空 = 块属性
        public double X0, Y0, X1, Y1;                   // 文字范围
        public double H => Y1 - Y0;
        public double Cx => (X0 + X1) / 2;
        public double Cy => (Y0 + Y1) / 2;
    }

    public class Frame
    {
        public bool Use = true;
        public string File = "";           // 一次打多个文件时：来自哪个 DWG；空 = 当前图
        public string Space = "", Number = "", Title = "", Paper = "", Basis = "", Block = "", Layer = "";
        public double X0, Y0, X1, Y1;      // 打印范围
        public double Scale;               // 1 毫米纸面 = Scale 个图形单位
        public bool StdScale, Titled;
        public double PaperW, PaperH;      // 按图框方向的纸面毫米；0 = 不认识的图幅
        public double W => X1 - X0;
        public double H => Y1 - Y0;
        public string SpaceText => Space.Length == 0 ? "模型" : Space;
        public string ScaleText
        {
            get
            {
                if (Paper.Length == 0) return "";
                if (!StdScale) return "1:" + Scale.ToString("0.##", CultureInfo.InvariantCulture);
                // 图形单位是米时，1:500 的图框比例是 0.5
                return Scale >= 1 ? "1:" + Math.Round(Scale) : "1:" + Math.Round(Scale * 1000) + "（米）";
            }
        }
    }

    public class Paper
    {
        public string Name; public double L, S;          // 长边、短边
        public Paper(string n, double l, double s) { Name = n; L = l; S = s; }
    }

    public static class FrameRules
    {
        /// <summary>GB/T 50001 图幅和长边加长幅面。</summary>
        public static readonly List<Paper> Papers = MakePapers();
        static List<Paper> MakePapers()
        {
            var r = new List<Paper>();
            void P(string n, double s, params double[] ls)
            {
                for (int i = 0; i < ls.Length; i++) r.Add(new Paper(i == 0 ? n : n + "加长" + ls[i].ToString("0", CultureInfo.InvariantCulture), ls[i], s));
            }
            P("A0", 841, 1189, 1486, 1635, 1783, 1932, 2080, 2230, 2378);
            P("A1", 594, 841, 1051, 1261, 1471, 1682, 1892, 2102);
            P("A2", 420, 594, 743, 891, 1041, 1189, 1338, 1486, 1635, 1783, 1932, 2080);
            P("A3", 297, 420, 630, 841, 1051, 1261, 1471, 1682, 1892);
            P("A4", 210, 297);
            return r;
        }

        // 只画了内框（没画纸边）的图：内框尺寸 = 图幅减去装订边 25 和其余三边 c（A0~A2 为 10，A3/A4 为 5）
        static double Margin(string paper) => paper.StartsWith("A3") || paper.StartsWith("A4") ? 5 : 10;

        // 越靠前越常用；同一个矩形既能当 A1 1:100 又能当 A3 1:200 时按这个顺序选
        static readonly double[] Scales = { 100, 1, 150, 200, 50, 500, 300, 1000, 20, 10, 25, 30, 250, 400, 60, 75, 80, 5, 2, 40, 120, 600, 750, 800, 2000, 1500, 5000, 10000 };

        const double RatioTol = 0.006, ScaleTol = 0.004;

        static int ScaleRank(double k, bool paperSpace)
        {
            if (paperSpace && Math.Abs(k - 1) < ScaleTol) return -1;
            for (int i = 0; i < Scales.Length; i++) if (Math.Abs(k / Scales[i] - 1) < ScaleTol) return i;
            for (int i = 0; i < Scales.Length; i++) if (Scales[i] >= 100 && Math.Abs(k * 1000 / Scales[i] - 1) < ScaleTol) return 100 + i;   // 图形单位是米
            return int.MaxValue;
        }

        public class Match { public Paper Paper; public double Scale; public bool Std, Inner; public int Rank; }

        /// <summary>矩形对应哪些图幅，最可能的排在最前。hint：块名、图签里的文字，写了 A1 / 1:100 就以它为准。</summary>
        public static List<Match> MatchPaper(double w, double h, bool paperSpace, string hint = "", double hintScale = 0)
        {
            double l = Math.Max(w, h), s = Math.Min(w, h);
            var res = new List<Match>();
            if (!(s > 0)) return res;
            foreach (var p in Papers)
            {
                if (Math.Abs(l / s / (p.L / p.S) - 1) < RatioTol)
                {
                    var k = (l + s) / (p.L + p.S);
                    var rank = ScaleRank(k, paperSpace);
                    res.Add(new Match { Paper = p, Scale = k, Std = rank != int.MaxValue, Rank = rank });
                }
                double c = Margin(p.Name);
                // 横放时装订边在左侧短边：内框 = (L-25-c) × (S-2c)；竖放时 (S-25-c) × (L-2c)
                foreach (var (iw, ih) in new[] { (p.L - 25 - c, p.S - 2 * c), (p.S - 25 - c, p.L - 2 * c) })
                {
                    if (Math.Abs(w / h / (iw / ih) - 1) >= RatioTol / 2) continue;
                    var k = (w + h) / (iw + ih);
                    var rank = ScaleRank(k, paperSpace);
                    if (rank != int.MaxValue) res.Add(new Match { Paper = p, Scale = k, Std = true, Rank = rank, Inner = true });
                }
            }
            var up = (hint ?? "").ToUpperInvariant();
            var hm = Regex.Match(up, @"A([0-4])(?![0-9])");
            int Hint(Match m) => hm.Success && m.Paper.Name.StartsWith("A" + hm.Groups[1].Value) ? 0 : 1;
            int HintK(Match m) => hintScale > 0 && (Math.Abs(m.Scale / hintScale - 1) < ScaleTol || Math.Abs(m.Scale * 1000 / hintScale - 1) < ScaleTol) ? 0 : 1;
            return res.OrderBy(m => m.Std ? 0 : 1).ThenBy(m => m.Inner ? 1 : 0).ThenBy(Hint).ThenBy(HintK)
                      .ThenBy(m => m.Paper.Name.Length > 2 ? 1 : 0).ThenBy(m => m.Rank).ThenByDescending(m => m.Paper.L).ToList();
        }

        /// <summary>四条线拼成的矩形：上下两条等长对齐的横线，左右两端都有竖线连着。只留长宽比像图框的。</summary>
        public static List<Seg> RectsFromLines(List<Seg> lines)
        {
            var hs = new List<Seg>(); var vs = new List<Seg>();
            foreach (var g in lines)
            {
                double dx = Math.Abs(g.X1 - g.X0), dy = Math.Abs(g.Y1 - g.Y0), len = Math.Max(dx, dy);
                if (len <= 0) continue;
                var n = new Seg { X0 = Math.Min(g.X0, g.X1), X1 = Math.Max(g.X0, g.X1), Y0 = Math.Min(g.Y0, g.Y1), Y1 = Math.Max(g.Y0, g.Y1) };
                if (dy <= len * 1e-5) hs.Add(n); else if (dx <= len * 1e-5) vs.Add(n);
            }
            hs = hs.OrderByDescending(x => x.X1 - x.X0).Take(3000).OrderBy(x => x.X0).ToList();
            vs = vs.OrderBy(x => x.X0).ToList();
            var vx = vs.Select(v => v.X0).ToList();
            bool HasV(double x, double y0, double y1, double tol)
            {
                int i = vx.BinarySearch(x - tol); if (i < 0) i = ~i;
                for (; i < vs.Count && vs[i].X0 <= x + tol; i++) if (vs[i].Y0 <= y0 + tol && vs[i].Y1 >= y1 - tol) return true;
                return false;
            }
            var res = new List<Seg>();
            for (int i = 0; i < hs.Count; i++)
            {
                double w = hs[i].X1 - hs[i].X0, tol = w * 5e-4;
                for (int j = i + 1; j < hs.Count && hs[j].X0 <= hs[i].X0 + tol; j++)
                {
                    if (Math.Abs(hs[j].X1 - hs[i].X1) > tol) continue;
                    double y0 = Math.Min(hs[i].Y0, hs[j].Y0), y1 = Math.Max(hs[i].Y0, hs[j].Y0), h = y1 - y0;
                    if (h <= 0 || Math.Max(w, h) / Math.Min(w, h) > 7 || MatchPaper(w, h, false).Count == 0) continue;
                    if (HasV(hs[i].X0, y0, y1, tol) && HasV(hs[i].X1, y0, y1, tol)) res.Add(new Seg { X0 = hs[i].X0, X1 = hs[i].X1, Y0 = y0, Y1 = y1 });
                }
            }
            return res;
        }

        // ---------------------------------------------------------------- 图签文字
        static readonly string[] LbNo = { "图号", "图纸编号", "图纸号", "图别图号", "DRAWINGNO", "DWGNO", "DRAWINGNUMBER", "SHEETNO", "DRGNO" };
        static readonly string[] LbTitle = { "图名", "图纸名称", "图纸内容", "图纸标题", "DRAWINGTITLE", "SHEETTITLE", "DWGTITLE", "TITLE" };
        static readonly string[] LbScale = { "比例", "出图比例", "SCALE" };
        static readonly string[] LbOther = { "日期", "DATE", "设计", "DESIGNED", "DESIGN", "制图", "绘图", "DRAWN", "校对", "CHECKED", "审核", "审定", "APPROVED", "REVIEWED", "专业", "DISCIPLINE", "阶段", "设计阶段", "STAGE",
            "版次", "版本", "修改", "REV", "REVISION", "工程名称", "项目名称", "PROJECT", "PROJECTNAME", "子项名称", "工程编号", "项目编号", "项目负责人", "专业负责人", "建设单位", "CLIENT", "图幅", "SIZE", "张次", "图别", "会签", "注册章" };

        static string Norm(string s) => Regex.Replace((s ?? "").ToUpperInvariant(), @"[\s:：.．,，/／()（）_\-]", "");

        /// <summary>整段文字就是标签（允许中英对照写在一起，如「图号 DWG.NO.」）。返回 图号/图名/比例/其他，不是标签返回 null。</summary>
        public static string LabelOf(string s)
        {
            var n = Norm(s);
            if (n.Length == 0 || n.Length > 24) return null;
            foreach (var (key, set) in new[] { ("图号", LbNo), ("图名", LbTitle), ("比例", LbScale), ("其他", LbOther) })
                foreach (var a in set)
                {
                    if (n == a) return key;
                    if (n.StartsWith(a) && set.Any(b => n.Substring(a.Length) == b)) return key;
                }
            return null;
        }

        /// <summary>「图号：S-01」这种标签和值写在一段文字里的。</summary>
        static bool Inline(string s, string[] labels, out string val)
        {
            val = null;
            var m = Regex.Match(s ?? "", @"^\s*(.{2,16}?)\s*[:：]\s*(.+)$", RegexOptions.Singleline);
            if (!m.Success || !labels.Contains(Norm(m.Groups[1].Value))) return false;
            val = One(m.Groups[2].Value);
            return val.Length > 0;
        }

        static string One(string s) => Regex.Replace((s ?? "").Replace("\u3000", " "), @"\s+", " ").Trim();

        static string Attr(IEnumerable<FrameText> ts, string[] labels)
        {
            foreach (var t in ts)
                if (t.Tag.Length > 0 && !string.IsNullOrWhiteSpace(t.S) && labels.Contains(Norm(t.Tag))) return One(t.S);
            return null;
        }

        static string ByLabel(List<FrameText> ts, string key, bool multi)
        {
            foreach (var lb in ts.Where(t => LabelOf(t.S) == key).OrderBy(t => t.Y0))
            {
                double lh = Math.Max(lb.H, 1e-9);
                FrameText val = null;
                var right = ts.Where(t => t != lb && t.X0 >= lb.X1 - lh * 0.3 && Math.Abs(t.Cy - lb.Cy) <= Math.Max(lh, t.H) * 0.9 && t.X0 - lb.X1 < lh * 25)
                              .OrderBy(t => t.X0).FirstOrDefault();
                if (right != null && LabelOf(right.S) == null) val = right;
                if (val == null)
                    val = ts.Where(t => t != lb && LabelOf(t.S) == null && t.Cy < lb.Y0 && lb.Y0 - t.Y1 < lh * 4 && t.X1 > lb.X0 - lh && t.X0 < lb.X1 + lh * 12)
                            .OrderByDescending(t => t.Cy).ThenBy(t => Math.Abs(t.X0 - lb.X0)).FirstOrDefault();
                if (val == null || string.IsNullOrWhiteSpace(val.S)) continue;
                if (!multi) return One(val.S);
                // 图名常分几行写：同字高、上下紧挨着、左右有重叠的并在一起
                var lines = new List<FrameText> { val };
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (var t in ts)
                    {
                        if (lines.Contains(t) || t == lb || LabelOf(t.S) != null || Math.Abs(t.H / Math.Max(val.H, 1e-9) - 1) > 0.15) continue;
                        if (lines.Any(q => Math.Min(q.X1, t.X1) > Math.Max(q.X0, t.X0) && Math.Abs(q.Cy - t.Cy) > val.H * 0.8 && Math.Abs(q.Cy - t.Cy) < val.H * 2.2)) { lines.Add(t); grew = true; }
                    }
                    if (lines.Count > 4) break;
                }
                return One(string.Join(" ", lines.OrderByDescending(t => t.Cy).Select(t => t.S)));
            }
            return null;
        }

        public static void ReadTitle(List<FrameText> ts, out string number, out string title, out double scale, out bool titled)
        {
            string Find(string[] labels, string key, bool multi)
            {
                var v = Attr(ts, labels);
                if (v != null) return v;
                foreach (var t in ts) if (Inline(t.S, labels, out var iv)) return iv;
                return ByLabel(ts, key, multi);
            }
            number = Find(LbNo, "图号", false) ?? "";
            title = Find(LbTitle, "图名", true) ?? "";
            var sc = Find(LbScale, "比例", false) ?? "";
            var m = Regex.Match(sc, @"1\s*[:：]\s*(\d+)");
            scale = m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            titled = number.Length > 0 || title.Length > 0 || ts.Any(t => { var l = LabelOf(t.S); return l == "图号" || l == "图名"; });
        }

        // ---------------------------------------------------------------- 识别
        static bool Inside(double x, double y, Cand c) => x > c.X0 && x < c.X1 && y > c.Y0 && y < c.Y1;
        static bool Contains(Cand a, Cand b)
        {
            double t = Math.Max(a.W, a.H) * 0.002;
            return a.Space == b.Space && b.X0 >= a.X0 - t && b.Y0 >= a.Y0 - t && b.X1 <= a.X1 + t && b.Y1 <= a.Y1 + t;
        }

        /// <summary>sample 不为空：只认和它同一个块（或同图层、同大小）的框，图幅不标准也收。</summary>
        public static List<Frame> Detect(List<Cand> cands, List<FrameText> texts, Cand sample = null)
        {
            var list = cands.Where(c => c.W > 0 && c.H > 0 && Math.Max(c.W, c.H) / Math.Min(c.W, c.H) < 8).ToList();
            if (sample != null)
                list = list.Where(c => sample.Block.Length > 0
                    ? string.Equals(c.Block, sample.Block, StringComparison.OrdinalIgnoreCase)
                    : c.Block.Length == 0 && c.Layer == sample.Layer && Near(Math.Max(c.W, c.H), Math.Max(sample.W, sample.H)) && Near(Math.Min(c.W, c.H), Math.Min(sample.W, sample.H))).ToList();
            var bySpace = texts.GroupBy(t => t.Space).ToDictionary(g => g.Key, g => g.ToList());
            var made = new List<(Cand c, Frame f, Match m)>();
            foreach (var c in list)
            {
                var ps = c.Space.Length > 0;
                if (sample == null && MatchPaper(c.W, c.H, ps).Count == 0) continue;
                var ts = bySpace.TryGetValue(c.Space, out var all) ? all.Where(t => Inside(t.Cx, t.Cy, c)).ToList() : new List<FrameText>();
                ReadTitle(ts, out var no, out var ti, out var sc, out var titled);
                var m = MatchPaper(c.W, c.H, ps, c.Block, sc).FirstOrDefault();
                // 比例不常见的框，只有带图签才算
                if (sample == null && !m.Std && !titled) continue;
                var f = new Frame { Space = c.Space, X0 = c.X0, Y0 = c.Y0, X1 = c.X1, Y1 = c.Y1, Block = c.Block, Layer = c.Layer, Number = no, Title = ti, Titled = titled };
                f.Basis = c.Block.Length > 0 ? "图块 " + c.Block : "矩形 " + c.Layer;
                if (m != null) Apply(f, m);
                made.Add((c, f, m));
            }
            // 套着两个以上带图签小框的大框不是图框（比如把整套图圈起来的外框）
            made = made.Where(a => made.Count(b => b.c != a.c && b.f.Titled && Contains(a.c, b.c) && b.c.Area < a.c.Area * 0.6 && !made.Any(d => d.c != a.c && d.c != b.c && d.f.Titled && Contains(a.c, d.c) && Contains(d.c, b.c) && d.c.Area > b.c.Area * 1.001 && d.c.Area < a.c.Area * 0.6)) < 2).ToList();
            var keep = new List<(Cand c, Frame f, Match m)>();
            foreach (var x in made.OrderByDescending(a => a.c.Area).ThenByDescending(a => a.c.Block.Length > 0 ? 1 : 0))
            {
                var i = keep.FindIndex(k => Contains(k.c, x.c) || Overlap(k.c, x.c) > 0.5);
                if (i < 0) { keep.Add(x); continue; }
                // 外框比例不常见、里面这个是标准比例，而且大小差不多：以里面的为准
                if (sample == null && !keep[i].f.StdScale && x.f.StdScale && x.c.Area > keep[i].c.Area * 0.6) keep[i] = x;
            }
            foreach (var x in keep) if (x.m != null && x.m.Inner) GrowInner(x.f, x.m);
            var fs = keep.Select(k => k.f).ToList();
            if (sample == null && fs.Any(f => f.Titled))
                foreach (var f in fs.Where(f => !f.Titled)) { f.Use = false; f.Basis += "，没找到图签"; }
            // 比最大的框小太多的，多半是图里的方块，默认不打
            else if (sample == null && fs.Count > 1)
            {
                var max = fs.Max(f => f.W * f.H);
                foreach (var f in fs.Where(f => f.W * f.H < max * 0.02)) { f.Use = false; f.Basis += "，太小"; }
            }
            return fs;
        }

        static bool Near(double a, double b) => Math.Abs(a / b - 1) < 0.01;

        static double Overlap(Cand a, Cand b)
        {
            if (a.Space != b.Space) return 0;
            double w = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0), h = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
            return w <= 0 || h <= 0 ? 0 : w * h / Math.Min(a.Area, b.Area);
        }

        static void Apply(Frame f, Match m)
        {
            f.Paper = m.Paper.Name; f.Scale = m.Scale; f.StdScale = m.Std;
            bool land = f.W >= f.H;
            f.PaperW = land ? m.Paper.L : m.Paper.S; f.PaperH = land ? m.Paper.S : m.Paper.L;
        }

        /// <summary>只有内框的：打印范围往外扩到纸边。</summary>
        static void GrowInner(Frame f, Match m)
        {
            double c = Margin(m.Paper.Name) * m.Scale;
            bool land = Math.Abs(f.W / m.Scale - (m.Paper.L - 25 - Margin(m.Paper.Name))) < 3;
            f.X0 -= 25 * m.Scale; f.X1 += c; f.Y0 -= c; f.Y1 += c;
            f.PaperW = land ? m.Paper.L : m.Paper.S; f.PaperH = land ? m.Paper.S : m.Paper.L;
            f.Basis += "，按内框外扩到纸边";
        }

        /// <summary>用户在表格里改了图幅：重新算比例。</summary>
        public static void SetPaper(Frame f, string name)
        {
            var p = Papers.FirstOrDefault(x => x.Name == name);
            if (p == null) return;
            double l = Math.Max(f.W, f.H), s = Math.Min(f.W, f.H);
            // 长宽比对不上时按放得下来算
            var k = Math.Abs(l / s / (p.L / p.S) - 1) < RatioTol ? (l + s) / (p.L + p.S) : Math.Max(l / p.L, s / p.S);
            Apply(f, new Match { Paper = p, Scale = k, Std = ScaleRank(k, f.Space.Length > 0) != int.MaxValue });
        }

        // ---------------------------------------------------------------- 排序和文件名
        public static readonly string[] Orders = { "从左到右，再从上到下", "从上到下，再从左到右", "按图号" };

        public static List<Frame> Sort(List<Frame> fs, string order, IList<string> layouts)
        {
            int Lay(Frame f) => f.Space.Length == 0 ? -1 : layouts == null ? 0 : layouts.IndexOf(f.Space);
            if (order == Orders[2])
                return fs.OrderBy(f => f.Number.Length == 0 ? 1 : 0).ThenBy(f => Natural(f.Number), StringComparer.Ordinal).ThenBy(Lay).ThenBy(f => f.X0).ToList();
            var res = new List<Frame>();
            foreach (var g in fs.GroupBy(Lay).OrderBy(g => g.Key))
            {
                bool rows = order != Orders[1];
                // 分行（或分列）：中心差不到半个图框算同一行
                var items = (rows ? g.OrderByDescending(f => (f.Y0 + f.Y1) / 2) : g.OrderBy(f => (f.X0 + f.X1) / 2)).ToList();
                while (items.Count > 0)
                {
                    var a = items[0];
                    var line = rows ? items.Where(f => Math.Abs((f.Y0 + f.Y1 - a.Y0 - a.Y1) / 2) < Math.Min(a.H, f.H) / 2).ToList()
                                    : items.Where(f => Math.Abs((f.X0 + f.X1 - a.X0 - a.X1) / 2) < Math.Min(a.W, f.W) / 2).ToList();
                    if (line.Count == 0) line.Add(a);
                    res.AddRange(rows ? line.OrderBy(f => f.X0) : line.OrderByDescending(f => f.Y1));
                    items = items.Except(line).ToList();
                }
            }
            return res;
        }

        public static string Natural(string s) => Regex.Replace(s ?? "", @"\d+", m => m.Value.PadLeft(10, '0')).ToUpperInvariant();

        /// <summary>按规则起文件名：{序号} {图号} {图名} {图幅} {布局} {文件名}。没读到的留空并去掉多余空格；整个都空就用「文件名_序号」。</summary>
        public static List<string> Names(string rule, IList<Frame> fs, string file, Func<string, string> safe)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var res = new List<string>();
            int width = Math.Max(2, fs.Count.ToString(CultureInfo.InvariantCulture).Length);
            for (int i = 0; i < fs.Count; i++)
            {
                var f = fs[i];
                var no = (i + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
                bool any = false;
                var s = Regex.Replace(rule ?? "", @"\{(序号|图号|图名|图幅|布局|文件名)\}", m =>
                {
                    var v = m.Groups[1].Value == "序号" ? no : m.Groups[1].Value == "图号" ? f.Number : m.Groups[1].Value == "图名" ? f.Title : m.Groups[1].Value == "图幅" ? f.Paper
                          : m.Groups[1].Value == "布局" ? f.SpaceText : file;
                    if (v.Length > 0 && m.Groups[1].Value != "图幅" && m.Groups[1].Value != "布局") any = true;
                    return v;
                });
                s = safe(Regex.Replace(s, @"\s+", " ").Trim(' ', '_', '-'));
                if (!any || s.Length == 0) s = safe(file + "_" + no);
                var n = s;
                for (int k = 2; !used.Add(n); k++) n = s + "(" + k + ")";
                res.Add(n);
            }
            return res;
        }

        // ---------------------------------------------------------------- 选纸
        /// <summary>在打印机的纸张名单里找毫米尺寸匹配的（DWG To PDF 这类名字里带尺寸的）。优先无边距的，再优先方向一致的。返回下标，-1 = 没有。</summary>
        public static int FindMedia(IList<string> canonical, double w, double h, out bool fullBleed)
        {
            int best = -1, score = -1;
            fullBleed = false;
            for (int i = 0; i < canonical.Count; i++)
            {
                var m = Regex.Match(canonical[i], @"\((\d+(?:\.\d+)?)_x_(\d+(?:\.\d+)?)_MM\)", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                double a = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                bool same = Math.Abs(a - w) < 1.5 && Math.Abs(b - h) < 1.5, turned = Math.Abs(a - h) < 1.5 && Math.Abs(b - w) < 1.5;
                if (!same && !turned) continue;
                bool fb = canonical[i].IndexOf("full_bleed", StringComparison.OrdinalIgnoreCase) >= 0;
                int s = (fb ? 2 : 0) + (same ? 1 : 0);
                if (s > score) { score = s; best = i; fullBleed = fb; }
            }
            return best;
        }

        /// <summary>名字里不带尺寸的打印机（实体打印机）：按「A3」这样的名字找，避开 A3+、A3 旋转、A3 Extra 之类的变体。</summary>
        public static int FindMediaByName(IList<string> local, string paper)
        {
            var a = paper.Length >= 2 ? paper.Substring(0, 2) : paper;
            if (paper.Length > 2) return -1;
            int best = -1, len = int.MaxValue;
            for (int i = 0; i < local.Count; i++)
                if (Regex.IsMatch(local[i], @"(?<![A-Za-z0-9])" + a + @"(?![0-9+])", RegexOptions.IgnoreCase) && local[i].Length < len) { best = i; len = local[i].Length; }
            return best;
        }
    }
}
