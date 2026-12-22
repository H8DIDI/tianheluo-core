using KaifaTools.AutoSave;
using KaifaTools.BatchUpgrade;
using KaifaTools.DimSplitMerge;
using KaifaTools.MepOpening;

int fail = 0;
void Check(string name, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  得到：" + got)); if (!ok) fail++; }
bool Near(double a, double b, double e = 0.01) => Math.Abs(a - b) < e;

// ───────────── 开洞与套管 ─────────────
{
    Check("套管 DN100 管选 DN150", OpeningMath.PickSleeve(114.3, 10).Dn == 150, OpeningMath.PickSleeve(114.3, 10));
    Check("套管 DN50 管选 DN80", OpeningMath.PickSleeve(60.3, 10).Dn == 80);
    var big = OpeningMath.PickSleeve(820, 25);
    Check("套管 超大管按实际尺寸", big.Dn == 0 && Near(big.Od, 890), big);
    Check("取整", OpeningMath.RoundUp(168.3, 10) == 170 && OpeningMath.RoundUp(170, 10) == 170 && OpeningMath.RoundUp(170.0000001, 10) == 170);

    V3 X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1);
    // 沿 Y 方向的风管 500×300 垂直穿过沿 X 方向的墙
    var sec = OpeningMath.Section(false, 500, 300, X, Z);
    Check("垂直穿墙", OpeningMath.Footprint(new V3(1000, 0, 3000), new V3(1000, 200, 3000), sec, X, Z, 0.34, out var b)
        && Near(b.U0, 750) && Near(b.U1, 1250) && Near(b.V0, 2850) && Near(b.V1, 3150), (b.U0, b.U1, b.V0, b.V1));
    // 平面里斜 45° 穿 200 厚墙：宽 = 500/cos45 + 200
    V3 t = new V3(1, 1, 0).Unit(), side = new V3(1, -1, 0).Unit();
    OpeningMath.Footprint(new V3(0, 0, 3000), new V3(200, 200, 3000), OpeningMath.Section(false, 500, 300, side, Z), X, Z, 0.34, out var d);
    Check("斜穿墙变宽", Near(d.Width, 500 * Math.Sqrt(2) + 200) && Near(d.Height, 300), (d.Width, d.Height));
    Check("贴着墙走的不算", !OpeningMath.Footprint(new V3(0, 0, 0), new V3(5000, 100, 0), sec, X, Z, 0.34, out _));
    // 圆的外切多边形不能比圆小
    OpeningMath.Footprint(new V3(0, 0, 0), new V3(0, 200, 0), OpeningMath.Section(true, 100, 100, X, Z), X, Z, 0.34, out var r);
    Check("圆截面不小于直径", r.Width >= 100 && r.Width < 103, r.Width);
    var g = OpeningMath.Grow(b, 50, 10);
    Check("四周加间隙", Near(g.Width, 600) && Near(g.Height, 400) && Near((g.U0 + g.U1) / 2, 1000), (g.Width, g.Height));

    UvBox Box(double u, double v) => new() { U0 = u, U1 = u + 100, V0 = v, V1 = v + 100 };
    var gr = OpeningMath.Group(new[] { Box(0, 0), Box(150, 0), Box(300, 0), Box(1000, 0) }, 60);
    Check("相近的洞连成一组", gr.Count == 2 && gr[0].Count == 3 && gr[1].SequenceEqual(new[] { 3 }), string.Join("/", gr.Select(x => string.Join(",", x))));
    Check("间距 0 不合并", OpeningMath.Group(new[] { Box(0, 0), Box(50, 0) }, 0).Count == 2);
    Check("斜向净距", Near(Box(0, 0).Gap(Box(130, 140)), 50));
}

