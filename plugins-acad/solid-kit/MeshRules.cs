// 天河落 · 三维实体工具的纯计算：读写 STL、网格体积。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Thl.Acad.SolidKit
{
    public static class MeshRules
    {
        /// <summary>读 STL（文本、二进制都行），相同的点并成一个。返回点和每三个一组的面。</summary>
        public static (List<Pt3> P, List<int> T) ReadStl(byte[] b)
        {
            var p = new List<Pt3>(); var t = new List<int>(); var at = new Dictionary<(double, double, double), int>(); int Put(double x, double y, double z) { var k = (x, y, z); if (!at.TryGetValue(k, out int i)) { at[k] = i = p.Count; p.Add(new Pt3(x, y, z)); } return i; }
            void Tri(int a, int c, int d) { if (a != c && c != d && a != d) { t.Add(a); t.Add(c); t.Add(d); } }
            if (b.Length >= 84 && 84 + 50L * BitConverter.ToUInt32(b, 80) == b.Length) { int n = (int)BitConverter.ToUInt32(b, 80); for (int i = 0; i < n; i++) { int o = 84 + i * 50 + 12; var q = new int[3]; for (int k = 0; k < 3; k++) q[k] = Put(BitConverter.ToSingle(b, o + k * 12), BitConverter.ToSingle(b, o + k * 12 + 4), BitConverter.ToSingle(b, o + k * 12 + 8)); Tri(q[0], q[1], q[2]); } }
            else { var v = new List<int>(); foreach (var l in Encoding.ASCII.GetString(b).Split('\n')) { var w = l.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length == 4 && w[0].Equals("vertex", StringComparison.OrdinalIgnoreCase)) { v.Add(Put(double.Parse(w[1], CultureInfo.InvariantCulture), double.Parse(w[2], CultureInfo.InvariantCulture), double.Parse(w[3], CultureInfo.InvariantCulture))); if (v.Count == 3) { Tri(v[0], v[1], v[2]); v.Clear(); } } } }
            if (t.Count == 0) throw new ToolMsg("这个文件里没有读到三角面，确认一下是不是 STL。"); return (p, t);
        }
        /// <summary>封闭网格的体积和表面积。</summary>
        public static (double V, double A) Measure(IList<Pt3> p, IList<int> t) { double v = 0, a = 0; for (int i = 0; i < t.Count; i += 3) { Pt3 x = p[t[i]], y = p[t[i + 1]], z = p[t[i + 2]]; v += (x.X * (y.Y * z.Z - z.Y * y.Z) - x.Y * (y.X * z.Z - z.X * y.Z) + x.Z * (y.X * z.Y - z.X * y.Y)) / 6; double ux = y.X - x.X, uy = y.Y - x.Y, uz = y.Z - x.Z, wx = z.X - x.X, wy = z.Y - x.Y, wz = z.Z - x.Z; a += Math.Sqrt(Math.Pow(uy * wz - uz * wy, 2) + Math.Pow(uz * wx - ux * wz, 2) + Math.Pow(ux * wy - uy * wx, 2)) / 2; } return (Math.Abs(v), a); }
        /// <summary>从 a 到 b 每隔 s 一刀；两头缩进一点点，免得正好切在面上切不出来。</summary>
        public static List<double> Cuts(double a, double b, double s, bool round) { var r = new List<double>(); if (s <= 0 || b <= a) return r; double e = (b - a) * 1e-6, z = round ? Math.Ceiling((a + e) / s) * s : a; if ((b - z) / s > 5000) throw new ToolMsg("切的太多了，间隔调大一点。"); for (int i = 0; ; i++) { double q = z + i * s; if (q > b + e) break; r.Add(Math.Max(a + e, Math.Min(b - e, q))); } return r; }
    }
}
