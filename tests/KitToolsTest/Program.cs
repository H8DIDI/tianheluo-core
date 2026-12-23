using KaifaTools.TopoFit;
using KaifaTools.CloudTools;
using KaifaTools.GeoImport;
using KaifaTools.StrataModel;
using KaifaTools.BankBuild;
using KaifaTools.BoqCode;
using KaifaTools.Cable3d;
using KaifaTools.CircuitKit;
using KaifaTools.Coverage;
using KaifaTools.CutList;
using KaifaTools.ElemSplit;
using KaifaTools.GridTools;
using KaifaTools.InsulBatch;
using KaifaTools.Kit;
using KaifaTools.LineBuild;
using KaifaTools.MepIso;
using KaifaTools.MepOptimize;
using KaifaTools.PanelSld;
using KaifaTools.PatternMaker;
using KaifaTools.PitEarth;
using KaifaTools.RebarList;
using KaifaTools.SizeTypes;
using KaifaTools.SlabSlope;
using KaifaTools.StairQuick;
using KaifaTools.StairRebar;
using KaifaTools.SteelDetail;
using KaifaTools.StudFrame;
using KaifaTools.SweepBuild;
using KaifaTools.TrussBuild;
using System.IO.Compression;

int fail = 0;
void Check(string name, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  得到：" + got)); if (!ok) fail++; }
bool Near(double a, double b, double e = 0.01) => Math.Abs(a - b) < e;
bool Throws(Action a) { try { a(); return false; } catch (KitException) { return true; } }
List<P2> Sq(double x, double y, double w, double h) => new() { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) };

