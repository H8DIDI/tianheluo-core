using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.TrussBuild;

namespace KaifaTools.Commands;

/// <summary>沿线生成桁架：上下弦、竖杆、斜杆都是普通的结构框架构件，可成组并列多榀。</summary>
public class TrussBuildCommand : KitCommand
{
    protected override string Title => "桁架生成";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; var es = c.SelectedOrPick(e => e is CurveElement && K.CurveOf(e) is Line l && Math.Abs(l.Direction.Z) < 1e-6, "桁架下弦的位置线（水平直线）"); var fs = c.Symbols(BuiltInCategory.OST_StructuralFraming); var fc = new[] { BuiltInCategory.OST_StructuralFraming }; const string Why = "请选结构框架（型钢）族。"; var lv = c.Levels();
        var a = new Ask(Title, $"{es.Count} 条位置线，长 {string.Join("、", es.Select(e => (K.CurveOf(e)!.Length * K.Mm).ToString("0")).Distinct().Take(4))} mm。每条线做一榀，杆件是普通结构构件，中心线交于节点。", "truss-build").Choice("s", "外形", TrussMath.Shapes).Choice("w", "腹杆", TrussMath.Webs).Num("n", "节间数", 8, 2, 100).Num("h", "跨中高 mm（单坡是高端）", 1500, 10).Num("he", "端部高 mm（单坡是低端；平行弦、三角形不用）", 800, 0).Num("c", "起拱 mm", 0, 0)
            .Family(c, "t0", "上弦", fs, fc, why: Why).Family(c, "t1", "下弦", fs, fc, why: Why).Family(c, "t2", "竖杆", fs, fc, why: Why).Family(c, "t3", "斜杆", fs, fc, why: Why).Choice("lv", "参照标高", lv.Select(l => l.Name).ToList(), Math.Max(0, lv.FindIndex(l => l.Id == c.Level().Id))).Num("off", "下弦中心离标高 mm", 0).Num("k", "并列榀数", 1, 1, 100).Num("gap", "榀距 mm（往线的左侧排）", 6000, 10).Bool("grp", "每榀成一个组", false); double L0 = K.CurveOf(es[0])!.Length * K.Mm; a.Preview(x => TrussPreview.Make(x.I("s"), x.I("w"), L0, (int)x.N("n"), x.N("h"), x.N("he"), x.N("c"), (int)x.N("k"), x.N("gap"))); if (!a.Show()) return;
        int s = a.I("s"), n = (int)a.N("n"); var L = lv[a.I("lv")]; var ty = new[] { fs[a.I("t0")], fs[a.I("t1")], fs[a.I("t2")], fs[a.I("t3")] }; double z = L.ProjectElevation + K.Ft(a.N("off")); if (es.Count * n * 5 * a.N("k") > 8000) throw new KitException("杆件太多，请分开做。"); int bars = 0; double[] sum = new double[4]; var made = new List<ElementId>(); (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () =>
        {
            foreach (var t in ty) K.Use(t); var jobs = es.SelectMany(e => Enumerable.Range(0, (int)a.N("k")).Select(i => (L: (Line)K.CurveOf(e)!, I: i))).ToList(); r = c.Each(jobs, j => $"第 {j.I + 1} 榀", j =>
            {
                XYZ u = j.L.Direction.Flat().Normalize(), o = j.L.GetEndPoint(0).At(z) + u.Left() * (K.Ft(a.N("gap")) * j.I); XYZ P(P2 p) => o + u * p.X + XYZ.BasisZ * p.Y; var ids = new List<ElementId>();
                foreach (var b in TrussMath.Make(s, a.I("w"), j.L.Length, n, K.Ft(a.N("h")), K.Ft(a.N("he")), K.Ft(a.N("c"))))
                {
                    var f = d.Create.NewFamilyInstance(Line.CreateBound(P(b.A), P(b.B)), ty[b.Kind], L, b.Kind < 2 ? StructuralType.Beam : StructuralType.Brace); if (b.Kind < 2) { StructuralFramingUtils.DisallowJoinAtEnd(f, 0); StructuralFramingUtils.DisallowJoinAtEnd(f, 1); } f.Set(BuiltInParameter.Z_JUSTIFICATION, 1); f.Mark("THL桁架 " + new[] { "上弦", "下弦", "竖杆", "斜杆" }[b.Kind]); ids.Add(f.Id); bars++; sum[b.Kind] += (b.B - b.A).Len * 0.3048;
                }
                made.AddRange(ids); if (a.B("grp")) d.Create.NewGroup(ids).GroupType.Name = Free(d, $"桁架 {j.L.Length * K.Mm:0}");
            });
        }); c.Select(made); c.Done($"建了 {r.Ok} 榀桁架，{bars} 根杆件。\n上弦 {sum[0]:0.0} m，下弦 {sum[1]:0.0} m，竖杆 {sum[2]:0.0} m，斜杆 {sum[3]:0.0} m（按节点中心线算）。\n只是建模，杆件截面和节点要由结构计算确定。", r.Fail);
    }
    private static string Free(Document d, string n) { var u = new HashSet<string>(new FilteredElementCollector(d).OfClass(typeof(GroupType)).Select(e => e.Name)); string r = n; for (int i = 2; u.Contains(r); i++) r = $"{n} ({i})"; return r; }
}
