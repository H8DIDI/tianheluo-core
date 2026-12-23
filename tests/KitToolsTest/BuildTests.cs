using KaifaTools.FormPanel;
using KaifaTools.FormShore;
using KaifaTools.Kit;
using KaifaTools.PanelNest;
using KaifaTools.PingfaMark;
using KaifaTools.PrecastRate;
using KaifaTools.PrecastSplit;
using KaifaTools.QuotaPrice;
using KaifaTools.Scaffold;
using KaifaTools.Sim4D;
using KaifaTools.SiteLayout;
using KaifaTools.TowerCrane;

/// <summary>施工、装配式、平法类插件的纯计算核对。</summary>
static class BuildTests
{
    static int _fail;
    static void Check(string name, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  得到：" + got)); if (!ok) _fail++; }
    static void Near(string name, double got, double want, double rel = 0.01) => Check(name, Math.Abs(got - want) <= Math.Abs(want) * rel + 1e-9, got + "，应为 " + want);
    static bool Throws(Action a) { try { a(); return false; } catch (KitException) { return true; } }

    public static int Run()
    {
        // 脚手架：φ48.3×3.6 的截面特性是规范附录 B 给的 506 mm²、5260 mm³、15.9 mm、3.97 kg/m
        var t = ScaffoldMath.Tube(48.3, 3.6); Near("钢管面积", t.A, 506, 0.005); Near("钢管抵抗矩", t.W, 5260, 0.005); Near("回转半径", t.R, 15.9, 0.005); Near("每米重", t.KgM, 3.97, 0.005); Near("φ λ=150", ScaffoldMath.Phi(150), 0.308); Near("φ λ=250", ScaffoldMath.Phi(250), 0.117); Near("μ 两步三跨 1.05", ScaffoldMath.Mu(1050, 2), 1.5);
        var sq = new List<P2> { new(0, 0), new(12000, 0), new(12000, 9000), new(0, 9000) }; var set = new ScaffoldMath.Set { Height = 11000 }; var sc = ScaffoldMath.Make(sq, set); double inX = sc.Where(b => b.Kind == "内立杆").Min(b => b.A.X); Near("内立杆离墙 300", inX, -300); Near("外立杆再出去 1050", sc.Where(b => b.Kind == "外立杆").Min(b => b.A.X), -1350);
        Check("立杆间距不超过纵距", MaxGap(sc.Where(b => b.Kind == "内立杆" && Math.Abs(b.A.Y + 300) < 1).Select(b => b.A.X)) <= 1501); Check("外排在转角也不超过纵距", MaxGap(sc.Where(b => b.Kind == "外立杆" && Math.Abs(b.A.Y + 1350) < 1).Select(b => b.A.X)) <= 1501, MaxGap(sc.Where(b => b.Kind == "外立杆" && Math.Abs(b.A.Y + 1350) < 1).Select(b => b.A.X))); Check("立杆没有重复", sc.Where(b => b.Kind.EndsWith("立杆")).GroupBy(b => (Math.Round(b.A.X), Math.Round(b.A.Y))).All(g => g.Count() == 1)); Check("都在墙外", sc.All(b => !(b.A.X > 1 && b.A.X < 11999 && b.A.Y > 1 && b.A.Y < 8999)));
        var ck = ScaffoldMath.Check(set, 3, 1, 0.3, 1, 1, 12, 120, 0.2); Check("常规 11 m 架子验算满足", ck.All(x => x.Value <= x.Limit), string.Join(";", ck)); Check("步距加大应力变大", ScaffoldMath.Check(new ScaffoldMath.Set { Height = 11000, H = 2000 }, 3, 1, 0.3, 1, 1, 8, 120, 0.2)[1].Value > ck[1].Value); Check("开口折线也能搭", ScaffoldMath.Make(sq, new ScaffoldMath.Set { Closed = false, Height = 9000 }).Count > 50);

        // 支架
        var hole = new List<IList<P2>> { sq, new[] { new P2(4000, 3000), new(7000, 3000), new(7000, 6000), new(4000, 6000) } }; var sh = ShoreMath.Make(hole, 0, 3000, new ShoreMath.Set(), new P2(1, 0)); Check("洞里没有立杆", sh.Where(b => b.Kind == "立杆").All(b => !(b.A.X > 4000 && b.A.X < 7000 && b.A.Y > 3000 && b.A.Y < 6000))); Check("水平杆不穿洞", sh.Where(b => b.Kind == "水平杆").All(b => { var m = (b.A + b.B) * 0.5; return !(m.X > 4000 && m.X < 7000 && m.Y > 3000 && m.Y < 6000) || (b.B - b.A).Len < 1; })); Check("净高不够要报错", Throws(() => ShoreMath.Make(hole, 0, 700, new ShoreMath.Set(), new P2(1, 0))));
        { var r = ShoreMath.Check(new ShoreMath.Set { Arm = 200 }, 120, 2.5, 15, 50, 90, 3, 900, 900); double qd = 1.3 * (25.1 * 0.12 + 0.3) + 3.75; Near("面板应力 0.1ql²/W", r[0].Value, 0.1 * qd * 40000 / 37500); Check("120 板 900 间距满足", r.All(x => x.Value <= x.Limit), string.Join(";", r)); }

        // 塔吊
        var tb = CraneMath.Table(new[] { "20 5.8", "3 8", "60 1.4", "15 8" }); Near("插值", CraneMath.Cap(tb, 17.5), 6.9); Near("超出臂长", CraneMath.Cap(tb, 61), 0); Check("群塔高差不够", CraneMath.Pair(70, 60, 40, 60, 45, 8).Contains("不够")); Check("塔身太近", CraneMath.Pair(55, 60, 40, 60, 60, 8).Contains("太近")); Check("不重叠", CraneMath.Pair(130, 60, 40, 60, 40, 8) == "不重叠"); Check("塔吊外形", CraneMath.Shape(0, 0, 0, 40, 60, 13, 8, 0, 5500).Max(b => b.B.X) > 59000);
        Check("活动房两层有外廊", SiteMath.House(default, 0, 0, 4, 2, 3640, 5460, 2900).Any(b => b.Kind == "栏杆")); Check("围挡", SiteMath.Fence(sq, 0, 2500, 3000, 50).Count(b => b.Kind == "围挡面板") == 3);

        // 配板
        double[] al = { 400, 350, 300, 250, 200, 150, 100 }; Check("1950 刚好拼满", PanelMath.Fit(1950, al).Sum() == 1950 && PanelMath.Fit(1950, al).Count == 5, string.Join(",", PanelMath.Fit(1950, al))); Check("1030 剩 30 非标", PanelMath.Fit(1030, al).Last() == 30, string.Join(",", PanelMath.Fit(1030, al))); Near("长墙总长不变", PanelMath.Fit(23456, al).Sum(), 23456, 1e-9); { var p = PanelMath.Tile(new List<IList<P2>> { sq }, al, new[] { 2700.0, 1200, 900 }); Near("铺满整面", p.Sum(x => x.W * x.H), 12000.0 * 9000, 1e-9); }

        // 拆分：8000 宽，最大 2400，缝 300 → 3 块 (8000−600)/3=2466>2400 → 4 块 (8000−900)/4=1775 → 模数 50 取 1750，末块 1850
        { var s = SplitMath.Cut(8000, 2400, 1200, 300, true, 50); Check("等宽拆 4 块", s.Count == 4 && s[0].B == 1750 && Math.Abs(s[3].B - 8000) < 1e-6, string.Join(";", s)); s = SplitMath.Cut(8000, 2400, 1200, 300, false, 0); Check("都不超宽、到头", s.All(x => x.B - x.A <= 2400.5) && Math.Abs(s.Last().B - 8000) < 1e-6); s = SplitMath.Cut(5100, 2400, 1200, 0, false, 0); Check("末块太小时平分", s.Count == 3 && Math.Abs(s[2].B - s[2].A - (s[1].B - s[1].A)) < 1e-6 && Math.Abs(s[2].B - 5100) < 1e-6, string.Join(";", s)); }

        // 装配率：只有竖向 50%、水平 75%、全装修 → 20+10×15/45=23.33，15，6 → 44.33
        { var l = RateMath.Items.Select(i => (i, i.Key switch { "q1a" => 50.0, "q1b" => 75, "q3" => 100, _ => 0 }, false)).ToList(); Near("装配率", RateMath.Rate(l), 44.33); Near("不参评扣分母", RateMath.Rate(l.Select(x => (x.i, x.Item2, x.i.Key == "q3b"))), 44.333 / 94 * 100); Near("满分 100", RateMath.Items.Sum(i => i.B), 100); Check("低于下限 0 分", RateMath.Score(RateMath.Items[0], 34) == 0 && RateMath.Score(RateMath.Items[0], 35) == 20); }

        // 排料
        { var ps = Enumerable.Range(0, 40).Select(i => new NestMath.Part { W = 300 + i * 37 % 700, H = 200 + i * 53 % 900 }).ToList(); var (b, l) = NestMath.Run(ps, 2440, 1220, 3, 10); Check("每块都排了一次", b.SelectMany(x => x.Puts).Select(x => x.I).OrderBy(x => x).SequenceEqual(Enumerable.Range(0, 40)) && l.Count == 0); Check("不越界", b.All(x => x.Puts.All(p => p.X >= 10 - 1e-6 && p.Y >= 10 - 1e-6 && p.X + p.W <= 2430.01 && p.Y + p.H <= 1210.01))); Check("不重叠且留锯缝", b.All(x => x.Puts.All(p => x.Puts.All(q => p.I == q.I || p.X + p.W + 2.99 <= q.X || q.X + q.W + 2.99 <= p.X || p.Y + p.H + 2.99 <= q.Y || q.Y + q.H + 2.99 <= p.Y)))); Check("四块四分之一排一张", NestMath.Run(Enumerable.Repeat(new NestMath.Part { W = 1220, H = 610 }, 4).ToList(), 2440, 1220, 0, 0).Boards.Count == 1); Check("太大的单列", NestMath.Run(new[] { new NestMath.Part { W = 3000, H = 100 } }, 2440, 1220, 0, 0).Left.Count == 1); }
        { var bs = Enumerable.Range(0, 30).Select(i => new KaifaTools.TruckLoad.LoadMath.Box { L = 3000 + i % 4 * 500, W = 2000, H = 60, Kg = 900 }).ToList(); var (tr, l) = KaifaTools.TruckLoad.LoadMath.Run(bs, 13000, 2500, 2700, 30000, 6, 100, 100); Check("装车不丢件", tr.Sum(x => x.Puts.Count) == 30 && l.Count == 0); Check("不超重不超高不超长", tr.All(x => x.Kg <= 30000 && x.Top <= 2700 && x.Puts.All(p => p.X + p.L <= 13000 && p.Y + p.W <= 2500))); Check("层数不超", tr.All(x => x.Layers <= 6)); Check("一车能装下", tr.Count == 1 || tr.Sum(x => x.Kg) > 27000 || tr.Count == 2, tr.Count); }

        // 平法
        Check("空行去掉", PingfaMath.Fill("{编号}({跨|1})\n{腰筋}\n{b}×{h}", k => k switch { "编号" => "KL1", "b" => "300", "h" => "600", _ => "" }) == "KL1(1)\n300×600"); Near("4C20", PingfaMath.Area("4C20"), 1256.6); Near("2C25+3C20", PingfaMath.Area("2C25+3C20"), 1924.2); Check("箍筋不算面积", PingfaMath.Area("C10@100/200(2)") == 0); Check("写法检查", new[] { "4C20", "2C25+3C20", "C8@100/200(2)", "8C22 4/4", "G4C12", "2C20+(2C12)", "12Φ22" }.All(s => PingfaMath.Bad(s) == "") && PingfaMath.Bad("4C") != "" && PingfaMath.Bad("四根") != "", string.Join(";", new[] { "4C20", "2C25+3C20", "C8@100/200(2)", "8C22 4/4", "G4C12", "2C20+(2C12)", "12Φ22" }.Where(s => PingfaMath.Bad(s) != ""))); Check("符号替换", PingfaMath.Sym("KL1 4C20 C8@100(2)", true) == "KL1 4Φ20 Φ8@100(2)", PingfaMath.Sym("KL1 4C20 C8@100(2)", true));

        // 进度表
        { var bad = new List<string>(); var ts = SimMath.Read(Csv.Parse("任务,开始,完成,楼层,类别\r\n基础,2026-01-01,2026/1/10,,\r\n柱,2026年1月11日,2026-01-15,1F,结构柱\r\n错,abc,2026-01-01,,\r\n"), bad); Check("读进度表", ts.Count == 2 && bad.Count == 1 && ts[1].Level == "1F"); Check("状态", SimMath.State(ts[0].A, ts[0].B, new DateTime(2026, 1, 10)) == 1 && SimMath.State(ts[0].A, ts[0].B, new DateTime(2026, 1, 11)) == 2); Check("按工期算完成", SimMath.Read(Csv.Parse("name,start,工期\r\nA,2026-01-01,5 天\r\n"), bad)[0].B == new DateTime(2026, 1, 5)); Check("最后一帧全部完成", SimMath.Days(ts, 4).Last() == new DateTime(2026, 1, 16)); Check("网页转义", !SimMath.Html(new[] { ("a.png", DateTime.Today, "</script>") }, "<b>").Contains("</script>\"")); }

        // 套价：35 m³、10m³ 单位
        { var bad = new List<string>(); var q = PriceMath.Read(Csv.Parse("编号,名称,单位,人工费,材料费,机械费,类别,关键字\r\nA1,墙,10m3,100,400,20,墙,砖|块\r\nA2,门,樘,60,900,,门,\r\nA3,坏,公里,1,1,1,,\r\n"), bad); Check("读定额", q.Count == 2 && q[0].Factor == 10 && q[0].Unit == "m³" && q[1].Unit == "个" && bad.Count == 1); var f = PriceMath.Fees(100, 400, 20, 10, 5, 20, 5, 9); Near("取费", f.Last().V, (520 + 26 + 12 + 6 + 20) * 1.09); }
        return _fail;
    }
    static double MaxGap(IEnumerable<double> v) { var l = v.OrderBy(x => x).ToList(); return Enumerable.Range(1, l.Count - 1).Max(i => l[i] - l[i - 1]); }
}

/// <summary>造族、排布、户型、资产类插件的核对。</summary>
static class LayoutTests
{
    static int _fail;
    static void Check(string name, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  得到：" + got)); if (!ok) _fail++; }
    static bool Throws(Action a) { try { a(); return false; } catch (KitException) { return true; } }
    static void In(string n, BarList l, double x0, double x1, double z0, double z1) { double Lo(Func<BarItem, double> f) => l.Min(f); var b = l.Where(q => Math.Abs(q.A.X - q.B.X) < 1e-6 && Math.Abs(q.A.Y - q.B.Y) < 1e-6).ToList(); Check(n + "不出界", b.All(q => q.A.X - q.W / 2 >= x0 - 0.01 && q.A.X + q.W / 2 <= x1 + 0.01 && Math.Min(q.A.Z, q.B.Z) >= z0 - 0.01 && Math.Max(q.A.Z, q.B.Z) <= z1 + 0.01)); _ = Lo(q => q.W); }

    public static int Run()
    {
        for (int i = 0; i < KaifaTools.DoorWinMaker.DoorMath.Doors.Length; i++) In("门 " + KaifaTools.DoorWinMaker.DoorMath.Doors[i], KaifaTools.DoorWinMaker.DoorMath.Door(new() { W = 1800, H = 2400, Style = i, Trans = 400 }), -900, 900, 0, 2400);
        { var w = KaifaTools.DoorWinMaker.DoorMath.Window(new() { W = 1800, H = 1500, Fd = 70, Cols = 2, Rows = 2, Open = "TT FF", Trans = 400 }); In("窗", w, -900, 900, 0, 1500); Check("推拉格两扇、固定格直接装玻璃", w.Count(b => b.Kind == "玻璃") == 4 && w.Count(b => b.Kind == "窗扇") == 8, w.Count(b => b.Kind == "窗扇")); Check("分格太密要报错", Throws(() => KaifaTools.DoorWinMaker.DoorMath.Window(new() { W = 900, Cols = 8 }))); }
        { var s = new KaifaTools.CabinetMaker.CabinetMath.Set { W = 900, D = 580, H = 850, Top = 40, Doors = 2, Shelves = 1, Drawers = 1, Cols = 1 }; var (l, cu) = KaifaTools.CabinetMaker.CabinetMath.Make(s); In("柜体", l, 0, 900, 0, 850); double V(string k) => l.Where(b => b.Kind == k).Sum(b => b.W * b.H * b.Len); double C(string k) => cu.Where(x => x.Name == k).Sum(x => x.L * x.W * x.T * x.N); foreach (var k in new[] { "侧板", "顶底板", "背板", "踢脚板", "柜门", "抽屉面板", "台面" }) Check($"开料和实体一致：{k}", Math.Abs(V(k) - C(k)) < 0.005 * V(k) + 1, V(k) + " / " + C(k)); Check("抽屉超高要报错", Throws(() => KaifaTools.CabinetMaker.CabinetMath.Make(new() { Drawers = 8 }))); }
        for (int i = 0; i < KaifaTools.ProfileMaker.ProfMath.Kinds.Length; i++) { var k = KaifaTools.ProfileMaker.ProfMath.Kinds[i]; var p = KaifaTools.ProfileMaker.ProfMath.Make(i, k.D); bool simple = true; foreach (var q in p) for (int a = 0; a < q.Count; a++) for (int b = a + 2; b < q.Count; b++) if (!(a == 0 && b == q.Count - 1) && Geo.Hit(q[a], q[(a + 1) % q.Count] - q[a], q[b], q[(b + 1) % q.Count] - q[b], out double s, out double t) && s is > 0 and < 1 && t is > 0 and < 1) simple = false; Check($"轮廓不自交：{k.N}", simple && Math.Abs(Geo.Area(p[0])) > 1); }
        { var h = KaifaTools.ProfileMaker.ProfMath.Make(6, new[] { 300, 150, 6.5, 9.0 })[0]; Check("H300×150×6.5×9 面积", Math.Abs(Math.Abs(Geo.Area(h)) - (2 * 150 * 9 + 282 * 6.5)) < 0.01, Geo.Area(h)); }

        { var ns = KaifaTools.PlanGen.PlanMath.Read(new[] { "办公室 25㎡ 6", "会议室,45,2", "库房\t12" }); Check("读面积表", ns.Count == 9 && ns[0].Name == "办公室1" && ns[8].Name == "库房"); var r = KaifaTools.PlanGen.PlanMath.Corridor(ns, 6000, 2000, true, 0, 900); Check("走廊排法面积准确", r.Where(x => x.Want > 0).All(x => Math.Abs(x.Area - x.Want) < 1e-6)); Check("房间不重叠", No(r)); var t = KaifaTools.PlanGen.PlanMath.Tree(ns, 1.5); Check("方块图面积准确且不重叠", t.All(x => Math.Abs(x.Area - x.Want) < 1e-6) && No(t) && t.Count == 9); double W = t.Max(x => x.X1) - t.Min(x => x.X0), H = t.Max(x => x.Y1) - t.Min(x => x.Y0); Check("方块图铺满", Math.Abs(W * H / 1e6 - ns.Sum(n => n.Area)) < 1e-6 && Math.Abs(W / H - 1.5) < 1e-6);
          var w = KaifaTools.PlanGen.PlanMath.Walls(r); Check("墙合并后不重叠", w.All(a => w.All(b => a.Equals(b) || !Over(a, b)))); Check("门在走廊墙上", r.Where(x => x.Door != null).All(x => w.Any(q => Geo.Dist(x.Door!.Value, q.A, q.B, out _) < 1 && Math.Abs(q.A.Y - q.B.Y) < 1))); Check("开间放不下门要报错", Throws(() => KaifaTools.PlanGen.PlanMath.Corridor(ns, 20000, 2000, true, 0, 900))); }

        // 车位：40×16.5 m 场地，不留边。一个模块正好 5.3+5.5+5.3=16.1，每排 40/2.4=16 → 32 个
        { var b = new List<P2> { new(0, 0), new(40000, 0), new(40000, 16500), new(0, 16500) }; var s = new KaifaTools.ParkingGen.ParkMath.Set { Margin = 0, Step = 100 }; var r = KaifaTools.ParkingGen.ParkMath.Best(b, Array.Empty<IList<P2>>(), s); Check("40×16.5 排 32 个", r.Cars.Count == 32, r.Cars.Count); Check("车位都在场地里", r.Cars.All(q => q.All(p => p.X > -1 && p.X < 40001 && p.Y > -1 && p.Y < 16501))); var hole = new List<IList<P2>> { new[] { new P2(19000, 2000), new(19700, 2000), new(19700, 2600), new(19000, 2600) } }; var r2 = KaifaTools.ParkingGen.ParkMath.Best(b, hole, s); Check("有柱子会少，且避开柱子", r2.Cars.Count == 31 && r2.Cars.All(q => KaifaTools.ParkingGen.ParkMath.In(q, b.Select(p => new P2(p.X == 0 ? -1 : p.X + 1, p.Y == 0 ? -1 : p.Y + 1)).ToList(), hole)) && r2.Cars.All(q => !Geo.Inside(new P2(19300, 2300), q)), r2.Cars.Count);
          foreach (double an in new[] { 60.0, 45, 30, 0 }) { s.Angle = an; var q = KaifaTools.ParkingGen.ParkMath.Best(b, Array.Empty<IList<P2>>(), s); Check($"{an}° 车位互不重叠", q.Cars.Count > 8 && Sep(q.Cars), q.Cars.Count); } var turn = b.Select(p => p.Rot(0.5)).ToList(); s.Angle = 90; Check("场地转个角度数量不变", KaifaTools.ParkingGen.ParkMath.Best(turn, Array.Empty<IList<P2>>(), s).Cars.Count == 32); }

        // 拱：半圆，内径 1000、厚 300、无缝，总面积 = π/2(1.3²−1²)
        { var s = new KaifaTools.ArchMaker.ArchMath.Set { Kind = 0, Span = 2000, T = 300, Gap = 0, N = 15 }; double A = KaifaTools.ArchMaker.ArchMath.Make(s).Sum(x => Math.Abs(Geo.Area(x.Pts))) / 1e6; Check("半圆拱面积", Math.Abs(A - Math.PI / 2 * 0.69) < 0.005, A); for (int k = 0; k < 5; k++) { s = new() { Kind = k, Span = 2000, Rise = k == 2 ? 1700 : 600, T = 300, Gap = 10, N = 14 }; var l = KaifaTools.ArchMaker.ArchMath.Make(s); Check($"{KaifaTools.ArchMaker.ArchMath.Kinds[k]}：单数块、左右对称", l.Count == 15 && l.Count(x => x.Key) == 1 && Enumerable.Range(0, 7).All(i => Math.Abs(Math.Abs(Geo.Area(l[i].Pts)) - Math.Abs(Geo.Area(l[14 - i].Pts))) < 60) && Math.Abs(Geo.Centroid(l[7].Pts).X) < 1, string.Join(",", l.Select(x => Math.Round(Geo.Area(x.Pts))))); } Check("尖拱矢高太小要报错", Throws(() => KaifaTools.ArchMaker.ArchMath.Make(new() { Kind = 2, Rise = 500 }))); }

        { Check("户型命名", KaifaTools.UnitPlan.UnitMath.Label(new[] { "主卧", "次卧", "客厅", "餐厅", "厨房", "主卫", "公卫", "阳台" }) == "2室2厅1厨2卫", KaifaTools.UnitPlan.UnitMath.Label(new[] { "主卧", "次卧", "客厅", "餐厅", "厨房", "主卫", "公卫", "阳台" })); var u = KaifaTools.UnitPlan.UnitMath.Sum(new KaifaTools.UnitPlan.UnitMath.Room[] { new() { Unit = "A", Name = "客厅", Area = 80 }, new() { Unit = "A", Name = "阳台", Area = 10 }, new() { Unit = "B", Name = "客厅", Area = 40 } }, 0.5, 0, 25); Check("公摊按比例", Math.Abs(u[0].Share - 17) < 1e-9 && Math.Abs(u[0].Build - 102) < 1e-9 && Math.Abs(u.Sum(x => x.Share) - 25) < 1e-9); }
        { Func<string, string> G(string f) => k => k == "楼层" ? f : "泵"; var r = KaifaTools.AssetList.AssetMath.Run("{楼层}-{类别}-{序号:3}", new[] { G("1 F"), G("1 F"), G("2F"), G("1 F") }, new[] { "", "1F-泵-001", "", "" }, 4); Check("资产编码跳过已有的", string.Join(",", r) == "1F-泵-002,1F-泵-001,2F-泵-001,1F-泵-003", string.Join(",", r)); }
        return _fail;
    }
    static bool No(List<KaifaTools.PlanGen.PlanMath.Room> r) => Enumerable.Range(0, r.Count).All(i => Enumerable.Range(i + 1, r.Count - i - 1).All(j => Math.Min(r[i].X1, r[j].X1) - Math.Max(r[i].X0, r[j].X0) < 1e-3 || Math.Min(r[i].Y1, r[j].Y1) - Math.Max(r[i].Y0, r[j].Y0) < 1e-3));
    static bool Over((P2 A, P2 B) a, (P2 A, P2 B) b) { P2 u = (a.B - a.A).Unit(); if (Math.Abs(u.Cross((b.B - b.A).Unit())) > 1e-6 || Math.Abs(u.Cross(b.A - a.A)) > 1) return false; double s = u.Dot(b.A - a.A), t = u.Dot(b.B - a.A), L = (a.B - a.A).Len; return Math.Min(Math.Max(s, t), L) - Math.Max(Math.Min(s, t), 0) > 1; }
    /// <summary>凸多边形两两分离（分离轴，容许 1 mm）。</summary>
    static bool Sep(List<P2[]> l) { for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++) { bool sep = false; foreach (var q in new[] { l[i], l[j] }) for (int k = 0; k < q.Length && !sep; k++) { var n = (q[(k + 1) % q.Length] - q[k]).Unit().Left; double a0 = l[i].Min(n.Dot), a1 = l[i].Max(n.Dot), b0 = l[j].Min(n.Dot), b1 = l[j].Max(n.Dot); if (a1 < b0 + 1 || b1 < a0 + 1) sep = true; } if (!sep) return false; } return true; }
}
