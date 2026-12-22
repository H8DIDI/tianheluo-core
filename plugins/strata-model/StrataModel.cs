using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.StrataModel;

namespace KaifaTools.Commands;

/// <summary>由钻孔表生成各土层实体和钻孔柱，剖面里能直接看到地层。</summary>
public class StrataModelCommand : KitCommand
{
    protected override string Title => "钻孔地层建模";
    private const string Tag = "THL地层";
    private static readonly Color[] Colors = { new Color(150, 120, 90), new Color(205, 175, 120), new Color(170, 145, 110), new Color(225, 205, 145), new Color(145, 160, 140), new Color(190, 140, 100), new Color(160, 165, 170), new Color(215, 185, 165), new Color(130, 130, 135) };

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "表格每行一层，6 列：孔号、X、Y、孔口标高、层名、层底深度（或层底标高），单位都是米。Excel 请另存为 CSV。", "选钻孔表，生成地层", "保存一份表格样板", "删除生成过的地层"); if (m < 0) return;
        if (m == 1)
        {
            if (c.SaveFile("CSV 文件|*.csv", "钻孔表样板.csv") is not { } p) return;
            File.WriteAllText(p, "孔号,X,Y,孔口标高,层名,层底深度\r\nZK1,0,0,35.20,①杂填土,1.8\r\nZK1,,,,②粉质黏土,6.5\r\nZK1,,,,③粉砂,14.0\r\nZK2,30,0,35.60,①杂填土,2.1\r\nZK2,,,,②粉质黏土,7.2\r\nZK2,,,,③粉砂,14.0\r\nZK3,15,25,34.90,①杂填土,1.2\r\nZK3,,,,③粉砂,13.5\r\n", new UTF8Encoding(true));
            c.Say("已保存：" + p + "\n第三个孔缺②层，表示这里②层尖灭。"); return;
        }
        if (m == 2) { int n = 0; c.Tx(Title, () => n = K.DeleteMarked(c.Doc, Tag)); c.Done($"删了 {n} 个。"); return; }
        var a = new Ask(Title, "孔与孔之间按直线推算，和真实地层会有出入，只用于看图和估算，不能代替勘察报告。", "strata-model").Choice("d", "最后一列是", new[] { "层底深度", "层底标高" }).Choice("xy", "坐标方向", new[] { "X=东，Y=北", "X=北，Y=东（测量习惯）" }).Choice("base", "放在哪里", new[] { "按共享坐标（测量坐标）放", "按项目内部坐标放", "平移到项目原点附近，标高不变" })
            .Num("grow", "比最外圈钻孔再往外扩 m", 5, 0, 500).Bool("holes", "画出钻孔柱", true).Num("dia", "钻孔柱直径 mm", 300, 20).Bool("old", "先删掉以前生成的", true);
        if (!a.Show()) return;
        var bad = new List<string>(); var holes = StrataMath.Read(Csv.Read(c.OpenFile("钻孔表|*.csv;*.txt|所有文件|*.*", "选钻孔表")), a.I("d") == 0, bad); if (holes.Count == 0) throw new KitException("表里没有读到钻孔。\n" + string.Join("\n", bad.Take(6)));
        if (a.I("xy") == 1) foreach (var h in holes) (h.X, h.Y) = (h.Y, h.X);
        var twin = holes.GroupBy(h => (Math.Round(h.X, 2), Math.Round(h.Y, 2))).FirstOrDefault(g => g.Count() > 1); if (twin != null) throw new KitException("这几个孔的坐标一样：" + string.Join("、", twin.Select(h => h.Id)));
        const double Mt = 1 / 0.3048; Transform tr = a.I("base") == 0 ? c.Doc.ActiveProjectLocation.GetTotalTransform() : Transform.Identity;
        if (a.I("base") == 2) { double x = holes.Average(h => h.X), y = holes.Average(h => h.Y); foreach (var h in holes) { h.X -= x; h.Y -= y; } }
        if (holes.Any(h => tr.OfPoint(new XYZ(h.X * Mt, h.Y * Mt, 0)).Flat().GetLength() > 15000 * Mt)) throw new KitException("钻孔离项目原点超过 15 公里，Revit 在这么远的地方会显示不准。\n请先在项目里设好共享坐标，或者选「平移到项目原点附近」。");
        var order = StrataMath.Order(holes); var pts = StrataMath.Points(holes, a.N("grow")); var lv = holes.Select(h => StrataMath.Levels(h, order)).ToList(); var tris = Tin.Delaunay(pts.Select(p => p.P).ToList()).ToList();
        if (tris.Count == 0 && !a.B("holes")) throw new KitException("至少要 3 个不在一条直线上的钻孔，才能连成地层。");
        var plane = pts.Select(p => p.P).ToList(); var vol = order.Select((_, k) => StrataMath.Volume(plane, tris, i => lv[pts[i].Hole][k] - lv[pts[i].Hole][k + 1])).ToList();
        var rows = order.Select((l, k) => { var has = holes.Select((h, i) => (h, i)).Where(q => q.h.Layers.Any(x => x.Layer == l)).ToList(); return new object[] { l, has.Count, Math.Round(has.Min(q => lv[q.i][k] - lv[q.i][k + 1]), 2), Math.Round(has.Max(q => lv[q.i][k] - lv[q.i][k + 1]), 2), Math.Round(has.Average(q => lv[q.i][k + 1]), 2), Math.Round(vol[k], 1) }; }).ToList();
        if (Sheet.Pick(Title, $"{holes.Count} 个孔，{order.Count} 层，从上到下排好了。勾选要生成的层。" + (bad.Count > 0 ? "\n有问题的行：" + string.Join("；", bad.Take(4)) + (bad.Count > 4 ? " …" : "") : ""), new[] { "层名", "几个孔见到", "最薄 m", "最厚 m", "平均层底标高 m", "体积 m³" }, rows, "生成") is not { } pick) return;
        XYZ P(int i, int k) { double z = lv[pts[i].Hole][k]; return tr.OfPoint(new XYZ(plane[i].X * Mt, plane[i].Y * Mt, z * Mt)); }
        (int Ok, List<string> Fail) res = (0, new List<string>()), hs = (0, new List<string>());
        c.Tx(Title, () =>
        {
            if (a.B("old")) K.DeleteMarked(c.Doc, Tag);
            var mats = order.Select((l, k) => Mat(c, "土层-" + l, Colors[k % Colors.Length])).ToList(); var border = StrataMath.Border(tris);
            if (tris.Count > 0) res = c.Each(pick, k => order[k], k =>
            {
                bool Thick(int i) => lv[pts[i].Hole][k] - lv[pts[i].Hole][k + 1] > 0.005; var b = new MeshBuilder(mats[k]); int n = 0;
                foreach (var (A, B, C) in tris) if (Thick(A) || Thick(B) || Thick(C)) { b.Face(P(A, k), P(B, k), P(C, k)); b.Face(P(C, k + 1), P(B, k + 1), P(A, k + 1)); n++; }
                foreach (var (A, B) in border)      // 外圈的侧面；有一头尖灭时是三角形
                    if (Thick(A) && Thick(B)) b.Quad(P(A, k + 1), P(B, k + 1), P(B, k), P(A, k)); else if (Thick(A)) b.Face(P(A, k + 1), P(B, k), P(A, k)); else if (Thick(B)) b.Face(P(A, k), P(B, k + 1), P(B, k));
                if (n == 0) throw new KitException("太薄，没有生成");
                K.Shape(c.Doc, b.Build(), "土层 " + order[k], Tag + " " + order[k], BuiltInCategory.OST_Site);
            });
            if (a.B("holes")) hs = c.Each(holes.Select((h, i) => (h, i)), q => "钻孔 " + q.h.Id, q =>
            {
                double r = K.Ft(a.N("dia") / 2); var geo = new List<GeometryObject>(); XYZ o = tr.OfPoint(new XYZ(q.h.X * Mt, q.h.Y * Mt, 0));
                for (int k = 0; k < order.Count; k++)
                {
                    double t = tr.OfPoint(new XYZ(0, 0, lv[q.i][k] * Mt)).Z, u = tr.OfPoint(new XYZ(0, 0, lv[q.i][k + 1] * Mt)).Z; if (t - u < K.Ft(5)) continue;
                    var ring = new CurveLoop(); ring.Append(Arc.Create(o.At(u), r, 0, Math.PI, XYZ.BasisX, XYZ.BasisY)); ring.Append(Arc.Create(o.At(u), r, Math.PI, Math.PI * 2, XYZ.BasisX, XYZ.BasisY));
                    geo.Add(GeometryCreationUtilities.CreateExtrusionGeometry(new[] { ring }, XYZ.BasisZ, t - u, new SolidOptions(mats[k], ElementId.InvalidElementId)));
                }
                if (geo.Count == 0) throw new KitException("没有厚度"); K.Shape(c.Doc, geo, "钻孔 " + q.h.Id, Tag + " 钻孔 " + q.h.Id, BuiltInCategory.OST_Site);
            });
        });
        c.Done($"生成了 {res.Ok} 个土层、{hs.Ok} 根钻孔柱，注释里有层名。" + (tris.Count == 0 ? "\n钻孔不到 3 个或在一条直线上，只画了钻孔柱。" : "\n缺层的孔按尖灭到 0 处理；最下面一层只到孔底，不代表真实层底。\n切剖面就能看到地层。"), res.Fail.Concat(hs.Fail).ToList());
    }

    private static ElementId Mat(Ctx c, string name, Color color)
    {
        foreach (char ch in "\\:{}[]|;<>?`~") name = name.Replace(ch, '-');
        if (c.All<Material>().FirstOrDefault(m => m.Name == name) is { } old) return old.Id;
        var id = Material.Create(c.Doc, name); ((Material)c.Doc.GetElement(id)).Color = color; return id;
    }
}
