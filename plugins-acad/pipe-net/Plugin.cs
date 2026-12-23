// 天河落 · 雨污水管网计算（pipe-net）
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.PipeNet
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "pipe-net"; protected override string Name => "雨污水管网计算"; protected override string Note => "雨水按暴雨强度公式和推理公式满流算，污水按总变化系数和非满流算，水力用曼宁公式。暴雨公式参数各地不同，要改成当地的。结果需要专业复核。试用版。";
        const string Demo = "Y1,Y2,40,0.35,0,45.60,45.40\nY2,Y3,40,0.40,0,45.40,45.25\nY5,Y3,35,0.30,0,45.50,45.25\nY3,Y4,45,0.45,0,45.25,45.00\nY4,Y6,50,0.50,0,45.00,44.80";
        static Act Rain(Act a) => a.Choice("kind", "算什么", new[] { "雨水", "污水" }).Num("A1", "暴雨公式 A1", 10, 0.01, 1000, "q=167A1(1+C·lgP)/(t+b)^n").If(R).Num("C", "暴雨公式 C", 0.8, 0, 10).If(R).Num("b", "暴雨公式 b", 10, 0, 100).If(R).Num("n", "暴雨公式 n", 0.7, 0.01, 2).If(R).Num("P", "重现期 P 年", 3, 0.1, 1000).If(R).Num("t1", "地面集水时间 min", 10, 1, 60).If(R).Num("psi", "径流系数", 0.65, 0.01, 1).If(R).Num("q0", "污水比流量 L/(s·ha)", 0.6, 0, 100).If(v => !R(v)).Num("nn", "粗糙系数", 0.013, 0.005, 0.05, "混凝土 0.013，塑料 0.01").Num("cov", "最小覆土 m", 0.7, 0, 20).Num("imin", "最小坡度 ‰", 3, 0.1, 100).Num("vmin", "最小流速 m/s", 0.75, 0.1, 3, "污水一般 0.6").Text("dn", "可用管径", "300,400,500,600,800,1000,1200,1500,1800,2000").Choice("join", "管道接法", new[] { "管顶平接", "水面平接" });
        static bool R(Vals v) => v.I("kind") == 0;
        static Opt O(Vals v) { var d = v.Nums("dn").Select(x => (int)x).Where(x => x > 0).ToArray(); if (d.Length == 0) throw new ToolMsg("可用管径不能空。"); return new Opt { Rain = R(v), A1 = v.N("A1"), C = v.N("C"), Tb = v.N("b"), Nn = v.N("n"), P = v.N("P"), T1 = v.N("t1"), Psi = v.N("psi"), Q0 = v.N("q0"), N = v.N("nn"), Cover = v.N("cov"), Imin = v.N("imin") / 1000, Vmin = v.N("vmin"), Dn = d, Top = v.I("join") == 0 }; }

        protected override void Define()
        {
            Rain(Add("table", "填表算管网", "没有管网图也能算：每段管填一行，出水力计算表。", v => { var o = O(v); return Table(v, o.Rain ? "雨水管水力计算表" : "污水管水力计算表", NetRules.Rows(NetRules.Run(NetRules.Read(v.Rows("m")), o), o)); }).Memo("m", "管段", Demo, 7, "起井,止井,长 m,面积 ha,集中流量 L/s,起地面,止地面。能从 Excel 粘")).Out(3).Preview(v => { var o = O(v); return TablePic(NetRules.Rows(NetRules.Run(NetRules.Read(v.Rows("m")), o), o)); });
            Rain(Add("draw", "从图上的管线算", "选管线和地面标高文字，点出口。自动编井号、定流向、选管径，把结果标回图上。", v =>
            {
                double u = v.I("unit") == 1 ? 1000 : 1; var lines = new List<List<Pt>>(); var tx = new List<(Pt P, double Z)>(); var ids = Pick("选管线", "LINE,LWPOLYLINE,POLYLINE"); var tid = Pick("选地面标高文字（井附近的数字）", "TEXT,MTEXT"); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) { foreach (var id in ids) lines.Add(Flat(Points((Curve)tr.GetObject(id, OpenMode.ForRead)))); foreach (var id in tid) { var e = tr.GetObject(id, OpenMode.ForRead); var t = e as DBText; var m = e as MText; var z = NumOf(t != null ? t.TextString : m.Text); if (z != null) { var p = t != null ? t.Position : m.Location; tx.Add((new Pt(p.X, p.Y), z.Value)); } } }
                var op = At("点出口井的位置"); double far = v.N("near") * u; double? G(Pt p) { if (tx.Count == 0) return null; var b = tx.OrderBy(t => t.P.To(p)).First(); return b.P.To(p) <= far ? b.Z : (double?)null; } var s = NetRules.FromLines(lines, new Pt(op.X, op.Y), v.N("tol") * u, u, G, v.S("pre")); NetRules.Share(s, v.N("area")); var o = O(v); var r = NetRules.Run(s, o); var a = Tx((tr, sp) => $"标注了 {r.Count} 段管，{Put(tr, sp, NetRules.Plan(r, v.N("h") * u, o.Rain, u), Point3d.Origin)} 个对象。汇水面积按管长分摊，不均匀的话用「填表算管网」。"); int w = r.Count(x => x.Warn != ""); return a + (w > 0 ? $"\n有 {w} 段有提醒，看表最后一列。" : "") + "\n" + Table(v, o.Rain ? "雨水管水力计算表" : "污水管水力计算表", NetRules.Rows(r, o));
            }).Choice("unit", "图纸单位", new[] { "米", "毫米" }).Num("area", "总汇水面积 ha", 2, 0).Text("pre", "井号前缀", "Y").Num("near", "标高文字离井最远 m", 10, 0.1).Num("tol", "端点合并距离 m", 0.5, 0).Num("h", "字高 m", 1.5, 0.01)).Out(1.5).Preview(v =>
            {
                var p = new[] { new Pt(0, 0), new Pt(40, 5), new Pt(80, 0), new Pt(75, 38), new Pt(125, -5), new Pt(172, 6) }; var l = new List<List<Pt>> { new List<Pt> { p[0], p[1] }, new List<Pt> { p[1], p[2] }, new List<Pt> { p[3], p[2] }, new List<Pt> { p[2], p[4] }, new List<Pt> { p[4], p[5] } }; var s = NetRules.FromLines(l, p[5], .5, 1, q => 45.6 - q.X / 200, v.S("pre")); NetRules.Share(s, v.N("area")); var o = O(v); var k = NetRules.Plan(NetRules.Run(s, o), v.N("h"), o.Rain, 1); k.On("管线", 7); foreach (var a in l) k.Poly(a); return k;
            });
            Add("storm", "暴雨强度表", "按当地公式列出不同重现期、不同历时的暴雨强度。", v => Table(v, "暴雨强度表 L/(s·ha)", Storm(v))).Num("A1", "公式 A1", 10, 0.01).Num("C", "公式 C", 0.8, 0).Num("b", "公式 b", 10, 0).Num("n", "公式 n", 0.7, 0.01).Text("P", "重现期 年", "1,2,3,5,10,20,50").Text("t", "历时 min", "5,10,15,20,30,45,60,90,120").Out(3).Preview(v => TablePic(Storm(v)));
            Add("septic", "化粪池容积", "按 GB 50015 的公式算有效容积。", v => Table(v, "化粪池容积计算", Tank(v))).Num("m", "服务人数", 500, 1).Num("bf", "实际使用人数 %", 70, 1, 100, "住宅 70，办公 40").Num("qw", "污水量 L/(人·天)", 170, 1).Num("tw", "停留时间 h", 12, 1, 72).Num("qn", "污泥量 L/(人·天)", 0.7, 0.01).Num("tn", "清掏周期 天", 180, 1).Num("bx", "新鲜污泥含水率 %", 95, 1, 99.9).Num("ms", "污泥发酵减量系数", 0.8, 0.01, 1).Out(3).Preview(v => TablePic(Tank(v)));
        }
        static string F(double v, int d = 2) => v.ToString("F" + d, Args.IC);
        static List<string[]> Storm(Vals v) { var P = v.Nums("P"); var r = new List<string[]> { new[] { "历时 min" }.Concat(P.Select(p => "P=" + p + " 年")).ToArray() }; foreach (var t in v.Nums("t")) r.Add(new[] { t.ToString(Args.IC) }.Concat(P.Select(p => F(NetRules.Storm(new Opt { A1 = v.N("A1"), C = v.N("C"), Tb = v.N("b"), Nn = v.N("n"), P = p }, t), 1))).ToArray()); return r; }
        static List<string[]> Tank(Vals v) { var (w, n, a) = NetRules.Septic(v.N("m"), v.N("bf"), v.N("qw"), v.N("tw"), v.N("qn"), v.N("tn"), v.N("bx"), v.N("ms")); return new List<string[]> { new[] { "项目", "公式", "结果 m³" }, new[] { "污水部分 Vw", "m·bf·qw·tw/(24×1000)", F(w) }, new[] { "污泥部分 Vn", "m·bf·qn·tn·(1−bx)·Ms×1.2/((1−bn)×1000)，bn=90%", F(n) }, new[] { "有效容积 V", "Vw + Vn", F(a) } }; }
    }
}
