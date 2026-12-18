// 天河落 · 井信息提取（well-extract）的纯计算部分：不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
// 输入：图上的文字（内容、位置、图层）和井符号（块 / 圆，可带块属性）；
// 输出：每口井一行——井号、X、Y、识别出的参数（地面标高、井底标高、井深、管径、坡度…）、块属性、附近其它文字；按井号自然顺序排序。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Thl.Acad.Wells
{
    public class Txt { public string S, Layer; public double X, Y, H; }
    public class Sym { public string Layer, Name; public double X, Y; public Dictionary<string, string> Attrs = new Dictionary<string, string>(); }

    public class WellOptions
    {
        public HashSet<string> NumberLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ParamLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> SymbolLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string Pattern = @"^[A-Za-z\u4e00-\u9fa5]{0,6}[-_]?\d+([-_]\d+)?[A-Za-z]?$";
        public double Radius = 0;        // 0 = 自动：编号文字高度中位数 × 8
        public string Sort = "井号";      // 井号 / 从左到右 / 从下到上
    }

    public class WellRow
    {
        public string No, Layer;
        public double X, Y;
        public bool OnSymbol;
        public Dictionary<string, string> Fields = new Dictionary<string, string>();
        public List<string> Others = new List<string>();
    }

    public static class WellRules
    {
        public static readonly string[] KnownFields = { "坐标X", "坐标Y", "地面标高", "井底标高", "井深", "管径", "坡度", "井类型", "井尺寸" };

        static readonly Regex RxX = new Regex(@"(?<![A-Za-z])X\s*[=:：]\s*(-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        static readonly Regex RxY = new Regex(@"(?<![A-Za-z])Y\s*[=:：]\s*(-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        static readonly Regex RxRim = new Regex(@"(地面|井面|井盖|盖板|设计地面|路面)(标高)?\s*[=:：]?\s*(-?\d+(?:\.\d+)?)");
        static readonly Regex RxInv = new Regex(@"(井底|管底|管内底|内底)(标高)?\s*[=:：]?\s*(-?\d+(?:\.\d+)?)");
        static readonly Regex RxDepth = new Regex(@"井深\s*[=:：]?\s*(\d+(?:\.\d+)?)\s*(m|mm)?");
        static readonly Regex RxDia = new Regex(@"(?<![A-Za-z])(DN|De|dn|de|D|d|Φ|φ)\s*(\d{2,4})(?!\d)");
        static readonly Regex RxSlope = new Regex(@"(?<![A-Za-z])i\s*=\s*(-?\d*\.?\d+)\s*(%|‰)?");
        static readonly Regex RxSize = new Regex(@"(?<!\d)(\d{3,4})\s*[x×X*]\s*(\d{3,4})(?!\d)");
        static readonly Regex RxType = new Regex(@"(雨水|污水|给水|电力|通信|燃气|热力|检查|阀门|消防|跌水|沉泥|雨水口)井?");
        static readonly Regex RxNum = new Regex(@"\d+");

        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public static string Clean(string s) => Regex.Replace((s ?? "").Replace("\u3000", " "), @"\s+", " ").Trim();

        /// <summary>自然排序键：W2 在 W10 前面。</summary>
        public static string NaturalKey(string s) => RxNum.Replace(s ?? "", m => m.Value.PadLeft(10, '0')).ToUpperInvariant();

        public static double AutoRadius(IEnumerable<Txt> numbers)
        {
            var hs = numbers.Select(t => t.H).Where(h => h > 0).OrderBy(h => h).ToList();
            return hs.Count == 0 ? 5.0 : hs[hs.Count / 2] * 8;
        }

        /// <summary>从一段文字里认参数，写进 fields（已有的不覆盖）。返回认到了几个。</summary>
        public static int ParseParams(string s, Dictionary<string, string> f)
        {
            int n = 0;
            void Put(string k, string v) { if (!f.ContainsKey(k)) { f[k] = v; n++; } }
            Match m;
            if ((m = RxX.Match(s)).Success) Put("坐标X", m.Groups[1].Value);
            if ((m = RxY.Match(s)).Success) Put("坐标Y", m.Groups[1].Value);
            if ((m = RxRim.Match(s)).Success) Put("地面标高", m.Groups[3].Value);
            if ((m = RxInv.Match(s)).Success) Put("井底标高", m.Groups[3].Value);
            if ((m = RxDepth.Match(s)).Success) Put("井深", m.Groups[1].Value + (m.Groups[2].Value == "mm" ? "mm" : ""));
            if ((m = RxSlope.Match(s)).Success) Put("坡度", m.Groups[1].Value + m.Groups[2].Value);
            if ((m = RxDia.Match(s)).Success) Put("管径", m.Groups[1].Value.ToUpperInvariant().Replace("Φ", "D").Replace("φ", "D") + m.Groups[2].Value);
            if ((m = RxSize.Match(s)).Success) Put("井尺寸", m.Groups[1].Value + "×" + m.Groups[2].Value);
            if ((m = RxType.Match(s)).Success) Put("井类型", m.Value.EndsWith("井") ? m.Value : m.Value + "井");
            return n;
        }

        static double D2(double ax, double ay, double bx, double by) => (ax - bx) * (ax - bx) + (ay - by) * (ay - by);

        public static List<WellRow> Extract(List<Txt> texts, List<Sym> syms, WellOptions o)
        {
            var rx = new Regex(o.Pattern);
            var nums = texts.Where(t => o.NumberLayers.Contains(t.Layer) && rx.IsMatch(Clean(t.S))).ToList();
            var r = o.Radius > 0 ? o.Radius : AutoRadius(nums);
            var symbols = syms.Where(s => o.SymbolLayers.Count == 0 || o.SymbolLayers.Contains(s.Layer)).ToList();
            var rows = new List<WellRow>();
            var usedSym = new HashSet<Sym>();
            foreach (var t in nums)
            {
                var row = new WellRow { No = Clean(t.S), Layer = t.Layer, X = t.X, Y = t.Y };
                // 井位置：编号附近最近的井符号（块/圆），没有就用编号文字位置
                Sym best = null; double bd = r * r;
                foreach (var s in symbols)
                {
                    var d = D2(s.X, s.Y, t.X, t.Y);
                    if (d <= bd && !usedSym.Contains(s)) { bd = d; best = s; }
                }
                if (best != null)
                {
                    usedSym.Add(best);
                    row.X = best.X; row.Y = best.Y; row.OnSymbol = true;
                    foreach (var kv in best.Attrs)
                    {
                        if (string.IsNullOrWhiteSpace(kv.Value)) continue;
                        row.Fields["属性:" + kv.Key] = Clean(kv.Value);
                        ParseParams(kv.Key + "=" + kv.Value, row.Fields);
                    }
                }
                rows.Add(row);
            }
            // 参数文字：归到最近的那口井（半径内）；同一口井的文字按从上到下排
            var param = texts.Where(t => o.ParamLayers.Contains(t.Layer) && !nums.Contains(t)).OrderByDescending(t => t.Y).ThenBy(t => t.X);
            foreach (var t in param)
            {
                WellRow best = null; double bd = r * r;
                foreach (var w in rows)
                {
                    var d = Math.Min(D2(w.X, w.Y, t.X, t.Y), D2(TextX(w, nums), TextY(w, nums), t.X, t.Y));
                    if (d <= bd) { bd = d; best = w; }
                }
                if (best == null) continue;
                var s = Clean(t.S);
                if (ParseParams(s, best.Fields) == 0) best.Others.Add(s);
            }
            switch (o.Sort)
            {
                case "从左到右": rows = rows.OrderBy(w => w.X).ThenByDescending(w => w.Y).ToList(); break;
                case "从下到上": rows = rows.OrderBy(w => w.Y).ThenBy(w => w.X).ToList(); break;
                default: rows = rows.OrderBy(w => NaturalKey(w.No), StringComparer.Ordinal).ToList(); break;
            }
            return rows;
        }

        // 编号文字本身的位置（井符号可能离参数文字远，编号文字通常就在参数旁边）
        static double TextX(WellRow w, List<Txt> nums) => nums.FirstOrDefault(n => Clean(n.S) == w.No)?.X ?? w.X;
        static double TextY(WellRow w, List<Txt> nums) => nums.FirstOrDefault(n => Clean(n.S) == w.No)?.Y ?? w.Y;

        /// <summary>表格：表头 + 每井一行。数字列写成数字。</summary>
        public static List<List<object>> Table(List<WellRow> rows)
        {
            var attrCols = rows.SelectMany(w => w.Fields.Keys).Where(k => k.StartsWith("属性:")).Distinct().OrderBy(k => k).ToList();
            var known = KnownFields.Where(k => rows.Any(w => w.Fields.ContainsKey(k))).ToList();
            int others = rows.Count == 0 ? 0 : rows.Max(w => w.Others.Count);
            var head = new List<object> { "序号", "井号", "图上X", "图上Y" };
            head.AddRange(known); head.AddRange(attrCols.Select(k => k.Substring(3)));
            for (int i = 1; i <= others; i++) head.Add("附近文字" + i);
            head.Add("位置来源"); head.Add("编号图层");
            var t = new List<List<object>> { head };
            int n = 0;
            foreach (var w in rows)
            {
                var r = new List<object> { ++n, w.No, Math.Round(w.X, 3), Math.Round(w.Y, 3) };
                foreach (var k in known.Concat(attrCols))
                {
                    w.Fields.TryGetValue(k, out var v);
                    r.Add(double.TryParse(v, NumberStyles.Float, IC, out var d) ? (object)d : (v ?? ""));
                }
                for (int i = 0; i < others; i++) r.Add(i < w.Others.Count ? w.Others[i] : "");
                r.Add(w.OnSymbol ? "井符号" : "编号文字"); r.Add(w.Layer);
                t.Add(r);
            }
            return t;
        }

        // ---------------------------------------------------------------- 极简 .xlsx（不依赖 Excel）
        static string Esc(string s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

        static string Col(int i) { var s = ""; i++; while (i > 0) { var r = (i - 1) % 26; s = (char)('A' + r) + s; i = (i - 1) / 26; } return s; }

        public static void WriteXlsx(string path, string sheet, List<List<object>> rows)
        {
            var sd = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            sd.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
            sd.Append("<cols><col min=\"1\" max=\"1\" width=\"6\" customWidth=\"1\"/><col min=\"2\" max=\"2\" width=\"12\" customWidth=\"1\"/><col min=\"3\" max=\"60\" width=\"14\" customWidth=\"1\"/></cols><sheetData>");
            for (int r = 0; r < rows.Count; r++)
            {
                sd.Append("<row r=\"").Append(r + 1).Append("\">");
                for (int c = 0; c < rows[r].Count; c++)
                {
                    var v = rows[r][c];
                    var refc = Col(c) + (r + 1);
                    var style = r == 0 ? " s=\"1\"" : "";
                    if (v is int || v is double)
                        sd.Append("<c r=\"").Append(refc).Append('"').Append(style).Append("><v>").Append(Convert.ToDouble(v).ToString("R", IC)).Append("</v></c>");
                    else
                        sd.Append("<c r=\"").Append(refc).Append("\" t=\"inlineStr\"").Append(style).Append("><is><t xml:space=\"preserve\">").Append(Esc(Convert.ToString(v, IC))).Append("</t></is></c>");
                }
                sd.Append("</row>");
            }
            sd.Append("</sheetData></worksheet>");
            var files = new Dictionary<string, string>
            {
                ["[Content_Types].xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>",
                ["_rels/.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
                ["xl/workbook.xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"" + Esc(sheet) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
                ["xl/_rels/workbook.xml.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>",
                ["xl/styles.xml"] = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"等线\"/></font><font><b/><sz val=\"11\"/><name val=\"等线\"/></font></fonts><fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE5E7EB\"/></patternFill></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"2\"><xf/><xf fontId=\"1\" fillId=\"2\" applyFont=\"1\" applyFill=\"1\"/></cellXfs></styleSheet>",
                ["xl/worksheets/sheet1.xml"] = sd.ToString(),
            };
            if (File.Exists(path)) File.Delete(path);
            using (var fs = new FileStream(path, FileMode.CreateNew))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var kv in files)
                    using (var w = new StreamWriter(z.CreateEntry(kv.Key).Open(), new UTF8Encoding(false)))
                        w.Write(kv.Value);
        }
    }
}
