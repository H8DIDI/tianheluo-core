// 天河落 · 二维码和条形码的编码。按 ISO/IEC 18004（QR）和 Code 128 的公开规则自己写的，不联网。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Thl.Acad.QrCad
{
    public static class QrRules
    {
        // 每种容错级别（L M Q H）在版本 1 到 40 下，每块的纠错码字数和块数
        static readonly int[][] EccLen =
        {
            new[] { 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            new[] { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28 },
            new[] { 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
            new[] { 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30 },
        };
        static readonly int[][] Blocks =
        {
            new[] { 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25 },
            new[] { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49 },
            new[] { 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68 },
            new[] { 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81 },
        };
        static readonly int[] LevelBits = { 1, 0, 3, 2 };

        /// <summary>版本 v 除去定位、校正、格式信息以后能放数据的模块数。</summary>
        static int Raw(int v) { int r = (16 * v + 128) * v + 64; if (v >= 2) { int n = v / 7 + 2; r -= (25 * n - 10) * n - 55; if (v >= 7) r -= 36; } return r; }
        static int DataLen(int v, int e) => Raw(v) / 8 - EccLen[e][v - 1] * Blocks[e][v - 1];

        /// <summary>返回模块矩阵 [行, 列]，true 是黑。level：0 到 3 对应容错 L、M、Q、H。</summary>
        public static bool[,] Encode(string text, int level = 1)
        {
            if (string.IsNullOrEmpty(text)) throw new ToolMsg("二维码内容是空的。"); var d = Encoding.UTF8.GetBytes(text);
            int v = Enumerable.Range(1, 40).FirstOrDefault(i => 4 + (i < 10 ? 8 : 16) + d.Length * 8 <= DataLen(i, level) * 8); if (v == 0) throw new ToolMsg($"内容太长（{d.Length} 字节），一个二维码放不下。");
            var bits = new List<bool>(); void Put(int x, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((x >> i & 1) == 1); }
            Put(4, 4); Put(d.Length, v < 10 ? 8 : 16); foreach (var b in d) Put(b, 8);
            int cap = DataLen(v, level) * 8; Put(0, Math.Min(4, cap - bits.Count)); Put(0, (8 - bits.Count % 8) % 8); for (int p = 0xEC; bits.Count < cap; p ^= 0xEC ^ 0x11) Put(p, 8);
            var data = new byte[bits.Count / 8]; for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i >> 3] |= (byte)(1 << 7 - (i & 7));

            int n1 = v * 4 + 17; var m = new bool[n1, n1]; var fix = new bool[n1, n1]; void Set(int r, int c, bool b) { m[r, c] = b; fix[r, c] = true; }
            for (int i = 0; i < n1; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
            foreach (var (r, c) in new[] { (3, 3), (3, n1 - 4), (n1 - 4, 3) }) for (int i = -4; i <= 4; i++) for (int j = -4; j <= 4; j++) { int k = Math.Max(Math.Abs(i), Math.Abs(j)), y = r + i, x = c + j; if (y >= 0 && y < n1 && x >= 0 && x < n1) Set(y, x, k != 2 && k != 4); }
            var al = Align(v); foreach (var r in al) foreach (var c in al) { if (r == 6 && c == 6 || r == 6 && c == n1 - 7 || r == n1 - 7 && c == 6) continue; for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++) Set(r + i, c + j, Math.Max(Math.Abs(i), Math.Abs(j)) != 1); }
            void Format(int mask)
            {
                int x = LevelBits[level] << 3 | mask, q = x; for (int i = 0; i < 10; i++) q = q << 1 ^ (q >> 9) * 0x537; int f = (x << 10 | q) ^ 0x5412; bool B(int i) => (f >> i & 1) == 1;
                for (int i = 0; i <= 5; i++) Set(i, 8, B(i)); Set(7, 8, B(6)); Set(8, 8, B(7)); Set(8, 7, B(8)); for (int i = 9; i < 15; i++) Set(8, 14 - i, B(i));
                for (int i = 0; i < 8; i++) Set(8, n1 - 1 - i, B(i)); for (int i = 8; i < 15; i++) Set(n1 - 15 + i, 8, B(i)); Set(n1 - 8, 8, true);
            }
            Format(0); if (v >= 7) { int q = v; for (int i = 0; i < 12; i++) q = q << 1 ^ (q >> 11) * 0x1F25; int f = v << 12 | q; for (int i = 0; i < 18; i++) { bool b = (f >> i & 1) == 1; int a = n1 - 11 + i % 3, z = i / 3; Set(z, a, b); Set(a, z, b); } }

            var all = Ecc(data, v, level); int k0 = 0;
            for (int right = n1 - 1; right >= 1; right -= 2) { if (right == 6) right = 5; for (int s = 0; s < n1; s++) for (int j = 0; j < 2; j++) { int x = right - j, y = (right + 1 & 2) == 0 ? n1 - 1 - s : s; if (!fix[y, x] && k0 < all.Length * 8) { m[y, x] = (all[k0 >> 3] >> 7 - (k0 & 7) & 1) == 1; k0++; } } }

            int best = 0, low = int.MaxValue; for (int i = 0; i < 8; i++) { Mask(m, fix, i); Format(i); int p = Penalty(m); if (p < low) { low = p; best = i; } Mask(m, fix, i); }
            Mask(m, fix, best); Format(best); return m;
        }
        static List<int> Align(int v) { var r = new List<int>(); if (v == 1) return r; int n = v / 7 + 2, step = v == 32 ? 26 : (v * 4 + n * 2 + 1) / (n * 2 - 2) * 2; r.Add(6); for (int i = 0, p = v * 4 + 10; i < n - 1; i++, p -= step) r.Insert(1, p); return r; }
        static void Mask(bool[,] m, bool[,] fix, int k)
        {
            int n = m.GetLength(0); for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                if (fix[y, x]) continue; bool f; switch (k) { case 0: f = (x + y) % 2 == 0; break; case 1: f = y % 2 == 0; break; case 2: f = x % 3 == 0; break; case 3: f = (x + y) % 3 == 0; break; case 4: f = (x / 3 + y / 2) % 2 == 0; break; case 5: f = x * y % 2 + x * y % 3 == 0; break; case 6: f = (x * y % 2 + x * y % 3) % 2 == 0; break; default: f = ((x + y) % 2 + x * y % 3) % 2 == 0; break; }
                m[y, x] ^= f;
            }
        }
        static int Penalty(bool[,] m)
        {
            int n = m.GetLength(0), p = 0, dark = 0;
            for (int d = 0; d < 2; d++) for (int i = 0; i < n; i++)
            {
                bool G(int j) => d == 0 ? m[i, j] : m[j, i]; int run = 1; for (int j = 1; j <= n; j++) if (j < n && G(j) == G(j - 1)) run++; else { if (run >= 5) p += run - 2; run = 1; }
                for (int j = 0; j + 7 <= n; j++) { bool k = G(j) && !G(j + 1) && G(j + 2) && G(j + 3) && G(j + 4) && !G(j + 5) && G(j + 6); if (!k) continue; bool W(int a, int b) { for (int q = a; q < b; q++) if (q >= 0 && q < n && G(q)) return false; return true; } if (W(j - 4, j) || W(j + 7, j + 11)) p += 40; }
            }
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { if (m[y, x]) dark++; if (y + 1 < n && x + 1 < n && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3; }
            return p + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
        }

        // ---- 里德-所罗门纠错（GF(256)，0x11D）
        static byte Mul(int a, int b) { int z = 0; for (int i = 7; i >= 0; i--) { z = z << 1 ^ (z >> 7) * 0x11D; z ^= (b >> i & 1) * a; } return (byte)z; }
        static byte[] Ecc(byte[] data, int v, int e)
        {
            int nb = Blocks[e][v - 1], el = EccLen[e][v - 1], raw = Raw(v) / 8, sh = nb - raw % nb, sl = raw / nb;
            var gen = new byte[el]; gen[el - 1] = 1; int root = 1; for (int i = 0; i < el; i++) { for (int j = 0; j < el; j++) { gen[j] = Mul(gen[j], root); if (j + 1 < el) gen[j] ^= gen[j + 1]; } root = Mul(root, 2); }
            var ds = new List<byte[]>(); var es = new List<byte[]>(); int k = 0; for (int i = 0; i < nb; i++) { int len = sl - el + (i < sh ? 0 : 1); var d = data.Skip(k).Take(len).ToArray(); k += len; var r = new byte[el]; foreach (var b in d) { byte f = (byte)(b ^ r[0]); Array.Copy(r, 1, r, 0, el - 1); r[el - 1] = 0; for (int j = 0; j < el; j++) r[j] ^= Mul(gen[j], f); } ds.Add(d); es.Add(r); }
            var o = new List<byte>(raw); for (int i = 0; i <= sl - el; i++) foreach (var d in ds) if (i < d.Length) o.Add(d[i]); for (int i = 0; i < el; i++) foreach (var r in es) o.Add(r[i]); return o.ToArray();
        }

        // ---- Code 128
        const string C128 = "212222222122222221121223121322131222122213122312132212221213221312231212112232122132122231113222123122123221223211221132221231213212223112312131311222321122321221312212322112322211212123212321232121111323131123131321112313132113132311211313231113231311112133112331132131113123113321133121313121211331231131213113213311213131311123311321331121312113312311332111314111221411431111111224111422121124121421141122141221112214112412122114122411142112142211241211221114413111241112134111111242121142121241114212124112124211411212421112421211212141214121412121111143111341131141114113114311411113411311113141114131311141411131211412211214211232";
        /// <summary>条码各条的宽度，黑白交替，从黑开始。</summary>
        public static List<int> Bar128(string s)
        {
            if (string.IsNullOrEmpty(s)) throw new ToolMsg("条形码内容是空的。"); if (s.Any(c => c < 32 || c > 126)) throw new ToolMsg($"条形码只能放英文、数字和常用符号，「{s}」不行。中文请用二维码。");
            var v = new List<int>(); bool allNum = s.Length % 2 == 0 && s.All(char.IsDigit); if (allNum) { v.Add(105); for (int i = 0; i < s.Length; i += 2) v.Add(int.Parse(s.Substring(i, 2))); } else { v.Add(104); v.AddRange(s.Select(c => c - 32)); }
            v.Add((v[0] + v.Skip(1).Select((x, i) => x * (i + 1)).Sum()) % 103); return v.SelectMany(x => C128.Substring(x * 6, 6)).Concat("2331112").Select(c => c - '0').ToList();
        }

        // ---- 画
        /// <summary>同一行连着的黑格并成一条，图形少很多。x、y 是左下角。</summary>
        public static void DrawQr(Sketch s, string text, int level, double x, double y, double size)
        {
            var m = Encode(text, level); int n = m.GetLength(0); double k = size / n; for (int r = 0; r < n; r++) for (int c = 0; c < n;) { if (!m[r, c]) { c++; continue; } int e = c; while (e < n && m[r, e]) e++; Box(s, x + c * k, y + (n - 1 - r) * k, (e - c) * k, k); c = e; }
        }
        public static double DrawBar(Sketch s, string text, double x, double y, double unit, double h) { bool on = true; double x0 = x; foreach (var w in Bar128(text)) { if (on) Box(s, x, y, w * unit, h); x += w * unit; on = !on; } return x - x0; }
        static void Box(Sketch s, double x, double y, double w, double h) => s.Poly(new[] { new Pt(x, y + h / 2), new Pt(x + w, y + h / 2) }, false, h);      // 一条带宽度的线，比填充轻
        /// <summary>模板里的 {名字} 换成值；没有的留空并记下来。</summary>
        public static string Fill(string t, IDictionary<string, string> v, ISet<string> miss = null) => System.Text.RegularExpressions.Regex.Replace(t.Replace("\\n", "\n"), @"\{([^{}]+)\}", q => { if (v.TryGetValue(q.Groups[1].Value.Trim(), out var x)) return x; miss?.Add(q.Groups[1].Value); return ""; });
    }
}
