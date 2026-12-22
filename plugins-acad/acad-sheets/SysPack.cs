// 系统平面图报审（一个表单走完）：报审图框里已经套好底图（外部参照）、视口排好的那份图。
//   1. 换系统：外部参照换成另一个系统从 Revit 导出的 DWG（共享坐标一致，不用重新对位）；白纸上看不清的浅色（黄色等）图层在本图里加深
//   2. 统一比例：每个视口位置、大小、中心不动，只把比例统一（详图 1:400，总图取标准比例）；关键图更新
//   3. 图例：Revit 导出的图例 DWG 取最左一栏，放进视口和图签栏之间
//   4. 图签：图号 / 图名 / 张号 / 版本 / 修订表（满了往上挤，挤掉的早期版本记到「修订历史」CSV）/ 出图日期章
//   5. 报审包：目录 Excel + 报审表 + 图纸 → 一个 PDF（目录里早期版本日期从修订历史补）
// 表单和无头参数（syspack=1;…）共用同一个后台 SysPack.Run。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Font = System.Drawing.Font;
using Color = System.Drawing.Color;
using Application = System.Windows.Forms.Application;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace Thl.Acad.Sheets
{
    sealed class SysSheet { public bool On = true; public string Layout = "", Number = "", Title = "", CurRev = "", NewRev = ""; }

    sealed class SysOpts
    {
        public string SysDwg = "", LegendDwg = "";
        public int Scale = 400;
        public string Moves = "";
        public string SubNo = "", ListTitle = "", Trade = "", RevNo = "", Date = DateTime.Today.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
        public string Desc = "RE-ISSUED FOR APPROVAL", FirstDesc = "ISSUED FOR APPROVAL", By = "";
        public string ListTpl = "", FormPdf = "", OutPdf = "", HistCsv = "";
        public string AlignRef = "";   // 定位线对不上时，照抄这张图里底图的位置（另一份已经套好底图的报审图框）
        public bool DoScale = true, DoLegend = true, DoTitles = true, DoPackage = true, Darken = true;
        public bool Tidy = true;   // 系统 DWG 先出图美化（Revit 原图 → 「原名_出图.dwg」，比原图新就直接用）
        public List<SysSheet> Sheets = new List<SysSheet>();
    }

    static class SysPack
    {
        public const string UnderlayLayer = "THL-底图";

        /// <summary>当前图里套的底图外部参照（THL-底图 图层上的，没有就取第一个外参）。</summary>
        public static (ObjectId btr, string path) Underlay(Database db)
        {
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                (ObjectId, string) first = (ObjectId.Null, "");
                foreach (ObjectId id in ms)
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is BlockReference br)) continue;
                    var b = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                    if (!b.IsFromExternalReference) continue;
                    if (br.Layer == UnderlayLayer) return (b.ObjectId, b.PathName);
                    if (first.Item1.IsNull) first = (b.ObjectId, b.PathName);
                }
                return first;
            }
        }

        /// <summary>读当前图每张布局的图号 / 图名 / 版本（表单的初始内容）。</summary>
        public static List<SysSheet> ReadSheets(Document doc, Action<string> log) => ReadSheets(doc.Database, log);

        public static List<SysSheet> ReadSheets(Database db, Action<string> log)
        {
            var rows = ExcelSync.Scan(db, FrameTemplate.All(), log).Where(r => r.Layout.Length > 0).ToList();
            var list = new List<SysSheet>();
            foreach (var r in rows)
            {
                string V(string k) => r.Values.TryGetValue(k, out var v) ? (v ?? "").Replace("\n", " ").Trim() : "";
                list.Add(new SysSheet { Layout = r.Layout, Number = V("图号"), Title = V("图名"), CurRev = V("版本"), NewRev = V("版本") });
            }
            // 按布局选项卡顺序；第一张（总图，没有关键图）默认不出
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                var order = Sheets.Entries(ld).Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead)).Where(l => !l.ModelType).ToDictionary(l => l.LayoutName, l => l.TabOrder);
                list = list.OrderBy(s => order.TryGetValue(s.Layout, out var t) ? t : 999).ToList();
                foreach (var s in list)
                {
                    var lo = (Layout)tr.GetObject(ld.GetAt(s.Layout), OpenMode.ForRead);
                    var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead);
                    int vps = ps.Cast<ObjectId>().Count(i => i.ObjectClass.DxfName == "VIEWPORT");
                    s.On = vps >= 3;   // 图纸空间总视口 + 主视口 + 关键图
                }
                tr.Commit();
            }
            return list;
        }

        public static string HistoryPath(Database db) => string.IsNullOrEmpty(db.Filename) ? "" : Path.Combine(Path.GetDirectoryName(db.Filename), Path.GetFileNameWithoutExtension(db.Filename) + ".修订历史.csv");

        public static string Run(Document doc, SysOpts o, Action<string> log)
        {
            var db = doc.Database;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var err = Check(doc, o, out var warn);
            foreach (var w in warn) log("提示：" + w);
            if (err.Count > 0) return "没开始，先处理这些：\n- " + string.Join("\n- ", err);
            // 1. 出图美化 + 换底图（图框里还没底图就按「定位」线自动套入）
            if (o.SysDwg.Length > 0)
            {
                if (o.Tidy) o.SysDwg = TidyCopy(o.SysDwg, log);
                var (btr, cur) = Underlay(db);
                if (btr.IsNull)
                {
                    log("图框里还没有底图：按「定位」线自动对位套入…");
                    var r = new global::Thl.Acad.Underlay.Plugin().Execute(doc, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["mode"] = "attach", ["file"] = o.SysDwg, ["align"] = "dingwei" });
                    (btr, cur) = Underlay(db);
                    if (btr.IsNull && o.AlignRef.Length > 0 && File.Exists(o.AlignRef))
                    {
                        log(r.Split('\n')[0]);
                        log($"定位线对不上：照抄 {Path.GetFileName(o.AlignRef)} 里底图的位置（同一套共享坐标导出的系统图，位置一样）…");
                        r = new global::Thl.Acad.Underlay.Plugin().Execute(doc, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["mode"] = "attach", ["file"] = o.SysDwg, ["align"] = "like", ["like"] = o.AlignRef });
                        (btr, cur) = Underlay(db);
                    }
                    if (btr.IsNull) return r + "\n→ 可以先用「天河落 → 套图」两点对位套一次（只要做一次），以后换系统在这里换就行；批量报审里也可以在「对位参照」填一份已经套好底图的报审图框。";
                    log(r.Split('\n')[0]);
                }
                using (doc.LockDocument())
                {
                    if (!string.Equals(Path.GetFullPath(o.SysDwg), Resolve(db, cur), StringComparison.OrdinalIgnoreCase))
                    {
                        using (var tr = db.TransactionManager.StartTransaction())
                        {
                            var b = (BlockTableRecord)tr.GetObject(btr, OpenMode.ForWrite);
                            b.PathName = o.SysDwg;
                            tr.Commit();
                        }
                        log($"底图换成：{Path.GetFileName(o.SysDwg)}");
                    }
                    db.ReloadXrefs(new ObjectIdCollection { btr });
                    if (o.Darken) log(DarkenXrefLayers(db, btr));
                }
            }
            // 2. 统一比例
            if (o.DoScale) log(Relayout.Keep(doc, new Relayout.Opts { Scale = o.Scale, Moves = Relayout.Opts.ParseMoves(o.Moves) }, log));
            // 3. 图例
            if (o.DoLegend && o.LegendDwg.Length > 0) log(Relayout.Legend(doc, o.LegendDwg, new Extents2d(969, 48, 1031, 736), log));
            // 4. 图签
            var hist = o.HistCsv.Length > 0 ? o.HistCsv : HistoryPath(db);
            if (o.DoTitles) log(WriteTitles(doc, o, hist, log));
            // 5. 报审包
            if (o.DoPackage)
            {
                var po = new PackageOpts
                {
                    ListTemplate = o.ListTpl, FormPdf = o.FormPdf, OutPdf = o.OutPdf, Title = o.ListTitle, Trade = o.Trade, SubmissionNo = o.SubNo, RevNo = o.RevNo,
                    HistCsv = hist, Layouts = o.Sheets.Where(s => s.On).Select(s => s.Layout).ToList(),
                };
                log(Package.Build(doc, po, log));
            }
            return $"系统报审完成（{sw.Elapsed.TotalSeconds:0} 秒）";
        }

        /// <summary>开始前体检：返回挡路的问题（大白话），warn 是不挡路的提示。</summary>
        public static List<string> Check(Document doc, SysOpts o, out List<string> warn) => Check(doc.Database, o, out warn);

        /// <summary>同上，直接查数据库（批量报审预检：后台读模板图框）。</summary>
        public static List<string> Check(Database db, SysOpts o, out List<string> warn)
        {
            var err = new List<string>(); warn = new List<string>();
            if (!File.Exists(db.Filename)) err.Add("这张图还没保存过：先 Ctrl+S 存到一个文件夹（修订历史、输出 PDF 默认都放在它旁边）。");
            var (btr, _) = Underlay(db);
            if (o.SysDwg.Length == 0 && btr.IsNull) err.Add("还没选「系统底图 DWG」（Revit 导出的这个系统的平面图）。");
            else if (o.SysDwg.Length > 0 && !File.Exists(o.SysDwg)) err.Add("系统底图 DWG 找不到：" + o.SysDwg);
            if (o.DoLegend && o.LegendDwg.Length > 0 && !File.Exists(o.LegendDwg)) { warn.Add("图例 DWG 找不到，这次不放图例：" + o.LegendDwg); o.DoLegend = false; }
            var on = o.Sheets.Where(s => s.On).ToList();
            if (on.Count == 0) err.Add("图纸表里一张都没勾（「出」那一列）。");
            if ((o.DoTitles || o.DoPackage) && !ExcelSync.Scan(db, FrameTemplate.All(), null).Any(r => r.Layout.Length > 0))
                err.Add("没认出图签（图号、图名那些格子）：先在「图集管理」里用「学习图框」教一次这个图框。");
            if (o.DoTitles)
            {
                if (!TryDate(o.Date, out _)) err.Add($"出图日期「{o.Date}」看不懂，写成 01-Dec-2026 这样。");
                var dup = on.Where(s => s.Number.Trim().Length > 0).GroupBy(s => s.Number.Trim()).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                if (dup.Count > 0) err.Add("图号重复：" + string.Join("、", dup));
                var noNum = on.Where(s => s.Number.Trim().Length == 0).Select(s => s.Layout).ToList();
                if (noNum.Count > 0) warn.Add($"布局 {string.Join("、", noNum)} 没填图号（可点「按报审编号编图号」）。");
                var noRev = on.Where(s => string.IsNullOrWhiteSpace(s.NewRev)).Select(s => s.Layout).ToList();
                if (noRev.Count > 0) warn.Add($"布局 {string.Join("、", noRev)} 没填新版本：这几张的版本和修订表不改。");
                else if (on.Count > 0 && on.All(s => s.NewRev.Trim() == s.CurRev.Trim())) warn.Add("新版本和当前版本都一样：修订表不会加新行（要升版就点「版本全部 +1」）。");
            }
            if (o.DoPackage)
            {
                if (o.SubNo.Length == 0) err.Add("「报审编号」没填（目录和 PDF 文件名要用）。");
                if (o.OutPdf.Length == 0) err.Add("「输出 PDF」没填。");
                else
                {
                    if (Locked(o.OutPdf)) err.Add("输出 PDF 正在被别的程序打开（PDF 阅读器？），先关掉：" + o.OutPdf);
                    var xl = Path.ChangeExtension(o.OutPdf, Path.GetExtension(o.ListTpl.Length > 0 ? o.ListTpl : ".xlsx"));
                    if (Locked(xl)) err.Add("目录 Excel 正在被打开，先关掉：" + xl);
                }
                if (o.ListTpl.Length == 0) warn.Add("没选目录 Excel：报审包不带目录页。");
                else if (!File.Exists(o.ListTpl)) err.Add("目录 Excel 模板找不到：" + o.ListTpl);
                else if (Type.GetTypeFromProgID("Excel.Application") == null) err.Add("这台电脑没装 Excel，做不了目录页：把「目录 Excel」清空，就只出报审表 + 图纸。");
                if (o.FormPdf.Length == 0) warn.Add("没选报审表 PDF：报审包不带报审表。");
                else if (!File.Exists(o.FormPdf)) err.Add("报审表 PDF 找不到：" + o.FormPdf);
            }
            return err;
        }

        static bool Locked(string f)
        {
            if (!File.Exists(f)) return false;
            try { using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; }
            catch (IOException) { return true; }
            catch { return false; }
        }

        public static bool TryDate(string s, out DateTime d)
        {
            foreach (var f in new[] { "dd-MMM-yyyy", "d-MMM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" })
                if (DateTime.TryParseExact((s ?? "").Trim(), f, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return true;
            d = default; return false;
        }

        /// <summary>系统 DWG 出图美化成「原名_出图.dwg」（已有且比原图新就直接用；本来就是 _出图 的不再处理）。</summary>
        static string TidyCopy(string src, Action<string> log)
        {
            var name = Path.GetFileNameWithoutExtension(src);
            if (name.EndsWith("_出图", StringComparison.OrdinalIgnoreCase)) return src;
            var dst = Path.Combine(Path.GetDirectoryName(src), name + "_出图.dwg");
            if (File.Exists(dst) && File.GetLastWriteTimeUtc(dst) > File.GetLastWriteTimeUtc(src)) { log($"出图美化：用已有的 {Path.GetFileName(dst)}（比原图新）"); return dst; }
            log($"出图美化：{Path.GetFileName(src)} …（大图要一两分钟）");
            try
            {
                using (var side = new SideDb(src, true))
                {
                    var r = global::Thl.Acad.Tidy.Tidy.Run(side.Db, global::Thl.Acad.Tidy.TidyOptions.Load(null), null);
                    side.Db.SaveAs(dst, DwgVersion.Current);
                    foreach (var line in r.Split('\n').Where(x => x.Trim().Length > 0).Take(8)) log("  " + line.Trim());
                }
                log("  → " + Path.GetFileName(dst));
                return dst;
            }
            catch (Exception ex)
            {
                if (File.Exists(dst)) { log($"出图美化没成功（{ex.Message}），用旧的 {Path.GetFileName(dst)}"); return dst; }
                log($"出图美化没成功（{ex.Message}），直接用原图");
                return src;
            }
        }

        static string Resolve(Database db, string p)
        {
            try { return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(Path.GetDirectoryName(db.Filename) ?? "", p)); } catch { return p; }
        }

        /// <summary>外参图层里白纸上看不清的颜色（亮度高的黄、浅青等）在本图里改深一档（VISRETAIN 保留，不动外参原文件）。</summary>
        static string DarkenXrefLayers(Database db, ObjectId xrefBtr)
        {
            int n = 0;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var xname = ((BlockTableRecord)tr.GetObject(xrefBtr, OpenMode.ForRead)).Name + "|";
                var tbl = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId id in tbl)
                {
                    var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    if (!l.Name.StartsWith(xname, StringComparison.OrdinalIgnoreCase)) continue;
                    var c = l.Color; System.Drawing.Color rgb;
                    if (c.IsByAci) { if (c.ColorIndex == 7 || c.ColorIndex == 0 || c.ColorIndex > 249) continue; rgb = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, c.ColorIndex).ColorValue; }
                    else if (c.IsByColor) rgb = c.ColorValue; else continue;
                    // 白纸上的对比度：相对亮度高于 0.6 且不是灰色
                    double L = (0.2126 * rgb.R + 0.7152 * rgb.G + 0.0722 * rgb.B) / 255.0;
                    int mx = Math.Max(rgb.R, Math.Max(rgb.G, rgb.B)), mn = Math.Min(rgb.R, Math.Min(rgb.G, rgb.B));
                    if (L < 0.6 || mx - mn < 40) continue;
                    double k = 0.6 / L * 0.85;
                    l.UpgradeOpen();
                    l.Color = Autodesk.AutoCAD.Colors.Color.FromRgb((byte)(rgb.R * k), (byte)(rgb.G * k), (byte)(rgb.B * k));
                    n++;
                }
                db.Visretain = true;
                tr.Commit();
            }
            return n > 0 ? $"底图里 {n} 个浅色图层（黄色等）在本图里加深显示" : "底图没有白纸上看不清的浅色图层";
        }

        static string Fmt(string date, string fmt)
        {
            foreach (var f in new[] { "dd-MMM-yyyy", "d-MMM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" })
                if (DateTime.TryParseExact(date, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d.ToString(fmt, CultureInfo.InvariantCulture);
            return date;
        }

        /// <summary>写图签：图号、图名、张号、版本、修订表（新版本加一行，满了往上挤，挤掉的写进修订历史 CSV）、出图日期章。</summary>
        public static string WriteTitles(Document doc, SysOpts o, string histCsv, Action<string> log)
        {
            var rows = ExcelSync.Scan(doc, FrameTemplate.All(), null).Where(r => r.Layout.Length > 0).ToList();
            var on = o.Sheets.Where(s => s.On).ToList();
            var ch = new List<ExcelSync.Change>();
            var histLines = new List<string>();
            for (int i = 0; i < on.Count; i++)
            {
                var s = on[i];
                var r = rows.FirstOrDefault(x => x.Layout == s.Layout); if (r == null) continue;
                string V(string k) => r.Values.TryGetValue(k, out var v) ? (v ?? "").Trim() : null;
                bool Can(string k) => r.Targets.ContainsKey(k) || r.Empty.ContainsKey(k);
                void Set(string k, string nv) { var ov = V(k); if (ov != null && Can(k) && ov.Replace("\n", " ") != (nv ?? "")) ch.Add(new ExcelSync.Change { Row = r, Field = k, Old = ov, New = nv ?? "" }); }
                Set("图号", s.Number); Set("图名", s.Title);
                Set("张号", $"{i + 1:00} OF {on.Count:00}");
                Set("日期3", Fmt(o.Date, "dd")); Set("日期3-2", Fmt(o.Date, "MMM")); Set("日期3-3", Fmt(o.Date, "yyyy"));
                if (string.IsNullOrWhiteSpace(s.NewRev)) continue;
                Set("版本", s.NewRev);
                // 修订表：现有行（版次不空）按顺序，新版本不在就加；满了挤掉最早的
                int cap = 0; while (V($"修订{cap + 1}-版次") != null) cap++;
                if (cap == 0) continue;
                var revs = new List<string[]>();
                for (int k = 1; k <= cap; k++) if (V($"修订{k}-版次").Length > 0) revs.Add(new[] { V($"修订{k}-版次"), V($"修订{k}-说明"), V($"修订{k}-日期"), V($"修订{k}-修订人") });
                if (!revs.Any(x => x[0] == s.NewRev.Trim()))
                    revs.Add(new[] { s.NewRev.Trim(), revs.Count == 0 ? o.FirstDesc : o.Desc, Fmt(o.Date, "dd-MMM-yyyy"), o.By.Length > 0 ? o.By : (revs.LastOrDefault()?[3] ?? "") });
                while (revs.Count > cap) { var d = revs[0]; histLines.Add($"{s.Number},{d[0]},{d[2]}"); revs.RemoveAt(0); }
                for (int k = 1; k <= cap; k++)
                {
                    var row = k <= revs.Count ? revs[k - 1] : new[] { "", "", "", "" };
                    Set($"修订{k}-版次", row[0]); Set($"修订{k}-说明", row[1]); Set($"修订{k}-日期", row[2]); Set($"修订{k}-修订人", row[3]);
                }
            }
            if (histLines.Count > 0 && histCsv.Length > 0)
            {
                var old = File.Exists(histCsv) ? File.ReadAllLines(histCsv).ToList() : new List<string>();
                foreach (var h in histLines) if (!old.Contains(h)) old.Add(h);
                File.WriteAllLines(histCsv, old);
                log?.Invoke($"修订表放不下的 {histLines.Count} 个早期版本记到：{Path.GetFileName(histCsv)}（目录 Excel 会用到）");
            }
            if (ch.Count == 0) return "图签：没有要改的";
            return ExcelSync.Apply(doc, ch, log);
        }
    }

    /// <summary>「系统报审」表单。</summary>
    sealed class SysPackForm : Form
    {
        readonly Document _doc;
        readonly Dictionary<string, string> _st;
        readonly DataGridView _g = new DataGridView
        {
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
            SelectionMode = DataGridViewSelectionMode.CellSelect, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
        };
        readonly TextBox _log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.White };
        readonly ToolTip _tt = new ToolTip();
        readonly Dictionary<string, TextBox> _tb = new Dictionary<string, TextBox>();
        readonly CheckBox _cScale, _cLegend, _cTitles, _cPack, _cTidy, _cSave;
        string FKey => Path.GetFileNameWithoutExtension(_doc.Name);
        bool PB(string k, bool def) => _st.TryGetValue(k, out var v) ? v == "1" : def;

        /// <summary>表单里显示 Revit 原图（底图是「_出图」副本且原图还在时）。</summary>
        string StripTidy(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try
            {
                var full = Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(Path.GetDirectoryName(_doc.Database.Filename) ?? "", p));
                var n = Path.GetFileNameWithoutExtension(full);
                if (n.EndsWith("_出图", StringComparison.OrdinalIgnoreCase))
                {
                    var orig = Path.Combine(Path.GetDirectoryName(full), n.Substring(0, n.Length - 3) + ".dwg");
                    if (File.Exists(orig)) return orig;
                }
                return full;
            }
            catch { return p; }
        }

        const string Help =
