using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KaifaTools.BankBuild;
using KaifaTools.Cable3d;
using KaifaTools.Kit;
using KaifaTools.MepClash;
using KaifaTools.MepOptimize;
using KaifaTools.PitEarth;
using KaifaTools.StairQuick;
using KaifaTools.StairRebar;
using KaifaTools.SteelDetail;
using KaifaTools.StudFrame;
using KaifaTools.SweepBuild;
using KaifaTools.TrussBuild;

namespace KaifaTools
{
    // mono 没有 Control.DeviceDpi，截图时不放大
    internal static class DpiFit { public static void Apply(Form f) { } public static float Scale(Control c) => 1f; }
}

namespace KaifaTools.Kit
{
    // 正式插件里这两个在 KitCore.cs（要引用 Revit），这里用替身
    internal sealed class KitException : Exception { public KitException(string m) : base(m) { } }
    internal sealed class Owner : IWin32Window { public static readonly Owner Me = new Owner(); public IntPtr Handle => IntPtr.Zero; }
}

internal static class Program
{
    private static int _bad;
    private static string _out = "";

    [STAThread]
    private static int Main(string[] args)
    {
        _out = args.Length > 0 ? args[0] : "shots"; Directory.CreateDirectory(_out); Application.EnableVisualStyles();
        var sec = new ISec { H = 500, B = 200, Tw = 10, Tf = 16 };
        foreach (int s in Enumerable.Range(0, TrussMath.Shapes.Length)) foreach (int w in Enumerable.Range(0, TrussMath.Webs.Length)) Shot($"truss-{s}{w}", () => TrussPreview.Make(s, w, 24000, 8, 1500, 800, 0, s == 0 && w == 0 ? 3 : 1, 6000));
        Shot("stair-two", () => StairPreview.Make(true, 3600, 1200, 100, 1200, 1200, 280, 165, true, true)); Shot("stair-one", () => StairPreview.Make(false, 3000, 1200, 100, 1200, 300, 280, 165, false, true));
        Shot("bank-grid", () => BankPreview.Make(true, 150, 2, 3, 200, 200, true, 80, 0)); Shot("bank-trefoil", () => BankPreview.Make(false, 150, 1, 2, 200, 450, true, 80, 300)); Shot("bank-bare", () => BankPreview.Make(true, 150, 3, 4, 200, 200, false, 80, 500));
        Shot("stud-wall", () => StudPreview.Wall(75, 45, 0.6, 400, 40, 1200, false)); Shot("stud-wood", () => StudPreview.Wall(89, 38, 1, 400, 38, 0, true)); Shot("stud-ceil", () => StudPreview.Ceil(400, 50, 19, 1000, 15, 50, 200, 1000, 500, 8, true));
        Shot("steel-rib", () => SteelPreview.Ribs(sec, 1500, 10, 5, 25, 0, false, new[] { 750.0 })); Shot("steel-ribs", () => SteelPreview.Ribs(sec, 6000, 10, 5, 25, 1, true, new[] { 300.0, 1800, 3300, 4800 })); Shot("steel-plate", () => SteelPreview.EndPlate(sec, 1500, 16, 50, 0, 3, 100, 60, 22, 0));
        Shot("sweep-box", () => SweepPreview.Make(Sections.Box(new[] { 3000.0, 1500 }.ToList(), 2500, 300, 300, 300, 250, 150, 0), false)); Shot("sweep-wall", () => SweepPreview.Make(Sections.Cantilever(3000, 1000, 600, 1500, 350, 200, 350), true));
        Shot("rebar", () => StairRebarPreview.Make(3600, 1200, 120, Math.Atan(165 / 280.0), 15, 12, 8, 150, 200, 250, 150, 0.25)); Shot("pit", () => PitPreview.Make(3000, 300, 0.33, 1.2, false));
        var cs = CableMath.Parse(new[] { "WDZ-YJY 4x185+1x95, 58, 2", "WDZ-YJY 5x16, 24, 4" }); Shot("cable-tray", () => CablePreview.Make(cs, true, 200, 100, 2, 5)); Shot("cable-pipe", () => CablePreview.Make(CableMath.Parse(new[] { "BV 4, 5, 5" }), false, 25, 25, 1.5, 0));
        Fails("stair", () => StairPreview.Make(true, -1, 1200, 100, 1200, 1200, 280, 165, true, true)); Fails("bank", () => BankPreview.Make(true, 300, 2, 3, 200, 200, true, 80, 0)); Fails("plate", () => SteelPreview.EndPlate(sec, 1500, 16, 0, 0, 30, 100, 60, 22, 0)); Fails("cable", () => CablePreview.Make(new List<Cable>(), true, 200, 100, 2, 5));
        Shot("mep-before", () => Mep(new Opt(), true)); Shot("mep-after", () => Mep(new Opt(), false)); Shot("mep-90", () => Mep(new Opt { Angle = 90, Prefer = 2 }, false)); Fails("mep-order", () => Mep(new Opt { Order = "消防" }, false));
        Window("window-load", LoadAsk(), f => { foreach (var b in All(f).OfType<Button>().Where(b => b.Text == "载入族…").Take(1)) b.PerformClick(); var cs = All(f).OfType<ComboBox>().ToList(); bool ok = cs.Count == 2 && cs[0].Text == "自己的灯 : A" && cs.All(c => c.Items.Count == 2 && c.SelectedIndex == 0); if (!ok) _bad++; Console.WriteLine((ok ? "通过" : "失败") + " 载入族后同一份清单的两行都能选"); });
        Window("window0", TrussAsk()); var (rs, ss) = MepData(); Window("window-mep", OptAsk.Make("管综自动优化", "选了 7 根横管，附近还有 0 根没选中的管线、2 个梁柱板和管件设备当障碍（含链接）。只上下翻弯，不改平面位置。").Preview(a => { var sv = new Solver(rs, ss, OptAsk.Get(a)); return OptPreview.Make(sv, sv.Go(), a.I("view") == 1); }));
        Window("howto", HowTo.Make("示例工具", DemoClips()), f => { var d = All(f).OfType<DemoBox>().First(); d.Still = 0.75f; });
        var help = OptAsk.Make("管综自动优化", "带「怎么用」按钮。").Help(DemoClips()); Window("window-help", help);
        Window("clash", ClashWin()); Window("clash-empty", ClashWin(false)); Window("clash-set", ClashOpt.Window());
        foreach (var i in Enumerable.Range(0, ClashClips.All.Length)) Window("clash-howto" + i, HowTo.Make("管线碰撞检查", ClashClips.All.Skip(i).Take(1).ToArray()), f => All(f).OfType<DemoBox>().First().Still = 0.75f);
        Window("hub-wall", new HubForm("墙柱梁调整", "可以先在图上选好再点动作，也可以点了再去选。", KaifaTools.WallKit.WallClips.All, "对齐了 6 道墙，2 道原本就齐。\n\n不满意就关掉窗口按 Ctrl+Z 撤销。", 1, 8, () => { }), f => ((HubForm)f).Demo.Still = 0.75f);
        Window("hub-topo", new HubForm("地形贴合", "链接进来的地形也能识别。项目里没有地形时，可以点一块楼板或屋面当地面用。", KaifaTools.TopoFit.TopoClips.All, "", -1, 0, null), f => ((HubForm)f).Demo.Still = 0.75f);
        Window("hub-long", new HubForm("构件分段打断", "可以先在图上选好再点动作，也可以点了再去选。", KaifaTools.ElemSplit.SplitClips.All, "处理了 12 个构件，新增 24 段。\n\n没做成的 9 个：\n" + string.Join("\n", Enumerable.Range(1, 9).Select(i => $"基本墙 内墙 200mm（{38200 + i}）：墙编辑过轮廓，没有动")), 0, 21, () => { }), f => ((HubForm)f).Demo.Still = 0.75f);
        ClipSheet("clips-wall", KaifaTools.WallKit.WallClips.All); ClipSheet("clips-split", KaifaTools.ElemSplit.SplitClips.All); ClipSheet("clips-topo", KaifaTools.TopoFit.TopoClips.All);
        Console.WriteLine(_bad == 0 ? "全部通过" : $"{_bad} 项失败"); return _bad;
    }

