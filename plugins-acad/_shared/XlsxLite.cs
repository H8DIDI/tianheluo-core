// 天河落 AutoCAD 插件共用：不装 Excel 读写 .xlsx / .xlsm / .csv。不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
//   读：按单元格的数字格式还原成 Excel 里看到的文字；合并单元格、列宽一起读；Excel 正开着的文件也能读（最后一次保存的内容）。
//   改：只改指定单元格的值，格式、公式、其它工作表原样保留；公式格和「表格」标题行不改，报告给调用方。
//   写：新建一个简单工作簿。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Thl.Acad
{
    public class XCell { public string Text = ""; public double? Num; public bool Formula; public string Format = ""; }

    public class XSheet
    {
        public string Name = "", Part = "";
        public readonly Dictionary<long, XCell> Cells = new Dictionary<long, XCell>();
        public readonly List<int[]> Merges = new List<int[]>();            // r0,c0,r1,c1（从 0 起，含两端）
        public readonly Dictionary<int, double> ColW = new Dictionary<int, double>();
        public int Rows, Cols;                                              // 有内容的行列数
        static long K(int r, int c) => ((long)r << 20) | (uint)c;
        public void Put(int r, int c, XCell x) { Cells[K(r, c)] = x; if (x.Text.Length > 0) { Rows = Math.Max(Rows, r + 1); Cols = Math.Max(Cols, c + 1); } }
        public XCell At(int r, int c) => Cells.TryGetValue(K(r, c), out var x) ? x : null;
        public string this[int r, int c] => At(r, c)?.Text ?? "";
    }

    public class XBook
    {
        public readonly List<XSheet> Sheets = new List<XSheet>();
        public XSheet Sheet(string name) => Sheets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public static class XlsxLite
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";

        // ---------------------------------------------------------------- 地址
        public static string ColName(int c) { var s = ""; for (c++; c > 0; c = (c - 1) / 26) s = (char)('A' + (c - 1) % 26) + s; return s; }
        public static string Addr(int r, int c) => ColName(c) + (r + 1).ToString(IC);

        public static bool ParseAddr(string s, out int r, out int c)
        {
            r = c = 0;
            var m = Regex.Match((s ?? "").Trim().ToUpperInvariant(), @"^\$?([A-Z]{1,3})\$?(\d{1,7})$");
            if (!m.Success) return false;
            foreach (var ch in m.Groups[1].Value) c = c * 26 + (ch - 'A' + 1);
            c--; r = int.Parse(m.Groups[2].Value, IC) - 1;
            return r >= 0;
        }

        /// <summary>「A1:F20」→ r0,c0,r1,c1。空串返回 null（表示整张表有内容的部分）；写错了抛异常。</summary>
        public static int[] ParseRange(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return null;
            var p = s.Split(':', '：');
            if (p.Length <= 2 && ParseAddr(p[0], out var r0, out var c0))
            {
                if (p.Length == 1) return new[] { r0, c0, r0, c0 };
                if (ParseAddr(p[1], out var r1, out var c1)) return new[] { Math.Min(r0, r1), Math.Min(c0, c1), Math.Max(r0, r1), Math.Max(c0, c1) };
            }
            throw new FormatException("范围要写成 A1:F20 这样。");
        }

        // ---------------------------------------------------------------- 读
        public static XBook Read(string path)
        {
            var ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (ext == ".csv" || ext == ".txt") return ReadCsv(path);
            if (ext == ".xls" || ext == ".et") throw new InvalidOperationException("老格式 " + ext + " 读不了，请在 Excel 或 WPS 里另存为 .xlsx。");
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var z = Open(fs))
            {
                var book = new XBook();
                var wb = Xml(z, "xl/workbook.xml") ?? throw new InvalidOperationException("这个文件不是 Excel 工作簿。");
                bool d1904 = Bool((string)wb.Root.Element(M + "workbookPr")?.Attribute("date1904"));
                var sst = Xml(z, "xl/sharedStrings.xml")?.Root.Elements(M + "si").Select(RichText).ToArray() ?? new string[0];
                var fmts = Formats(z);
                foreach (var (name, part) in SheetParts(z, wb))
                {
                    var x = Xml(z, part);
                    if (x == null || x.Root.Name != M + "worksheet") continue;    // 图表工作表跳过
                    var sh = new XSheet { Name = name, Part = part };
                    foreach (var col in x.Root.Elements(M + "cols").Elements(M + "col"))
                    {
                        int a = Int(col, "min"), b = Math.Min(Int(col, "max"), a + 500);
                        if (Bool((string)col.Attribute("hidden"))) { for (int i = a; i <= b; i++) sh.ColW[i - 1] = 0; continue; }
                        if (double.TryParse((string)col.Attribute("width"), NumberStyles.Float, IC, out var w)) for (int i = a; i <= b; i++) sh.ColW[i - 1] = w;
                    }
                    int nr = -1;
                    foreach (var row in x.Root.Elements(M + "sheetData").Elements(M + "row"))
                    {
                        nr = row.Attribute("r") != null ? Int(row, "r") - 1 : nr + 1;
                        int nc = -1;
                        foreach (var c in row.Elements(M + "c"))
                        {
                            if (ParseAddr((string)c.Attribute("r"), out _, out var cc)) nc = cc; else nc++;
                            sh.Put(nr, nc, Cell(c, sst, fmts, d1904));
                        }
                    }
                    foreach (var mc in x.Root.Elements(M + "mergeCells").Elements(M + "mergeCell"))
                    {
                        try { var g = ParseRange((string)mc.Attribute("ref")); if (g != null) sh.Merges.Add(g); } catch (FormatException) { }
                    }
                    book.Sheets.Add(sh);
                }
                return book;
            }
        }

        static ZipArchive Open(Stream fs)
        {
            try { return new ZipArchive(fs, ZipArchiveMode.Read); }
            catch (InvalidDataException) { throw new InvalidOperationException("文件打不开：可能不是 .xlsx，或者加了密码。"); }
        }

        static bool Bool(string s) => s == "1" || s == "true";
        static int Int(XElement e, string a) => int.TryParse((string)e.Attribute(a), NumberStyles.Integer, IC, out var v) ? v : 0;

        static XDocument Xml(ZipArchive z, string part)
        {
            var e = z.GetEntry(part) ?? z.Entries.FirstOrDefault(x => string.Equals(x.FullName.Replace('\\', '/'), part, StringComparison.OrdinalIgnoreCase));
            if (e == null) return null;
            using (var s = e.Open()) return XDocument.Load(s, LoadOptions.PreserveWhitespace);
        }

        static string RelPart(string baseDir, string target)
        {
            if (target.StartsWith("/")) return target.Substring(1);
            var parts = (baseDir + "/" + target).Split('/').ToList();
            for (int i = 0; i < parts.Count;) if (parts[i] == ".." && i > 0) { parts.RemoveAt(i); parts.RemoveAt(--i); } else if (parts[i] == "." || parts[i] == "") parts.RemoveAt(i); else i++;
            return string.Join("/", parts);
        }

        static IEnumerable<(string name, string part)> SheetParts(ZipArchive z, XDocument wb)
        {
            var rel = Xml(z, "xl/_rels/workbook.xml.rels")?.Root.Elements(P + "Relationship").ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target")) ?? new Dictionary<string, string>();
            foreach (var s in wb.Root.Elements(M + "sheets").Elements(M + "sheet"))
                if (rel.TryGetValue((string)s.Attribute(R + "id") ?? "", out var t)) yield return ((string)s.Attribute("name"), RelPart("xl", t));
        }

        static string RichText(XElement si) => string.Concat(si.Elements().Where(e => e.Name == M + "t" || e.Name == M + "r").Select(e => e.Name == M + "t" ? e.Value : string.Concat(e.Elements(M + "t").Select(t => t.Value))));

        static List<string> Formats(ZipArchive z)
        {
            var x = Xml(z, "xl/styles.xml");
            var res = new List<string>();
            if (x == null) return res;
            var custom = new Dictionary<int, string>();
            foreach (var n in x.Root.Elements(M + "numFmts").Elements(M + "numFmt")) custom[Int(n, "numFmtId")] = (string)n.Attribute("formatCode") ?? "";
            foreach (var xf in x.Root.Elements(M + "cellXfs").Elements(M + "xf"))
            {
                var id = Int(xf, "numFmtId");
                res.Add(custom.TryGetValue(id, out var f) ? f : Builtin(id));
            }
            return res;
        }

        static string Builtin(int id)
        {
            switch (id)
            {
                case 1: return "0"; case 2: return "0.00"; case 3: return "#,##0"; case 4: return "#,##0.00"; case 9: return "0%"; case 10: return "0.00%"; case 11: return "0.00E+00";
                case 14: return "yyyy/m/d"; case 15: return "d-mmm-yy"; case 16: return "d-mmm"; case 17: return "mmm-yy"; case 18: return "h:mm AM/PM"; case 19: return "h:mm:ss AM/PM"; case 20: return "h:mm"; case 21: return "h:mm:ss";
                case 22: return "yyyy/m/d h:mm"; case 27: case 36: case 50: case 52: case 57: return "yyyy年m月"; case 28: case 29: case 51: case 53: case 54: case 58: return "m月d日";
                case 30: return "m-d-yy"; case 31: return "yyyy年m月d日"; case 32: return "h时mm分"; case 33: return "h时mm分ss秒"; case 37: case 38: return "#,##0"; case 39: case 40: return "#,##0.00"; case 45: return "mm:ss"; case 46: return "[h]:mm:ss"; case 48: return "##0.0E+0"; case 49: return "@";
                default: return "";
            }
        }

        static XCell Cell(XElement c, string[] sst, List<string> fmts, bool d1904)
        {
            var t = (string)c.Attribute("t") ?? "n"; var v = c.Element(M + "v")?.Value ?? "";
            var x = new XCell { Formula = c.Element(M + "f") != null };
            int s = Int(c, "s");
            x.Format = s < fmts.Count ? fmts[s] : "";
            if (t == "s") x.Text = int.TryParse(v, NumberStyles.Integer, IC, out var i) && i >= 0 && i < sst.Length ? sst[i] : "";
            else if (t == "inlineStr") x.Text = c.Element(M + "is") is XElement e ? RichText(e) : "";
            else if (t == "b") x.Text = v == "1" ? "TRUE" : "FALSE";
            else if (t == "n" && double.TryParse(v, NumberStyles.Float, IC, out var d)) { x.Num = d; x.Text = Format(d, x.Format, d1904); }
            else x.Text = v;      // str（公式的文字结果）、e（错误值）、d（ISO 日期）
            x.Text = x.Text.Replace("\r\n", "\n").Replace("_x000D_", "");
            return x;
        }

        // ---------------------------------------------------------------- 数字格式
        public static string Format(double v, string code, bool d1904 = false)
        {
            if (string.IsNullOrEmpty(code) || code.Equals("General", StringComparison.OrdinalIgnoreCase) || code == "@") return General(v);
            var secs = SplitSections(code);
            var sec = secs[0]; bool neg = false;
            if (secs.Count > 1 && v < 0) { sec = secs[1]; neg = true; }
            else if (secs.Count > 2 && v == 0) sec = secs[2];
            if (IsDate(sec)) { try { return Date(v, sec, d1904); } catch { return General(v); } }
            var sb = new StringBuilder(); bool digit = false;
            // 转成 .NET 的自定义数字格式：字面文字加引号，颜色、对齐占位去掉
            for (int i = 0; i < sec.Length; i++)
            {
                var ch = sec[i];
                if (ch == '"') { int j = sec.IndexOf('"', i + 1); if (j < 0) j = sec.Length; sb.Append(Lit(sec.Substring(i + 1, Math.Max(0, j - i - 1)))); i = j; }
                else if (ch == '\\') { if (++i < sec.Length) sb.Append(Lit(sec[i].ToString())); }
                else if (ch == '_' || ch == '*') i++;
                else if (ch == '[')
                {
                    int j = sec.IndexOf(']', i); if (j < 0) break;
                    var cur = Regex.Match(sec.Substring(i, j - i + 1), @"^\[\$([^\-\]]+)"); if (cur.Success) sb.Append(Lit(cur.Groups[1].Value));
                    i = j;
                }
                else if (ch == '0' || ch == '#') { digit = true; sb.Append(ch); }
                else if (ch == '?') { digit = true; sb.Append('#'); }
                else if (ch == '/' && digit) return General(v);      // 分数格式
                else if (ch == '.' || ch == ',' || ch == '%') sb.Append(ch);
                else if ((ch == 'E' || ch == 'e') && i + 1 < sec.Length && (sec[i + 1] == '+' || sec[i + 1] == '-')) { sb.Append('E').Append(sec[++i]); }
                else if (sec.Substring(i).StartsWith("General", StringComparison.OrdinalIgnoreCase)) return (sb.Length > 0 ? sb.ToString().Replace("\"", "") : "") + General(neg ? -v : v);
                else sb.Append(Lit(ch.ToString()));
            }
            var f = sb.ToString();
            if (!digit) return f.Replace("\"", "");      // 比如第三段写成 "-"
            var r = (neg ? Math.Abs(v) : v).ToString(f, IC);
            // -0.00 这种
            return Regex.IsMatch(r, @"^-[0.,]*%?$") ? r.Substring(1) : r;
        }

        static string Lit(string s) => s.Length == 0 ? "" : s.Contains("\"") ? "'" + s + "'" : "\"" + s + "\"";

        static List<string> SplitSections(string code)
        {
            var res = new List<string>(); var sb = new StringBuilder(); bool q = false;
            for (int i = 0; i < code.Length; i++)
            {
                if (code[i] == '"') q = !q;
                if (code[i] == '\\' && !q && i + 1 < code.Length) { sb.Append(code[i]).Append(code[++i]); continue; }
                if (code[i] == ';' && !q) { res.Add(sb.ToString()); sb.Clear(); } else sb.Append(code[i]);
            }
            res.Add(sb.ToString());
            return res;
        }

        public static string General(double v)
        {
            if (v == Math.Floor(v) && Math.Abs(v) < 1e15) return v.ToString("0", IC);
            var s = v.ToString("G11", IC);          // Excel 常规格式最多显示 11 位
            return s.Contains("E") && Math.Abs(v) > 1e-9 && Math.Abs(v) < 1 ? v.ToString("0.##########", IC) : s;
        }

        static bool IsDate(string f)
        {
            var s = Regex.Replace(f, "\"[^\"]*\"|\\\\.|\\[(?!h|m|s)[^\\]]*\\]|_.|\\*.", "", RegexOptions.IgnoreCase);
            return Regex.IsMatch(s, @"[ymdhs]", RegexOptions.IgnoreCase) && !Regex.IsMatch(s, "General", RegexOptions.IgnoreCase) && !Regex.IsMatch(s, @"[0#]");
        }

        static string Date(double v, string f, bool d1904)
        {
            var t = d1904 ? new DateTime(1904, 1, 1).AddDays(v) : new DateTime(1899, 12, 30).AddDays(v < 60 ? v + 1 : v);
            t = new DateTime((t.Ticks + 5000000) / 10000000 * 10000000);       // 四舍五入到秒
            bool pm = Regex.IsMatch(f, "AM/PM|A/P|上午/下午", RegexOptions.IgnoreCase), hour = false;
            var sb = new StringBuilder();
            for (int i = 0; i < f.Length;)
            {
                var ch = char.ToLowerInvariant(f[i]);
                if (ch == '"') { int j = f.IndexOf('"', i + 1); if (j < 0) j = f.Length; sb.Append(f, i + 1, Math.Max(0, j - i - 1)); i = j + 1; continue; }
                if (ch == '\\') { if (i + 1 < f.Length) sb.Append(f[i + 1]); i += 2; continue; }
                if (ch == '_' || ch == '*') { i += 2; continue; }
                if (ch == '[')
                {
                    int j = f.IndexOf(']', i); if (j < 0) break;
                    if (char.ToLowerInvariant(f[i + 1]) == 'h') { sb.Append(Math.Floor(v * 24 + 1e-9).ToString("0", IC)); hour = true; }
                    i = j + 1; continue;
                }
                var ap = Regex.Match(f.Substring(i), "^(AM/PM|A/P|上午/下午)", RegexOptions.IgnoreCase);
                if (ap.Success) { sb.Append(ap.Value.StartsWith("上") ? (t.Hour < 12 ? "上午" : "下午") : (t.Hour < 12 ? "AM" : "PM")); i += ap.Length; continue; }
                if ("ymdhs".IndexOf(ch) < 0) { sb.Append(f[i++]); continue; }
                int n = 1; while (i + n < f.Length && char.ToLowerInvariant(f[i + n]) == ch) n++;
                string rest = Regex.Replace(f.Substring(i + n), "\"[^\"]*\"|\\\\.", "");
                if (ch == 'y') sb.Append(n <= 2 ? t.ToString("yy", IC) : t.ToString("yyyy", IC));
                else if (ch == 'd') sb.Append(n == 1 ? t.Day.ToString(IC) : n == 2 ? t.ToString("dd", IC) : t.ToString(n == 3 ? "ddd" : "dddd", IC));
                else if (ch == 'h') { int h = pm ? (t.Hour + 11) % 12 + 1 : t.Hour; sb.Append(n == 1 ? h.ToString(IC) : h.ToString("00", IC)); hour = true; }
                else if (ch == 's') sb.Append(n == 1 ? t.Second.ToString(IC) : t.ToString("ss", IC));
                else if (hour || Regex.IsMatch(rest, @"^[^ymdh]*s", RegexOptions.IgnoreCase)) { sb.Append(n == 1 ? t.Minute.ToString(IC) : t.ToString("mm", IC)); hour = false; }
                else sb.Append(n == 1 ? t.Month.ToString(IC) : n == 2 ? t.ToString("MM", IC) : t.ToString(n == 3 ? "MMM" : "MMMM", IC));
                i += n;
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- CSV
        static XBook ReadCsv(string path)
        {
            byte[] b;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var ms = new MemoryStream()) { fs.CopyTo(ms); b = ms.ToArray(); }
            string s;
            if (b.Length > 2 && b[0] == 0xFF && b[1] == 0xFE) s = Encoding.Unicode.GetString(b, 2, b.Length - 2);
            else
            {
                try { s = new UTF8Encoding(false, true).GetString(b); }
                catch (DecoderFallbackException)
                {
#if NET8_0_OR_GREATER
                    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
                    s = Encoding.GetEncoding(54936).GetString(b);      // Excel 直接另存的 CSV 是 GB 编码
                }
            }
            s = s.TrimStart('\uFEFF');
            var first = s.Split('\n')[0];
            char sep = first.Contains('\t') ? '\t' : first.Contains(',') ? ',' : first.Contains(';') ? ';' : first.Contains('，') ? '，' : Regex.IsMatch(first.Trim(), @"\S\s+\S") ? ' ' : ',';
            var sh = new XSheet { Name = Path.GetFileNameWithoutExtension(path) };
            int r = 0, c = 0; var cur = new StringBuilder(); bool q = false;
            void End() { var t = cur.ToString().Trim(); sh.Put(r, c, new XCell { Text = t, Num = double.TryParse(t, NumberStyles.Float, IC, out var d) ? d : (double?)null }); cur.Clear(); c++; }
            for (int i = 0; i < s.Length; i++)
            {
                var ch = s[i];
                if (q) { if (ch == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { cur.Append('"'); i++; } else q = false; } else cur.Append(ch); }
                else if (ch == '"' && cur.Length == 0) q = true;
                else if (ch == sep) { if (sep == ' ') { while (i + 1 < s.Length && s[i + 1] == ' ') i++; if (cur.Length == 0) continue; } End(); }
                else if (ch == '\n') { End(); r++; c = 0; }
                else if (ch != '\r') cur.Append(ch);
            }
            if (cur.Length > 0 || c > 0) End();
            var bk = new XBook(); bk.Sheets.Add(sh);
            return bk;
        }

        // ---------------------------------------------------------------- 改
        public class Edit { public int R, C; public string Text; }

        /// <summary>在副本上改单元格：读 src，写 dst（两个不能是同一个文件）。返回没改的格子和原因。</summary>
        public static List<(Edit edit, string why)> Patch(string src, string dst, string sheet, IEnumerable<Edit> edits)
        {
            var skipped = new List<(Edit, string)>();
            using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var z = Open(fs))
            {
                var wb = Xml(z, "xl/workbook.xml");
                var part = SheetParts(z, wb).Where(s => string.Equals(s.name, sheet, StringComparison.OrdinalIgnoreCase)).Select(s => s.part).FirstOrDefault()
                           ?? throw new InvalidOperationException("Excel 里没有工作表「" + sheet + "」。");
                bool d1904 = Bool((string)wb.Root.Element(M + "workbookPr")?.Attribute("date1904"));
                var x = Xml(z, part); var fmts = Formats(z); var heads = TableHeads(z, part);
                var merges = x.Root.Elements(M + "mergeCells").Elements(M + "mergeCell").Select(m => { try { return ParseRange((string)m.Attribute("ref")); } catch (FormatException) { return null; } }).Where(g => g != null).ToList();
                var data = x.Root.Element(M + "sheetData");
                var rows = new SortedDictionary<int, XElement>(); int nr = 0;
                foreach (var row in data.Elements(M + "row")) { nr = row.Attribute("r") != null ? Int(row, "r") : nr + 1; rows[nr] = row; }
                bool any = false;
                foreach (var g in edits.GroupBy(e => e.R).OrderBy(g => g.Key))
                {
                    rows.TryGetValue(g.Key + 1, out var row);
                    var cells = new SortedDictionary<int, XElement>(); int nc = -1;
                    if (row != null) foreach (var c in row.Elements(M + "c")) { if (ParseAddr((string)c.Attribute("r"), out _, out var cc)) nc = cc; else nc++; cells[nc] = c; }
                    foreach (var e in g)
                    {
                        if (heads.Any(h => e.R == h[0] && e.C >= h[1] && e.C <= h[3])) { skipped.Add((e, "是 Excel「表格」的标题")); continue; }
                        if (merges.Any(m => e.R >= m[0] && e.R <= m[2] && e.C >= m[1] && e.C <= m[3] && (e.R != m[0] || e.C != m[1]))) { skipped.Add((e, "在合并单元格里面")); continue; }
                        cells.TryGetValue(e.C, out var cell);
                        if (cell?.Element(M + "f") != null) { skipped.Add((e, "是公式")); continue; }
                        if (row == null)
                        {
                            row = new XElement(M + "row", new XAttribute("r", (g.Key + 1).ToString(IC)));
                            var next = rows.Where(k => k.Key > g.Key + 1).Select(k => k.Value).FirstOrDefault();
                            if (next != null) next.AddBeforeSelf(row); else data.Add(row);
                            rows[g.Key + 1] = row;
                        }
                        if (cell == null)
                        {
                            cell = new XElement(M + "c", new XAttribute("r", Addr(e.R, e.C)));
                            var next = cells.Where(k => k.Key > e.C).Select(k => k.Value).FirstOrDefault();
                            if (next != null) next.AddBeforeSelf(cell); else row.Add(cell);
                            cells[e.C] = cell;
                            row.Attribute("spans")?.Remove();
                        }
                        int s = Int(cell, "s"); var fmt = s < fmts.Count ? fmts[s] : "";
                        var oldType = (string)cell.Attribute("t") ?? "n"; bool wasText = oldType != "n" && cell.HasElements;
                        cell.Attribute("t")?.Remove(); cell.RemoveNodes();
                        any = true;
                        if (string.IsNullOrEmpty(e.Text)) continue;
                        if (!wasText && fmt != "@" && ToNumber(e.Text, fmt, d1904, out var d)) cell.Add(new XElement(M + "v", d.ToString("R", IC)));
                        else { cell.SetAttributeValue("t", "inlineStr"); cell.Add(new XElement(M + "is", new XElement(M + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Clean(e.Text)))); }
                    }
                }
                if (any) x.Root.Element(M + "dimension")?.Remove();     // 可有可无，留着旧的反而可能不对
                // 让 Excel 打开时重算，引用到改过的格子的公式才会更新
                var calc = wb.Root.Element(M + "calcPr");
                if (calc == null)
                {
                    calc = new XElement(M + "calcPr");
                    var after = new[] { "definedNames", "externalReferences", "functionGroups", "sheets" }.Select(n => wb.Root.Element(M + n)).First(e => e != null);
                    after.AddAfterSelf(calc);
                }
                calc.SetAttributeValue("fullCalcOnLoad", "1");
                using (var os = new FileStream(dst, FileMode.Create, FileAccess.ReadWrite))
                using (var o = new ZipArchive(os, ZipArchiveMode.Create))
                    foreach (var e in z.Entries)
                        using (var w = o.CreateEntry(e.FullName, CompressionLevel.Optimal).Open())
                        {
                            var n = e.FullName.Replace('\\', '/');
                            if (string.Equals(n, part, StringComparison.OrdinalIgnoreCase)) Save(x, w);
                            else if (string.Equals(n, "xl/workbook.xml", StringComparison.OrdinalIgnoreCase)) Save(wb, w);
                            else using (var r = e.Open()) r.CopyTo(w);
                        }
            }
            return skipped;
        }

        static void Save(XDocument x, Stream s)
        {
            using (var w = new StreamWriter(s, new UTF8Encoding(false))) x.Save(w, SaveOptions.DisableFormatting);
        }

        static string Clean(string s) => new string((s ?? "").Where(c => c >= 32 || c == '\n' || c == '\t').ToArray());

        static List<int[]> TableHeads(ZipArchive z, string part)
        {
            var i = part.LastIndexOf('/'); var dir = part.Substring(0, i);
            var rel = Xml(z, dir + "/_rels/" + part.Substring(i + 1) + ".rels");
            var res = new List<int[]>();
            if (rel == null) return res;
            foreach (var r in rel.Root.Elements(P + "Relationship").Where(r => ((string)r.Attribute("Type") ?? "").EndsWith("/table")))
            {
                var t = Xml(z, RelPart(dir, (string)r.Attribute("Target")));
                if (t == null || (string)t.Root.Attribute("headerRowCount") == "0") continue;
                try { res.Add(ParseRange((string)t.Root.Attribute("ref"))); } catch (FormatException) { }
            }
            return res;
        }

        /// <summary>图上的文字能不能按原单元格的格式存成数字：先按格式还原，再反过来核对显示一致才算。</summary>
        public static bool ToNumber(string text, string fmt, bool d1904, out double v)
        {
            v = 0;
            var s = text.Trim();
            if (s.Length == 0 || s.Length > 20) return false;
            bool date = !string.IsNullOrEmpty(fmt) && IsDate(SplitSections(fmt)[0]);
            if (date)
            {
                if (!DateTime.TryParse(s, CultureInfo.GetCultureInfo("zh-CN"), DateTimeStyles.None, out var t)) return false;
                v = (t - (d1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30))).TotalDays;
                return Format(v, fmt, d1904) == s;
            }
            // 001、+5 这类当文字
            if (Regex.IsMatch(s, @"^-?0\d") || s.StartsWith("+")) return false;
            bool pct = s.EndsWith("%");
            var n = pct ? s.Substring(0, s.Length - 1) : s;
            if (n.Contains(",") && !Regex.IsMatch(n, @"^-?\d{1,3}(,\d{3})+(\.\d+)?$")) return false;
            if (!Regex.IsMatch(n, @"^-?[\d,]*\.?\d+([eE][+-]?\d+)?$")) return false;
            if (!double.TryParse(n.Replace(",", ""), NumberStyles.Float, IC, out v)) return false;
            if (pct) v = Math.Round(v / 100, 12);
            if (pct && (fmt ?? "").IndexOf('%') < 0) return false;
            if (!pct && (fmt ?? "").IndexOf('%') >= 0) return false;
            return true;
        }

        // ---------------------------------------------------------------- 写新文件
        static string Esc(string s) => Clean(s).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        public class OutSheet { public string Name = "Sheet1"; public List<List<object>> Rows = new List<List<object>>(); public List<int[]> Merges = new List<int[]>(); public bool Header = true; }

        /// <summary>写一个新工作簿。double / int 写成数字，其余写成文字。path 已存在会被覆盖，调用方先换名。</summary>
        public static void Write(string path, params OutSheet[] sheets)
        {
            const string H = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>", NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", OR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var f = new Dictionary<string, string>();
            var ct = new StringBuilder(H + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            var wb = new StringBuilder(H + $"<workbook xmlns=\"{NS}\" xmlns:r=\"{OR}\"><sheets>"); var rel = new StringBuilder(H + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < sheets.Length; i++)
            {
                var sh = sheets[i];
                var name = Regex.Replace(sh.Name ?? "", @"[\[\]:*?/\\']", "_"); if (name.Length == 0) name = "Sheet"; if (name.Length > 28) name = name.Substring(0, 28);
                var nm = name; for (int k = 2; !used.Add(nm); k++) nm = name + k;
                ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                wb.Append($"<sheet name=\"{Esc(nm)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
                rel.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"{OR}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
                var sb = new StringBuilder(H + $"<worksheet xmlns=\"{NS}\">");
                if (sh.Header) sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
                int cols = sh.Rows.Count == 0 ? 0 : sh.Rows.Max(r => r.Count);
                if (cols > 0)
                {
                    sb.Append("<cols>");
                    for (int c = 0; c < cols; c++)
                    {
                        var w = sh.Rows.Take(400).Select(r => c < r.Count ? Width(Convert.ToString(r[c], IC)) : 0).DefaultIfEmpty(0).Max();
                        sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Math.Max(6, Math.Min(60, w + 2)).ToString(IC)}\" customWidth=\"1\"/>");
                    }
                    sb.Append("</cols>");
                }
                sb.Append("<sheetData>");
                for (int r = 0; r < sh.Rows.Count; r++)
                {
                    sb.Append("<row r=\"").Append(r + 1).Append("\">");
                    for (int c = 0; c < sh.Rows[r].Count; c++)
                    {
                        var v = sh.Rows[r][c];
                        var st = r == 0 && sh.Header ? " s=\"1\"" : v is string t && t.Contains("\n") ? " s=\"2\"" : "";
                        if (v is int || v is long || v is double dv && !double.IsNaN(dv) && !double.IsInfinity(dv)) sb.Append($"<c r=\"{Addr(r, c)}\"{st}><v>{Convert.ToDouble(v).ToString("R", IC)}</v></c>");
                        else { var s = Convert.ToString(v, IC); if (!string.IsNullOrEmpty(s) || st.Length > 0) sb.Append($"<c r=\"{Addr(r, c)}\" t=\"inlineStr\"{st}><is><t xml:space=\"preserve\">{Esc(s)}</t></is></c>"); }
                    }
                    sb.Append("</row>");
                }
                sb.Append("</sheetData>");
                if (sh.Merges.Count > 0) sb.Append($"<mergeCells count=\"{sh.Merges.Count}\">" + string.Concat(sh.Merges.Select(m => $"<mergeCell ref=\"{Addr(m[0], m[1])}:{Addr(m[2], m[3])}\"/>")) + "</mergeCells>");
                f[$"xl/worksheets/sheet{i + 1}.xml"] = sb.Append("</worksheet>").ToString();
            }
            f["[Content_Types].xml"] = ct + "</Types>";
            f["_rels/.rels"] = H + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{OR}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>";
            f["xl/workbook.xml"] = wb + "</sheets></workbook>";
            f["xl/_rels/workbook.xml.rels"] = rel + $"<Relationship Id=\"rId{sheets.Length + 1}\" Type=\"{OR}/styles\" Target=\"styles.xml\"/></Relationships>";
            f["xl/styles.xml"] = H + $"<styleSheet xmlns=\"{NS}\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"等线\"/></font><font><b/><sz val=\"11\"/><name val=\"等线\"/></font></fonts><fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE5E7EB\"/></patternFill></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"3\"><xf/><xf fontId=\"1\" fillId=\"2\" applyFont=\"1\" applyFill=\"1\"/><xf applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf></cellXfs></styleSheet>";
            using (var fs = new FileStream(path, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var kv in f.OrderBy(k => k.Key == "[Content_Types].xml" ? 0 : 1))
                    using (var w = new StreamWriter(z.CreateEntry(kv.Key).Open(), new UTF8Encoding(false))) w.Write(kv.Value);
        }

        static int Width(string s) => (s ?? "").Split('\n').Max(l => l.Sum(c => c > 255 ? 2 : 1));
    }
}
