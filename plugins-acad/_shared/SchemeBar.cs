// 天河落 · AutoCAD 插件共用：设置窗底部的「参数方案」条。把一窗参数存成名字，换项目时一键换回；可导出给同事。
// 不引用 AutoCAD 类型。按控件旁边的文字认参数，插件以后加减参数，旧方案照样能用，对不上的会说出来。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Thl.Acad
{
    static class SchemeBar
    {
        const string T = "参数方案", Opened = "（打开时的参数）", Head = "天河落参数方案", BarName = "thlSchemeBar";
        const int H = 38;

        /// <summary>带参数方案的窗口（Ui.Show 的窗口名）。结果清单、图集管理这类窗口不加。</summary>
        static readonly string[] On =
        {
            "text-tools", "block-tools", "quantity", "layer-std", "line-tools", "long-section", "dwg-compare", "batch-files", "point-mark",
            "dwg-tidy", "dwg-slim", "dwg-audit", "frame-plot", "well-extract", "dwg-underlay",
        };

        static string Dir(string id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", "参数方案", "CAD", id);

        public static void Attach(Form f, string id)
        {
            if (!On.Contains(id) || f.Controls.ContainsKey(BarName)) return;      // 有的插件关了会再弹同一个窗口，只加一次
            var fields = Fields(f);
            if (fields.Count < 3) return;
            var k = f.AutoScaleDimensions.Width > 0 ? f.AutoScaleDimensions.Width / 96f : 1f;      // 窗口可能已经按屏幕缩放过
            int S(int v) => (int)Math.Round(v * k);

            // 原来的内容整体放进一个同样大小的面板，锚定关系不变，下面加一条
            var old = f.ClientSize;
            var min = f.MinimumSize;
            var body = new Panel { Size = old, Location = Point.Empty };
            var focus = f.ActiveControl;
            f.SuspendLayout(); body.SuspendLayout();
            foreach (var c in f.Controls.Cast<Control>().ToList()) body.Controls.Add(c);          // 顺序就是层次，按原顺序搬
            f.MinimumSize = Size.Empty;
            f.ClientSize = new Size(old.Width, old.Height + S(H));
            if (!min.IsEmpty) f.MinimumSize = new Size(min.Width, min.Height + S(H));
            body.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            f.Controls.Add(body);
            var bar = new Panel { Name = BarName, Left = 0, Top = old.Height, Width = old.Width, Height = S(H), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            f.Controls.Add(bar);
            bar.Controls.Add(new Label { Left = 0, Top = 0, Width = old.Width, Height = 1, BackColor = SystemColors.ControlDark, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top });
            bar.Controls.Add(new Label { Text = T, Left = S(14), Top = S(11), AutoSize = true });
            var cb = new ComboBox { Left = S(76), Top = S(7), Width = S(190), DropDownStyle = ComboBoxStyle.DropDownList };
            bar.Controls.Add(cb);
            Button Btn(string t, int x, int w) { var b = new Button { Text = t, Left = S(x), Top = S(5), Width = S(w), Height = S(27) }; bar.Controls.Add(b); return b; }
            var bSave = Btn("存为方案…", 274, 84); var bDel = Btn("删除", 362, 52); var bIn = Btn("导入…", 418, 56); var bOut = Btn("导出…", 478, 56);
            body.ResumeLayout(false); f.ResumeLayout(false);
            if (focus != null) f.ActiveControl = focus;

            var first = Read(fields); var busy = false;
            void Fill(string sel)
            {
                busy = true;
                cb.Items.Clear(); cb.Items.Add(Opened);
                foreach (var n in Names(id)) cb.Items.Add(n);
                cb.SelectedIndex = Math.Max(0, sel == null ? 0 : cb.Items.IndexOf(sel));
                bDel.Enabled = bOut.Enabled = cb.SelectedIndex > 0;
                busy = false;
            }
            void Say(string s) => MessageBox.Show(f, s, T);
            void Use(Dictionary<string, string> v)
            {
                var miss = Write(fields, v);
                if (miss.Count > 0) Say("方案已换上，下面几项没换成（图里没有这个选项，或这一版插件没有这一项）：\n" + string.Join("\n", miss.Take(12)));
            }
            cb.SelectedIndexChanged += (_, __) =>
            {
                if (busy) return;
                bDel.Enabled = bOut.Enabled = cb.SelectedIndex > 0;
                if (cb.SelectedIndex == 0) { Write(fields, first); return; }
                try { Use(Load(FileOf(id, cb.Text))); } catch (Exception ex) { Say("读不了这个方案：" + ex.Message); }
            };
            bSave.Click += (_, __) =>
            {
                var n = AskName(f, cb.SelectedIndex > 0 ? cb.Text : "");
                if (n == null) return;
                if (File.Exists(FileOf(id, n)) && MessageBox.Show(f, "已经有方案「" + n + "」，用现在的参数替换它吗？", T, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                try { Save(FileOf(id, n), id, Read(fields)); Fill(n); } catch (Exception ex) { Say("存不了：" + ex.Message); }
            };
            bDel.Click += (_, __) =>
            {
                if (MessageBox.Show(f, "删除方案「" + cb.Text + "」？窗口里现在的参数不变。", T, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                try { File.Delete(FileOf(id, cb.Text)); Fill(null); } catch (Exception ex) { Say("删不了：" + ex.Message); }
            };
            bOut.Click += (_, __) =>
            {
                using (var d = new SaveFileDialog { Filter = "参数方案|*.txt", FileName = id + "-" + cb.Text + ".txt" })
                    if (d.ShowDialog(f) == DialogResult.OK) try { File.Copy(FileOf(id, cb.Text), d.FileName, true); } catch (Exception ex) { Say("导不出：" + ex.Message); }
            };
            bIn.Click += (_, __) =>
            {
                using (var d = new OpenFileDialog { Filter = "参数方案|*.txt" })
                {
                    if (d.ShowDialog(f) != DialogResult.OK) return;
                    try
                    {
                        var v = Load(d.FileName, out var from);
                        if (from != id) { Say(from == null ? "这不是天河落导出的参数方案。" : "这是「" + from + "」的方案，不能用在这个插件里。"); return; }
                        var n = Path.GetFileNameWithoutExtension(d.FileName);
                        if (n.StartsWith(id + "-")) n = n.Substring(id.Length + 1);
                        if (File.Exists(FileOf(id, n)) && MessageBox.Show(f, "已经有方案「" + n + "」，用导入的替换它吗？", T, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                        Save(FileOf(id, n), id, v); Fill(n); Use(v);
                    }
                    catch (Exception ex) { Say("读不了这个文件：" + ex.Message); }
                }
            };
            Fill(null);
        }

        // ── 参数的读和写 ─────────────────────────────

        /// <summary>窗口里能存进方案的控件，键是「页名/分组/旁边的文字」。</summary>
        public static List<KeyValuePair<string, Control>> Fields(Control root)
        {
            var r = new List<KeyValuePair<string, Control>>(); var seen = new Dictionary<string, int>();
            void Walk(Control p, string pre)
            {
                foreach (var c in p.Controls.Cast<Control>().OrderBy(c => c.Top / 12).ThenBy(c => c.Left))
                {
                    if (c is TabPage || c is GroupBox) { Walk(c, pre + Clean(c.Text) + "/"); continue; }
                    var edit = c is TextBox t && !t.ReadOnly || c is ComboBox || c is NumericUpDown;
                    if (edit || c is CheckBox || c is RadioButton || c is DataGridView g && g.AllowUserToAddRows && !g.ReadOnly)
                    {
                        var key = pre + (c is CheckBox || c is RadioButton ? Clean(c.Text) : LabelOf(c));
                        seen.TryGetValue(key, out var n); seen[key] = n + 1;
                        r.Add(new KeyValuePair<string, Control>(n == 0 ? key : key + "#" + (n + 1), c));
                    }
                    else if (c.HasChildren) Walk(c, pre);
                }
            }
            Walk(root, "");
            return r;
        }

        static string Clean(string s) => Regex.Replace(Regex.Replace(s ?? "", @"\d+", "#"), @"[\s=]+", " ").Trim();

        /// <summary>左边同一行最近的文字；没有就找右边、正上方的。</summary>
        static string LabelOf(Control c)
        {
            var ls = c.Parent.Controls.OfType<Label>().Where(l => l.Text.Trim().Length > 0).ToList();
            bool Row(Label l) => l.Top < c.Bottom && l.Top + Math.Min(l.Height, 24) > c.Top;
            var a = ls.Where(l => Row(l) && l.Left < c.Left).OrderByDescending(l => l.Left).FirstOrDefault()
                 ?? ls.Where(l => Row(l) && l.Left >= c.Right).OrderBy(l => l.Left).FirstOrDefault()
                 ?? ls.Where(l => l.Bottom <= c.Top + 4 && l.Left < c.Right && l.Right > c.Left).OrderByDescending(l => l.Bottom).FirstOrDefault();
            var s = a == null ? c.GetType().Name : Clean(a.Text);
            return s.Length > 40 ? s.Substring(0, 40) : s;
        }

        static bool IsPath(string s) => Regex.IsMatch(s, @"^\s*([A-Za-z]:[\\/]|\\\\)");

        public static Dictionary<string, string> Read(List<KeyValuePair<string, Control>> fs)
        {
            var d = new Dictionary<string, string>();
            foreach (var f in fs)
            {
                var c = f.Value; string v = null;
                if (c is CheckBox k) v = k.Checked ? "1" : "0";
                else if (c is RadioButton r) v = r.Checked ? "1" : "0";
                else if (c is NumericUpDown n) v = n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                else if (c is DataGridView g) v = string.Join("\n", g.Rows.Cast<DataGridViewRow>().Where(w => !w.IsNewRow).Select(w => string.Join("\t", w.Cells.Cast<DataGridViewCell>().Select(x => Convert.ToString(x.Value).Replace("\t", " ").Replace("\n", " ")))));
                else if (!IsPath(c.Text)) v = c.Text;                 // 文件位置跟着项目走，不进方案
                if (v != null) d[f.Key] = v;
            }
            return d;
        }

        /// <summary>写回窗口，返回没写成的参数名。写两遍：有的下拉换了会重置别的参数。</summary>
        public static List<string> Write(List<KeyValuePair<string, Control>> fs, Dictionary<string, string> d)
        {
            var miss = new List<string>();
            for (int pass = 0; pass < 2; pass++)
            {
                miss = d.Keys.Where(k => fs.All(f => f.Key != k)).ToList();
                foreach (var f in fs)
                {
                    if (!d.TryGetValue(f.Key, out var v)) continue;
                    var c = f.Value;
                    if (c is CheckBox k) k.Checked = v == "1";
                    else if (c is RadioButton r) { if (v == "1") r.Checked = true; }
                    else if (c is NumericUpDown n) { if (decimal.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) && m >= n.Minimum && m <= n.Maximum) n.Value = m; else miss.Add(f.Key); }
                    else if (c is ComboBox b)
                    {
                        if (b.DropDownStyle != ComboBoxStyle.DropDownList) { b.Text = v; continue; }
                        var i = b.Items.Cast<object>().ToList().FindIndex(o => b.GetItemText(o) == v);
                        if (i >= 0) b.SelectedIndex = i; else if (v.Length > 0) miss.Add(f.Key + "：" + v);
                    }
                    else if (c is DataGridView g)
                    {
                        g.Rows.Clear();
                        foreach (var ln in v.Split('\n').Where(x => x.Length > 0)) g.Rows.Add(ln.Split('\t').Take(g.Columns.Count).Cast<object>().ToArray());
                    }
                    else c.Text = v;
                }
            }
            return miss;
        }

        // ── 方案文件：第一行「天河落参数方案 <插件>」，后面一行一个参数 ──────────

        static string FileOf(string id, string name) => Path.Combine(Dir(id), name + ".txt");

        static IEnumerable<string> Names(string id)
        {
            try { return Directory.Exists(Dir(id)) ? Directory.GetFiles(Dir(id), "*.txt").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x, StringComparer.CurrentCulture).ToArray() : new string[0]; }
            catch { return new string[0]; }
        }

        static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n").Replace("\t", "\\t").Replace("=", "\\e");
        static string Un(string s) => Regex.Replace(s, @"\\(.)", m => m.Groups[1].Value == "n" ? "\n" : m.Groups[1].Value == "t" ? "\t" : m.Groups[1].Value == "e" ? "=" : m.Groups[1].Value);

        public static void Save(string file, string id, Dictionary<string, string> d)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, new[] { Head + " " + id }.Concat(d.Select(p => Esc(p.Key) + "=" + Esc(p.Value))), new UTF8Encoding(true));
        }

        static Dictionary<string, string> Load(string file) => Load(file, out _);

        public static Dictionary<string, string> Load(string file, out string id)
        {
            var ls = File.ReadAllLines(file, Encoding.UTF8); var d = new Dictionary<string, string>();
            id = ls.Length > 0 && ls[0].StartsWith(Head + " ") ? ls[0].Substring(Head.Length + 1).Trim() : null;
            foreach (var ln in ls.Skip(1)) { var i = ln.IndexOf('='); if (i > 0) d[Un(ln.Substring(0, i))] = Un(ln.Substring(i + 1)); }
            return d;
        }

        static string AskName(Form owner, string def)
        {
            using (var w = Ui.NewForm("存为参数方案", 330, 104))
            {
                w.StartPosition = FormStartPosition.CenterParent;
                Ui.Label(w, "方案名", 14, 22);
                var t = new TextBox { Left = 66, Top = 19, Width = 250, Text = def }; w.Controls.Add(t);
                var ok = Ui.Btn(w, "保存", 128, 62); var no = Ui.Btn(w, "取消", 226, 62);
                no.DialogResult = DialogResult.Cancel; w.AcceptButton = ok; w.CancelButton = no;
                string r = null;
                ok.Click += (_, __) =>
                {
                    var n = t.Text.Trim();
                    if (n.Length == 0 || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { MessageBox.Show(w, "填一个名字，不要用 \\ / : * ? \" < > |。", T); return; }
                    r = n; w.DialogResult = DialogResult.OK;
                };
                return w.ShowDialog(owner) == DialogResult.OK ? r : null;
            }
        }
    }
}
