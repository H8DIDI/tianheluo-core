using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SlabSlope;

namespace KaifaTools.Commands;

/// <summary>平楼板、平屋面找坡：单坡、双坡（中间高）、向地漏找坡、清除。</summary>
public class SlabSlopeCommand : KitCommand
{
    protected override string Title => "楼板屋面找坡";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "用的是 Revit 的「修改子图元」。想只让面层变厚、结构底保持水平，要先在类型的构造层里勾选该层「可变」。", "单坡：点低处和高处", "双坡：中间高、两边低", "向地漏找坡（可点多个地漏）", "清除找坡，恢复平板"); if (m < 0) return;
        bool Ok(Element e) => e is Floor or RoofBase; if (m == 3) { var all = c.SelectedOrPick(Ok, "楼板、屋面"); (int Ok, List<string> Fail) q = (0, new List<string>()); c.Tx(Title, () => q = c.Each(all, K.Label, e => new Slab(e).Reset())); c.Done($"恢复了 {q.Ok} 块。", q.Fail); return; }
        var f = c.Selected(Ok).FirstOrDefault() ?? c.PickOne(Ok, "点要找坡的楼板或屋面"); var a = new Ask(Title, "坡度按排水方向算。最低处（地漏）的高度可以再往下降。", "slab-slope" + m).Num("i", "坡度 %", m == 2 ? 1 : 2, 0.01, 50).Num("lo", "最低处相对原板面 mm（负数往下降）", 0); if (!a.Show()) return; double k = a.N("i") / 100, lo = K.Ft(a.N("lo"));
        var top = K.Solids(f).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(x => x.FaceNormal.Z > 0.999).OrderByDescending(x => x.Area).FirstOrDefault() ?? throw new KitException("这块板不是平的。已经找过坡的，请先清除再做。"); double z = top.Origin.Z;
        var loops = top.GetEdgesAsCurveLoops().Select(l => Geo.Clean(K.Points(l).Select(p => new P2(p.X, p.Y)).ToList(), K.Ft(1))).ToList(); var outer = loops.OrderByDescending(l => Math.Abs(Geo.Area(l))).First(); var extra = new List<P2>(); Func<P2, double> h; static P2 P(XYZ p) => new P2(p.X, p.Y);
        if (m == 2)
        {
            var dr = new List<P2>(); for (; ; ) { XYZ p; try { p = c.PickPoint(dr.Count == 0 ? "点第一个地漏" : $"已点 {dr.Count} 个，继续点下一个，Esc 结束"); } catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; } if (!Geo.Inside(P(p), loops.Cast<IList<P2>>())) { c.Say("这个点不在板上，没有算进去。"); continue; } if (dr.All(q => (q - P(p)).Len > K.Ft(100))) dr.Add(P(p)); }
            if (dr.Count == 0) return; extra.AddRange(dr); if (dr.Count > 1) extra.AddRange(SlopeMath.Ridge(outer, dr, K.Ft(5))); h = p => SlopeMath.Near(p, dr) * k;
        }
        else
        {
            XYZ p0 = c.PickPoint(m == 0 ? "点低处一点" : "点中间分水线上的一点"), p1 = c.PickPoint(m == 0 ? "点高处一点（决定方向）" : "沿分水线再点一点"); P2 u = (P(p1) - P(p0)).Unit(); if (u.Len < 0.5) throw new KitException("两点太近。");
            if (m == 0) { double s0 = outer.Min(p => p.Dot(u)); h = p => (p.Dot(u) - s0) * k; }
            else { P2 n = u.Left, o = P(p0); double max = outer.Max(p => Math.Abs((p - o).Dot(n))); h = p => (max - Math.Abs((p - o).Dot(n))) * k; for (int i = 0; i < outer.Count; i++) { P2 x = outer[i], y = outer[(i + 1) % outer.Count]; double dx = (x - o).Dot(n), dy = (y - o).Dot(n); if (dx < 0 != dy < 0) extra.Add(x + (y - x) * (dx / (dx - dy))); } }
        }
        double hi = 0; int bad = 0;
        c.Tx(Title, () =>
        {
            var s = new Slab(f); foreach (var p in extra) if (!s.Vertices().Any(v => (P(v.Position) - p).Len < K.Ft(3)) && !s.Add(new XYZ(p.X, p.Y, z))) bad++;
            d.Regenerate(); var vs = s.Vertices(); foreach (var (pos, off) in vs.Select(v => (P(v.Position), 0.0)).ToList()) { double t = h(pos); hi = Math.Max(hi, t); var v = s.Vertices().OrderBy(q => (P(q.Position) - pos).Len).First(); s.Set(v, t + lo); }
        });
        c.Done($"找好坡了：最高处比最低处高 {hi * K.Mm:0} mm。" + (bad > 0 ? $"\n有 {bad} 个点没加上（多半落在板边或洞边），那里的坡度请看一眼。" : "") + (m == 2 ? "\n墙角处高度按离最近地漏的直线距离算，板边会有高差，和找平层的实际做法对一下。" : ""));
    }
}
