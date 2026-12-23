using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.StairRebar;

namespace KaifaTools.Commands;

/// <summary>给直跑梯段的梯板配筋：下部纵筋、支座上部筋、分布筋。</summary>
public class StairRebarCommand : KitCommand
{
    protected override string Title => "楼梯梯板配筋"; private const string Tag = "THL梯板筋";
    private sealed class Slab { public Element Host = null!; public XYZ O = XYZ.Zero, S = XYZ.BasisX, W = XYZ.BasisY, N = XYZ.BasisZ; public double Len, Wid, T; }

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "只处理直的、板底是斜平面的梯段（整体现浇）。", "给选中的楼梯或梯段配筋", "删除本插件生成的钢筋实体"); if (m < 0) return; var d = c.Doc;
        if (m == 1) { int n = 0; c.Tx(Title, () => { var ids = c.All<Rebar>().Where(r => r.Comment().StartsWith(Tag, StringComparison.Ordinal)).Select(r => r.Id).ToList(); if (ids.Count > 0) d.Delete(ids); n = ids.Count + K.DeleteMarked(d, Tag); }); c.Done($"删了 {n} 组。"); return; }
        var sel = c.SelectedOrPick(e => e is Stairs or StairsRun, "楼梯或梯段"); var runs = sel.SelectMany(e => e is Stairs s ? s.GetStairsRuns().Select(d.GetElement) : new[] { e }).GroupBy(e => e.Id.V()).Select(g => g.First()).ToList(); var bad = new List<string>(); var ss = new List<Slab>(); foreach (var r in runs) { try { ss.Add(Read(r)); } catch (KitException ex) { bad.Add($"{K.Label(r)}：{ex.Message}"); } } if (ss.Count == 0) throw new KitException("没有能配筋的梯段。\n" + string.Join("\n", bad.Take(5)));
        var ts = Rb.Types(c); var nm = ts.Select(t => t.Name).ToList(); bool host = ss.All(s => Ok(s.Host)); var a = new Ask(Title, $"{ss.Count} 个梯段，板厚 {string.Join("、", ss.Select(s => (s.T * K.Mm).ToString("0")).Distinct())} mm，斜长 {string.Join("、", ss.Select(s => (s.Len * K.Mm).ToString("0")).Distinct().Take(4))} mm。" + (host ? "" : "其中有梯段 Revit 不让放钢筋，会改用实体圆棒示意。") + "\n钢筋规格、间距、锚固按结构图填，这里不做计算。", "stair-rebar").Choice("m", "纵筋", nm, Rb.Nearest(ts, 12)).Num("sm", "纵筋间距 mm", 150, 30).Choice("d", "分布筋", nm, Rb.Nearest(ts, 8)).Num("sd", "分布筋间距 mm", 200, 30).Num("cov", "保护层 mm", 20, 5)
            .Num("lb", "下部纵筋伸进支座 mm", 150, 0).Num("la", "上部筋伸进支座 mm", 250, 0).Num("r", "上部筋伸出长度占斜长的比例（0 不要，0.5 以上为通长）", 0.25, 0, 1).Preview(x => StairRebarPreview.Make(ss[0].Len * K.Mm, ss[0].Wid * K.Mm, ss[0].T * K.Mm, Math.Asin(Math.Min(1, ss[0].S.Z)), x.N("cov"), Rb.Dia(ts[x.I("m")]), Rb.Dia(ts[x.I("d")]), x.N("sm"), x.N("sd"), x.N("la"), x.N("lb"), x.N("r"))); if (!a.Show()) return; var tm = ts[a.I("m")]; var td = ts[a.I("d")]; double Ft(string k) => K.Ft(a.N(k)); double dm = K.Ft(Rb.Dia(tm)), dd = K.Ft(Rb.Dia(td)); var rows = new List<object[]>(); (int Ok, List<string> Fail) res = (0, bad); int solid = 0;
        c.Tx(Title, () => res = c.Each(ss, s => K.Label(s.Host), s =>
        {
            double cov = Ft("cov"); bool real = Ok(s.Host); if (!real) solid++; XYZ At(double sl, double w, double h) => s.O + s.S * sl + s.W * w + s.N * h;
            foreach (var l in StairRebarMath.Lay(s.Len, s.T, cov, dm, dd, Ft("la"), Ft("lb"), a.N("r")))
            {
                var t = l.Main ? tm : td; double dia = l.Main ? dm : dd, sp = l.Main ? Ft("sm") : Ft("sd"), e = cov + dia / 2; XYZ p, q, dir; double run;
                if (l.Main) { p = At(l.S0, e, l.H); q = At(l.S1, e, l.H); dir = s.W; run = s.Wid - 2 * e; } else { double f = Math.Max(l.From, e), g = Math.Min(l.To, s.Len - e); p = At(f, cov, l.H); q = At(f, s.Wid - cov, l.H); dir = s.S; run = g - f; } if (run <= 0) continue; int n = StairRebarMath.Count(run, sp); string mark = $"{Tag} {l.Name}";
                if (real) { var b = Rb.Make(s.Host, t, new List<Curve> { Line.CreateBound(p, q) }, dir, run, sp); b.Mark(mark); n = b.Quantity; } else { var g = new List<GeometryObject>(); for (int i = 0; i < n; i++) { XYZ o = dir * (run * i / Math.Max(1, n - 1)); g.AddRange(MeshBuilder.Tube(new[] { p + o, q + o }, dia / 2, 8)); } K.Shape(d, g, l.Name, mark, BuiltInCategory.OST_GenericModel); }
                double len = p.DistanceTo(q) * 0.3048; rows.Add(new object[] { s.Host.Id.V(), l.Name, t.Name, Math.Round(sp * K.Mm), Math.Round(len, 3), n, Math.Round(len * n * Rb.KgM(Rb.Dia(t)), 2) });
            }
        })); if (rows.Count == 0) { c.Done("一个梯段都没做成。", res.Fail); return; } Sheet.View(Title, $"配了 {res.Ok} 个梯段，合计 {rows.Sum(r => (double)r[6]):0.0} kg。" + (solid > 0 ? $"{solid} 个用的是实体示意。" : "") + (res.Fail.Concat(bad).Distinct().ToList() is { Count: > 0 } f2 ? "没做成：" + string.Join("；", f2.Take(3)) : ""), new[] { "梯段 ID", "位置", "规格", "间距 mm", "单根长 m", "根数", "重量 kg" }, rows);
    }

    private static bool Ok(Element e) { try { return RebarHostData.GetRebarHostData(e)?.IsValidHost() == true; } catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; } }

    /// <summary>从梯段实体找斜的板底，量出斜长、宽度和垂直板厚（踏步根部到板底）。</summary>
    private static Slab Read(Element r)
    {
        var fs = K.Solids(r).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().ToList(); var bot = fs.Where(f => f.FaceNormal.Z < -0.3 && f.FaceNormal.Z > -0.99).OrderByDescending(f => f.Area).FirstOrDefault() ?? throw new KitException("板底不是斜平面（可能是踏步式板底或弧形梯段）");
        XYZ n = bot.FaceNormal.Negate(), w = XYZ.BasisZ.CrossProduct(n).Normalize(), s = w.CrossProduct(n); if (s.Z < 0) { s = s.Negate(); w = w.Negate(); } XYZ o = bot.Origin; List<XYZ> Pts(Face f) => f.EdgeLoops.Cast<EdgeArray>().SelectMany(l => l.Cast<Edge>()).SelectMany(e => e.Tessellate()).ToList(); var bp = Pts(bot); double s0 = bp.Min(p => (p - o).DotProduct(s)), s1 = bp.Max(p => (p - o).DotProduct(s)), w0 = bp.Min(p => (p - o).DotProduct(w)), w1 = bp.Max(p => (p - o).DotProduct(w));
        var tr = fs.Where(f => f.FaceNormal.Z > 0.999).Select(f => Pts(f).Select(p => (p - o).DotProduct(n)).Min()).Where(t => t > K.Ft(30)).OrderBy(t => t).ToList(); if (tr.Count == 0) throw new KitException("找不到踏步面，量不出板厚"); double th = tr[tr.Count / 2]; if ((s1 - s0) * (w1 - w0) > bot.Area * 1.1) throw new KitException("板底不是矩形"); return new Slab { Host = r, O = o + s * s0 + w * w0, S = s, W = w, N = n, Len = s1 - s0, Wid = w1 - w0, T = th };
    }
}
