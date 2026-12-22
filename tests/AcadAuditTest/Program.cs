using System;
using System.Linq;
using Thl.Acad.Audit;

int fail = 0;
void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  " + extra)); if (!ok) fail++; }
var o = new AuditOptions();
var r = Rules.Check("FM1021", o);
Check("防火门缺等级", r.Count == 1 && r[0].Level == Level.Data && r[0].Rule == "防火门等级", string.Join(";", r));
r = Rules.Check("FM甲0821 FM乙1021 FM丙0618", o);
Check("甲级窄门提示、丙级不查宽", r.Count == 1 && r[0].Rule == "疏散门净宽" && r[0].Measured.Contains("800mm") && r[0].Level == Level.Hint, string.Join(";", r));
r = Rules.Check("ＦＭ乙１０２１", o);
Check("全角也认", r.Count == 0, string.Join(";", r));
r = Rules.Check("踏步 180×250", o);
Check("踏步高宽", r.Count == 2 && r.Any(x => x.Rule == "踏步高度" && x.Measured == "180mm") && r.Any(x => x.Rule == "踏步宽度" && x.Required == "≥260mm"), string.Join(";", r));
o.ApplyProfile("住宅套内楼梯");
Check("楼梯类别", Rules.Check("踏步 180x250", o).Count == 0);
o = new AuditOptions();
r = Rules.Check("车道净高2.10m", o);
Check("净高米", r.Count == 0);
r = Rules.Check("走道净高 1900", o);
Check("净高毫米", r.Count == 1 && r[0].Measured == "1.90m" && r[0].Clause.Contains("6.3.2"), string.Join(";", r));
r = Rules.Check("阳台栏杆高度900", o);
Check("栏杆", r.Count == 1 && r[0].Measured == "900mm", string.Join(";", r));
Check("栏杆米", Rules.Check("护栏高1.10m", o).Count == 0);
r = Rules.Check("执行《建筑设计防火规范》GB 50016-2006 及 GB50045-95，《民用建筑设计统一标准》GB 50352-2019", o);
Check("作废规范", r.Count == 2 && r.All(x => x.Rule == "引用已作废规范"), string.Join(";", r));
Check("现行规范不报", Rules.Check("GB 50016-2014（2018年版）", o).Count == 0);
Check("两位年份", Rules.FullYear("95") == 1995 && Rules.FullYear("06") == 2006 && Rules.FullYear("2014") == 2014);
Check("缺 55037 提示", Rules.DrawingLevel(new[] { "GB 50016-2014" }) != null && Rules.DrawingLevel(new[] { "GB 50016-2014", "GB 55037-2022" }) == null);
var o2 = AuditOptions.Load(new AuditOptions { Railing = false, DoorMinMm = 1000, StairProfile = "小学校" }.Save());
Check("设置往返", !o2.Railing && o2.DoorMinMm == 1000 && o2.StairProfile == "其他建筑楼梯" || o2.StairProfile == "小学校");
var o3 = new AuditOptions(); o3.ApplyProfile("小学校");
var o4 = AuditOptions.Load(o3.Save());
Check("设置往返楼梯", o4.StairProfile == "小学校" && o4.RiserMaxMm == 150);
Check("JSON 转义", Rules.JsonStr("a\"b\\\n") == "\"a\\\"b\\\\\\n\"");