    /// <summary>一张图看全部演示：一行一段，一列一个时刻。</summary>
    private static void ClipSheet(string name, Clip[] clips)
    {
        float[] at = { 0.2f, 0.45f, 0.7f, 0.97f }; using var b = new Bitmap(290 * at.Length, 134 * clips.Length); using var g = Graphics.FromImage(b); g.Clear(Color.White); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        for (int i = 0; i < clips.Length; i++) for (int j = 0; j < at.Length; j++) { g.ResetTransform(); g.TranslateTransform(290 * j, 134 * i); g.FillRectangle(Brushes.WhiteSmoke, 0, 0, 280, 124); clips[i].Draw(new Stage(g), at[j]); }
        b.Save(Path.Combine(_out, name + ".png"), ImageFormat.Png);
    }

    /// <summary>碰撞检查窗口，放几行样例。</summary>
    private static Form ClashWin(bool rows = true)
    {
        var v = new ClashView(); var f = new Form { Text = "管线碰撞检查", Font = Ui.Font, ClientSize = new Size(ClashView.W, ClashView.H + 40) };
        var bar = new Label { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(6, 4, 6, 4), Text = rows ? "查了 1286 根，14 处碰撞，其中 5 处以前勾过「处理过」。用时 8.4 秒。双击一行去图上看。" : "选好查哪些、和谁碰，点「开始检查」。只看不改模型。" };
        f.Controls.Add(v); f.Controls.Add(bar); v.BringToFront();
        if (rows) for (int i = 0; i < 14; i++) v.Table.Items.Add(new ClashRow { A = 38210 + i, B = 40100 + i * 7, AText = i % 3 == 0 ? $"风管 SF-{i} 矩形风管 800x320（{38210 + i}）" : $"管道 ZP-{i} 镀锌钢管 DN{65 + i * 5}（{38210 + i}）", BText = i % 4 == 1 ? $"结构框架 300 x 700mm（{40100 + i * 7}）" : i % 4 == 3 ? $"基本墙 内墙 200mm（{40100 + i * 7}）" : $"电缆桥架 强电 400x100（{40100 + i * 7}）", Kind = i % 4 == 1 ? "frame" : i % 4 == 3 ? "wall" : "mep", Level = i < 8 ? "F1" : "B1", Deep = 18 + i * 23 % 170, Link = i % 4 == 1 ? "结构.rvt" : "", Done = i % 3 == 0 });
        if (rows) { v.Table.Refill(); v.Ready(true); } Look.Apply(f);
        foreach (var g in All(f).OfType<DataGridView>()) g.ColumnHeadersDefaultCellStyle.Font = g.DefaultCellStyle.Font = Ui.Font;   // mono 不会自己取窗口字体
        return f;
    }

