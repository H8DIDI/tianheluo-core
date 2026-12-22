using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace KaifaTools.Kit;

/// <summary>建钢筋、读钢筋。直径接口 2021 改过名，统一读参数。</summary>
internal static class Rb
{
    public static double Dia(RebarBarType t) => t.Num(BuiltInParameter.REBAR_BAR_DIAMETER) * K.Mm;
    public static List<RebarBarType> Types(Ctx c)
    {
        var r = c.All<RebarBarType>().OrderBy(Dia).ThenBy(t => t.Name).ToList();
        return r.Count > 0 ? r : throw new KitException("项目里没有钢筋类型，请先载入钢筋。");
    }
    public static int Nearest(IList<RebarBarType> ts, double mm) => Enumerable.Range(0, ts.Count).OrderBy(i => Math.Abs(Dia(ts[i]) - mm)).First();
    /// <summary>每米重量 kg：0.00617 d²。</summary>
    public static double KgM(double mm) => 0.00617 * mm * mm;

    /// <summary>一排平行钢筋：curves 是第一根，沿 normal 方向铺 len，间距不超过 spacing；len 为 0 只放一根。</summary>
    public static Rebar Make(Element host, RebarBarType type, IList<Curve> curves, XYZ normal, double len = 0, double spacing = 0, RebarStyle style = RebarStyle.Standard)
    {
        var r = Rebar.CreateFromCurves(host.Document, style, type, null, null, host, normal, curves, RebarHookOrientation.Left, RebarHookOrientation.Left, true, true) ?? throw new KitException("Revit 没有生成钢筋");
        if (len > 1e-3 && spacing > 0) r.GetShapeDrivenAccessor().SetLayoutAsMaximumSpacing(spacing, len, true, true, true);
        return r;
    }
}
