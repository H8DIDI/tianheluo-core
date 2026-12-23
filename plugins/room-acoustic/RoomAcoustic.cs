using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;
using KaifaTools.RoomAcoustic;

namespace KaifaTools.Commands;

/// <summary>按房间界面材料估算混响时间，并算出要补多少吸声量。</summary>
public class RoomAcousticCommand : KitCommand
{
    protected override string Title => "房间混响时间估算";
    private const string Note = "伊林公式估算，适合形状规整、声场较均匀的房间；音乐厅、录音棚要由声学专业做模拟。";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var rooms = c.SelectedOrPick(e => e is Room { Area: > 0 }, "房间").Cast<Room>().ToList();
        var a = new Ask(Title, $"{rooms.Count} 个房间。界面材料取墙、板、吊顶朝房间一侧的面层材质；涂刷过的面取涂刷材质。\n" + Note, "room-acoustic").Memo("tb", "吸声系数：关键字 = 125 250 500 1000 2000 4000 Hz", AcousticMath.Table, 12).Num("ppl", "人数（每人吸声量按 0.4 m²）", 0, 0, 10000).Num("ext", "家具、窗帘等另加吸声量 m²", 0, 0, 100000).Num("t", "目标混响时间 s（500–1000 Hz）", 0.8, 0.1, 5, "GB 50118：教室 0.8–0.9，会议室宜不大于 0.8").Num("al", "补吸声材料的吸声系数", 0.7, 0.05, 1); if (!a.Show()) return;
        var tb = AcousticMath.Parse(a.Lines("tb")); var rows = new List<object[]>(); var det = new List<object[]>(); var calc = new SpatialElementGeometryCalculator(d, new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish }); var fail = new List<string>();
        foreach (var r in rooms)
        {
            try
            {
                var g = calc.CalculateSpatialElementGeometry(r); var sol = g.GetGeometry(); double vol = sol.Volume * U.M3, sum = 0; var abs = new double[6]; var by = new Dictionary<string, double>(); if (vol < 0.5) { fail.Add(r.Name + "：没有体积"); continue; }
                foreach (Face f in sol.Faces)
                {
                    var subs = g.GetBoundaryFaceInfo(f); double done = 0; foreach (var s in subs) { double ar = s.GetSubface().Area; done += ar; Put(Mat(d, s), ar); }
                    if (f.Area - done > 0.5) Put(subs.Count > 0 ? "开口或未建面层" : f.ComputeNormal(new UV(0.5, 0.5)).Z > 0.5 ? "（没有吊顶或顶板）" : "（没有界面）", f.Area - done);
                }
                void Put(string m, double ar) { ar *= U.M2; by[m] = by.TryGetValue(m, out var o) ? o + ar : ar; sum += ar; var k = AcousticMath.Find(tb, m); for (int i = 0; i < 6; i++) abs[i] += k[i] * ar; }
                for (int i = 0; i < 6; i++) abs[i] += a.N("ppl") * 0.4 + a.N("ext"); var T = Enumerable.Range(0, 6).Select(i => AcousticMath.Eyring(vol, sum, abs[i], i)).ToArray(); double tm = (T[2] + T[3]) / 2, am = (abs[2] + abs[3]) / 2 / sum, need = 0; if (tm > a.N("t")) { double want = 1 - Math.Exp(-0.161 * vol / (sum * a.N("t"))); need = Math.Max(0, (want - am) * sum / Math.Max(0.01, a.N("al") - am)); }
                rows.Add(new object[] { r.Level?.Name ?? "", r.Number, r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "", Math.Round(vol, 1), Math.Round(sum, 1), Math.Round(am, 3) }.Concat(T.Select(t => (object)Math.Round(t, 2))).Concat(new object[] { Math.Round(tm, 2), tm <= a.N("t") ? "合适" : need > sum ? "光靠贴吸声材料不够" : $"补吸声材料约 {need:0.#} m²" }).ToArray()); foreach (var p in by.OrderByDescending(p => p.Value)) det.Add(new object[] { r.Number, p.Key, Math.Round(p.Value, 1), AcousticMath.Find(tb, p.Key)[2] });
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { fail.Add(r.Name + "：" + ex.Message.Split('\n')[0]); }
        }
        if (rows.Count == 0) throw new KitException("都没算出来：\n" + string.Join("\n", fail.Take(5)) + "\n请确认「建筑 → 房间和面积 → 面积和体积计算」里开了体积计算。");
        var heads = new[] { "楼层", "编号", "房间", "体积 m³", "内表面 m²", "平均吸声系数" }.Concat(AcousticMath.F.Select(f => f + " Hz")).Concat(new[] { "中频 T60 s", "建议" }).ToArray(); Sheet.View(Title, (fail.Count > 0 ? $"{fail.Count} 个房间没算成。" : "") + "门窗面积按所在墙的材料算，窗多的房间请把结果当作偏保守。\n" + Note, heads, rows); if (c.SaveFile("Excel|*.xlsx", "混响时间.xlsx") is { } p2) Xlsx.Write(p2, ("混响时间", heads, rows), ("界面材料", new[] { "房间编号", "材料", "面积 m²", "500 Hz 吸声系数" }, det));
    }

    /// <summary>边界面朝房间一侧的材质名。</summary>
    private static string Mat(Document d, SpatialElementBoundarySubface s)
    {
        var id = s.SpatialBoundaryElement; var doc = d; Element? e = null; if (id.LinkInstanceId != ElementId.InvalidElementId) { if (d.GetElement(id.LinkInstanceId) is RevitLinkInstance l && l.GetLinkDocument() is { } ld) { doc = ld; e = ld.GetElement(id.LinkedElementId); } } else e = d.GetElement(id.HostElementId); if (e is null) return "（没有界面）";
        try { var bf = s.GetBoundingElementFace(); if (bf != null && bf.MaterialElementId != ElementId.InvalidElementId && doc.GetElement(bf.MaterialElementId) is { } m) return m.Name; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
        if (doc.GetElement(e.GetTypeId()) is HostObjAttributes t && t.GetCompoundStructure() is { LayerCount: > 0 } cs) { var ls = cs.GetLayers(); var l = s.SubfaceType == SubfaceType.Bottom ? ls[0] : ls[ls.Count - 1]; if (doc.GetElement(l.MaterialId) is { } m) return m.Name; } return K.TypeName(e);
    }
}
