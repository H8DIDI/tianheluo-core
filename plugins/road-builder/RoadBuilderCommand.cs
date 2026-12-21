using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RoadBuilder
{
    /// <summary>
    /// 道路生成（移植自 road-builder）：
    ///   ① 中心线生成道路（带路口转角、车行道/路缘石/人行道/垫层/标线/路灯行道树，可再次编辑替换）
    ///   ② 闭合轮廓生成道路（外侧自动加非机动车道、路缘石、人行道、垫层）
    ///   ③ 放置道路标线（人行横道 / 禁停网格 / 直行箭头 / 停止线）
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class RoadBuilderCommand : IExternalCommand
    {
        private const double FT = 1.0 / 0.3048;
        private const string Title = "道路生成";
        private IntPtr _owner;

        // ============================== 过滤器 ==============================
        private class CurveFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) { return elem is CurveElement; }
            public bool AllowReference(Reference reference, XYZ position) { return false; }
        }

        private class RoadFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem)
            {
                if (elem == null) return false;
                if (elem is Floor || elem is Wall || elem is DirectShape) return RoadEngine.GidOf(elem) != null;
                return false;
            }
            public bool AllowReference(Reference reference, XYZ position) { return false; }
        }

        // ============================== 入口 ==============================
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                RoadStore.Diag("Execute 进入 stamp=" + Build.Stamp);
                UIDocument uidoc = commandData.Application.ActiveUIDocument;
                if (uidoc == null || uidoc.Document == null)
                {
                    TaskDialog.Show(Title, "没有打开的项目文档。");
                    return Result.Cancelled;
                }
                Document doc = uidoc.Document;
                if (doc.IsFamilyDocument)
                {
                    TaskDialog.Show(Title, "请在项目文件里使用。");
                    return Result.Cancelled;
                }
#if NETFRAMEWORK
                // 天河落补丁：UIApplication.MainWindowHandle 是 2019 才有的，2018 用进程主窗口
                _owner = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
#else
                _owner = commandData.Application.MainWindowHandle;
