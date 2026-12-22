// 天河落 · Excel 表格互通（table-sync）的纯计算部分：不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
//   1. 比较图上表格和 Excel 的差别；2. 把「线 + 文字」画出来的表格还原成行列。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.Tables
{
    /// <summary>一张表的文字内容和合并范围（r0,c0,r1,c1）。被合并盖住的格子内容为空。</summary>
    public class Grid
    {
        public int Rows, Cols;
        public string[,] T = new string[0, 0];
        public List<int[]> Merges = new List<int[]>();
        public Grid() { }
        public Grid(int r, int c) { Rows = r; Cols = c; T = new string[r, c]; for (int i = 0; i < r; i++) for (int j = 0; j < c; j++) T[i, j] = ""; }
        public string At(int r, int c) => r < Rows && c < Cols ? T[r, c] ?? "" : "";
    }

    public class Change { public int R, C; public string Old, New; }

    public class Diff
    {
        public List<Change> Changes = new List<Change>();
        public int AddRows, AddCols;            // 负数 = 目标比来源多出来的行 / 列
        public bool MergesDiffer;
        public bool Same => Changes.Count == 0 && AddRows == 0 && AddCols == 0;
    }

    public static class TableRules
    {
        public static string Norm(string s) => string.Join("\n", (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ').Split('\n').Select(l => l.TrimEnd())).Trim('\n', ' ');

        /// <summary>把 target 改成 source 要动哪些格子。</summary>
        public static Diff Compare(Grid source, Grid target)
        {
            var d = new Diff { AddRows = source.Rows - target.Rows, AddCols = source.Cols - target.Cols };
            for (int r = 0; r < source.Rows; r++)
                for (int c = 0; c < source.Cols; c++)
                {
                    var n = Norm(source.At(r, c)); var o = Norm(target.At(r, c));
                    if (n != o) d.Changes.Add(new Change { R = r, C = c, Old = o, New = n });
                }
            string K(Grid g) => string.Join(";", g.Merges.Select(m => string.Join(",", m)).OrderBy(x => x, StringComparer.Ordinal));
            d.MergesDiffer = K(source) != K(target);
            return d;
        }

        /// <summary>从 Excel 工作表取一块。range 为 null 取有内容的全部；ColW 顺带返回列宽（字符数）。</summary>
        public static Grid FromSheet(XSheet s, int[] range, out double[] colW)
        {
            var g = range ?? new[] { 0, 0, Math.Max(0, s.Rows - 1), Math.Max(0, s.Cols - 1) };
            // 选整列（A1:F1048576）这种，截到有内容的地方
            int r1 = Math.Min(g[2], Math.Max(g[0], s.Rows - 1)), c1 = Math.Min(g[3], Math.Max(g[1], s.Cols - 1));
            var res = new Grid(r1 - g[0] + 1, c1 - g[1] + 1);
            for (int r = 0; r < res.Rows; r++) for (int c = 0; c < res.Cols; c++) res.T[r, c] = Norm(s[g[0] + r, g[1] + c]);
            foreach (var m in s.Merges)
            {
                int a = Math.Max(m[0], g[0]), b = Math.Max(m[1], g[1]), e = Math.Min(m[2], r1), f = Math.Min(m[3], c1);
                if (a > e || b > f) continue;
                if (a == e && b == f) continue;
                res.Merges.Add(new[] { a - g[0], b - g[1], e - g[0], f - g[1] });
            }
            Cover(res);
            colW = Enumerable.Range(g[1], res.Cols).Select(c => s.ColW.TryGetValue(c, out var w) ? w : 8.43).ToArray();
            return res;
        }

        /// <summary>合并范围里除左上角外清空。</summary>
        public static void Cover(Grid g)
        {
            foreach (var m in g.Merges)
                for (int r = m[0]; r <= m[2]; r++) for (int c = m[1]; c <= m[3]; c++) if (r != m[0] || c != m[1]) g.T[r, c] = "";
        }

        public static List<List<object>> ToRows(Grid g)
        {
            var res = new List<List<object>>();
            for (int r = 0; r < g.Rows; r++)
            {
                var l = new List<object>();
                for (int c = 0; c < g.Cols; c++) { var s = g.At(r, c); l.Add(!KeepsZeros(s) && XlsxLite.ToNumber(s, "", false, out var v) ? (object)v : s); }
                res.Add(l);
            }
            return res;
        }

        /// <summary>数字原样写会丢掉末尾的 0（12.50 → 12.5），这种留成文字更稳。</summary>
        public static bool KeepsZeros(string s) => s.Contains(".") && s.TrimEnd().EndsWith("0");

        // ---------------------------------------------------------------- 线 + 文字
        public class Ln { public double X0, Y0, X1, Y1; }
        public class Tx { public double X0, Y0, X1, Y1; public string S = ""; public double Cx => (X0 + X1) / 2; public double Cy => (Y0 + Y1) / 2; public double H => Y1 - Y0; }

        static List<double> Cluster(IEnumerable<double> v, double tol)
        {
            var res = new List<double>(); double sum = 0; int n = 0; double last = 0;
            foreach (var x in v.OrderBy(x => x))
            {
                if (n > 0 && x - last > tol) { res.Add(sum / n); sum = 0; n = 0; }
                sum += x; n++; last = x;
            }
            if (n > 0) res.Add(sum / n);
            return res;
        }

        /// <summary>按横竖线分出行列，缺了分隔线的地方当合并单元格，文字按中心落在哪个格子归进去。认不出返回 null。outside：落在表外的文字数。</summary>
        public static Grid FromLines(List<Ln> lines, List<Tx> texts, out int outside)
        {
            outside = 0;
            var hs = new List<Ln>(); var vs = new List<Ln>();
            foreach (var l in lines)
            {
                double dx = Math.Abs(l.X1 - l.X0), dy = Math.Abs(l.Y1 - l.Y0);
                if (dx <= 0 && dy <= 0) continue;
                var n = new Ln { X0 = Math.Min(l.X0, l.X1), X1 = Math.Max(l.X0, l.X1), Y0 = Math.Min(l.Y0, l.Y1), Y1 = Math.Max(l.Y0, l.Y1) };
                if (dy < dx * 1e-3) hs.Add(n); else if (dx < dy * 1e-3) vs.Add(n);
            }
            if (hs.Count < 2 || vs.Count < 2) return null;
            double w = Math.Max(hs.Max(h => h.X1), vs.Max(v => v.X0)) - Math.Min(hs.Min(h => h.X0), vs.Min(v => v.X0)), hgt = vs.Max(v => v.Y1) - vs.Min(v => v.Y0);
            double th = texts.Count > 0 ? texts.Select(t => t.H).OrderBy(x => x).ElementAt(texts.Count / 2) : 0;
            double tol = Math.Max(Math.Max(w, hgt) * 1e-4, th * 0.15);
            // 下划线、勾这类短线不算表格线
            hs = hs.Where(h => h.X1 - h.X0 > tol * 2 && vs.Count(v => v.X0 >= h.X0 - tol && v.X0 <= h.X1 + tol && v.Y0 <= h.Y0 + tol && v.Y1 >= h.Y0 - tol) >= 2).ToList();
            if (hs.Count < 2) return null;
            var ys = Cluster(hs.Select(h => (h.Y0 + h.Y1) / 2), tol); ys.Reverse();
            var xs = Cluster(vs.Where(v => hs.Any(h => v.X0 >= h.X0 - tol && v.X0 <= h.X1 + tol && h.Y0 >= v.Y0 - tol && h.Y0 <= v.Y1 + tol)).Select(v => (v.X0 + v.X1) / 2), tol);
            int R = ys.Count - 1, C = xs.Count - 1;
            if (R < 1 || C < 1 || (long)R * C > 200000) return null;
            // 隔线在格子中点处有没有
            var vb = new bool[R, C + 1]; var hb = new bool[R + 1, C];
            for (int r = 0; r < R; r++) { double y = (ys[r] + ys[r + 1]) / 2; foreach (var v in vs) if (v.Y0 <= y && v.Y1 >= y) { var i = Near(xs, v.X0, tol); if (i >= 0) vb[r, i] = true; } }
            for (int c = 0; c < C; c++) { double x = (xs[c] + xs[c + 1]) / 2; foreach (var h in hs) if (h.X0 <= x && h.X1 >= x) { var i = Near(ys, h.Y0, tol); if (i >= 0) hb[i, c] = true; } }
            var g = new Grid(R, C); var owner = new int[R, C];
            for (int r = 0; r < R; r++) for (int c = 0; c < C; c++) owner[r, c] = -1;
            var cells = new List<int[]>();
            for (int r = 0; r < R; r++)
                for (int c = 0; c < C; c++)
                {
                    if (owner[r, c] >= 0) continue;
                    int c1 = c; while (c1 + 1 < C && owner[r, c1 + 1] < 0 && !vb[r, c1 + 1]) c1++;
                    int r1 = r;
                    while (r1 + 1 < R && Enumerable.Range(c, c1 - c + 1).All(k => !hb[r1 + 1, k] && owner[r1 + 1, k] < 0)) r1++;
                    for (int a = r; a <= r1; a++) for (int b = c; b <= c1; b++) owner[a, b] = cells.Count;
                    cells.Add(new[] { r, c, r1, c1 });
                    if (r1 > r || c1 > c) g.Merges.Add(new[] { r, c, r1, c1 });
                }
            var inCell = new Dictionary<int, List<Tx>>();
            foreach (var t in texts)
            {
                int r = ys.FindLastIndex(y => y >= t.Cy), c = xs.FindLastIndex(x => x <= t.Cx);
                if (r < 0 || c < 0 || r >= R || c >= C) { outside++; continue; }
                if (!inCell.TryGetValue(owner[r, c], out var l)) inCell[owner[r, c]] = l = new List<Tx>();
                l.Add(t);
            }
            foreach (var kv in inCell)
            {
                var rows = new List<List<Tx>>();
                foreach (var t in kv.Value.OrderByDescending(t => t.Cy))
                {
                    var last = rows.LastOrDefault();
                    if (last != null && Math.Abs(last[0].Cy - t.Cy) < Math.Max(last[0].H, t.H) * 0.5) last.Add(t); else rows.Add(new List<Tx> { t });
                }
                var m = cells[kv.Key];
                g.T[m[0], m[1]] = Norm(string.Join("\n", rows.Select(l => string.Join(" ", l.OrderBy(t => t.X0).Select(t => t.S)))));
            }
            return g;
        }

        static int Near(List<double> v, double x, double tol)
        {
            for (int i = 0; i < v.Count; i++) if (Math.Abs(v[i] - x) <= tol * 1.5) return i;
            return -1;
        }
    }
}
