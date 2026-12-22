// 天河落 · 图框批量打印：打印。只用临时打印设置，不改图里保存的页面设置。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Thl.Acad.Frames
{
    sealed class PlotJob
    {
        public List<Frame> Frames;
        public string Device, Ctb = "", PaperOverride = "";     // PaperOverride 不为空：统一缩放到这个图幅
        public StampSet Stamp = new StampSet(); public List<FrameText> Texts;   // 水印和签名
        public string PdfPath;                                    // 合成一个
        public List<string> PdfPaths;                             // 每张一个
    }

    static class Plotter
    {
        public static List<string> Devices()
        {
            var l = PlotSettingsValidator.Current.GetPlotDeviceList().Cast<string>().Where(d => !d.Equals("None", StringComparison.OrdinalIgnoreCase) && d != "无").ToList();
            return l.OrderBy(d => d.Equals("DWG To PDF.pc3", StringComparison.OrdinalIgnoreCase) ? 0 : IsPdf(d) ? 1 : 2).ToList();
        }

        public static List<string> Styles() => PlotSettingsValidator.Current.GetPlotStyleSheetList().Cast<string>().OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();

        public static bool IsPdf(string device) => (device ?? "").IndexOf("pdf", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>打印。返回每张的结果说明；warn 收集「没有这个图幅，缩放到 A1」之类的提醒。</summary>
        public static int Run(Document doc, PlotJob job, List<string> warn, out bool cancelled)
        {
            cancelled = false;
            if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting) throw new InvalidOperationException("AutoCAD 正在打印别的东西，请稍后再试。");
            var bgp = AcApp.GetSystemVariable("BACKGROUNDPLOT");
            var lm = LayoutManager.Current;
            var prev = lm.CurrentLayout;
            bool toFile = IsPdf(job.Device);
            int done = 0;
            ViewTableRecord modelView = null;
            try
            {
                AcApp.SetSystemVariable("BACKGROUNDPLOT", 0);
                using (doc.LockDocument())
                {
                    // 模型空间的打印窗口按「当前视图」的坐标算：先转成俯视、不旋转，打完再还原
                    if (job.Frames.Any(f => f.Space.Length == 0))
                    {
                        lm.CurrentLayout = "Model";
                        modelView = doc.Editor.GetCurrentView();
                        using (var v = doc.Editor.GetCurrentView())
                        {
                            var f = job.Frames.First(x => x.Space.Length == 0);
                            v.PerspectiveEnabled = false; v.Target = Point3d.Origin; v.ViewDirection = Vector3d.ZAxis; v.ViewTwist = 0;
                            v.CenterPoint = new Point2d((f.X0 + f.X1) / 2, (f.Y0 + f.Y1) / 2); v.Height = f.H; v.Width = f.W;
                            doc.Editor.SetCurrentView(v);
                        }
                    }
                    if (toFile && job.PdfPaths != null)
                    {
                        for (int i = 0; i < job.Frames.Count && !cancelled; i++)
                            done += Batch(doc, job, new List<Frame> { job.Frames[i] }, job.PdfPaths[i], i, job.Frames.Count, warn, ref cancelled);
                    }
                    else done = Batch(doc, job, job.Frames, toFile ? job.PdfPath : null, 0, job.Frames.Count, warn, ref cancelled);
                }
            }
            finally
            {
                try { AcApp.SetSystemVariable("BACKGROUNDPLOT", bgp); } catch { }
                try
                {
                    if (modelView != null) { lm.CurrentLayout = "Model"; using (doc.LockDocument()) doc.Editor.SetCurrentView(modelView); modelView.Dispose(); }
                    lm.CurrentLayout = prev;
                }
                catch { }
            }
            return done;
        }

        static int Batch(Document doc, PlotJob job, List<Frame> frames, string file, int offset, int total, List<string> warn, ref bool cancelled)
        {
            int done = 0;
            if (file != null) Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var pe = PlotFactory.CreatePublishEngine())
            {
                var dlg = Ui.IsConsole ? null : new PlotProgressDialog(false, frames.Count, true);
                try
                {
                    if (dlg != null)
                    {
                        dlg.set_PlotMsgString(PlotMessageIndex.DialogTitle, "天河落 · 图框批量打印");
                        dlg.set_PlotMsgString(PlotMessageIndex.CancelJobButtonMessage, "停止");
                        dlg.set_PlotMsgString(PlotMessageIndex.CancelSheetButtonMessage, "跳过本张");
                        dlg.set_PlotMsgString(PlotMessageIndex.SheetSetProgressCaption, "全部");
                        dlg.set_PlotMsgString(PlotMessageIndex.SheetProgressCaption, "本张");
                        dlg.LowerPlotProgressRange = 0; dlg.UpperPlotProgressRange = 100; dlg.PlotProgressPos = 0;
                        dlg.OnBeginPlot(); dlg.IsVisible = true;
                    }
                    pe.BeginPlot(dlg, null);
                    bool open = false;
                    for (int i = 0; i < frames.Count; i++)
                    {
                        var f = frames[i];
                        LayoutManager.Current.CurrentLayout = f.Space.Length == 0 ? "Model" : f.Space;
                        using (var tr = doc.Database.TransactionManager.StartTransaction())
                        {
                            var lo = (Layout)tr.GetObject(LayoutManager.Current.GetLayoutId(LayoutManager.Current.CurrentLayout), OpenMode.ForRead);
                            var info = new PlotInfo { Layout = lo.ObjectId, OverrideSettings = Settings(lo, f, job, warn) };
                            new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled }.Validate(info);
                            if (!open) { pe.BeginDocument(info, Path.GetFileName(doc.Name), null, 1, file != null, file); open = true; }
                            if (dlg != null)
                            {
                                dlg.set_PlotMsgString(PlotMessageIndex.Status, $"第 {offset + i + 1}/{total} 张：{f.Number} {f.Title}");
                                dlg.OnBeginSheet(); dlg.LowerSheetProgressRange = 0; dlg.UpperSheetProgressRange = 100; dlg.SheetProgressPos = 0;
                            }
                            // 点了停止：这一张作为最后一页收尾，已打的页保留
                            if (dlg != null && dlg.IsPlotCancelled) cancelled = true;
                            var last = cancelled || i == frames.Count - 1;
                            pe.BeginPage(new PlotPageInfo(), info, last, null);
                            pe.BeginGenerateGraphics(null);
                            pe.EndGenerateGraphics(null);
                            pe.EndPage(null);
                            if (dlg != null) { dlg.SheetProgressPos = 100; dlg.OnEndSheet(); dlg.PlotProgressPos = 100 * (i + 1) / frames.Count; }
                            tr.Commit();
                        }
                        done++;
                        if (cancelled) break;
                    }
                    if (open) pe.EndDocument(null);
                    if (dlg != null) { dlg.PlotProgressPos = 100; dlg.OnEndPlot(); }
                    pe.EndPlot(null);
                }
                finally { dlg?.Dispose(); }
            }
            return done;
        }

        static PlotSettings Settings(Layout lo, Frame f, PlotJob job, List<string> warn)
        {
            var ps = new PlotSettings(lo.ModelType);
            ps.CopyFrom(lo);
            var psv = PlotSettingsValidator.Current;
            var name = f.Number.Length + f.Title.Length > 0 ? (f.Number + " " + f.Title).Trim() : $"{f.SpaceText}里的图框";
            psv.SetPlotConfigurationName(ps, job.Device, null);
            psv.RefreshLists(ps);
            var media = psv.GetCanonicalMediaNameList(ps).Cast<string>().ToList();
            var local = media.Select(m => { try { return psv.GetLocaleMediaName(ps, m); } catch { return m; } }).ToList();
            bool land = f.W >= f.H;
            // 目标图幅：统一缩放 > 图框自己的 > 不认识的按 A3
            var want = job.PaperOverride.Length > 0 ? job.PaperOverride : f.Paper.Length > 0 ? f.Paper : "A3";
            int Find(string paper, out bool fb)
            {
                fb = false;
                var p = FrameRules.Papers.FirstOrDefault(x => x.Name == paper);
                if (p == null) return -1;
                var i = FrameRules.FindMedia(media, land ? p.L : p.S, land ? p.S : p.L, out fb);
                return i >= 0 ? i : FrameRules.FindMediaByName(local, paper);
            }
            int k = Find(want, out var full);
            bool exact = job.PaperOverride.Length == 0 && f.Paper.Length > 0 && f.StdScale;
            if (k < 0 && want.Length > 2)
            {
                k = Find(want.Substring(0, 2), out full); exact = false;
                if (k >= 0) warn.Add($"{name}：「{job.Device}」没有 {want} 这个纸张，缩放到 {want.Substring(0, 2)} 打印了。");
            }
            if (k < 0) throw new InvalidOperationException($"「{job.Device}」里没有 {want} 纸（{name}）。换一台打印机，或在「纸张」里统一选一个有的图幅。");
            if (f.Paper.Length == 0 && job.PaperOverride.Length == 0) warn.Add($"{name}：不是标准图幅，缩放到 A3 打印了。");
            psv.SetPlotConfigurationName(ps, job.Device, media[k]);
            psv.SetPlotPaperUnits(ps, PlotPaperUnit.Millimeters);
            // 先给窗口再设成「窗口」类型，反过来会报错
            psv.SetPlotWindowArea(ps, new Extents2d(f.X0, f.Y0, f.X1, f.Y1));
            psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
            // 纸张本身的方向和图框不一致就转 90 度
            var size = ps.PlotPaperSize;
            psv.SetPlotRotation(ps, (size.X >= size.Y) == land ? PlotRotation.Degrees000 : PlotRotation.Degrees090);
            if (exact && full) { psv.SetUseStandardScale(ps, false); psv.SetCustomPrintScale(ps, new CustomScale(1, f.Scale)); }
            else { psv.SetUseStandardScale(ps, true); psv.SetStdScaleType(ps, StdScaleType.ScaleToFit); }
            psv.SetPlotCentered(ps, true);
            if (job.Ctb.Length > 0)
                try { psv.SetCurrentStyleSheet(ps, job.Ctb); }
                catch { var w = $"打印样式「{job.Ctb}」用不了（图纸是另一种样式类型），按图里原来的样式打印。"; if (!warn.Contains(w)) warn.Add(w); }
            ps.PrintLineweights = true;
            ps.PlotTransparency = true;
            return ps;
        }
    }
}
