// 天河落 · 图纸集批量改（sheet-set）：用 AutoCAD 自带的图纸集接口（AcSmComponents）读写 DST。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;

namespace Thl.Acad.SheetSet
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "sheet-set"; protected override string Name => "图纸集批量改"; protected override string Note => "改之前会备份 DST 文件。别人正开着这个图纸集时改不了。";
        const string Dst = "图纸集|*.dst"; sealed class Sh { public dynamic O; public string Sub = "", No = "", Title = "", Desc = "", File = "", Layout = ""; }

        static dynamic New(string cls)
        {
            int major = Autodesk.AutoCAD.ApplicationServices.Application.Version.Major; foreach (var id in new[] { $"AcSmComponents.{cls}.{major}", "AcSmComponents." + cls }) { var t = Type.GetTypeFromProgID(id); if (t != null) return Activator.CreateInstance(t); } throw new ToolMsg("这台电脑上的 AutoCAD 没有图纸集组件（LT 版和部分精简安装没有）。");
        }
        /// <summary>打开图纸集，加锁，做事，存盘。write=false 时只读。</summary>
        static T Open<T>(string file, bool write, Func<object, T> f)
        {
            var mgr = New("AcSmSheetSetMgr"); dynamic db = null; bool mine = false; try
            {
                try { db = mgr.FindOpenDatabase(file); } catch (COMException) { } if (db == null) { db = mgr.OpenDatabase(file, false); mine = true; } if (write) { try { db.LockDb(db); } catch (COMException) { throw new ToolMsg("图纸集正被别人用着，锁不上。让对方先关掉。"); } } bool ok = false; try { object ss = db.GetSheetSet(); T r = f(ss); ok = true; return r; } finally { if (write) db.UnlockDb(db, ok); }
            }
            catch (COMException x) { throw new ToolMsg("图纸集接口出错：" + x.Message); }
            finally { if (mine && db != null) try { mgr.Close(db); } catch (COMException) { } }
        }
        static List<Sh> All(object ss)
        {
            var l = new List<Sh>(); void Walk(dynamic s, string path) { dynamic e = s.GetSheetEnumerator(); e.Reset(); for (dynamic c = e.Next(); c != null; c = e.Next()) { string t = c.GetTypeName(); if (t == "AcSmSubset") { string n = c.GetName(); Walk(c, path == "" ? n : path + "\\" + n); } else if (t == "AcSmSheet") { var x = new Sh { O = c, Sub = path, No = c.GetNumber() ?? "", Title = c.GetTitle() ?? "", Desc = c.GetDesc() ?? "" }; dynamic y = c.GetLayout(); if (y != null) { x.File = y.ResolveFileName() ?? ""; if (x.File == "") x.File = y.GetFileName() ?? ""; x.Layout = y.GetName() ?? ""; } l.Add(x); } } } Walk(ss, ""); return l;
        }
        static void Backup(string f) => File.Copy(f, Files.Free(Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + ".THL备份-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dst")));
        static readonly string[] Head = { "编号", "新编号", "图名", "新图名", "说明", "子集", "图纸文件", "布局", "文件在不在" };

        /// <summary>先列清单，再改编号和图名。</summary>
        string Change(string file, Func<List<Sh>, List<(Sh S, string No, string Title)>> plan) => Open(file, true, ss =>
        {
            var l = plan(All(ss)).Where(x => x.No != x.S.No || x.Title != x.S.Title).ToList(); if (l.Count == 0) return "没有要改的。"; var rows = l.Select(x => new PickRow { Cells = new[] { x.S.No, x.No, x.S.Title, x.Title }, Tag = x }).ToList(); if (!Quiet) { var p = new PickList { Title = Title, Head = "勾上的会改。只改图纸集里的编号和图名，图框里用字段引用的，更新字段后会跟着变。", Columns = new[] { ("编号", 100), ("改成", 100), ("图名", 280), ("改成", 280) }, Rows = rows, Buttons = { ("改图纸集", true) } }; using (var f = p.Create()) if (Ui.Show(f, Id + "-list") != DialogResult.OK) throw new OperationCanceledException(); }
            Backup(file); int n = 0; foreach (var r in rows.Where(r => r.On)) { var (s, no, t) = ((Sh, string, string))r.Tag; if (no != s.No) s.O.SetNumber(no); if (t != s.Title) s.O.SetTitle(t); n++; } return $"改了 {n} 张。";
        });

        protected override void Define()
        {
            Add("list", "导出图纸目录", "把图纸集里的编号、图名、说明、子集、文件和布局存成 Excel，找不到的文件会标出来。改「新编号」「新图名」两列后可以再写回。", v => { var l = Open(v.S("f"), false, ss => All(ss)); var rows = new List<string[]> { Head }; rows.AddRange(l.Select(x => new[] { x.No, x.No, x.Title, x.Title, x.Desc, x.Sub, x.File, x.Layout, File.Exists(x.File) ? "在" : "找不到" })); if (Quiet) return $"{l.Count} 张。"; var o = SaveTo("Excel|*.xlsx", Path.GetFileNameWithoutExtension(v.S("f")) + "-目录"); SaveXlsx(o, new XlsxLite.OutSheet { Name = "图纸目录", Rows = rows.Select(r => r.Cast<object>().ToList()).ToList() }); Files.Reveal(o); return $"{l.Count} 张，{l.Count(x => !File.Exists(x.File))} 张的文件找不到。\n{o}"; }).Open("f", "图纸集", Dst);
            Add("back", "用 Excel 改编号和图名", "读上一步导出的 Excel，按「新编号」「新图名」改回图纸集。", v => { var x = Excel(v.S("x"), 9, 0, false); if (x.Count == 0 || x[0].Length < 8 || x[0][1] != Head[1]) throw new ToolMsg("这个 Excel 不是「导出图纸目录」存的那种，列对不上。"); var m = x.Skip(1).Where(r => r.Length >= 8).GroupBy(r => (r[6] + "|" + r[7]).ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()); return Change(v.S("f"), l => l.Select(s => m.TryGetValue((s.File + "|" + s.Layout).ToLowerInvariant(), out var r) ? (s, r[1], r[3]) : (s, s.No, s.Title)).ToList()); }).Open("f", "图纸集", Dst).Open("x", "Excel", "Excel|*.xlsx");
            Add("num", "重新编号、换图名里的字", "按图纸集里的先后重新编号；可以每个子集各编各的；图名里的字也能一起换。", v =>
            {
                var sw = v.Lines("r").Select(r => { int k = r.IndexOf('='); if (k <= 0) throw new ToolMsg($"「{r}」要写成 原来=换成。"); return (A: r.Substring(0, k), B: r.Substring(k + 1)); }).ToList(); return Change(v.S("f"), l => { var cnt = new Dictionary<string, int>(); return l.Select(s => { string no = s.No, t = s.Title; if (v.B("n") && (v.S("sub").Trim() == "" || s.Sub.IndexOf(v.S("sub").Trim(), StringComparison.OrdinalIgnoreCase) >= 0)) { var key = v.B("each") ? s.Sub : ""; cnt.TryGetValue(key, out int i); cnt[key] = i + 1; no = v.S("p") + (v.I("st") + i).ToString("D" + v.I("d")); } foreach (var (a, b) in sw) t = t.Replace(a, b); return (s, no, t); }).ToList(); });
            }).Open("f", "图纸集", Dst).Bool("n", "重新编号", true).Text("p", "编号前缀", "建施-").If(v => v.B("n")).Num("st", "从几开始", 1, 0).If(v => v.B("n")).Num("d", "几位数", 2, 1, 6).If(v => v.B("n")).Bool("each", "每个子集重新从头编", false).If(v => v.B("n")).Text("sub", "只编哪个子集", "", "空着是全部").If(v => v.B("n")).Memo("r", "图名换字：原来=换成，一行一条", "", 3);
            Add("make", "用一批图建图纸集", "把很多 DWG 的布局放进图纸集，没有这个 DST 就新建。编号和图名从布局名或文件名里拆：第一个空格前面是编号。", v =>
            {
                var fs = v.Lines("fs").Where(x => File.Exists(x) && x.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)).ToList(); if (fs.Count == 0) throw new ToolMsg("没有 DWG 文件。"); var items = new List<(string F, string L)>(); var bad = new List<string>(); foreach (var f in fs) try { using (var s = new SideDb(f, false)) using (var tr = s.Db.TransactionManager.StartOpenCloseTransaction()) foreach (var y in ((DBDictionary)tr.GetObject(s.Db.LayoutDictionaryId, OpenMode.ForRead)).Cast<DBDictionaryEntry>().Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead)).Where(y => !y.ModelType).OrderBy(y => y.TabOrder)) items.Add((f, y.LayoutName)); } catch (Exception x) { bad.Add(Path.GetFileName(f) + "：" + x.Message); }
                if (items.Count == 0) throw new ToolMsg("这些图里没有布局。图纸集只能放布局，模型空间的图框不行。"); var dst = v.S("d").Trim(); if (dst == "") dst = Quiet ? throw new ToolMsg("要写 d=图纸集路径。") : SaveTo(Dst, "图纸集"); if (!dst.EndsWith(".dst", StringComparison.OrdinalIgnoreCase)) dst += ".dst"; if (File.Exists(dst)) Backup(dst); else { var mgr = New("AcSmSheetSetMgr"); try { dynamic nd = mgr.CreateDatabase(dst, "", true); nd.LockDb(nd); nd.GetSheetSet().SetName(Path.GetFileNameWithoutExtension(dst)); nd.UnlockDb(nd, true); mgr.Close(nd); } catch (COMException x) { throw new ToolMsg("新建图纸集没成功：" + x.Message); } }
                return Open(dst, true, ss0 =>
                {
                    dynamic ss = ss0;                     var have = new HashSet<string>(All(ss0).Select(x => (x.File + "|" + x.Layout).ToLowerInvariant())); var subs = new Dictionary<string, dynamic>(); dynamic en = ss.GetSheetEnumerator(); en.Reset(); for (dynamic c = en.Next(); c != null; c = en.Next()) if (c.GetTypeName() == "AcSmSubset") subs[(string)c.GetName()] = c; int n = 0, skip = 0;
                    foreach (var (f, y) in items) { if (have.Contains((f + "|" + y).ToLowerInvariant())) { skip++; continue; } dynamic to = ss; if (v.B("sub")) { var k = Path.GetFileName(Path.GetDirectoryName(f)); if (!subs.TryGetValue(k, out to)) subs[k] = to = ss.CreateSubset(k, ""); } dynamic r = New("AcSmAcDbLayoutReference"); r.InitNew(to); r.SetFileName(f); r.SetName(y); dynamic sh = to.ImportSheet(r); to.InsertComponentAfter(sh, null); var (no, t) = SheetRules.Cut(v.I("nm") == 0 ? y : Path.GetFileNameWithoutExtension(f)); if (no != "") sh.SetNumber(no); sh.SetTitle(t); n++; }
                    return $"加了 {n} 张到\n{dst}" + (skip > 0 ? $"\n{skip} 张本来就在里面。" : "") + (bad.Count > 0 ? "\n打不开的：\n" + string.Join("\n", bad) : "");
                });
            }).Files("fs", "图纸，按要的先后", "CAD 图纸|*.dwg", 6).Text("d", "图纸集 .dst 的路径", "", "空着就问；写已有的就往里加").Choice("nm", "编号和图名来自", new[] { "布局名", "文件名" }).Bool("sub", "每个文件夹一个子集", false);
        }
    }
}
