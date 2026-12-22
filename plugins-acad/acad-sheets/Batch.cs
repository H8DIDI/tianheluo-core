// 批量报审：一份 Excel 台账驱动多个系统，点一次全部跑完，每个系统一个可以直接提交的报审 PDF。
//
// 台账（.xlsx，或另存的 CSV）三张表，表头按名字认（列顺序随意，上面可以有标题行）：
//   「系统」一行一个系统：系统 / 出 / 系统DWG / 图例DWG / 报审图框 / 报审编号 / 标题 / 专业 / Rev No / 比例 / 修订说明 / 输出PDF
//          （可选：出图日期 / 修订人 / 首版说明 / 目录模板 / 报审表PDF / 出图美化 / 浅色加深）
//   「图纸」一行一张图：系统 / 出 / 布局 / 图号 / 图名 / 新版本 / 视口原中心 / 视口新中心（后两列可选：模板视口没对准时填）
//   「设置」（可选）两列 项 / 值：所有系统共用的默认值（目录模板、报审表PDF、出图日期、修订人、超时分钟……），「系统」表里填了的优先
// CSV：「xxx系统.csv」+ 同名把「系统」换成「图纸」/「设置」的两个文件。相对路径按台账所在文件夹算。
//
// 执行：每个系统复制一份报审图框到输出 PDF 旁边（同名 .dwg），在后台 accoreconsole 里打开它跑 SysPack.Run
// （出图美化 → 套底图 → 统一比例 → 图例 → 图签 → 报审包）。accoreconsole 里不能再开第二张图，所以一个系统一个后台进程：
// 互不影响，某个系统出错 / 卡死（超时）只记下来，接着跑下一个，你开着的 AutoCAD 不受影响。
// 后台进程用独立配置（/isolate），只把本插件所在文件夹加进受信任位置（TRUSTEDPATHS），不改 SECURELOAD。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using CoreApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Exception = System.Exception;

namespace Thl.Acad.Sheets
{
    sealed class LedgerSheet { public int Row; public bool On = true; public string Layout = "", Number = "", Title = "", NewRev = "", From = "", To = ""; }

    sealed class LedgerSystem
    {
        public int Row; public string Name = ""; public bool On = true;
        public Dictionary<string, string> V = new Dictionary<string, string>();
        public List<LedgerSheet> Sheets = new List<LedgerSheet>();
    }

    sealed class Ledger
    {
        public string Path = "", Dir = "";
        public List<LedgerSystem> Systems = new List<LedgerSystem>();
        public Dictionary<string, string> Settings = new Dictionary<string, string>();
        public List<string> Errors = new List<string>(), Warns = new List<string>();
    }

    /// <summary>一个系统的预检结果：挡路的问题、提示、算好的参数（跑的时候原样交给后台进程）。</summary>
    sealed class BatchItem
    {
        public LedgerSystem Sys; public SysOpts Opts; public string Template = "";
        public List<string> Errors = new List<string>(), Warns = new List<string>();
        public bool Ok, Ran, HasUnderlay; public string Result = "", Pdf = "", Dwg = ""; public double Seconds;
        public string Name => Sys?.Name ?? "";
    }

    static class Batch
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ 列名（表头按名字认，不分大小写、空格、括号）
        static readonly (string key, string[] alias)[] SysCols =
        {
            ("系统", new[] { "系统", "系统名", "系统名称", "system" }),
            ("出", new[] { "出", "启用", "跑", "出图", "run" }),
            ("系统DWG", new[] { "系统dwg", "系统底图dwg", "系统底图", "revit导出的系统dwg", "底图dwg", "systemdwg" }),
            ("图例DWG", new[] { "图例dwg", "图例", "legend", "legenddwg" }),
            ("报审图框", new[] { "报审图框", "报审图框dwg", "图框模板", "模板图框", "template", "templatedwg" }),
            ("报审编号", new[] { "报审编号", "提交编号", "submissionno" }),
            ("标题", new[] { "标题", "目录标题", "title" }),
            ("专业", new[] { "专业", "trade" }),
            ("RevNo", new[] { "revno", "rev", "报审版本", "版本号" }),
            ("比例", new[] { "比例", "统一比例", "scale" }),
            ("修订说明", new[] { "修订说明", "本版说明", "说明", "description", "desc" }),
            ("首版说明", new[] { "首版说明", "firstdesc" }),
            ("出图日期", new[] { "出图日期", "日期", "date" }),
            ("修订人", new[] { "修订人", "by" }),
            ("目录模板", new[] { "目录模板", "目录excel", "目录excel模板", "listtemplate" }),
            ("报审表PDF", new[] { "报审表pdf", "报审表", "form", "formpdf" }),
            ("输出PDF", new[] { "输出pdf", "输出", "output", "outpdf" }),
            ("出图美化", new[] { "出图美化", "tidy" }),
            ("浅色加深", new[] { "浅色加深", "底图浅色加深", "darken" }),
            ("超时分钟", new[] { "超时分钟", "超时", "timeout" }),
            ("对位参照", new[] { "对位参照", "对位参照dwg", "参照图框", "alignref", "like" }),
        };
        static readonly (string key, string[] alias)[] SheetCols =
        {
            ("系统", new[] { "系统", "系统名", "system" }),
            ("出", new[] { "出", "启用", "出图" }),
            ("布局", new[] { "布局", "布局名", "layout" }),
            ("图号", new[] { "图号", "drawingno", "图纸编号" }),
            ("图名", new[] { "图名", "图纸名称", "drawingtitle" }),
            ("新版本", new[] { "新版本", "版本", "rev", "newrev" }),
            ("视口原中心", new[] { "视口原中心", "原中心", "from" }),
            ("视口新中心", new[] { "视口新中心", "新中心", "视口中心", "to" }),
        };

        static string Norm(string s) => new string((s ?? "").ToLowerInvariant().Where(c => !char.IsWhiteSpace(c) && "()（）:：_-./、".IndexOf(c) < 0).ToArray());

