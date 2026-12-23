using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.MeshExport;

namespace KaifaTools.Commands;

/// <summary>把当前三维视图或选中的构件写成 PLY、DAE、3MF、USDZ、STEP 等三维格式。</summary>
public class MeshExportCommand : KitCommand
{
    protected override string Title => "三维格式转换导出";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var sel = c.Selected(e => e.Category != null && e is not ElementType); if (sel.Count == 0 && c.View is not View3D) throw new KitException("请先切换到三维视图，或者选中要导出的构件。");
        var a = new Ask(Title, sel.Count > 0 ? $"导出选中的 {sel.Count} 个构件。" : "导出当前三维视图里看得见的构件。", "mesh-export").Checks("f", "格式（可多选）", MeshOut.Formats.Select(f => f.Name).ToList(), false, 9).Choice("g", "怎么分块", new[] { "每个构件一块", "按类别和材质合并（文件小）", "全部合成一块" }, 1).Choice("u", "单位（PLY、DAE、VRML、X3D、DXF、OFF 用）", new[] { "毫米", "厘米", "米" }, 2).Choice("lod", "曲面精细度", new[] { "粗（文件小）", "中", "细" }, 1).Choice("o", "坐标原点", new[] { "模型中心，底面放在 0", "Revit 内部原点", "项目测量坐标" }).Bool("lk", "包括链接模型", true); if (!a.Show()) return; var fs = a.L("f").Select(i => MeshOut.Formats[i]).ToList(); if (fs.Count == 0) throw new KitException("至少勾一种格式。"); var fn = c.SaveFile("按勾选的格式自动加后缀|*.*", d.Title); if (fn is null) return; string dir = Path.GetDirectoryName(fn)!, stem = Path.GetFileNameWithoutExtension(fn);
        double det = new[] { 0.2, 0.5, 0.9 }[a.I("lod")]; var parts = new Dictionary<string, MeshOut.Part>(); int gm = a.I("g"), n = 0, skip = 0; void Add(Document doc, Element e, Transform t)
        {
            var ge = e.get_Geometry(new Options { DetailLevel = a.I("lod") == 0 ? ViewDetailLevel.Medium : ViewDetailLevel.Fine }); if (ge is null) return; bool any = false; void Tri(Mesh m, Transform q, ElementId mat)
            {
                var mt = doc.GetElement(mat) as Material ?? e.Category?.Material; var col = mt?.Color; int rgb = col is { IsValid: true } ? col.Red << 16 | col.Green << 8 | col.Blue : 0xB8B8B8; double al = 1 - (mt?.Transparency ?? 0) / 100.0; string name = gm == 0 ? $"{K.TypeName(e)} {e.Id.V()}" : gm == 1 ? $"{e.Category?.Name} {mt?.Name}".Trim() : "model", key = gm == 0 ? $"{e.UniqueId}|{rgb}" : gm == 1 ? $"{e.Category?.Name}|{mt?.Name}|{rgb}" : "0"; if (!parts.TryGetValue(key, out var p)) parts[key] = p = new MeshOut.Part { Name = name, Rgb = gm == 2 ? 0xB8B8B8 : rgb, Alpha = gm == 2 ? 1 : Math.Max(0.1, al) };
                int o = p.Nv; foreach (var v in m.Vertices) { var w = q.OfPoint(v); p.V.Add(w.X * K.Mm); p.V.Add(w.Y * K.Mm); p.V.Add(w.Z * K.Mm); } bool flip = q.Determinant < 0; for (int i = 0; i < m.NumTriangles; i++) { var r = m.get_Triangle(i); p.T.Add(o + (int)r.get_Index(0)); p.T.Add(o + (int)r.get_Index(flip ? 2 : 1)); p.T.Add(o + (int)r.get_Index(flip ? 1 : 2)); any = true; }
            }
            void Walk(GeometryElement g, Transform q) { foreach (var x in g) { if (d.Equals(doc) && x.GraphicsStyleId != ElementId.InvalidElementId && doc.GetElement(x.GraphicsStyleId) is GraphicsStyle { GraphicsStyleCategory.Name: "光源" or "Light Source" }) continue; if (x is Solid { Faces.Size: > 0 } s) { foreach (Face f in s.Faces) if (f.Triangulate(det) is { } m) Tri(m, q, f.MaterialElementId); } else if (x is Mesh m2) Tri(m2, q, m2.MaterialElementId); else if (x is GeometryInstance gi) Walk(gi.GetSymbolGeometry(), q.Multiply(gi.Transform)); } } try { Walk(ge, t); } catch (Autodesk.Revit.Exceptions.ApplicationException) { skip++; } if (any) n++;
        }
        bool Ok(Element e) => e.Category is { CategoryType: CategoryType.Model } && e is not (RevitLinkInstance or ImportInstance or ElementType) && !e.Is(BuiltInCategory.OST_Rooms, BuiltInCategory.OST_MEPSpaces, BuiltInCategory.OST_Areas, BuiltInCategory.OST_Lines, BuiltInCategory.OST_Cameras); var es = sel.Count > 0 ? sel : new FilteredElementCollector(d, c.View.Id).WhereElementIsNotElementType().ToElements().ToList(); foreach (var e in es.Where(e => sel.Count > 0 || Ok(e))) if (e is RevitLinkInstance li) { if (li.GetLinkDocument() is { } ld) foreach (var x in new FilteredElementCollector(ld).WhereElementIsNotElementType().Where(Ok)) Add(ld, x, li.GetTotalTransform()); } else Add(d, e, Transform.Identity);
        if (a.B("lk") && sel.Count == 0) { var vis = new HashSet<long>(new FilteredElementCollector(d, c.View.Id).OfClass(typeof(RevitLinkInstance)).ToElementIds().Select(i => i.V())); foreach (var l in c.Links().Where(l => vis.Contains(l.Link.Id.V()))) foreach (var x in new FilteredElementCollector(l.Doc).WhereElementIsNotElementType().Where(Ok)) Add(l.Doc, x, l.T); }
        var ps = parts.Values.Select(MeshOut.Weld).Where(p => p.Nt > 0).ToList(); if (ps.Count == 0) throw new KitException("没有能导出的三维几何。"); int tri = ps.Sum(p => p.Nt); if (a.I("o") != 1) { Transform? sh = a.I("o") == 2 ? d.ActiveProjectLocation.GetTotalTransform().Inverse : null; double cx = 0, cy = 0, cz = 0; if (sh is null) { IEnumerable<double> Q(int k) => ps.SelectMany(p => Enumerable.Range(0, p.Nv).Select(i => p.V[3 * i + k])); cx = (Q(0).Min() + Q(0).Max()) / 2; cy = (Q(1).Min() + Q(1).Max()) / 2; cz = Q(2).Min(); } foreach (var p in ps) for (int i = 0; i < p.Nv; i++) { if (sh != null) { var q = sh.OfPoint(new XYZ(p.V[3 * i] / K.Mm, p.V[3 * i + 1] / K.Mm, p.V[3 * i + 2] / K.Mm)); p.V[3 * i] = q.X * K.Mm; p.V[3 * i + 1] = q.Y * K.Mm; p.V[3 * i + 2] = q.Z * K.Mm; } else { p.V[3 * i] -= cx; p.V[3 * i + 1] -= cy; p.V[3 * i + 2] -= cz; } } }
        var bad = new List<string>(); var done = new List<string>(); foreach (var f in fs) { string o = Path.Combine(dir, stem + "." + f.Ext); if (f.Ext == "stp" && tri > 400000) { bad.Add($"STEP：有 {tri} 个三角面，机械软件会打不开，请只选一部分再导"); continue; } try { MeshOut.Write(o, ps, new[] { 1, 0.1, 0.001 }[a.I("u")]); done.Add($"{stem}.{f.Ext}（{new FileInfo(o).Length / 1048576.0:0.#} MB）"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException) { bad.Add($"{f.Ext}：{ex.Message}"); } }
        c.Say($"{n} 个构件，{tri} 个三角面。" + (skip > 0 ? $"{skip} 个取不出几何，跳过了。" : "") + $"\n存到 {dir}：\n" + string.Join("\n", done) + (bad.Count > 0 ? "\n没导成的：\n" + string.Join("\n", bad) : "") + "\n颜色按材质的着色颜色，贴图没有带出去。");
    }
}
