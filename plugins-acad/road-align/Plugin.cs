// 天河落 · 道路平纵横（road-align）
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Thl.Acad.EarthGrid;

namespace Thl.Acad.RoadAlign
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "road-align"; protected override string Name => "道路平纵横"; protected override string Note => "图纸要按米画。右边是示例，开始后在自己的图上选线和高程点。没有查规范的半径、坡度限值，要专业人员复核。试用版。";
        static readonly Pt[] Jd = { new Pt(0, 0), new Pt(230, 60), new Pt(420, -60), new Pt(640, 20) };
        List<Pt> Pl(string msg) { var id = One(msg, typeof(Polyline), typeof(Line), typeof(Polyline3d), typeof(Polyline2d)); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) return Points((Curve)tr.GetObject(id, OpenMode.ForRead), .001).Select(p => new Pt(p.X, p.Y)).ToList(); }
        Surf Ground(Vals v)
        {
            var r = new List<Pt3>(); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) foreach (var id in Pick("选高程点（数字文字、点、高程图块、带高程的线）", "TEXT,MTEXT,POINT,INSERT,LINE,LWPOLYLINE,POLYLINE"))
                {
                    var o = tr.GetObject(id, OpenMode.ForRead); void T(Point3d p, string t) { t = (t ?? "").Trim(); if (v.B("txt") && System.Text.RegularExpressions.Regex.IsMatch(t, @"^[-+]?\d+(\.\d+)?$")) r.Add(new Pt3(p.X, p.Y, NumOf(t).Value)); } void Z(Point3d p) { if (Math.Abs(p.Z) > 1e-9) r.Add(new Pt3(p.X, p.Y, p.Z)); } if (o is DBText a) T(a.Position, a.TextString); else if (o is MText b) T(b.Location, b.Text); else if (o is DBPoint q) Z(q.Position); else if (o is BlockReference k) { if (Math.Abs(k.Position.Z) > 1e-9) Z(k.Position); else foreach (ObjectId e in k.AttributeCollection) { int n = r.Count; T(k.Position, ((AttributeReference)tr.GetObject(e, OpenMode.ForRead)).TextString); if (r.Count > n) break; } } else if (o is Curve c) foreach (var p in Points(c)) Z(p);
                }
            if (r.Count < 3) throw new ToolMsg($"只读到 {r.Count} 个高程点。文字要是纯数字，点和线要带高程。"); return new Surf(r, v.N("me"));
        }
        static List<(double S, double? Z)> Gl(IList<Pt> ln, double s0, Surf t) => EarthRules.Cut(ln, 2, t.Z).Select(p => (p.S + s0, p.Z)).ToList();
        static Act Src(Act a) => a.Text("s0", "起点桩号", "K0+000").Bool("txt", "认数字文字当高程点", true).Num("me", "三角形最大边长", 0, 0, 1e6, "0 是不限");
        const string Pv = "K0+000,46,0\nK0+040,47.2,1500\nK0+110,46.4,0";
        static List<Sect> Sects(IList<Pt> ln, double s0, Surf t, Grade g, Vals v)
        {
            var a = new Align(ln, _ => (0, 0), s0); var r = new List<Sect>(); double st = v.N("st"); var ks = new List<double> { a.S0 }; for (double k = (Math.Floor(a.S0 / st) + 1) * st; k < a.End - 1e-6; k += st) ks.Add(k); ks.Add(a.End); foreach (var k in ks) { var z = g.Z(k); if (z == null) continue; var p = a.At(k); var q = RoadRules.Cross(k, v.N("w") / 2, v.N("i"), v.N("mf"), v.N("mc"), v.N("far"), z, x => t.Z(p.X + x * Math.Sin(p.H), p.Y - x * Math.Cos(p.H))); if (q.Road.Count > 0) r.Add(q); } if (r.Count == 0) throw new ToolMsg("没有算出横断面：路线要在地形范围里，设计线的桩号要对上。"); return r;
        }

        protected override void Define()
        {
            Align Al(Vals v, IList<Pt> jd) => new Align(jd, RoadRules.Rl(v.N("R"), v.N("Ls"), v.Rows("each")), RoadRules.Station(v.S("s0")));
            Add("plan", "平曲线、桩号", "选一条交点折线，自动加圆曲线和缓和曲线，标桩号，出曲线要素表和逐桩坐标表。", v => { var jd = Pl("选交点折线（多段线，从起点画到终点）"); var a = Al(v, jd); var r = Tx((tr, sp) => { int n = Put(tr, sp, RoadRules.Plan(a, jd, v.N("st"), v.N("h"), v.N("w") / 2), Point3d.Origin); return $"路线长 {a.Len:0.00} m，终点 {RoadRules.Kn(a.End)}，画了 {n} 个对象。"; }); r += "\n" + Table(v, "曲线要素表", RoadRules.BendRows(a)); if (v.B("xy")) r += "\n" + Table(v, "逐桩坐标表", RoadRules.StakeRows(a, v.N("st"))); return r; }).Text("s0", "起点桩号", "K0+000").Num("R", "圆曲线半径 m", 120, 0, 1e6, "0 是不设").Num("Ls", "缓和曲线长 m", 35, 0, 1e4, "0 是不设").Memo("each", "单独设的交点", "JD2,100,30", 3, "每行：JD号,半径,缓长").Num("st", "桩距 m", 20, 1).Num("w", "路宽 m", 9, 0, 200, "0 是不画边线").Num("h", "字高 m", 3, 0.1).Bool("xy", "逐桩坐标表", true).Out(3).Preview(v => RoadRules.Plan(Al(v, Jd), Jd, v.N("st"), v.N("h"), v.N("w") / 2));
            Src(Add("prof", "纵断面", "选中线和高程点，按变坡点画设计线、竖曲线和资料表。", v => { var ln = Pl("选道路中线"); var t = Ground(v); return Place(RoadRules.Prof(Gl(ln, RoadRules.Station(v.S("s0")), t), new Grade(RoadRules.Pvi(v.Rows("pvi"))), v.N("st"), v.N("vs"), v.N("h"), v.S("t")), "纵断面图"); })).Memo("pvi", "变坡点", Pv, 5, "每行：桩号,标高,竖曲线半径").Num("st", "桩距 m", 10, 1).Num("vs", "竖向放大", 10, 0.1, 100).Num("h", "字高 m", 1.2, 0.05).Text("t", "图名", "道路纵断面图").Preview(v => RoadRules.Prof(Gl(new[] { new Pt(3, 20), new Pt(60, 35), new Pt(112, 60) }, RoadRules.Station(v.S("s0")), EarthRules.Demo()), new Grade(RoadRules.Pvi(v.Rows("pvi"))), v.N("st"), v.N("vs"), v.N("h"), v.S("t")));
            Src(Add("sect", "横断面和土方", "沿中线每隔一段切横断面，放坡到地面，按平均断面法算土方。", v => { var ln = Pl("选道路中线"); var t = Ground(v); var l = Sects(ln, RoadRules.Station(v.S("s0")), t, new Grade(RoadRules.Pvi(v.Rows("pvi"))), v); var rows = RoadRules.Volume(l); var z = rows[rows.Count - 1]; return Place(RoadRules.DrawSects(l, v.N("h"), v.I("c")), "横断面图") + "\n" + Table(v, "土方量表", rows) + (l.Count > 1 ? $"\n总填方 {z[6]} m³，总挖方 {z[7]} m³。" : "") + (l.Any(q => q.Left == 0 || q.Right == 0) ? "\n注意：有的断面边坡没碰到地面（超出地形或放坡太远），那一侧没算边坡。" : ""); })).Memo("pvi", "变坡点", Pv, 4, "每行：桩号,标高,竖曲线半径").Num("st", "断面间距 m", 20, 0.5).Num("w", "路基宽 m", 12, 1).Num("i", "路拱横坡 %", 2, 0, 20).Num("mf", "填方边坡 1:", 1.5, 0.01, 20).Num("mc", "挖方边坡 1:", 1, 0.01, 20).Num("far", "最多放坡 m", 30, 1, 500).Num("h", "字高 m", 0.8, 0.05).Num("c", "一行几个", 3, 1, 50).Out(1).Preview(v => RoadRules.DrawSects(Sects(new[] { new Pt(14, 25), new Pt(60, 35), new Pt(105, 50) }, RoadRules.Station(v.S("s0")), EarthRules.Demo(), new Grade(RoadRules.Pvi(v.Rows("pvi"))), v), v.N("h"), v.I("c")));
            Add("calc", "竖曲线计算表", "不用图，按变坡点直接出每个桩的设计标高。", v => { var g = new Grade(RoadRules.Pvi(v.Rows("pvi"))); return Table(v, "设计标高表", Lv(g, v.N("st"))); }).Memo("pvi", "变坡点", Pv, 6, "每行：桩号,标高,竖曲线半径").Num("st", "桩距 m", 10, 0.5).Out(3).Preview(v => TablePic(Lv(new Grade(RoadRules.Pvi(v.Rows("pvi"))), v.N("st"))));
        }
        static List<string[]> Lv(Grade g, double st) { var r = new List<string[]> { new[] { "桩号", "切线标高", "竖距", "设计标高" } }; var ks = new SortedSet<double>(); double a = g.P[0].K, b = g.P[g.P.Count - 1].K; for (double k = Math.Ceiling(a / st) * st; k <= b + 1e-6; k += st) ks.Add(Math.Round(k, 3)); ks.Add(a); ks.Add(b); for (int i = 1; i < g.P.Count - 1; i++) { ks.Add(Math.Round(g.P[i].K - g.T(i), 3)); ks.Add(g.P[i].K); ks.Add(Math.Round(g.P[i].K + g.T(i), 3)); } var q = new Grade(g.P.Select(p => (p.K, p.H, 0.0))); foreach (var k in ks) { double t = q.Z(k) ?? 0, z = g.Z(k) ?? 0; r.Add(new[] { RoadRules.Kn(k), t.ToString("0.000", Args.IC), (z - t).ToString("0.000", Args.IC), z.ToString("0.000", Args.IC) }); } return r; }
    }
}
