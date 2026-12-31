using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using KaifaTools.DuctRoute;
using KaifaTools.DuctSnap;
using KaifaTools.Kit;
using KaifaTools.MepOpening;
using KaifaTools.WellDepth;

namespace KaifaTools
{
    // mono 没有 Control.DeviceDpi，截图时不放大
    internal static class DpiFit { public static void Apply(Form f) { } public static float Scale(Control c) => 1f; }
}

internal static class Program
{
    private static string _out = ""; private static int _bad;
    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x)));
    private static void Check(string what, bool ok) { if (!ok) { _bad++; Console.WriteLine("没过：" + what); } }

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args.Length > 0 ? args[0] : "shots"; Directory.CreateDirectory(_out); Application.EnableVisualStyles();
        Shot("open", () => new OpeningForm(null));
        Shot("snap", () =>
        {
            var r = new SnapReport(); r.Rows.AddRange(Enumerable.Range(0, 9).Select(i => new SnapRow { BankId = 41000 + i, EndIndex = i % 2, BankFamily = "TELCO 排管 2x3", WellId = 52000 + i, WellFamily = "ELE-TELCO 井", Kind = i % 3 == 0 ? SnapKind.Trim : SnapKind.Extend, MoveMm = 120 + i * 35, Status = i == 4 ? "需人工" : i == 7 ? "已贴合" : "可修改", Checked = i != 4 && i != 7, Action = i % 3 == 0 ? "修剪" : "延伸到内壁", LengthMm = 8200 + i * 40, Note = i == 4 ? "离内壁太远，超过设置的长度" : "" }));
            return new DuctSnapForm(r);
        }, f =>
        {
            var g = All(f).OfType<DataGridView>().First(); var go = All(f).OfType<Button>().First(b => b.Text.StartsWith("贴合")); Check("贴合按钮上的数 " + go.Text, go.Text == "贴合 7 个");
            g.Rows[0].Cells[0].Value = false; Check("勾能写回清单", !((SnapRow)g.Rows[0].DataBoundItem).Checked); Check("表格能改勾", !g.ReadOnly && !g.Columns[0].ReadOnly && g.Columns[1].ReadOnly);
        });
        Shot("route", () => new DuctRouteForm(new RouteRules(), 12), f => ((DuctRouteForm)f).ShowResult(Enumerable.Range(0, 8).Select(i => new Bank { Id = 41000 + i, Kind = "TELCO", Family = "TELCO 排管 2x3", L = 12 + i, O0 = 2.1, O1 = 2.0, Z0 = i % 2 == 0 ? 1.7 : 2.1, Z1 = i % 2 == 0 ? 1.6 : 2.0, Status = i == 3 ? "仍有碰撞" : i % 2 == 0 ? "已避开" : "覆土不足" }).ToList(), "完成：8 根排管，改 4 根；仍有碰撞 1 根，覆土不足 3 根。用时 12 秒。确认后点「写入 Revit」。"));
        foreach (int p in new[] { 1, 2 }) Shot("route" + p, () => new DuctRouteForm(new RouteRules(), 12), f => All(f).OfType<TabControl>().First().SelectedIndex = p);
        Shot("well", () => new ReviewForm(Enumerable.Range(0, 9).Select(i => new WellRow(new WellResult { Id = 52000 + i, Mark = "J-" + i, Family = "ELE-TELCO 井 1200", System = WellSystem.Telco, OffsetMm = -200, LowestPipeMm = -2100 - i * 30, CurBottomMm = -1900, NewBottomMm = -2200 - i * 30, CurDepthMm = 1700, NewDepthMm = 2000 + i * 30, Status = i == 2 ? WellStatus.Review : i == 5 ? WellStatus.Ok : WellStatus.Adjust, Note = i == 2 ? "最低管比次低管低超过设置的数" : "" })).ToList(), new DepthRules(), null, "规则.json", new List<string>(), 3, "范围：全模型（检查 9 口井）"));
        foreach (var (n, c) in new[] { ("clips-open", OpenClips.All), ("clips-snap", SnapClips.All), ("clips-route", RouteClips.All), ("clips-well", WellClips.All) }) Sheet(n, c);
        Console.WriteLine(_bad == 0 ? "OK" : _bad + " bad"); return _bad;
    }

    private static void Sheet(string name, Clip[] clips)
    {
        float[] at = { 0.2f, 0.45f, 0.7f, 0.97f }; using var b = new Bitmap(290 * at.Length, 134 * clips.Length); using var g = Graphics.FromImage(b); g.Clear(Color.White); g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < clips.Length; i++) for (int j = 0; j < at.Length; j++) { g.ResetTransform(); g.TranslateTransform(290 * j, 134 * i); g.FillRectangle(Brushes.WhiteSmoke, 0, 0, 280, 124); clips[i].Draw(new Stage(g), at[j]); }
        b.Save(Path.Combine(_out, name + ".png"), ImageFormat.Png);
    }

    private static void Shot(string name, Func<Form> make, Action<Form>? act = null)
    {
        try
        {
            using var f = make(); foreach (var g in All(f).OfType<DataGridView>()) g.ColumnHeadersDefaultCellStyle.Font = g.DefaultCellStyle.Font = Ui.Font;   // mono 不会自己取窗口字体
            f.StartPosition = FormStartPosition.Manual; f.Location = Point.Empty; f.Show(); foreach (var d in All(f).OfType<DemoBox>()) d.Still = 0.75f; act?.Invoke(f); for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
            using var b = new Bitmap(f.Width, f.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(Point.Empty, Point.Empty, f.Size); b.Save(Path.Combine(_out, name + ".png"), ImageFormat.Png); f.Close();
        }
        catch (Exception ex) { _bad++; Console.WriteLine(name + ": " + ex); }
    }
}
