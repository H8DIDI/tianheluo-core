// Excel 读写（_shared/XlsxLite.cs）和 Excel 表格互通（table-sync）纯计算部分的测试
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Thl.Acad;
using Thl.Acad.Tables;

static class TableTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "表格 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    public static int Run()
    {
        _fail = 0;
        void F(double v, string code, string want) => Check($"格式 {code} {want}", XlsxLite.Format(v, code) == want, XlsxLite.Format(v, code));
        F(12.5, "0.00", "12.50"); F(1234567.891, "#,##0.00", "1,234,567.89"); F(0.256, "0.0%", "25.6%"); F(-3, "0;(0)", "(3)"); F(0, "0.00;-0.00;\"-\"", "-");
        F(46378, "yyyy/m/d", "2026/12/22"); F(46378.5, "yyyy-mm-dd hh:mm", "2026-12-22 12:00"); F(46378, "yyyy\"年\"m\"月\"d\"日\"", "2026年12月22日"); F(0.75, "h:mm AM/PM", "6:00 PM");
        F(5, "\"DN\"0", "DN5"); F(3.14159, "General", "3.14159"); F(0.1 + 0.2, "", "0.3"); F(-0.001, "0.00", "0.00"); F(7, "_ * #,##0_ ;_ * -#,##0_ ", "7"); F(3, "0.0\"m\"", "3.0m"); F(1.5, "[Red]0.00", "1.50");

        Check("地址", XlsxLite.Addr(0, 27) == "AB1" && XlsxLite.ParseAddr("$AB$10", out var r, out var c) && r == 9 && c == 27);
        Check("范围", XlsxLite.ParseRange("c3：A1").SequenceEqual(new[] { 0, 0, 2, 2 }) && XlsxLite.ParseRange(" ") == null);
        bool bad = false; try { XlsxLite.ParseRange("A1-B2"); } catch (FormatException) { bad = true; } Check("写错的范围", bad);

        bool N(string s, string f, double v) => XlsxLite.ToNumber(s, f, false, out var d) && Math.Abs(d - v) < 1e-9;
        Check("转数字", N("12.50", "0.00", 12.5) && N("1,234", "#,##0", 1234) && N("25%", "0%", 0.25) && N("2026/12/22", "yyyy/m/d", 46378));
        Check("不该转的", !XlsxLite.ToNumber("007", "", false, out _) && !XlsxLite.ToNumber("1-2", "", false, out _) && !XlsxLite.ToNumber("25%", "", false, out _) && !XlsxLite.ToNumber("W1", "", false, out _) && !XlsxLite.ToNumber("1,2", "", false, out _) && !XlsxLite.ToNumber("", "", false, out _));

        var dir = Path.Combine(Path.GetTempPath(), "thl-xlsx-test"); Directory.CreateDirectory(dir);
        string a = Path.Combine(dir, "a.xlsx"), b = Path.Combine(dir, "b.xlsx");
        XlsxLite.Write(a, new XlsxLite.OutSheet { Name = "材料/表", Rows = { new List<object> { "名称", "数量", "" }, new List<object> { "管 <A&B>", 12.5, "x\ny" }, new List<object> { "合并", "", 3 } }, Merges = { new[] { 2, 0, 2, 1 } } }, new XlsxLite.OutSheet { Name = "材料_表" });
        var bk = XlsxLite.Read(a);
        Check("写了再读", bk.Sheets.Count == 2 && bk.Sheets[0].Name == "材料_表" && bk.Sheets[1].Name == "材料_表2" && bk.Sheets[0][1, 0] == "管 <A&B>" && bk.Sheets[0][1, 1] == "12.5" && bk.Sheets[0][1, 2] == "x\ny" && bk.Sheets[0].Merges.Count == 1);

        // 手工做一个带公式、格式、表格对象的工作簿，改几个格子
        MakeBook(b);
        var before = XlsxLite.Read(b).Sheet("数据");
        Check("共享文字、富文本、公式值", before[0, 0] == "名称" && before[1, 0] == "富文本" && before[1, 1] == "12.50" && before[1, 2] == "25.00" && before.At(1, 2).Formula && before.Rows == 3, before[1, 0] + "|" + before[1, 1]);
        var o = Path.Combine(dir, "c.xlsx");
        var skip = XlsxLite.Patch(b, o, "数据", new[] {
            new XlsxLite.Edit { R = 1, C = 1, Text = "13.75" }, new XlsxLite.Edit { R = 1, C = 2, Text = "99" }, new XlsxLite.Edit { R = 0, C = 0, Text = "改标题" }, new XlsxLite.Edit { R = 4, C = 3, Text = "007" },
            new XlsxLite.Edit { R = 1, C = 0, Text = "新 <名> & 称" }, new XlsxLite.Edit { R = 2, C = 1, Text = "" } });
        var after = XlsxLite.Read(o).Sheet("数据");
        Check("改值保留格式", after[1, 1] == "13.75" && after.At(1, 1).Num == 13.75 && after.At(1, 1).Format == "0.00", after[1, 1]);
        Check("公式和表格标题不改", skip.Count == 2 && after.At(1, 2).Formula && after[0, 0] == "名称", string.Join(";", skip.Select(s => s.why)));
        Check("新格子、文字、清空", after[4, 3] == "007" && after.At(4, 3).Num == null && after[1, 0] == "新 <名> & 称" && after[2, 1] == "");
        using (var z = ZipFile.OpenRead(o))
        {
            string S(string p) { using (var rd = new StreamReader(z.GetEntry(p).Open())) return rd.ReadToEnd(); }
            Check("打开时重算", S("xl/workbook.xml").Contains("fullCalcOnLoad=\"1\""));
            Check("其它部件原样", S("xl/tables/table1.xml").Contains("名称") && z.Entries.Count == 9, z.Entries.Count);
        }

        File.WriteAllBytes(Path.Combine(dir, "g.csv"), new byte[] { 0xBE, 0xAE, 0xBA, 0xC5, 0x2C, 0x58, 0x0D, 0x0A, 0x57, 0x31, 0x2C, 0x22, 0x31, 0x2C, 0x35, 0x22 });
        var cs = XlsxLite.Read(Path.Combine(dir, "g.csv")).Sheets[0];
        Check("GB 编码 CSV", cs[0, 0] == "井号" && cs[1, 1] == "1,5" && cs.Rows == 2, cs[0, 0]);
        File.WriteAllText(Path.Combine(dir, "s.txt"), "W1  100.5 200\nW2 3 4\n");
        cs = XlsxLite.Read(Path.Combine(dir, "s.txt")).Sheets[0];
        Check("空格分隔的坐标文件", cs[0, 1] == "100.5" && cs[1, 2] == "4" && cs.Rows == 2);

        // 比较
        var g1 = new Grid(2, 2); g1.T[0, 0] = "a "; g1.T[1, 1] = "新"; var g2 = new Grid(1, 2); g2.T[0, 0] = "a"; g2.T[0, 1] = "旧";
        var d1 = TableRules.Compare(g1, g2);
        Check("差别", d1.AddRows == 1 && d1.AddCols == 0 && d1.Changes.Count == 2 && d1.Changes[0].Old == "旧" && d1.Changes[0].New == "", string.Join(";", d1.Changes.Select(x => x.R + "," + x.C)));
        var sub = TableRules.FromSheet(bk.Sheets[0], new[] { 1, 0, 1048575, 2 }, out var w);
        Check("取一块、整列截断", sub.Rows == 2 && sub.Cols == 3 && sub.Merges.Count == 1 && sub.Merges[0][0] == 1 && w.Length == 3, sub.Rows);

        // 线画的表：3 列 3 行，首行合并成标题，第 3 行前两格合并
        var ln = new List<TableRules.Ln>(); void L(double x0, double y0, double x1, double y1) => ln.Add(new TableRules.Ln { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 });
        foreach (var y in new[] { 0.0, 10, 20, 30 }) L(0, y, 90, y);
        L(0, 0, 0, 30); L(90, 30, 90, 0); L(30, 10, 30, 20); L(60, 0, 60, 20.0001); L(5, 24, 20, 24);   // 最后一条是下划线
        TableRules.Tx T(double x, double y, string s) => new TableRules.Tx { X0 = x, Y0 = y, X1 = x + s.Length * 3, Y1 = y + 3, S = s };
        var g = TableRules.FromLines(ln, new List<TableRules.Tx> { T(30, 25, "材料表"), T(2, 13, "名"), T(8, 13, "称"), T(35, 13, "数"), T(65, 13, "备"), T(5, 5.5, "上"), T(5, 1, "下"), T(70, 5, "12.50"), T(200, 5, "外面") }, out var outside);
        Check("线画的表", g != null && g.Rows == 3 && g.Cols == 3 && outside == 1 && g.T[0, 0] == "材料表" && g.T[1, 0] == "名 称" && g.T[2, 0] == "上\n下" && g.T[2, 2] == "12.50" && g.Merges.Count == 2, g == null ? "null" : $"{g.Rows}x{g.Cols} {g.Merges.Count} {g.T[2, 0]}");
        Check("末尾的 0 不丢", TableRules.ToRows(g)[2][2] is string && TableRules.ToRows(g)[0][0] is string);
        Check("不是表格", TableRules.FromLines(new List<TableRules.Ln> { new TableRules.Ln { X1 = 5 } }, new List<TableRules.Tx>(), out _) == null);
        return _fail;
    }

    static void MakeBook(string path)
    {
        const string M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", O = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", P = "http://schemas.openxmlformats.org/package/2006/relationships", CT = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        var f = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = $"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"{CT}sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"{CT}worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"{CT}styles+xml\"/><Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"{CT}sharedStrings+xml\"/><Override PartName=\"/xl/tables/table1.xml\" ContentType=\"{CT}table+xml\"/></Types>",
            ["_rels/.rels"] = $"<Relationships xmlns=\"{P}\"><Relationship Id=\"rId1\" Type=\"{O}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
            ["xl/workbook.xml"] = $"<workbook xmlns=\"{M}\" xmlns:r=\"{O}\"><sheets><sheet name=\"数据\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
            ["xl/_rels/workbook.xml.rels"] = $"<Relationships xmlns=\"{P}\"><Relationship Id=\"rId1\" Type=\"{O}/worksheet\" Target=\"/xl/worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"{O}/styles\" Target=\"styles.xml\"/><Relationship Id=\"rId3\" Type=\"{O}/sharedStrings\" Target=\"sharedStrings.xml\"/></Relationships>",
            ["xl/styles.xml"] = $"<styleSheet xmlns=\"{M}\"><fonts count=\"1\"><font/></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"2\"><xf/><xf numFmtId=\"2\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>",
            ["xl/sharedStrings.xml"] = $"<sst xmlns=\"{M}\"><si><t>名称</t></si><si><r><t>富</t></r><r><t>文本</t></r></si><si><t>数量</t></si><si><t>两倍</t></si></sst>",
            ["xl/worksheets/sheet1.xml"] = $"<worksheet xmlns=\"{M}\" xmlns:r=\"{O}\"><dimension ref=\"A1:C3\"/><sheetData><row r=\"1\" spans=\"1:3\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>2</v></c><c r=\"C1\" t=\"s\"><v>3</v></c></row><row r=\"2\"><c r=\"A2\" t=\"s\"><v>1</v></c><c r=\"B2\" s=\"1\"><v>12.5</v></c><c r=\"C2\" s=\"1\"><f>B2*2</f><v>25</v></c></row><row r=\"3\"><c r=\"B3\" s=\"1\"><v>1</v></c></row></sheetData><tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts></worksheet>",
            ["xl/worksheets/_rels/sheet1.xml.rels"] = $"<Relationships xmlns=\"{P}\"><Relationship Id=\"rId1\" Type=\"{O}/table\" Target=\"../tables/table1.xml\"/></Relationships>",
            ["xl/tables/table1.xml"] = $"<table xmlns=\"{M}\" id=\"1\" name=\"t1\" displayName=\"t1\" ref=\"A1:C3\"><tableColumns count=\"3\"><tableColumn id=\"1\" name=\"名称\"/><tableColumn id=\"2\" name=\"数量\"/><tableColumn id=\"3\" name=\"两倍\"/></tableColumns></table>",
        };
        if (File.Exists(path)) File.Delete(path);
        using (var z = ZipFile.Open(path, ZipArchiveMode.Create))
            foreach (var kv in f) using (var w = new StreamWriter(z.CreateEntry(kv.Key).Open(), new UTF8Encoding(false))) w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + kv.Value);
    }
}
