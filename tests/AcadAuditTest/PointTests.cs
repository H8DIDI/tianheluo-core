// 编号与坐标（point-mark）纯计算部分的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad;
using Thl.Acad.Points;
using Thl.Acad.Wells;

static class PointTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "编号 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    static XSheet Sheet(params object[][] rows)
    {
        var s = new XSheet();
        for (int r = 0; r < rows.Length; r++) for (int c = 0; c < rows[r].Length; c++) s.Put(r, c, new XCell { Text = Convert.ToString(rows[r][c], Args.IC), Num = rows[r][c] is string ? (double?)null : Convert.ToDouble(rows[r][c]) });
        return s;
    }
    static class Args { public static readonly System.Globalization.CultureInfo IC = System.Globalization.CultureInfo.InvariantCulture; }

    public static int Run()
    {
        _fail = 0;
        var n = new NumberOptions { Prefix = "W-", Start = 8, Step = 2, Digits = 3, Suffix = "a" };
        Check("规则", n.At(0) == "W-008a" && n.At(2) == "W-012a", n.At(2));

        // 两行三列，略有高低
        var ps = new List<Pt> { new Pt(200, 1, "c"), new Pt(0, -98, "d"), new Pt(0, 2, "a"), new Pt(100, -102, "e"), new Pt(100, 0, "b"), new Pt(200, -100, "f") };
        string S(string o, Func<Pt, double> al = null) => string.Concat(PointRules.Sort(ps, o, al).Select(p => (string)p.Ref));
        Check("行优先", S(PointRules.Orders[0]) == "abcdef", S(PointRules.Orders[0]));
        Check("列优先", S(PointRules.Orders[1]) == "adbecf", S(PointRules.Orders[1]));
        Check("沿线", S(PointRules.Orders[2], p => -p.X * 10 - p.Y) == "cfbead", S(PointRules.Orders[2], p => -p.X * 10 - p.Y));
        Check("选择先后", S(PointRules.Orders[3]) == "cdaebf");

        var co = new CoordOptions { Survey = true, Factor = 0.001, OffX = 3000000, OffY = 500000, Decimals = 3 };
        var l = co.Lines(12345678, 2000);
        Check("测量坐标", l[0] == "X=3000002.000" && l[1] == "Y=512345.678", string.Join(" ", l));
        co.ToDrawing(3000002, 512345.678, out var x, out var y);
        Check("来回换算", Math.Abs(x - 12345678) < 1e-3 && Math.Abs(y - 2000) < 1e-3);
        Check("没有负零", new CoordOptions { Decimals = 2 }.F(-0.001) == "0.00");

        var sh = Sheet(new object[] { "某工程测量成果", "", "", "" }, new object[] { "点 号", "X坐标(m)", "Y坐标(m)", "高程", "备注" }, new object[] { "J1", 3456789.123, 512345.6, 12.5, "好" }, new object[] { "J2", "", 512346, 1.0 }, new object[] { "J1", 3456790.0, 512346, 1.0 }, new object[] { "", "", "" }, new object[] { "J3", "abc", 1.0 });
        var m = PointRules.Guess(sh);
        Check("认表头", m.HeadRow == 1 && m.No == 0 && m.X == 1 && m.Y == 2 && m.Z == 3 && m.Extra.SequenceEqual(new[] { 3 }), $"{m.HeadRow} {m.No} {m.X} {m.Y} {m.Z} {string.Join(",", m.Extra)}");
        var rows = PointRules.Rows(sh, m);
        Check("逐行检查", rows.Count == 4 && rows.Count(r => r.Ok) == 1 && rows[0].Z == 12.5 && rows[1].Error == "缺坐标" && rows[2].Error == "和第 3 行点号重复" && rows[3].Error == "坐标不是数字", string.Join(";", rows.Select(r => r.Error)));
        Check("看出测量坐标", PointRules.LooksSurvey(rows, "X坐标(m)") && !PointRules.LooksSurvey(rows, "图上X") && !PointRules.LooksSurvey(new List<ImportRow> { new ImportRow { X = 100, Y = 200 } }, "X"));
        m = PointRules.Guess(Sheet(new object[] { "P1", 10.0, 20.0, 3.0 }, new object[] { "P2", 11.0, 21.0, 3.0 }));
        Check("没有表头", m.HeadRow == -1 && m.No == 0 && m.X == 1 && m.Z == 3 && PointRules.Rows(Sheet(new object[] { "P1", 10.0, 20.0 }), m).Count == 1);
        m = PointRules.Guess(Sheet(new object[] { 10.0, 20.0 }));
        Check("只有两列数", m.No == -1 && m.X == 0 && m.Y == 1);

        // 和井信息提取来回倒：提取出来的表 → 导点 → 画出来的文字和符号 → 再提取，结果一样
        var texts = new List<Txt> { new Txt { S = "W1", Layer = "编号", X = 1, Y = 1, H = 3 }, new Txt { S = "W2", Layer = "编号", X = 101, Y = 1, H = 3 }, new Txt { S = "地面标高=5.200", Layer = "参数", X = 1, Y = -4, H = 3 }, new Txt { S = "井深 2.5", Layer = "参数", X = 101, Y = -4, H = 3 }, new Txt { S = "DN300", Layer = "参数", X = 101, Y = -8, H = 3 } };
        var syms = new List<Sym> { new Sym { Layer = "井", Name = "圆", X = 0, Y = 0 }, new Sym { Layer = "井", Name = "圆", X = 100, Y = 0 } };
        WellOptions O(string a, string b, string c) { var w = new WellOptions(); w.NumberLayers.Add(a); w.ParamLayers.Add(b); w.SymbolLayers.Add(c); return w; }
        var first = WellRules.Extract(texts, syms, O("编号", "参数", "井"));
        var t = WellRules.Table(first); var ws = Sheet(t.Select(r => r.ToArray()).ToArray());
        var gm = PointRules.Guess(ws); var ir = PointRules.Rows(ws, gm);
        Check("读井信息表", ir.Count == 2 && ir[0].No == "W1" && ir[1].X == 100 && ir[1].Extra.Any(e => e.Key == "管径" && e.Value == "DN300"), string.Join(";", ir.SelectMany(r => r.Extra).Select(e => e.Key + "=" + e.Value)));
        var t2 = new List<Txt>(); var s2 = new List<Sym>();
        foreach (var r in ir)
        {
            s2.Add(new Sym { Layer = "THL-井位", Name = "圆", X = r.X, Y = r.Y }); t2.Add(new Txt { S = r.No, Layer = "THL-编号", X = r.X + 3, Y = r.Y + 3, H = 3 });
            for (int k = 0; k < r.Extra.Count; k++) t2.Add(new Txt { S = r.Extra[k].Key + "=" + r.Extra[k].Value, Layer = "THL-参数", X = r.X + 3, Y = r.Y - 3 - 4 * k, H = 2.4 });
        }
        var again = WellRules.Extract(t2, s2, O("THL-编号", "THL-参数", "THL-井位"));
        Check("再提取一样", again.Count == 2 && again.Zip(first, (a, b) => a.No == b.No && a.X == b.X && a.Y == b.Y && b.Fields.All(k => a.Fields.TryGetValue(k.Key, out var v) && double.TryParse(v, out var d) == double.TryParse(k.Value, out var e) && d == e)).All(z => z),
            string.Join(";", again.Select(a => a.No + ":" + string.Join(",", a.Fields.Select(k => k.Key + k.Value)))) + " / " + string.Join(";", first.Select(a => string.Join(",", a.Fields.Select(k => k.Key + k.Value)))));

        Check("桩号写法", PointRules.Station(1234.5) == "K1+234.500" && PointRules.Station(20) == "K0+020" && PointRules.Station(999.9999) == "K1+000" && PointRules.Station(5, "ZK") == "ZK0+005", PointRules.Station(999.9999));
        Check("读桩号", PointRules.ParseStation("K12+345.6", out var st) && Math.Abs(st - 12345.6) < 1e-9 && PointRules.ParseStation("150", out st) && st == 150 && !PointRules.ParseStation("abc", out _));
        var d1 = PointRules.Stations(55, 5, 20, 1, new[] { 0.0, 30, 55 });
        Check("整桩号和转折点", d1.SequenceEqual(new[] { 0.0, 15, 30, 35, 55 }), string.Join(",", d1));
        Check("毫米图", PointRules.Stations(50000, 0, 20, 1000, null).SequenceEqual(new[] { 0.0, 20000, 40000, 50000 }));
        return _fail;
    }
}
