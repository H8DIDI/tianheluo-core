// 长度面积统计（quantity）纯计算的测试
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Thl.Acad.Qty;

static class QtyTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "统计 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    public static int Run()
    {
        _fail = 0;
        var l = new[] { new Item { Layer = "给水", Mark = "DN100", Length = 1005 }, new Item { Layer = "给水", Mark = "DN80", Length = 1004 }, new Item { Layer = "排水", Mark = "DN100", Length = 500, Area = 2e6 }, new Item { Layer = "排水", Length = 250 } };
        var t = QtyRules.Sum(l, new SumOptions { ByLayer = false, ByMark = true, Factor = 0.001 });
        string S(List<string[]> x) => string.Join("|", x.Select(r => string.Join(",", r)));
        Check("按规格", S(t) == "序号,规格,数量,长度（m）,面积（m²）|1,DN80,1,1.00,0.00|2,DN100,2,1.51,2.00|3,（旁边没有标注）,1,0.25,0.00|合计,,4,2.76,2.00", S(t));
        Check("合计等于各行相加", QtyRules.Sum(new[] { 1004.0, 1004, 1004 }.Select((v, i) => new Item { Layer = i + "", Length = v }), new SumOptions { Factor = 0.001, Areas = false }).Last().Last() == "3.00");
        var rx = new Regex(QtyRules.DefaultMark, RegexOptions.IgnoreCase);
        Check("规格写法", QtyRules.Mark("污水管 dn 300 i=0.003", rx) == "DN300" && QtyRules.Mark("200*100", rx) == "200×100" && QtyRules.Mark("φ150", rx) == "Φ150" && QtyRules.Mark("说明", rx) == null, QtyRules.Mark("200*100", rx));

        double B = 3.4e6;   // 测量坐标那么大也要准
        List<(double, double)> P(params double[] v) => Enumerable.Range(0, v.Length / 2).Select(i => (v[2 * i] + B, v[2 * i + 1] + B)).ToList();
        var c = QtyRules.Inside(P(0, 0, 10, 0, 10, 4, 0, 4)); Check("矩形取中心", Math.Abs(c.x - B - 5) < 1e-6 && Math.Abs(c.y - B - 2) < 1e-6, c);
        var u = QtyRules.Inside(P(0, 0, 10, 0, 10, 10, 9, 10, 9, 1, 1, 1, 1, 10, 0, 10)); u = (u.x - B, u.y - B);
        Check("U 形落在里面", u.y > 0 && u.y < 1 && u.x > 1 && u.x < 9, u);

        string N(string s, int k) => string.Join(",", QtyRules.Numbers(s, k));
        Check("取数", N("长 1,250.5 宽 -3", 2) == "1250.5,-3" && N("DN100 L=25.5m", 1) == "25.5" && N("DN100 L=25.5m", 0) == "100" && N("比例 1:100", 2) == "" && N("5-3", 2) == "5,3", N("长 1,250.5 宽 -3", 2) + " / " + N("5-3", 2));
        Check("求和没有尾数", QtyRules.Total(new[] { 0.1, 0.2 }) == "0.3");
        Check("负零", QtyRules.Num(-0.001, 2) == "0.00");
        return _fail;
    }
}
