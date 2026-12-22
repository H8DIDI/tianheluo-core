// 图框批量打印（frame-plot）纯计算部分的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad.Frames;

static class FrameTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "图框 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    static Cand C(double x, double y, double w, double h, string block = "", string layer = "0", string space = "") => new Cand { X0 = x, Y0 = y, X1 = x + w, Y1 = y + h, Block = block, Layer = layer, Space = space };
    static FrameText T(double x, double y, string s, double h, string tag = "", string space = "") =>
        new FrameText { X0 = x, Y0 = y, X1 = x + s.Sum(c => c > 255 ? h : h * 0.7), Y1 = y + h, S = s, Tag = tag, Space = space };

    /// <summary>右下角图签：标签在左、值在右。</summary>
    static IEnumerable<FrameText> Title(double x, double y, double k, string no, string name)
    {
        yield return T(x + 660 * k, y + 40 * k, "图  名", 4 * k); yield return T(x + 690 * k, y + 40 * k, name, 5 * k);
        yield return T(x + 660 * k, y + 25 * k, "图  号", 4 * k); yield return T(x + 690 * k, y + 25 * k, no, 4 * k);
        yield return T(x + 740 * k, y + 25 * k, "日期", 4 * k); yield return T(x + 760 * k, y + 25 * k, "2026.12", 4 * k);
        yield return T(x + 660 * k, y + 12 * k, "比例", 4 * k); yield return T(x + 690 * k, y + 12 * k, "1:100", 4 * k);
    }

    public static int Run()
    {
        _fail = 0;
        FrameRules.Match M(double w, double h, bool ps = false, string hint = "", double sc = 0) => FrameRules.MatchPaper(w, h, ps, hint, sc).FirstOrDefault();
        var m = M(84100, 59400);
        Check("A1 1:100", m.Paper.Name == "A1" && Math.Abs(m.Scale - 100) < 0.1 && m.Std, m?.Paper.Name + m?.Scale);
        m = M(420, 297, true);
        Check("布局 A3 1:1", m.Paper.Name == "A3" && Math.Abs(m.Scale - 1) < 0.01);
        m = M(420.5, 297, false);
        Check("半米单位不误判", m.Paper.Name == "A3" && m.Scale > 0.9);
        m = M(84100, 59400, false, "A3图框");
        Check("块名写了 A3", m.Paper.Name == "A3" && Math.Abs(m.Scale - 200) < 0.5, m.Paper.Name);
        m = M(84100, 59400, false, "", 200);
        Check("图签写了 1:200", m.Paper.Name == "A3" && Math.Abs(m.Scale - 200) < 0.5, m.Paper.Name);
        m = M(594, 420.5);
        Check("米单位 1:1000 或 A2 1:1", m.Std);
        m = M(105100, 59400);
        Check("A1 加长", m.Paper.Name == "A1加长1051" && m.Std, m.Paper.Name);
        m = M(80600, 57400);
        Check("只有内框", m != null && m.Inner && m.Paper.Name == "A1" && Math.Abs(m.Scale - 100) < 0.1, m?.Paper.Name);
        Check("普通矩形不认", M(1000, 1000) == null && M(3000, 1000) == null);

        // 两行三列图框块，外面还圈了一个大框；每张里有内框和一个 A3 大小的详图框
        var cs = new List<Cand>(); var ts = new List<FrameText>();
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 3; c++)
            {
                double x = c * 90000, y = -r * 65000;
                cs.Add(C(x, y, 84100, 59400, "TK-A1")); cs.Add(C(x + 2500, y + 1000, 80600, 57400, "TK-A1"));
                cs.Add(C(x + 5000, y + 20000, 42000, 29700, "", "详图"));
                ts.AddRange(Title(x, y, 100, "S-" + (r * 3 + c + 1), "一层平面图" + (r * 3 + c + 1)));
            }
        cs.Add(C(-5000, -70000, 84100 * 3.4, 59400 * 3.4, "", "外圈"));
        var fs = FrameRules.Detect(cs, ts);
        Check("只留 6 个图框", fs.Count == 6 && fs.All(f => f.Use && f.Paper == "A1" && f.ScaleText == "1:100"), string.Join(";", fs.Select(f => f.Paper + f.ScaleText + f.Basis)));
        var so = FrameRules.Sort(fs, FrameRules.Orders[0], null);
        Check("先左右再上下", string.Join(",", so.Select(f => f.Number)) == "S-1,S-2,S-3,S-4,S-5,S-6", string.Join(",", so.Select(f => f.Number)));
        Check("先上下再左右", string.Join(",", FrameRules.Sort(fs, FrameRules.Orders[1], null).Select(f => f.Number)) == "S-1,S-4,S-2,S-5,S-3,S-6");
        Check("图名", so[1].Title == "一层平面图2", so[1].Title);

        // 图签：标签在上、值在下，图名两行，双语标签，另一格是空的
        var t2 = new List<FrameText> { T(0, 100, "图名 TITLE", 3), T(0, 90, "地下一层给排水", 5), T(4, 82, "平面布置图", 5), T(0, 60, "图号 DWG.NO.", 3), T(60, 60, "版次", 3), T(2, 50, "PS-B1-01", 5), T(62, 50, "A", 5) };
        FrameRules.ReadTitle(t2, out var no, out var ti, out _, out var titled);
        Check("上下格式的图签", no == "PS-B1-01" && ti == "地下一层给排水 平面布置图" && titled, no + "|" + ti);
        FrameRules.ReadTitle(new List<FrameText> { T(0, 0, "图号：结施-05", 3), T(0, 9, "X-1", 3, "DWG_NO"), T(0, 20, "基础图", 3, "图名") }, out no, out ti, out _, out _);
        Check("块属性优先", no == "X-1" && ti == "基础图", no + "|" + ti);
        FrameRules.ReadTitle(new List<FrameText> { T(0, 0, "图号：结施-05", 3), T(0, 30, "说明：图号以目录为准", 3) }, out no, out _, out _, out _);
        Check("标签和值写在一起", no == "结施-05", no);
        FrameRules.ReadTitle(new List<FrameText> { T(0, 0, "钢筋混凝土", 3) }, out _, out _, out _, out titled);
        Check("没有图签", !titled);

        // 四条散线
        var rs = FrameRules.RectsFromLines(new List<Seg> {
            new Seg { X0 = 0, Y0 = 0, X1 = 42000, Y1 = 0 }, new Seg { X0 = 42000, Y0 = 29700, X1 = 0, Y1 = 29700 }, new Seg { X0 = 0, Y0 = 29700, X1 = 0, Y1 = 0 }, new Seg { X0 = 42000, Y0 = 0, X1 = 42000, Y1 = 29700 },
            new Seg { X0 = 0, Y0 = 10000, X1 = 42000, Y1 = 10000 }, new Seg { X0 = 0, Y0 = 0, X1 = 42000, Y1 = 29700 } });
        Check("四条线拼的框", rs.Any(s => s.Y0 == 0 && s.Y1 == 29700) && rs.Count < 4, rs.Count);

        // 样例：非标准大小
        var odd = new List<Cand> { C(0, 0, 500, 200, "", "框"), C(600, 0, 500, 200, "", "框"), C(600, 300, 100, 200, "", "框"), C(0, 300, 500, 200, "", "别的") };
        var of = FrameRules.Detect(odd, new List<FrameText>(), odd[0]);
        Check("样例按图层和大小找", of.Count == 2 && of.All(f => f.Paper == "" && f.Use), of.Count);
        FrameRules.SetPaper(of[0], "A3");
        Check("手选图幅放得下", of[0].Paper == "A3" && Math.Abs(of[0].Scale - 500.0 / 420) < 1e-6 && !of[0].StdScale);

        // 只有内框：外扩到纸边
        var inn = FrameRules.Detect(new List<Cand> { C(2500, 1000, 80600, 57400, "", "框") }, new List<FrameText>());
        Check("内框外扩", inn.Count == 1 && Math.Abs(inn[0].W - 84100) < 1 && Math.Abs(inn[0].H - 59400) < 1 && Math.Abs(inn[0].X0) < 1, inn.Count == 1 ? inn[0].W + "x" + inn[0].H : "");

        // 图里只有一部分框带图签：不带的默认不打
        var part = FrameRules.Detect(new List<Cand> { C(0, 0, 84100, 59400), C(100000, 0, 42000, 29700) }, Title(0, 0, 100, "A-1", "图").ToList());
        Check("没图签的默认不选", part.Count == 2 && part.Count(f => f.Use) == 1);

        Func<string, string> safe = s => s.Replace("/", "_");
        var nm = FrameRules.Names("{图号} {图名}", new List<Frame> { new Frame { Number = "S/1", Title = "图" }, new Frame { Number = "S/1", Title = "图" }, new Frame(), new Frame { Title = "只有图名" } }, "总图", safe);
        Check("文件名", nm[0] == "S_1 图" && nm[1] == "S_1 图(2)" && nm[2] == "总图_03" && nm[3] == "只有图名", string.Join("|", nm));

        var media = new List<string> { "ISO_A1_(841.00_x_594.00_MM)", "ISO_full_bleed_A1_(594.00_x_841.00_MM)", "ISO_full_bleed_A1_(841.00_x_594.00_MM)", "ISO_A3_(420.00_x_297.00_MM)" };
        Check("选无边距同方向的纸", FrameRules.FindMedia(media, 841, 594, out var fb) == 2 && fb);
        Check("只有带边距的", FrameRules.FindMedia(media, 297, 420, out fb) == 3 && !fb);
        Check("没有加长纸", FrameRules.FindMedia(media, 1051, 594, out _) == -1);
        Check("实体打印机按名字", FrameRules.FindMediaByName(new List<string> { "A3+ 超大", "A3 旋转", "A3", "SRA3" }, "A3") == 2);
        return _fail;
    }
}
