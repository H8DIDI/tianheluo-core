using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace KaifaTools.Kit;

/// <summary>最小的 xlsx 写出：数字存成数字，首行加粗冻结。不碰 Revit，可离线测试。</summary>
internal static class Xlsx
{
    public static void Write(string path, params (string Name, string[] Heads, IEnumerable<object[]> Rows)[] sheets)
    {
        if (File.Exists(path)) File.Delete(path);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string n, string s) { using var w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false)); w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + s); }
        const string M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", P = "http://schemas.openxmlformats.org/package/2006/";
        var ix = Enumerable.Range(1, sheets.Length).ToList();
        Put("[Content_Types].xml", $"<Types xmlns=\"{P}content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" + string.Concat(ix.Select(i => $"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
        Put("_rels/.rels", $"<Relationships xmlns=\"{P}relationships\"><Relationship Id=\"rId1\" Type=\"{R}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Put("xl/workbook.xml", $"<workbook xmlns=\"{M}\" xmlns:r=\"{R}\"><sheets>" + string.Concat(ix.Select(i => $"<sheet name=\"{Esc(SheetName(sheets[i - 1].Name, i))}\" sheetId=\"{i}\" r:id=\"rId{i}\"/>")) + "</sheets></workbook>");
        Put("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"{P}relationships\">" + string.Concat(ix.Select(i => $"<Relationship Id=\"rId{i}\" Type=\"{R}/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>")) + $"<Relationship Id=\"rId{sheets.Length + 1}\" Type=\"{R}/styles\" Target=\"styles.xml\"/></Relationships>");
        Put("xl/styles.xml", $"<styleSheet xmlns=\"{M}\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Microsoft YaHei\"/></font><font><b/><sz val=\"11\"/><name val=\"Microsoft YaHei\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"2\"><xf xfId=\"0\"/><xf xfId=\"0\" fontId=\"1\" applyFont=\"1\"/></cellXfs></styleSheet>");
        for (int s = 0; s < sheets.Length; s++)
        {
            var b = new StringBuilder($"<worksheet xmlns=\"{M}\"><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
            for (int i = 1; i <= sheets[s].Heads.Length; i++) b.Append($"<col min=\"{i}\" max=\"{i}\" width=\"18\" customWidth=\"1\"/>");
            b.Append("</cols><sheetData>");
            Row(b, 1, sheets[s].Heads, 1);
            int n = 2; foreach (var r in sheets[s].Rows) Row(b, n++, r, 0);
            Put($"xl/worksheets/sheet{s + 1}.xml", b.Append("</sheetData></worksheet>").ToString());
        }
    }
    private static void Row(StringBuilder b, int n, IEnumerable<object?> cells, int style)
    {
        b.Append($"<row r=\"{n}\">"); int c = 0;
        foreach (var o in cells)
        {
            string a = Col(c++) + n;
            if (o is null || o is string { Length: 0 }) continue;
            if (o is IConvertible v && o is not string && o is not bool && !(o is double d && (double.IsNaN(d) || double.IsInfinity(d))))
                b.Append($"<c r=\"{a}\" s=\"{style}\"><v>{Convert.ToDouble(v).ToString("R", CultureInfo.InvariantCulture)}</v></c>");
            else b.Append($"<c r=\"{a}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(o.ToString() ?? "")}</t></is></c>");
        }
        b.Append("</row>");
    }
    public static string Col(int i) { string s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }
    private static string SheetName(string s, int i) { foreach (char ch in "\\/?*[]:") s = s.Replace(ch, '-'); s = s.Length > 31 ? s.Substring(0, 31) : s; return s.Length == 0 ? "Sheet" + i : s; }
    private static string Esc(string s)
    {
        var b = new StringBuilder();
        foreach (char ch in s) if (ch >= 32 || ch == '\n' || ch == '\t') b.Append(ch switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", _ => ch.ToString() });
        return b.ToString();
    }
}

/// <summary>读 CSV / TXT：逗号、制表符、分号或空格分列，UTF-8 或 GBK。</summary>
internal static class Csv
{
    public static List<string[]> Read(string path) => Parse(Decode(File.ReadAllBytes(path)));

    public static string Decode(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(b); }
        catch (DecoderFallbackException)
        {
#if !NETFRAMEWORK
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
            return Encoding.GetEncoding(936).GetString(b);
        }
    }

    public static List<string[]> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("#", StringComparison.Ordinal)).ToList();
        if (lines.Count == 0) return new List<string[]>();
        char sep = new[] { ',', '\t', ';', '，' }.FirstOrDefault(ch => lines.Take(5).All(l => l.IndexOf(ch) >= 0));
        return lines.Select(l => sep == '\0' ? l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries) : Split(l, sep)).ToList();
    }
    private static string[] Split(string l, char sep)
    {
        var r = new List<string>(); var b = new StringBuilder(); bool q = false;
        for (int i = 0; i < l.Length; i++)
        {
            char ch = l[i];
            if (ch == '"') { if (q && i + 1 < l.Length && l[i + 1] == '"') { b.Append('"'); i++; } else q = !q; }
            else if (ch == sep && !q) { r.Add(b.ToString().Trim()); b.Clear(); }
            else b.Append(ch);
        }
        r.Add(b.ToString().Trim());
        return r.ToArray();
    }
    public static bool Num(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
}

