using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.ClashAny;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>任意两组构件查碰撞和净距，本模型、链接模型都行。</summary>
public class ClashAnyCommand : KitCommand
{
    protected override string Title => "任意类别碰撞检查"; private const string Here = "本模型", ViewName = "天河落 碰撞定位"; private const double Liter = 0.0353146667;
    private Document _d = null!;
    // 上次查到的结果：去三维看完再点一次插件，清单直接回来，不用重查
    private static string _lastKey = ""; private static List<Hit> _last = new List<Hit>();

    /// <summary>一个参与检查的构件，坐标都换到本模型。</summary>
    private sealed class Obj
    {
        public Element E = null!; public Transform? T; public string Src = ""; public double[] Box = new double[6]; private List<(Solid S, double[] B)>? _s;
        public List<(Solid S, double[] B)> Solids() => _s ??= K.Solids(E, T).Select(s => (s, BoxOf(s))).ToList();
        private static double[] BoxOf(Solid s) { var b = s.GetBoundingBox(); return Corners(b.Min, b.Max, b.Transform); }
        public string Name => $"{E.Category.Name}：{K.TypeName(E)}"; public string Uid => Src + E.UniqueId;
    }

    private static double[] Corners(XYZ a, XYZ b, Transform? t)
    {
        var ps = from x in new[] { a.X, b.X } from y in new[] { a.Y, b.Y } from z in new[] { a.Z, b.Z } select t is null ? new XYZ(x, y, z) : t.OfPoint(new XYZ(x, y, z)); var l = ps.ToList();
        return new[] { l.Min(p => p.X), l.Min(p => p.Y), l.Min(p => p.Z), l.Max(p => p.X), l.Max(p => p.Y), l.Max(p => p.Z) };
    }

