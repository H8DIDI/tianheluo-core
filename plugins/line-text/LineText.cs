using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>沿线、管线按间距写文字，做出带字线型的效果；可一键重排、删除。</summary>
public class LineTextCommand : KitCommand
{
    protected override string Title => "沿线写文字";
    /// <summary>竖向居中 2019 才有；2018 的文字框默认顶边对齐，改为往上挪半个框高。</summary>
    private static readonly System.Reflection.PropertyInfo? Mid = typeof(TextNoteOptions).GetProperty("VerticalAlignment");
    private const string Kind = "THL沿线文字";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var v = c.View; if (v is View3D or ViewSchedule || v.IsTemplate) throw new KitException("请在平面、立面、剖面或绘图视图里用。"); int m = Menu.Show(Title, "Revit 的线型不能带字。这里在线上按间距放带白底的文字，看起来和带字线型一样，比如 —J—J—、—RD—RD—。", "给选中的线或管线加文字", "删掉当前视图里加过的文字"); if (m < 0) return; IEnumerable<TextNote> Mine() => new FilteredElementCollector(d, v.Id).OfClass(typeof(TextNote)).Cast<TextNote>().Where(t => d.GetElement(t.GetTypeId())?.Name.StartsWith(Kind) == true);
        if (m == 1) { int k = 0; c.Tx(Title, () => { var ids = Mine().Select(t => t.Id).ToList(); k = ids.Count; if (k > 0) d.Delete(ids); }); c.Done($"删掉了 {k} 个。"); return; }
        var es = c.SelectedOrPick(e => K.CurveOf(e) != null && e is not (Wall or Autodesk.Revit.DB.Grid or Level), "线或管线"); bool mep = es.Any(Mep.IsCurve); var a = new Ask(Title, $"{es.Count} 条。", "line-text").Text("s", "文字", mep ? "{系统}" : "J", true, "管线可写 {系统} {系统类型} {尺寸} {标记}，按每根管自己的值填").Num("g", "间距 mm（图纸上）", 40, 5, 1000).Num("h", "字高 mm（图纸上）", 2.5, 1, 20).Text("f", "字体", "仿宋").Choice("dir", "文字方向", new[] { "顺着线，保持能正着读", "始终水平" }).Bool("bg", "白底盖住线", true).Bool("mid", "短线至少放一个", true).Bool("re", "先删掉这个视图里以前加的", false); if (!a.Show()) return; double sc = Math.Max(1, v.Scale), gap = K.Ft(a.N("g") * sc); XYZ n = v.ViewDirection; int cnt = 0; string Txt(Element e) => a.S("s").Replace("{系统}", Mep.SystemName(e)).Replace("{系统类型}", Mep.SystemType(e)).Replace("{尺寸}", Mep.SizeText(e)).Replace("{标记}", e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "").Trim();
        // 首尾相接、文字相同的线连成一条再分间距，转折处不会挤在一起
        var groups = es.GroupBy(Txt).Where(g => g.Key.Length > 0).ToList(); if (groups.Count == 0) throw new KitException("文字是空的（这些管线没有对应的参数值）。"); c.Tx(Title, () =>
        {
            if (a.B("re")) { var ids = Mine().Select(t => t.Id).ToList(); if (ids.Count > 0) d.Delete(ids); } string tn = $"{Kind} {a.N("h"):0.#}mm{(a.B("bg") ? "" : " 透明")} {a.S("f")}"; var tt = c.All<TextNoteType>().FirstOrDefault(t => t.Name == tn); if (tt is null) { tt = (TextNoteType)((TextNoteType)d.GetElement(d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType))).Duplicate(tn); tt.Set(BuiltInParameter.TEXT_SIZE, K.Ft(a.N("h"))); tt.Set(BuiltInParameter.TEXT_FONT, a.S("f")); tt.Set(BuiltInParameter.TEXT_BACKGROUND, a.B("bg") ? 0 : 1); tt.Set(BuiltInParameter.TEXT_BOX_VISIBILITY, 0); tt.Set(BuiltInParameter.LEADER_OFFSET_SHEET, K.Ft(0.5)); }
            XYZ Flat(XYZ p) => p - n * (p - v.Origin).DotProduct(n); foreach (var g in groups) foreach (var ch in K.Chains(g.Select(e => Project(K.CurveOf(e)!, Flat)).Where(q => q != null)!))
                {
                    double L = ch.Sum(q => q.Length); if (L < gap && !a.B("mid")) continue; int k = Math.Max(1, (int)Math.Floor(L / gap)); for (int i = 0; i < k; i++) { double s = L * (i + 0.5) / k; foreach (var q in ch) { if (s > q.Length + 1e-9) { s -= q.Length; continue; } double t = q.ComputeNormalizedParameter(q.GetEndParameter(0) + (q.GetEndParameter(1) - q.GetEndParameter(0)) * s / q.Length); var der = q.ComputeDerivatives(t, true); XYZ u = der.BasisX.Normalize(), p = der.Origin; double ang = a.I("dir") == 1 ? 0 : Math.Atan2(u.DotProduct(v.UpDirection), u.DotProduct(v.RightDirection)); if (ang > Math.PI / 2 + 1e-6) ang -= Math.PI; else if (ang <= -Math.PI / 2 + 1e-6) ang += Math.PI; var to = new TextNoteOptions(tt.Id) { HorizontalAlignment = HorizontalTextAlignment.Center, Rotation = ang }; if (Mid != null) Mid.SetValue(to, VerticalTextAlignment.Middle); else p += (v.UpDirection * Math.Cos(ang) - v.RightDirection * Math.Sin(ang)) * K.Ft(a.N("h") * sc * 0.75); TextNote.Create(d, v.Id, p, g.Key, to); cnt++; break; } }
                }
        }); c.Done($"写了 {cnt} 个。线改了以后勾「先删掉以前加的」重做一次就行。");
    }
    private static Curve? Project(Curve q, Func<XYZ, XYZ> f) { try { if (q is Line) { XYZ a = f(q.GetEndPoint(0)), b = f(q.GetEndPoint(1)); return a.DistanceTo(b) < 0.02 ? null : Line.CreateBound(a, b); } if (q is Arc { IsBound: true } r) return Arc.Create(f(r.GetEndPoint(0)), f(r.GetEndPoint(1)), f(r.Evaluate(0.5, true))); return q.IsBound ? q : null; } catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; } }
}
