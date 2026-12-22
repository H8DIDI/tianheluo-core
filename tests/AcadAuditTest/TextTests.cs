// 文字批量处理（text-tools）纯文字规则的测试
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Thl.Acad;
using Thl.Acad.Texts;

static class TextTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "文字 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }
    static void Eq(string name, string got, string want) => Check(name, got == want, $"得到「{got}」应为「{want}」");
    static Replacer R(string f, string t, FindMode m = FindMode.Plain, bool cs = false, bool whole = false) => new Replacer(new[] { new Rule { Find = f, To = t } }, m, cs, whole);

    public static int Run()
    {
        _fail = 0;
        // 替换
        Eq("普通里的特殊字符", R("C30(a)", "$1C35").Plain("用C30(A)混凝土"), "用$1C35混凝土");
        Eq("区分大小写", R("dn", "DE", cs: true).Plain("DN dn"), "DN DE");
        Eq("通配符", R("DN##*mm", "管", FindMode.Wildcard).Plain("DN100 200mm;DN50mm"), "管;管");
        Eq("通配符转义", R("~*", "×", FindMode.Wildcard).Plain("3*4"), "3×4");
        Eq("正则", R(@"DN(\d+)", "De$1", FindMode.Regex).Plain("DN100"), "De100");
        Eq("整段才换", R("甲", "乙", whole: true).Plain("甲级"), "甲级");
        Eq("多条依次", new Replacer(new[] { new Rule { Find = "a", To = "b" }, new Rule { Find = "b", To = "c" } }, FindMode.Plain, false).Plain("ab"), "cc");
        try { R("(", "", FindMode.Regex); Check("坏正则", false); } catch (FormatException) { Check("坏正则", true); }

        // 多行文字
        const string M = @"{\fSimSun|b0|i0;排水\H0.7x;管} DN\C1;100\P第二\~行\S1/2;";
        Eq("看得见的字", MCode.Plain(M), "排水管 DN100\n第二\u00A0行1/2");
        Eq("跨格式替换", R("水管 DN100", "污水管 DN150").MText(M), @"{\fSimSun|b0|i0;排污水管 DN150\H0.7x;}\C1;\P第二\~行\S1/2;");
        Eq("格式代码不被替换", R("H0.7", "X").MText(M), M);
        Eq("替换进去的要转义", R("DN", @"a\b{").MText("DN"), @"a\\b\{");
        Eq("盖住分数的不改", R("行*", "x", FindMode.Wildcard).MText(M), M);
        Eq("转义反斜杠", MCode.Plain(@"a\\b\{c\}"), @"a\b{c}");
        Eq("往返", MCode.Plain(MCode.Esc("a\\{b}\n第二")), "a\\{b}\n第二");
        Eq("不完整的代码不丢字", MCode.Plain(@"abc\H2"), "abc");
        Eq("U+", MCode.Plain(@"\U+00B2x"), "²x");
        Eq("只换删除", R("排水", "").MText("排水管"), "管");

        // 改内容
        Eq("头尾加字留格式", MCode.Map(@"{\C1;abc}", s => "(" + s + ")"), @"{\C1;(abc)}");
        Eq("等长改写留格式", MCode.Map(@"a{\C1;bc}", s => s.ToUpperInvariant()), @"A{\C1;BC}");
        string E(string s, EditOptions o) => TextRules.Edit(s, o);
        Eq("标高加数", E("井底 -3.450", new EditOptions { Add = 0.5 }), "井底 -2.950");
        Eq("正负零", E("±0.000", new EditOptions { Add = 3.6 }), "3.600");
        Eq("紧跟中文", E("长度100米", new EditOptions { Mul = 2 }), "长度200米");
        Eq("型号不动", E("DN100 C30 2x5", new EditOptions { Add = 1 }), "DN100 C30 2x5");
        Eq("整数加小数", E("5", new EditOptions { Add = 0.25 }), "5.25");
        Eq("毫米换米", E("1500", new EditOptions { Mul = 0.001 }), "1.500");
        Eq("指定小数位", E("3.14159", new EditOptions { Decimals = 2 }), "3.14");
        Eq("到零没有负号", E("-0.50", new EditOptions { Add = 0.5 }), "0.00");
        Eq("半角", E("ＤＮ１００（甲），", new EditOptions { HalfWidth = true }), "DN100(甲)，");
        Eq("去空格", E("  a   b ", new EditOptions { Trim = true }), "a b");

        // 对照表
        var sh = new XSheet(); string[,] d = { { "查找", "换成" }, { "甲", "乙" }, { "", "x" }, { "丙", "" } };
        for (int r = 0; r < 4; r++) for (int c = 0; c < 2; c++) sh.Put(r, c, new XCell { Text = d[r, c] });
        var rs = TextRules.FromSheet(sh); Check("对照表", rs.Count == 2 && rs[0].To == "乙" && rs[1].Find == "丙", rs.Count);

        // 尺寸
        Check("手改尺寸", TextRules.Overridden("3600") && !TextRules.Overridden("") && !TextRules.Overridden("<>mm") && !TextRules.Overridden(@"\A1;<>"), "");
        Check("相差", Math.Abs(TextRules.Gap(@"\A1;3600", 3590).Value - 10) < 1e-9 && TextRules.Gap("见详图", 1) == null, "");

        // 排版
        TBox B(string s, double x, double y, double w = 10) => new TBox { Text = s, X = x, Y = y, W = w, H = 3 };
        var bs = new[] { B("第二行", 1, 0), B("右", 30, 10.3), B("1.左", 0, 10), B("3.三", 2, -8) };
        Eq("合并", TextRules.Join(TextRules.Rows(bs), false), "1.左 右\n第二行\n3.三");
        Eq("接成一段", TextRules.Join(TextRules.Rows(bs), true), "1.左 右第二行\n3.三");
        var al = TextRules.Align(bs, 0, 2).ToDictionary(t => t.t.Text, t => (t.dx, t.dy));
        Check("左对齐行距", al["第二行"].dx == -1 && al["第二行"].dy == 4 && al["右"].dx == 0 && al["3.三"] == (-2, 6), string.Join(" ", al));
        var rt = TextRules.Align(bs, 2, 0).ToDictionary(t => t.t.Text, t => (t.dx, t.dy));
        Check("右对齐", rt["第二行"] == (29, 0) && rt["右"] == (0, 0), string.Join(" ", rt));
        return _fail;
    }
}