// ───────────── 批量升级 ─────────────
{
    Check("备份文件不算", UpgradePlan.IsBackup("a.0001.rvt") && UpgradePlan.IsBackup("a.0123.RFA") && !UpgradePlan.IsBackup("a.2020.1.rvt") && !UpgradePlan.IsBackup("a.rvt"));
    Check("版本文字", UpgradePlan.YearOf("2020") == 2020 && UpgradePlan.YearOf("Autodesk Revit 2018 (Build: 20170223_1515(x64))") == 2018 && UpgradePlan.YearOf(null) == 0 && UpgradePlan.YearOf("乱码") == 0);
    Check("处理方式", UpgradePlan.Decide(2020, 2026, false, false) == FileState.Upgrade && UpgradePlan.Decide(2020, 2026, true, false) == FileState.Exists
        && UpgradePlan.Decide(2026, 2026, false, false) == FileState.Same && UpgradePlan.Decide(2027, 2026, false, false) == FileState.Newer
        && UpgradePlan.Decide(0, 2026, false, false) == FileState.Unreadable && UpgradePlan.Decide(2020, 2026, false, true) == FileState.Open);
    Check("默认目标", UpgradePlan.DefaultTarget(@"D:\族库\", 2026) == @"D:\族库_Revit2026" && UpgradePlan.DefaultTarget(@"D:\", 2026) == @"D:\升级_Revit2026", UpgradePlan.DefaultTarget(@"D:\", 2026));
    Check("包含关系", UpgradePlan.Within(@"D:\a\b", @"d:\A") && UpgradePlan.Within(@"D:\a", @"D:\a\") && !UpgradePlan.Within(@"D:\ab", @"D:\a"));
    Check("相对路径", UpgradePlan.Relative(@"D:\a\b\c.rfa", @"D:\a\") == @"b\c.rfa" && UpgradePlan.Relative(@"D:\c.rfa", @"D:\") == "c.rfa");
}

// ───────────── 尺寸拆分合并 ─────────────
{
    // 参照顺序打乱时要能认出每个参照的位置，等间距、对称的也要认对
    double[][] cases = { new double[] { 0, 3, 5, 9 }, new double[] { 0, 1, 2 }, new double[] { 2, 0, 1 }, new double[] { 1, 0, 2 }, new double[] { 7, -2, 3, 1, 12 }, new double[] { 0, 1, 2, 3, 4 }, new double[] { 2, 4, 0, 3, 1 } };
    foreach (var p in cases)
    {
        var mids = p.Skip(1).Select(x => (x + p[0]) / 2).ToList();
        var got = DimMath.Solve(mids, p.OrderBy(x => x).ToList());
        Check("参照定位 " + string.Join(",", p), got is not null && got.Zip(p, (a, b) => Near(a, b, 1e-6)).All(x => x), got is null ? "null" : string.Join(",", got));
    }
    Check("对不上返回空", DimMath.Solve(new double[] { 1, 2.3 }, new double[] { 0, 1, 5 }) is null);
    var segs = new List<Seg> { new() { A = 0, B = 3 }, new() { A = 3.00001, B = 5 }, new() { A = 8, B = 9 } };
    Check("界线去重，有空隙也行", DimMath.SameMarks(DimMath.Marks(segs), new double[] { 0, 3, 5, 8, 9 }), string.Join(",", DimMath.Marks(segs)));
    Check("最近的中间界线", DimMath.NearestInner(new double[] { 0, 3, 5, 9 }, -10) == 1 && DimMath.NearestInner(new double[] { 0, 3, 5, 9 }, 4.2) == 2 && DimMath.NearestInner(new double[] { 0, 3 }, 1) == -1);
    Check("文字对应到同一段", DimMath.Match(segs, 8, 9) == segs[2] && DimMath.Match(segs, 5, 8) is null);
}

// ───────────── 自动保存 ─────────────
{
    var due = new DateTime(2026, 1, 1, 10, 0, 0);
    Check("随启动：没选过方式就不开", !SavePlan.ResumeOnStartup(0) && !SavePlan.ResumeOnStartup(9) && SavePlan.ResumeOnStartup(1) && SavePlan.ResumeOnStartup(2));
    Check("新文件默认勾选", SavePlan.CheckNew(false, false) && !SavePlan.CheckNew(true, false) && SavePlan.CheckNew(true, true));
    Check("没到点不存", !SavePlan.ShouldFire(due.AddSeconds(-1), due, 100));
    Check("到点但在操作，先等", !SavePlan.ShouldFire(due.AddSeconds(20), due, 1) && SavePlan.ShouldFire(due.AddSeconds(20), due, 5));
    Check("一直不停手也不能无限拖", SavePlan.ShouldFire(due.AddSeconds(301), due, 0));
    string f = @"D:\项目\A 楼.rvt";
    Check("同名不同路径分开放", SavePlan.Folder(f) != SavePlan.Folder(@"E:\A 楼.rvt") && SavePlan.Folder(f) == SavePlan.Folder(@"d:\项目\a 楼.RVT".Replace("a 楼.RVT", "A 楼.rvt")) && SavePlan.Folder(f).StartsWith("A 楼_"), SavePlan.Folder(f));
    Check("备份名", SavePlan.BackupName(f, due) == "A 楼_20260101-100000.rvt", SavePlan.BackupName(f, due));
    var names = new[] { "A 楼_20260101-100000.rvt", "A 楼_20260103-100000.rvt", "A 楼_20260102-100000.rvt", "A 楼_重要.rvt", "别的_20250101-100000.rvt", "A 楼_20240101-100000.rvt.part" };
    Check("只删自己的旧备份", SavePlan.ToDelete(names, f, 2).SequenceEqual(new[] { "A 楼_20260101-100000.rvt" }), string.Join(",", SavePlan.ToDelete(names, f, 2)));
    Check("至少留一份", SavePlan.ToDelete(names, f, 0).Count == 2);
}

Console.WriteLine(fail == 0 ? "\n全部通过" : $"\n{fail} 项失败");
return fail == 0 ? 0 : 1;
