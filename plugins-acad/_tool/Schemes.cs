// 天河落 · AutoCAD 工具框架：每个功能的「参数方案」。把填好的参数起个名字存下来，换项目一键换回；文件可以拷给同事。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Thl.Acad
{
    static class Schemes
    {
        const string Ext = ".txt";
        static string Dir(string id, string act) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", "参数方案", "CAD", id, act);
        static string Enc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n");
        static string Dec(string s) { var b = new StringBuilder(); for (int i = 0; i < s.Length; i++) { if (s[i] == '\\' && i + 1 < s.Length) { i++; b.Append(s[i] == 'n' ? '\n' : s[i]); } else b.Append(s[i]); } return b.ToString(); }

        public static string Write(IDictionary<string, string> v) => string.Join("\r\n", v.Select(p => p.Key + "=" + Enc(p.Value)));
        public static Dictionary<string, string> Read(string text)
        {
            var d = new Dictionary<string, string>();
            foreach (var l in text.Replace("\r", "").Split('\n')) { int k = l.IndexOf('='); if (k > 0) d[l.Substring(0, k)] = Dec(l.Substring(k + 1)); }
            return d;
        }

        /// <summary>在按钮下面弹出方案菜单。换了参数就调 reload。</summary>
        public static void Menu(Form f, Button at, string id, Act act, Vals v, Action reload)
        {
            var dir = Dir(id, act.Id); var m = new ContextMenuStrip();
            void Guard(Action a) { try { a(); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { MessageBox.Show(f, "方案没存取成功：" + x.Message, "参数方案"); } }
            void Use(Dictionary<string, string> d) { foreach (var q in act.F) if (d.TryGetValue(q.Key, out var s)) v.D[q.Key] = s; reload(); }
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + Ext).OrderBy(x => x).ToList() : new List<string>();
            foreach (var x in files) { var p = x; m.Items.Add(Path.GetFileNameWithoutExtension(p), null, (_, __) => Guard(() => Use(Read(File.ReadAllText(p))))); }
            if (files.Count == 0) m.Items.Add(new ToolStripMenuItem("还没有存过方案") { Enabled = false });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("把现在的参数存为方案…", null, (_, __) => Guard(() =>
            {
                var name = Ask(f, "方案名称", act.Name); if (name == null) return;
                foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                var p = Path.Combine(dir, name + Ext);
                if (File.Exists(p) && MessageBox.Show(f, $"已经有「{name}」，要换成现在的参数吗？", "参数方案", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                Directory.CreateDirectory(dir); File.WriteAllText(p, Write(act.F.ToDictionary(q => q.Key, q => v.S(q.Key))), Encoding.UTF8);
            }));
            if (files.Count > 0)
            {
                var del = new ToolStripMenuItem("删除方案"); m.Items.Add(del);
                foreach (var x in files) { var p = x; del.DropDownItems.Add(Path.GetFileNameWithoutExtension(p), null, (_, __) => Guard(() => { if (MessageBox.Show(f, $"删除方案「{Path.GetFileNameWithoutExtension(p)}」？", "参数方案", MessageBoxButtons.YesNo) == DialogResult.Yes) File.Delete(p); })); }
                m.Items.Add("打开方案文件夹", null, (_, __) => System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""));
            }
            m.Items.Add("恢复默认参数", null, (_, __) => { foreach (var q in act.F) v.D[q.Key] = q.Def; reload(); });
            m.Closed += (_, __) => f.BeginInvoke((Action)m.Dispose);
            m.Show(at, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        static string Ask(Form owner, string label, string def)
        {
            using (var f = new Form { Text = "参数方案", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, Font = owner.Font, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96f, 96f), ClientSize = new Size(320, 108) })
            {
                var t = new TextBox { Left = 14, Top = 34, Width = 292, Text = def };
                var ok = new Button { Text = "保存", Left = 124, Top = 70, Width = 88, Height = 28, DialogResult = DialogResult.OK };
                var no = new Button { Text = "取消", Left = 218, Top = 70, Width = 88, Height = 28, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { new Label { Text = label, Left = 12, Top = 12, AutoSize = true }, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
                return f.ShowDialog(owner) == DialogResult.OK && t.Text.Trim().Length > 0 ? t.Text.Trim() : null;
            }
        }
    }
}
