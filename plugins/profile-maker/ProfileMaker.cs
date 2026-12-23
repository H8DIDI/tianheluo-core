using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.ProfileMaker;

namespace KaifaTools.Commands;

/// <summary>轮廓族：从选中的线，或按型钢、线条参数生成，载入项目。</summary>
public class ProfileMakerCommand : KitCommand
{
    protected override string Title => "轮廓族生成";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "轮廓族用在墙饰条、楼板边、栏杆扶手、檐沟、竖梃上。", "从选中的线生成（一圈闭合线，可带孔）", "按尺寸生成型钢、线条等常用断面"); if (m < 0) return; List<List<P2>> loops; List<List<Curve>>? raw = null; string name;
        if (m == 0)
        {
            var es = c.SelectedOrPick(e => e is CurveElement or CurveByPoints, "一圈闭合的线"); raw = K.Chains(es.Select(e => K.CurveOf(e)!)); if (raw.Any(l => K.Points(l) is var p && (p.Count < 3 || p[0].DistanceTo(p[p.Count - 1]) > K.Ft(2)))) throw new KitException("选中的线没有闭合。"); var v = c.View; XYZ rx = v is View3D ? XYZ.BasisX : v.RightDirection, uy = v is View3D ? XYZ.BasisY : v.UpDirection; var a = new Ask(Title, $"{es.Count} 条线，{raw.Count} 圈。按当前视图的方向取形状。", "profile-0").Text("n", "族名称", "自定义轮廓", true).Choice("o", "原点放在", new[] { "底边中点", "左下角", "中心", "左上角" }).Num("sc", "缩放", 1, 0.001, 1000, "从 1:10 的大样里取时填 1 不用改；线是按图纸尺寸画的才需要缩放"); if (!a.Show()) return;
            var pts = raw.SelectMany(l => l.SelectMany(q => q.Tessellate())).ToList(); double x0 = pts.Min(p => p.DotProduct(rx)), x1 = pts.Max(p => p.DotProduct(rx)), y0 = pts.Min(p => p.DotProduct(uy)), y1 = pts.Max(p => p.DotProduct(uy)); var o = a.I("o") switch { 0 => ((x0 + x1) / 2, y0), 1 => (x0, y0), 2 => ((x0 + x1) / 2, (y0 + y1) / 2), _ => (x0, y1) }; XYZ nz = rx.CrossProduct(uy); double nz0 = pts[0].DotProduct(nz); var tr = Transform.Identity; tr.BasisX = new XYZ(rx.X, uy.X, nz.X); tr.BasisY = new XYZ(rx.Y, uy.Y, nz.Y); tr.BasisZ = new XYZ(rx.Z, uy.Z, nz.Z); tr.Origin = new XYZ(-o.Item1, -o.Item2, -nz0); var all = Math.Abs(a.N("sc") - 1) > 1e-9 ? Transform.Identity.ScaleBasis(a.N("sc")).Multiply(tr) : tr; raw = raw.Select(l => l.Select(q => q.CreateTransformed(all)).ToList()).ToList(); loops = raw.Select(l => K.Points(l).Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList()).ToList(); name = a.S("n");
        }
        else
        {
            int k = Menu.Show(Title, "选断面。", ProfMath.Kinds.Select(x => x.N).ToArray()); if (k < 0) return; var q = ProfMath.Kinds[k]; var a = new Ask(Title, q.N, "profile-k" + k).Text("n", "族名称", "THL-" + q.N, true); for (int i = 0; i < q.P.Length; i++) a.Num("p" + i, q.P[i] + " mm", q.D[i], 0.1, 5000); double[] P(Ask x) => Enumerable.Range(0, q.P.Length).Select(i => x.N("p" + i)).ToArray(); a.Preview(x => { var s = new Scene(); var l = ProfMath.Make(k, P(x)); s.Prism(Scene.Steel, l, new V3(0, 0, 0), new V3(1, 0, 0), new V3(0, 0, 1), new V3(0, l[0].Max(p => p.X) - l[0].Min(p => p.X) + 200, 0)); return s; }); if (!a.Show()) return; loops = ProfMath.Make(k, P(a)); name = a.S("n") + "-" + string.Join("×", P(a).Select(x => x.ToString("0.##")));
        }
        string tpl = FamilyKit.Template(c, "公制轮廓", "Metric Profile", "Profile"); double sc = c.App.Application.ShortCurveTolerance; var f = FamilyKit.Make(c, tpl, name, fd =>
        {
            var v = new FilteredElementCollector(fd).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x is ViewPlan) ?? throw new KitException("样板里没有平面视图"); var cs = raw != null ? raw.SelectMany(l => l).ToList() : loops.SelectMany(l => Enumerable.Range(0, l.Count).Select(i => (Curve)Line.CreateBound(new XYZ(K.Ft(l[i].X), K.Ft(l[i].Y), 0), new XYZ(K.Ft(l[(i + 1) % l.Count].X), K.Ft(l[(i + 1) % l.Count].Y), 0)))).ToList(); if (cs.Any(x => x.IsBound && x.Length < sc)) throw new KitException("有的线太短（小于 0.8 mm），请把尺寸放大或简化"); foreach (var x in cs) fd.FamilyCreate.NewDetailCurve(v, x);
        }); c.Done($"轮廓族「{f.Name}」已载入。在墙饰条、楼板边、扶手等类型的「轮廓」里就能选到。");
    }
}
