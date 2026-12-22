// 天河落 · 图纸比对：两批对象怎么配对、差在哪里。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Thl.Acad.Compare
{
    /// <summary>一个对象。Pts：x,y 交替，第一对是定位点；Nums：和位置无关的数（半径、角度、字高、凸度）。</summary>
    public class Ent
    {
        public string Handle = "", Kind = "", Name = "", Text = "", Layer = "", Style = "", Space = "";
        public double[] Pts = new double[0], Nums = new double[0]; public double[] Box; public object Ref;
        public double X => Pts.Length > 0 ? Pts[0] : 0; public double Y => Pts.Length > 1 ? Pts[1] : 0;
    }

    public enum Dif { Added, Removed, Changed }

    public class Diff
    {
        public Dif Type; public Ent Old, New; public string What = "";
        public string TypeText => Type == Dif.Added ? "新增" : Type == Dif.Removed ? "删除" : "改动";
        public Ent Main => New ?? Old;
        public string Title { get { var e = Main; return e.Kind + (e.Name.Length > 0 ? " " + e.Name : ""); } }
    }

    public class CompareOptions { public double Tol = 0.01; public bool Styles, AutoShift = true; public HashSet<string> SkipLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }

    public class Result { public List<Diff> Diffs = new List<Diff>(); public int Same, OldCount, NewCount; public double Dx, Dy; public bool Shifted => Dx != 0 || Dy != 0; }

    public static class CompareRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // 位置按误差取格：同一份图存两次坐标完全一样，不会落到两边的格子里；真落到格子边上时，后面按编号配对还能接住
        static string Sig(Ent e, CompareOptions o, double dx, double dy, bool abs, bool text, bool look)
        {
            var b = new StringBuilder(e.Space).Append('\u0001').Append(e.Kind).Append('\u0001').Append(e.Name); void N(double v) { var r = Math.Round(v / o.Tol); b.Append(',').Append(r == 0 ? "0" : r.ToString("F0", IC)); }
            if (text) b.Append('\u0001').Append(e.Text); if (look) { b.Append('\u0001').Append(e.Layer.ToUpperInvariant()); if (o.Styles) b.Append('\u0001').Append(e.Style); }
            for (int i = 0; i + 1 < e.Pts.Length; i += 2) { N(e.Pts[i] - (abs ? -dx : e.X)); N(e.Pts[i + 1] - (abs ? -dy : e.Y)); }
            foreach (var v in e.Nums) N(v); return b.ToString();
        }

        public static Result Compare(IEnumerable<Ent> oldE, IEnumerable<Ent> newE, CompareOptions o)
        {
            var a = oldE.Where(e => !o.SkipLayers.Contains(e.Layer)).ToList(); var b = newE.Where(e => !o.SkipLayers.Contains(e.Layer)).ToList(); var r = new Result { OldCount = a.Count, NewCount = b.Count };
            var (la, lb) = Exact(a, b, o, 0, 0);
            if (o.AutoShift && Math.Min(a.Count, b.Count) >= 5 && a.Count - la.Count < 0.3 * Math.Min(a.Count, b.Count) && Shift(a, b, o, out var dx, out var dy))
            {
                var (sa, sb) = Exact(a, b, o, dx, dy);
                if (sa.Count < la.Count && a.Count - sa.Count > 0.5 * Math.Min(a.Count, b.Count)) { la = sa; lb = sb; r.Dx = dx; r.Dy = dy; }
            }
            var used = new HashSet<Ent>(); var left = new List<Ent>();
            // 只差一点点、正好被取格分到两边的：看周围九格，算没变
            string Cell(Ent e, double x, double y) => e.Space + "|" + e.Kind + "|" + x.ToString("F0", IC) + "|" + y.ToString("F0", IC);
            var cells = lb.GroupBy(y => Cell(y, Math.Floor(y.X / o.Tol), Math.Floor(y.Y / o.Tol))).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var x in la)
            {
                Ent hit = null; double cx = Math.Floor((x.X + r.Dx) / o.Tol), cy = Math.Floor((x.Y + r.Dy) / o.Tol);
                for (int i = -1; i <= 1 && hit == null; i++) for (int j = -1; j <= 1 && hit == null; j++) if (cells.TryGetValue(Cell(x, cx + i, cy + j), out var l)) hit = l.FirstOrDefault(y => !used.Contains(y) && Close(x, y, o, r));
                if (hit != null) used.Add(hit); else left.Add(x);
            }
            la = left; left = new List<Ent>(); lb = lb.Where(y => !used.Contains(y)).ToList(); r.Same = a.Count - la.Count;
            void Pair(Ent x, Ent y) { used.Add(y); r.Diffs.Add(new Diff { Type = Dif.Changed, Old = x, New = y, What = Describe(x, y, o, r.Dx, r.Dy) }); }
            // ② 编号相同、种类相同：同一个对象被改过。另存出来的版本编号不变；要求名字或文字或位置至少一样像，防止编号碰巧撞上
            var byH = new Dictionary<string, Ent>(); foreach (var y in lb) byH[y.Handle] = y;
            foreach (var x in la) if (x.Handle.Length > 0 && byH.TryGetValue(x.Handle, out var y) && y.Kind == x.Kind && y.Space == x.Space && Alike(x, y, o, r)) Pair(x, y); else left.Add(x);
            // ③ 同一个位置、同一种东西：文字改了内容，图块换了，图层改了
            la = left; left = new List<Ent>(); var at = lb.Where(y => !used.Contains(y)).GroupBy(y => Pos(y, o, 0, 0)).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var x in la) { var hit = at.TryGetValue(Pos(x, o, r.Dx, r.Dy), out var l) ? l.Where(y => !used.Contains(y)).OrderBy(y => Sig(y, o, 0, 0, false, true, false) == Sig(x, o, 0, 0, false, true, false) ? 0 : y.Name == x.Name ? 1 : 2).FirstOrDefault() : null; if (hit != null) Pair(x, hit); else left.Add(x); }
            // ④ 形状内容都一样，只是挪了位置：配最近的。短直线这种到处都是的形状不配，免得乱连
            la = left; left = new List<Ent>(); var sh = lb.Where(y => !used.Contains(y)).GroupBy(y => Sig(y, o, 0, 0, false, true, false)).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var x in la)
            {
                Ent hit = null; if ((x.Text.Length > 0 || x.Name.Length > 0 || x.Pts.Length > 4) && sh.TryGetValue(Sig(x, o, 0, 0, false, true, false), out var l)) hit = l.Where(y => !used.Contains(y)).OrderBy(y => Sq(y.X - x.X - r.Dx) + Sq(y.Y - x.Y - r.Dy)).FirstOrDefault();
                if (hit != null) Pair(x, hit); else left.Add(x);
            }
            r.Diffs.AddRange(left.Select(x => new Diff { Type = Dif.Removed, Old = x, What = Short(x) })); r.Diffs.AddRange(lb.Where(y => !used.Contains(y)).Select(y => new Diff { Type = Dif.Added, New = y, What = Short(y) }));
            r.Diffs = r.Diffs.OrderBy(d => d.Main.Space, StringComparer.Ordinal).ThenBy(d => d.Type == Dif.Changed ? 0 : d.Type == Dif.Added ? 1 : 2).ThenBy(d => d.Main.Text.Length > 0 ? 0 : 1).ToList();
            return r;
        }

        // 真的只差一点点（数落在取格的边上，被分到了两格）：算没变
        static bool Close(Ent x, Ent y, CompareOptions o, Result r)
        {
            if (x.Name != y.Name || x.Text != y.Text || !x.Layer.Equals(y.Layer, StringComparison.OrdinalIgnoreCase) || o.Styles && x.Style != y.Style || x.Pts.Length != y.Pts.Length || x.Nums.Length != y.Nums.Length) return false;
            for (int i = 0; i < x.Pts.Length; i++) if (Math.Abs(x.Pts[i] + (i % 2 == 0 ? r.Dx : r.Dy) - y.Pts[i]) > o.Tol) return false;
            for (int i = 0; i < x.Nums.Length; i++) if (Math.Abs(x.Nums[i] - y.Nums[i]) > o.Tol) return false;
            return true;
        }

        static double Sq(double v) => v * v;
        static string Pos(Ent e, CompareOptions o, double dx, double dy) => e.Space + "|" + e.Kind + "|" + Math.Round((e.X + dx) / o.Tol).ToString("F0", IC) + "|" + Math.Round((e.Y + dy) / o.Tol).ToString("F0", IC);

        static bool Alike(Ent x, Ent y, CompareOptions o, Result r)
        {
            if (x.Text.Length > 0 && x.Text == y.Text || x.Name.Length > 0 && x.Name == y.Name) return true;
            if (Math.Abs(x.X + r.Dx - y.X) <= o.Tol * 2 && Math.Abs(x.Y + r.Dy - y.Y) <= o.Tol * 2) return true;
            // 线：任意一个点没动，或者形状一样
            for (int i = 0; i + 1 < x.Pts.Length; i += 2) for (int j = 0; j + 1 < y.Pts.Length && j < 400; j += 2) if (Math.Abs(x.Pts[i] + r.Dx - y.Pts[j]) <= o.Tol * 2 && Math.Abs(x.Pts[i + 1] + r.Dy - y.Pts[j + 1]) <= o.Tol * 2) return true;
            return Sig(x, o, 0, 0, false, true, false) == Sig(y, o, 0, 0, false, true, false);
        }

        static (List<Ent>, List<Ent>) Exact(List<Ent> a, List<Ent> b, CompareOptions o, double dx, double dy)
        {
            var m = new Dictionary<string, Stack<Ent>>(); foreach (var y in b) { var k = Sig(y, o, 0, 0, true, true, true); if (!m.TryGetValue(k, out var s)) m[k] = s = new Stack<Ent>(); s.Push(y); }
            var la = new List<Ent>(); foreach (var x in a) { if (m.TryGetValue(Sig(x, o, dx, dy, true, true, true), out var s) && s.Count > 0) s.Pop(); else la.Add(x); }
            var rest = new HashSet<Ent>(m.Values.SelectMany(s => s)); return (la, b.Where(rest.Contains).ToList());
        }

        // 整张图挪了位置：看只出现一次的形状，多数挪了同样的距离就算
        static bool Shift(List<Ent> a, List<Ent> b, CompareOptions o, out double dx, out double dy)
        {
            dx = dy = 0; Dictionary<string, Ent> U(List<Ent> l) => l.Where(e => e.Space.Length == 0).GroupBy(e => Sig(e, o, 0, 0, false, true, true)).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
            var ua = U(a); var ub = U(b); var v = ua.Where(k => ub.ContainsKey(k.Key)).Select(k => (x: ub[k.Key].X - k.Value.X, y: ub[k.Key].Y - k.Value.Y)).ToList(); if (v.Count < 3) return false;
            var g0 = v.GroupBy(t => (Math.Round(t.x / o.Tol / 10), Math.Round(t.y / o.Tol / 10))).OrderByDescending(g => g.Count()).First(); if (g0.Count() < Math.Max(3, v.Count * 0.4)) return false;
            dx = g0.First().x; dy = g0.First().y; return Math.Abs(dx) > o.Tol || Math.Abs(dy) > o.Tol;
        }

        static string Q(string s) { s = s.Replace("\n", " "); return "「" + (s.Length > 40 ? s.Substring(0, 40) + "…" : s) + "」"; }
        static string Short(Ent e) => e.Text.Length > 0 ? Q(e.Text) : "图层 " + e.Layer;
        static string F(double v) => v.ToString("0.###", IC);

        static string Describe(Ent x, Ent y, CompareOptions o, double dx, double dy)
        {
            var l = new List<string>();
            if (x.Name != y.Name) l.Add($"{x.Name} 换成 {y.Name}");
            if (x.Text != y.Text) l.Add($"文字 {Q(x.Text)} 改成 {Q(y.Text)}");
            double mx = y.X - x.X - dx, my = y.Y - x.Y - dy, d = Math.Sqrt(mx * mx + my * my); bool shape = Sig(x, o, 0, 0, false, false, false) == Sig(new Ent { Space = x.Space, Kind = x.Kind, Name = x.Name, Pts = y.Pts, Nums = y.Nums }, o, 0, 0, false, false, false);
            if (shape) { if (d > o.Tol) l.Add($"挪动 {F(d)}"); } else l.Add(d > o.Tol && x.Pts.Length <= 2 ? $"挪动 {F(d)}，大小或角度变了" : x.Text.Length > 0 ? "大小或角度变了" : "形状变了");
            if (!x.Layer.Equals(y.Layer, StringComparison.OrdinalIgnoreCase)) l.Add($"图层 {x.Layer} 改成 {y.Layer}"); if (o.Styles && x.Style != y.Style) l.Add("颜色或线型变了");
            return l.Count == 0 ? "有细微变化" : string.Join("，", l);
        }

        /// <summary>离得近的框合成一个，云线不会叠成一团。gap：相距多远以内算近。</summary>
        public static List<double[]> Group(IEnumerable<double[]> boxes, double gap)
        {
            var l = boxes.Select(b => (double[])b.Clone()).ToList();
            for (var again = true; again;)
            {
                again = false; l.Sort((p, q) => p[0].CompareTo(q[0]));
                for (int i = 0; i < l.Count; i++)
                    for (int j = i + 1; j < l.Count && l[j][0] <= l[i][2] + gap; j++)
                        if (l[j][1] <= l[i][3] + gap && l[j][3] >= l[i][1] - gap) { l[i][1] = Math.Min(l[i][1], l[j][1]); l[i][2] = Math.Max(l[i][2], l[j][2]); l[i][3] = Math.Max(l[i][3], l[j][3]); l.RemoveAt(j--); again = true; }
            }
            return l;
        }

        /// <summary>两个文件夹按文件名成对；名字对不上时去掉末尾的版本、日期再试，仍要一对一。</summary>
        public static List<(string old, string now)> PairFiles(IEnumerable<string> a, IEnumerable<string> b)
        {
            string N(string p) => p.Substring(p.LastIndexOfAny(new[] { '\\', '/' }) + 1); string K(string p) { var s = N(p); s = s.Substring(0, Math.Max(0, s.LastIndexOf('.'))); return System.Text.RegularExpressions.Regex.Replace(s, @"[\s_\-（(]*(?:[Vv]\d+(?:\.\d+)*|(?:19|20)\d{6}|(?:19|20)\d{2}[-.]\d{1,2}[-.]\d{1,2}|\d{2,4}版|第.版|旧|新|修改)[)）]?$", "").ToUpperInvariant(); }
            var la = a.ToList(); var lb = b.ToList(); var res = new List<(string, string)>();
            foreach (var key in new Func<string, string>[] { p => N(p).ToUpperInvariant(), K })
            {
                var ga = la.GroupBy(key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First()); var gb = lb.GroupBy(key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
                foreach (var k in ga.Keys.Where(gb.ContainsKey).ToList()) { res.Add((ga[k], gb[k])); la.Remove(ga[k]); lb.Remove(gb[k]); }
            }
            res.AddRange(la.Select(x => (x, (string)null))); res.AddRange(lb.Select(x => ((string)null, x)));
            return res.OrderBy(t => N(t.Item2 ?? t.Item1), StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}