/// <summary>平面点（单位由调用方统一）。</summary>
internal readonly struct P2
{
    public readonly double X, Y;
    public P2(double x, double y) { X = x; Y = y; }
    public static P2 operator +(P2 a, P2 b) => new P2(a.X + b.X, a.Y + b.Y);
    public static P2 operator -(P2 a, P2 b) => new P2(a.X - b.X, a.Y - b.Y);
    public static P2 operator *(P2 a, double k) => new P2(a.X * k, a.Y * k);
    public double Len => Math.Sqrt(X * X + Y * Y);
    public double Dot(P2 b) => X * b.X + Y * b.Y;
    public double Cross(P2 b) => X * b.Y - Y * b.X;
    public P2 Unit() { double l = Len; return l < 1e-12 ? new P2(0, 0) : new P2(X / l, Y / l); }
    public P2 Left => new P2(-Y, X);
    public P2 Rot(double a) => new P2(X * Math.Cos(a) - Y * Math.Sin(a), X * Math.Sin(a) + Y * Math.Cos(a));
    public override string ToString() => $"({X:0.##},{Y:0.##})";
}

/// <summary>平面几何纯计算。</summary>
internal static class Geo
{
    /// <summary>有符号面积，逆时针为正。</summary>
    public static double Area(IList<P2> p) { double s = 0; for (int i = 0; i < p.Count; i++) s += p[i].Cross(p[(i + 1) % p.Count]); return s / 2; }
    public static P2 Centroid(IList<P2> p)
    {
        double a = Area(p), x = 0, y = 0;
        if (Math.Abs(a) < 1e-9) return new P2(p.Average(q => q.X), p.Average(q => q.Y));
        for (int i = 0; i < p.Count; i++) { P2 u = p[i], v = p[(i + 1) % p.Count]; double c = u.Cross(v); x += (u.X + v.X) * c; y += (u.Y + v.Y) * c; }
        return new P2(x / (6 * a), y / (6 * a));
    }
    /// <summary>奇偶规则：点在一组环（外环加洞）里。</summary>
    public static bool Inside(P2 q, IEnumerable<IList<P2>> loops)
    {
        bool r = false;
        foreach (var p in loops)
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                if (p[i].Y > q.Y != p[j].Y > q.Y && q.X < (p[j].X - p[i].X) * (q.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) r = !r;
        return r;
    }
    public static bool Inside(P2 q, IList<P2> loop) => Inside(q, new[] { loop });
    /// <summary>点到线段的距离，t 是沿线段的位置（0~1，已夹住）。</summary>
    public static double Dist(P2 q, P2 a, P2 b, out double t)
    {
        P2 d = b - a; double l2 = d.Dot(d);
        t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (q - a).Dot(d) / l2));
        return (q - (a + d * t)).Len;
    }
    public static double Dist(P2 q, IList<P2> loop) { double m = double.MaxValue; for (int i = 0; i < loop.Count; i++) m = Math.Min(m, Dist(q, loop[i], loop[(i + 1) % loop.Count], out _)); return m; }
    /// <summary>直线 a+s·u 与 b+t·v 的交点参数；平行返回 false。</summary>
    public static bool Hit(P2 a, P2 u, P2 b, P2 v, out double s, out double t)
    {
        double k = u.Cross(v); s = t = 0;
        if (Math.Abs(k) < 1e-9 * Math.Max(1e-12, u.Len * v.Len)) return false;
        P2 w = b - a; s = w.Cross(v) / k; t = w.Cross(u) / k; return true;
    }
    /// <summary>闭合多边形整体偏移：d 为正往外（逆时针多边形），尖角按斜接，斜接过长时截到 4 倍。</summary>
    public static List<P2> Offset(IList<P2> p, double d)
    {
        var q = Clean(p); if (Area(q) < 0) q.Reverse();
        var r = new List<P2>(); int n = q.Count;
        for (int i = 0; i < n; i++)
        {
            P2 u = (q[i] - q[(i + n - 1) % n]).Unit(), v = (q[(i + 1) % n] - q[i]).Unit();
            P2 a = u.Left * -1, b = v.Left * -1, m = a + b; double k = 1 + a.Dot(b);
            r.Add(q[i] + (k < 0.12 ? m.Unit() * (4 * d) : m * (d / k)));
        }
        return r;
    }
    /// <summary>开口折线偏移，往左为正，两端垂直。</summary>
    public static List<P2> OffsetLine(IList<P2> p, double d)
    {
        var r = new List<P2>();
        for (int i = 0; i < p.Count; i++)
        {
            P2 a = i > 0 ? (p[i] - p[i - 1]).Unit().Left : (p[1] - p[0]).Unit().Left, b = i < p.Count - 1 ? (p[i + 1] - p[i]).Unit().Left : a;
            double k = 1 + a.Dot(b); r.Add(p[i] + (k < 0.12 ? a * d : (a + b) * (d / k)));
        }
        return r;
    }
    /// <summary>去掉重复点和共线点。</summary>
    public static List<P2> Clean(IList<P2> p, double tol = 1e-6)
    {
        var r = new List<P2>();
        foreach (var q in p) if (r.Count == 0 || (q - r[r.Count - 1]).Len > tol) r.Add(q);
        while (r.Count > 1 && (r[0] - r[r.Count - 1]).Len <= tol) r.RemoveAt(r.Count - 1);
        for (int i = 0; i < r.Count && r.Count > 3;)
        {
            P2 a = r[(i + r.Count - 1) % r.Count], b = r[i], c = r[(i + 1) % r.Count];
            if (Math.Abs((b - a).Unit().Cross((c - b).Unit())) < 1e-7 && (b - a).Dot(c - b) > 0) r.RemoveAt(i); else i++;
        }
        return r;
    }
    public static List<P2> Hull(IEnumerable<P2> pts)
    {
        var s = pts.OrderBy(p => p.X).ThenBy(p => p.Y).ToList(); if (s.Count < 3) return s;
        var h = new List<P2>();
        for (int pass = 0; pass < 2; pass++)
        {
            int st = h.Count;
            foreach (var p in s) { while (h.Count >= st + 2 && (h[h.Count - 1] - h[h.Count - 2]).Cross(p - h[h.Count - 1]) <= 0) h.RemoveAt(h.Count - 1); h.Add(p); }
            h.RemoveAt(h.Count - 1); s.Reverse();
        }
        return h;
    }
    /// <summary>把长度分成不超过 max 的等份，返回等分点（含两端）。</summary>
    public static double[] Divide(double a, double b, double max) { int n = Math.Max(1, (int)Math.Ceiling((b - a) / max - 1e-6)); return Enumerable.Range(0, n + 1).Select(i => a + (b - a) * i / n).ToArray(); }
    public static double RoundTo(double v, double step) => step <= 0 ? v : Math.Round(v / step, MidpointRounding.AwayFromZero) * step;
}
