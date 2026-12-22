// 管道纵断面（long-section）读表和排版的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad.LongSec;

static class ProfTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "纵断 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }
    static bool Eq(double a, double b) => Math.Abs(a - b) < 1e-6;
    static List<string[]> R(params string[] l) => l.Select(x => x.Split('|')).ToList();
    static string All(ProfData d) => string.Join(" ", d.Errors.Concat(d.Notes));

    public static int Run()
    {
        _fail = 0; var o = new ProfOptions();
        Check("桩号", Eq(ProfRules.Station("K1+023.5").Value, 1023.5) && Eq(ProfRules.Station("0+030").Value, 30) && Eq(ProfRules.Station("45.2").Value, 45.2) && ProfRules.Station("甲") == null && ProfRules.StaText(1023.5) == "1+023.50" && ProfRules.StaText(999.999) == "1+000.00", ProfRules.StaText(999.999));
        Check("坡度", Eq(ProfRules.SlopeOf("3‰").Value, 0.003) && Eq(ProfRules.SlopeOf("0.3%").Value, 0.003) && Eq(ProfRules.SlopeOf("i=0.003").Value, 0.003) && ProfRules.SlopeOf("缓") == null);
        Check("管径", ProfRules.DiaOf("DN300") == 300 && ProfRules.DiaOf("800×600") == 600 && ProfRules.DiaOf("") == 0);
        var d = ProfRules.Parse(ProfRules.Template(), ProfRules.TemplateCross(), o); var n = d.Nodes;
        Check("模板能读", d.Ok && d.Notes.Count == 0 && n.Count == 4 && n[3].Sta == 105 && n[0].In == 10.2 && n[2].Out == 9.905 && n[3].Out == 9.825 && d.Cross.Count == 1, All(d));

        d = ProfRules.Parse(R("某路污水管||||", "井号|间距(m)|地面标高(m)|管底标高(m)|管径(mm)", "W1|30|5.0|3.0|300", "W2|25|5.0|2.9|", "W3||5.1|2.8|"), null, o); Check("标题行和间距", d.Ok && d.Nodes[2].Sta == 55 && d.Nodes[1].DiaText == "300", All(d));
        d = ProfRules.Parse(R("井号|间距|地面标高|管底标高", "W1||5|3", "W2|25|5|2.9", "W3||5|2.8"), null, o); Check("间距空着要报", !d.Ok && d.Errors[0].Contains("W2"), All(d));
        d = ProfRules.Parse(R("序号|井号|图上X|图上Y|坐标X|坐标Y|地面标高|井底标高|管径", "1|W1|0|0|100|200|5|3|DN300", "2|W2|0|0|130|240|5|2.8|DN300"), null, o); Check("井信息提取的表", d.Ok && Eq(d.Nodes[1].Sta, 50) && d.Notes.Any(x => x.Contains("井底标高")) && d.Notes.Any(x => x.Contains("坐标")), All(d));
        d = ProfRules.Parse(R("井号|图上X|图上Y|地面标高|管底标高", "W1|0|0|5|3", "W2|30000|40000|5|2.8"), null, new ProfOptions { MmCoord = true }); Check("图上坐标毫米", d.Ok && Eq(d.Nodes[1].Sta, 50), All(d));
        d = ProfRules.Parse(R("井号|桩号|地面标高|管底标高|管径|坡度", "W1|0|5|3|300|0.01", "W2|30|5|2.9|300|", "W3|20|5|abc||"), null, o); Check("错误指到行", !d.Ok && d.Errors.Count == 1 && d.Errors[0].Contains("第 4 行（W3）"), All(d));
        d = ProfRules.Parse(R("井号|桩号|地面标高|管底标高|管径|坡度", "W1|0|5|3|300|0.01", "W2|30|5|2.9|300|", "W3|60|5|2.95||"), null, o); Check("坡度不符和倒坡", d.Ok && d.Notes.Count == 2 && d.Notes[0].Contains("对不上") && d.Notes[1].Contains("倒坡"), All(d));
        d = ProfRules.Parse(R("井号|桩号|地面标高|管底标高", "W1|30|5|3", "W2|30|5|2.9"), null, o); Check("桩号不递增", !d.Ok, All(d));
        Check("没有表头", !ProfRules.Parse(R("a|b", "1|2"), null, o).Ok);

        var s = ProfRules.Spread(new double[] { 0, 1, 1, 20 }, 4); Check("挤的让开", Eq(s[1] - s[0], 4) && Eq(s[2] - s[1], 4) && Eq(s[1], 2.0 / 3) && s[3] == 20, string.Join(",", s));
        Check("不挤不动", ProfRules.Spread(new double[] { 0, 5, 10 }, 4).SequenceEqual(new double[] { 0, 5, 10 }));
        var many = Enumerable.Range(0, 11).Select(i => new Node { Sta = i * 50, Name = "W" + i, Ground = 5 - i * 0.02, In = 3 - i * 0.1, Out = 3 - i * 0.1, Dia = 300, DiaText = "DN300" }).ToList();
        var pt = ProfRules.Parts(many, 500, 400); Check("太长分段", pt.Count == 3 && pt[0] == (0, 4) && pt[1] == (4, 8) && pt[2] == (8, 10), string.Join(" ", pt)); Check("一段本来就超长", ProfRules.Parts(many, 500, 50).Count == 10 && ProfRules.Parts(many, 500, 0).Count == 1);

        d = new ProfData { Nodes = many }; var p = ProfRules.Layout(d, o); var pipe = p.First(x => x.Layer == ProfRules.LPipe).Pts; Check("管线坡度按比例画", Eq((pipe[1] - pipe[3]) / 0.1, 10) && Eq(pipe[2] - pipe[0], 98), string.Join(",", pipe));
        Check("文字都在", new[] { "地面标高(m)", "管底标高(m)", "埋深(m)", "3.000", "0+050.00", "W10", "i=0.002", "50.00" }.All(t => p.Any(x => x.Text == t)), string.Join(" ", p.Where(x => x.Text != null).Select(x => x.Text).Distinct()));
        o.MaxLen = 400; var q = ProfRules.Layout(d, o); Check("分段后三块不叠", q.Count(x => x.Text == "桩号") == 3 && q.Where(x => x.Text == "桩号").Select(x => x.Pts[1]).Distinct().Count() == 3 && q.Any(x => x.Text == "（3/3）"));
        return _fail;
    }
}
