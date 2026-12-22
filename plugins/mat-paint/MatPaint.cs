using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>材质吸管与涂刷：从一个面吸材质刷到别的面，或按朝向成批涂；清除涂层、替换材质；构件材质参数互传。</summary>
public class MatPaintCommand : KitCommand
{
    protected override string Title => "材质吸管与涂刷";
    private Ctx _c = null!; private Document _d = null!;
    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        switch (Menu.Show(Title, "涂刷只改表面外观，和 Revit「修改 → 填色」一样，不改构件本身的材质。", "吸一个面的材质，再点别的面刷", "给选中构件按朝向整片涂刷", "清除选中构件的涂层", "把涂层里的材质 A 换成 B（全项目）", "把一个构件的材质参数传给选中的构件"))
        {
            case 0: Drop(); break; case 1: Bulk(); break; case 2: Clear(); break; case 3: Swap(); break; case 4: Param(); break;
        }
    }
    private static bool Host(Element e) => e.Category is { CategoryType: CategoryType.Model } && e is not (RevitLinkInstance or ImportInstance);

    private ElementId MatOf(Reference r)
    {
        var e = _d.GetElement(r); if (e.GetGeometryObjectFromReference(r) is not Face f) throw new KitException("没有点到面。");
        return _d.IsPainted(e.Id, f) ? _d.GetPaintedMaterial(e.Id, f) : f.MaterialElementId;
    }

    private void Drop()
    {
        var m = _d.GetElement(MatOf(_c.PickFace("点一个面，吸取材质"))) as Material ?? throw new KitException("这个面没有指定材质（按类别显示）。"); int n = 0; var fail = new List<string>();
        for (; ; )
        {
            Reference r; try { r = _c.PickFace($"材质「{m.Name}」：点要刷的面，Esc 结束"); } catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
            try { _c.Tx("刷材质", () => _d.Paint(r.ElementId, (Face)_d.GetElement(r).GetGeometryObjectFromReference(r), m.Id)); n++; }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { fail.Add(K.Label(_d.GetElement(r)) + "：" + ex.Message.Split('\n')[0]); }
        }
        if (n + fail.Count > 0) _c.Done($"用「{m.Name}」刷了 {n} 个面。", fail);
    }

    private List<Material> Mats() => _c.All<Material>().OrderBy(m => m.Name, StringComparer.CurrentCulture).ToList();
    private static IEnumerable<Face> Faces(Element e)
    {
        // 涂刷要用构件自身的面，族实例取符号几何里的面
        IEnumerable<Face> Walk(GeometryElement? g) { if (g != null) foreach (var o in g) if (o is Solid s) { foreach (Face f in s.Faces) yield return f; } else if (o is GeometryInstance gi) foreach (var f in Walk(gi.GetSymbolGeometry())) yield return f; }
        return Walk(e.get_Geometry(new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine }));
    }

    private void Bulk()
    {
        var es = _c.SelectedOrPick(Host, "要涂刷的构件"); var ms = Mats(); var a = new Ask(Title, $"{es.Count} 个构件。", "mat-paint-bulk").Choice("m", "材质", ms.Select(m => m.Name).ToList()).Checks("f", "涂哪些面", new[] { "顶面（朝上）", "底面（朝下）", "侧面" }, true, 3).Bool("ext", "墙只涂外侧面", false).Bool("skip", "已经涂过的面不动", false);
        if (!a.Show()) return; var want = new HashSet<int>(a.L("f")); if (want.Count == 0) throw new KitException("至少勾选一种面。"); int n = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e =>
        {
            int k = 0; var tr = e is FamilyInstance fi ? fi.GetTotalTransform() : Transform.Identity;
            foreach (var f in Faces(e).ToList())
            {
                var bb = f.GetBoundingBox(); XYZ nv = tr.OfVector(f.ComputeNormal((bb.Min + bb.Max) / 2)); int kind = nv.Z > 0.7 ? 0 : nv.Z < -0.7 ? 1 : 2;
                if (!want.Contains(kind) || a.B("ext") && e is Wall w && kind == 2 && nv.DotProduct(w.Orientation) < 0.9 || a.B("skip") && _d.IsPainted(e.Id, f)) continue; _d.Paint(e.Id, f, ms[a.I("m")].Id); k++;
            }
            if (k == 0) throw new KitException("没有符合条件的面"); n += k;
        }));
        _c.Done($"涂了 {r.Ok} 个构件的 {n} 个面。", r.Fail);
    }

    private void Clear()
    {
        var es = _c.SelectedOrPick(Host, "要清除涂层的构件"); int n = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e => { foreach (var f in Faces(e).ToList()) if (_d.IsPainted(e.Id, f)) { _d.RemovePaint(e.Id, f); n++; } })); _c.Done($"清除了 {n} 个面的涂层。", r.Fail);
    }

    private void Swap()
    {
        var es = new FilteredElementCollector(_d).WhereElementIsNotElementType().Where(e => Host(e) && e.GetMaterialIds(true).Count > 0).ToList(); var by = es.SelectMany(e => e.GetMaterialIds(true).Select(i => (e, i))).GroupBy(x => x.i).Select(g => (M: _d.GetElement(g.Key) as Material, L: g.Select(x => x.e).ToList())).Where(x => x.M != null).OrderBy(x => x.M!.Name).ToList(); if (by.Count == 0) throw new KitException("项目里没有涂刷过的面。"); var ms = Mats();
        var a = new Ask(Title, "只换涂刷上去的材质，构件本身的材质不动。", "mat-paint-swap").Choice("a", "原来的涂层材质（构件数）", by.Select(x => $"{x.M!.Name}（{x.L.Count}）").ToList()).Choice("b", "换成", ms.Select(m => m.Name).ToList()); if (!a.Show()) return; var from = by[a.I("a")]; int n = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(from.L, K.Label, e => { foreach (var f in Faces(e).ToList()) if (_d.IsPainted(e.Id, f) && _d.GetPaintedMaterial(e.Id, f) == from.M!.Id) { _d.Paint(e.Id, f, ms[a.I("b")].Id); n++; } })); _c.Done($"换了 {n} 个面。", r.Fail);
    }

    private void Param()
    {
        var s = _c.PickOne(Host, "点材质来源的构件"); var ps = s.Parameters.Cast<Parameter>().Where(p => p.StorageType == StorageType.ElementId && _d.GetElement(p.AsElementId()) is Material).ToList(); if (ps.Count == 0) throw new KitException("这个构件没有填了值的实例材质参数。材质在类型里的，请直接改类型。");
        int k = ps.Count == 1 ? 0 : Menu.Show(Title, "传哪个材质参数？", ps.Select(p => $"{p.Definition.Name}：{_d.GetElement(p.AsElementId()).Name}").ToArray()); if (k < 0) return; string nm = ps[k].Definition.Name; var id = ps[k].AsElementId(); var es = _c.PickMany(e => Host(e) && e.Id != s.Id && e.LookupParameter(nm) is { IsReadOnly: false, StorageType: StorageType.ElementId }, $"框选要改「{nm}」的构件，然后点「完成」"); (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e => e.LookupParameter(nm)!.Set(id))); _c.Done($"改了 {r.Ok} 个构件的「{nm}」。", r.Fail);
    }
}