@"系统报审：一个系统（如 11KV）的平面图报审包，一个窗口做完。

准备（每个项目做一次）
  • 报审图框 DWG：图框 + 各布局视口已经排好、模型空间有一条「定位」图层的对位线。建议每个系统另存一份（11KV 一份、LV 一份……）。
  • 图签模板：第一次用先在「图集管理」里「学习图框」，教它图号、图名、版本、修订表在哪。
  • 目录 Excel 模板、报审表 PDF：以前报审用的那两份，选一次就记住。

每次报审
  1. Revit 里按系统导出平面 DWG（共享坐标）；图例视图也导一个 DWG。
  2. 打开这个系统的报审图框 DWG → 天河落 → 图集管理 → 系统报审。
  3. 选系统底图 DWG、图例 DWG（选一次记住）。
  4. 填报审编号、目录标题、报审版本；表格里点「按报审编号编图号」「版本全部 +1」，再改个别图名。
     也可以从 Excel 复制几行，点表格格子后 Ctrl+V 粘贴。
  5. 点「生成报审包」。约 1~3 分钟，下面日志里一步步显示。

它会做什么
  • 出图美化：Revit 原图另存「原名_出图.dwg」（修问号字体、虚线、重复线、浅色），原图不动。
  • 套底图：图框里还没底图，按「定位」线自动对位套进去；已有底图就换成这个系统，不用重新对位。
  • 统一比例：每个视口位置、大小不动，只把比例统一（默认 1:400，总图取标准比例），关键图跟着更新。
  • 图例：只取图例 DWG 最左一栏，放在视口和图签栏之间。
  • 图签：图号、图名、张号（01 OF 10）、版本、日期章、修订表加一行（满了往上挤，挤掉的早期版本记在图纸旁边「修订历史.csv」，目录里照样有）。
  • 报审包：目录 Excel（另存一份）+ 报审表 + 图纸 → 一个 PDF，带书签。

