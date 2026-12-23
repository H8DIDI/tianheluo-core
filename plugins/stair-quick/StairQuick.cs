using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;
using KaifaTools.StairQuick;

namespace KaifaTools.Commands;

/// <summary>填参数建单跑、双跑平行楼梯，可逐层重复。用 Revit 自己的楼梯构件，建好后能正常编辑。</summary>
public class StairQuickCommand : KitCommand
{
    protected override string Title => "快速楼梯";
    internal override void Run(Ctx c)
    {
        if (c.View is not ViewPlan) throw new KitException("请先打开楼梯所在层的平面。");
        var d = c.Doc; var lv = c.Levels(); if (lv.Count < 2) throw new KitException("至少要有两个标高。"); var nm = lv.Select(l => $"{l.Name}（{l.ProjectElevation * K.Mm:0}）").ToList(); int i0 = Math.Max(0, lv.FindIndex(l => l.Id == c.Level().Id)); if (i0 == lv.Count - 1) i0--;
        var ts = c.Types<StairsType>().ToList(); if (ts.Count == 0) throw new KitException("项目里没有楼梯类型。");
        var a = new Ask(Title, "填完后在平面里点两下：先点楼梯间的一个角（起步这一侧的内墙角），再点梯段往前走的方向。楼梯放在前进方向的左侧或右侧。", "stair-quick")
            .Choice("kind", "形式", new[] { "双跑平行楼梯", "单跑直楼梯" }).Choice("t", "楼梯类型", ts.Select(K.TypeName).ToList()).Choice("b", "从标高", nm, i0).Choice("u", "到标高", nm, i0 + 1).Bool("each", "中间每层各建一部（不勾就只建一部通到顶）", true)
            .Num("w", "梯段宽 mm", 1200, 300).Num("well", "梯井宽 mm（双跑）", 100, 0).Num("land", "休息平台深 mm（双跑）", 1200, 300).Num("start", "第一级离点选的墙角 mm", 1200, 0).Num("tread", "踏面宽 mm", 280, 100).Num("rise", "踢面最高 mm", 165, 50, 300).Choice("side", "楼梯在前进方向的", new[] { "右侧", "左侧" }).Bool("rail", "带栏杆", true)
            .Preview(x => StairPreview.Make(x.I("kind") == 0, (lv[x.B("each") ? Math.Min(x.I("b") + 1, lv.Count - 1) : x.I("u")].ProjectElevation - lv[x.I("b")].ProjectElevation) * K.Mm, x.N("w"), x.N("well"), x.N("land"), x.N("start"), x.N("tread"), x.N("rise"), x.I("side") == 0, x.B("rail")));
        if (!a.Show()) return; int b = a.I("b"), u = a.I("u"); if (u <= b) throw new KitException("终点标高要高于起点标高。"); bool two = a.I("kind") == 0;
        XYZ o = c.PickPoint("点楼梯间起步一侧的墙角").Flat(), q = c.PickPoint("点前进方向上的一点").Flat(); if (o.DistanceTo(q) < 0.1) throw new KitException("两点太近。");
        XYZ f = (q - o).Normalize(), s = a.I("side") == 0 ? f.Left().Negate() : f.Left(); double w = K.Ft(a.N("w")), well = K.Ft(a.N("well")), td = K.Ft(a.N("tread")), land = K.Ft(a.N("land")); XYZ p0 = o + f * K.Ft(a.N("start"));
        var seg = new List<(Level B, Level T)>(); if (a.B("each")) for (int i = b; i < u; i++) seg.Add((lv[i], lv[i + 1])); else seg.Add((lv[b], lv[u]));
        var info = seg.Select(x => { double h = (x.T.ProjectElevation - x.B.ProjectElevation) * K.Mm; int n = StairMath.Risers(h, a.N("rise"), two); return (h, n, r: h / n); }).ToList();
        var rows = seg.Select((x, i) => { int run = two ? info[i].n / 2 : info[i].n; double len = (run - 1) * a.N("tread") + (two ? a.N("land") : 0) + a.N("start"); return new object[] { $"{x.B.Name} → {x.T.Name}", Math.Round(info[i].h), info[i].n, Math.Round(info[i].r, 1), Math.Round(len), StairMath.Check(info[i].r, a.N("tread")) }; }).ToList();
        var keep = Sheet.Pick(Title, "请核对每一层。「需要进深」从点选的墙角算到平台外边。净高、宽度是否满足规范要自己核对。", new[] { "楼层", "层高", "踢面数", "踢面高", "需要进深", "提示" }, rows, "建楼梯"); if (keep is null || keep.Count == 0) return;
        var fail = new List<string>(); var made = new List<ElementId>();
        foreach (int i in keep)
        {
            var (B, T) = seg[i]; int n = info[i].n;
            using var g = new TransactionGroup(d, Title); g.Start();
            try
            {
                ElementId id;
                using (var es = new StairsEditScope(d, Title))
                {
                    id = es.Start(B.Id, T.Id); var warn = new QuietFailures();
                    using (var t = new Transaction(d, Title))
                    {
                        t.Start(); t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(warn)); var st = (Stairs)d.GetElement(id); st.ChangeTypeId(ts[a.I("t")].Id); st.DesiredRisersNumber = n; st.ActualTreadDepth = td; int n1 = two ? n / 2 : n; double z0 = B.ProjectElevation, L1 = (n1 - 1) * td;
                        // 梯段线多长算几个踢面跟类型的「以踢面开始/结束」有关，建完数一遍，不对就按差数改线长重建
                        StairsRun Run(XYZ p, XYZ dir, double z)
                        {
                            double len = L1;
                            for (int k = 0; ; k++)
                            {
                                var r = StairsRun.CreateStraightRun(d, id, Line.CreateBound(p.At(z), (p + dir * len).At(z)), StairsRunJustification.Center); int diff = n1 - r.ActualRisersNumber;
                                if (diff == 0 || k == 2) { r.ActualRunWidth = w; return r; }
                                d.Delete(r.Id); d.Regenerate(); len += diff * td;
                            }
                        }
                        XYZ a1 = p0 + s * (w / 2); var r1 = Run(a1, f, z0);
                        if (two)
                        {
                            d.Regenerate(); double zm = r1.TopElevation, zAbs = z0 + zm; XYZ a2 = p0 + f * L1 + s * (w * 1.5 + well);
                            Run(a2, f.Negate(), zAbs); XYZ e = p0 + f * L1;
                            StairsLanding.CreateSketchedLanding(d, id, K.Loop(new[] { e.At(zAbs), (e + f * land).At(zAbs), (e + f * land + s * (2 * w + well)).At(zAbs), (e + s * (2 * w + well)).At(zAbs) }), zm);
                        }
                        if (!a.B("rail")) { d.Regenerate(); foreach (var x in st.GetAssociatedRailings()) d.Delete(x); }
                        if (t.Commit() != TransactionStatus.Committed) throw new KitException(string.Join("；", warn.Errors.Distinct().Take(3)));
                    }
                    es.Commit(new QuietFailures());
                }
                var done = d.GetElement(id) as Stairs ?? throw new KitException("Revit 没有留下楼梯");
                if (!a.B("rail")) c.Tx(Title, () => { foreach (var x in done.GetAssociatedRailings()) d.Delete(x); });
                if (done.ActualRisersNumber != n) fail.Add($"{B.Name}：楼梯已建，但踢面数是 {done.ActualRisersNumber}，应为 {n}，请检查");
                g.Assimilate(); made.Add(id); c.Changed = true;
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { if (g.HasStarted() && !g.HasEnded()) g.RollBack(); fail.Add($"{B.Name}：{ex.Message.Split('\n')[0]}"); }
        }
        c.Select(made); c.Done($"建了 {made.Count} 部楼梯。", fail);
    }
}