    /// <summary>0.1 版的忽略记录：在宿主的数据目录里，2026 直接放在 Tianheluo 下，其它年份各有一个文件夹。</summary>
    private static string OldFile(string year)
    {
        string root = Environment.GetEnvironmentVariable("THL_HOME") ?? ""; if (root.Length == 0) { root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo"); if (year != "2026") root = Path.Combine(root, "Revit" + year); }
        return Path.Combine(root, "data", "universal_clash-any.json");
    }

    internal override void Run(Ctx c)
    {
        _d = c.Doc; var srcs = new List<(string Name, Document Doc, Transform? T)> { (Here, _d, null) };
        foreach (var l in c.Links()) { string n = l.Link.Name; int k = 2; while (srcs.Any(s => s.Name == n)) n = l.Link.Name + " #" + k++; srcs.Add((n, l.Doc, l.T)); }
        // 类别清单只列有实体几何、模型里真有的
        var cats = srcs.SelectMany(s => ModelCats(s.Doc)).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList(); if (cats.Count == 0) throw new KitException("模型里还没有构件。");
        string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools"); var skips = new Skips(Path.Combine(docs, "clash-any-没问题.txt"), OldFile(c.App.Application.VersionNumber)); var lv = c.Levels();
        var cache = new Dictionary<(int, string), List<Obj>>(); List<Obj> Get(int s, string cat) { if (!cache.TryGetValue((s, cat), out var l)) cache[(s, cat)] = l = Load(srcs[s], cat); return l; }
        Hit? see = null; bool fresh = false;
        IEnumerable<string> Find(KitBoard b, List<Hit> hits)
        {
            string key = string.Join("\n", _d.PathName + _d.Title, b.I("sa"), string.Join(",", b.L("ca").Select(i => cats[i])), b.I("sb"), string.Join(",", b.L("cb").Select(i => cats[i])), b.N("gap"), b.N("vol"), b.B("rel"));
            if (key == _lastKey && !fresh) { hits.AddRange(_last); b.Note = "这是上次查到的结果，模型改过的话点「重新检查」。"; yield break; }
            fresh = false; yield return "正在读构件…"; var A = new List<Obj>(); var B = new List<Obj>();
            foreach (int i in b.L("ca")) { A.AddRange(Get(b.I("sa"), cats[i])); yield return $"正在读构件：{cats[i]}"; }
            foreach (int i in b.L("cb")) { B.AddRange(Get(b.I("sb"), cats[i])); yield return $"正在读构件：{cats[i]}"; }
            double gap = K.Ft(b.N("gap")), vol = Math.Max(b.N("vol") * Liter, 1e-7); bool rel = b.B("rel"); var seen = new HashSet<string>(); int done = 0;
            foreach (var (i, j) in ClashMath.Pairs(A.Select(x => x.Box).ToList(), B.Select(x => x.Box).ToList(), gap, 15))
            {
                var p = A[i]; var q = B[j]; if (p.Uid == q.Uid) continue; string k = ClashMath.Key(p.Uid, q.Uid); if (!seen.Add(k)) continue; done++;
                if (rel && Linked(p, q)) continue;
                string what = ""; bool g = false; double? v = Volume(p, q);
                if (v is null) what = "碰上了（体积算不出）"; else if (v > vol) what = $"相交 {v / Liter:0.##} 升"; else if (gap > 0 && v < 1e-7 && Close(p, q, gap)) { what = $"净距不到 {b.N("gap"):0} mm"; g = true; }
                if (what.Length > 0)
                {
                    var bx = ClashMath.Overlap(p.Box, q.Box); int n = lv.FindLastIndex(l => l.ProjectElevation <= bx[2] + 0.1);
                    hits.Add(new Hit { Key = k, Level = n >= 0 ? lv[n].Name : "最低标高以下", LevelNo = n, A = p.Name, B = q.Name, CatA = p.E.Category.Name, CatB = q.E.Category.Name, SrcA = p.Src, SrcB = q.Src, IdA = p.E.Id.V(), IdB = q.E.Id.V(), IfcA = Ifc(p.E), IfcB = Ifc(q.E), What = what, Box = bx, Gap = g });
                }
                yield return $"已经比了 {done} 对，发现 {hits.Count} 处…";
            }
            _lastKey = key; _last = hits.ToList();
        }

        using var bd = ClashBoard.Make(Title, srcs.Select(s => s.Name).ToList(), cats, skips, Find);
        bd.Open = r => { see = (Hit)r.Tag!; bd.Close(); };
        bd.Button("重新检查", _ => { fresh = true; cache.Clear(); return ""; });
        bd.Button("导出 BCF…", rows =>
        {
            var hs = (rows.Count > 0 ? rows : bd.Rows).Select(r => (Hit)r.Tag!).ToList(); if (hs.Count == 0) throw new KitException("清单是空的，没有可导出的。");
            var f = c.SaveFile("BCF 问题文件|*.bcfzip", $"碰撞_{DateTime.Now:yyyyMMdd}.bcfzip"); if (f == null) return null;
            ClashMath.Bcf(f, hs.Select(h => new ClashMath.Topic { Title = $"{h.CatA} × {h.CatB}", Label = h.Level, Desc = $"{h.A}（{h.SrcA}，ID {h.IdA}）\n{h.B}（{h.SrcB}，ID {h.IdB}）\n标高：{h.Level}\n{h.What}", Parts = new[] { (h.IfcA, h.IdA.ToString()), (h.IfcB, h.IdB.ToString()) }.Where(x => x.Item1.Length > 0).ToList(), Box = h.Box.Select(x => x * 0.3048).ToArray() }), _d.Title, DateTime.UtcNow);
            bd.Keep = true; return $"导出了 {hs.Count} 处：" + f;
        });
        bd.Main("标成没问题", rows => ClashBoard.Mark(skips, rows), rows => rows.All(r => skips.Keys.Contains(((Hit)r.Tag!).Key)) ? $"{rows.Count} 处改回待处理" : $"{rows.Count} 处标成没问题");
        bd.Show(Owner.Me); if (see != null) Look3D(c, see);
    }

    private static IEnumerable<string> ModelCats(Document d) =>
        d.Settings.Categories.Cast<Category>().Where(k => k.CategoryType == CategoryType.Model && k.HasMaterialQuantities && new FilteredElementCollector(d).OfCategoryId(k.Id).WhereElementIsNotElementType().FirstElementId() != ElementId.InvalidElementId).Select(k => k.Name);

    private static List<Obj> Load((string Name, Document Doc, Transform? T) s, string cat)
    {
        var id = s.Doc.Settings.Categories.Cast<Category>().FirstOrDefault(k => k.Name == cat)?.Id; if (id is null) return new List<Obj>();
        return new FilteredElementCollector(s.Doc).OfCategoryId(id).WhereElementIsNotElementType().Select(e => (E: e, B: e.get_BoundingBox(null))).Where(x => x.B != null && x.E.Category != null).Select(x => new Obj { E = x.E, T = s.T, Src = s.Name, Box = Corners(x.B.Min, x.B.Max, s.T) }).ToList();
    }

    /// <summary>相交体积；一点都算不出来返回 null。</summary>
    private static double? Volume(Obj a, Obj b)
    {
        double v = 0; bool bad = false;
        foreach (var (s, sb) in a.Solids()) foreach (var (t, tb) in b.Solids())
            {
                if (!ClashMath.Near(sb, tb, 0)) continue;
                try { v += BooleanOperationsUtils.ExecuteBooleanOperation(s, t, BooleanOperationsType.Intersect)?.Volume ?? 0; } catch (Autodesk.Revit.Exceptions.ApplicationException) { if (ClashMath.Near(sb, tb, -0.01)) bad = true; }
            }
        return bad && v <= 0 ? null : v;
    }

    /// <summary>把 a 朝六个方向各挪 gap，看会不会碰到 b（近似净距）。</summary>
    private static bool Close(Obj a, Obj b, double gap)
    {
        foreach (var d in new[] { XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ }) foreach (int g in new[] { 1, -1 })
            {
                var mv = Transform.CreateTranslation(d * (gap * g));
                foreach (var (s, sb) in a.Solids()) foreach (var (t, tb) in b.Solids())
                    {
                        if (!ClashMath.Near(sb, tb, gap)) continue;
                        try { if (BooleanOperationsUtils.ExecuteBooleanOperation(SolidUtils.CreateTransformed(s, mv), t, BooleanOperationsType.Intersect)?.Volume > 1e-6) return true; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
                    }
            }
        return false;
    }

    /// <summary>本来就该挨着的：已连接几何、互为主体、同一个组合、管件接着管线。</summary>
    private bool Linked(Obj a, Obj b)
    {
        if (a.Src != b.Src) return false; Element x = a.E, y = b.E; var d = x.Document;
        bool Own(Element p, Element q) => p is FamilyInstance f && (f.Host?.Id == q.Id || f.SuperComponent?.Id == q.Id); if (Own(x, y) || Own(y, x)) return true;
        try { if (JoinGeometryUtils.AreElementsJoined(d, x, y)) return true; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
        return Mep.Cons(x).Where(k => k.ConnectorType is ConnectorType.End or ConnectorType.Curve).Any(k => k.AllRefs.Cast<Connector>().Any(r => r.Owner?.Id == y.Id));
    }

    private static string Ifc(Element e)
    {
        if (e.get_Parameter(BuiltInParameter.IFC_GUID)?.AsString() is { Length: > 0 } s) return s;
        try { return ClashMath.IfcGuid(ExportUtils.GetExportId(e.Document, e.Id)); } catch (Autodesk.Revit.Exceptions.ApplicationException) { return ""; }
    }

    private void Look3D(Ctx c, Hit h)
    {
        double m = K.Ft(1000); var v = c.All<View3D>().FirstOrDefault(x => !x.IsTemplate && x.Name == ViewName);
        c.Tx(ViewName, () =>
        {
            if (v == null) { v = View3D.CreateIsometric(_d, c.All<ViewFamilyType>().First(t => t.ViewFamily == ViewFamily.ThreeDimensional).Id); v.Name = ViewName; }
            v.SetSectionBox(new BoundingBoxXYZ { Min = new XYZ(h.Box[0] - m, h.Box[1] - m, h.Box[2] - m), Max = new XYZ(h.Box[3] + m, h.Box[4] + m, h.Box[5] + m) });
        });
        c.Ui.ActiveView = v; c.Select(new[] { (h.SrcA, h.IdA), (h.SrcB, h.IdB) }.Where(x => x.Item1 == Here).Select(x => EidCompat.MakeEid(x.Item2)).Where(i => _d.GetElement(i) != null));
        c.Ui.GetOpenUIViews().FirstOrDefault(u => u.ViewId == v!.Id)?.ZoomToFit();
    }
}