做错了？
  • 不满意就不保存、关掉图纸重开（勾了「完成后保存图纸」会自动保存，可先另存一份再做）。
  • 缺文件、PDF 正被打开、日期格式不对等，开始前会列出来，不会做一半。";

        public SysPackForm(Document doc, Dictionary<string, string> st)
        {
            _doc = doc; _st = st;
            Text = "天河落 · 系统报审（出图美化 → 套底图 → 统一比例 → 图例 → 图签 → 报审包）"; Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96f, 96f);
            ClientSize = new Size(1000, 830); StartPosition = FormStartPosition.CenterScreen; MinimizeBox = false; ShowInTaskbar = false;

            var (_, curPath) = SysPack.Underlay(doc.Database);
            int y = 10;
            // 新手三步
            var tip = new Label
            {
                Left = 12, Top = y, Width = 870, Height = 40, BackColor = Color.FromArgb(235, 244, 255), ForeColor = Color.FromArgb(20, 60, 120), Padding = new Padding(6, 4, 6, 4),
                Text = "第一次用：① 先打开报审图框 DWG（视口已排好的那份，建议每个系统另存一份）　② 下面选 Revit 导出的系统 DWG 和图例 DWG\n③ 填报审编号，核对表格里的图号 / 图名 / 新版本　④ 点「生成报审包」。缺什么会先提示，不会改坏图（不满意不保存关掉即可）。",
            };
            Controls.Add(tip);
            var bHelp = Ui.Btn(this, "详细说明", 890, y + 6, 98); bHelp.Click += (_, __) => MessageBox.Show(this, Help, "系统报审 · 使用说明");
            y += 48;
            GroupBox Grp(string t, int h) { var g = new GroupBox { Text = t, Left = 12, Top = y, Width = 976, Height = h }; Controls.Add(g); y += h + 8; return g; }
            TextBox Field(Control p, string label, string key, string def, int x, int yy, int w, string browse = null, bool save = false, string tip = null)
            {
                Ui.Label(p, label, x, yy + 3);
                int lx = x + 92;
                var tb = new TextBox { Left = lx, Top = yy, Width = w - (browse != null ? 78 : 0), Text = _st.TryGetValue(key, out var v) && v.Length > 0 ? v : def, Tag = key };
                p.Controls.Add(tb); _tb[key] = tb; if (tip != null) _tt.SetToolTip(tb, tip);
                if (browse != null)
                {
                    var b = Ui.Btn(p, "浏览…", lx + w - 72, yy - 2, 72);
                    b.Click += (_, __) =>
                    {
                        if (save) { using (var d = new SaveFileDialog { Filter = browse, FileName = Path.GetFileName(tb.Text) }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName; }
                        else using (var d = new OpenFileDialog { Filter = browse }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName;
                    };
                }
                return tb;
            }

            var g1 = Grp("① 图纸内容", 156);
            var sysTb = Field(g1, "系统底图 DWG", "sp.sys_" + FKey, StripTidy(curPath), 12, 24, 860, "DWG|*.dwg", false, "Revit 导出的这个系统的平面 DWG（用共享坐标导出）。\n图框里还没底图会按「定位」线自动套进去；已有底图就换成这个，位置不用重新对。");
            Field(g1, "图例 DWG", "sp.legend_" + FKey, _st.TryGetValue("sp.legend_last", out var lg) ? lg : "", 12, 58, 860, "DWG|*.dwg", false, "Revit 里的图例视图导出的 DWG。只取最左边一栏（右边的井类型表不要），放在视口和图签栏之间。不放图例就空着。");
            Ui.Label(g1, "统一比例  1:", 12, 95);
            Field(g1, "", "sp.scale", "400", 12 - 6, 92, 70).Left = 104;
            _cScale = Ui.Check(g1, "统一比例（每个视口位置、大小、中心不动）", 200, 94, true, null, null);
            _cLegend = Ui.Check(g1, "放图例", 500, 94, true);
            var dk = Ui.Check(g1, "底图浅色加深（黄色字白纸上看不清）", 600, 94, true); dk.Tag = "darken";
            _cTidy = Ui.Check(g1, "先出图美化（推荐：修字体问号、虚线、重复线、浅色；另存「原名_出图.dwg」，原图不动）", 12, 124, PB("sp.tidy", true), null, null);
            _cSave = Ui.Check(g1, "完成后保存图纸", 760, 124, PB("sp.save", true), null, null);
            _tt.SetToolTip(_cTidy, "Revit 导出的原图直接套会有：缺字体显示问号、虚线太密、重复叠线、黄色字白纸看不清。\n已经美化过（文件名带 _出图、且比原图新）会直接用，不重复处理。");

            var g2 = Grp("② 报审信息", 128);
            Field(g2, "报审编号", "sp.subno_" + FKey, "", 12, 24, 330);
            Field(g2, "目录标题", "sp.title_" + FKey, "", 456, 24, 400);
            Field(g2, "专业 Trade", "sp.trade_" + FKey, "ELE", 12, 58, 110);
            Field(g2, "报审版本", "sp.revno_" + FKey, "", 236, 58, 60).Left = 300;
            Field(g2, "出图日期", "sp.date", DateTime.Today.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture), 456, 58, 120);
            Field(g2, "修订人", "sp.by", "", 700, 58, 90);
            Field(g2, "本版说明", "sp.desc", "RE-ISSUED FOR APPROVAL", 12, 92, 330);
            Field(g2, "首版说明", "sp.firstdesc", "ISSUED FOR APPROVAL", 456, 92, 330);

            var g3 = Grp("③ 报审包", 98);
            Field(g3, "目录 Excel", "pk.list", "", 12, 24, 380, "Excel|*.xlsx;*.xls");
            Field(g3, "报审表 PDF", "pk.form", "", 500, 24, 380, "PDF|*.pdf");
            string DefOut(string sub) => Path.Combine(Path.GetDirectoryName(doc.Database.Filename) ?? "", "报审包", (sub.Trim().Length > 0 ? sub.Trim() : FKey) + ".pdf");
            var subTb = _tb["sp.subno_" + FKey];
            var outTb = Field(g3, "输出 PDF", "sp.out_" + FKey, DefOut(subTb.Text), 12, 58, 868, "PDF|*.pdf", true, "报审包 PDF 存到哪。默认 = 图纸旁边「报审包」文件夹，文件名 = 报审编号；目录 Excel 也存在同一处。");
            // 输出文件名跟着报审编号走（没手动改过的话）
            var lastDef = DefOut(subTb.Text);
            subTb.TextChanged += (_, __) => { var nd = DefOut(subTb.Text); if (string.Equals(outTb.Text, lastDef, StringComparison.OrdinalIgnoreCase) || outTb.Text.Trim().Length == 0) outTb.Text = nd; lastDef = nd; };
            _tt.SetToolTip(subTb, "例：ABC-XX01-ELE-L0-101-SD-001。「按报审编号编图号」会编成 编号-1、编号-2 …");
            _tt.SetToolTip(_tb["pk.list"], "目录 Excel 模板（DLS 那种表，按标签找格子填）。要装 Excel。空着 = 不要目录页。");
            _tt.SetToolTip(_tb["pk.form"], "报审表（Shop Drawing 插页）PDF，原样放在目录后面。空着 = 不要。");
            _tt.SetToolTip(_tb["sp.date"], "写成 01-Dec-2026 这样，默认今天。图签日期章、修订表、目录都用它。");
            _tb["sp.date"].Text = DateTime.Today.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture); _tb["sp.date"].Tag = null;   // 日期每次默认今天，不记上次的
            _tt.SetToolTip(_tb["sp.revno_" + FKey], "这次报审的版本号，例如 04（目录表头 Rev No）。");

            // 图纸表
            Ui.Label(this, "④ 图纸（勾选的进报审包；可从 Excel 粘贴多行；图号可一键按报审编号编）", 12, y + 2);
            var bNum = Ui.Btn(this, "按报审编号编图号", 548, y - 2, 140); bNum.Click += (_, __) => AutoNumber();
            var bRev = Ui.Btn(this, "版本全部 +1", 694, y - 2, 100); bRev.Click += (_, __) => BumpAll();
            var bRead = Ui.Btn(this, "重读图纸", 800, y - 2, 90); bRead.Click += (_, __) => Fill(SysPack.ReadSheets(_doc, null));
            y += 30;
            _g.SetBounds(12, y, 976, 210); Controls.Add(_g);
            _g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "出", Width = 34 });
            _g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "布局", Width = 60, ReadOnly = true });
            _g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "图号", Width = 290 });
            _g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "图名", Width = 430 });
            _g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "当前版本", Width = 70, ReadOnly = true });
            _g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "新版本", Width = 70 });
            _g.CurrentCellDirtyStateChanged += (_, __) => { if (_g.CurrentCell is DataGridViewCheckBoxCell) _g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _g.KeyDown += Paste;
            y += 218;

            _cTitles = Ui.Check(this, "写图签", 12, y + 4, true);
            _cPack = Ui.Check(this, "出报审包", 96, y + 4, true);
            var bOnly = Ui.Btn(this, "只改图纸", 680, y, 100); _tt.SetToolTip(bOnly, "换底图、统一比例、图例、图签写进 DWG，不出 PDF。");
            var bGo = Ui.Btn(this, "生成报审包", 786, y, 110); bGo.Font = new Font(Font, FontStyle.Bold);
            var bClose = Ui.Btn(this, "关闭", 902, y, 86); bClose.Click += (_, __) => Close();
            bOnly.Click += (_, __) => Go(false);
            bGo.Click += (_, __) => Go(true);
            y += 36;
            _log.SetBounds(12, y, 976, ClientSize.Height - y - 10); Controls.Add(_log);
            Fill(SysPack.ReadSheets(doc, null));
        }

        void Fill(List<SysSheet> list)
        {
            _g.Rows.Clear();
            foreach (var s in list) _g.Rows.Add(s.On, s.Layout, s.Number, s.Title, s.CurRev, s.NewRev);
        }

        List<SysSheet> Rows() => _g.Rows.Cast<DataGridViewRow>().Select(r => new SysSheet
        {
            On = Equals(r.Cells[0].Value, true), Layout = Convert.ToString(r.Cells[1].Value), Number = Convert.ToString(r.Cells[2].Value) ?? "",
            Title = Convert.ToString(r.Cells[3].Value) ?? "", CurRev = Convert.ToString(r.Cells[4].Value) ?? "", NewRev = Convert.ToString(r.Cells[5].Value) ?? "",
        }).ToList();

        void AutoNumber()
        {
            var sub = _tb["sp.subno_" + FKey].Text.Trim();
            if (sub.Length == 0) { MessageBox.Show(this, "先填报审编号。", "系统报审"); return; }
            int i = 0;
            foreach (DataGridViewRow r in _g.Rows) if (Equals(r.Cells[0].Value, true)) r.Cells[2].Value = $"{sub}-{++i}";
        }

        void BumpAll()
        {
            foreach (DataGridViewRow r in _g.Rows)
                if (Equals(r.Cells[0].Value, true)) r.Cells[5].Value = ExcelSync.NextRev(Convert.ToString(r.Cells[4].Value));
        }

        void Paste(object sender, KeyEventArgs e)
        {
            if (!(e.Control && e.KeyCode == Keys.V) || _g.CurrentCell == null) return;
            var lines = (Clipboard.GetText() ?? "").Replace("\r", "").TrimEnd('\n').Split('\n');
            int r0 = _g.CurrentCell.RowIndex, c0 = _g.CurrentCell.ColumnIndex;
            for (int i = 0; i < lines.Length && r0 + i < _g.Rows.Count; i++)
            {
                var cells = lines[i].Split('\t');
                for (int j = 0; j < cells.Length && c0 + j < _g.Columns.Count; j++)
                    if (!_g.Columns[c0 + j].ReadOnly) _g.Rows[r0 + i].Cells[c0 + j].Value = c0 + j == 0 ? (object)(cells[j].Trim() != "" && cells[j].Trim() != "0") : cells[j];
            }
            e.Handled = true;
        }

        void Say(string s) { _log.AppendText(s + Environment.NewLine); Application.DoEvents(); }

        void Go(bool package)
        {
            foreach (var tb in _tb.Values) if (tb.Tag is string k) _st[k] = tb.Text;
            if (_tb["sp.legend_" + FKey].Text.Trim().Length > 0) _st["sp.legend_last"] = _tb["sp.legend_" + FKey].Text.Trim();
            _st["sp.tidy"] = _cTidy.Checked ? "1" : "0"; _st["sp.save"] = _cSave.Checked ? "1" : "0";
            Plugin.SaveSettings(_st);
            string T(string k) => _tb.TryGetValue(k, out var t) ? t.Text.Trim() : "";
            var o = new SysOpts
            {
                SysDwg = T("sp.sys_" + FKey), LegendDwg = _cLegend.Checked ? T("sp.legend_" + FKey) : "",
                Scale = int.TryParse(T("sp.scale"), out var sc) && sc > 0 ? sc : 400,
                SubNo = T("sp.subno_" + FKey), ListTitle = T("sp.title_" + FKey), Trade = T("sp.trade_" + FKey), RevNo = T("sp.revno_" + FKey),
                Date = T("sp.date"), Desc = T("sp.desc"), FirstDesc = T("sp.firstdesc"), By = T("sp.by"),
                ListTpl = T("pk.list"), FormPdf = T("pk.form"), OutPdf = T("sp.out_" + FKey),
                DoScale = _cScale.Checked, DoLegend = _cLegend.Checked, DoTitles = _cTitles.Checked, DoPackage = package && _cPack.Checked,
                Darken = Controls.OfType<GroupBox>().SelectMany(g => g.Controls.OfType<CheckBox>()).FirstOrDefault(c => Equals(c.Tag, "darken"))?.Checked ?? true,
                Tidy = _cTidy.Checked,
                Sheets = Rows(),
            };
            _g.EndEdit();
            // 开始前体检：挡路的问题一次列全；只是提示的让用户决定
            var err = SysPack.Check(_doc, o, out var warn);
            if (err.Count > 0) { MessageBox.Show(this, "还不能开始，先处理这些：\n\n• " + string.Join("\n• ", err), "系统报审", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (warn.Count > 0 && MessageBox.Show(this, "注意：\n\n• " + string.Join("\n• ", warn) + "\n\n继续吗？", "系统报审", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            if (o.DoPackage) try { Directory.CreateDirectory(Path.GetDirectoryName(o.OutPdf)); } catch { }
            _log.Clear();
            Cursor = Cursors.WaitCursor; Enabled = false;
            string res; bool ok = false;
            try { using (_doc.Editor.StartUserInteraction(Handle)) res = SysPack.Run(_doc, o, Say); ok = res.StartsWith("系统报审完成"); }
            catch (Exception ex) { res = "出错：" + ex.Message + "\n（详细记录在 " + Plugin.LogFile + "）"; Plugin.Log(ex.ToString()); }
            finally { Cursor = Cursors.Default; Enabled = true; }
            Say(res);
            try { _doc.Editor.Regen(); } catch { }
            Fill(SysPack.ReadSheets(_doc, null));
            if (ok && _cSave.Checked) { try { _doc.SendStringToExecute("_.QSAVE ", true, false, false); Say("图纸会在关掉这个窗口后自动保存。"); } catch { } }
            if (!ok) { MessageBox.Show(this, res, "系统报审", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (o.DoPackage && File.Exists(o.OutPdf))
            {
                var r = MessageBox.Show(this, res + "\n\n" + o.OutPdf + "\n\n「是」打开 PDF，「否」打开所在文件夹。", "系统报审 · 完成", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Information);
                try
                {
                    if (r == DialogResult.Yes) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(o.OutPdf) { UseShellExecute = true });
                    else if (r == DialogResult.No) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + o.OutPdf + "\"");
                }
                catch { }
            }
            else MessageBox.Show(this, res, "系统报审 · 完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