#endif
                RoadStore.Diag("doc=" + doc.Title + " owner=0x" + _owner.ToInt64().ToString("X") + " activeView=" + (doc.ActiveView != null ? doc.ActiveView.ViewType.ToString() : "null"));

                RoadStore.Diag("创建 ModeWindow ...");
                var mw = new ModeWindow(_owner);
                RoadStore.Diag("ModeWindow 已创建，调用 ShowDialog ...");
                bool? dr = mw.ShowDialog();
                RoadStore.Diag("ShowDialog 返回 " + (dr.HasValue ? dr.Value.ToString() : "null") + " Mode=" + mw.Mode);
                if (dr != true || mw.Mode < 0) return Result.Cancelled;
                if (mw.Mode == 0) return RunCenterline(doc, uidoc);
                if (mw.Mode == 1) return RunOutline(doc, uidoc);
                return RunMarks(doc, uidoc);
            }
            catch (Exception ex)
            {
                message = ex.Message;
                RoadStore.Diag("异常：" + ex);
                try { TaskDialog.Show(Title + " · 失败", ex.GetType().Name + "：" + ex.Message + "\n\n[" + Build.Stamp + "]"); } catch { }
                return Result.Failed;
            }
        }

        // ============================== 选择工具 ==============================
        private static List<CurveElement> PickCurves(Document doc, UIDocument uidoc, string prompt)
        {
            var pre = new List<CurveElement>();
            foreach (ElementId id in uidoc.Selection.GetElementIds())
            {
                var ce = doc.GetElement(id) as CurveElement;
                if (ce != null) pre.Add(ce);
            }
            if (pre.Count > 0)
            {
                uidoc.Selection.SetElementIds(new List<ElementId>());
                return pre;
            }
            try
            {
                IList<Reference> refs = uidoc.Selection.PickObjects(ObjectType.Element, new CurveFilter(), prompt);
                var outp = new List<CurveElement>();
                foreach (var r in refs)
                {
                    var e = doc.GetElement(r.ElementId) as CurveElement;
                    if (e != null) outp.Add(e);
                }
                return outp;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return new List<CurveElement>(); }
            catch (System.OperationCanceledException) { return new List<CurveElement>(); }
        }

        /// <summary>在文档里找与存档中心线几何重合的模型线/详图线（用于替换旧道路时清掉遗留的原始中心线）。</summary>
        private static List<ElementId> FindSourceCurves(Document doc, List<List<double[]>> polylines)
        {
            var outp = new List<ElementId>();
            if (polylines == null || polylines.Count == 0) return outp;
            var segs = new List<KeyValuePair<V2, V2>>();
            foreach (var pl in polylines)
            {
                if (pl == null) continue;
                for (int i = 0; i + 1 < pl.Count; i++)
                    segs.Add(new KeyValuePair<V2, V2>(new V2(pl[i][0], pl[i][1]), new V2(pl[i + 1][0], pl[i + 1][1])));
            }
            if (segs.Count == 0) return outp;
            foreach (var ce in new FilteredElementCollector(doc).OfClass(typeof(CurveElement)).Cast<CurveElement>())
            {
                Curve c = null;
                try { c = ce.GeometryCurve; } catch { }
                if (c == null || !c.IsBound) continue;
                XYZ a = c.GetEndPoint(0), b = c.GetEndPoint(1);
                V2 pa = new V2(a.X / FT, a.Y / FT), pb = new V2(b.X / FT, b.Y / FT);
                foreach (var s in segs)
                {
                    if ((Geo.Dist(pa, s.Key) < 0.05 && Geo.Dist(pb, s.Value) < 0.05) ||
                        (Geo.Dist(pa, s.Value) < 0.05 && Geo.Dist(pb, s.Key) < 0.05))
                    {
                        outp.Add(ce.Id);
                        break;
                    }
                }
            }
            return outp;
        }

        private static List<List<V2>> CurvesToPolylines(List<CurveElement> elems)
        {
            var outp = new List<List<V2>>();
            foreach (var e in elems)
            {
                Curve c = null;
                try { c = e.GeometryCurve; } catch { }
                if (c == null) continue;
                var pts = new List<V2>();
                if (c is Line)
                {
                    XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                    pts.Add(new V2(p0.X / FT, p0.Y / FT));
                    pts.Add(new V2(p1.X / FT, p1.Y / FT));
                }
                else
                {
                    foreach (XYZ p in c.Tessellate())
                        pts.Add(new V2(p.X / FT, p.Y / FT));
                }
                outp.Add(Geo.ThinPolyline(pts, 1.0));
            }
            return outp;
        }

        private static Level WorkLevel(Document doc)
        {
            try
            {
                var v = doc.ActiveView;
                if (v != null && v.GenLevel != null) return v.GenLevel;
            }
            catch { }
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
            return levels.OrderBy(l => Math.Abs(l.Elevation)).FirstOrDefault();
        }

        private FamilySymbol PickSymbol(Document doc, string what)
        {
            var cats = new[]
            {
                BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_Planting,
                BuiltInCategory.OST_Site, BuiltInCategory.OST_Entourage, BuiltInCategory.OST_GenericModel
            };
            var syms = new List<FamilySymbol>();
            foreach (var c in cats)
            {
                foreach (var s in new FilteredElementCollector(doc).OfCategory(c).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>())
                {
                    try
                    {
                        var pt = s.Family.FamilyPlacementType;
                        if (pt != FamilyPlacementType.OneLevelBased && pt != FamilyPlacementType.TwoLevelsBased) continue;
                    }
                    catch { }
                    syms.Add(s);
                }
            }
            if (syms.Count == 0)
            {
                TaskDialog.Show(Title, "项目里没有可用于" + what + "的族（照明设备/植物/场地/常规模型，且不需要主体）。\n先载入族再试；这次跳过" + what + "。");
                return null;
            }
            var win = new SymbolPickWindow(what, syms, _owner);
            if (win.ShowDialog() == true) return win.Selected;
            return null;
        }

        // ============================== ① 中心线生成道路 ==============================
        private Result RunCenterline(Document doc, UIDocument uidoc)
        {
            RoadStoreData st = RoadStore.Load(doc);
            RoadParams p = st.Last != null ? st.Last.Clone() : RoadConst.DefaultParams();
            p.DeleteLines = true;   // 原始中心线默认删除，不留在道路中间
            var polylines = new List<List<V2>>();
            var widths = new List<double> { p.Width };
            string gid = null;
            var srcIds = new List<ElementId>();
            RoadPlan plan = null;

            while (true)
            {
                var dlg = new RoadDialog(polylines, widths.Count > 0 ? widths : new List<double> { p.Width }, p, gid != null, _owner);
                dlg.ShowDialog();
                p = dlg.P ?? p;
                widths = new List<double>(dlg.Widths ?? new List<double>());
                string act = dlg.Action;

                if (act == "pick")
                {
                    var els = PickCurves(doc, uidoc, "选择道路中心线（模型线/详图线，可多选），完成后点左上角「完成」");
                    if (els.Count > 0)
                    {
                        polylines = CurvesToPolylines(els);
                        srcIds = els.Select(e => e.Id).ToList();
                        widths = new List<double>();
                        gid = null;
                    }
                    continue;
                }
                if (act == "existing")
                {
                    Reference r;
                    try { r = uidoc.Selection.PickObject(ObjectType.Element, new RoadFilter(), "点一下之前生成的道路"); }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { continue; }
                    catch (System.OperationCanceledException) { continue; }
                    if (r == null) continue;
                    var e = doc.GetElement(r.ElementId);
                    string g = RoadEngine.GidOf(e);
                    RoadGroup rec = null;
                    if (g == null || st.Groups == null || !st.Groups.TryGetValue(g, out rec) || rec == null)
                    {
                        TaskDialog.Show(Title, "找不到这条道路的生成参数（可能是在别的电脑上生成的）。请重新选择中心线。");
                        continue;
                    }
                    polylines = rec.Polylines.Select(pl => pl.Select(q => new V2(q[0], q[1])).ToList()).ToList();
                    widths = new List<double>(rec.Widths ?? new List<double>());
                    p.CopyFrom(rec.Params);
                    p.DeleteLines = true;
                    gid = g;
                    // 顺手找回上次保留下来的原始中心线（旧版本没删），这次一起清掉
                    srcIds = FindSourceCurves(doc, rec.Polylines);
                    continue;
                }
                if (act != "ok") return Result.Cancelled;

                if (polylines.Count == 0)
                {
                    TaskDialog.Show(Title, "还没有选择中心线。");
                    continue;
                }
                plan = RoadGeo.PlanRoad(polylines, widths, p, 0.05);
                if (plan == null)
                {
                    TaskDialog.Show(Title, "中心线太短或重合，生成不了道路。");
                    continue;
                }
                break;
            }

            Level level = WorkLevel(doc);
            if (level == null)
            {
                TaskDialog.Show(Title, "项目里没有标高。");
                return Result.Failed;
            }

            FamilySymbol lightSym = (p.Lights && plan.Lights.Count > 0) ? PickSymbol(doc, "路灯") : null;
            FamilySymbol treeSym = (p.Trees && plan.Trees.Count > 0) ? PickSymbol(doc, "行道树") : null;

            string newGid = gid ?? Ms();
            int replaced = 0, made = 0, nl = 0, nt = 0, deleted = 0;
            var probs = new List<string>();
            double zMark = level.Elevation + p.Elev * FT;
            double z = zMark + p.CurbH * FT;

            // ① 面层（车行道/人行道/路缘石/垫层）+ 路灯/行道树
            using (var tx = new Transaction(doc, "道路生成"))
            {
                tx.Start();
                if (gid != null) replaced = RoadEngine.DeleteGroup(doc, gid);
                made = RoadEngine.BuildRoad(doc, plan, p, level, newGid, out probs, false);
                if (lightSym != null) nl = RoadEngine.PlaceFamily(doc, lightSym, level, plan.Lights, z, newGid);
                if (treeSym != null) nt = RoadEngine.PlaceFamily(doc, treeSym, level, plan.Trees, z, newGid);
                if (p.DeleteLines && srcIds.Count > 0)
                {
                    var okIds = srcIds.Where(i => doc.GetElement(i) != null).Distinct().ToList();
                    if (okIds.Count > 0)
                    {
                        doc.Delete(okIds);
                        deleted = okIds.Count;
                    }
                }
                tx.Commit();
                if (tx.GetStatus() != TransactionStatus.Committed)
                {
                    RoadStore.Diag("中心线生成主事务未提交：" + tx.GetStatus());
                    TaskDialog.Show(Title, "生成失败：Revit 没有提交这次道路生成（" + tx.GetStatus() + "），模型未改动。");
                    return Result.Failed;
                }
            }

            // ② 标线：全部用 6mm 薄楼板（单独事务，可按类型区分楼板类型）
            if (p.Marks && plan.Marks != null && plan.Marks.Count > 0)
            {
                int markMade = 0;
                var markProbs = new List<string>();
                using (var tx = new Transaction(doc, "道路标线"))
                {
                    tx.Start();
                    var m1 = new Dictionary<string, ElementId>();
                    markMade = RoadEngine.AddMarkFloors(doc, level, plan.Marks, zMark, newGid, m1, markProbs);
                    tx.Commit();
                    if (tx.GetStatus() != TransactionStatus.Committed)
                    {
                        RoadStore.Diag("标线事务未提交：" + tx.GetStatus());
                        markProbs.Add("道路标线：Revit 未提交标线事务，标线没有生成");
                        markMade = 0;
                    }
                }
                made += markMade;
                if (markProbs.Count > 0) probs.AddRange(markProbs);
            }

            st.Groups[newGid] = new RoadGroup
            {
                Polylines = polylines.Select(pl => pl.Select(q => new[] { q.X, q.Y }).ToList()).ToList(),
                Widths = new List<double>(widths),
                Params = p.Clone()
            };
            st.Last = p.Clone();
            RoadStore.Save(doc, st);
            RoadStore.Diag("中心线生成：gid=" + newGid + " 道路=" + plan.StatRoads + " 路口=" + plan.StatJunctions + " 构件=" + made + " 路灯=" + nl + " 树=" + nt);

            var sb = new System.Text.StringBuilder();
            sb.AppendFormat("已生成道路：{0} 条道路、{1} 个路口，写入 {2} 个构件。", plan.StatRoads, plan.StatJunctions, made);
            if (replaced > 0) sb.AppendFormat("\n替换了上次生成的 {0} 个构件。", replaced);
            if (nl > 0 || nt > 0) sb.AppendFormat("\n路灯 {0} 盏、行道树 {1} 棵。", nl, nt);
            if (deleted > 0) sb.AppendFormat("\n已删除 {0} 条原始中心线。", deleted);
            sb.Append("\n以后点「选择已有道路」可以改参数重新生成；Ctrl+Z 可整体撤销。");
            if (probs.Count > 0)
                sb.AppendFormat("\n\n有 {0} 处没生成成功：\n{1}", probs.Count, string.Join("\n", probs.Take(8)));
            TaskDialog.Show(Title, sb.ToString());
            return Result.Succeeded;
        }

        private static string Ms()
        {
            return ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds).ToString();
        }

        // ============================== ② 闭合轮廓生成道路 ==============================
        private class Part
        {
            public string Name;
            public Solid Solid;
        }

        private Result RunOutline(Document doc, UIDocument uidoc)
        {
            var els = PickCurves(doc, uidoc, "选择围成车行道边界的模型线（可以是几圈），完成后点「完成」");
            if (els.Count == 0) return Result.Cancelled;

            var curves = new List<Curve>();
            var srcEls = new List<Element>();
            foreach (var el in els)
            {
                Curve c = null;
                try { c = el.GeometryCurve; } catch { }
                if (c != null && c.IsBound)
                {
                    curves.Add(c);
                    srcEls.Add(el);
                }
            }
            var ends = curves.Select(c =>
            {
                XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                return new KeyValuePair<V2, V2>(new V2(p0.X / FT, p0.Y / FT), new V2(p1.X / FT, p1.Y / FT));
            }).ToList();

            List<List<CurveUse>> closed, opened;
            Geo.OrderCurves(ends, 0.01, out closed, out opened);
            if (closed.Count == 0)
            {
                TaskDialog.Show(Title, "选中的线没有围成闭合轮廓（首尾要接上）。开放线组 " + opened.Count + " 组。");
                return Result.Cancelled;
            }

            RoadStoreData st = RoadStore.Load(doc);
            var o = new OutlineOptions();
            if (st.Outline != null) o.CopyFrom(st.Outline);

            var fields = new List<FieldDef>
            {
                new FieldDef { Key = "h1", Label = "道路主体", Kind = "header" },
                new FieldDef { Key = "t", Label = "厚度", Kind = "num", Min = 0.05, Max = 3, Inc = 0.05 },
                new FieldDef { Key = "h2", Label = "非机动车道（在轮廓外侧）", Kind = "header" },
                new FieldDef { Key = "bike", Label = "生成非机动车道", Kind = "bool" },
                new FieldDef { Key = "bike_w", Label = "宽度", Kind = "num", Min = 0.5, Max = 10, Inc = 0.05 },
                new FieldDef { Key = "bike_t", Label = "厚度", Kind = "num", Min = 0.05, Max = 3, Inc = 0.05 },
                new FieldDef { Key = "sep", Label = "生成分界薄片（宽 20 mm，贴非机动车道一侧）", Kind = "bool" },
                new FieldDef { Key = "sep_h", Label = "薄片高度", Kind = "num", Min = 0.01, Max = 2, Inc = 0.05 },
                new FieldDef { Key = "h3", Label = "路缘石", Kind = "header" },
                new FieldDef { Key = "curb", Label = "生成路缘石", Kind = "bool" },
                new FieldDef { Key = "curb_w", Label = "宽度", Kind = "num", Min = 0.05, Max = 1, Inc = 0.05 },
                new FieldDef { Key = "curb_h", Label = "总高", Kind = "num", Min = 0.1, Max = 2, Inc = 0.05 },
                new FieldDef { Key = "curb_up", Label = "露出路面", Kind = "num", Min = 0, Max = 1, Inc = 0.05 },
                new FieldDef { Key = "h4", Label = "人行道", Kind = "header" },
                new FieldDef { Key = "walk", Label = "生成人行道", Kind = "bool" },
                new FieldDef { Key = "walk_w", Label = "宽度", Kind = "num", Min = 0.5, Max = 20, Inc = 0.05 },
                new FieldDef { Key = "walk_t", Label = "厚度", Kind = "num", Min = 0.05, Max = 3, Inc = 0.05 },
                new FieldDef { Key = "walk_up", Label = "高出路面", Kind = "num", Min = 0, Max = 1, Inc = 0.05 },
                new FieldDef { Key = "h5", Label = "道路垫层", Kind = "header" },
                new FieldDef { Key = "base", Label = "生成道路垫层", Kind = "bool" },
                new FieldDef { Key = "base_t", Label = "主体底面以下厚", Kind = "num", Min = 0.05, Max = 3, Inc = 0.05 },
                new FieldDef { Key = "del", Label = "删除成功生成道路的原始模型线", Kind = "bool" },
            };
            var vals = new Dictionary<string, object>
            {
                { "t", o.T }, { "bike", o.Bike }, { "bike_w", o.BikeW }, { "bike_t", o.BikeT },
                { "sep", o.Sep }, { "sep_h", o.SepH },
                { "curb", o.Curb }, { "curb_w", o.CurbW }, { "curb_h", o.CurbH }, { "curb_up", o.CurbUp },
                { "walk", o.Walk }, { "walk_w", o.WalkW }, { "walk_t", o.WalkT }, { "walk_up", o.WalkUp },
                { "base", o.Base }, { "base_t", o.BaseT }, { "del", o.Del }
            };
            string intro = string.Format("封闭轮廓 {0} 组；开放线组保留 {1} 组。单位：米。\n以闭合轮廓作为车行道边界：非机动车道、路缘石和人行道向外生成。\n注意：此模式不生成标线（中心线/斑马线/停止线/箭头）；要标线请用「中心线生成道路」或「放置道路标线」。",
                closed.Count, opened.Count);
            var win = new FieldsWindow("轮廓线生路 - 构造参数（单位：米）", intro, fields, vals, _owner);
            if (win.ShowDialog() != true || win.Result == null) return Result.Cancelled;
            var r = win.Result;
            o.T = (double)r["t"];
            o.Bike = (bool)r["bike"]; o.BikeW = (double)r["bike_w"]; o.BikeT = (double)r["bike_t"];
            o.Sep = (bool)r["sep"]; o.SepH = (double)r["sep_h"];
            o.Curb = (bool)r["curb"]; o.CurbW = (double)r["curb_w"]; o.CurbH = (double)r["curb_h"]; o.CurbUp = (double)r["curb_up"];
            o.Walk = (bool)r["walk"]; o.WalkW = (double)r["walk_w"]; o.WalkT = (double)r["walk_t"]; o.WalkUp = (double)r["walk_up"];
            o.Base = (bool)r["base"]; o.BaseT = (double)r["base_t"];
            o.Del = (bool)r["del"];

            Level level = WorkLevel(doc);
            if (level == null)
            {
                TaskDialog.Show(Title, "项目里没有标高。");
                return Result.Failed;
            }
            double zPlane = level.Elevation;
            var mats = new Dictionary<string, ElementId>();
            Func<string, ElementId> mat = key => RoadEngine.GetMaterial(doc, key, mats);

            int ok = 0;
            var bad = new List<string>();
            string gid = Ms();
            using (var tx = new Transaction(doc, "轮廓线生路"))
            {
                tx.Start();
                var usedIds = new List<ElementId>();
                for (int gi = 0; gi < closed.Count; gi++)
                {
                    var grp = closed[gi];
                    try
                    {
                        var cl = new CurveLoop();
                        foreach (var cu in grp)
                        {
                            Curve c = curves[cu.Index];
                            if (cu.Reversed) c = c.CreateReversed();
                            double zc = c.GetEndPoint(0).Z;
                            c = c.CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, zPlane - zc)));
                            cl.Append(c);
                        }
                        var probsG = new List<string>();
                        int madeG = 0;
                        string mmCurb = Math.Round(o.CurbW * 1000.0).ToString("0");
                        string mmWalk = Math.Round(o.WalkW * 1000.0).ToString("0");

                        // 车行道 = 楼板
                        var carProf = new List<List<CurveLoop>>
                        {
                            new List<CurveLoop> { RoadEngine.OrientLoop(cl, true) }
                        };
                        madeG += RoadEngine.CreateFloors(doc, level, "道路-车行道", o.T, mat("pave"), carProf, zPlane, gid, probsG);

                        double d = 0.0;
                        if (o.Bike)
                        {
                            double bw = o.BikeW * FT;
                            CurveLoop outer = RoadEngine.OffsetLoop(cl, bw);
                            var prof = new List<CurveLoop>
                            {
                                RoadEngine.OrientLoop(outer, true),
                                RoadEngine.OrientLoop(cl, false)
                            };
                            madeG += RoadEngine.CreateFloors(doc, level, "道路-非机动车道", o.BikeT, mat("bike"),
                                new List<List<CurveLoop>> { prof }, zPlane, gid, probsG);
                            if (o.Sep)
                            {
                                double sepW = 0.02 * FT;   // 20mm 宽分界薄片铺装带
                                CurveLoop sInner = d > 0 ? RoadEngine.OffsetLoop(cl, d) : cl;
                                CurveLoop sOuter = RoadEngine.OffsetLoop(cl, d + sepW);
                                var sepProf = new List<CurveLoop>
                                {
                                    RoadEngine.OrientLoop(sOuter, true),
                                    RoadEngine.OrientLoop(sInner, false)
                                };
                                madeG += RoadEngine.CreateFloors(doc, level, "道路-分界薄片", o.SepH, mat("white"),
                                    new List<List<CurveLoop>> { sepProf }, zPlane + o.SepH * FT, gid, probsG);
                            }
                            d = bw;
                        }
                        if (o.Curb)
                        {
                            double cw = o.CurbW * FT;
                            CurveLoop cInner = d > 0 ? RoadEngine.OffsetLoop(cl, d) : cl;
                            CurveLoop cOuter = RoadEngine.OffsetLoop(cl, d + cw);
                            var curbProf = new List<CurveLoop>
                            {
                                RoadEngine.OrientLoop(cOuter, true),
                                RoadEngine.OrientLoop(cInner, false)
                            };
                            madeG += RoadEngine.CreateFloors(doc, level, "道路-路缘石", o.CurbH, mat("curb"),
                                new List<List<CurveLoop>> { curbProf }, zPlane + o.CurbUp * FT, gid, probsG);
                            d += cw;
                        }
                        if (o.Walk)
                        {
                            double ww = o.WalkW * FT;
                            CurveLoop outer = RoadEngine.OffsetLoop(cl, d + ww);
                            CurveLoop inner = d > 0 ? RoadEngine.OffsetLoop(cl, d) : cl;
                            var prof = new List<CurveLoop>
                            {
                                RoadEngine.OrientLoop(outer, true),
                                RoadEngine.OrientLoop(inner, false)
                            };
                            madeG += RoadEngine.CreateFloors(doc, level, "道路-人行道", o.WalkT, mat("walk"),
                                new List<List<CurveLoop>> { prof }, zPlane + o.WalkUp * FT, gid, probsG);
                            d += ww;
                        }
                        if (o.Base)
                        {
                            CurveLoop outer = d > 0 ? RoadEngine.OffsetLoop(cl, d) : cl;
                            var prof = new List<List<CurveLoop>>
                            {
                                new List<CurveLoop> { RoadEngine.OrientLoop(outer, true) }
                            };
                            madeG += RoadEngine.CreateFloors(doc, level, "道路-垫层", o.BaseT, mat("base"),
                                prof, zPlane - o.T * FT, gid, probsG);
                        }
                        if (probsG.Count > 0)
                            bad.Add("第 " + (gi + 1) + " 组部分没生成：" + string.Join("；", probsG.Take(6).ToArray()));
                        if (madeG > 0) ok++;
                        foreach (var cu in grp) usedIds.Add(srcEls[cu.Index].Id);
                    }
                    catch (Exception ex)
                    {
                        bad.Add("第 " + (gi + 1) + " 组：" + ex.Message);
                    }
                }
                if (o.Del && usedIds.Count > 0)
                {
                    var okIds = usedIds.Where(i => doc.GetElement(i) != null).Distinct().ToList();
                    if (okIds.Count > 0) doc.Delete(okIds);
                }
                tx.Commit();
            }

            st.Outline = o;
            RoadStore.Save(doc, st);
            RoadStore.Diag("轮廓线生路：gid=" + gid + " 成功=" + ok + " 失败=" + bad.Count);

            var msg = string.Format("成功生成 {0} 组道路；失败 {1} 组。\n开放线组保留 {2} 组。", ok, closed.Count - ok, opened.Count);
            if (bad.Count > 0) msg += "\n\n" + string.Join("\n", bad.Take(8));
            TaskDialog.Show(Title, msg);
            return Result.Succeeded;
        }

        // ============================== ③ 放置道路标线 ==============================
        private Result RunMarks(Document doc, UIDocument uidoc)
        {
            View view = doc.ActiveView;
            if (!(view is ViewPlan))
            {
                TaskDialog.Show(Title, "请在平面视图里放标线（要在平面上点两个点）。");
                return Result.Cancelled;
            }
            RoadStoreData st = RoadStore.Load(doc);
            double elev = st.MarkElev;
            int n = 0;
            var mats = new Dictionary<string, ElementId>();

            var tg = new TransactionGroup(doc, "道路标线");
            tg.Start();
            try
            {
                while (true)
                {
                    var dlg = new MarkWindow(elev, n, _owner);
                    if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedOp)) break;
                    elev = dlg.Elevation;
                    st.MarkElev = elev;
                    string op = dlg.SelectedOp;

                    XYZ pa, pb;
                    try
                    {
                        pa = uidoc.Selection.PickPoint("道路标线：第一点");
                        pb = uidoc.Selection.PickPoint("道路标线：第二点");
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { continue; }
                    catch (System.OperationCanceledException) { continue; }

                    Level lv = WorkLevel(doc);
                    if (lv == null)
                    {
                        TaskDialog.Show(Title, "项目里没有标高。");
                        break;
                    }
                    double baseElev = lv.Elevation;
                    double zSurf = baseElev + elev * FT;
                    V2 pA = new V2(pa.X / FT, pa.Y / FT);
                    V2 pB = new V2(pb.X / FT, pb.Y / FT);
                    if (Geo.Dist(pA, pB) < 0.5) continue;

                    var marks = new List<MarkPoly>();
                    Action<string, string, string, Geo.Strip> add = delegate(string color, string kind, string disp, Geo.Strip strip)
                    {
                        var mk = new MarkPoly(color, Geo.StripPolygon(strip.Line, strip.Width, 0.0));
                        mk.Kind = kind;
                        mk.Line = strip.Line;
                        mk.Width = strip.Width;
                        marks.Add(mk);
                    };
                    if (op.StartsWith("人行横道"))
                    {
                        V2 across = Geo.Unit(pB - pA);
                        foreach (var st2 in Geo.ZebraStrips((pA + pB) * 0.5, Geo.Left(across), Geo.Dist(pA, pB) + 0.6, 5.0))
                            add("white", "zebra", "人行横道", st2);
                    }
                    else if (op.StartsWith("禁停"))
                    {
                        foreach (var poly in Geo.BoxJunction(pA, pB))
                        {
                            var st2 = Geo.PolyToStrip(poly);
                            if (st2.HasValue) add("yellow", "grid", "禁停网格", st2.Value);
                        }
                    }
                    else if (op.StartsWith("直行"))
                    {
                        V2 dir = Geo.Unit(pB - pA);
                        var mk = new MarkPoly("white", Geo.ArrowPolygon(pA + dir * 6.0, dir));
                        mk.Kind = "arrow";
                        mk.Width = 0.15;
                        marks.Add(mk);
                    }
                    else
                    {
                        V2 dir = Geo.Unit(pB - pA);
                        V2 mid = (pA + pB) * 0.5;
                        double len = Geo.Dist(pA, pB);
                        add("white", "stop", "停止线",
                            new Geo.Strip(new List<V2> { mid - dir * (len / 2.0), mid + dir * (len / 2.0) }, 0.3));
                    }

                    using (var tx = new Transaction(doc, "道路标线"))
                    {
                        int made = 0;
                        tx.Start();
                        try
                        {
                            var probs = new List<string>();
                            made = RoadEngine.AddMarkFloors(doc, lv, marks, zSurf, "mark", mats, probs);
                            if (made <= 0)
                            {
                                tx.RollBack();
                                TaskDialog.Show(Title, "放置失败：" + (probs.Count > 0 ? string.Join("；", probs.Take(4).ToArray()) : "没有生成任何标线。"));
                                continue;
                            }
                            tx.Commit();
                        }
                        catch (Exception ex)
                        {
                            try { tx.RollBack(); } catch { }
                            TaskDialog.Show(Title, "放置失败：" + ex.Message);
                            continue;
                        }
                        if (tx.GetStatus() == TransactionStatus.Committed && made > 0)
                            n++;
                        else
                            TaskDialog.Show(Title, "放置失败：标线楼板未提交（" + tx.GetStatus() + "）。");
                    }
                }
                if (n > 0) tg.Assimilate();
                else tg.RollBack();
            }
            catch
            {
                try { if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack(); } catch { }
                throw;
            }

            RoadStore.Save(doc, st);
            RoadStore.Diag("道路标线：放置=" + n + " 标高=" + elev);
            if (n > 0) TaskDialog.Show(Title, "已放置 " + n + " 个标线（合成一步，Ctrl+Z 可撤销）。");
            return Result.Succeeded;
        }
    }
}
