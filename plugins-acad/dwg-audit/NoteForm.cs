// 天河落 · 规范审图：写批注的窗口。不引用 AutoCAD 类型。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Thl.Acad.Audit
{
    sealed class NoteForm
    {
        public enum Do { Close, Draw, List }
        public Do Action; public string Text = "", Major = "", By = "", LibFile = ""; public double H; public int Next = 1;
        const string T = "天河落 · 手动批注"; List<(string major, string text)> _all = new List<(string, string)>();

        public Form Create()
        {
            var f = Ui.NewForm(T, 640, 460); var gray = SystemColors.GrayText;
            Ui.Label(f, $"意见（会写成「批{Next} …」）", 14, 14); var tx = new TextBox { Left = 14, Top = 36, Width = 612, Height = 74, Multiline = true, ScrollBars = ScrollBars.Vertical, Text = Text }; f.Controls.Add(tx);
            Ui.Label(f, "专业", 14, 126); var mj = new ComboBox { Left = 50, Top = 122, Width = 100, Text = Major }; f.Controls.Add(mj); Ui.Label(f, "提出人", 168, 126); var by = new TextBox { Left = 216, Top = 123, Width = 110, Text = By }; f.Controls.Add(by); Ui.Label(f, "字高", 346, 126); var h = Ui.Num(f, H, 382, 126, 60); Ui.Label(f, "0 = 按现在屏幕显示的大小", 450, 126, 0, gray);
            Ui.Label(f, "常用意见，双击填上去", 14, 162); Ui.Label(f, "找", 390, 162); var key = new TextBox { Left = 412, Top = 159, Width = 214 }; f.Controls.Add(key); var lb = new ListBox { Left = 14, Top = 186, Width = 612, Height = 192, IntegralHeight = false, HorizontalScrollbar = true }; f.Controls.Add(lb); var shown = new List<(string major, string text)>();
            void Fill() { shown = Phrases.Find(_all, mj.Text.Trim(), key.Text); lb.BeginUpdate(); lb.Items.Clear(); foreach (var p in shown) lb.Items.Add(p.major + "：" + p.text); lb.EndUpdate(); }
            void Load() { try { _all = Phrases.Parse(File.Exists(LibFile) ? File.ReadAllLines(LibFile, Encoding.UTF8) : Phrases.Default); } catch (Exception ex) { MessageBox.Show(f, "常用意见读不了：" + ex.Message, T); } var s = mj.Text; mj.Items.Clear(); foreach (var m in _all.Select(p => p.major).Where(m => m != "通用").Distinct()) mj.Items.Add(m); mj.Text = s; Fill(); }
            bool Ensure() { try { if (!File.Exists(LibFile)) { Directory.CreateDirectory(Path.GetDirectoryName(LibFile)); File.WriteAllLines(LibFile, Phrases.Default, new UTF8Encoding(true)); } return true; } catch (Exception ex) { MessageBox.Show(f, "写不了常用意见文件：" + ex.Message, T); return false; } }
            key.TextChanged += (_, __) => Fill(); mj.TextChanged += (_, __) => Fill(); lb.DoubleClick += (_, __) => { if (lb.SelectedIndex >= 0) { tx.Text = tx.Text.Trim().Length == 0 ? shown[lb.SelectedIndex].text : tx.Text.TrimEnd() + "\r\n" + shown[lb.SelectedIndex].text; } };
            var add = Ui.Btn(f, "记住这条意见", 14, 386, 110); add.Click += (_, __) => { var s = tx.Text.Replace("\r\n", " ").Trim(); if (s.Length == 0 || !Ensure()) return; if (_all.Any(p => p.text == s)) { MessageBox.Show(f, "已经有这条了。", T); return; } File.AppendAllText(LibFile, "\r\n" + (mj.Text.Trim().Length > 0 ? mj.Text.Trim() : "通用") + "：" + s, new UTF8Encoding(false)); Load(); };
            var ed = Ui.Btn(f, "编辑常用意见…", 130, 386, 116); ed.Click += (_, __) => { if (!Ensure()) return; try { System.Diagnostics.Process.Start("notepad.exe", "\"" + LibFile + "\""); } catch (Exception ex) { MessageBox.Show(f, ex.Message, T); } }; var rl = Ui.Btn(f, "重新读", 252, 386, 70); rl.Click += (_, __) => Load(); Ui.Label(f, "记事本里一行一条，存盘后点「重新读」。", 332, 392, 0, gray);
            void Go(Do a) { Text = tx.Text.Trim(); Major = mj.Text.Trim(); By = by.Text.Trim(); H = Math.Max(0, Ui.Val(h, 0)); if (a == Do.Draw && Text.Length == 0) { MessageBox.Show(f, "先写意见。", T); return; } Action = a; f.DialogResult = DialogResult.OK; f.Close(); }
            var li = Ui.Btn(f, "批注清单…", 14, 424, 110); li.Click += (_, __) => Go(Do.List); var ok = Ui.Btn(f, "在图上框位置…", 404, 424, 120); ok.Font = new Font(ok.Font, FontStyle.Bold); ok.Click += (_, __) => Go(Do.Draw); var cl = Ui.Btn(f, "关闭", 532, 424, 94); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl; Load(); return f;
        }

        public static Form Files(IEnumerable<string> init, out Func<List<string>> files)
        {
            var f = Ui.NewForm("汇总多张图的批注", 620, 330); Ui.Label(f, "加文件或文件夹，也可以直接拖进来。只读，不改图。", 14, 12); var b = new FileBox(f, 14, 40, 592, 236, init); files = () => b.Files; var ok = Ui.Btn(f, "汇总…", 410, 290, 96); ok.Click += (_, __) => { if (b.Files.Count > 0) { f.DialogResult = DialogResult.OK; f.Close(); } }; var ca = Ui.Btn(f, "取消", 512, 290, 94); ca.DialogResult = DialogResult.Cancel; f.CancelButton = ca; return f;
        }
    }
}