        static string KeyOf((string key, string[] alias)[] cols, string head)
        {
            var n = Norm(head);
            if (n.Length == 0) return null;
            foreach (var c in cols) if (c.alias.Any(a => Norm(a) == n)) return c.key;
            return null;
        }

        static bool Yes(string s, bool def)
        {
            s = (s ?? "").Trim().ToLowerInvariant();
            if (s.Length == 0) return def;
            if (new[] { "0", "否", "不", "不出", "n", "no", "false", "x", "×", "停" }.Contains(s)) return false;
            return true;
        }

        // ------------------------------------------------------------------ 读台账
        public static Ledger Read(string path)
        {
            var L = new Ledger { Path = System.IO.Path.GetFullPath(path) };
            L.Dir = System.IO.Path.GetDirectoryName(L.Path);
            if (!File.Exists(L.Path)) { L.Errors.Add("台账文件找不到：" + L.Path); return L; }
            Dictionary<string, List<List<string>>> tables;
            try { tables = ReadTables(L.Path); }
            catch (IOException ex) { L.Errors.Add($"台账打不开（{ex.Message}）。如果正在 Excel 里编辑，先保存。"); return L; }
            catch (Exception ex) { L.Errors.Add($"台账读不了（{ex.Message}）：要 .xlsx，或另存的 CSV（UTF-8）。"); return L; }

            List<List<string>> Find(params string[] names) =>
                tables.FirstOrDefault(kv => names.Any(n => Norm(kv.Key) == Norm(n))).Value ?? tables.FirstOrDefault(kv => names.Any(n => Norm(kv.Key).Contains(Norm(n)))).Value;
            var tSys = Find("系统", "systems", "system");
            var tSheet = Find("图纸", "sheets", "drawings");
            var tSet = Find("设置", "settings");
            if (tSys == null) { L.Errors.Add("台账里没有「系统」表（工作表名叫「系统」，一行一个系统）。现有的表：" + string.Join("、", tables.Keys)); return L; }

            // 设置：两列 项 / 值
            if (tSet != null)
                foreach (var r in tSet)
                {
                    if (r.Count < 2) continue;
                    var k = KeyOf(SysCols, r[0]); if (k == null || k == "系统") continue;
                    if (r[1].Trim().Length > 0) L.Settings[k] = r[1].Trim();
                }

            // 系统
            var (hs, map) = Header(tSys, SysCols, "系统");
            if (hs < 0) { L.Errors.Add("「系统」表里没找到表头（要有一列叫「系统」）。"); return L; }
            foreach (var k in new[] { "系统DWG", "报审图框", "报审编号" })
                if (!map.ContainsValue(k) && !L.Settings.ContainsKey(k)) L.Warns.Add($"「系统」表没有「{k}」这一列。");
            for (int i = hs + 1; i < tSys.Count; i++)
            {
                var r = tSys[i];
                string G(string key) { var c = map.FirstOrDefault(x => x.Value == key); return c.Value == null || c.Key >= r.Count ? "" : r[c.Key].Trim(); }
                if (r.All(x => x.Trim().Length == 0)) continue;
                var name = G("系统");
                if (name.Length == 0 || name.StartsWith("#") || name.StartsWith("说明")) continue;
                var s = new LedgerSystem { Row = i + 1, Name = name, On = Yes(G("出"), true) };
                foreach (var kv in map) if (kv.Key < r.Count && r[kv.Key].Trim().Length > 0) s.V[kv.Value] = r[kv.Key].Trim();
                L.Systems.Add(s);
            }
            if (L.Systems.Count == 0) L.Errors.Add("「系统」表里一个系统都没有。");
            foreach (var g in L.Systems.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                L.Errors.Add($"「系统」表里「{g.Key}」写了 {g.Count()} 次（第 {string.Join("、", g.Select(x => x.Row))} 行），系统名不能重复。");

            // 图纸
            if (tSheet == null) L.Warns.Add("台账里没有「图纸」表：每个系统按报审图框里现有的图号、图名出（不改版本）。");
            else
            {
                var (hh, m2) = Header(tSheet, SheetCols, "布局");
                if (hh < 0) L.Errors.Add("「图纸」表里没找到表头（要有「系统」「布局」两列）。");
                else
                {
                    if (!m2.ContainsValue("系统")) L.Errors.Add("「图纸」表少了「系统」这一列（写这张图属于哪个系统）。");
                    for (int i = hh + 1; i < tSheet.Count; i++)
                    {
                        var r = tSheet[i];
                        string G(string key) { var c = m2.FirstOrDefault(x => x.Value == key); return c.Value == null || c.Key >= r.Count ? "" : r[c.Key].Trim(); }
                        if (r.All(x => x.Trim().Length == 0)) continue;
                        var sysName = G("系统"); var lay = G("布局");
                        if (sysName.StartsWith("#") || sysName.StartsWith("说明")) continue;
                        if (sysName.Length == 0 && lay.Length == 0) continue;
                        var sys = L.Systems.FirstOrDefault(x => string.Equals(x.Name, sysName, StringComparison.OrdinalIgnoreCase));
                        if (sys == null) { L.Errors.Add($"「图纸」表第 {i + 1} 行的系统「{sysName}」在「系统」表里没有。"); continue; }
                        if (lay.Length == 0) { L.Errors.Add($"「图纸」表第 {i + 1} 行没填「布局」（报审图框里的布局选项卡名）。"); continue; }
                        sys.Sheets.Add(new LedgerSheet { Row = i + 1, On = Yes(G("出"), true), Layout = lay, Number = G("图号"), Title = G("图名"), NewRev = G("新版本"), From = G("视口原中心"), To = G("视口新中心") });
                    }
                }
            }
            return L;
        }

        static (int row, Dictionary<int, string> map) Header(List<List<string>> t, (string, string[])[] cols, string must)
        {
            for (int i = 0; i < Math.Min(t.Count, 12); i++)
            {
                var map = new Dictionary<int, string>();
                for (int c = 0; c < t[i].Count; c++) { var k = KeyOf(cols, t[i][c]); if (k != null && !map.ContainsValue(k)) map[c] = k; }
                if (map.ContainsValue(must)) return (i, map);
            }
            return (-1, null);
        }

        static Dictionary<string, List<List<string>>> ReadTables(string path)
        {
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".csv")
            {
                var d = new Dictionary<string, List<List<string>>>();
                var name = System.IO.Path.GetFileNameWithoutExtension(path);
                d["系统"] = ExcelSync.ReadCsv(path);
                if (name.Contains("系统"))
                    foreach (var other in new[] { "图纸", "设置" })
                    {
                        var p = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path), name.Replace("系统", other) + ".csv");
                        if (File.Exists(p)) d[other] = ExcelSync.ReadCsv(p);
                    }
                return d;
            }
            if (ext == ".xls") throw new InvalidOperationException("老格式 .xls 读不了，在 Excel 里另存为 .xlsx");
            return ReadXlsx(path);
        }

        /// <summary>直接解 .xlsx（zip + xml），不用装 Excel、不用开 Excel；Excel 正开着这个文件也能读（读的是最后一次保存的内容）。</summary>
        static Dictionary<string, List<List<string>>> ReadXlsx(string path)
        {
            XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            XNamespace pr = "http://schemas.openxmlformats.org/package/2006/relationships";
            var res = new Dictionary<string, List<List<string>>>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                XDocument X(string name) { var e = zip.GetEntry(name); if (e == null) return null; using (var s = e.Open()) return XDocument.Load(s); }
                var shared = new List<string>();
                var sst = X("xl/sharedStrings.xml");
                if (sst != null) foreach (var si in sst.Root.Elements(m + "si")) shared.Add(string.Concat(si.Descendants(m + "t").Where(t => t.Parent.Name != m + "rPh").Select(t => t.Value)));
                var rels = X("xl/_rels/workbook.xml.rels").Root.Elements(pr + "Relationship").ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target"));
                foreach (var sh in X("xl/workbook.xml").Root.Element(m + "sheets").Elements(m + "sheet"))
                {
                    var target = rels[(string)sh.Attribute(r + "id")];
                    target = target.StartsWith("/") ? target.TrimStart('/') : "xl/" + target;
                    var doc = X(target); if (doc == null) continue;
                    var rows = new List<List<string>>();
                    int seq = 0;
                    foreach (var row in doc.Root.Element(m + "sheetData")?.Elements(m + "row") ?? Enumerable.Empty<XElement>())
                    {
                        int ri = (int?)row.Attribute("r") ?? seq + 1; seq = ri;
                        while (rows.Count < ri) rows.Add(new List<string>());
                        var cells = rows[ri - 1]; int ci = 0;
                        foreach (var c in row.Elements(m + "c"))
                        {
                            var rf = (string)c.Attribute("r");
                            if (rf != null) { ci = 0; foreach (var ch in rf.TakeWhile(char.IsLetter)) ci = ci * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); ci--; }
                            var t = (string)c.Attribute("t"); var v = (string)c.Element(m + "v") ?? "";
                            string val;
                            if (t == "s") val = int.TryParse(v, out var si) && si < shared.Count ? shared[si] : "";
                            else if (t == "inlineStr") val = string.Concat(c.Descendants(m + "t").Select(x => x.Value));
                            else if (t == "b") val = v == "1" ? "1" : "0";
                            else if (t == "str" || t == "e") val = v;
                            else val = double.TryParse(v, NumberStyles.Float, IC, out var dv) ? (Math.Abs(dv - Math.Round(dv)) < 1e-9 && Math.Abs(dv) < 1e15 ? ((long)Math.Round(dv)).ToString(IC) : dv.ToString("0.############", IC)) : v;
                            while (cells.Count <= ci) cells.Add("");
                            cells[ci] = val; ci++;
                        }
                    }
                    res[(string)sh.Attribute("name")] = rows;
                }
            }
            return res;
        }

        // ------------------------------------------------------------------ 预检
        static string Val(Ledger L, LedgerSystem s, string k) => s.V.TryGetValue(k, out var v) && v.Length > 0 ? v : L.Settings.TryGetValue(k, out var d) ? d : "";

        static string Abs(Ledger L, string p)
        {
            p = (p ?? "").Trim().Trim('"');
            if (p.Length == 0) return "";
            try { return System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(p) ? p : System.IO.Path.Combine(L.Dir, p)); } catch { return p; }
        }

        /// <summary>Excel 里写成日期格式的格子读出来是序列号（如 46357）→ 01-Dec-2026。</summary>
        static string DateText(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return DateTime.Today.ToString("dd-MMM-yyyy", IC);
            if (double.TryParse(s, NumberStyles.Float, IC, out var d) && d > 20000 && d < 80000) return DateTime.FromOADate(d).ToString("dd-MMM-yyyy", IC);
            if (SysPack.TryDate(s, out var dt)) return dt.ToString("dd-MMM-yyyy", IC);
            return s;
        }

        static string Exe => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "accoreconsole.exe");

        /// <summary>本插件 DLL 在磁盘上的位置（宿主是从内存加载的，Location 为空时按安装目录找）。</summary>
        static string PluginDll
        {
            get
            {
                var loc = typeof(Batch).Assembly.Location;
                if (!string.IsNullOrEmpty(loc) && File.Exists(loc)) return loc;
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD", "plugins", "acad-sheets",
                    Environment.Version.Major >= 5 ? "net8" : "net48", "ThlSheetManager.dll");
            }
        }

        /// <summary>每个系统：把台账翻译成 SysOpts，后台读一遍报审图框（不打开）做和「系统报审」表单一样的体检。</summary>
        public static List<BatchItem> Check(Ledger L, Action<string> log)
        {
            var items = new List<BatchItem>();
            if (L.Errors.Count > 0) return items;
            foreach (var s in L.Systems.Where(x => x.On))
            {
                var it = new BatchItem { Sys = s };
                items.Add(it);
                log?.Invoke($"预检「{s.Name}」…");
                try { CheckOne(L, it); }
                catch (Exception ex) { it.Errors.Add("预检出错：" + ex.Message); Plugin.Log("批量报审预检 " + ex); }
            }
            // 系统之间不能写到同一个文件
            foreach (var g in items.Where(i => i.Opts != null && i.Opts.OutPdf.Length > 0).GroupBy(i => i.Opts.OutPdf, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var it in g) it.Errors.Add($"输出 PDF 和「{string.Join("」「", g.Where(x => x != it).Select(x => x.Name))}」是同一个文件：{g.Key}（报审编号或输出PDF 要不一样）");
            if (!File.Exists(Exe)) foreach (var it in items) it.Errors.Add("找不到 AutoCAD 的后台程序 accoreconsole.exe：" + Exe);
            if (!File.Exists(PluginDll)) foreach (var it in items) it.Errors.Add("找不到插件文件（后台进程要加载它）：" + PluginDll);
            // 报审图框里还没底图的：先按「定位」线对位；对不上就照抄「对位参照」（没填就用台账里另一个已经套好底图的报审图框）里底图的位置
            var aligned = items.Where(i => i.HasUnderlay && File.Exists(i.Template)).ToList();
            foreach (var it in items.Where(i => i.Opts != null && !i.HasUnderlay && i.Opts.SysDwg.Length > 0))
            {
                if (it.Opts.AlignRef.Length == 0 && aligned.Count > 0) it.Opts.AlignRef = aligned[0].Template;
                it.Warns.Add("报审图框里还没有底图：先按「定位」线自动对位" + (it.Opts.AlignRef.Length > 0 ? $"，对不上就照抄 {System.IO.Path.GetFileName(it.Opts.AlignRef)} 里底图的位置（同一套共享坐标导出才对）。" : "；对不上会失败（可以在「对位参照」填一份已经套好底图的报审图框）。"));
            }
            return items;
        }

        static void CheckOne(Ledger L, BatchItem it)
        {
            var s = it.Sys;
            var o = new SysOpts
            {
                SysDwg = Abs(L, Val(L, s, "系统DWG")), LegendDwg = Abs(L, Val(L, s, "图例DWG")),
                SubNo = Val(L, s, "报审编号"), ListTitle = Val(L, s, "标题"), Trade = Val(L, s, "专业"), RevNo = Val(L, s, "RevNo"),
                Date = DateText(Val(L, s, "出图日期")), By = Val(L, s, "修订人"),
                ListTpl = Abs(L, Val(L, s, "目录模板")), FormPdf = Abs(L, Val(L, s, "报审表PDF")),
                Tidy = Yes(Val(L, s, "出图美化"), true), Darken = Yes(Val(L, s, "浅色加深"), true),
                AlignRef = Abs(L, Val(L, s, "对位参照")),
            };
            if (o.AlignRef.Length > 0 && !File.Exists(o.AlignRef)) it.Errors.Add("对位参照 DWG 找不到：" + o.AlignRef);
            var desc = Val(L, s, "修订说明"); if (desc.Length > 0) o.Desc = desc;
            var fdesc = Val(L, s, "首版说明"); if (fdesc.Length > 0) o.FirstDesc = fdesc;
            var sc = Val(L, s, "比例").Replace("1:", "").Trim();
            if (sc.Length > 0) { if (int.TryParse(sc, out var n) && n > 0) o.Scale = n; else it.Errors.Add($"比例「{Val(L, s, "比例")}」看不懂，写数字，如 400。"); }
            if (o.SysDwg.Length == 0) it.Warns.Add("没填「系统DWG」：用报审图框里已经套好的底图。");
            // 输出 PDF：不填 = 台账旁边「报审包\报审编号.pdf」；填的是文件夹 = 文件夹\报审编号.pdf
            var outp = Val(L, s, "输出PDF");
            var fileName = (o.SubNo.Length > 0 ? o.SubNo : s.Name) + ".pdf";
            foreach (var bad in System.IO.Path.GetInvalidFileNameChars()) fileName = fileName.Replace(bad, '_');
            if (outp.Length == 0) o.OutPdf = System.IO.Path.Combine(L.Dir, "报审包", fileName);
            else
            {
                var a = Abs(L, outp);
                o.OutPdf = a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? a : System.IO.Path.Combine(a, fileName);
            }
            it.Pdf = o.OutPdf;
            it.Dwg = System.IO.Path.ChangeExtension(o.OutPdf, ".dwg");
            // 视口修正：图纸表里的 原中心 / 新中心 → move=
            var moves = new List<string>();
            foreach (var sh in s.Sheets.Where(x => x.To.Length > 0))
            {
                bool P(string xy) { var p = xy.Split(','); return p.Length == 2 && p.All(v => double.TryParse(v.Trim(), NumberStyles.Float, IC, out _)); }
                if (!P(sh.To) || (sh.From.Length > 0 && !P(sh.From))) { it.Errors.Add($"「图纸」表第 {sh.Row} 行视口中心要写成「x,y」（模型空间坐标，如 12500,36800）。"); continue; }
                moves.Add($"{sh.Layout}|{sh.From.Replace(" ", "")}|{sh.To.Replace(" ", "")}");
            }
            o.Moves = string.Join("/", moves);
            it.Opts = o;

            it.Template = Abs(L, Val(L, s, "报审图框"));
            if (it.Template.Length == 0) { it.Errors.Add("没填「报审图框」（视口排好的那份报审图框 DWG，每次复制一份来做）。"); return; }
            if (!File.Exists(it.Template)) { it.Errors.Add("报审图框 DWG 找不到：" + it.Template); return; }
            if (string.Equals(it.Template, it.Dwg, StringComparison.OrdinalIgnoreCase)) { it.Errors.Add("报审图框和输出的图纸 DWG 是同一个文件，会被覆盖：换个输出位置。"); return; }
            if (Locked(it.Dwg)) it.Errors.Add("输出的图纸 DWG 正在被打开（AutoCAD 里开着？），先关掉：" + it.Dwg);

            // 后台读模板：认图签、取布局，再按台账改
            using (var side = new SideDb(it.Template, true))
            {
                it.HasUnderlay = !SysPack.Underlay(side.Db).btr.IsNull;
                o.Sheets = SysPack.ReadSheets(side.Db, null);
                if (o.Sheets.Count == 0) { it.Errors.Add("报审图框里没认出带图签的布局：先在「图集管理」里用「学习图框」教一次这个图框。"); return; }
                ApplySheets(o, s, it.Errors, it.Warns);
                var err = SysPack.Check(side.Db, o, out var warn);
                // 「没保存过」说的是模板本身，不适用；其余原样列出
                it.Errors.AddRange(err.Where(e => !e.StartsWith("这张图还没保存过")));
                // 表单里的按钮提示换成台账里的说法
                it.Warns.AddRange(warn.Select(w => w.Replace("（要升版就点「版本全部 +1」）", "（要升版就在「图纸」表「新版本」写 +1）")
                                              .Replace("（可点「按报审编号编图号」）", "（在「图纸」表「图号」填上）")
                                              .Replace("没填新版本：这几张的版本和修订表不改。", "「图纸」表「新版本」空着：这几张的版本和修订表不改。")));
            }
        }

        /// <summary>台账「图纸」表 → 模板里的布局：列出来的才出（按布局选项卡顺序），图号 / 图名 / 新版本按台账；新版本写「+1」= 当前版本加一。</summary>
        static void ApplySheets(SysOpts o, LedgerSystem s, List<string> err, List<string> warn)
        {
            var on = s.Sheets.Where(x => x.On).ToList();
            if (s.Sheets.Count == 0)
            {
                warn.Add("「图纸」表里没有这个系统的行：按报审图框默认（" + string.Join("、", o.Sheets.Where(x => x.On).Select(x => x.Layout)) + "），图号图名不改。");
                return;
            }
            foreach (var g in s.Sheets.GroupBy(x => x.Layout).Where(g => g.Count() > 1)) err.Add($"「图纸」表里布局「{g.Key}」写了 {g.Count()} 行。");
            foreach (var x in s.Sheets.Where(x => !o.Sheets.Any(t => t.Layout == x.Layout)))
                err.Add($"「图纸」表第 {x.Row} 行：报审图框里没有布局「{x.Layout}」（有的是：{string.Join("、", o.Sheets.Select(t => t.Layout))}）。");
            foreach (var t in o.Sheets)
            {
                var x = s.Sheets.FirstOrDefault(y => y.Layout == t.Layout);
                t.On = x != null && x.On;
                if (x == null) continue;
                if (x.Number.Length > 0) t.Number = x.Number;
                if (x.Title.Length > 0) t.Title = x.Title;
                if (x.NewRev == "+1") t.NewRev = ExcelSync.NextRev(t.CurRev);
                else if (x.NewRev.Length > 0) t.NewRev = x.NewRev;
                else t.NewRev = "";
            }
            // 台账顺序和布局选项卡顺序不一样：提示（出图按布局选项卡顺序）
            var tabOrder = o.Sheets.Where(t => t.On).Select(t => t.Layout).ToList();
            var ledOrder = on.Select(x => x.Layout).Where(tabOrder.Contains).ToList();
            if (!tabOrder.SequenceEqual(ledOrder)) warn.Add("图纸按报审图框里布局选项卡的顺序出：" + string.Join("、", tabOrder) + "（和「图纸」表的行顺序不一样）。");
        }

        static bool Locked(string f)
        {
            if (!File.Exists(f)) return false;
            try { using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false; }
            catch (IOException) { return true; }
            catch { return false; }
        }

        /// <summary>预检结果写成大白话（表单和无头输出共用）。</summary>
        public static string Describe(Ledger L, List<BatchItem> items)
        {
            var sb = new StringBuilder();
            foreach (var e in L.Errors) sb.AppendLine("✘ 台账：" + e);
            foreach (var w in L.Warns) sb.AppendLine("· 台账：" + w);
            int skip = L.Systems.Count(x => !x.On);
            if (skip > 0) sb.AppendLine($"· 「出」那一列写了不出的 {skip} 个系统：" + string.Join("、", L.Systems.Where(x => !x.On).Select(x => x.Name)));
            foreach (var it in items)
            {
                var n = it.Opts?.Sheets?.Count(x => x.On) ?? 0;
                sb.AppendLine($"{(it.Errors.Count == 0 ? "✔" : "✘")} {it.Name}：{(it.Errors.Count == 0 ? $"可以跑，{n} 张图 → {it.Pdf}" : $"{it.Errors.Count} 个问题，跑不了")}");
                foreach (var e in it.Errors) sb.AppendLine("    ✘ " + e);
                foreach (var w in it.Warns) sb.AppendLine("    · " + w);
            }
            return sb.ToString().TrimEnd();
        }

        // ------------------------------------------------------------------ 执行
        /// <summary>一个一个系统跑；出错的记下来接着跑下一个。pump：界面里每半秒调一次（刷新窗口、返回 true = 用户要停）。</summary>
        public static string Run(Ledger L, List<BatchItem> items, Action<string> log, Func<bool> pump = null)
        {
            var sw = Stopwatch.StartNew();
            var todo = items.Where(i => i.Errors.Count == 0).ToList();
            int k = 0;
            foreach (var it in todo)
            {
                k++;
                if (pump != null && pump()) { it.Result = "没跑：你点了停止。"; continue; }
                log($"==== [{k}/{todo.Count}] {it.Name} ====");
                var t0 = sw.Elapsed;
                try { RunOne(L, it, log, pump); }
                catch (Exception ex) { it.Ok = false; it.Result = "出错：" + ex.Message; Plugin.Log("批量报审 " + it.Name + " " + ex); }
                it.Ran = true; it.Seconds = (sw.Elapsed - t0).TotalSeconds;
                log((it.Ok ? "✔ " : "✘ ") + it.Name + "：" + it.Result + $"（{it.Seconds:0} 秒）");
            }
            var summary = Summary(items, sw.Elapsed);
            // 汇总存一份在台账旁边
            try
            {
                var f = System.IO.Path.Combine(L.Dir, $"批量报审结果-{DateTime.Now:yyyyMMdd-HHmm}.txt");
                File.WriteAllText(f, summary + Environment.NewLine, new UTF8Encoding(true));
                summary += Environment.NewLine + "（这份汇总存在：" + f + "）";
            }
            catch { }
            return summary;
        }

        public static string Summary(List<BatchItem> items, TimeSpan took)
        {
            var ok = items.Where(i => i.Ok).ToList(); var bad = items.Where(i => !i.Ok).ToList();
            var sb = new StringBuilder();
            sb.AppendLine($"批量报审：成功 {ok.Count} 个，失败 {bad.Count} 个（共 {items.Count} 个系统，用时 {took.TotalMinutes:0.0} 分钟）");
            foreach (var i in ok) sb.AppendLine($"  ✔ {i.Name}：{i.Pdf}");
            foreach (var i in bad)
            {
                var why = i.Errors.Count > 0 ? "预检没过，没跑：" + string.Join("；", i.Errors) : i.Result;
                sb.AppendLine($"  ✘ {i.Name}：{why}");
            }
            return sb.ToString().TrimEnd();
        }

        static void RunOne(Ledger L, BatchItem it, Action<string> log, Func<bool> pump)
        {
            var o = it.Opts;
            var outDir = System.IO.Path.GetDirectoryName(o.OutPdf);
            Directory.CreateDirectory(outDir);
            var work = System.IO.Path.ChangeExtension(o.OutPdf, ".临时.dwg");
            File.Copy(it.Template, work, true);
            File.SetAttributes(work, File.GetAttributes(work) & ~FileAttributes.ReadOnly);
            // 修订历史：模板旁边有就带过来（目录里早期版本的日期要用）
            var hist = System.IO.Path.ChangeExtension(o.OutPdf, ".修订历史.csv");
            var tplHist = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(it.Template), System.IO.Path.GetFileNameWithoutExtension(it.Template) + ".修订历史.csv");
            if (!File.Exists(hist) && File.Exists(tplHist)) File.Copy(tplHist, hist);
            var pdfTime = File.Exists(o.OutPdf) ? File.GetLastWriteTimeUtc(o.OutPdf) : DateTime.MinValue;

            var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "thl_batch_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            var job = System.IO.Path.Combine(tmp, "job.txt");
            var jl = new List<string>();
            void J(string k, object v) => jl.Add(k + "=" + Convert.ToString(v, IC).Replace("\r", "").Replace("\n", "\\n"));
            J("sys", o.SysDwg); J("legend", o.LegendDwg); J("scale", o.Scale); J("move", o.Moves);
            J("subno", o.SubNo); J("ptitle", o.ListTitle); J("trade", o.Trade); J("revno", o.RevNo); J("date", o.Date);
            J("desc", o.Desc); J("firstdesc", o.FirstDesc); J("by", o.By); J("listtpl", o.ListTpl); J("form", o.FormPdf);
            J("out", o.OutPdf); J("hist", hist); J("tidy", o.Tidy ? 1 : 0); J("darken", o.Darken ? 1 : 0); J("legendon", o.DoLegend ? 1 : 0); J("alignref", o.AlignRef);
            J("tpldir", System.IO.Path.GetDirectoryName(it.Template)); J("save", it.Dwg);
            J("log", System.IO.Path.Combine(tmp, "log.txt")); J("result", System.IO.Path.Combine(tmp, "result.txt"));
            foreach (var t in o.Sheets) jl.Add("sheet=" + string.Join("\t", new[] { t.On ? "1" : "0", t.Layout, t.Number, t.Title, t.NewRev }.Select(x => (x ?? "").Replace("\t", " ").Replace("\n", " "))));
            File.WriteAllLines(job, jl, new UTF8Encoding(false));
            // 后台脚本：只信任插件所在文件夹，加载插件，跑子命令（脚本跑完 accoreconsole 自己退出）
            var dll = PluginDll; var dllDir = System.IO.Path.GetDirectoryName(dll);
            var scr = System.IO.Path.Combine(tmp, "run.scr");
            File.WriteAllText(scr, $"(setvar \"TRUSTEDPATHS\" \"{dllDir.Replace('\\', '/')}\")\n(command \"_.NETLOAD\" \"{dll.Replace('\\', '/')}\")\nTHLBATCHCHILD\n", new UTF8Encoding(false));
            var profile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD", "batch-profile");
            Directory.CreateDirectory(profile);
            var psi = new ProcessStartInfo(Exe, $"/i \"{work}\" /s \"{scr}\" /isolate thlbatch \"{profile}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = tmp,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.EnvironmentVariables["THL_BATCH_JOB"] = job;
            int timeoutMin = int.TryParse(Val(L, it.Sys, "超时分钟"), out var tm) && tm > 0 ? tm : 45;
            log($"后台 AutoCAD 开始处理（超时 {timeoutMin} 分钟）…");
            var logFile = System.IO.Path.Combine(tmp, "log.txt"); long seen = 0; bool killed = false, stopped = false;
            using (var p = Process.Start(psi))
            {
                // 输出要读掉，不然缓冲区满了后台进程会卡住
                p.OutputDataReceived += (_, __) => { }; p.ErrorDataReceived += (_, __) => { };
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                var start = DateTime.Now;
                while (!p.WaitForExit(500))
                {
                    seen = Tail(logFile, seen, log);
                    if (pump != null && pump() && !stopped) { stopped = true; log("收到停止：这个系统跑完就停（要立刻停，等它超时或在任务管理器里结束 accoreconsole）。"); }
                    if ((DateTime.Now - start).TotalMinutes > timeoutMin) { try { p.Kill(); } catch { } killed = true; break; }
                }
                if (!killed) p.WaitForExit();
                seen = Tail(logFile, seen, log);
                var resFile = System.IO.Path.Combine(tmp, "result.txt");
                if (killed) { it.Ok = false; it.Result = $"超过 {timeoutMin} 分钟还没做完，已经强行结束（可能是图太大或卡在某一步；台账「设置」里可以把「超时分钟」调大）。"; }
                else if (!File.Exists(resFile)) { it.Ok = false; it.Result = $"后台 AutoCAD 意外退出了（退出码 {p.ExitCode}），没有留下结果。详细记录在 {Plugin.LogFile}"; }
                else
                {
                    var lines = File.ReadAllLines(resFile, Encoding.UTF8);
                    it.Ok = lines.Length > 0 && lines[0].Trim() == "OK";
                    it.Result = string.Join(" ", lines.Skip(1)).Trim();
                    if (it.Ok && (!File.Exists(o.OutPdf) || File.GetLastWriteTimeUtc(o.OutPdf) <= pdfTime)) { it.Ok = false; it.Result = "后台说做完了，但没看到新的 PDF：" + o.OutPdf; }
                }
            }
            // 临时副本和写图签时自动做的备份（「.临时.THL备份-时间.dwg」）都不要：模板原文件一直没动过
            try
            {
                foreach (var f in Directory.GetFiles(outDir, System.IO.Path.GetFileNameWithoutExtension(work) + ".*"))
                    if (f.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dwl", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dwl2", StringComparison.OrdinalIgnoreCase))
                        File.Delete(f);
            }
            catch { }
            if (it.Ok) try { Directory.Delete(tmp, true); } catch { }
            else log("后台记录留在：" + tmp);
            if (stopped) throw new OperationCanceledException("你点了停止。");
        }

        static long Tail(string f, long pos, Action<string> log)
        {
            try
            {
                if (!File.Exists(f)) return pos;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length <= pos) return pos;
                    fs.Seek(pos, SeekOrigin.Begin);
                    var buf = new byte[fs.Length - pos]; int n = fs.Read(buf, 0, buf.Length);
                    var text = Encoding.UTF8.GetString(buf, 0, n);
                    int cut = text.LastIndexOf('\n'); if (cut < 0) return pos;   // 只转发完整的行
                    foreach (var l in text.Substring(0, cut).Split('\n')) if (l.Trim().Length > 0) log("  " + l.TrimEnd('\r'));
                    return pos + Encoding.UTF8.GetByteCount(text.Substring(0, cut + 1));
                }
            }
            catch { return pos; }
        }

        // ------------------------------------------------------------------ 后台进程这一侧（accoreconsole 里 NETLOAD 本插件后执行 THLBATCHCHILD）
        public static void ChildMain()
        {
            // 依赖（PdfSharp 等）从插件所在文件夹找
            var dir = System.IO.Path.GetDirectoryName(typeof(Batch).Assembly.Location);
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            {
                var f = System.IO.Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(f) ? Assembly.LoadFrom(f) : null;
            };
            ChildRun();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ChildRun()
        {
            var jobPath = Environment.GetEnvironmentVariable("THL_BATCH_JOB");
            var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var sheets = new List<string[]>();
            foreach (var line in File.ReadAllLines(jobPath, Encoding.UTF8))
            {
                int i = line.IndexOf('='); if (i <= 0) continue;
                var k = line.Substring(0, i); var v = line.Substring(i + 1).Replace("\\n", "\n");
                if (k == "sheet") sheets.Add(v.Split('\t')); else a[k] = v;
            }
            string A(string k) => a.TryGetValue(k, out var v) ? v : "";
            var logW = new StreamWriter(new FileStream(A("log"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            Action<string> log = s => { foreach (var l in (s ?? "").Split('\n')) logW.WriteLine(l.TrimEnd('\r')); Plugin.Log(s); };
            string ok = "FAIL", msg;
            try
            {
                var doc = CoreApp.DocumentManager.MdiActiveDocument;
                FixRelativeXrefs(doc, A("tpldir"), log);
                var o = new SysOpts
                {
                    SysDwg = A("sys"), LegendDwg = A("legend"), Scale = int.TryParse(A("scale"), out var sc) ? sc : 400, Moves = A("move"),
                    SubNo = A("subno"), ListTitle = A("ptitle"), Trade = A("trade"), RevNo = A("revno"), Date = A("date"),
                    Desc = A("desc"), FirstDesc = A("firstdesc"), By = A("by"), ListTpl = A("listtpl"), FormPdf = A("form"), OutPdf = A("out"), HistCsv = A("hist"),
                    Tidy = A("tidy") == "1", Darken = A("darken") == "1", DoLegend = A("legendon") != "0", AlignRef = A("alignref"),
                };
                o.Sheets = SysPack.ReadSheets(doc, null);
                foreach (var t in o.Sheets)
                {
                    var s = sheets.FirstOrDefault(x => x.Length >= 5 && x[1] == t.Layout);
                    if (s == null) { t.On = false; continue; }
                    t.On = s[0] == "1"; t.Number = s[2]; t.Title = s[3]; t.NewRev = s[4];
                }
                log($"出 {o.Sheets.Count(x => x.On)} 张：" + string.Join("、", o.Sheets.Where(x => x.On).Select(x => $"{x.Layout}={x.Number} {(x.NewRev.Length > 0 ? $"v{x.CurRev}→{x.NewRev}" : "版本不改")}")));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(o.OutPdf));
                msg = SysPack.Run(doc, o, log);
                if (msg.StartsWith("系统报审完成"))
                {
                    using (doc.LockDocument()) doc.Database.SaveAs(A("save"), DwgVersion.Current);
                    log("图纸另存：" + A("save"));
                    ok = "OK"; msg = msg + "，图纸 DWG：" + A("save");
                }
                else msg = msg.Replace("\n", " ");
            }
            catch (Exception ex) { msg = "出错：" + ex.Message; Plugin.Log("批量报审后台 " + ex); log(ex.ToString()); }
            logW.Dispose();
            File.WriteAllText(A("result"), ok + "\n" + msg, new UTF8Encoding(false));
        }

        /// <summary>模板复制到别的文件夹后，相对路径的外部参照（图框等）就找不到了：能在模板原文件夹找到的改成绝对路径。</summary>
        static void FixRelativeXrefs(Autodesk.AutoCAD.ApplicationServices.Document doc, string tplDir, Action<string> log)
        {
            if (string.IsNullOrEmpty(tplDir)) return;
            var db = doc.Database; var here = System.IO.Path.GetDirectoryName(db.Filename) ?? "";
            var fix = new ObjectIdCollection(); var names = new List<string>();
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                foreach (ObjectId id in bt)
                {
                    var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    if (!b.IsFromExternalReference || string.IsNullOrEmpty(b.PathName) || System.IO.Path.IsPathRooted(b.PathName)) continue;
                    string a1, a2;
                    try { a1 = System.IO.Path.GetFullPath(System.IO.Path.Combine(here, b.PathName)); a2 = System.IO.Path.GetFullPath(System.IO.Path.Combine(tplDir, b.PathName)); } catch { continue; }
                    if (File.Exists(a1) || !File.Exists(a2)) continue;
                    b.UpgradeOpen(); b.PathName = a2; fix.Add(id); names.Add(b.Name);
                }
                tr.Commit();
                if (fix.Count > 0) db.ReloadXrefs(fix);
            }
            if (fix.Count > 0) log($"外部参照 {string.Join("、", names)} 是相对路径：改成指向模板文件夹里的原文件");
        }

        // ------------------------------------------------------------------ 新建台账（按当前图预填，Excel 直接打开）
        public static string WriteBlank(string path, Autodesk.AutoCAD.ApplicationServices.Document doc)
        {
            var sheets = new List<SysSheet>(); string tpl = "", sys = "";
            if (doc != null && File.Exists(doc.Database.Filename))
            {
                tpl = doc.Database.Filename;
                try { sheets = SysPack.ReadSheets(doc, null); sys = SysPack.Underlay(doc.Database).path; } catch { }
            }
            string Rel(string p) { try { var d = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)); return p.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase) ? p.Substring(d.Length + 1) : p; } catch { return p; } }
            var sysRows = new List<string[]>
            {
                new[] { "系统", "出", "系统DWG", "图例DWG", "报审图框", "报审编号", "标题", "专业", "Rev No", "比例", "修订说明", "输出PDF" },
                new[] { "系统A", "1", Rel(sys), "", Rel(tpl), "", "", "", "", "400", "RE-ISSUED FOR APPROVAL", "" },
            };
            var sheetRows = new List<string[]> { new[] { "系统", "出", "布局", "图号", "图名", "新版本", "视口原中心", "视口新中心" } };
            foreach (var s in sheets) sheetRows.Add(new[] { "系统A", s.On ? "1" : "0", s.Layout, s.Number, s.Title, ExcelSync.NextRev(s.CurRev), "", "" });
            var setRows = new List<string[]>
            {
                new[] { "项", "值", "说明" },
                new[] { "目录模板", "", "目录 Excel 模板（要装 Excel）；空着 = 不要目录页" },
                new[] { "报审表PDF", "", "报审表（Shop Drawing 插页）PDF；空着 = 不要" },
                new[] { "出图日期", DateTime.Today.ToString("dd-MMM-yyyy", IC), "写成 01-Dec-2026；空着 = 当天" },
                new[] { "修订人", "", "修订表里的修订人；空着 = 沿用上一行" },
                new[] { "首版说明", "ISSUED FOR APPROVAL", "修订表第一行的说明" },
                new[] { "出图美化", "1", "1 = Revit 原图先另存「_出图.dwg」美化；0 = 直接用" },
                new[] { "超时分钟", "45", "一个系统超过这么久没做完就强行结束，接着下一个" },
            };
            WriteXlsx(path, new[] { ("系统", sysRows, new[] { 10, 5, 40, 30, 40, 32, 40, 8, 8, 7, 26, 40 }), ("图纸", sheetRows, new[] { 10, 5, 8, 34, 50, 8, 22, 22 }), ("设置", setRows, new[] { 12, 40, 60 }) });
            return path;
        }

        /// <summary>最小的 .xlsx 写入（文字格子 + 列宽 + 冻结表头），不用装 Excel。</summary>
        static void WriteXlsx(string path, IEnumerable<(string name, List<string[]> rows, int[] widths)> sheets)
        {
            var list = sheets.ToList();
            string Esc(string s) => System.Security.SecurityElement.Escape(s ?? "");
            string Col(int c) { var s = ""; c++; while (c > 0) { int m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; } return s; }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)));
            using (var fs = new FileStream(path, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                void Put(string name, string xml) { using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(xml); }
                Put("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                    + string.Concat(list.Select((s, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
                Put("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                Put("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>"
                    + string.Concat(list.Select((s, i) => $"<sheet name=\"{Esc(s.name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
                Put("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                    + string.Concat(list.Select((s, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
                    + $"<Relationship Id=\"rId{list.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
                // 样式 0 = 文字格式（@），1 = 表头加粗灰底
                Put("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"10\"/><name val=\"Microsoft YaHei UI\"/></font><font><b/><sz val=\"10\"/><name val=\"Microsoft YaHei UI\"/></font></fonts><fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE8EEF6\"/></patternFill></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"2\"><xf numFmtId=\"49\" fontId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"49\" fontId=\"1\" fillId=\"2\" applyFont=\"1\" applyFill=\"1\" applyNumberFormat=\"1\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
                for (int i = 0; i < list.Count; i++)
                {
                    var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
                    for (int c = 0; c < list[i].widths.Length; c++) sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{list[i].widths[c]}\" style=\"0\" customWidth=\"1\"/>");
                    sb.Append("</cols><sheetData>");
                    for (int r = 0; r < list[i].rows.Count; r++)
                    {
                        sb.Append($"<row r=\"{r + 1}\">");
                        for (int c = 0; c < list[i].rows[r].Length; c++)
                            sb.Append($"<c r=\"{Col(c)}{r + 1}\" s=\"{(r == 0 ? 1 : 0)}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(list[i].rows[r][c])}</t></is></c>");
                        sb.Append("</row>");
                    }
                    sb.Append("</sheetData></worksheet>");
                    Put($"xl/worksheets/sheet{i + 1}.xml", sb.ToString());
                }
            }
        }
    }

    /// <summary>后台进程的入口命令（只在 accoreconsole 里 NETLOAD 本插件时注册；宿主从内存热加载时不注册任何命令）。</summary>
    public class BatchChildCommand
    {
        [CommandMethod("THLBATCHCHILD", CommandFlags.Session)]
        public static void Run() => Batch.ChildMain();
    }
}
