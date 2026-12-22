// 「批量报审」窗口：选台账 → 预检（列出所有问题）→ 确认后一个系统一个系统在后台跑 → 汇总。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Application = System.Windows.Forms.Application;
using Color = System.Drawing.Color;
using Font = System.Drawing.Font;

namespace Thl.Acad.Sheets
{
    sealed class BatchForm : Form
    {
        readonly Document _doc;
        readonly Dictionary<string, string> _st;
        readonly TextBox _tbLedger = new TextBox();
        readonly TextBox _log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, BackColor = Color.White, Font = new Font("Microsoft YaHei UI", 9f) };
        readonly Button _bCheck, _bGo, _bStop, _bClose, _bOut;
        bool _busy, _stop;
        string _lastOut = "";

        const string Help =
@"批量报审：一份 Excel 台账，所有系统一次跑完，每个系统出一个可以直接提交的报审 PDF。

台账（点「新建台账…」按当前图生成一份，Excel 直接改）
  「系统」表，一行一个系统：
    系统        名字，随便起（强电、弱电、给水……），不能重复
    出          1 = 这次出，0 = 这次不出（空着 = 出）
    系统DWG     Revit 导出的这个系统的平面 DWG（共享坐标）
    图例DWG     Revit 图例视图导出的 DWG（只取最左一栏）；空着 = 不放图例
    报审图框    视口排好的报审图框 DWG（建议每个系统一份）。每次复制一份来做，原文件不动
    报审编号    目录、PDF 文件名用；Rev No = 这次报审的版本号（如 04，Excel 里要写成文字：前面加 ' ）
    标题 / 专业 目录表头
    比例        详图统一比例，默认 400
    修订说明    修订表新加那一行的说明，默认 RE-ISSUED FOR APPROVAL
    输出PDF     PDF 存到哪（文件或文件夹）；空着 = 台账旁边「报审包\报审编号.pdf」
  「图纸」表，一行一张图：系统 / 出 / 布局 / 图号 / 图名 / 新版本
    布局 = 报审图框里的布局选项卡名；只出列出来的图；新版本写「+1」= 当前版本加一，空着 = 版本不改
    视口原中心 / 视口新中心（可选）：模板里某张图视口没对准，填新中心「x,y」（模型坐标）；
      这张图有好几个主视口时再填原中心，只挪那一个
  「设置」表（可选）：项 / 值，所有系统共用（目录模板、报审表PDF、出图日期、修订人、超时分钟……）

点「开始」
  先预检（缺文件、图号重复、日期看不懂、PDF 正被打开……全部列出来），确认后才开始。
  每个系统在后台单独开一个 AutoCAD（看不见窗口）跑：出图美化 → 套底图 → 统一比例 → 图例 → 图签 → 报审包。
  某个系统出错会记下来，接着跑下一个；最后给汇总（台账旁边也存一份）。
  输出 PDF 旁边还有：同名 .dwg（这次的报审图纸）、同名 .xlsx（目录）、.修订历史.csv。

下次报审
  把「报审图框」改成这次输出的 .dwg，修订表就接着往下记。";