// ───────────── 公共几何 ─────────────
{
    var sq = Sq(0, 0, 10, 10);
    Check("面积", Near(Geo.Area(sq), 100)); Check("往外偏移", Near(Math.Abs(Geo.Area(Geo.Offset(sq, 1))), 144), Geo.Area(Geo.Offset(sq, 1))); Check("往里偏移", Near(Math.Abs(Geo.Area(Geo.Offset(sq, -1))), 64));
    var cw = Enumerable.Reverse(sq).ToList(); Check("顺时针也往外偏移", Near(Math.Abs(Geo.Area(Geo.Offset(cw, 1))), 144), Geo.Area(Geo.Offset(cw, 1)));
    Check("点在多边形内", Geo.Inside(new P2(5, 5), sq) && !Geo.Inside(new P2(15, 5), sq)); Check("带洞", !Geo.Inside(new P2(5, 5), new IList<P2>[] { sq, Sq(4, 4, 2, 2) }));
    Check("凸包", Geo.Hull(new[] { new P2(0, 0), new P2(4, 0), new P2(2, 1), new P2(4, 4), new P2(0, 4) }).Count == 4); Check("等分", Geo.Divide(0, 10, 3).Length == 5); Check("形心", Near(Geo.Centroid(sq).X, 5)); Check("去共线点", Geo.Clean(new[] { new P2(0, 0), new P2(5, 0), new P2(10, 0), new P2(10, 10) }).Count == 3);
}
// ───────────── 表格 ─────────────
{
    var c = Csv.Parse("a,\"b,1\",\"c\"\"d\"\r\n1,2,3"); Check("CSV 引号", c[0][1] == "b,1" && c[0][2] == "c\"d", string.Join("|", c[0]));
    string f = Path.GetTempFileName(); Xlsx.Write(f, ("表/1", new[] { "名", "数" }, new List<object[]> { new object[] { "a<b", 1.5 }, new object[] { "x", 2 } })); using (var z = ZipFile.OpenRead(f)) { var x = new System.Xml.XmlDocument(); foreach (var e in z.Entries) using (var s = e.Open()) x.Load(s); Check("xlsx 每个部件都是合法 XML", z.Entries.Count >= 6, z.Entries.Count); } File.Delete(f); Check("列号", Xlsx.Col(0) == "A" && Xlsx.Col(26) == "AA" && Xlsx.Col(701) == "ZZ");
}
// ───────────── 分段 ─────────────
{
    var s = SplitMath.Cut(0, 9000, new double[] { 3000, 6000, 8950, -100 }, 200); Check("按标高切", s.Count == 3 && Near(s[2].B, 9000), string.Join(",", s)); var r = SplitMath.Remove(0, 10, new[] { (3.0, 4.0), (6.0, 7.0) }, 0.5); Check("扣柱宽", r.Count == 3 && Near(r[1].A, 4));
    var w = StudMath.Minus(0, 10, new[] { (-1.0, 1.0), (4.0, 5.0) }, 0.1); Check("龙骨避洞", w.Count == 2 && Near(w[0].A, 1) && Near(w[1].A, 5), string.Join(",", w));
}
// ───────────── 线围区域 ─────────────
{
    (P2, P2) S(double a, double b, double c, double d) => (new P2(a, b), new P2(c, d));
    var g = new List<(P2 A, P2 B)>(); for (int i = 0; i < 3; i++) { g.Add(S(i * 10, 0, i * 10, 10)); } g.Add(S(0, 0, 20, 0)); g.Add(S(0, 10, 20, 10));
    var r = LineMath.Regions(g, 0.5); Check("两跨梁格出两块", r.Count == 2 && r.All(l => Near(Geo.Area(l), 100)), r.Count); Check("短头也能接上", LineMath.Regions(new[] { S(0, 0, 9.8, 0), S(10, 0.2, 10, 10), S(10, 10, 0.3, 10), S(0, 10, 0, 0) }, 0.5).Count == 1); Check("线头悬挂不影响", LineMath.Regions(g.Concat(new[] { S(5, 10, 5, 15), S(5, 5, 5, 7) }).ToList(), 0.5).Count == 2); Check("没围上", LineMath.Regions(new[] { S(0, 0, 10, 0), S(10, 0, 10, 10) }, 0.5).Count == 0);
    Check("回字形", LineMath.Regions(new[] { S(0, 0, 10, 0), S(10, 0, 10, 10), S(10, 10, 0, 10), S(0, 10, 0, 0), S(5, 0, 5, 10), S(0, 5, 10, 5) }, 0.1).Count == 4);
    Check("平行线中线", LineMath.Between(S(0, 0, 10, 0), S(12, 2, 1, 2), out var a, out var b, out double gap) && Near(gap, 2) && Near(a.Y, 1) && Near(b.X, 12), (a, b, gap)); Check("不重叠不配对", !LineMath.Between(S(0, 0, 10, 0), S(11, 2, 20, 2), out _, out _, out _));
}
// ───────────── 轴网 ─────────────
{
    Check("跨度", GridMath.Spans("3*8000, 6000 2x4500").SequenceEqual(new double[] { 8000, 8000, 8000, 6000, 4500, 4500 })); Check("跨度写错报错", Throws(() => GridMath.Spans("8000a")));
    Check("字母跳过 I O Z", string.Concat(GridMath.Names("G", 8)) == "GHJKLMNP", string.Concat(GridMath.Names("G", 8))); Check("字母用完叠字", GridMath.Names("X", 4).SequenceEqual(new[] { "X", "Y", "AA", "BB" }), string.Join(",", GridMath.Names("X", 4))); Check("前缀数字", GridMath.Names("1-09", 2)[1] == "1-10"); Check("前缀字母", GridMath.Names("1-H", 2)[1] == "1-J"); Check("起始不许 I", Throws(() => GridMath.Names("I", 1))); Check("SA 当前缀", GridMath.Names("SA", 2)[1] == "SB", GridMath.Names("SA", 2)[1]);
}
// ───────────── 楼梯 ─────────────
Check("踢面数", StairMath.Risers(3000, 165, true) == 20 && StairMath.Risers(3000, 165, false) == 19 && StairMath.Risers(3300, 165, true) == 20); Check("步距提示", StairMath.Check(165, 280) == "" && StairMath.Check(150, 200) != "");
// ───────────── 填充图案：和直接画出来的砖逐点比 ─────────────
{
    void Tiles(string name, List<Row> rows, List<List<P2>> tiles)
    {
        int miss = 0, extra = 0; foreach (var t in tiles) { for (int i = 0; i < t.Count; i++) for (double k = 0.05; k < 1; k += 0.1) if (!rows.Any(r => PatternMath.On(r, t[i] + (t[(i + 1) % t.Count] - t[i]) * k, 1e-6))) miss++; var c = Geo.Centroid(t); foreach (var v in t) foreach (double k in new[] { 0.03, 0.2, 0.37, 0.61, 0.83, 0.96 }) if (rows.Any(r => PatternMath.On(r, c + (v - c) * k, 1e-6))) extra++; } Check(name + "：砖边都有线、砖里没有线", miss == 0 && extra == 0, (miss, extra));
    }
    var br = new List<List<P2>>(); for (int i = -3; i < 4; i++) for (int j = -3; j < 4; j++) br.Add(Sq(i * 600 + ((j % 3 + 3) % 3) * 200, j * 300, 600, 300)); Tiles("三一错缝", PatternMath.Brick(600, 300, 3), br); br = new(); for (int i = -3; i < 4; i++) for (int j = -3; j < 4; j++) br.Add(Sq(i * 600, j * 600, 600, 600)); Tiles("通缝", PatternMath.Brick(600, 600, 1), br);
    foreach (int m in new[] { 2, 3, 4 }) { var hb = new List<List<P2>>(); for (int k = -4; k < 5; k++) for (int q = -1; q < 2; q++) { hb.Add(Sq((k + 2 * m * q) * 100, k * 100, m * 100, 100)); hb.Add(Sq((k + 2 * m * q) * 100, (k - 2 * m + 1) * 100, 100, m * 100)); } for (int i = 0; i < hb.Count; i++) for (int j = 0; j < i; j++) { var a = Geo.Centroid(hb[i]); if (Geo.Inside(a, hb[j])) { Check("人字砖互相不重叠", false); i = hb.Count; break; } } Tiles($"人字铺 {m} 倍", PatternMath.Herringbone(100, m), hb); }
    double sr3 = Math.Sqrt(3); var hx = new List<List<P2>>(); for (int i = -3; i < 4; i++) for (int j = -3; j < 4; j++) { var c = new P2(i * 150 * 1.0 + 0, (i * 0.5 + j) * sr3 * 100); hx.Add(Enumerable.Range(0, 6).Select(k => c + new P2(100, 0).Rot(k * Math.PI / 3)).ToList()); } Tiles("六边形", PatternMath.Hex(100), hx);
    var turned = PatternMath.Turn(PatternMath.Brick(600, 300, 2), Math.PI / 4); Check("斜铺", turned.Any(r => PatternMath.On(r, new P2(300, 0).Rot(Math.PI / 4), 1e-6)));
    // 任意线段：在 5×5 个单元里都要能找到
    foreach (var (p, q, w, h) in new[] { (new P2(0, 0), new P2(100, 60), 100.0, 60.0), (new P2(10, 5), new P2(60, 35), 100.0, 60.0), (new P2(10, 20), new P2(70, 20), 100.0, 60.0), (new P2(30, 50), new P2(30, 10), 100.0, 60.0), (new P2(0, 60), new P2(50, 0), 100.0, 120.0), (new P2(20, 10), new P2(60, 70), 80.0, 40.0) }) { var r = PatternMath.Segment(p, q, w, h, 0.01); int miss = 0; if (r != null) for (int i = -2; i < 3; i++) for (int j = -2; j < 3; j++) foreach (double k in new[] { 0.02, 0.5, 0.98 }) if (!PatternMath.On(r, p + (q - p) * k + new P2(i * w, j * h), 1e-6)) miss++; Check($"线段 {p}→{q} 变图案", r != null && miss == 0, miss); }
    Check("对不上的斜线返回空", PatternMath.Segment(new P2(0, 0), new P2(100, 37.7), 100, 60, 0.01) is null);
}
// ───────────── 断面 ─────────────
{
    Check("单孔箱涵面积", Near(Sections.Net(Sections.Box(new[] { 3000.0 }, 2500, 300, 300, 300, 250, 0, 0)), 3600.0 * 3100 - 3000.0 * 2500)); var b2 = Sections.Box(new[] { 3000.0, 2000 }, 2500, 300, 300, 300, 250, 150, 0); Check("双孔带倒角", b2.Count == 3 && Near(Sections.Net(b2), (5250 + 600) * 3100.0 - 5000 * 2500.0 + 8 * 150 * 150 / 2.0), Sections.Net(b2)); Check("孔都在外轮廓里", b2.Skip(1).All(l => l.All(p => Geo.Inside(p, b2[0]))));
    var ar = Sections.Arch(4000, 2500, 2000, 300, 300); Check("半圆拱净空", Near(Math.Abs(Geo.Area(ar[1])) / (4000 * 2500.0 + Math.PI * 2000 * 2000 / 2), 1, 0.01), Geo.Area(ar[1])); Check("拱在外轮廓里", ar[1].All(p => Geo.Dist(p, ar[0]) > 250), ar[1].Min(p => Geo.Dist(p, ar[0]))); var fl = Sections.Arch(4000, 2500, 800, 300, 300); Check("坦拱矢高", Near(fl[1].Max(p => p.Y), 3300, 1)); Check("圆环", Near(Sections.Net(Sections.Ring(3000, 300)) / (Math.PI * (1800 * 1800 - 1500 * 1500.0)), 1, 0.01));
    Check("重力墙", Near(Sections.Net(Sections.Gravity(2000, 500, 500, 0.25)), 2500 * (500 + 1125) / 2.0)); Check("排水沟", Near(Sections.Net(Sections.Ditch(300, 400, 120, 120)), 540 * 520 - 300 * 400.0)); Check("明渠厚度一致", Near(Geo.Dist(new P2(-500, -1000), Sections.Canal(1000, 1000, 1, 100)[0][0], Sections.Canal(1000, 1000, 1, 100)[0][1], out _), 100, 0.5), Geo.Dist(new P2(-500, -1000), Sections.Canal(1000, 1000, 1, 100)[0][0], Sections.Canal(1000, 1000, 1, 100)[0][1], out _));
    foreach (var (n, s) in new[] { ("悬臂墙", Sections.Cantilever(3000, 1000, 600, 1500, 350, 200, 350)), ("散水", Sections.Apron(900, 4, 150)), ("路缘石", Sections.Kerb(150, 350, 150, 20)), ("沟", Sections.Ditch(300, 400, 120, 120)), ("渠", Sections.Canal(1000, 1000, 1, 100)), ("重力墙", Sections.Gravity(2000, 500, 500, .25)) }) Check(n + " 轮廓逆时针", Geo.Area(s[0]) > 0, Geo.Area(s[0]));
    var sg = Sections.Split(100, 20, 0.02); Check("分节段", sg.Count == 5 && Near(sg[4].B, 100), string.Join(",", sg)); Check("不分段", Sections.Split(100, 0, 0).Count == 1);
}
// ───────────── 龙骨、尺寸、找坡 ─────────────
{
    var s = StudMath.Studs(3000, 400, 45, new[] { (1000.0, 1900.0) }); Check("两端和洞边都有竖龙骨", s.Any(x => Near(x.X, 22.5)) && s.Any(x => Near(x.X, 2977.5)) && s.Any(x => Near(x.X, 977.5)) && s.Any(x => Near(x.X, 1922.5)), string.Join(",", s)); Check("洞口里的打断", s.Where(x => x.X > 1000 && x.X < 1900).All(x => x.Hole == 0) && s.Count(x => x.Hole == 0) == 2); Check("不重叠", s.Zip(s.Skip(1), (a, b) => b.X - a.X).All(d => d >= 40), string.Join(",", s.Select(x => x.X)));
    Check("尺寸清单", SizeMath.Parse("300x600\n300X700\n300*600", 2).Count == 2); Check("范围组合", SizeMath.Parse("200~400/100x500~600/50", 2).Count == 9); Check("维数不对报错", Throws(() => SizeMath.Parse("300", 2))); Check("命名", SizeMath.Name("KL {1}x{2}", new[] { 300.0, 600.5 }) == "KL 300x600.5");
    var sq = Sq(0, 0, 10, 10); var rd = SlopeMath.Ridge(sq, new[] { new P2(2.5, 5), new P2(7.5, 5) }, 0.1); Check("两个地漏分水线在中间", rd.Count(p => Near(p.X, 5)) == 2 && rd.Count == 6, string.Join(",", rd)); Check("分水点离两边一样远", rd.Where(p => Near(p.X, 5)).All(p => Near((p - new P2(2.5, 5)).Len, (p - new P2(7.5, 5)).Len)));
}
// ───────────── 机电 ─────────────
{
    var ru = InsulRules.Parse(new[] { "冷水, 50, 30", "冷水, *, 50", "*, 100, 20", "# 注释" }); Check("保温规则从上往下", InsulRules.Find(ru, "冷水供水", 50)!.Thick == 30 && InsulRules.Find(ru, "冷水供水", 65)!.Thick == 50 && InsulRules.Find(ru, "热水", 80)!.Thick == 20 && InsulRules.Find(ru, "热水", 150) is null); Check("保温规则写错报错", Throws(() => InsulRules.Parse(new[] { "冷水 50" })));
    var x = IsoMath.Project(new P3(1, 0, 0), 0); var y = IsoMath.Project(new P3(0, 1, 0), 0); Check("正等测三轴等长", Near(x.Len, 1) && Near(y.Len, 1) && Near(IsoMath.Project(new P3(0, 0, 1), 0).Y, 1)); Check("45° 斜轴测", Near(IsoMath.Project(new P3(1, 0, 0), 1).X, 1) && Near(IsoMath.Project(new P3(0, 1, 0), 1).Len, 1) && Near(IsoMath.Project(new P3(0, 1, 0), 1).X, IsoMath.Project(new P3(0, 1, 0), 1).Y));
    var pcf = IsoMath.Pcf("L1", new[] { new PcfPart { Name = "管", Ends = { (new P3(0, 0, 0), 100), (new P3(1000, 0, 0), 100) } }, new PcfPart { Kind = "ELBOW", Name = "弯头", Angle = 90, Center = new P3(1100, 0, 0), Ends = { (new P3(1000, 0, 0), 100), (new P3(1100, 100, 0), 100) } }, new PcfPart { Name = "管", Ends = { (new P3(1100, 100, 0), 100), (new P3(1100, 900, 0), 100) } } }); Check("PCF 内容", pcf.Contains("PIPELINE-REFERENCE L1") && pcf.Contains("    END-POINT 1000.0 0.0 0.0 100.0") && pcf.Contains("    ANGLE 9000") && pcf.Split("ITEM-CODE ITEM-001").Length == 4, pcf);
    var g = BankMath.Grid(2, 3, 200, 180); Check("行列排管", g.Count == 6 && Near(g.Sum(p => p.X), 0) && Near(g.Max(p => p.Y), 180)); var tf = BankMath.Trefoil(2, 100, 300); Check("品字形两两等距", Near((tf[0] - tf[1]).Len, 100) && Near((tf[0] - tf[2]).Len, 100) && Near((tf[1] - tf[2]).Len, 100) && tf.Count == 6); var bx = BankMath.Box(g, 160, 80); Check("包封外框", Near(bx.R - bx.L, 400 + 160 + 160) && Near(bx.T - bx.B, 180 + 320));
    var cs = CableMath.Parse(new[] { "A, 58, 2", "B, 24, 4" }); Check("电缆清单", cs.Count == 6 && Throws(() => CableMath.Parse(new[] { "A, x" }))); var ly = CableMath.Lay(cs, 200, 100, 5); Check("电缆互不相碰且在桥架里", ly.All(p => p != null) && Enumerable.Range(0, 6).All(i => Enumerable.Range(0, i).All(j => (ly[i]!.Value - ly[j]!.Value).Len >= (cs[i].Od + cs[j].Od) / 2 - 1e-6)) && Enumerable.Range(0, 6).All(i => Math.Abs(ly[i]!.Value.X) + cs[i].Od / 2 <= 100 + 1e-6 && ly[i]!.Value.Y + cs[i].Od / 2 <= 100 + 1e-6), string.Join(",", ly)); Check("放不下返回空", CableMath.Lay(cs, 60, 60, 0).Count(p => p is null) > 0);
    Check("就近顺序", string.Join("", CircuitMath.Chain(new P2(0, 0), new[] { new P2(30, 0), new P2(10, 0), new P2(20, 0) })) == "120"); Check("设备统计", CircuitMath.Count(new[] { "灯", "开关", "灯" }) == "灯×2、开关×1"); var sp = CircuitMath.Split(Enumerable.Range(0, 12).Select(i => new P2(i % 4 * 10, i / 4 * 10)).ToList(), 5, 5); Check("按数量分组", sp.Count == 3 && sp.SelectMany(z => z).Distinct().Count() == 12 && sp.All(z => z.Count <= 5));
    var kids = new Dictionary<int, int[]> { [0] = new[] { 1, 2 }, [2] = new[] { 3, 4 }, [4] = new[] { 0 } }; var tr = SldMath.Tree(new[] { 0 }, i => kids.TryGetValue(i, out var k) ? k : Array.Empty<int>()); Check("干线图布局（含成环）", tr.Count == 5 && tr[3].Col == 2 && Near(tr[2].Row, 1.5) && Near(tr[0].Row, 0.75), string.Join(",", tr)); Check("回路号排序", string.CompareOrdinal(SldMath.Key("L2"), SldMath.Key("L10")) < 0);
}
// ───────────── 覆盖范围 ─────────────
{
    var none = new List<(P2, P2)>(); var e = new Eye { At = new P2(0, 0), Far = 10 }; Check("无遮挡是整圆", Near(Geo.Area(CoverMath.See(e, none)) / (Math.PI * 100), 1, 0.01)); var f = new Eye { At = new P2(0, 0), Far = 10, Fov = Math.PI / 2, Dir = Math.PI }; Check("扇形四分之一", Near(Geo.Area(CoverMath.See(f, none)) / (Math.PI * 25), 1, 0.01)); Check("扇形朝向跨 ±180°", CoverMath.Sees(f, new P2(-5, -1), none) && CoverMath.Sees(f, new P2(-5, 1), none) && !CoverMath.Sees(f, new P2(5, 0), none));
    var box = Sq(-3, -3, 6, 6); var room = Enumerable.Range(0, 4).Select(i => (box[i], box[(i + 1) % 4])).ToList(); Check("四面墙里正好是房间", Near(Geo.Area(CoverMath.See(e, room)), 36, 0.05), Geo.Area(CoverMath.See(e, room)));
    var w = new List<(P2, P2)> { (new P2(4, -2), new P2(4, 2)) }; var see = CoverMath.See(e, w); Check("墙后看不到、墙边看得到", !CoverMath.Sees(e, new P2(6, 0), w) && CoverMath.Sees(e, new P2(6, 4), w) && !Geo.Inside(new P2(6, 0), see) && Geo.Inside(new P2(3.9, 0), see)); var rnd = new Random(3); int bad = 0; for (int i = 0; i < 2000; i++) { var p = new P2(rnd.NextDouble() * 20 - 10, rnd.NextDouble() * 20 - 10); if (Geo.Dist(p, see) < 0.06) continue; if (CoverMath.Sees(e, p, w) != Geo.Inside(p, see)) bad++; } Check("范围多边形和逐点判断一致", bad == 0, bad); Check("近处盲区", !CoverMath.Sees(new Eye { Far = 10, Near = 2 }, new P2(1, 0), none));
}
// ───────────── 结构与算量 ─────────────
{
    var bars = new List<Bar>(); void B(double l, int n) { for (int i = 0; i < n; i++) bars.Add(new Bar { Len = l }); } B(5000, 2); B(4000, 2); B(3000, 6); B(2000, 1); var r = CutMath.Nest(bars, new[] { 12000.0 }, 0, out var big); Check("套裁：38 m 用 4 根以内", r.Count == 4 && r.Sum(x => x.Cuts.Count) == 11 && big.Count == 0, r.Count); Check("每根不超长", r.All(x => x.Cuts.Sum(q => q.Len) <= 12000));
    bars.Clear(); B(6000, 2); B(13000, 1); r = CutMath.Nest(bars, new[] { 12000.0, 9000 }, 3, out big); Check("锯缝挤掉一根、换短定尺、超长单列", r.Count == 2 && r.All(x => x.Len == 9000) && big.Count == 1, string.Join(",", r.Select(x => x.Len))); var rnd = new Random(1); bars.Clear(); for (int i = 0; i < 300; i++) B(rnd.Next(300, 6000), 1); r = CutMath.Nest(bars, new[] { 12000.0 }, 3, out _); double lo = bars.Sum(b => b.Len) / 12000; Check("300 根随机长度接近下限", r.Count <= Math.Ceiling(lo) + 2 && r.Sum(x => x.Cuts.Count) == 300 && r.All(x => x.Used <= 12000 + 1e-6 && Near(x.Used, x.Cuts.Sum(q => q.Len) + 3 * (x.Cuts.Count - 1))), $"{r.Count} / {lo:0.0}");
    (double, double, double)[] a = { (0, 0, 0), (100, 0, 0), (100, 2000, 0), (400, 2000, 0) }, a2 = { (400, 2000, 50), (100, 2000, 50), (100, 0, 50), (0, 0, 50) }, a3 = { (0, 0, 0), (100, 0, 0), (100, 2100, 0), (400, 2100, 0) }; Check("钢筋反着读是同一种", RebarMath.Key(12, a, 5) == RebarMath.Key(12, a2, 5)); Check("长度不同、直径不同分开", RebarMath.Key(12, a, 5) != RebarMath.Key(12, a3, 5) && RebarMath.Key(12, a, 5) != RebarMath.Key(14, a, 5)); var fl = RebarMath.Flat(a2); Check("摊平后各段长不变、长段放平", Near((fl[1] - fl[0]).Len, 300) && Near((fl[2] - fl[1]).Len, 2000) && Near(fl[1].Y, fl[2].Y)); var ft = RebarMath.Fit(fl, 46, 7); Check("简图不出框", ft.All(p => Math.Abs(p.X) <= 23.01 && Math.Abs(p.Y) <= 3.51), string.Join(",", ft)); Check("直筋简图", RebarMath.Fit(RebarMath.Flat(new[] { (0.0, 0.0, 0.0), (0, 0, 3000) }), 46, 7).All(p => Near(p.Y, 0)));
    var ly = StairRebarMath.Lay(3000, 120, 15, 12, 8, 250, 150, 0.25); Check("梯板钢筋上下层不打架", ly.Count == 6 && ly.All(l => l.H > 15 && l.H < 105) && Near(ly[1].H - ly[0].H, 10) && ly[2].H - ly[1].H > 0); Check("通长筋", StairRebarMath.Lay(3000, 120, 15, 12, 8, 250, 150, 0.5).Count == 4); Check("太薄报错", Throws(() => StairRebarMath.Lay(3000, 60, 15, 12, 8, 0, 0, 0))); Check("根数", StairRebarMath.Count(1200, 150) == 9 && StairRebarMath.Count(1210, 150) == 10);
    for (int sh = 0; sh < 5; sh++) for (int w = 0; w < 6; w++) { var t = TrussMath.Make(sh, w, 12000, 8, 1500, sh == 2 ? 0 : 500, 20); bool dup = t.Where((x, i) => t.Take(i).Any(y => (x.A - y.A).Len + (x.B - y.B).Len < 1 || (x.A - y.B).Len + (x.B - y.A).Len < 1)).Any(), zero = t.Any(x => (x.A - x.B).Len < 1); if (dup || zero || t.Count(x => x.Kind == 1) != 8) Check($"桁架 {TrussMath.Shapes[sh]} {TrussMath.Webs[w]}", false, (dup, zero, t.Count)); } Check("平行弦普拉特杆件数", TrussMath.Make(0, 0, 12000, 8, 1500, 0).Count == 8 + 8 + 9 + 8); Check("普拉特斜杆朝跨中向下", TrussMath.Make(0, 0, 12000, 8, 1500, 0).Where(x => x.Kind == 3 && x.B.X <= 6000).All(x => x.A.Y > x.B.Y)); Check("起拱", Near(TrussMath.Make(0, 0, 12000, 8, 1500, 0, 30).Where(x => x.Kind == 1).Max(x => x.B.Y), 30)); Check("奇数节间的三角屋架报错", Throws(() => TrussMath.Make(2, 0, 12000, 7, 1500, 0)));
    P2 Q(double x, double y) => new P2(x, y); var ib = new List<P2> { Q(-100, -200), Q(100, -200), Q(100, -187), Q(4, -187), Q(4, 187), Q(100, 187), Q(100, 200), Q(-100, 200), Q(-100, 187), Q(-4, 187), Q(-4, -187), Q(-100, -187) }; var sc = SteelMath.Read(ib); Check("读工字钢 400×200×8×13", sc != null && Near(sc.H, 400) && Near(sc.B, 200) && Near(sc.Tw, 8) && Near(sc.Tf, 13), sc is null ? "空" : (sc.H, sc.B, sc.Tw, sc.Tf)); Check("矩形、槽钢不认", SteelMath.Read(Sq(0, 0, 100, 200)) is null && SteelMath.Read(new List<P2> { Q(0, 0), Q(80, 0), Q(80, 10), Q(8, 10), Q(8, 190), Q(80, 190), Q(80, 200), Q(0, 200) }) is null); var rb = SteelMath.Rib(sc!, true, 5, 25, false); Check("加劲肋面积和范围", Near(Math.Abs(Geo.Area(rb)), 91 * 374 - 625) && rb.All(p => p.X >= 4 - 1e-9 && p.X <= 95 && Math.Abs(p.Y) <= 187), Geo.Area(rb)); Check("两侧对称", Near(Math.Abs(Geo.Area(SteelMath.Rib(sc!, false, 5, 25, false))), Math.Abs(Geo.Area(rb)))); Check("螺栓孔", SteelMath.Holes(0, 0, 400, 100, 3, 50).Count == 6 && Near(SteelMath.Holes(0, 0, 400, 100, 3, 50).Max(p => p.Y), 150));
    Pit P0(double x, double s) => new Pit { Base = Sq(x, 0, 10, 8), Bottom = -3, Slope = s }; var one = new List<Pit> { P0(0, 0) }; PitMath.Dig(one, _ => 0, 0.25, 3); Check("直壁坑", Near(one[0].Vol, 240, 0.5), one[0].Vol); var sl = new List<Pit> { P0(0, 0.5) }; PitMath.Dig(sl, _ => 0, 0.2, 3); double rnk = 10 * 8 * 3 + 36 * 0.5 * 9 / 2 + Math.PI * 0.25 * 27 / 3; Check("放坡坑（圆角）", Near(sl[0].Vol / rnk, 1, 0.003), (sl[0].Vol, rnk)); Check("和棱台公式接近", Near(sl[0].Vol / PitMath.Frustum(10, 8, 3, 0.5), 1, 0.02), PitMath.Frustum(10, 8, 3, 0.5)); var two = new List<Pit> { P0(0, 0.5), P0(0, 0.5) }; PitMath.Dig(two, _ => 0, 0.2, 3); Check("完全重叠只算一次", Near(two.Sum(p => p.Vol), sl[0].Vol)); var tp = new List<Pit> { P0(0, 0) }; PitMath.Dig(tp, p => p.X * 0.1, 0.25, 5); Check("斜地面", Near(tp[0].Vol, 80 * 3.5, 0.6), tp[0].Vol); Check("没有地形数据", PitMath.Dig(new List<Pit> { P0(0, 0) }, _ => null, 0.5, 3) > 0);
    var it = BoqMath.Parse(Csv.Parse("清单编码,名称,单位,类别,类型包含,系数\r\n010502001,矩形柱,m³,结构柱,C30|C35,1\r\n010502002,其他柱,立方米,结构柱,,1.02\r\n,空行,m,,,\r\n")); Check("清单表", it.Count == 2 && it[0].Unit == "m3" && it[1].Factor == 1.02); Check("清单规则", BoqMath.Find(it, "结构柱", "矩形：C35 500", "", "")!.Code == "010502001" && BoqMath.Find(it, "结构柱", "圆形", "", "")!.Code == "010502002" && BoqMath.Find(it, "墙", "C30", "", "") is null); Check("清单表报错", Throws(() => BoqMath.Parse(Csv.Parse("名称,单位\r\na,m"))) && Throws(() => BoqMath.Parse(Csv.Parse("编码,单位\r\na,光年"))));
}
// ───────────── 三角网 ─────────────
{
    var rnd = new Random(5); var ps = Enumerable.Range(0, 800).Select(_ => new P2(rnd.NextDouble() * 100, rnd.NextDouble() * 60)).ToList(); var tr = Tin.Delaunay(ps); double ar = tr.Sum(t => (ps[t.B] - ps[t.A]).Cross(ps[t.C] - ps[t.A]) / 2); Check("三角网铺满凸包", Near(ar / Math.Abs(Geo.Area(Geo.Hull(ps))), 1, 0.003), ar / Math.Abs(Geo.Area(Geo.Hull(ps)))); double Zf(P2 p) => 0.1 * p.X + 0.2 * p.Y + 5; var tin = new Tin(tr.Select(t => new Tri(ps[t.A], Zf(ps[t.A]), ps[t.B], Zf(ps[t.B]), ps[t.C], Zf(ps[t.C])))); int bad = 0; for (int i = 0; i < 500; i++) { var p = new P2(10 + rnd.NextDouble() * 80, 10 + rnd.NextDouble() * 40); if (tin.Z(p) is not { } z || !Near(z, Zf(p), 1e-6)) bad++; } Check("平面上插值准确", bad == 0, bad); Check("范围外没有高度", tin.Z(new P2(-50, 0)) is null);
    var gd = new List<P2>(); for (int i = 0; i < 21; i++) for (int j = 0; j < 21; j++) gd.Add(new P2(i * 5, j * 5)); var tg = Tin.Delaunay(gd); Check("规则网格也能铺满", Near(tg.Sum(t => (gd[t.B] - gd[t.A]).Cross(gd[t.C] - gd[t.A]) / 2), 10000, 1) && tg.Count == 800, tg.Count);
}
// ───────────── 场地 ─────────────
{
    List<P2> Bx(double x, double y, double w, double h) => new List<P2> { new P2(x, y), new P2(x + w, y), new P2(x + w, y + h), new P2(x, y + h) };
    // 平地 0，场地 20×10 挖到 -2，1:1 放坡
    var old = new List<(P2 P, double Z)>(); for (int i = 0; i <= 30; i++) for (int j = 0; j <= 30; j++) old.Add((new P2(i * 2, j * 2), 0)); Func<P2, double?> flat = p => p.X >= 0 && p.X <= 60 && p.Y >= 0 && p.Y <= 60 ? 0 : (double?)null;
    var pad = new List<Pad> { new Pad { Loop = Bx(20, 25, 20, 10), Z = -2 } }; Check("场地里外的高度", GradeMath.Z(new P2(30, 30), 0, pad, 1, 1.5) == -2 && Near(GradeMath.Z(new P2(41, 30), 0, pad, 1, 1.5), -1) && GradeMath.Z(new P2(50, 30), 0, pad, 1, 1.5) == 0);
    var toe = GradeMath.Toe(new P2(40, 30), new P2(1, 0), -2, flat, 1, 1.5, 0.3); Check("坡顶线位置", toe is { } q && Near(q.P.X, 42, 0.01) && Near(q.Z, 0, 0.01));
    var np = GradeMath.Points(old, flat, pad, 1, 1.5, 1); var tin = new Tin(Tin.Delaunay(np.Select(x => x.P).ToList()).Select(t => new Tri(np[t.A].P, np[t.A].Z, np[t.B].P, np[t.B].Z, np[t.C].P, np[t.C].Z)));
    var (cut, fill) = GradeMath.Volume(flat, tin.Z, new P2(0, 0), new P2(60, 60), 0.25); double exact = 20 * 10 * 2 + 60 * 2 * 2 / 2.0 + Math.PI * 4 * 2 / 3; Check("平整挖方量", Near(cut, exact, exact * 0.03) && fill < 1, $"{cut} / {exact}");
    var up = new List<Pad> { new Pad { Loop = Enumerable.Reverse(Bx(20, 25, 20, 10)).ToList(), Z = 3 } }; var t2 = GradeMath.Toe(new P2(40, 30), new P2(1, 0), 3, flat, 1, 1.5, 0.3); Check("填方坡脚（顺时针轮廓）", t2 is { } w && Near(w.P.X, 44.5, 0.01) && GradeMath.Points(old, flat, up, 1, 1.5, 1).Count(x => x.P.X > 44.4 && x.P.X < 44.6 && Near(x.Z, 0, 0.01)) > 5);

    var low = new Dictionary<(int, int), double>(); for (int i = 0; i < 40; i++) for (int j = 0; j < 40; j++) low[(i, j)] = i * 0.05 + (i is > 10 and < 20 && j is > 10 and < 20 ? 9 : 0); var g = CloudMath.GroundCells(low, 1, 0.3, 0.2, 8); Check("去掉房子留下坡地", g.Count == 1600 - 81 && g.All(c => c.Z < 3), g.Count);
    var st = CloudMath.Stat(Enumerable.Range(0, 1001).Select(i => i / 100.0 - 5).ToList(), 2.5); Check("偏差统计", Near(st.Mean, 0, 1e-6) && Near(st.In, 0.5, 0.01) && Near(st.Max, 4.9, 0.02));

    // 地理数据
    var (kx, ky) = GeoData.PerDegree(30); Check("每度多少米", Near(kx, 96486, 5) && Near(ky, 110852, 5), $"{kx} {ky}");
    string osm = "<?xml version='1.0'?><osm><node id='1' lon='120' lat='30'/><node id='2' lon='120.001' lat='30'/><node id='3' lon='120.001' lat='30.001'/><node id='4' lon='120' lat='30.001'/><node id='5' lon='120.0003' lat='30.0003'/><node id='6' lon='120.0006' lat='30.0003'/><node id='7' lon='120.0006' lat='30.0006'/>"
        + "<way id='10'><nd ref='1'/><nd ref='2'/><nd ref='3'/><nd ref='4'/><nd ref='1'/><tag k='building' v='yes'/><tag k='building:levels' v='6'/><tag k='name' v='一号楼'/></way><way id='11'><nd ref='1'/><nd ref='3'/><tag k='highway' v='residential'/></way>"
        + "<way id='20'><nd ref='1'/><nd ref='2'/><nd ref='3'/></way><way id='21'><nd ref='1'/><nd ref='4'/><nd ref='3'/></way><way id='22'><nd ref='5'/><nd ref='6'/><nd ref='7'/><nd ref='5'/></way><relation id='30'><member type='way' ref='20' role='outer'/><member type='way' ref='21' role='outer'/><member type='way' ref='22' role='inner'/><tag k='type' v='multipolygon'/><tag k='natural' v='water'/></relation></osm>";
    var of = GeoData.Load(osm, ".osm", out var ce); var bd = of.Single(f => f.Kind == GeoKind.Building); var wt = of.Single(f => f.Kind == GeoKind.Water); Check("OSM 建筑", bd.Height == 18 && bd.Name == "一号楼" && Near(Math.Abs(Geo.Area(bd.Loops[0])), 96486.0 * 110852 * 1e-6, 5) && ce!.Value.Lon == 120.0005, Math.Abs(Geo.Area(bd.Loops[0])));
    Check("OSM 道路和带岛的水面", of.Count == 3 && of.Single(f => f.Kind == GeoKind.Road) is { Width: 6, Area: false } && wt.Area && wt.Loops.Count == 2);
    var gj = GeoData.Load("{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"properties\":{\"height\":12.5,\"name\":\"\\u697c\"},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[[500000,3300000],[500020,3300000],[500020,3300010],[500000,3300010],[500000,3300000]]]}},{\"type\":\"Feature\",\"properties\":null,\"geometry\":null}]}", ".geojson", out var c2);
    Check("GeoJSON 投影坐标", gj.Count == 1 && c2 is null && gj[0].Height == 12.5 && gj[0].Name == "楼" && Near(Geo.Area(gj[0].Loops[0]), 200) && Near(gj[0].Loops[0].Min(p => p.X), -10));
    var km = GeoData.Load("<kml xmlns='http://www.opengis.net/kml/2.2'><Document><Placemark><name>A</name><Polygon><extrude>1</extrude><outerBoundaryIs><LinearRing><coordinates>120,30,20 120.001,30,20 120.001,30.001,20 120,30,20</coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark><Placemark><LineString><coordinates>120,30 120.001,30.001</coordinates></LineString></Placemark></Document></kml>", ".kml", out _);
    Check("KML", km.Count == 2 && km[0].Kind == GeoKind.Building && km[0].Height == 20 && km[0].Name == "A" && !km[1].Area && km[1].Width > 0);
    var cj = GeoData.Load("{\"type\":\"CityJSON\",\"version\":\"1.1\",\"transform\":{\"scale\":[0.001,0.001,0.001],\"translate\":[1000,2000,5]},\"vertices\":[[0,0,0],[10000,0,0],[0,10000,0],[0,0,10000]],\"CityObjects\":{\"b1\":{\"type\":\"Building\",\"geometry\":[{\"type\":\"Solid\",\"lod\":\"2\",\"boundaries\":[[[[0,2,1]],[[0,1,3]],[[1,2,3]],[[2,0,3]]]]}]}}}", ".json", out _);
    Check("CityJSON", cj.Count == 1 && cj[0].Kind == GeoKind.Building && cj[0].Faces!.Count == 4 && Near(cj[0].Faces!.Max(f => f[0].Max(p => p.Z)), 10));
    bool threw = false; try { GeoData.Load("{\"type\": [1, 2", ".json", out _); } catch (KitException) { threw = true; } Check("残缺 JSON 给出提示", threw);

    // 地层
    var bad = new List<string>(); var hs = StrataMath.Read(Csv.Parse("孔号,X,Y,孔口标高,层名,层底深度\r\nA,0,0,10,填土,2\r\nA,,,,黏土,5\r\nA,,,,砂,9\r\nB,10,0,10,填土,2\r\nB,,,,砂,9\r\nC,0,10,10,填土,2\r\nC,,,,黏土,5\r\nC,,,,砂,9\r\nC,,,,坏,3\r\n"), true, bad);
    var od = StrataMath.Order(hs); Check("读钻孔、排层序", hs.Count == 3 && bad.Count == 1 && string.Join("", od) == "填土黏土砂", string.Join(",", od) + bad.Count);
    var lb = StrataMath.Levels(hs[1], od); Check("缺层厚度为 0", lb[1] == 8 && lb[2] == 8 && lb[3] == 1); var sp = StrataMath.Points(hs, 0).Select(x => x.P).ToList(); var tr = Tin.Delaunay(sp); var lv = hs.Select(h => StrataMath.Levels(h, od)).ToList();
    Check("地层体积", tr.Count == 1 && Near(StrataMath.Volume(sp, tr, i => lv[i][0] - lv[i][1]), 100) && Near(StrataMath.Volume(sp, tr, i => lv[i][1] - lv[i][2]), 100) && StrataMath.Border(tr).Count == 3); var gp = StrataMath.Points(hs, 5); Check("往外扩一圈", gp.Count == 6 && gp.Skip(3).All(x => x.P.X < 0 || x.P.Y < 0 || x.P.X + x.P.Y > 10));
    threw = false; try { StrataMath.Order(StrataMath.Read(Csv.Parse("A,0,0,10,a,2\r\nA,,,,b,5\r\nB,1,0,10,b,2\r\nB,,,,a,5\r\n"), true, bad)); } catch (KitException) { threw = true; } Check("层序矛盾给出提示", threw);
}
// ───────────── 管综自动优化 ─────────────
{
    int id = 0; Run R(int cat, double x, double y, double dx, double dy, double l, double z, double w, double h, string sys = "", double z1 = double.NaN) => new Run { Id = ++id, Name = "管" + id, Cat = cat, Sys = sys, A = new P2(x, y), U = new P2(dx, dy), L = l, Z0 = z, Z1 = double.IsNaN(z1) ? z : z1, W = w, H = h, Round = cat == 0 };
    Stat Beam(double x, double y, double w, double d, double z0, double z1) => new Stat { Id = ++id, Name = "梁", Hull = new[] { new P2(x, y), new P2(x + w, y), new P2(x + w, y + d), new P2(x, y + d) }, Z0 = z0, Z1 = z1, Structure = true };
    Plan Go(List<Run> r, List<Stat>? s = null, Opt? o = null) => new Solver(r, s ?? new List<Stat>(), o ?? new Opt()).Go();
    var none = new List<Stat>();

    // 水管垂直穿风管：水管让
    var a = new List<Run> { R(1, 0, 0, 1, 0, 10000, 3000, 800, 400), R(0, 5000, -5000, 0, 1, 10000, 3000, 100, 100, "给水") }; var p = Go(a);
    Check("管综：一处相碰", p.HardBefore == 1 && p.HardAfter == 0 && p.GapAfter == 0, $"{p.HardBefore}/{p.HardAfter}/{p.GapAfter}"); Check("管综：水管让风管", p.Hops[0].Count == 0 && p.Hops[1].Count == 1);
    var h = p.Hops[1][0]; Check("管综：抬压高度刚好留够净距", Near(Math.Abs(h.D), 200 + 50 + 50), h.D); Check("管综：平段盖过风管宽", h.X0 <= 5000 - 400 - 50 && h.X1 >= 5000 + 400 + 50, h.X0 + "~" + h.X1); Check("管综：45 度斜段", Near(h.R, Math.Abs(h.D)));
    var pt = Solver.Points(a[1], p.Hops[1]); Check("管综：六个折点", pt.Count == 6 && Near(pt[0].X, 0) && Near(pt[5].X, 10000) && Near(pt[2].Z, 3000 + h.D));
    p = Go(a, null, new Opt { Order = "水管,风管", Prefer = 3 }); Check("管综：次序可以反过来", p.Hops[0].Count == 1 && p.Hops[1].Count == 0 && p.Hops[0][0].D > 0);
    p = Go(a, null, new Opt { Prefer = 2 }); Check("管综：尽量往下", p.Hops[1][0].D < 0); p = Go(a, null, new Opt { Prefer = 2, Clear = 2800 }); Check("管综：净高不够就往上", p.Hops[1][0].D > 0);
    p = Go(a, null, new Opt { Prefer = 4, Clear = 2800, Reverse = false }); Check("管综：做不到要说原因", p.Fail[1].Contains("净高") && p.HardAfter == 1, p.Fail[1]);
    p = Go(a, null, new Opt { Angle = 90 }); Check("管综：90 度没有斜段", p.Hops[1][0].R == 0 && p.HardAfter == 0 && p.GapAfter == 0, p.GapAfter);
    p = Go(a, null, new Opt { Move = new HashSet<int>() }); Check("管综：都不许动", p.Hops.All(x => x.Count == 0) && p.HardAfter == 1);

    // 重力管不动；梁挡着上面时往下
    a = new List<Run> { R(0, 0, 0, 1, 0, 10000, 3000, 160, 160, "污水", 2900), R(1, 5000, -5000, 0, 1, 10000, 2950, 500, 250) }; p = Go(a); Check("管综：重力管不动，风管让", p.Hops[0].Count == 0 && p.Hops[1].Count == 1 && p.GapAfter == 0);
    p = Go(a, new List<Stat> { Beam(4000, -300, 2000, 600, 3100, 5000) }, new Opt { Prefer = 1 }); Check("管综：上面有梁改走下面", p.Hops[1].Count == 1 && p.Hops[1][0].D < 0 && p.GapAfter == 0, p.GapAfter);

    // 连着三根风管，水管一次翻过去，不做三个弯
    a = new List<Run> { R(0, 0, 0, 1, 0, 20000, 3000, 100, 100, "给水") }; for (int i = 0; i < 3; i++) a.Add(R(1, 8000 + i * 1200, -5000, 0, 1, 10000, 3000, 600, 300)); p = Go(a); Check("管综：相邻几处并成一处", p.Hops[0].Count == 1 && p.HardBefore == 3 && p.GapAfter == 0 && p.Hops[0][0].Who.Count == 3, p.Hops[0].Count);
    a = new List<Run> { R(0, 0, 0, 1, 0, 60000, 3000, 100, 100, "给水"), R(1, 10000, -5000, 0, 1, 10000, 3000, 600, 300), R(1, 50000, -5000, 0, 1, 10000, 3000, 600, 300) }; p = Go(a); Check("管综：离得远分开翻", p.Hops[0].Count == 2 && p.GapAfter == 0, p.Hops[0].Count);
    // 支管、端头太近
    a = new List<Run> { R(1, 0, 0, 1, 0, 10000, 3000, 800, 400), R(0, 500, -5000, 0, 1, 10000, 3000, 100, 100, "给水") }; a[1].Keep.Add(5000); p = Go(a, null, new Opt { Reverse = false }); Check("管综：有支管不翻", p.Fail[1].Contains("支管"), p.Fail[1]); a[1].Keep.Clear(); a[1].L = 5300; p = Go(a, null, new Opt { Reverse = false }); Check("管综：端头太近", p.Fail[1].Contains("两端"), p.Fail[1]);
    // 弱管翻不开时强管让
    a = new List<Run> { R(1, 0, 0, 1, 0, 10000, 3000, 800, 400), R(0, 5000, -5000, 0, 1, 5300, 3000, 100, 100, "给水") }; p = Go(a); Check("管综：弱的让不开，换强的让", p.HardAfter == 0 && p.Hops[0].Count == 1 && p.Fail[1] == "", p.Fail[1]);
    // 直接相连的不算
    a = new List<Run> { R(0, 0, 0, 1, 0, 5000, 3000, 100, 100), R(0, 5000, 0, 0, 1, 5000, 3000, 100, 100) }; a[0].Near.Add(1); a[1].Near.Add(0); Check("管综：相连的不算碰", Go(a).HardBefore == 0);
    // 没选中的是障碍；斜交
    a = new List<Run> { R(1, 0, 0, 1, 0, 10000, 3000, 800, 400), R(0, 2000, -3000, Math.Sqrt(0.5), Math.Sqrt(0.5), 9000, 3000, 100, 100, "给水") }; a[1].Locked = true; p = Go(a); Check("管综：没选中的不动", p.Hops[1].Count == 0 && p.Hops[0].Count == 1 && p.GapAfter == 0); a[1].Locked = false; p = Go(a); Check("管综：斜交", p.Hops[1].Count == 1 && p.GapAfter == 0);
    // 保温算进净距
    a = new List<Run> { R(1, 0, 0, 1, 0, 10000, 3000, 800, 400), R(0, 5000, -5000, 0, 1, 10000, 3300, 100, 100, "给水") }; Check("管综：净距刚好够", Go(a).GapBefore == 0); a[1].Ins = 30; p = Go(a); Check("管综：保温占净距", p.GapBefore == 1 && p.GapAfter == 0 && p.HardBefore == 0); Check("管综：可以不算保温", Go(a, null, new Opt { UseIns = false }).GapBefore == 0);
    Check("管综：次序写错要提示", Throws(() => Go(a, null, new Opt { Order = "消防" })));

    // 随机一大批：结果自己核对一遍，翻弯都在管长以内，不会越改越糟
    var rnd = new Random(7); bool better = true, inside = true; long ms = 0; int left = 0, all = 0;
    for (int t = 0; t < 30; t++)
    {
        a = new List<Run>(); int n = t < 28 ? 24 : 300; double S = t < 28 ? 20000 : 90000; for (int i = 0; i < n; i++) { bool v = i % 2 == 0; int c = rnd.Next(4); double w = c == 1 ? 200 + 100 * rnd.Next(7) : c == 2 ? 100 * rnd.Next(1, 7) : 25 * rnd.Next(1, 9), hh = c == 1 ? 120 + 40 * rnd.Next(8) : c == 2 ? 100 : w, o = rnd.NextDouble() * S; a.Add(R(c, v ? o : 0, v ? 0 : o, v ? 0 : 1, v ? 1 : 0, S, 2900 + 100 * rnd.Next(6), w, hh, rnd.Next(4) == 0 ? "废水" : "给水")); }
        var bs = Enumerable.Range(0, 4).Select(i => Beam(i * S / 4, 0, 300, S, 3500, 4000)).ToList(); var sw = System.Diagnostics.Stopwatch.StartNew(); p = Go(a, bs); ms = Math.Max(ms, sw.ElapsedMilliseconds); if (t < 28) { all += p.HardBefore; left += p.HardAfter; } else Console.WriteLine($"     300 根密集：{p.HardBefore} 处剩 {p.HardAfter} 处");
        if (p.HardAfter > p.HardBefore || p.Fail.All(x => x == "") && p.GapAfter > 0) better = false; for (int i = 0; i < n; i++) { double last = 0; foreach (var q in p.Hops[i]) { if (q.X0 - q.R < last || q.X1 + q.R > a[i].L || q.X1 < q.X0) inside = false; last = q.X1 + q.R; } }
    }
    Check("管综：随机 30 组不会更糟", better); Check("管综：翻弯不重叠不出界", inside); Check("管综：300 根 5 秒内", ms < 5000, ms); Check("管综：大多数能避开", left * 3 < all, $"{left}/{all}"); Console.WriteLine($"     随机 30 组：{all} 处剩 {left} 处，最慢 {ms} ms");
}

fail += CalcTests.Run(); fail += BuildTests.Run(); fail += LayoutTests.Run(); fail += NoteTests.Run();
Console.WriteLine(fail == 0 ? "全部通过" : $"{fail} 项失败"); return fail;

namespace KaifaTools.Kit { internal sealed class KitException : Exception { public KitException(string m) : base(m) { } } }
