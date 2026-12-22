// 图框批量打印（frame-plot）水印和签名位置的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad.Frames;

static class StampTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "签名 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }
    static bool Eq(double a, double b) => Math.Abs(a - b) < 1e-6;

    public static int Run()
    {
        _fail = 0; var f = new Frame { X0 = 1000, Y0 = 0, X1 = 1000 + 42000, Y1 = 29700, Scale = 100 };
        FrameText T(string s, double x, double y, string sp = "") => new FrameText { S = s, X0 = x, X1 = x + 1000, Y0 = y, Y1 = y + 300, Space = sp };
        var ts = new List<FrameText> { T("设计", 5000, 20000), T("设 计：", 38000, 2000), T("设计说明", 39000, 1000), T("校对 CHECKED", 38000, 1500), T("审核", 90000, 1000), T("审核", 38000, 1000, "布局1") }; var miss = new List<string>();
        var it = new[] { new StampItem { Label = "设计", W = 20, Dx = 3, Dy = 1 }, new StampItem { Label = "校对" }, new StampItem { Label = "审核" }, new StampItem { W = 30, Dx = 5, Dy = 6 } };
        var p = StampRules.Place(f, ts, it, miss);
        Check("取图签里那个设计", p.Count == 3 && Eq(p[0].X, 39300) && Eq(p[0].Y, 2250) && Eq(p[0].W, 2000), p[0].X + "," + p[0].Y);
        Check("中英对照", Eq(p[1].X, 39200)); Check("别的图框和布局里的不算", miss.SequenceEqual(new[] { "审核" })); Check("右下角", p[2].Bottom && Eq(p[2].X, 43000 - 3500) && Eq(p[2].Y, 600));
        Check("不认识的图幅", Eq(StampRules.Unit(new Frame { X1 = 840, Y1 = 100 }), 2)); var w = StampRules.Water(f, "仅供审查"); Check("水印", Eq(w.x, 22000) && w.h > 0 && w.h <= 29700 * 0.2 + 1e-6 && w.rot > 0.5 && w.rot < 0.7, w);
        var s = StampSet.Load(new StampSet { On = true, Water = "内部|使用", Items = it.ToList() }.Save()); Check("设置存取", s.Any && s.Water == "内部 使用" && s.Items.Count == 4 && s.Items[0].W == 20 && s.Items[3].Label == "" && !StampSet.Load("").Any);
        return _fail;
    }
}
