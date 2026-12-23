using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>只交外形的模型：新建一个文件，把看得见的构件变成不能编辑的实体，不带族、参数和图纸。</summary>
public class ModelShellCommand : KitCommand
{
    protected override string Title => "脱敏交付模型";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; if (c.View is not View3D v) throw new KitException("请切换到一个三维视图。视图里看得见什么，就交付什么。"); var a = new Ask(Title, "另存一个新文件，里面只有外形实体：没有族、类型、管道系统、公式、图纸和明细表，对方不能改参数，也拿不走你的族。当前模型不动。\n这不是加密，外形和尺寸对方仍然量得到。", "model-shell").Choice("m", "怎么合并", new[] { "一个构件一个实体", "同类别合成一个（对方分不出单个构件）" }).Bool("mat", "带材质颜色", true).Checks("p", "带上哪些信息（写在注释里）", new[] { "类别", "类型名称", "标高", "标记" }, false, 4).Bool("lk", "包括链接模型", false).Bool("lv", "带标高和轴网", true).Num("min", "忽略小于多少的构件 mm（外框对角线）", 0, 0, 10000); if (!a.Show()) return; if (c.SaveFile("Revit 项目|*.rvt", d.Title.Replace(".rvt", "") + "_外形.rvt") is not { } f) return; if (string.Equals(f, d.PathName, StringComparison.OrdinalIgnoreCase)) throw new KitException("不能存到当前文件上。"); var pi = a.L("p"); var src = new List<(Document D, Transform T, Element E)>(); foreach (var e in new FilteredElementCollector(d, v.Id).WhereElementIsNotElementType()) src.Add((d, Transform.Identity, e)); if (a.B("lk")) foreach (var (ld, t, l) in c.Links().Where(x => !x.Link.IsHidden(v))) foreach (var e in new FilteredElementCollector(ld).WhereElementIsNotElementType()) src.Add((ld, t, e)); src = src.Where(x => x.E.Category is { CategoryType: CategoryType.Model } && x.E is not (RevitLinkInstance or ImportInstance) && x.E.get_BoundingBox(null) is { } b && b.Max.DistanceTo(b.Min) >= K.Ft(a.N("min"))).ToList(); if (src.Count == 0) throw new KitException("视图里没有模型构件。");
        var nd = c.App.Application.NewProjectDocument(UnitSystem.Metric); int ok = 0; var bad = new List<string>(); try
        {
            using (var t = new Transaction(nd, Title))
            {
                t.Start(); t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new QuietFailures())); if (a.B("lv")) { foreach (var l in c.Levels()) { var n = Autodesk.Revit.DB.Level.Create(nd, l.ProjectElevation); try { n.Name = l.Name; } catch (Autodesk.Revit.Exceptions.ArgumentException) { } } foreach (var g in c.All<Autodesk.Revit.DB.Grid>()) try { var n = g.Curve switch { Line l => Autodesk.Revit.DB.Grid.Create(nd, l), Arc r => Autodesk.Revit.DB.Grid.Create(nd, r), _ => null }; if (n != null) n.Name = g.Name; } catch (Autodesk.Revit.Exceptions.ApplicationException) { } }
                var mats = new Dictionary<string, ElementId>(); ElementId Mat(Document sd, ElementId i) { if (!a.B("mat") || sd.GetElement(i) is not Material m) return ElementId.InvalidElementId; string k = $"{m.Color.Red},{m.Color.Green},{m.Color.Blue},{m.Transparency}"; if (!mats.TryGetValue(k, out var r)) { r = Material.Create(nd, "外形 " + (mats.Count + 1)); var x = (Material)nd.GetElement(r); x.Color = new Color(m.Color.Red, m.Color.Green, m.Color.Blue); x.Transparency = m.Transparency; mats[k] = r; } return r; }
                void Make(BuiltInCategory cat, IList<GeometryObject> g, string note) { var id = new ElementId(cat); var s = DirectShape.CreateElement(nd, DirectShape.IsValidCategoryId(id, nd) ? id : new ElementId(BuiltInCategory.OST_GenericModel)); s.SetShape(g); if (note.Length > 0) s.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(note); ok++; }
                foreach (var grp in src.GroupBy(x => (long)x.E.Category.Id.V())) { var cat = (BuiltInCategory)(int)grp.Key; if (grp.Key >= 0) cat = BuiltInCategory.OST_GenericModel; var acc = new List<GeometryObject>(); foreach (var (sd, tr, e) in grp) { var g = new List<GeometryObject>(); foreach (var s in K.Solids(e)) if (Mesh(s, tr, i => Mat(sd, i)) is { } mm) g.AddRange(mm); if (g.Count == 0) continue; if (a.I("m") == 1) { acc.AddRange(g); continue; } var nt = new List<string>(); if (pi.Contains(0)) nt.Add(e.Category.Name); if (pi.Contains(1)) nt.Add(K.TypeName(e)); if (pi.Contains(2) && sd.GetElement(e.LevelId) is Level lv) nt.Add(lv.Name); if (pi.Contains(3) && e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mk) nt.Add(mk); try { Make(cat, g, string.Join(" | ", nt)); } catch (Autodesk.Revit.Exceptions.ApplicationException ex) { bad.Add(K.Label(e) + "：" + ex.Message.Split('\n')[0]); } } if (acc.Count > 0) Make(cat, acc, pi.Contains(0) ? grp.First().E.Category.Name : ""); }
                if (t.Commit() != TransactionStatus.Committed) throw new KitException("Revit 没有接受生成的实体。");
            }
            nd.SaveAs(f, new SaveAsOptions { OverwriteExistingFile = true, Compact = true });
        }
        finally { nd.Close(false); } c.Done($"存好了，{ok} 个实体：\n{f}\n\n发出去之前自己打开看一眼。文件属性里仍有保存它的 Revit 用户名。", bad);
    }

    /// <summary>每个面三角化后重建，不带任何原来的构件引用。</summary>
    private static IList<GeometryObject>? Mesh(Solid s, Transform t, Func<ElementId, ElementId> mat)
    {
        using var b = new TessellatedShapeBuilder { Target = TessellatedShapeBuilderTarget.AnyGeometry, Fallback = TessellatedShapeBuilderFallback.Mesh }; b.OpenConnectedFaceSet(true); int n = 0; foreach (Face f in s.Faces) { var m = f.Triangulate(0.5); if (m is null) continue; var id = mat(f.MaterialElementId); for (int i = 0; i < m.NumTriangles; i++) { var q = m.get_Triangle(i); var p = new List<XYZ> { t.OfPoint(q.get_Vertex(0)), t.OfPoint(q.get_Vertex(1)), t.OfPoint(q.get_Vertex(2)) }; var tf = new TessellatedFace(p, id); if (!b.DoesFaceHaveEnoughLoopsAndVertices(tf)) continue; b.AddFace(tf); n++; } } b.CloseConnectedFaceSet(); if (n == 0) return null; b.Build(); return b.GetBuildResult().GetGeometricalObjects();
    }
}
