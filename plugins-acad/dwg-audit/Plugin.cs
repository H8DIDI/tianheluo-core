// 天河落 · DWG 规范审图（dwg-audit）：读当前图（模型空间 + 布局里的文字、多行文字、块属性），
// 按规则查防火门编号、踏步尺寸、净高标注、栏杆高度、引用的规范版本；每条问题列出实测值、规范阈值、条文号，双击缩放到那段文字。
// 审图本身只读；只有点「画云线到图上」并确认后才往图层「THL-审图」里加云线（CloudDraw.cs），可撤销、可一键清除。
// 参数（THLRUN dwg-audit?k=v;...）：report=<路径.csv> 无界面直接出报告；再加 cloud=1 同时画云线（批处理 / 自动测试）；clear=1 只清除云线；
// notes=<xlsx> 导出手动批注清单，可加 files=<文件夹> 汇总多张图。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Audit
{
    public class Found
    {
        public Issue Issue;
        public ObjectId Id;
        public string Handle, Space;
        public Point3d Pos;
        public Extents3d? Box;
    }

    public class Plugin
    {
        static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD");
        static readonly string LogFile = Path.Combine(Root, "logs", "dwg-audit.log");
        static readonly string SettingsFile = Path.Combine(Root, "settings", "dwg-audit.txt");
        static void Log(string s) { try { Directory.CreateDirectory(Path.GetDirectoryName(LogFile)); File.AppendAllText(LogFile, $"{DateTime.Now:MM-dd HH:mm:ss} {s}\n"); } catch { } }

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            try
            {
                if (doc == null) return "规范审图：请先打开图纸。";
                if (Args.B(args, "clear", false)) return $"规范审图：清除了 {CloudDraw.Clear(doc)} 个审图标记。";
                var nx = Args.S(args, "notes");
                if (nx.Length > 0)
                {
                    var bad = new List<string>(); List<NoteAt> l; var dir = Args.S(args, "files");
                    if (dir.Length > 0) l = Notes.Collect(Directory.GetFiles(dir, "*.dwg").OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList(), doc, out bad); else using (doc.LockDocument()) l = Notes.Read(doc.Database, Path.GetFileName(doc.Name));
                    XlsxLite.Write(Files.Free(nx), Notes.Sheet(l)); return $"规范审图：导出 {l.Count} 条批注。" + string.Join("；", bad);
                }
                var o = AuditOptions.Load(File.Exists(SettingsFile) ? File.ReadAllText(SettingsFile, Encoding.UTF8) : "");
                var report = Args.S(args, "report");
                if (report.Length == 0)
                {
                    if (Ui.IsConsole) return "规范审图：无界面运行时需要参数 report=<路径.csv>。";
                    var go = Settings(o); if (go == DialogResult.Yes) return "手动批注：" + new Notes(doc).Run(); if (go != DialogResult.OK) return "规范审图：已取消。";
                    try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); File.WriteAllText(SettingsFile, o.Save(), new UTF8Encoding(false)); } catch { }
                }
                List<Found> found;
                int texts;
                using (doc.LockDocument())
                    found = Scan(doc.Database, o, out texts);
                var sum = $"读了 {texts} 段文字：违规 {found.Count(f => f.Issue.Level == Level.Error)} 条，缺信息 {found.Count(f => f.Issue.Level == Level.Data)} 条，提示 {found.Count(f => f.Issue.Level == Level.Hint)} 条。";
                Log(Path.GetFileName(doc.Name) + " " + sum);
                if (report.Length > 0)
                {
                    WriteCsv(report, found, doc);
                    var cl = Args.B(args, "cloud", false) ? "\n" + CloudDraw.Draw(doc, found, true, true, true) : "";
                    return "规范审图：" + sum + "\n报告：" + report + cl;
                }
                if (found.Count == 0)
                {
                    MessageBox.Show(sum + "\n\n没有发现问题。\n\n" + Rules.Disclaimer, "天河落 · 规范审图");
                    return "规范审图：" + sum;
                }
                ShowResults(doc, found, sum);
                return "规范审图：" + sum;
            }
            catch (Exception ex) { Log("出错 " + ex); return "规范审图出错：" + ex.Message; }
        }

        // ---------------------------------------------------------------- 扫描
        static List<Found> Scan(Database db, AuditOptions o, out int texts)
        {
            var res = new List<Found>();
            var all = new List<string>();
            int n = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                foreach (ObjectId btrId in bt)
                {
                    var btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
                    if (!btr.IsLayout) continue;
                    var space = btrId == SymbolUtilityServices.GetBlockModelSpaceId(db) ? "模型" : LayoutName(tr, btr);
                    foreach (ObjectId id in btr)
                    {
                        var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        if (ent == null || CloudDraw.IsOurs(ent) || Draw.TagOf(ent, Notes.App) != null) continue;   // 自己画的审图标记不再审
                        foreach (var (text, pos, ownerId) in TextsOf(tr, ent))
                        {
                            n++;
                            all.Add(text);
                            foreach (var is_ in Rules.Check(text, o))
                                res.Add(new Found { Issue = is_, Id = ownerId, Handle = ent.Handle.ToString(), Space = space, Pos = pos, Box = Box(ent) });
                        }
                    }
                }
                tr.Commit();
            }
            texts = n;
            var dl = Rules.DrawingLevel(all);
            if (dl != null) res.Add(new Found { Issue = dl, Id = ObjectId.Null, Handle = "", Space = "整张图" });
            // 同一位置同一条规则只留一条（块属性和多段文字可能重复）
            return res.GroupBy(f => f.Handle + "|" + f.Issue.Rule + "|" + f.Issue.Measured).Select(g => g.First())
                      .OrderBy(f => (int)f.Issue.Level).ThenBy(f => f.Issue.Rule).ToList();
        }

        static string LayoutName(Transaction tr, BlockTableRecord btr)
        {
            try { return ((Layout)tr.GetObject(btr.LayoutId, OpenMode.ForRead)).LayoutName; } catch { return "布局"; }
        }

        static Extents3d? Box(Entity e) { try { return e.GeometricExtents; } catch { return null; } }

        static IEnumerable<(string, Point3d, ObjectId)> TextsOf(Transaction tr, Entity ent)
        {
            if (ent is DBText t) yield return (t.TextString, t.Position, t.ObjectId);
            else if (ent is MText m)
            {
                string s;
                try { s = m.Text; } catch { s = m.Contents; }
                yield return (s, m.Location, m.ObjectId);
            }
            else if (ent is BlockReference br)
            {
                foreach (ObjectId aid in br.AttributeCollection)
                {
                    var a = tr.GetObject(aid, OpenMode.ForRead) as AttributeReference;
                    if (a != null && !a.Invisible) yield return (a.TextString, a.Position, br.ObjectId);
                }
            }
        }

        // ---------------------------------------------------------------- 输出
        static void WriteCsv(string path, List<Found> found, Document doc)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Rules.Csv(Rules.Disclaimer));
            sb.AppendLine("级别,规则,实测,规范阈值,条文号,说明,图上文字,空间,句柄,X,Y");
            foreach (var f in found)
                sb.AppendLine(string.Join(",", new[] { f.Issue.LevelText, f.Issue.Rule, f.Issue.Measured, f.Issue.Required, f.Issue.Clause, f.Issue.Note, f.Issue.Text, f.Space, f.Handle,
                    f.Id.IsNull ? "" : Args.F(f.Pos.X), f.Id.IsNull ? "" : Args.F(f.Pos.Y) }.Select(Rules.Csv)));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            var js = new StringBuilder("{\"drawing\":" + Rules.JsonStr(Path.GetFileName(doc.Name)) + ",\"disclaimer\":" + Rules.JsonStr(Rules.Disclaimer) + ",\"issues\":[");
            for (int i = 0; i < found.Count; i++)
            {
                var f = found[i];
                if (i > 0) js.Append(',');
                js.Append("{\"level\":" + Rules.JsonStr(f.Issue.LevelText) + ",\"rule\":" + Rules.JsonStr(f.Issue.Rule) + ",\"measured\":" + Rules.JsonStr(f.Issue.Measured) +
                          ",\"required\":" + Rules.JsonStr(f.Issue.Required) + ",\"clause\":" + Rules.JsonStr(f.Issue.Clause) + ",\"note\":" + Rules.JsonStr(f.Issue.Note) +
                          ",\"text\":" + Rules.JsonStr(f.Issue.Text) + ",\"space\":" + Rules.JsonStr(f.Space) + ",\"handle\":" + Rules.JsonStr(f.Handle) +
                          ",\"x\":" + (f.Id.IsNull ? "null" : Args.F(f.Pos.X)) + ",\"y\":" + (f.Id.IsNull ? "null" : Args.F(f.Pos.Y)) + "}");
            }
            js.Append("]}");
            File.WriteAllText(Path.ChangeExtension(path, ".json"), js.ToString(), new UTF8Encoding(false));
        }

        static void Zoom(Document doc, Found f)
        {
            if (f.Id.IsNull) return;
            var ed = doc.Editor;
            using (doc.LockDocument())
            {
                try
                {
                    var lm = LayoutManager.Current;
                    if (f.Space == "模型") { if (lm.CurrentLayout != "Model") lm.CurrentLayout = "Model"; }
                    else if (lm.CurrentLayout != f.Space) lm.CurrentLayout = f.Space;
                }
                catch { }
                var box = f.Box ?? new Extents3d(f.Pos, f.Pos);
                var w = Math.Max(box.MaxPoint.X - box.MinPoint.X, 1.0);
                var h = Math.Max(box.MaxPoint.Y - box.MinPoint.Y, 1.0);
                var size = Math.Max(w, h) * 8;
                using (var view = ed.GetCurrentView())
                {
                    var c = new Point3d((box.MinPoint.X + box.MaxPoint.X) / 2, (box.MinPoint.Y + box.MaxPoint.Y) / 2, 0);
                    // 世界坐标 → 显示坐标（视图没旋转/没有 UCS 时就是原值）
                    var wcs2dcs = Matrix3d.PlaneToWorld(view.ViewDirection).PreMultiplyBy(Matrix3d.Displacement(view.Target - Point3d.Origin))
                                          .PreMultiplyBy(Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target)).Inverse();
                    var cd = c.TransformBy(wcs2dcs);
                    view.CenterPoint = new Point2d(cd.X, cd.Y);
                    view.Height = size;
                    view.Width = size * 1.6;
                    ed.SetCurrentView(view);
                }
                try { ed.SetImpliedSelection(new[] { f.Id }); } catch { }
                try { ed.UpdateScreen(); } catch { }
            }
        }

        static void ShowResults(Document doc, List<Found> found, string sum)
        {
            var f = new Form
            {
                Text = "天河落 · 规范审图：" + Path.GetFileName(doc.Name), StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false,
                Font = new System.Drawing.Font("Microsoft YaHei UI", 9f), AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96f, 96f),
                ClientSize = new Size(1080, 620), MinimizeBox = false,
            };
            var head = new Label { Text = sum + "\n" + Rules.Disclaimer, Left = 12, Top = 8, Width = 1056, Height = 58, ForeColor = Color.FromArgb(146, 64, 14),
                                   Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            f.Controls.Add(head);
            var filter = new ComboBox { Left = 12, Top = 70, Width = 320, DropDownStyle = ComboBoxStyle.DropDownList };
            var groups = found.GroupBy(x => x.Issue.Rule + " · " + x.Issue.LevelText).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).ToList();
            filter.Items.Add($"全部（{found.Count}）");
            foreach (var g in groups) filter.Items.Add($"{g.Key}（{g.Item2}）");
            f.Controls.Add(filter);
            var lv = new ListView { View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, Left = 12, Top = 100, Width = 1056, Height = 466,
                                    Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            foreach (var (t, w) in new[] { ("级别", 56), ("规则", 110), ("实测", 150), ("规范阈值", 130), ("条文号", 220), ("说明", 220), ("图上文字", 160), ("空间", 60) })
                lv.Columns.Add(t, w);
            f.Controls.Add(lv);
            void Fill()
            {
                lv.BeginUpdate();
                lv.Items.Clear();
                var key = filter.SelectedIndex > 0 ? groups[filter.SelectedIndex - 1].Key : null;
                foreach (var x in found)
                {
                    if (key != null && x.Issue.Rule + " · " + x.Issue.LevelText != key) continue;
                    var it = new ListViewItem(new[] { x.Issue.LevelText, x.Issue.Rule, x.Issue.Measured, x.Issue.Required, x.Issue.Clause, x.Issue.Note, x.Issue.Text, x.Space }) { Tag = x };
                    it.ForeColor = x.Issue.Level == Level.Error ? Color.FromArgb(185, 28, 28) : x.Issue.Level == Level.Data ? Color.FromArgb(180, 83, 9) : Color.FromArgb(37, 99, 235);
                    lv.Items.Add(it);
                }
                lv.EndUpdate();
            }
            filter.SelectedIndexChanged += (_, __) => Fill();
            filter.SelectedIndex = 0;
            void Go() { if (lv.SelectedItems.Count > 0) Zoom(doc, (Found)lv.SelectedItems[0].Tag); }
            lv.DoubleClick += (_, __) => Go();
            var bGo = Ui.Btn(f, "缩放到选中行", 12, 578, 130); bGo.Anchor = AnchorStyles.Bottom | AnchorStyles.Left; bGo.Click += (_, __) => Go();
            var bCsv = Ui.Btn(f, "导出 CSV + JSON", 150, 578, 150); bCsv.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            bCsv.Click += (_, __) =>
            {
                using (var d = new SaveFileDialog { Filter = "CSV（Excel 可打开）|*.csv", FileName = Path.GetFileNameWithoutExtension(doc.Name) + $"_规范审图_{DateTime.Now:yyyyMMdd_HHmm}.csv" })
                    if (d.ShowDialog(f) == DialogResult.OK)
                    {
                        WriteCsv(d.FileName, found, doc);
                        try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + d.FileName + "\""); } catch { }
                    }
            };
            var bCloud = Ui.Btn(f, "画云线到图上…", 308, 578, 130); bCloud.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            bCloud.Click += (_, __) =>
            {
                try
                {
                    var rows = lv.Items.Cast<ListViewItem>().Select(i => (Found)i.Tag).ToList();
                    if (!CloudOptions(f, doc, rows, out var note, out var clause, out var plot)) return;
                    var msg = CloudDraw.Draw(doc, rows, note, clause, plot);
                    Log(msg.Replace("\n", " "));
                    MessageBox.Show(f, msg, "天河落 · 规范审图");
                }
                catch (Exception ex) { Log("画云线出错 " + ex); MessageBox.Show(f, "没画成，图没有改动：" + ex.Message, "天河落 · 规范审图"); }
            };
            var bClear = Ui.Btn(f, "清除云线", 446, 578, 100); bClear.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            bClear.Click += (_, __) =>
            {
                try
                {
                    var n = CloudDraw.Clear(doc);
                    try { doc.Editor.UpdateScreen(); } catch { }
                    MessageBox.Show(f, n == 0 ? "图上没有审图云线。" : $"清除了 {n} 个审图标记（云线和旁注），可以按 Ctrl+Z 撤销。", "天河落 · 规范审图");
                }
                catch (Exception ex) { Log("清除云线出错 " + ex); MessageBox.Show(f, "没清除成：" + ex.Message, "天河落 · 规范审图"); }
            };
            var bClose = Ui.Btn(f, "关闭", 968, 578, 100); bClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right; bClose.DialogResult = DialogResult.Cancel;
            f.CancelButton = bClose;
            Autodesk.AutoCAD.ApplicationServices.Application.ShowModelessDialog(f);
        }

        /// <summary>画之前先说清楚要画多少、画在哪，用户确认才画。</summary>
        static bool CloudOptions(Form owner, Document doc, List<Found> rows, out bool note, out bool clause, out bool plot)
        {
            note = clause = plot = false;
            var marks = Cloud.Merge(rows.Select(x => x.Id.IsNull ? "" : x.Handle).ToList());
            if (marks.Count == 0) { MessageBox.Show(owner, "列表里没有能定位到图上的问题。", "天河落 · 规范审图"); return false; }
            var old = CloudDraw.Count(doc.Database);
            var f = Ui.NewForm("画云线到图上", 480, 250);
            Ui.Label(f, $"列表里现在显示 {rows.Count} 条问题，要在图上画 {marks.Count} 处云线（同一段文字的几条问题合成一处）。只想画一部分，先用列表上方的筛选。", 16, 12, 448).Height = 52;
            var cNote = Ui.Check(f, "云线旁边写问题说明（不勾只写编号）", 16, 72, true);
            var cClause = Ui.Check(f, "说明里带条文号", 36, 100, true);
            var cPlot = Ui.Check(f, "云线可以打印出来", 16, 128, true);
            cNote.CheckedChanged += (_, __) => cClause.Enabled = cNote.Checked;
            Ui.Label(f, $"画在图层「{CloudDraw.LayerName}」，不改原来的内容。" + (old > 0 ? "图上已有的审图云线会先换掉。" : ""), 16, 162, 448, SystemColors.GrayText);
            var ok = Ui.Btn(f, "画上去", 262, 208, 96); ok.DialogResult = DialogResult.OK; f.AcceptButton = ok;
            var ca = Ui.Btn(f, "取消", 368, 208, 96); ca.DialogResult = DialogResult.Cancel; f.CancelButton = ca;
            if (f.ShowDialog(owner) != DialogResult.OK) return false;
            note = cNote.Checked; clause = cClause.Checked; plot = cPlot.Checked;
            return true;
        }

        // ---------------------------------------------------------------- 设置
        static DialogResult Settings(AuditOptions o)
        {
            var f = Ui.NewForm("天河落 · 规范审图", 620, 430);
            var tt = new ToolTip();
            Ui.Label(f, "读当前图里的文字、多行文字和块属性，按下面的规则查。审图不改图，查完可以选择把问题画成云线。阈值是常用默认值，请按项目适用的标准核对。", 16, 12, 588, SystemColors.GrayText);
            int y = 56;
            CheckBox C(string t, bool v, string tip) { var c = Ui.Check(f, t, 16, y, v, tip, tt); y += 30; return c; }
            var cDoor = C("防火门编号（FM甲1021 这类）：缺甲/乙/丙级、甲乙级门洞宽小于", o.FireDoor, "编号前两位推算洞口宽，只出提示");
            var tDoor = Ui.Num(f, o.DoorMinMm, 470, y - 27); Ui.Label(f, "mm", 545, y - 27);
            var cStair = C("踏步尺寸（含「踏步」的文字里的 150x280 等）", o.Stair, null);
            var cbProf = new ComboBox { Left = 36, Top = y - 2, Width = 420, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var p in AuditOptions.StairProfiles) cbProf.Items.Add($"{p[0]}（宽≥{p[1]} 高≤{p[2]}）");
            cbProf.SelectedIndex = Math.Max(0, Array.FindIndex(AuditOptions.StairProfiles, p => p[0] == o.StairProfile));
            f.Controls.Add(cbProf); y += 34;
            var cNet = C("净高标注（「净高 2.2」「净高2200」）不小于", o.NetHeight, "管综净高图、剖面说明里的净高文字");
            var tNet = Ui.Num(f, o.NetHeightMinM, 470, y - 27); Ui.Label(f, "m", 545, y - 27);
            var cRail = C("栏杆/护栏高度文字不小于", o.Railing, "临空高度 24m 及以上改 1100");
            var tRail = Ui.Num(f, o.RailingMinMm, 470, y - 27); Ui.Label(f, "mm", 545, y - 27);
            var cCode = C("引用的规范版本是否已被替代（GB 50016-2006、GB 50045-95 等）", o.Codes, null);
            Ui.Label(f, Rules.Disclaimer, 16, y + 6, 588, Color.FromArgb(146, 64, 14)).Height = 60;
            var ok = Ui.Btn(f, "开始审图", 400, 386, 100); ok.DialogResult = DialogResult.OK; f.AcceptButton = ok;
            var ca = Ui.Btn(f, "取消", 506, 386, 98); ca.DialogResult = DialogResult.Cancel;
            var nt = Ui.Btn(f, "手动批注和清单…", 16, 386, 130); nt.DialogResult = DialogResult.Yes;
            var go = Ui.Show(f, "dwg-audit"); if (go != DialogResult.OK) return go;
            o.FireDoor = cDoor.Checked; o.Stair = cStair.Checked; o.NetHeight = cNet.Checked; o.Railing = cRail.Checked; o.Codes = cCode.Checked;
            o.DoorMinMm = Ui.Val(tDoor, 900); o.NetHeightMinM = Ui.Val(tNet, 2.0); o.RailingMinMm = Ui.Val(tRail, 1050);
            o.ApplyProfile(AuditOptions.StairProfiles[Math.Max(0, cbProf.SelectedIndex)][0]);
            return DialogResult.OK;
        }
    }
}
