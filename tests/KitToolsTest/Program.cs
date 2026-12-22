using System.IO.Compression;
using KaifaTools.BankBuild;
using KaifaTools.Cable3d;
using KaifaTools.CircuitKit;
using KaifaTools.Coverage;
using KaifaTools.ElemSplit;
using KaifaTools.GridTools;
using KaifaTools.InsulBatch;
using KaifaTools.Kit;
using KaifaTools.LineBuild;
using KaifaTools.MepIso;
using KaifaTools.PanelSld;
using KaifaTools.PatternMaker;
using KaifaTools.SizeTypes;
using KaifaTools.SlabSlope;
using KaifaTools.StairQuick;
using KaifaTools.StudFrame;
using KaifaTools.SweepBuild;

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
Console.WriteLine(fail == 0 ? "全部通过" : $"{fail} 项失败"); return fail;

namespace KaifaTools.Kit { internal sealed class KitException : Exception { public KitException(string m) : base(m) { } } }
