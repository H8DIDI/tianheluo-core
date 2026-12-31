using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using KaifaTools.Cable3d;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>沿一串桥架或线管生成电缆实体，按外径在桥架里排好，出长度表。</summary>
public class Cable3dCommand : KitCommand
{
    protected override string Title => "桥架电缆实体"; private const string Tag = "THL电缆";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "选一段连续的桥架或线管路由，电缆从头铺到尾。", "沿桥架、线管生成电缆", "删除本插件生成的全部电缆"); if (m < 0) return; if (m == 1) { int k = 0; c.Tx(Title, () => k = K.DeleteMarked(d, Tag)); c.Done($"删了 {k} 根。"); return; }
        var es = c.SelectedOrPick(e => e is CableTray or Conduit && Mep.Straight(e), "一条路由上的桥架或线管（不含分支）").Cast<MEPCurve>().ToList(); bool tray = es[0] is CableTray; if (es.Any(e => e is CableTray != tray)) throw new KitException("桥架和线管请分开做。"); var pts = Mep.Route(es); double W = es.Min(e => Mep.Size(e).W) * K.Mm, H = es.Min(e => Mep.Size(e).H) * K.Mm;
        var a = new Ask(Title, $"路由 {es.Count} 段，中心长 {Enumerable.Range(1, pts.Count - 1).Sum(i => pts[i].DistanceTo(pts[i - 1])) * 0.3048:0.00} m，最小截面 {W:0}×{H:0}。下面表格里一行一种电缆，可以从 Excel 复制几行直接贴进来。", "cable-3d").Table("c", "电缆", new[] { "名称型号", "外径 mm", "根数" }, "WDZ-YJY 4x185+1x95, 58, 2\nWDZ-YJY 5x16, 24, 4", 7).Num("gap", "电缆间净距 mm", 5, 0).Num("wall", "桥架板厚、管壁厚 mm", 2, 0).Num("ex", "两端各多留 mm（算进长度，不画出来）", 1000, 0).Bool("color", "每种电缆用不同颜色的材质", true).Preview(x => CablePreview.Make(CableMath.Parse(x.Lines("c")), tray, W, H, x.N("wall"), x.N("gap"))); a.OkText = "生成电缆"; if (!a.Help(Clips).Show()) return;
        var cs = CableMath.Parse(a.Lines("c")); if (cs.Count == 0) throw new KitException("还没有填电缆。"); double w = W - 2 * a.N("wall"), h = H - 2 * a.N("wall"); List<P2?> pos; if (tray) pos = CableMath.Lay(cs, w, h, a.N("gap")); else { double q = w / Math.Sqrt(2); pos = CableMath.Lay(cs, q, q, 0).Select(p => p is { } v ? new P2(v.X, v.Y + (h - q) / 2) : (P2?)null).ToList(); }      // 线管里用内接正方形码放
        int miss = pos.Count(p => p is null); if (miss == cs.Count) throw new KitException("截面太小，一根都放不下。"); var frames = Frames(pts, es); var rows = new List<object[]>(); var ids = new List<ElementId>(); var fail = new List<string>(); string run = DateTime.Now.ToString("MMddHHmmss");
        c.Tx(Title, () =>
        {
            var mat = new Dictionary<string, ElementId>(); int hue = 0; if (a.B("color")) foreach (string n in cs.Select(x => x.Name).Distinct()) { string mn = "THL电缆 " + new string(n.Select(ch => "\\:{}[]|;<>?`~".IndexOf(ch) >= 0 ? '-' : ch).ToArray()); var old = c.All<Material>().FirstOrDefault(x => x.Name == mn); if (old is null) { old = (Material)d.GetElement(Material.Create(d, mn)); old.Color = Tint(hue++); } mat[n] = old.Id; }
            var r = c.Each(Enumerable.Range(0, cs.Count).Where(i => pos[i] != null).ToList(), i => cs[i].Name, i => { var (x, y) = (pos[i]!.Value.X, pos[i]!.Value.Y - H / 2 + a.N("wall")); var path = frames.Select(f => f.O + f.R * K.Ft(x) + f.U * K.Ft(y)).ToList(); double len = Enumerable.Range(1, path.Count - 1).Sum(k => path[k].DistanceTo(path[k - 1])) * 0.3048 + a.N("ex") * 2 / 1000; ids.Add(K.Shape(d, Wire(path, K.Ft(cs[i].Od / 2), mat.TryGetValue(cs[i].Name, out var mi) ? mi : null), cs[i].Name, $"{Tag} {run} {cs[i].Name}（外径 {cs[i].Od:0.#}，长 {len:0.00} m）").Id); rows.Add(new object[] { cs[i].Name, cs[i].Od, Math.Round(len, 2) }); }); fail = r.Fail;
        });
        c.Select(ids); var g2 = rows.GroupBy(r => ((string)r[0], (double)r[1])).Select(g => new object[] { g.Key.Item1, g.Key.Item2, g.Count(), g.Sum(r => (double)r[2]) }).ToList(); Sheet.View(Title, $"生成了 {rows.Count} 根电缆，已选中。截面填充率约 {CableMath.Fill(cs, w, tray ? h : w * Math.PI / 4) * 100:0} %。" + (miss > 0 ? $"有 {miss} 根放不下，没有生成。" : "") + (fail.Count > 0 ? "没做成：" + string.Join("；", fail.Take(3)) : "") + "拐角按直角折线算，没有考虑弯曲半径；填充率限值、载流量要按规范核对。", new[] { "电缆", "外径 mm", "根数", "合计长 m（含两端预留）" }, g2);
    }
    private static readonly Clip[] Clips =
    {
        new Clip("选桥架就铺电缆", "选一段连续的桥架或线管，填电缆的名称、外径、根数。", (s, t) =>
        {
            s.Frame(Stage.Ink, 20, 46, 240, 40);
            float k = Stage.Ease(t, 0.45f, 0.85f);
            if (k > 0) for (int i = 0; i < 3; i++) s.Pipe(Stage.Blue, 8, 26, 56 + i * 10, 26 + 228 * k, 56 + i * 10);
            s.Button("生成电缆", 190, 96, 70, t is > 0.3f and < 0.45f);
            s.Mouse(t, 0, 130, 118, 0.3f, 226, 106); s.Click(t, 0.34f, 226, 106); s.Done(t);
        }),
        new Clip("右边先看截面", "参数一改右边就重画，放不下的根数会告诉你。", (s, t) =>
        {
            s.Pipe(Stage.Ink, 3, 60, 40, 60, 96, 220, 96, 220, 40);
            for (int i = 0; i < 9; i++) if (t > 0.15f + i * 0.07f) s.Dot(Stage.Blue, 76 + i % 6 * 26, 82 - i / 6 * 26, 11);
            s.Text("填充率自动算", 140, 112, Stage.Mute, 11);
        }),
    };

    /// <summary>圆电缆：拐角倒成圆弧扫掠成光滑实体；弯不过来（段太短）时退回折线网格。</summary>
    private static IList<GeometryObject> Wire(List<XYZ> path, double r, ElementId? mat)
    {
        try
        {
            var p = new List<XYZ> { path[0] };
            for (int i = 1; i < path.Count; i++) if (p[p.Count - 1].DistanceTo(path[i]) > 0.01) p.Add(path[i]);
            var line = new CurveLoop(); XYZ at = p[0];
            void Straight(XYZ to) { if (at.DistanceTo(to) > 0.01) { line.Append(Line.CreateBound(at, to)); at = to; } }
            for (int i = 1; i + 1 < p.Count; i++)
            {
                XYZ a = (p[i] - p[i - 1]).Normalize(), b = (p[i + 1] - p[i]).Normalize(); double turn = a.AngleTo(b); if (turn < 0.01) continue;
                double tan = Math.Tan(turn / 2), t = Math.Min(r * 8 * tan, 0.45 * Math.Min(p[i].DistanceTo(p[i - 1]), p[i].DistanceTo(p[i + 1]))), bend = t / tan;
                if (bend < r * 1.2) return MeshBuilder.Tube(path, r, 16, mat);
                XYZ from = p[i] - a * t, to = p[i] + b * t, center = p[i] + (b - a).Normalize() * (bend / Math.Cos(turn / 2));
                Straight(from); line.Append(Arc.Create(at, to, center + (p[i] - center).Normalize() * bend)); at = to;
            }
            Straight(p[p.Count - 1]);
            var first = line.First(); XYZ d = first.ComputeDerivatives(0, true).BasisX.Normalize();
            XYZ u = d.CrossProduct(Math.Abs(d.Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX).Normalize(), v = d.CrossProduct(u);
            var ring = new CurveLoop(); ring.Append(Arc.Create(first.GetEndPoint(0), r, 0, Math.PI, u, v)); ring.Append(Arc.Create(first.GetEndPoint(0), r, Math.PI, Math.PI * 2, u, v));
            var options = new SolidOptions(mat ?? ElementId.InvalidElementId, ElementId.InvalidElementId);
            return new GeometryObject[] { GeometryCreationUtilities.CreateSweptGeometry(line, 0, first.GetEndParameter(0), new[] { ring }, options) };
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return MeshBuilder.Tube(path, r, 16, mat); }
    }

    private static Color Tint(int i) { var t = new[] { (214, 69, 65), (52, 120, 200), (60, 160, 90), (240, 160, 40), (140, 90, 190), (30, 160, 170), (120, 120, 120), (200, 90, 140) }[i % 8]; return new Color((byte)t.Item1, (byte)t.Item2, (byte)t.Item3); }

    /// <summary>路由每个折点处的横向、向上方向（已按斜接放大）。水平段向上是 +Z；竖直段沿用桥架自己的宽度方向。</summary>
    private static List<(XYZ O, XYZ R, XYZ U)> Frames(List<XYZ> p, List<MEPCurve> es)
    {
        var seg = new List<(XYZ D, XYZ R, XYZ U)>(); for (int i = 1; i < p.Count; i++)
        {
            XYZ v = (p[i] - p[i - 1]).Normalize(), mid = (p[i] + p[i - 1]) / 2, r;
            if (Math.Abs(v.Z) < 0.95) r = v.Flat().Normalize().Left().Negate();
            else if (seg.Count > 0)
            {
                // 竖直段：把上一段的宽度方向顺着弯头转过来，电缆在立管处不拧麻花
                var (d0, r0, _) = seg[seg.Count - 1]; XYZ axis = d0.CrossProduct(v);
                r = axis.GetLength() < 1e-6 ? r0 : Transform.CreateRotation(axis.Normalize(), d0.AngleTo(v)).OfVector(r0);
            }
            else { var e = es.OrderBy(x => Mep.Ln(x).Distance(mid)).First(); r = Mep.Near(e, mid).CoordinateSystem.BasisX; if (Math.Abs(r.DotProduct(v)) > 0.1) r = v.CrossProduct(XYZ.BasisY).Normalize(); }
            seg.Add((v, r, r.CrossProduct(v)));
        }
        return p.Select((o, i) =>
        {
            var a = seg[Math.Max(0, i - 1)]; var b = seg[Math.Min(seg.Count - 1, i)]; if (i == 0 || i == p.Count - 1 || a.D.DotProduct(b.D) > 0.9999) return (o, b.R, b.U);
            XYZ n = (a.D + b.D).Normalize(); XYZ On(XYZ q) => q - a.D * (q.DotProduct(n) / a.D.DotProduct(n)); return (o, On(a.R), On(a.U));      // 沿前一段方向投到斜接面上
        }).ToList();
    }
}