    private static void Shot(string name, Func<Scene> f)
    {
        try
        {
            var s = f(); var (a, b) = s.Bounds(); const int W = 640, H = 440; var m = (a + b) * 0.5; var (yaw, pitch) = SceneBox.Deg(s.View); var px = Render.Draw(s, W, H, m, Render.Dist(s, m, W, H, yaw, pitch), yaw, pitch); int back = px[0], ink = px.Count(p => p != back);
            using var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb); var d = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, bmp.PixelFormat); Marshal.Copy(px, 0, d.Scan0, px.Length); bmp.UnlockBits(d); bmp.Save(Path.Combine(_out, name + ".png"));
            bool ok = ink > W * H / 100 && !string.IsNullOrEmpty(s.Note) && !s.Note!.Contains("NaN"); if (!ok) _bad++; Console.WriteLine($"{(ok ? "通过" : "失败")} {name}：{s.Note}");
        }
        catch (Exception ex) { _bad++; Console.WriteLine($"失败 {name}：{ex}"); }
    }
    private static void Fails(string name, Action f) { try { f(); _bad++; Console.WriteLine($"失败 {name}：不合理的参数没有报出来"); } catch (KitException ex) { Console.WriteLine($"通过 {name} 会说明原因：{ex.Message}"); } }

    // 一段走廊：两根风管、桥架、三根水管，横穿一根支风管，头上两道梁
    private static (List<Run>, List<Stat>) MepData()
    {
        int id = 0; Run R(int cat, double x, double y, bool alongX, double l, double z, double w, double h, string sys) => new Run { Id = ++id, Name = sys + id, Sys = sys, Size = $"{w:0}x{h:0}", Cat = cat, A = new P2(x, y), U = alongX ? new P2(1, 0) : new P2(0, 1), L = l, Z0 = z, Z1 = z, W = w, H = h, Round = cat == 0 };
        Stat B(double x) => new Stat { Id = ++id, Name = "梁", Hull = new[] { new P2(x, -3000), new P2(x + 300, -3000), new P2(x + 300, 3000), new P2(x, 3000) }, Z0 = 3300, Z1 = 3900, Structure = true };
        return (new List<Run> { R(1, 0, 0, true, 12000, 3000, 1000, 320, "送风"), R(2, 0, 900, true, 12000, 3100, 300, 100, "强电"), R(0, 0, -900, true, 12000, 2950, 160, 160, "消防"), R(0, 0, -1200, true, 12000, 2950, 110, 110, "给水"), R(0, 0, -1500, true, 12000, 2900, 160, 160, "废水"), R(1, 6000, -3000, false, 6000, 3000, 500, 250, "新风"), R(0, 9000, -3000, false, 6000, 3050, 100, 100, "喷淋") }, new List<Stat> { B(3000), B(10500) });
    }
    private static Scene Mep(Opt o, bool before) { var (r, s) = MepData(); var sv = new Solver(r, s, o); return OptPreview.Make(sv, sv.Go(), before); }

    /// <summary>真的打开一次参数窗口，截图后关掉。</summary>
    private static Ask TrussAsk() => new Ask("桁架快速建模", "1 条位置线，长 24000 mm。每条线做一榀，杆件是普通结构构件，中心线交于节点。", "test-shots").Choice("s", "外形", TrussMath.Shapes).Choice("w", "腹杆", TrussMath.Webs).Num("n", "节间数", 8, 2, 100).Num("h", "跨中高 mm（单坡是高端）", 1500, 10).Num("he", "端部高 mm（单坡是低端；平行弦、三角形不用）", 800, 0).Num("c", "起拱 mm", 0, 0).Num("k", "并列榀数", 1, 1, 100).Num("gap", "榀距 mm（往线的左侧排）", 6000, 10).Bool("grp", "每榀成一个组", false)
            .Preview(x => TrussPreview.Make(x.I("s"), x.I("w"), 24000, (int)x.N("n"), x.N("h"), x.N("he"), x.N("c"), (int)x.N("k"), x.N("gap")));
    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x)));
    private static Ask LoadAsk() { var g = new object(); Func<List<string>?> load = () => new List<string> { "自己的灯 : A", "自己的灯 : B" }; return new Ask("批量放置构件", "项目里还没有合适的族。", "test-load").ChoiceMore("s", "放哪个族类型", new List<string>(), 0, "载入族…", g, load).ChoiceMore("s2", "备用类型", new List<string>(), 0, "载入族…", g, load).Num("z", "离标高 mm", 0); }
    private static Clip[] DemoClips() => new[]
    {
        new Clip("框选后对齐", "先框选管线，再点「对齐」，几根管就一样高了。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.62f, 0.8f); float[] y = { 30, 58, 80 };
            foreach (var v in y) s.Pipe(t > 0.4f ? Stage.Blue : Stage.Gray, 7, 30, v + (58 - v) * k, 180, v + (58 - v) * k);
            if (t < 0.42f) s.Drag(18, 14, 194, 96, Stage.Ease(t, 0.08f, 0.35f));
            s.Button("对齐", 206, 92, 60, t > 0.55f && t < 0.62f); s.Click(t, 0.55f, 236, 103); s.Mouse(t, 0.08f, 18, 14, 0.35f, 194, 96, 0.52f, 236, 103); s.Done(t);
        }),
        new Clip("勾选后删除", "勾上不要的，再点删除。", (s, t) => { for (int i = 0; i < 4; i++) s.Row(i, "视图 " + (i + 1), i == 1 && t > 0.4f, i == 1); s.Mouse(t, 0.1f, 200, 100, 0.35f, 32, 40); s.Click(t, 0.38f, 32, 40); }),
    };
    private static void Window(string name, Ask a, Action<Form>? before = null) => Window(name, () => a.Show(), before);
    private static void Window(string name, Form w, Action<Form>? before = null) => Window(name, () => w.ShowDialog(), before);
    private static void Window(string name, Action show, Action<Form>? before)
    {
        int n = 0; using var t = new System.Windows.Forms.Timer { Interval = 1500 };
        t.Tick += (_, _) => { t.Stop(); foreach (Form f in Application.OpenForms.Cast<Form>().ToList()) { before?.Invoke(f); Application.DoEvents(); using var b = new Bitmap(f.Width, f.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Left, f.Top, 0, 0, b.Size); b.Save(Path.Combine(_out, name + ".png")); f.DialogResult = DialogResult.Cancel; f.Close(); n++; } };
        t.Start(); show(); if (n == 0) { _bad++; Console.WriteLine("失败 参数窗口没有打开"); }
    }
}
