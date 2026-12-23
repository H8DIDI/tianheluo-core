// 天河落 · 填充图案和线型（hatch-art）
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.HatchArt
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "hatch-art"; protected override string Name => "填充图案和线型"; protected override string Note => "图案和线型存在你电脑的 CAD 支持文件夹里。图发给别人时，已画好的填充和线能正常看。试用版。";
        const string Own = "0,0,300,300\n0,300,300,0\n0,150,300,150";
        /// <summary>acadiso.pat 所在的支持文件夹，填充图案文件要放这里 CAD 才找得到。</summary>
        string Support() { foreach (var f in new[] { "acadiso.pat", "acad.pat", "acad.lin" }) try { var p = HostApplicationServices.Current.FindFile(f, Db, FindFileHint.Default); if (!string.IsNullOrEmpty(p)) return Path.GetDirectoryName(p); } catch (Autodesk.AutoCAD.Runtime.Exception) { } throw new ToolMsg("没找到 CAD 的支持文件夹。"); }
        static string Nm(string s) { s = s.Trim(); if (!System.Text.RegularExpressions.Regex.IsMatch(s, "^[A-Za-z][A-Za-z0-9_-]{0,30}$")) throw new ToolMsg("名字用英文字母开头，只能有字母、数字、横线。"); return s.ToUpperInvariant(); }
        string Make(string name, string desc, List<KaifaTools.PatternMaker.Row> rows, double sc)
        {
            var f = Path.Combine(Support(), name + ".pat"); if (File.Exists(f) && !File.ReadAllText(f).Contains("THL")) throw new ToolMsg($"已经有别的图案叫 {name}，换个名字。"); File.WriteAllText(f, ";; THL " + desc + "\r\n" + ArtRules.Pat(name, "THL " + desc, rows), Encoding.Default); if (Quiet) return "图案存到 " + f; var ids = Pick("选要填充的封闭线（直接回车 = 只存图案）", "LWPOLYLINE,CIRCLE,ELLIPSE,POLYLINE,SPLINE", false); if (ids.Length == 0) return $"图案 {name} 存好了，在填充命令的「自定义」里能找到。";
            return Tx((tr, sp) => { int n = 0, bad = 0; foreach (var id in ids) { var c = (Curve)tr.GetObject(id, OpenMode.ForRead); if (!c.Closed) { bad++; continue; } var h = new Hatch(); h.SetDatabaseDefaults(Db); sp.AppendEntity(h); tr.AddNewlyCreatedDBObject(h, true); h.LayerId = Draw.Layer(Db, tr, "THL-填充", 8); h.PatternScale = sc; h.SetHatchPattern(HatchPatternType.CustomDefined, name); h.Associative = true; h.AppendLoop(HatchLoopTypes.External, new ObjectIdCollection { id }); h.EvaluateHatch(true); n++; } return $"填了 {n} 处，图案名 {name}。" + (bad > 0 ? $"{bad} 条线没封闭，跳过。" : ""); });
        }
        protected override void Define()
        {
            Add("pat", "做填充图案", "砖、人字拼、六边形这些按真实尺寸做成 CAD 填充图案，直接填。", v => Make(Nm(v.S("n")), ArtRules.Kinds[v.I("k")], ArtRules.Rows(v.I("k"), v.N("w"), v.N("h"), v.N("a"), v.S("own")), v.N("s"))).Text("n", "图案名", "THL_BRICK", "英文").Choice("k", "样式", ArtRules.Kinds).Num("w", "长（六边形是边长）", 300, 0.01).Num("h", "宽", 150, 0.01).Num("a", "转角度 °", 0).Num("s", "填充比例", 1, 0.0001).Memo("own", "单元里的线", Own, 4, "每行 x1,y1,x2,y2，单元大小就是上面的长和宽").If(v => v.I("k") == 8).Preview(v => ArtRules.Show(ArtRules.Rows(v.I("k"), v.N("w"), v.N("h"), v.N("a"), v.S("own")), Math.Max(v.N("w"), v.N("h")) * 6, Math.Max(v.N("w"), v.N("h")) * 6));
            Add("take", "用图上的线做图案", "选一个重复单元里的直线，点单元左下角和右上角，做成填充图案。", v =>
            {
                var ids = Pick("选单元里的线", "LINE,LWPOLYLINE"); var a = At("点单元左下角"); var b = At("点单元右上角", a); double w = Math.Abs(b.X - a.X), h = Math.Abs(b.Y - a.Y), x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y); if (w < 1e-6 || h < 1e-6) throw new ToolMsg("单元没有大小。"); var l = new List<(double, double, double, double)>(); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) foreach (var id in ids) { var c = (Curve)tr.GetObject(id, OpenMode.ForRead); var p = Flat(Points(c)); if (c is Polyline q && q.Closed) p.Add(p[0]); for (int i = 1; i < p.Count; i++) l.Add((p[i - 1].X - x0, p[i - 1].Y - y0, p[i].X - x0, p[i].Y - y0)); } if (l.Count > 400) throw new ToolMsg("单元里线太多（超过 400 段）。"); return Make(Nm(v.S("n")), "自制", ArtRules.Seg(l, w, h), v.N("s"));
            }).Text("n", "图案名", "THL_MY1", "英文").Num("s", "填充比例", 1, 0.0001);
            Add("lt", "带字的线型", "做 ──GAS──GAS── 这种线型，还能把选中的线直接换过去。", v =>
            {
                string n = Nm(v.S("n")), t = v.S("t").Trim(); double d = v.N("d"), h = v.N("h"), g = v.N("g"); if (t.Contains("\"") || t.Contains(",")) throw new ToolMsg("线型里的字不能有引号和逗号。"); var ids = Pick("选要换成这种线型的线（直接回车 = 只建线型）", "LINE,ARC,CIRCLE,LWPOLYLINE,POLYLINE,SPLINE,ELLIPSE", false); var r = Tx((tr, sp) => { var lt = (LinetypeTable)tr.GetObject(Db.LinetypeTableId, OpenMode.ForRead); LinetypeTableRecord q; if (lt.Has(n)) q = (LinetypeTableRecord)tr.GetObject(lt[n], OpenMode.ForWrite); else { lt.UpgradeOpen(); q = new LinetypeTableRecord { Name = n }; lt.Add(q); tr.AddNewlyCreatedDBObject(q, true); } double tw = Sketch.Len(t) * h; q.AsciiDescription = n + " ---- " + t + " ----"; q.PatternLength = d + 2 * g + tw; q.NumDashes = t == "" ? 2 : 3; q.SetDashLengthAt(0, d); if (t == "") { q.PatternLength = d + g; q.SetDashLengthAt(1, -g); } else { q.SetDashLengthAt(1, -g); q.SetShapeStyleAt(1, Db.Textstyle); q.SetShapeNumberAt(1, 0); q.SetShapeOffsetAt(1, new Vector2d(0, -h / 2)); q.SetShapeScaleAt(1, h); q.SetShapeIsUcsOrientedAt(1, false); q.SetShapeRotationAt(1, 0); q.SetTextAt(1, t); q.SetDashLengthAt(2, -(tw + g)); } int c = 0; foreach (var id in ids) { var e = (Entity)tr.GetObject(id, OpenMode.ForRead); if (Locked(tr, e)) continue; e.UpgradeOpen(); e.LinetypeId = q.ObjectId; if (e is Polyline p) p.Plinegen = true; c++; } return $"线型 {n} 建好了" + (c > 0 ? $"，换了 {c} 条线。" : "。") + "显示不出来的话调一下线型比例 LTSCALE。"; }); if (v.B("f") && !Quiet) { var f = SaveTo("线型文件|*.lin", n); File.WriteAllText(f, ArtRules.Lin(n, t, d, h, g), Encoding.Default); r += "\n存到 " + f; } return r;
            }).Text("n", "线型名", "THL_GAS", "英文").Text("t", "中间的字", "GAS", "空着就是普通虚线").Num("d", "线段长", 12, 0.001).Num("h", "字高", 2.5, 0.001).Num("g", "字两边空", 1, 0).Bool("f", "另存一份 .lin 文件给同事", false).Preview(v => ArtRules.LineShow(v.S("t").Trim(), v.N("d"), v.N("h"), v.N("g"), (v.N("d") + 2 * v.N("g") + 3 * v.N("h")) * 5));
            Sketch Fr(Vals v) { var q = ArtRules.Fr[v.I("k")]; bool own = v.I("k") == ArtRules.Fr.Length - 1; return ArtRules.Fractal(own ? v.S("ax") : q.Ax, own ? v.S("ru") : q.Ru, own ? v.N("an") : q.Ang, v.I("it") == 0 ? Math.Max(1, own ? 4 : q.It) : v.I("it"), v.N("s"), v.N("t")); }
            Add("fr", "分形图案", "雪花、龙形、分形树这类，也能自己写规则。", v => Place(Fr(v), "分形图案")).Choice("k", "图案", ArtRules.Fr.Select(q => q.N).ToArray()).Num("it", "层数", 0, 0, 15, "0 是用推荐层数").Num("s", "大小", 1000, 0.001).Num("t", "转角度 °", 0).Text("ax", "起始串", "F--F--F").If(v => v.I("k") == 8).Memo("ru", "规则", "F=F+F--F+F", 3, "F 是画一段，+ - 是转弯，[ ] 是分叉").If(v => v.I("k") == 8).Num("an", "每次转角 °", 60).If(v => v.I("k") == 8).Preview(Fr);
            Add("ice", "冰裂纹", "随机碎拼石、冰裂纹窗花。", v => Place(ArtRules.Crack(v.N("w"), v.N("h"), v.N("c"), v.N("g"), v.I("sd"), v.N("ev")), "冰裂纹")).Num("w", "宽", 3000, 0.01).Num("h", "高", 2000, 0.01).Num("c", "石块大小", 350, 0.01).Num("g", "缝宽", 15, 0).Num("ev", "均匀程度 0 到 1", 0.4, 0, 1).Num("sd", "换一种随机", 1, 0).Preview(v => ArtRules.Crack(v.N("w"), v.N("h"), v.N("c"), v.N("g"), v.I("sd"), v.N("ev")));
            Sketch Cv(Vals v) => ArtRules.Curve(v.I("k"), v.S("f"), v.S("y"), v.N("a"), v.N("b"), v.I("n"), v.N("s"));
            Add("fx", "函数曲线", "写算式画曲线，能用 sin cos tan sqrt abs ln exp pi。", v => Place(Cv(v), "函数曲线")).Choice("k", "哪种", new[] { "y = f(x)", "x = f(t)，y = g(t)", "极坐标 r = f(t)" }).Text("f", "算式 f", "50*sin(x/20)").Text("y", "算式 g", "50*sin(t)").If(v => v.I("k") == 1).Num("a", "从", 0).Num("b", "到", 250).Num("n", "分几段", 200, 2, 20000).Num("s", "放大倍数", 1, 1e-6).Preview(Cv);
        }
    }
}
