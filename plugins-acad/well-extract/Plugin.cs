// 天河落 · 井信息提取（well-extract）：从市政图里按图层读出井编号、坐标、井参数，按井号顺序导出 Excel。只读，不改图。
// 参数（THLRUN well-extract?k=v;...）给批处理 / 自动测试：numlayers=a|b  paramlayers=c|d  symlayers=e  radius=5  out=<路径.xlsx>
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

namespace Thl.Acad.Wells
{
    public class Plugin
    {
        static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD");
        static readonly string LogFile = Path.Combine(Root, "logs", "well-extract.log");
        static readonly string SettingsFile = Path.Combine(Root, "settings", "well-extract.txt");
        static void Log(string s) { try { Directory.CreateDirectory(Path.GetDirectoryName(LogFile)); File.AppendAllText(LogFile, $"{DateTime.Now:MM-dd HH:mm:ss} {s}\n"); } catch { } }

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            try
            {
                if (doc == null) return "井信息提取：请先打开图纸。";
                List<Txt> texts; List<Sym> syms;
                using (doc.LockDocument()) Read(doc.Database, out texts, out syms);
                if (texts.Count == 0) return "井信息提取：模型空间里没有文字。";
                var o = new WellOptions();
                string outPath = Args.S(args, "out");
                if (outPath.Length > 0)
                {
                    foreach (var l in Args.S(args, "numlayers").Split('|').Where(x => x.Length > 0)) o.NumberLayers.Add(l);
                    foreach (var l in Args.S(args, "paramlayers").Split('|').Where(x => x.Length > 0)) o.ParamLayers.Add(l);
                    foreach (var l in Args.S(args, "symlayers").Split('|').Where(x => x.Length > 0)) o.SymbolLayers.Add(l);
                    o.Radius = Args.D(args, "radius", 0);
                }
                else
                {
                    if (Ui.IsConsole) return "井信息提取：无界面运行时需要参数 out=<路径.xlsx>。";
                    if (!Dialog(doc, texts, syms, o)) return "井信息提取：已取消。";
                }
                var rows = WellRules.Extract(texts, syms, o);
                if (rows.Count == 0)
                {
                    var msg = "井信息提取：选的编号图层里没有找到像井号的文字（格式：" + o.Pattern + "）。";
                    if (outPath.Length == 0) MessageBox.Show(msg, "天河落 · 井信息提取");
                    return msg;
                }
                if (outPath.Length == 0)
                {
                    using (var d = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = Path.GetFileNameWithoutExtension(doc.Name) + $"_井信息_{DateTime.Now:yyyyMMdd_HHmm}.xlsx" })
                    {
                        if (d.ShowDialog() != DialogResult.OK) return "井信息提取：已取消。";
                        outPath = d.FileName;
                    }
                }
                WellRules.WriteXlsx(outPath, "井信息", WellRules.Table(rows));
                var onSym = rows.Count(r => r.OnSymbol);
                var dup = rows.GroupBy(r => r.No).Count(g => g.Count() > 1);
                var res = $"井信息提取：{rows.Count} 口井（{onSym} 口对上了井符号），已导出 {outPath}" + (dup > 0 ? $"\n注意：{dup} 个井号在图上出现了不止一次，表里都列出来了。" : "");
                Log(Path.GetFileName(doc.Name) + " " + res);
                if (Args.S(args, "out").Length == 0)
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + outPath + "\""); } catch { }
                    MessageBox.Show(res + "\n\n只读，没改图。坐标是图上坐标（图形单位）；图上写了 X= / Y= 的坐标另列在「坐标X / 坐标Y」。", "天河落 · 井信息提取");
                }
                return res;
            }
            catch (Exception ex) { Log("出错 " + ex); return "井信息提取出错：" + ex.Message; }
        }

        static void Read(Database db, out List<Txt> texts, out List<Sym> syms)
        {
            texts = new List<Txt>(); syms = new List<Sym>();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null) continue;
                    if (e is DBText t) texts.Add(new Txt { S = t.TextString, Layer = t.Layer, X = t.Position.X, Y = t.Position.Y, H = t.Height });
                    else if (e is MText m)
                    {
                        string s; try { s = m.Text; } catch { s = m.Contents; }
                        foreach (var line in s.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
                            texts.Add(new Txt { S = line, Layer = m.Layer, X = m.Location.X, Y = m.Location.Y, H = m.TextHeight });
                    }
                    else if (e is Circle c) syms.Add(new Sym { Layer = c.Layer, Name = "圆", X = c.Center.X, Y = c.Center.Y });
                    else if (e is BlockReference br)
                    {
                        var sym = new Sym { Layer = br.Layer, X = br.Position.X, Y = br.Position.Y };
                        try { sym.Name = br.IsDynamicBlock ? ((BlockTableRecord)tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead)).Name : br.Name; } catch { sym.Name = br.Name; }
                        foreach (ObjectId aid in br.AttributeCollection)
                            if (tr.GetObject(aid, OpenMode.ForRead) is AttributeReference a && !a.Invisible)
                            {
                                sym.Attrs[a.Tag] = a.TextString;
                                texts.Add(new Txt { S = a.TextString, Layer = a.Layer, X = a.Position.X, Y = a.Position.Y, H = a.Height });
                            }
                        syms.Add(sym);
                    }
                }
                tr.Commit();
            }
        }

        static IEnumerable<string> LoadList(string key)
        {
            try
            {
                foreach (var ln in File.ReadAllLines(SettingsFile, Encoding.UTF8))
                    if (ln.StartsWith(key + "="))
                        return key == "pattern" ? new[] { ln.Substring(key.Length + 1) } : ln.Substring(key.Length + 1).Split('|').Where(x => x.Length > 0);
            }
            catch { }
            return null;
        }

        static bool Dialog(Document doc, List<Txt> texts, List<Sym> syms, WellOptions o)
        {
            var tlayers = texts.GroupBy(t => t.Layer).Select(g => (g.Key, g.Count())).OrderBy(x => x.Key).ToList();
            var slayers = syms.GroupBy(s => s.Layer).Select(g => (g.Key, g.Count())).OrderBy(x => x.Key).ToList();
            var f = Ui.NewForm("天河落 · 井信息提取", 820, 560);
            f.FormBorderStyle = FormBorderStyle.Sizable;
            Ui.Label(f, "从市政图读出每口井的编号、坐标和参数，按井号顺序导出 Excel。先勾选图层（括号里是这层的文字/符号数量）。只读，不改图。", 14, 10, 790, SystemColors.GrayText);
            CheckedListBox List(string title, int x, IEnumerable<(string, int)> items, IEnumerable<string> saved, Func<string, bool> guess)
            {
                Ui.Label(f, title, x, 52);
                var lb = new CheckedListBox { Left = x, Top = 74, Width = 255, Height = 330, CheckOnClick = true, IntegralHeight = false };
                var sv = saved?.ToList();
                foreach (var (name, n) in items)
                {
                    var on = sv != null ? sv.Contains(name) : guess(name);
                    lb.Items.Add(new LayerItem { Name = name, Count = n }, on);
                }
                f.Controls.Add(lb);
                return lb;
            }
            bool Has(string n, params string[] k) => k.Any(x => n.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
            var lbNum = List("① 井编号所在图层", 14, tlayers, LoadList("num"), n => Has(n, "编号", "井号", "NUM", "NO"));
            var lbPar = List("② 井参数所在图层（标高、井深、管径…）", 280, tlayers, LoadList("param"), n => Has(n, "标高", "参数", "井深", "管径", "坐标", "TEXT", "标注"));
            var lbSym = List("③ 井符号图层（块/圆，可不选）", 546, slayers, LoadList("sym"), n => Has(n, "井", "WELL", "MH"));
            Ui.Label(f, "井号格式（正则）：", 14, 420);
            var tPat = new TextBox { Left = 130, Top = 416, Width = 360, Text = LoadList("pattern")?.FirstOrDefault() ?? o.Pattern };
            f.Controls.Add(tPat);
            Ui.Label(f, "参数归属半径（图形单位，0=自动）：", 510, 420);
            var tRad = Ui.Num(f, 0, 730, 423, 70);
            Ui.Label(f, "排序：", 14, 456);
            var cbSort = new ComboBox { Left = 130, Top = 452, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            cbSort.Items.AddRange(new object[] { "井号", "从左到右", "从下到上" });
            cbSort.SelectedIndex = 0;
            f.Controls.Add(cbSort);
            Ui.Label(f, "参数文字归到半径内最近的井；认得出的（X=、Y=、地面/井底标高、井深、DN/D 管径、i= 坡度、井尺寸、井类型）各成一列，其余放「附近文字」列；井块的属性也各成一列。", 14, 486, 790, SystemColors.GrayText);
            var ok = Ui.Btn(f, "提取并导出", 600, 520, 110); ok.DialogResult = DialogResult.OK; f.AcceptButton = ok;
            var ca = Ui.Btn(f, "取消", 716, 520, 90); ca.DialogResult = DialogResult.Cancel;
            foreach (Control c in new Control[] { ok, ca }) c.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            while (true)
            {
                if (Ui.Show(f, "well-extract") != DialogResult.OK) return false;
                try { new System.Text.RegularExpressions.Regex(tPat.Text); }
                catch { MessageBox.Show("井号格式不是有效的正则表达式。", "天河落 · 井信息提取"); continue; }
                if (lbNum.CheckedItems.Count == 0) { MessageBox.Show("至少勾选一个井编号图层。", "天河落 · 井信息提取"); continue; }
                break;
            }
            foreach (LayerItem it in lbNum.CheckedItems) o.NumberLayers.Add(it.Name);
            foreach (LayerItem it in lbPar.CheckedItems) o.ParamLayers.Add(it.Name);
            foreach (LayerItem it in lbSym.CheckedItems) o.SymbolLayers.Add(it.Name);
            if (o.SymbolLayers.Count == 0) o.SymbolLayers.Add("\u0000没有选井符号图层");
            o.Pattern = tPat.Text; o.Radius = Ui.Val(tRad, 0); o.Sort = (string)cbSort.SelectedItem;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
                File.WriteAllLines(SettingsFile, new[]
                {
                    "num=" + string.Join("|", o.NumberLayers), "param=" + string.Join("|", o.ParamLayers),
                    "sym=" + string.Join("|", lbSym.CheckedItems.Cast<LayerItem>().Select(i => i.Name)), "pattern=" + o.Pattern,
                }, new UTF8Encoding(false));
            }
            catch { }
            return true;
        }

        class LayerItem
        {
            public string Name; public int Count;
            public override string ToString() => $"{Name}（{Count}）";
        }
    }
}
