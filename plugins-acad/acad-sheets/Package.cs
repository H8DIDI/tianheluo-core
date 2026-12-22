// 报审包：图纸目录（套用户自己的 Excel 目录模板，Excel 打成 PDF）+ 报审表（PDF）+ 图纸（各布局打印）→ 合成一个 PDF，书签 = 图号 图名。
// 和井大样报审包同一个结构：目录 → 报审表 → 图纸。
// 目录模板按「标签」找位置，不写死格子：表头找 Title: / Trade: / Submission No: / Rev No:，表格找 No / Drawing Reference Number /
// Drawing Description / Revision（右边写着 0 1 2 3 4 的几列是各版日期；最新版放不下就整体往后挪，挤掉最早的）/ Remarks；中文模板认 序号 / 图号 / 图名 / 版本 / 备注、标题 / 专业 / 报审编号。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Thl.Acad.Sheets
{
    sealed class PackageOpts
    {
        public string ListTemplate = "";   // 目录 Excel 模板（空 = 不要目录页）
        public string FormPdf = "";        // 报审表 PDF（空 = 不要）
        public string OutPdf = "";
        public string Title = "", Trade = "", SubmissionNo = "", RevNo = "";
        public string DateFormat = "dd/MM/yyyy";
        public List<string> Layouts;       // 要出的布局（null = 全部带图签的布局，按选项卡顺序）
        public string HistCsv = "";        // 历史版本表：图号,版次,日期（补图签修订表放不下的早期版本）
    }

    sealed class PackSheet { public string Layout = "", Number = "", Title = "", Rev = "", Date = ""; public ObjectId LayoutId; public Dictionary<int, string> Revs = new Dictionary<int, string>(); }

    static class Package
    {
        /// <summary>从图签（天河落图签 / 布局里的普通文字图签）读出每张图的图号、图名、版本、该版日期。</summary>
        public static List<PackSheet> ReadSheets(Document doc, List<string> only, Action<string> log)
        {
            var rows = ExcelSync.Scan(doc, FrameTemplate.All(), log).Where(r => r.Layout.Length > 0).ToList();
            var list = new List<PackSheet>();
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var ld = (DBDictionary)tr.GetObject(doc.Database.LayoutDictionaryId, OpenMode.ForRead);
                var tabs = Thl.Acad.Sheets.Sheets.Entries(ld).Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead)).Where(l => !l.ModelType).OrderBy(l => l.TabOrder).ToList();
                foreach (var lo in tabs)
                {
                    if (only != null && !only.Contains(lo.LayoutName)) continue;
                    var r = rows.FirstOrDefault(x => x.Layout == lo.LayoutName);
                    if (r == null) { if (only != null) list.Add(new PackSheet { Layout = lo.LayoutName, LayoutId = lo.ObjectId, Title = lo.LayoutName }); continue; }
                    string V(string k) => r.Values.TryGetValue(k, out var v) ? (v ?? "").Replace("\n", " ").Trim() : "";
                    var rev = V("版本");
                    // 该版的日期：修订表里版次 = 当前版本的那一行
                    var date = "";
                    for (int k = 1; k <= 8; k++) if (V($"修订{k}-版次") == rev && rev.Length > 0) date = V($"修订{k}-日期");
                    var ps = new PackSheet { Layout = lo.LayoutName, LayoutId = lo.ObjectId, Number = V("图号"), Title = V("图名"), Rev = rev, Date = date };
                    for (int k = 1; k <= 8; k++) { var rn = RevNo(V($"修订{k}-版次")); var rd = V($"修订{k}-日期"); if (rn >= 0 && rd.Length > 0) ps.Revs[rn] = rd; }
                    list.Add(ps);
                }
                tr.Commit();
            }
            return list;
        }

        public static string Build(Document doc, PackageOpts o, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(o.OutPdf)) throw new InvalidOperationException("没有指定报审 PDF 的保存位置。");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.OutPdf)));
            var tmp = Path.Combine(Path.GetTempPath(), "thl_pack_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp);
            var sheets = ReadSheets(doc, o.Layouts, log);
            MergeHistory(sheets, o.HistCsv, log);
            if (sheets.Count == 0) throw new InvalidOperationException("图里没有找到带图签的布局。");
            log?.Invoke($"图纸 {sheets.Count} 张");

            // 1) 图纸：按布局顺序打成一个 PDF
            var drawingsPdf = Path.Combine(tmp, "drawings.pdf");
            var rows = Thl.Acad.Sheets.Sheets.Read(doc.Database, FrameTemplate.All());
            var plotRows = sheets.Select(s => rows.First(r => r.LayoutId == s.LayoutId)).ToList();
            log?.Invoke(Thl.Acad.Sheets.Sheets.PlotPdf(doc, plotRows, drawingsPdf, null, log));

            // 2) 目录：套 Excel 模板（另存一份填好的 xlsx 放在 PDF 旁边）
            string listPdf = null;
            if (!string.IsNullOrWhiteSpace(o.ListTemplate))
            {
                if (!File.Exists(o.ListTemplate)) throw new InvalidOperationException("找不到目录模板：" + o.ListTemplate);
                var xlsx = Path.Combine(Path.GetDirectoryName(o.OutPdf), Path.GetFileNameWithoutExtension(o.OutPdf) + Path.GetExtension(o.ListTemplate));
                listPdf = Path.Combine(tmp, "list.pdf");
                FillList(o.ListTemplate, xlsx, listPdf, o, sheets, log);
                log?.Invoke("目录 Excel：" + xlsx);
            }
            if (!string.IsNullOrWhiteSpace(o.FormPdf) && !File.Exists(o.FormPdf)) throw new InvalidOperationException("找不到报审表 PDF：" + o.FormPdf);

            // 3) 合并：目录 → 报审表 → 图纸，书签 = 图号 图名
            var outDoc = new PdfDocument();
            int pages = 0;
            void Add(string path, Func<int, string> mark)
            {
                using (var src = PdfReader.Open(path, PdfDocumentOpenMode.Import))
                    for (int i = 0; i < src.PageCount; i++)
                    {
                        var pg = outDoc.AddPage(src.Pages[i]); pages++;
                        var m = mark(i);
                        if (!string.IsNullOrEmpty(m)) outDoc.Outlines.Add(m, pg, true);
                    }
            }
            if (listPdf != null) Add(listPdf, i => i == 0 ? "图纸目录 Drawing List" : null);
            if (!string.IsNullOrWhiteSpace(o.FormPdf)) Add(o.FormPdf, i => i == 0 ? "报审表 Submission Form" : null);
            Add(drawingsPdf, i => i < sheets.Count ? (sheets[i].Number + " " + sheets[i].Title).Trim() : null);
            Directory.CreateDirectory(Path.GetDirectoryName(o.OutPdf));
            outDoc.Save(o.OutPdf);
            try { Directory.Delete(tmp, true); } catch { }
            return $"报审包已生成（{pages} 页：目录{(listPdf != null ? "" : "无")}、报审表{(string.IsNullOrWhiteSpace(o.FormPdf) ? "无" : "")}、图纸 {sheets.Count} 张）：{o.OutPdf}";
        }

        // ------------------------------------------------------------------ Excel 目录（Excel 后台打开模板，填好另存 xlsx，再导出 PDF）
        static void FillList(string template, string xlsxOut, string pdfOut, PackageOpts o, List<PackSheet> sheets, Action<string> log)
        {
            var t = Type.GetTypeFromProgID("Excel.Application");
            if (t == null) throw new InvalidOperationException("这台电脑没装 Excel，做不了目录页。可以先不选目录模板，只合并报审表和图纸。");
            File.Copy(template, xlsxOut, true);
            dynamic xl = null, wb = null;
            try
            {
                xl = Activator.CreateInstance(t);
                xl.Visible = false; xl.DisplayAlerts = false; xl.ScreenUpdating = false;
                wb = xl.Workbooks.Open(xlsxOut);
                dynamic ws = wb.Worksheets[1];
                // 找表头和各列
                int headRow = 0, colNo = 0, colRef = 0, colDesc = 0, colRev0 = 0, colRemark = 0;
                string Cell(int r, int c) { var v = ws.Cells[r, c].Value2; return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim(); }
                for (int r = 1; r <= 40 && headRow == 0; r++)
                    for (int c = 1; c <= 30; c++)
                    {
                        var s = Cell(r, c).ToUpperInvariant();
                        if (s == "NO" || s == "序号") { headRow = r; colNo = c; break; }
                    }
                if (headRow == 0) throw new InvalidOperationException("目录模板里没找到表头（第一列写 No 或 序号 的那一行）。");
                for (int c = 1; c <= 40; c++)
                {
                    var s = Cell(headRow, c).ToUpperInvariant();
                    if (colRef == 0 && (s.Contains("REFERENCE") || s.Contains("DRAWING NO") || s == "图号")) colRef = c;
                    else if (colDesc == 0 && (s.Contains("DESCRIPTION") || s.Contains("TITLE") || s == "图名")) colDesc = c;
                    else if (colRev0 == 0 && (s.Contains("REVISION") || s == "版本")) colRev0 = c + 1;
                    else if (colRemark == 0 && (s.Contains("REMARK") || s == "备注")) colRemark = c;
                }
                if (colRef == 0 || colDesc == 0) throw new InvalidOperationException("目录模板表头里没找到「Drawing Reference Number / 图号」或「Drawing Description / 图名」。");
                // 版本列：Revision 右边连续写着数字（0 1 2 3 4）的格子；放不下最新版本时整体往后挪（挤掉最早的版本），表头数字跟着改
                int nRev = 0, revBase = 0;
                if (colRev0 > 0)
                {
                    while (nRev < 12 && double.TryParse(Cell(headRow, colRev0 + nRev), NumberStyles.Float, CultureInfo.InvariantCulture, out _)) nRev++;
                    if (nRev == 0) nRev = 5;
                    int maxRev = sheets.Select(x => RevNo(x.Rev)).DefaultIfEmpty(0).Max();
                    revBase = Math.Max(0, maxRev - nRev + 1);
                    if (revBase > 0)
                    {
                        for (int k = 0; k < nRev; k++) ws.Cells[headRow, colRev0 + k].Value2 = revBase + k;
                        log?.Invoke($"目录：模板只有 {nRev} 个版本列，最新是第 {maxRev} 版 → 显示第 {revBase}~{revBase + nRev - 1} 版（更早的版本不进目录，图签修订表 / 修订历史里还有）");
                    }
                }
                // 第一行数据：表头下面第一个序号是数字的行（模板里预排好的行）
                int first = headRow + 1;
                while (first < headRow + 10 && !double.TryParse(Cell(first, colNo), out _)) first++;
                if (!double.TryParse(Cell(first, colNo), out _)) first = headRow + 1;
                int last = first;
                while (double.TryParse(Cell(last + 1, colNo), out _) || Cell(last + 1, colRef).Length > 0) last++;
                int have = last - first + 1;
                // 行不够：复制最后一行往下插；多了：删掉多余行
                for (int i = have; i < sheets.Count; i++) { ws.Rows[last].Copy(); ws.Rows[last + 1].Insert(); last++; }
                if (have > sheets.Count && sheets.Count > 0) { ws.Range[ws.Rows[first + sheets.Count], ws.Rows[last]].Delete(); last = first + sheets.Count - 1; }
                for (int i = 0; i < sheets.Count; i++)
                {
                    int r = first + i; var s = sheets[i];
                    ws.Cells[r, colNo].Value2 = i + 1;
                    ws.Cells[r, colRef].Value2 = s.Number;
                    ws.Cells[r, colDesc].Value2 = s.Title;
                    if (colRev0 > 0)
                    {
                        for (int k = 0; k < nRev; k++) ws.Cells[r, colRev0 + k].Value2 = "";
                        int rev = Math.Max(0, RevNo(s.Rev));
                        if (!s.Revs.ContainsKey(rev)) s.Revs[rev] = s.Date;
                        foreach (var kv in s.Revs.Where(x => x.Key >= revBase && x.Key < revBase + nRev && x.Key <= rev))
                        {
                            var d = ParseDate(kv.Value) ?? (kv.Key == rev ? DateTime.Today : (DateTime?)null);
                            if (d == null) continue;
                            ws.Cells[r, colRev0 + kv.Key - revBase].NumberFormat = "@";
                            ws.Cells[r, colRev0 + kv.Key - revBase].Value2 = d.Value.ToString(o.DateFormat, CultureInfo.InvariantCulture);
                        }
                    }
                }
                // 表头：标题 / 专业 / 报审编号 / 版本（在标签右边那格）
                void Put(string[] labels, string value)
                {
                    if (string.IsNullOrEmpty(value)) return;
                    for (int r = 1; r < headRow; r++)
                        for (int c = 1; c <= 30; c++)
                        {
                            var s = Cell(r, c).TrimEnd(':', '：').Trim().ToUpperInvariant();
                            if (!labels.Contains(s)) continue;
                            dynamic m = ws.Cells[r, c].MergeArea;
                            int vc = (int)m.Column + (int)m.Columns.Count;
                            ws.Cells[r, vc].NumberFormat = "@";   // 「04」之类按文字写，不让 Excel 变成 4
                            ws.Cells[r, vc].Value2 = value;
                            return;
                        }
                }
                Put(new[] { "TITLE", "标题", "图集名称" }, o.Title);
                Put(new[] { "TRADE", "专业" }, o.Trade);
                Put(new[] { "SUBMISSION NO", "报审编号", "提交编号" }, o.SubmissionNo);
                Put(new[] { "REV NO", "REV", "版本号" }, o.RevNo);
                ws.PageSetup.PrintArea = "$A$1:$" + ColName(Math.Max(colRemark + 1, colRev0 + Math.Max(nRev, 5))) + "$" + last;
                wb.Save();
                wb.ExportAsFixedFormat(0, pdfOut);
            }
            finally
            {
                try { wb?.Close(false); } catch { }
                try { xl?.Quit(); } catch { }
                if (wb != null) Marshal.ReleaseComObject(wb);
                if (xl != null) Marshal.ReleaseComObject(xl);
            }
        }

        static string ColName(int c) { var s = ""; while (c > 0) { int m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; } return s; }

        internal static int RevNo(string s)
        {
            s = (s ?? "").Trim();
            if (int.TryParse(s, out var v)) return v;
            return s.Length == 1 && char.IsLetter(s[0]) ? char.ToUpperInvariant(s[0]) - 'A' : -1;
        }

        /// <summary>历史版本表（CSV：图号,版次,日期），补图签修订表里放不下的早期版本日期。</summary>
        static void MergeHistory(List<PackSheet> sheets, string csv, Action<string> log)
        {
            if (string.IsNullOrEmpty(csv) || !System.IO.File.Exists(csv)) return;
            int n = 0;
            foreach (var line in System.IO.File.ReadAllLines(csv))
            {
                var p = line.Split(','); if (p.Length < 3) continue;
                var s = sheets.FirstOrDefault(x => string.Equals(x.Number, p[0].Trim(), StringComparison.OrdinalIgnoreCase));
                int rn = RevNo(p[1]); if (s == null || rn < 0 || s.Revs.ContainsKey(rn)) continue;
                s.Revs[rn] = p[2].Trim(); n++;
            }
            log?.Invoke($"历史版本表补了 {n} 个早期版本日期");
        }

        static DateTime? ParseDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            string[] f = { "dd-MMM-yyyy", "d-MMM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "yyyy-M-d", "dd.MM.yyyy", "yyyy/MM/dd" };
            return DateTime.TryParseExact(s.Trim(), f, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateTime?)null;
        }
    }
}
