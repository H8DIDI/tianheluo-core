using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.GeoImport;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>把 OSM、GeoJSON、KML、CityJSON 文件里的周边建筑、道路、水面、绿地做成体块。</summary>
public class GeoImportCommand : KitCommand
{
    protected override string Title => "周边环境导入";
    private const string Tag = "THL周边";
    private static readonly string[] Names = { "建筑", "道路", "水面", "绿地", "铁路", "其他面" };
    private static readonly Color[] Colors = { new Color(205, 200, 190), new Color(110, 110, 115), new Color(120, 170, 215), new Color(130, 175, 110), new Color(90, 80, 75), new Color(220, 215, 195) };

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "数据文件要先自己下载好：OpenStreetMap 网站的「导出」、地图工具导出的 GeoJSON 或 KML、CityJSON 城市模型都可以。插件不联网。", "选文件导入", "删除导入过的周边环境"); if (m < 0) return;
        if (m == 1) { int n = 0; c.Tx(Title, () => n = K.DeleteMarked(c.Doc, Tag)); c.Done($"删了 {n} 个。"); return; }
        string path = c.OpenFile("地理数据|*.osm;*.xml;*.geojson;*.json;*.kml;*.txt|所有文件|*.*", "选地理数据文件"); var info = new FileInfo(path); if (info.Length > 150_000_000) throw new KitException("文件超过 150 MB，请缩小下载范围。");
        var fs = GeoData.Load(Csv.Decode(File.ReadAllBytes(path)), info.Extension, out var center); if (fs.Count == 0) throw new KitException("文件里没有能用的面或线。");
        var kinds = Enumerable.Range(0, Names.Length).Where(k => fs.Any(f => (int)f.Kind == k)).ToList();
        var a = new Ask(Title, $"读到 {fs.Count} 个地物。" + (center is { } o ? $"数据中心在东经 {o.Lon:0.00000}、北纬 {o.Lat:0.00000}。" : "") + "建筑高度取文件里的高度或层数，都没有就按下面的默认高度。", "geo-import")
            .Checks("kinds", "导入哪些", kinds.Select(k => Names[k]).ToList(), true, 6).Num("def", "没写高度的建筑按 m", 9, 1, 500).Num("fl", "只写了层数的，每层 m", 3, 1, 20).Num("r", "只要中心多少米以内的（0=全部）", 500, 0)
            .Choice("at", "放在哪里", new[] { "数据中心对准项目原点", "数据中心对准我点的位置" }).Num("rot", "正北逆时针转多少度", 0, -360, 360, "项目的上方不是正北时用。").Num("z", "地面标高 m", 0).Bool("old", "先删掉以前导入的", true);
        if (!a.Show()) return;
        GeoData.DefaultHeight = a.N("def"); GeoData.FloorHeight = a.N("fl"); fs = GeoData.Load(Csv.Decode(File.ReadAllBytes(path)), info.Extension, out _);
        XYZ at = a.I("at") == 1 ? c.PickPoint("点数据中心要对准的位置") : XYZ.Zero; at = at.At(a.N("z") * 1000 / K.Mm); double rot = a.N("rot") * Math.PI / 180, r = a.N("r"); var want = new HashSet<int>(a.L("kinds").Select(i => kinds[i]));
        var todo = fs.Where(f => want.Contains((int)f.Kind) && (r <= 0 || Near(f, r))).ToList(); if (todo.Count == 0) throw new KitException("这个范围里没有勾选的地物。"); if (todo.Count > 8000) throw new KitException($"有 {todo.Count} 个地物，太多了，请把范围调小。");
        const double Mt = 1 / 0.3048; XYZ T(double x, double y, double z) { var p = new P2(x, y).Rot(rot) * Mt; return new XYZ(at.X + p.X, at.Y + p.Y, at.Z + z * Mt); }
        (int Ok, List<string> Fail) res = (0, new List<string>());
        c.Tx(Title, () =>
        {
            if (a.B("old")) K.DeleteMarked(c.Doc, Tag);
            var mats = want.ToDictionary(k => k, k => Mat(c, "周边-" + Names[k], Colors[k]));
            res = c.Each(todo, f => Names[(int)f.Kind] + " " + f.Name, f =>
            {
                var geo = Shape(f, T, mats[(int)f.Kind]); string n = Names[(int)f.Kind] + (f.Name.Length > 0 ? " " + f.Name : "");
                K.Shape(c.Doc, geo, n, Tag + " " + n, f.Kind == GeoKind.Building ? BuiltInCategory.OST_GenericModel : BuiltInCategory.OST_Site);
            });
        });
        c.Done($"导入了 {res.Ok} 个地物。" + (todo.Any(f => f.Kind == GeoKind.Building) ? "\n建筑是体块，高度多为估计值，只适合看体量关系，不能当测绘成果用。" : "") + "\n用 OpenStreetMap 的数据出图时，要注明数据来自 OpenStreetMap。", res.Fail);
    }

    private static bool Near(Feature f, double r) => f.Faces != null ? f.Faces[0][0].Any(p => p.X * p.X + p.Y * p.Y <= r * r) : f.Loops[0].Any(p => p.Len <= r);

    private static ElementId Mat(Ctx c, string name, Color color)
    {
        if (c.All<Material>().FirstOrDefault(m => m.Name == name) is { } old) return old.Id;
        var id = Material.Create(c.Doc, name); ((Material)c.Doc.GetElement(id)).Color = color; return id;
    }

    private static IList<GeometryObject> Shape(Feature f, Func<double, double, double, XYZ> T, ElementId mat)
    {
        if (f.Faces != null)
        {
            var b = new MeshBuilder(mat);
            foreach (var face in f.Faces) b.Loops(face.Select(l => (IList<XYZ>)l.Select(p => T(p.X, p.Y, p.Z)).ToList()).ToList());
            return b.Build();
        }
        // 地面上的东西叠着放，错开几厘米，免得在三维里闪
        double z0 = f.Kind == GeoKind.Building ? f.Base : 0, h = f.Kind switch { GeoKind.Building => f.Height - f.Base, GeoKind.Road => 0.15, GeoKind.Rail => 0.2, GeoKind.Water => 0.1, GeoKind.Green => 0.08, _ => 0.05 };
        if (f.Area) return new GeometryObject[] { Solid(f.Loops, z0, h, T, mat) };
        var line = Geo.Clean(new[] { f.Loops[0] }.SelectMany(l => l).ToList(), 0.05); if (line.Count < 2) throw new KitException("线太短");
        if (f.Loops[0].Count > 2 && (f.Loops[0][0] - f.Loops[0][f.Loops[0].Count - 1]).Len <= 0.05) line.Add(line[0]);
        var res = new List<GeometryObject>();
        for (int i = 1; i < line.Count; i++)      // 每段一块，不怕急弯；接头处两头各伸出一点
        {
            P2 u = (line[i] - line[i - 1]).Unit(), n = u.Left * (f.Width / 2), p = line[i - 1] - u * (i > 1 ? f.Width / 4 : 0), q = line[i] + u * (i < line.Count - 1 ? f.Width / 4 : 0); if ((q - p).Len < 0.1) continue;
            res.Add(Solid(new List<List<P2>> { new List<P2> { p - n, q - n, q + n, p + n } }, z0, h, T, mat));
        }
        return res.Count > 0 ? res : throw new KitException("线太短");
    }

    private static Solid Solid(List<List<P2>> loops, double z0, double h, Func<double, double, double, XYZ> T, ElementId mat)
    {
        var ls = loops.Select(l => Geo.Clean(l, 0.01)).Where(l => l.Count > 2 && Math.Abs(Geo.Area(l)) > 0.05).Select(l => K.Loop(l.Select(p => T(p.X, p.Y, z0)).ToList())).ToList(); if (ls.Count == 0) throw new KitException("面太小");
        return GeometryCreationUtilities.CreateExtrusionGeometry(ls, XYZ.BasisZ, h / 0.3048, new SolidOptions(mat, ElementId.InvalidElementId));
    }
}