// 井信息提取
{
    var W = new System.Collections.Generic.List<Thl.Acad.Wells.Txt>
    {
        new Thl.Acad.Wells.Txt { S = "W10", Layer = "井号", X = 100, Y = 0, H = 1 },
        new Thl.Acad.Wells.Txt { S = "W2", Layer = "井号", X = 0, Y = 0, H = 1 },
        new Thl.Acad.Wells.Txt { S = "地面标高 5.20", Layer = "标高", X = 1, Y = -1.5, H = 1 },
        new Thl.Acad.Wells.Txt { S = "井底标高=2.85", Layer = "标高", X = 1, Y = -3, H = 1 },
        new Thl.Acad.Wells.Txt { S = "DN400 i=0.003", Layer = "标高", X = 101, Y = -1.5, H = 1 },
        new Thl.Acad.Wells.Txt { S = "X=3456789.12 Y=512345.67", Layer = "标高", X = 101, Y = -3, H = 1 },
        new Thl.Acad.Wells.Txt { S = "备注甲", Layer = "标高", X = 102, Y = -4, H = 1 },
        new Thl.Acad.Wells.Txt { S = "远处文字", Layer = "标高", X = 500, Y = 500, H = 1 },
        new Thl.Acad.Wells.Txt { S = "道路", Layer = "井号", X = 50, Y = 0, H = 1 },
    };
    var S = new System.Collections.Generic.List<Thl.Acad.Wells.Sym> { new Thl.Acad.Wells.Sym { Layer = "井", X = 2, Y = 2 } };
    S[0].Attrs["井深"] = "2.35";
    var wo = new Thl.Acad.Wells.WellOptions();
    wo.NumberLayers.Add("井号"); wo.ParamLayers.Add("标高"); wo.SymbolLayers.Add("井");
    var rows = Thl.Acad.Wells.WellRules.Extract(W, S, wo);
    Check("井 自然排序", rows.Count == 2 && rows[0].No == "W2" && rows[1].No == "W10", string.Join(",", rows.Select(x => x.No)));
    Check("井 对上符号和属性", rows[0].OnSymbol && rows[0].X == 2 && rows[0].Fields["井深"] == "2.35" && rows[0].Fields["属性:井深"] == "2.35");
    Check("井 参数归属", rows[0].Fields["地面标高"] == "5.20" && rows[0].Fields["井底标高"] == "2.85" && rows[1].Fields["管径"] == "DN400"
          && rows[1].Fields["坡度"] == "0.003" && rows[1].Fields["坐标X"] == "3456789.12" && rows[1].Fields["坐标Y"] == "512345.67", string.Join(";", rows[1].Fields));
    Check("井 其它文字", rows[1].Others.SequenceEqual(new[] { "备注甲" }) && rows[0].Others.Count == 0);
    var tb = Thl.Acad.Wells.WellRules.Table(rows);
    Check("井 表头", tb[0].Take(4).SequenceEqual(new object[] { "序号", "井号", "图上X", "图上Y" }) && tb[0].Contains("地面标高") && tb[0].Contains("附近文字1") && tb.Count == 3);
    var xp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "thl_wells_test.xlsx");
    Thl.Acad.Wells.WellRules.WriteXlsx(xp, "井信息", tb);
    using (var z = System.IO.Compression.ZipFile.OpenRead(xp))
    {
        var sheet = new System.IO.StreamReader(z.GetEntry("xl/worksheets/sheet1.xml").Open()).ReadToEnd();
        Check("井 xlsx", z.GetEntry("xl/workbook.xml") != null && sheet.Contains("W10") && sheet.Contains("<v>5.2</v>"), sheet.Length);
    }
    wo.Sort = "从左到右";
    Check("井 从左到右", Thl.Acad.Wells.WellRules.Extract(W, S, wo)[0].No == "W2");
    Check("井 参数识别", Thl.Acad.Wells.WellRules.ParseParams("污水井 1000×1000 井深2.5m", new System.Collections.Generic.Dictionary<string, string>()) == 3);
}
// ---- 审图云线
{
    var vs = Cloud.Rect(10, 20, 110, 30, 3, 6);
    double area = 0, bx0 = 1e9, by0 = 1e9, bx1 = -1e9, by1 = -1e9;
    bool outside = true;
    for (int i = 0; i < vs.Count; i++)
    {
        var a = vs[i]; var b = vs[(i + 1) % vs.Count];
        area += a.X * b.Y - b.X * a.Y;
        bx0 = Math.Min(bx0, a.X); by0 = Math.Min(by0, a.Y); bx1 = Math.Max(bx1, a.X); by1 = Math.Max(by1, a.Y);
        // 弧顶点 = 弦中点 + 前进方向右侧 × 弓高（正 bulge 是逆时针弧）
        double mx = (a.X + b.X) / 2 + (b.Y - a.Y) / 2 * a.Bulge, my = (a.Y + b.Y) / 2 - (b.X - a.X) / 2 * a.Bulge;
        if (mx > 7 && mx < 113 && my > 17 && my < 33) outside = false;
    }
    Check("云线包住文字且逆时针", area > 0 && bx0 == 7 && by0 == 17 && bx1 == 113 && by1 == 33, $"{area} {bx0} {by0} {bx1} {by1}");
    Check("云线弧朝外", outside);
    Check("云线弧数有上限", Cloud.Rect(0, 0, 100000, 10, 1, 1).Count < 260);
    Check("云线零尺寸不出错", Cloud.Rect(5, 5, 5, 5, 1, 0).Count >= 8);
    var ms = Cloud.Merge(new[] { "A1", "", "B2", "A1" });
    Check("云线按对象合并", ms.Count == 2 && ms[0].Issues.Count == 2 && ms[1].No == 2);
    var nl = Cloud.NoteLines(1, Rules.Check("踏步 180×250", new AuditOptions()), true);
    Check("云线旁注", nl.Count == 2 && nl[0].StartsWith("审1 违规：") && nl[0].Contains("要求 ") && nl[0].Contains("GB 50352"), string.Join(" / ", nl));
    Check("旁注转义", Cloud.MTextEscape(@"a\b{c}") == @"a\\b\{c\}");
}
fail += FrameTests.Run();
fail += TableTests.Run();
fail += PointTests.Run();
fail += TextTests.Run();
fail += BlockTests.Run();
fail += QtyTests.Run();
fail += LayerTests.Run();
fail += PathTests.Run();
fail += CompareTests.Run();
fail += LineTests.Run();
fail += ProfTests.Run();
fail += StampTests.Run();
fail += NoteTests.Run();
Console.WriteLine(fail == 0 ? "\n全部通过" : $"\n{fail} 项失败");
return fail == 0 ? 0 : 1;