        public BatchForm(Document doc, Dictionary<string, string> st)
        {
            _doc = doc; _st = st;
            Text = "天河落 · 批量报审（Excel 台账 → 每个系统一个报审 PDF）"; Font = new Font("Microsoft YaHei UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96f, 96f);
            ClientSize = new Size(980, 640); MinimumSize = new Size(760, 480); StartPosition = FormStartPosition.CenterScreen; MinimizeBox = false; ShowInTaskbar = false;

            var tip = new Label
            {
                Left = 12, Top = 10, Width = 852, Height = 40, BackColor = Color.FromArgb(235, 244, 255), ForeColor = Color.FromArgb(20, 60, 120), Padding = new Padding(6, 4, 6, 4),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Text = "① 第一次用点「新建台账…」，在 Excel 里每个系统填一行、每张图填一行　② 选好台账点「预检」看缺什么\n③ 点「开始」：每个系统在后台单独跑，出错的跳过接着跑，最后给汇总。你开着的图不会被改。",
            };
            Controls.Add(tip);
            var bHelp = Ui.Btn(this, "详细说明", 874, 16, 94); bHelp.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bHelp.Click += (_, __) => MessageBox.Show(this, Help, "批量报审 · 使用说明");

            Ui.Label(this, "台账 Excel", 12, 66);
            _tbLedger.SetBounds(90, 62, 560, 24); _tbLedger.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _tbLedger.Text = st.TryGetValue("bt.ledger", out var lp) ? lp : "";
            Controls.Add(_tbLedger);
            var bBrowse = Ui.Btn(this, "浏览…", 656, 60, 70); bBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bBrowse.Click += (_, __) => { using (var d = new OpenFileDialog { Filter = "台账|*.xlsx;*.xlsm;*.csv|所有文件|*.*", FileName = _tbLedger.Text }) if (d.ShowDialog(this) == DialogResult.OK) { _tbLedger.Text = d.FileName; Check(); } };
            var bNew = Ui.Btn(this, "新建台账…", 732, 60, 100); bNew.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bNew.Click += (_, __) => NewLedger();
            var bOpen = Ui.Btn(this, "用 Excel 打开", 838, 60, 130); bOpen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bOpen.Click += (_, __) => { if (File.Exists(_tbLedger.Text.Trim())) try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_tbLedger.Text.Trim()) { UseShellExecute = true }); } catch { } };

            _log.SetBounds(12, 98, 956, 490); _log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(_log);

            int by = 598;
            _bOut = Ui.Btn(this, "打开输出文件夹", 12, by, 130); _bOut.Anchor = AnchorStyles.Bottom | AnchorStyles.Left; _bOut.Enabled = false;
            _bOut.Click += (_, __) => { if (Directory.Exists(_lastOut)) try { System.Diagnostics.Process.Start("explorer.exe", "\"" + _lastOut + "\""); } catch { } };
            _bCheck = Ui.Btn(this, "预检", 584, by, 90); _bCheck.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _bGo = Ui.Btn(this, "开始", 680, by, 110); _bGo.Anchor = AnchorStyles.Bottom | AnchorStyles.Right; _bGo.Font = new Font(Font, FontStyle.Bold);
            _bStop = Ui.Btn(this, "停止", 796, by, 80); _bStop.Anchor = AnchorStyles.Bottom | AnchorStyles.Right; _bStop.Enabled = false;
            _bClose = Ui.Btn(this, "关闭", 882, by, 86); _bClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _bCheck.Click += (_, __) => Check();
            _bGo.Click += (_, __) => Go();
            _bStop.Click += (_, __) => { _stop = true; _bStop.Enabled = false; Say("收到停止：当前这个系统做完就停。"); };
            _bClose.Click += (_, __) => Close();
            FormClosing += (s, e) => { if (_busy) { e.Cancel = true; MessageBox.Show(this, "正在跑，先点「停止」等当前系统做完。", "批量报审"); } else Remember(); };
            Shown += (_, __) => { if (File.Exists(_tbLedger.Text.Trim())) Check(); else Say("还没有台账：点「新建台账…」按当前图生成一份，或「浏览…」选已有的。"); };
        }

        void Remember() { _st["bt.ledger"] = _tbLedger.Text.Trim(); Plugin.SaveSettings(_st); }

        void Say(string s) { _log.AppendText(s.Replace("\r", "").Replace("\n", Environment.NewLine) + Environment.NewLine); Application.DoEvents(); }

        void NewLedger()
        {
            var def = Path.Combine(Path.GetDirectoryName(_doc?.Database.Filename ?? "") ?? "", "报审台账.xlsx");
            using (var d = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = Path.GetFileName(def), InitialDirectory = Path.GetDirectoryName(def) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Batch.WriteBlank(d.FileName, _doc);
                    _tbLedger.Text = d.FileName; Remember();
                    Say("台账已生成：" + d.FileName + "\n（「系统」表按当前图填了一行，「图纸」表列出了当前图的布局，新版本已经 +1。改好保存后点「预检」。）");
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(d.FileName) { UseShellExecute = true }); } catch { }
                }
                catch (Exception ex) { MessageBox.Show(this, "台账生成失败：" + ex.Message, "批量报审", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
        }

        (Ledger, List<BatchItem>) Check()
        {
            var path = _tbLedger.Text.Trim();
            _log.Clear();
            if (path.Length == 0) { Say("先选台账。"); return (null, null); }
            Remember();
            Cursor = Cursors.WaitCursor;
            try
            {
                Say("预检：" + path);
                var L = Batch.Read(path);
                var items = Batch.Check(L, Say);
                Say("");
                Say(Batch.Describe(L, items));
                int ok = items.Count(i => i.Errors.Count == 0);
                Say("");
                Say(L.Errors.Count > 0 ? "台账本身有问题，先改台账。" : ok == items.Count ? $"全部 {ok} 个系统都可以跑，点「开始」。" : $"{ok} 个系统可以跑，{items.Count - ok} 个有问题（开始时会跳过）。");
                return (L, items);
            }
            catch (Exception ex) { Say("预检出错：" + ex.Message); Plugin.Log(ex.ToString()); return (null, null); }
            finally { Cursor = Cursors.Default; }
        }

        void Go()
        {
            var (L, items) = Check();
            if (L == null || L.Errors.Count > 0 || items == null) { MessageBox.Show(this, "台账有问题，看下面的列表改好再开始。", "批量报审", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var ok = items.Where(i => i.Errors.Count == 0).ToList(); var bad = items.Where(i => i.Errors.Count > 0).ToList();
            if (ok.Count == 0) { MessageBox.Show(this, "没有能跑的系统：每个都有问题，看下面的列表。", "批量报审", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var msg = $"开始跑 {ok.Count} 个系统：{string.Join("、", ok.Select(i => i.Name))}\n每个大约 1~3 分钟（大图更久），期间 AutoCAD 会比较忙。";
            if (bad.Count > 0) msg += $"\n\n这 {bad.Count} 个有问题，跳过：{string.Join("、", bad.Select(i => i.Name))}";
            int warns = ok.Sum(i => i.Warns.Count);
            if (warns > 0) msg += $"\n\n还有 {warns} 条提示（列在下面，不挡路）。";
            if (MessageBox.Show(this, msg + "\n\n开始吗？", "批量报审", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            _busy = true; _stop = false;
            _bGo.Enabled = _bCheck.Enabled = _bClose.Enabled = false; _bStop.Enabled = true;
            string summary;
            try { summary = Batch.Run(L, items, Say, () => { Application.DoEvents(); return _stop; }); }
            catch (Exception ex) { summary = "批量报审出错：" + ex.Message; Plugin.Log(ex.ToString()); }
            finally { _busy = false; _bGo.Enabled = _bCheck.Enabled = _bClose.Enabled = true; _bStop.Enabled = false; }
            Say("");
            Say(summary);
            _lastOut = items.Where(i => i.Ok).Select(i => Path.GetDirectoryName(i.Pdf)).FirstOrDefault() ?? "";
            _bOut.Enabled = Directory.Exists(_lastOut);
            var icon = items.All(i => i.Ok) ? MessageBoxIcon.Information : MessageBoxIcon.Warning;
            if (_bOut.Enabled)
            {
                if (MessageBox.Show(this, summary + "\n\n打开输出文件夹吗？", "批量报审 · 完成", MessageBoxButtons.YesNo, icon) == DialogResult.Yes)
                    try { System.Diagnostics.Process.Start("explorer.exe", "\"" + _lastOut + "\""); } catch { }
            }
            else MessageBox.Show(this, summary, "批量报审 · 完成", MessageBoxButtons.OK, icon);
        }
    }
}
