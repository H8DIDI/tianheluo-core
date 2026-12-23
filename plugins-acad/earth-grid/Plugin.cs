// 天河落 · 方格网土方与地形（earth-grid）
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.EarthGrid
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "earth-grid"; protected override string Name => "方格网土方与地形"; protected override string Note => "右边是示例地形的样子，开始后再在图上选高程点。结果要专业人员复核。试用版。";
        static readonly string[] Units = { "米（测量图）", "毫米（建筑图）" }; static double U(Vals v) => v.I("unit") == 1 ? 1000 : 1;

        /// <summary>从选中的对象里取高程点：高程文字、点、带高程的图块、三维线、有标高的线。结果按米。</summary>
        List<Pt3> Read(ObjectId[] ids, double u, bool text)
        {
            var r = new List<Pt3>(); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) foreach (var id in ids)
                {
                    var o = tr.GetObject(id, OpenMode.ForRead); void P(Point3d p, double z) => r.Add(new Pt3(p.X / u, p.Y / u, z)); if (o is DBText t) { if (text && Whole(t.TextString) is double z) P(t.Position, z); } else if (o is MText m) { if (text && Whole(m.Text) is double z) P(m.Location, z); } else if (o is DBPoint q) { if (Math.Abs(q.Position.Z) > 1e-9) P(q.Position, q.Position.Z / u); }
                    else if (o is BlockReference b) { double? z = Math.Abs(b.Position.Z) > 1e-9 ? b.Position.Z / u : (double?)null; if (z == null) foreach (ObjectId a in b.AttributeCollection) if (Whole(((AttributeReference)tr.GetObject(a, OpenMode.ForRead)).TextString) is double w) { z = w; break; } if (z is double k) P(b.Position, k); } else if (o is Curve c && (o is Polyline3d || o is Line || o is Polyline)) { var l = Points(c); if (o is Polyline && l.Count > 0 && Math.Abs(l[0].Z) < 1e-9) continue; foreach (var p in l) if (Math.Abs(p.Z) > 1e-9) P(p, p.Z / u); }
                }
            return r;
        }
        static double? Whole(string s) { s = (s ?? "").Trim().TrimStart('H', 'h', '=', '△', '▽', ' '); return System.Text.RegularExpressions.Regex.IsMatch(s, @"^[-+]?\d+(\.\d+)?$") ? NumOf(s) : null; }
        Surf Ground(Vals v, string what = "选高程点（数字文字、点、高程图块、带高程的线）") { var p = Read(Pick(what, "TEXT,MTEXT,POINT,INSERT,LINE,LWPOLYLINE,POLYLINE"), U(v), v.B("txt")); if (p.Count < 3) throw new ToolMsg($"只读到 {p.Count} 个高程点。检查一下：文字要是纯数字，点和线要带高程；选了「认文字」没有。"); return new Surf(p, v.N("me")); }
        List<Pt> Line(string msg, double u) { var id = One(msg, typeof(Polyline), typeof(Line), typeof(Polyline3d), typeof(Polyline2d)); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) return Points((Curve)tr.GetObject(id, OpenMode.ForRead)).Select(p => new Pt(p.X / u, p.Y / u)).ToList(); }
        static Act Src(Act a) => a.Choice("unit", "图纸单位", Units).Bool("txt", "认数字文字当高程点", true).Num("me", "三角形最大边长 m", 0, 0, 1e6, "0 是不限");
        static Func<double, double, double?> Flat(Vals v, double x0, double y0, double dz) => (x, y) => v.N("z") + dz + (x - x0) * v.N("ix") / 100 + (y - y0) * v.N("iy") / 100;

        protected override void Define()
        {
            Sketch Demo(Vals v, bool bal) { var t = EarthRules.Demo(); var e = new[] { new Pt(12, 8), new Pt(108, 12), new Pt(104, 72), new Pt(30, 74) }; double a = Math.Max(5, v.N("a")), x0 = 12, y0 = 8; Func<double, List<Cell>> run = d => EarthRules.Grid(e, a, x0, y0, t.Z, bal ? Flat(v, x0, y0, d) : (x, y) => t.Z(x, y) + Math.Sin(x / 15), v.I("way") == 1); double dz = bal && v.I("mode") == 1 ? EarthRules.Balance(run, -100, 100, v.N("k")) : 0; return EarthRules.DrawGrid(run(dz), a, e, a / 20); }
            Src(Add("grid", "方格网土方", "选高程点和场地边界，设计面可以是平的、带坡的，也能自动找填挖平衡标高。", v =>
            {
                var t = Ground(v); double u = U(v), a = v.N("a"); var e = Line("选场地边界（闭合多段线）", u); if (e.Count < 3) throw new ToolMsg("边界至少要 3 个点。"); double x0 = e.Min(p => p.X), y0 = e.Min(p => p.Y); Func<double, List<Cell>> run = d => EarthRules.Grid(e, a, x0, y0, t.Z, Flat(v, x0, y0, d), v.I("way") == 1); double dz = 0; if (v.I("mode") == 1) dz = EarthRules.Balance(run, t.Min - v.N("z") - 50, t.Max - v.N("z") + 50, v.N("k")); var cs = run(dz); return Done(cs, a, e, v, u, v.I("mode") == 1 ? $"\n平衡标高（边界左下角处）{v.N("z") + dz:0.00} m。" : "");
            })).Num("a", "方格边长 m", 20, 0.5).Choice("mode", "设计标高", new[] { "自己填", "自动找填挖平衡" }).Num("z", "设计标高 m", 46, hint: "边界左下角处").Num("ix", "向右坡度 %", 0, -100, 100, "向右升为正").Num("iy", "向上坡度 %", 0, -100, 100).Num("k", "填 = 挖 ×", 1.0, 0.1, 5, "考虑松散、沉降").If(v => v.I("mode") == 1).Choice("way", "体积算法", new[] { "每格分 10×10 累加（更准）", "四角点公式（整格）" }).Num("h", "字高 m", 1, 0.01).Bool("x", "同时存一份 Excel", true).Preview(v => Demo(v, true));
            Src(Add("two", "两期土方", "前后两次测量的高程点各选一次，算中间的填挖。", v => { var t0 = Ground(v, "选前一期的高程点"); var t1 = Ground(v, "选后一期的高程点"); double u = U(v), a = v.N("a"); var e = Line("选计算边界（闭合多段线）", u); return Done(EarthRules.Grid(e, a, e.Min(p => p.X), e.Min(p => p.Y), t0.Z, t1.Z, v.I("way") == 1), a, e, v, u, ""); })).Num("a", "方格边长 m", 20, 0.5).Choice("way", "体积算法", new[] { "每格分 10×10 累加（更准）", "四角点公式（整格）" }).Num("h", "字高 m", 1, 0.01).Bool("x", "同时存一份 Excel", true).Preview(v => Demo(v, false));
            Src(Add("contour", "三角网和等高线", "用高程点建三角网，画等高线。线带真实高程。", v => { var t = Ground(v); double u = U(v); return Tx((tr, sp) => { int n = 0; if (v.B("net")) n = Put(tr, sp, Z(t.Net(), u), Point3d.Origin, u); int m = Put(tr, sp, EarthRules.Contours(t, v.N("s"), v.I("b"), v.N("h"), u), Point3d.Origin, u); return $"用了 {t.P.Count} 个高程点，{t.T.Count} 个三角形，高程 {t.Min:0.00} 到 {t.Max:0.00} m，画了等高线和注记 {m} 个" + (n > 0 ? $"，三角网 {n} 条边。" : "。"); }); })).Num("s", "等高距 m", 0.5, 0.01).Num("b", "每几条一根计曲线", 5, 0, 100, "0 是不要").Num("h", "注记字高 m", 1.5, 0.01).Bool("net", "把三角网也画出来", false).Preview(v => { var t = EarthRules.Demo(); var s = new Sketch(); if (v.B("net")) s.Add(t.Net()); s.Add(EarthRules.Contours(t, v.N("s"), v.I("b"), v.N("h"), 1)); return s; });
            Src(Add("cut", "切断面", "沿一条线切地形剖面，也能把设计线或后一期地形叠上去。", v =>
            {
                var t = Ground(v); Surf t1 = v.I("two") == 1 ? Ground(v, "选后一期（或设计面）的高程点") : null; double u = U(v); var ln = Line("选断面线", u); var L = Lines(v, ln, t, t1 == null ? (Func<double, double, double?>)null : t1.Z); return Place(EarthRules.DrawCut(v.S("t"), L, v.N("vs"), v.N("h"), v.N("tick")), "断面图", u) + Area(L);
            })).Choice("two", "叠一条线", new[] { "不叠", "叠另一批高程点", "叠水平设计标高" }).Num("z", "设计标高 m", 46).If(v => v.I("two") == 2).Num("st", "取点间距 m", 2, 0.05).Num("vs", "竖向放大", 5, 0.1, 100).Num("tick", "表格间距 m", 0, 0, 1e5, "0 是自动").Num("h", "字高 m", 1, 0.01).Text("t", "图名", "1-1 断面").Preview(v => { var t = EarthRules.Demo(); return EarthRules.DrawCut(v.S("t"), Lines(v, new[] { new Pt(5, 20), new Pt(60, 30), new Pt(112, 60) }, t, v.I("two") == 1 ? (x, y) => t.Z(x, y) + 1.5 * Math.Sin(x / 12) : (Func<double, double, double?>)null), v.N("vs"), v.N("h"), v.N("tick")); });
            Add("pts", "坐标文件放高程点", "读 txt、csv、dat，每行最后三个数是坐标和高程，画成点和数字。", v => { var p = EarthRules.Read(Files_(v.S("f")), v.I("xy") == 1); if (p.Count == 0) throw new ToolMsg("文件里没读到坐标。"); double u = U(v); return Tx((tr, sp) => { Put(tr, sp, Z(Dots(p, v), u), Point3d.Origin, u); return $"放了 {p.Count} 个高程点。看不到的话双击滚轮。"; }); }).Open("f", "坐标文件", "坐标文件|*.txt;*.csv;*.dat;*.xyz|全部|*.*").Choice("xy", "前两个数的顺序", new[] { "先东（Y）后北（X）", "先北（X）后东（Y）" }).Choice("unit", "图纸单位", Units).Num("h", "字高 m", 1, 0.01).Preview(v => Dots(EarthRules.Demo().P, v));
        }
        static IEnumerable<string> Files_(string f) { if (!File.Exists(f)) throw new ToolMsg("先选坐标文件。"); return KaifaTools.Kit.Csv.Decode(File.ReadAllBytes(f)).Split('\n'); }
        static Sketch Dots(IEnumerable<Pt3> p, Vals v) { var s = new Sketch(); double h = v.N("h"); foreach (var q in p) { s.On("THL-高程点", 1); s.Point(q.X, q.Y, q.Z); s.On("THL-高程注记", 3); s.Text(q.Z.ToString("0.00", Args.IC), q.X + h * .4, q.Y + h * .2, h); } return s; }
        static Sketch Z(Sketch s, double u) { foreach (var i in s.Items) { i.Z *= u; if (i.Zs != null) i.Zs = i.Zs.Select(z => z * u).ToList(); } return s; }
        static List<(string, short, IList<(double S, double? Z)>)> Lines(Vals v, IList<Pt> ln, Surf t, Func<double, double, double?> two) { var r = new List<(string, short, IList<(double S, double? Z)>)> { ("地面标高", 3, EarthRules.Cut(ln, v.N("st"), t.Z)) }; if (v.I("two") == 2) r.Add(("设计标高", 1, EarthRules.Cut(ln, v.N("st"), (x, y) => v.N("z")))); else if (two != null) r.Add(("后期标高", 1, EarthRules.Cut(ln, v.N("st"), two))); return r; }
        static string Area(List<(string, short, IList<(double S, double? Z)>)> l) { if (l.Count < 2) return ""; var (f, c) = EarthRules.Between(l[0].Item3, l[1].Item3); return $"\n断面填 {f:0.00} m²，挖 {c:0.00} m²。"; }
        string Done(List<Cell> cs, double a, IList<Pt> e, Vals v, double u, string more)
        {
            if (cs.Count == 0) throw new ToolMsg("边界里没有方格。"); var r = Tx((tr, sp) => { Put(tr, sp, EarthRules.DrawGrid(cs, a, e, v.N("h")), Point3d.Origin, u); return $"填 {cs.Sum(c => c.Fill):0.0} m³，挖 {cs.Sum(c => c.Cut):0.0} m³，面积 {cs.Sum(c => c.Area):0.0} m²。{more}"; }); double miss = Math.Abs(Area(e)) - cs.Sum(c => c.Area); if (miss > Math.Abs(Area(e)) * .02) r += $"\n注意：边界里约有 {miss:0} m² 没有地形数据，没算进去。"; if (!v.B("x") || Quiet) return r;
            var o = new List<object[]> { new object[] { "列", "行", "左下角 X", "左下角 Y", "面积 m²", "填 m³", "挖 m³" } }; foreach (var c in cs) o.Add(new object[] { c.I + 1, c.J + 1, c.X, c.Y, Math.Round(c.Area, 2), Math.Round(c.Fill, 2), Math.Round(c.Cut, 2) }); o.Add(new object[] { "合计", "", "", "", Math.Round(cs.Sum(c => c.Area), 2), Math.Round(cs.Sum(c => c.Fill), 2), Math.Round(cs.Sum(c => c.Cut), 2) }); try { var f = SaveTo("Excel|*.xlsx", "方格网土方"); SaveXlsx(f, Sheet("方格网土方", o)); r += "\n表存到 " + f; } catch (OperationCanceledException) { } return r;
        }
        static double Area(IList<Pt> p) { double s = 0; for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a.X * b.Y - a.Y * b.X; } return s / 2; }
    }
}
